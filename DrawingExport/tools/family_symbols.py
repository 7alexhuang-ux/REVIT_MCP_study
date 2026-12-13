#!/usr/bin/env python3
"""family_symbols.py — 由 export_view_2d 的 JSON 反算「族群類型在自身座標下的平面符號」。

輸入：RevitDrawingExport 0.2.0 以上匯出的 JSON（元件含 `transform`）。
作法（只支援平面視圖；平面視圖 right/up 為水平，線的深度已丟掉）：
  1. 每條線的 (u,v) → 模型 (x,y)：P = view.origin + u*right + v*up（z 不明，只在實例基底 z 分量為 0 時可略）。
  2. 每個 FamilyInstance 以其 transform 反變換成族群本地座標：
        lx = (P - origin)·basisX,  ly = (P - origin)·basisY       （basisX/Y 的 z 分量須 ≈ 0，否則略過此實例）
     轉置即反矩陣，對鏡射（行列式 -1）的基底同樣成立。
  3. 依 typeUniqueId 分組。同型多個實例：挑「與最多實例一致」者為該型符號（容差 1 mm，預設），
     一致率＝一致實例數／可用實例數。實例的 transform 若沒帶鏡射但線是鏡射的（例如 Revit 把鏡射放在別處），
     會再試「本地 x 取負」的變體（記在 variants.flipX）。
  4. 輸出 symbols.json：每型的線（本地英呎）、線類別 cls、線寬／線型／顏色原值、來源實例數、一致率。

用法：
  python family_symbols.py <export.json> [-o symbols.json] [--tol-mm 1.0] [--include-annotation]
  python family_symbols.py --selftest
"""
import argparse
import json
import math
import os
import sys

MM_PER_FT = 304.8
SCHEMA = "revit-family-symbols"
SCHEMA_VERSION = 1
PLAN_VIEW_TYPES = {"FloorPlan", "CeilingPlan", "EngineeringPlan", "AreaPlan"}
MAX_REF_CANDIDATES = 12


# ---------------------------------------------------------------- 幾何
def _dist_pt_seg(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    L2 = dx * dx + dy * dy
    if L2 < 1e-18:
        return math.hypot(px - ax, py - ay)
    t = max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / L2))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def _dist_pt_poly(px, py, pts):
    if len(pts) == 1:
        return math.hypot(px - pts[0][0], py - pts[0][1])
    best = float("inf")
    for i in range(len(pts) - 1):
        d = _dist_pt_seg(px, py, pts[i][0], pts[i][1], pts[i + 1][0], pts[i + 1][1])
        if d < best:
            best = d
    return best


def _poly_match(a, b, tol):
    """兩條折線是否同一條線：端點在容差內（任一方向），且互相的頂點都貼在對方折線上（容差 2 倍，容許細分不同）。"""
    ea = (a[0], a[-1])
    eb = (b[0], b[-1])

    def same(p, q):
        return math.hypot(p[0] - q[0], p[1] - q[1]) <= tol

    fwd = same(ea[0], eb[0]) and same(ea[1], eb[1])
    rev = same(ea[0], eb[1]) and same(ea[1], eb[0])
    if not (fwd or rev):
        return False
    t2 = tol * 2
    for p in a:
        if _dist_pt_poly(p[0], p[1], b) > t2:
            return False
    for p in b:
        if _dist_pt_poly(p[0], p[1], a) > t2:
            return False
    return True


def _lineset_match(ref, inst, tol):
    """ref、inst 為 [{'pts':[(x,y)..],...}]；數量相同且一對一都配得到才算一致。"""
    if len(ref) != len(inst):
        return False
    used = [False] * len(inst)
    for r in ref:
        found = False
        for j, s in enumerate(inst):
            if used[j] or len(r["pts"]) < 2 or len(s["pts"]) < 2:
                continue
            if _poly_match(r["pts"], s["pts"], tol):
                used[j] = True
                found = True
                break
        if not found:
            return False
    return True


# ---------------------------------------------------------------- 轉換
def _dot2(ax, ay, bx, by):
    return ax * bx + ay * by


def local_lines(lines, view, xf, flip_x=False):
    """把該實例的線（u,v）轉成族群本地 (lx,ly)。回傳 [{'pts':..., 'src':原線}]"""
    o = view["origin"]
    r = view["right"]
    up = view["up"]
    ox, oy = xf["origin"][0], xf["origin"][1]
    bx, by = xf["basisX"], xf["basisY"]
    out = []
    for ln in lines:
        p = ln["p"]
        pts = []
        for i in range(0, len(p) - 1, 2):
            u, v = p[i], p[i + 1]
            px = o[0] + u * r[0] + v * up[0]
            py = o[1] + u * r[1] + v * up[1]
            dx, dy = px - ox, py - oy
            lx = _dot2(dx, dy, bx[0], bx[1])
            ly = _dot2(dx, dy, by[0], by[1])
            if flip_x:
                lx = -lx
            pts.append((lx, ly))
        out.append({"pts": pts, "src": ln})
    return out


def usable_xform(xf, eps=1e-6):
    """基底 x、y 的 z 分量必須 ≈ 0，(u,v)→本地才不需要 z。"""
    return abs(xf["basisX"][2]) < eps and abs(xf["basisY"][2]) < eps


# ---------------------------------------------------------------- 主流程
def build_symbols(data, tol_mm=1.0, include_annotation=False):
    view = data["view"]
    if view.get("viewType") not in PLAN_VIEW_TYPES:
        raise ValueError("只支援平面視圖，這份是 %s" % view.get("viewType"))
    tol = tol_mm / MM_PER_FT
    elements = data["elements"]
    by_elem = {}
    for ln in data["lines"]:
        e = ln.get("e", -1)
        if e < 0:
            continue
        if not include_annotation and ln.get("cls") == "annotation":
            continue
        by_elem.setdefault(e, []).append(ln)

    types = {}
    skipped_nonvertical = 0
    skipped_nolines = 0
    for el in elements:
        xf = el.get("transform")
        if not xf:
            continue
        lns = by_elem.get(el["i"], [])
        if not lns:
            skipped_nolines += 1
            continue
        if not usable_xform(xf):
            skipped_nonvertical += 1
            continue
        t = types.setdefault(xf["typeUniqueId"], {
            "typeUniqueId": xf["typeUniqueId"], "typeId": xf.get("typeId"),
            "familyName": xf.get("familyName"), "typeName": xf.get("typeName"),
            "category": el.get("cat"), "inst": []})
        t["inst"].append({
            "elementId": el.get("id"), "uid": el.get("uid"),
            "mirrored": bool(xf.get("mirrored")), "xf": xf,
            "asIs": local_lines(lns, view, xf, False),
            "flipX": local_lines(lns, view, xf, True),
        })

    patterns = data.get("linePatterns", {})
    symbols = []
    for tu, t in types.items():
        inst = t["inst"]
        n = len(inst)
        # 候選參考：相異線數的各取前幾個實例（避免 O(n^2) 爆量）
        cands = inst if n <= MAX_REF_CANDIDATES else inst[:: max(1, n // MAX_REF_CANDIDATES)][:MAX_REF_CANDIDATES]
        best = None
        for c in cands:
            ref = c["asIs"]
            cnt = 0
            flips = 0
            for s in inst:
                if _lineset_match(ref, s["asIs"], tol):
                    cnt += 1
                elif _lineset_match(ref, s["flipX"], tol):
                    cnt += 1
                    flips += 1
            if best is None or cnt > best[0]:
                best = (cnt, flips, c)
        cnt, flips, ref_inst = best
        sym_lines = []
        for rl in ref_inst["asIs"]:
            src = rl["src"]
            d = {"p": [round(x, 6) for pt in rl["pts"] for x in pt], "cls": src.get("cls")}
            for k in ("w", "wmm", "c", "pat", "t", "ht", "pen", "src"):
                if k in src:
                    d[k] = src[k]
            if "pat" in src and str(src["pat"]) in patterns:
                d["patName"] = patterns[str(src["pat"])].get("name")
            sym_lines.append(d)
        symbols.append({
            "typeUniqueId": tu, "typeId": t["typeId"], "familyName": t["familyName"],
            "typeName": t["typeName"], "category": t["category"],
            "instances": n, "consistentInstances": cnt,
            "consistency": round(cnt / n, 4) if n else 0.0,
            "variants": {"asIs": cnt - flips, "flipX": flips},
            "referenceElementId": ref_inst["elementId"],
            "lines": sym_lines,
        })
    symbols.sort(key=lambda s: (-s["instances"], s["familyName"] or ""))
    return {
        "schema": SCHEMA, "version": SCHEMA_VERSION, "units": "feet",
        "tolMm": tol_mm,
        "sourceExporter": data.get("exporter"),
        "view": {"id": view.get("id"), "name": view.get("name"), "viewType": view.get("viewType")},
        "symbols": symbols,
        "stats": {
            "types": len(symbols),
            "instancesUsed": sum(s["instances"] for s in symbols),
            "skippedNoLines": skipped_nolines,
            "skippedNonVertical": skipped_nonvertical,
        },
    }


# ---------------------------------------------------------------- 自測
def _fwd(lx, ly, o, bx, by, flip=False):
    """本地 → 模型 xy（自測用的前向變換）。flip＝transform 沒帶鏡射，但線本身是鏡射的。"""
    if flip:
        lx = -lx
    return (o[0] + lx * bx[0] + ly * by[0], o[1] + lx * bx[1] + ly * by[1])


def _selftest():
    arc = [(3 * math.cos(math.radians(a)), 3 * math.sin(math.radians(a))) for a in range(0, 91, 6)]
    local = [
        [(0.0, 0.0), (3.0, 0.0)],          # 門扇線
        arc,                                # 開啟弧（折線）
        [(0.0, 0.0), (0.0, 1.5)],          # 非對稱短線（鏡射才分得出來）
    ]
    elements = []
    lines = []
    view = {"id": 1, "name": "t", "viewType": "FloorPlan",
            "origin": [0.0, 0.0, 10.0], "right": [1.0, 0.0, 0.0], "up": [0.0, 1.0, 0.0], "viewDir": [0.0, 0.0, -1.0]}

    def add(i, o, bx, by, tuid, flip=False, drop=None, reverse=False, noise=0.0, mirrored=False):
        xf = {"origin": [o[0], o[1], 0.0], "basisX": [bx[0], bx[1], 0.0], "basisY": [by[0], by[1], 0.0],
              "basisZ": [0.0, 0.0, 1.0], "facingFlipped": False, "handFlipped": False, "mirrored": mirrored,
              "typeId": 100, "typeUniqueId": tuid, "familyName": "Door", "typeName": "0915", "hostId": 7}
        elements.append({"i": i, "id": 1000 + i, "uid": "u%d" % i, "cat": "Doors", "transform": xf})
        for k, pts in enumerate(local):
            if drop is not None and k == drop:
                continue
            p = []
            seq = list(reversed(pts)) if (reverse and k == 0) else pts
            for (lx, ly) in seq:
                x, y = _fwd(lx, ly, o, bx, by, flip)
                p += [x - view["origin"][0] + noise, y - view["origin"][1]]
            lines.append({"e": i, "p": p, "cls": "symbol", "w": 0.0005, "wmm": 0.1524, "c": "#000000", "src": "poly"})

    s2, c2 = math.sin(math.pi / 2), math.cos(math.pi / 2)
    s3, c3 = math.sin(math.radians(30)), math.cos(math.radians(30))
    add(0, (10.0, 5.0), (1, 0), (0, 1), "T-A")                                  # 0° 原樣
    add(1, (20.0, -3.0), (c2, s2), (-s2, c2), "T-A", reverse=True)               # 90°，一條線反向
    add(2, (5.0, 15.0), (-1, 0), (0, 1), "T-A", mirrored=True)                   # 鏡射：基底行列式 -1
    add(3, (-7.0, 2.0), (c3, s3), (-s3, c3), "T-A", flip=True, noise=0.0001)     # 變換沒帶鏡射、線是鏡射；整體偏 0.03 mm
    add(4, (40.0, 40.0), (1, 0), (0, 1), "T-A", drop=2)                          # 缺一條線（被裁切）→ 不一致
    # 另一型：只有一條線
    elements.append({"i": 5, "id": 1005, "uid": "u5", "cat": "Furniture", "transform": {
        "origin": [60.0, 60.0, 0.0], "basisX": [1, 0, 0], "basisY": [0, 1, 0], "basisZ": [0, 0, 1],
        "facingFlipped": False, "handFlipped": False, "mirrored": False,
        "typeId": 200, "typeUniqueId": "T-B", "familyName": "Chair", "typeName": "std", "hostId": -1}})
    lines.append({"e": 5, "p": [60.0, 60.0, 61.0, 61.0], "cls": "projection", "w": 0.001})
    # 沒有 transform 的元件（牆）＋註記線，都不該進結果
    elements.append({"i": 6, "id": 1006, "uid": "u6", "cat": "Walls"})
    lines.append({"e": 6, "p": [0.0, 0.0, 5.0, 5.0], "cls": "cut", "w": 0.002})
    lines.append({"e": 0, "p": [10.0, 5.0, 12.0, 5.0], "cls": "annotation"})

    data = {"exporter": "selftest", "view": view, "elements": elements, "lines": lines, "linePatterns": {}}
    res = build_symbols(data, tol_mm=1.0)
    syms = {s["typeUniqueId"]: s for s in res["symbols"]}
    fails = []

    def check(cond, msg):
        if not cond:
            fails.append(msg)

    check(set(syms) == {"T-A", "T-B"}, "型別集合 %s" % sorted(syms))
    a = syms.get("T-A")
    if a:
        check(a["instances"] == 5, "T-A 實例數 %s" % a["instances"])
        check(a["consistentInstances"] == 4, "T-A 一致實例 %s（預期 4）" % a["consistentInstances"])
        check(abs(a["consistency"] - 0.8) < 1e-9, "T-A 一致率 %s" % a["consistency"])
        check(a["variants"]["flipX"] == 1, "flipX 變體數 %s（預期 1）" % a["variants"]["flipX"])
        check(len(a["lines"]) == 3, "T-A 線數 %s" % len(a["lines"]))
        # 反算結果必須還原成原本的本地符號（參考實例是 0° 原樣者，或任何一致者；比對是否與 local 同一組線，容許整體鏡射以外的差異）
        got = [{"pts": [(l["p"][i], l["p"][i + 1]) for i in range(0, len(l["p"]), 2)]} for l in a["lines"]]
        want = [{"pts": pts} for pts in local]
        check(_lineset_match(want, got, 1.0 / MM_PER_FT), "反算符號與原本地符號不一致")
        check(all(l.get("cls") == "symbol" and l.get("w") == 0.0005 and l.get("c") == "#000000" for l in a["lines"]),
              "線屬性原值未保留")
    b = syms.get("T-B")
    if b:
        check(b["instances"] == 1 and b["consistency"] == 1.0, "T-B 單一實例一致率")
    check(res["stats"]["instancesUsed"] == 6, "instancesUsed %s" % res["stats"]["instancesUsed"])
    # 非平面視圖要拒絕
    try:
        bad = dict(data)
        bad["view"] = dict(view, viewType="Section")
        build_symbols(bad)
        check(False, "剖面視圖應丟例外")
    except ValueError:
        pass
    if fails:
        print("SELFTEST FAIL")
        for f in fails:
            print("  -", f)
        return 1
    print("SELFTEST OK: T-A %d/%d 一致（含鏡射基底與 flipX 變體），T-B 1/1，非平面視圖已拒絕" % (
        a["consistentInstances"], a["instances"]))
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser(description="由 export_view_2d JSON 反算族群類型符號（本地座標）")
    ap.add_argument("input", nargs="?", help="export_view_2d 輸出的 JSON（0.2.0 以上，元件含 transform）")
    ap.add_argument("-o", "--out", help="輸出 symbols.json（預設：與輸入同資料夾 symbols.json）")
    ap.add_argument("--tol-mm", type=float, default=1.0, help="一致容差（毫米，預設 1.0）")
    ap.add_argument("--include-annotation", action="store_true", help="連 cls=annotation 的線也納入")
    ap.add_argument("--selftest", action="store_true", help="用手造資料自測")
    a = ap.parse_args(argv)
    if a.selftest:
        return _selftest()
    if not a.input:
        ap.error("需要輸入 JSON（或用 --selftest）")
    with open(a.input, "r", encoding="utf-8") as f:
        data = json.load(f)
    if not any("transform" in e for e in data.get("elements", [])):
        print("錯誤：JSON 的元件沒有 transform（要用 RevitDrawingExport 0.2.0 以上重新匯出）", file=sys.stderr)
        return 2
    res = build_symbols(data, a.tol_mm, a.include_annotation)
    out = a.out or os.path.join(os.path.dirname(os.path.abspath(a.input)), "symbols.json")
    with open(out, "w", encoding="utf-8") as f:
        json.dump(res, f, ensure_ascii=False, indent=1)
    st = res["stats"]
    print("types=%d instancesUsed=%d skippedNoLines=%d skippedNonVertical=%d -> %s" % (
        st["types"], st["instancesUsed"], st["skippedNoLines"], st["skippedNonVertical"], out))
    return 0


if __name__ == "__main__":
    sys.exit(main())
