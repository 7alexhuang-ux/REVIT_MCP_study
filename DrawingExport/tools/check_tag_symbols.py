#!/usr/bin/env python3
"""check_tag_symbols.py（0.7.13；0.7.14 增 E 項）

核對 export_tag_symbols 的輸出與 export_view_2d（同一視圖）是否互相吻合（主線部署 0.7.13 後用）：
  A. 數量：symbols 的標籤類型數＝export_view_2d 裡標籤元件（bic 結尾 Tags，例如 OST_WindowTags）的不同標籤類型數；
     給了 export_tags 的輸出（--tags）時，另核對「標籤類型 id 集合」與 export_tags 的 symbolId 集合相同。
  B. 貼回：每個標籤實例用 symbols[type].lines，以 originUv＋旋轉貼回視圖座標，每條符號線要在匯出圖面「同標籤元件」的線裡找得到
     （頂點到匯出折線的最短距離 <= --tol-ft），比例要求 >= --min-ratio（預設 0.95）。同時印「匯出圖面有、符號沒有」的線數（引線或未收的線）。
  C. 形狀摘要：每個標籤類型印線數、外框（公尺）、leaderMode；有 tags.json 的 bbox 時，核對符號外框落在 bbox 內（引線只會讓 bbox 變大）。
  E. （0.7.14）共識模式類型（全部標籤有引線，如 Wall Tag）的 variants 數不得超過 max(2, 參考實例數/5)（共識過濾要在分群之前；0.7.13 離線資料 Wall Tag 26 個實例碎成 11 群，各群線數 4／6／8／11）。
  D. 不是矩形的標籤：列出線數 != 4 或頂點不是軸向矩形者（窗標籤應為菱形：4 條斜線）。

用法：
  python DrawingExport/tools/check_tag_symbols.py <tag_symbols.json> <export_view_2d.json> [--tags <export_tags.json>] [--tol-ft 0.02] [--min-ratio 0.95]
  python DrawingExport/tools/check_tag_symbols.py --selftest <export_view_2d.json> <export_tags.json> [--out <合成的 tag_symbols.json>]
      離線：用匯出圖面＋export_tags 以「同一套演算法的 Python 版」合成 tag_symbols.json 再驗證（只證明演算法與腳本邏輯，不代表外掛輸出正確）。

單位：tag_symbols 的 uv／lines 是公尺（÷0.3048＝英呎）；export_view_2d 的 p 是視圖座標英呎。結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。不碰 Revit。
"""
import argparse
import collections
import json
import math
import sys

FT = 0.3048


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def pt_seg(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    l2 = dx * dx + dy * dy
    if l2 < 1e-18:
        return math.hypot(px - ax, py - ay)
    t = max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / l2))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def pt_poly(px, py, flat):
    n = len(flat) // 2
    if n == 1:
        return math.hypot(px - flat[0], py - flat[1])
    best = 1e18
    for i in range(n - 1):
        d = pt_seg(px, py, flat[2 * i], flat[2 * i + 1], flat[2 * i + 2], flat[2 * i + 3])
        best = min(best, d)
    return best


def poly_match(a, b, tol):
    """兩條 flat 折線是同一條：端點（任一方向）在容差內，且互相的頂點都貼在對方上（2 倍容差）。"""
    na, nb = len(a) // 2, len(b) // 2
    if na < 2 or nb < 2:
        return False
    a0, a1, b0, b1 = (a[0], a[1]), (a[-2], a[-1]), (b[0], b[1]), (b[-2], b[-1])
    near = lambda p, q: math.hypot(p[0] - q[0], p[1] - q[1]) <= tol
    if not ((near(a0, b0) and near(a1, b1)) or (near(a0, b1) and near(a1, b0))):
        return False
    for i in range(na):
        if pt_poly(a[2 * i], a[2 * i + 1], b) > 2 * tol:
            return False
    for i in range(nb):
        if pt_poly(b[2 * i], b[2 * i + 1], a) > 2 * tol:
            return False
    return True


def place(flat_m, origin_uv_m, rot_deg):
    """標籤本地座標（公尺，已轉回 0 度）→ 視圖座標（英呎）：P = origin + R(rot)·(x,y)。"""
    c, s = math.cos(math.radians(rot_deg)), math.sin(math.radians(rot_deg))
    out = []
    for i in range(0, len(flat_m) - 1, 2):
        x, y = flat_m[i], flat_m[i + 1]
        out.append((origin_uv_m[0] + c * x - s * y) / FT)
        out.append((origin_uv_m[1] + s * x + c * y) / FT)
    return out


def export_maps(plan):
    idx2id = {e["i"]: e["id"] for e in plan["elements"]}
    by_id = collections.defaultdict(list)
    for l in plan["lines"]:
        by_id[idx2id[l["e"]]].append(l["p"])
    tag_ids = {e["id"] for e in plan["elements"] if (e.get("bic") or "").endswith("Tags") and e.get("anno")}
    return by_id, tag_ids


# ---------------------------------------------------------------- 離線合成（Python 版演算法）
def synthesize(plan, tags):
    """與外掛相同的流程：依標籤類型分組 → 取沒有引線的實例（全有引線取共識線）→ 線換成本地座標。"""
    by_id, _ = export_maps(plan)
    scale = plan["view"].get("scale", 96)
    groups = collections.defaultdict(list)
    for t in tags["tags"]:
        groups[t["symbolId"]].append(t)
    symbols, instances = {}, []
    tol = 0.02
    for tid, lst in groups.items():
        first = lst[0]
        usable = [t for t in lst if t.get("tagHead") and by_id.get(t["id"])]
        so = {"typeId": tid, "typeName": first.get("typeName"), "category": first.get("category"), "instances": len(lst), "instancesWithLines": len(usable)}
        if not usable:
            so["lines"] = []
            symbols[str(tid)] = so
            continue
        nol = [t for t in usable if not t.get("hasLeader")]
        refs = nol if nol else usable
        mode = "noLeaderInstances" if nol else ("consensus" if len(usable) >= 3 else "unfiltered")

        def local(t):
            hu, hv = [v / FT for v in t["tagHead"]["uv"]]
            r = -math.radians(t.get("rotationDeg") or 0)
            c, s = math.cos(r), math.sin(r)
            res = []
            for p in by_id[t["id"]]:
                f = []
                for i in range(0, len(p) - 1, 2):
                    dx, dy = p[i] - hu, p[i + 1] - hv
                    f += [(c * dx - s * dy) * FT, (s * dx + c * dy) * FT]
                res.append(f)
            return res

        rep = local(refs[0])
        if mode == "consensus":
            sets = [local(t) for t in refs]
            keep = []
            for i, ln in enumerate(rep):
                hit = sum(1 for st in sets if any(poly_match(ln, o, tol * FT) for o in st))
                if hit / len(sets) >= 0.6:
                    keep.append(ln)
            rep = keep
        so["lines"] = rep
        so["leaderMode"] = mode
        so["referenceInstances"] = len(refs)
        symbols[str(tid)] = so
        for t in lst:
            instances.append({"id": t["id"], "typeId": tid, "symbol": str(tid), "originUv": t["tagHead"]["uv"] if t.get("tagHead") else None,
                              "rotationDeg": t.get("rotationDeg") or 0, "scale": scale, "hasLeader": bool(t.get("hasLeader"))})
    return {"schema": "drawing2d-tag-symbols", "version": 1, "units": "m", "view": plan["view"] and {"scale": scale}, "symbols": symbols, "instances": instances, "stats": {"tagTypes": len(groups)}}


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")  # Windows 主控台預設 cp950，中文會亂碼
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("files", nargs="+")
    ap.add_argument("--tags", default=None)
    ap.add_argument("--tol-ft", type=float, default=0.02)
    ap.add_argument("--min-ratio", type=float, default=0.95)
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--out", default=None)
    a = ap.parse_args()

    if a.selftest:
        if len(a.files) != 2:
            print("--selftest 需要 <export_view_2d.json> <export_tags.json>")
            return 2
        plan, tags = load(a.files[0]), load(a.files[1])
        ts = synthesize(plan, tags)
        if a.out:
            with open(a.out, "w", encoding="utf-8") as f:
                json.dump(ts, f, ensure_ascii=False)
        tags_obj = tags
    else:
        if len(a.files) != 2:
            print("需要 <tag_symbols.json> <export_view_2d.json>")
            return 2
        ts, plan = load(a.files[0]), load(a.files[1])
        tags_obj = load(a.tags) if a.tags else None
    if ts.get("schema") != "drawing2d-tag-symbols":
        print("不是 drawing2d-tag-symbols 檔")
        return 2

    by_id, tag_ids = export_maps(plan)
    ok = True

    # A. 數量
    types_in_symbols = {int(k) for k in ts["symbols"].keys()}
    inst_ids = {i["id"] for i in ts["instances"]}
    print("A. 標籤類型數：symbols=%d，實例 %d 個，匯出圖面標籤元件 %d 個" % (len(types_in_symbols), len(ts["instances"]), len(tag_ids)))
    missing = sorted(tag_ids - inst_ids)
    extra = sorted(inst_ids - tag_ids)
    if missing:
        print("   FAIL：匯出圖面有、tag_symbols 沒有的標籤元件（前 10）：", missing[:10]); ok = False
    if extra:
        print("   注意：tag_symbols 有、匯出圖面沒有（不在 2D 匯出內，前 10）：", extra[:10])
    if tags_obj is not None:
        tset = {t["symbolId"] for t in tags_obj["tags"] if t.get("symbolId") is not None}
        if tset != types_in_symbols:
            print("   FAIL：export_tags 的 symbolId 集合與 symbols 不同。只在 export_tags：", sorted(tset - types_in_symbols), "只在 symbols：", sorted(types_in_symbols - tset)); ok = False
        else:
            print("   OK：標籤類型 id 集合與 export_tags 一致（%d 類）" % len(tset))
    if not missing:
        print("   OK：所有匯出圖面標籤元件都有對應的實例")

    # B. 貼回
    tol = a.tol_ft
    tot_sym = hit_sym = tot_extra = 0
    bad = []
    for inst in ts["instances"]:
        sym = ts["symbols"].get(inst["symbol"])
        if not sym or not sym.get("lines") or not inst.get("originUv"):
            continue
        drawn = by_id.get(inst["id"], [])
        if not drawn:
            continue
        placed = [place(l, inst["originUv"], inst.get("rotationDeg", 0)) for l in sym["lines"]]
        h = sum(1 for pl in placed if any(poly_match(pl, d, tol) for d in drawn))
        tot_sym += len(placed); hit_sym += h
        ex = sum(1 for d in drawn if not any(poly_match(pl, d, tol) for pl in placed))
        tot_extra += ex
        if h < len(placed):
            bad.append((inst["id"], h, len(placed)))
    ratio = hit_sym / tot_sym if tot_sym else 0
    print("B. 貼回：符號線 %d 條中 %d 條在匯出圖面同元件找得到（%.1f%%，要求 >= %.0f%%）；匯出圖面有、符號沒有的線 %d 條（引線或未收）" % (tot_sym, hit_sym, ratio * 100, a.min_ratio * 100, tot_extra))
    if tot_sym == 0 or ratio < a.min_ratio:
        print("   FAIL（前 10 筆未吻合：標籤id, 命中, 符號線數）：", bad[:10]); ok = False
    else:
        print("   OK")

    # C/D. 形狀摘要
    print("C/D. 各標籤類型：")
    bb_by_type = collections.defaultdict(list)
    if tags_obj is not None:
        for t in tags_obj["tags"]:
            if t.get("bbox") and t.get("tagHead"):
                bb_by_type[t["symbolId"]].append(t)
    for k, sym in sorted(ts["symbols"].items(), key=lambda kv: int(kv[0])):
        ls = sym.get("lines", [])
        xs = [v for l in ls for v in l[0::2]]
        ys = [v for l in ls for v in l[1::2]]
        bnd = (min(xs), min(ys), max(xs), max(ys)) if xs else None
        kind = "無線"
        if ls:
            axis = all(abs(l[i] - l[i + 2]) < 1e-6 or abs(l[i + 1] - l[i + 3]) < 1e-6 for l in ls for i in range(0, len(l) - 3, 2))
            kind = "軸向矩形／直線組" if axis else "含斜線（菱形／圓角／弧）"
        print("   %-8s %-14s %-12s 實例 %-3d 線 %-2d 外框(m) %s  %s  leaderMode=%s" % (
            k, sym.get("category"), sym.get("typeName"), sym.get("instances", 0), len(ls),
            ("[%.3f %.3f %.3f %.3f]" % bnd) if bnd else "-", kind, sym.get("leaderMode")))
        if bnd and bb_by_type.get(int(k)):
            t = bb_by_type[int(k)][0]
            hu, hv = t["tagHead"]["uv"]
            bmin, bmax = t["bbox"]["min"]["uv"], t["bbox"]["max"]["uv"]
            # 只在 rot=0 時直接比（外框相對 tagHead）
            if abs(t.get("rotationDeg") or 0) < 1e-6:
                inside = (hu + bnd[0] >= bmin[0] - 0.01 and hv + bnd[1] >= bmin[1] - 0.01 and hu + bnd[2] <= bmax[0] + 0.01 and hv + bnd[3] <= bmax[1] + 0.01)
                print("            符號外框%s export_tags.bbox（標籤 %s）" % ("落在" if inside else "超出", t["id"]))
                if not inside:
                    ok = False
    # E. 0.7.14：共識模式（全部標籤都有引線，例如 Wall Tag）的 variants 要在共識過濾之後才分群。
    #    0.7.13 的失敗特徵：引線不同讓同型碎成很多群（離線 Wall Tag 26 實例→11 群）。外掛輸出才有 variants；--selftest 合成檔沒有，略過。
    print("E. 共識模式的 variants（分群在共識過濾之後）：")
    any_e = False
    for k, sym in sorted(ts["symbols"].items(), key=lambda kv: int(kv[0])):
        if sym.get("leaderMode") != "consensus" or "variants" not in sym:
            continue
        any_e = True
        nv, nref = len(sym["variants"]), sym.get("referenceInstances", 0)
        sizes = [v.get("instances", 0) for v in sym["variants"]]
        counts = sorted({v.get("lineCount") for v in sym["variants"]})
        bad_e = nref >= 3 and nv > max(2, -(-nref // 5))
        print("   %-8s %-12s variants=%d 參考實例=%d 各群實例數=%s 各群線數=%s %s" % (k, sym.get("typeName"), nv, nref, sizes, counts, "FAIL（群數 > max(2, 參考實例/5)：引線讓同型碎成多群，共識過濾沒生效）" if bad_e else "OK"))
        if bad_e:
            ok = False
        if "linesBeforeConsensus" in sym:
            print("            共識過濾前每實例線數 %s → 符號 %d 條（參考實例 %s）" % (sym["linesBeforeConsensus"][:8], len(sym.get("lines", [])), sym.get("consensusReferenceTagId")))
    if not any_e:
        print("   （沒有 consensus 類型或沒有 variants 欄位——selftest 合成檔不含；外掛輸出請確認）")
    print("結果：", "全部通過" if ok else "有未通過項")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
