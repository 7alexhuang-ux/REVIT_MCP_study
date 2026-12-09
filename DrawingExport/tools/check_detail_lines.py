#!/usr/bin/env python3
"""check_detail_lines.py（0.7.13）

核對 export_detail_lines 的輸出與 export_view_2d（同一視圖）是否互相吻合（主線部署 0.7.13 後用）：
  A. 數量：detail_lines.json 的 curves[].id 集合＝export_view_2d 裡類別為 Lines（bic OST_Lines）的元件 id 集合（列出缺的與多的）。
  B. 位置：每條詳圖線的 uv 頂點（公尺÷0.3048＝英呎），到匯出圖面「同元件」線的最短距離 <= --tol-ft（預設 0.02）的比例，要求 >= --min-ratio（預設 1.0＝全部）。
     直線／折線：點到折線的距離。弧（kind＝Arc 且有 arc.center／radiusM）：2D 匯出把弧切成少數幾段弦（P0 的 R＝48.8 m 弧只有 4 個點，弦離弧可達數十公分），
     點到折線的距離會誤判；改成「點到通過 2D 折線各頂點的圓弧」的距離——2D 折線每兩個相鄰頂點之間，取圓心＝arc.center、半徑＝arc.radiusM 的短弧，
     量點到這些短弧的最短距離（點在弧的角度範圍內＝|到圓心距離−半徑|，範圍外＝到弧端點）。另外 B2 核對 2D 折線的每個頂點本身也在該圓上。
  C. 逐線：curves[].drawn[]（外掛附上的 2D 匯出線）條數＝匯出圖面同元件線數；線寬 wmm 一致。
  D. stats.export2dLinesCategory（外掛對帳）＝本腳本由匯出圖面算出的 Lines 類別元件數／線數。
  E. 詳圖組件：detailComponents[] 每個元件都有 drawn（有線），列出沒有線者。

用法：
  python DrawingExport/tools/check_detail_lines.py <detail_lines.json> <export_view_2d.json> [--tol-ft 0.02] [--min-ratio 1.0]
  python DrawingExport/tools/check_detail_lines.py --selftest <export_view_2d.json>     # 離線：用匯出圖面合成 detail_lines.json 驗證腳本邏輯（不代表外掛輸出正確）

結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。不碰 Revit。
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
    return min(pt_seg(px, py, flat[2 * i], flat[2 * i + 1], flat[2 * i + 2], flat[2 * i + 3]) for i in range(n - 1))


def pt_arc(px, py, cx, cy, r, ax, ay, bx, by):
    """點到「圓心 (cx,cy)、半徑 r、從 (ax,ay) 到 (bx,by) 的短弧」的距離（英呎）。弧的角度範圍內＝|到圓心距離-r|，範圍外＝到兩端點較近者。"""
    a0 = math.atan2(ay - cy, ax - cx)
    a1 = math.atan2(by - cy, bx - cx)
    sweep = (a1 - a0 + math.pi) % (2 * math.pi) - math.pi      # 短弧的帶號掃角，[-pi, pi)
    th = math.atan2(py - cy, px - cx)
    rel = (th - a0 + math.pi) % (2 * math.pi) - math.pi        # 點相對起點的帶號角
    inside = (0.0 <= rel <= sweep) if sweep >= 0 else (sweep <= rel <= 0.0)
    if inside:
        return abs(math.hypot(px - cx, py - cy) - r)
    return min(math.hypot(px - ax, py - ay), math.hypot(px - bx, py - by))


def pt_poly_arc(px, py, flat, cx, cy, r):
    """點到「2D 折線各相鄰頂點之間的圓弧（共用圓心／半徑）」的最短距離。"""
    n = len(flat) // 2
    if n == 1:
        return math.hypot(px - flat[0], py - flat[1])
    return min(pt_arc(px, py, cx, cy, r, flat[2 * i], flat[2 * i + 1], flat[2 * i + 2], flat[2 * i + 3]) for i in range(n - 1))


def arc_params(c):
    """詳圖線若是弧且有圓心與半徑，回傳 (cx, cy, r)（英呎，與匯出圖面同座標）；否則 None。"""
    if c.get("kind") != "Arc":
        return None
    a = c.get("arc") or {}
    uv = (a.get("center") or {}).get("uv")
    r = a.get("radiusM")
    if not uv or len(uv) < 2 or not r or r <= 0:
        return None
    return uv[0] / FT, uv[1] / FT, r / FT


def lines_cat(plan):
    idx2 = {e["i"]: e for e in plan["elements"]}
    ids = {e["id"] for e in plan["elements"] if e.get("bic") == "OST_Lines" or e.get("cat") == "Lines"}
    by_id = collections.defaultdict(list)
    for l in plan["lines"]:
        e = idx2[l["e"]]
        if e["id"] in ids:
            by_id[e["id"]].append(l)
    return ids, by_id


def synthesize(plan):
    ids, by_id = lines_cat(plan)
    curves = []
    for i in sorted(ids):
        for l in by_id.get(i, [])[:1]:
            curves.append({"id": i, "kind": "Line", "uv": [v * FT for v in l["p"]], "lineStyle": {"name": "(selftest)"},
                           "drawn": [{"uv": [v * FT for v in x["p"]], "w": x.get("w"), "wmm": x.get("wmm"), "pen": x.get("pen"), "cls": x.get("cls")} for x in by_id.get(i, [])]})
    n_lines = sum(len(v) for v in by_id.values())
    return {"schema": "drawing2d-detail-lines", "version": 1, "units": "m", "curves": curves, "detailComponents": [],
            "stats": {"detailCurves": len(curves), "export2dLinesCategory": {"elements": len(ids), "lines": n_lines}}}


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("files", nargs="+")
    ap.add_argument("--tol-ft", type=float, default=0.02)
    ap.add_argument("--min-ratio", type=float, default=1.0)
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args()
    if a.selftest:
        if len(a.files) != 1:
            print("--selftest 需要 <export_view_2d.json>")
            return 2
        plan = load(a.files[0])
        dl = synthesize(plan)
    else:
        if len(a.files) != 2:
            print("需要 <detail_lines.json> <export_view_2d.json>")
            return 2
        dl, plan = load(a.files[0]), load(a.files[1])
    if dl.get("schema") != "drawing2d-detail-lines":
        print("不是 drawing2d-detail-lines 檔")
        return 2

    ids2d, by_id = lines_cat(plan)
    ok = True
    cids = {c["id"] for c in dl["curves"]}
    print("A. 詳圖線 %d 條；匯出圖面 Lines 類別元件 %d 個、線 %d 條" % (len(cids), len(ids2d), sum(len(v) for v in by_id.values())))
    if cids == ids2d:
        print("   OK：id 集合相同")
    else:
        print("   FAIL：只在外掛：%s；只在匯出圖面：%s" % (sorted(cids - ids2d)[:10], sorted(ids2d - cids)[:10]))
        ok = False

    tol = a.tol_ft
    tot = hit = 0
    bad = []
    arc_tot = arc_hit = n_arc = 0
    off2d = off2d_tot = 0           # B2：弧的 2D 折線頂點不在弧所在圓上的數量／總數
    off2d_ids = []
    for c in dl["curves"]:
        uv = [v / FT for v in c["uv"]]
        d2 = [l["p"] for l in by_id.get(c["id"], [])]
        if not d2:
            continue
        ap = arc_params(c)
        if ap:
            n_arc += 1
            cx, cy, r = ap
            for p in d2:
                for i in range(0, len(p) - 1, 2):
                    off2d_tot += 1
                    if abs(math.hypot(p[i] - cx, p[i + 1] - cy) - r) > tol:
                        off2d += 1
                        off2d_ids.append(c["id"])
        for i in range(0, len(uv) - 1, 2):
            tot += 1
            if ap:
                arc_tot += 1
                dmin = min(pt_poly_arc(uv[i], uv[i + 1], p, *ap) for p in d2)
            else:
                dmin = min(pt_poly(uv[i], uv[i + 1], p) for p in d2)
            if dmin <= tol:
                hit += 1
                if ap:
                    arc_hit += 1
            else:
                bad.append(c["id"])
    ratio = hit / tot if tot else 0
    print("B. 位置：%d 個頂點中 %d 個在匯出圖面同元件線 %.3f ft 內（%.1f%%，要求 >= %.0f%%）" % (tot, hit, tol, ratio * 100, a.min_ratio * 100))
    if n_arc:
        print("   其中弧 %d 條（%d 個頂點中 %d 個命中；弧改量點到 2D 折線頂點所在圓弧的距離）" % (n_arc, arc_tot, arc_hit))
        print("B2. 弧的 2D 折線頂點 %d 個中 %d 個不在圓上（容差 %.3f ft）%s" % (off2d_tot, off2d, tol, "" if not off2d else "；元件 id " + str(sorted(set(off2d_ids))[:10])))
    if tot == 0 or ratio < a.min_ratio:
        print("   FAIL（前 10 個未命中的元件 id）：", sorted(set(bad))[:10]); ok = False
    elif off2d:
        print("   FAIL：弧的 2D 折線頂點有 %d 個不在 arc.center／radiusM 的圓上" % off2d); ok = False
    else:
        print("   OK")

    nd = nw = 0
    for c in dl["curves"]:
        if "drawn" not in c:
            continue
        n2 = len(by_id.get(c["id"], []))
        if len(c["drawn"]) != n2:
            nd += 1
        else:
            for x, y in zip(c["drawn"], by_id.get(c["id"], [])):
                if x.get("wmm") is not None and y.get("wmm") is not None and abs(x["wmm"] - y["wmm"]) > 1e-4:
                    nw += 1
    has_drawn = any("drawn" in c for c in dl["curves"])
    if has_drawn:
        print("C. 逐線：drawn 條數與匯出圖面不同的元件 %d 個；線寬 wmm 不同的線 %d 條" % (nd, nw))
        if nd or nw:
            ok = False
        else:
            print("   OK")
    else:
        print("C. 略過（輸出沒有 drawn，includeDrawn=false）")

    ex = (dl.get("stats") or {}).get("export2dLinesCategory")
    if ex:
        want = {"elements": len(ids2d), "lines": sum(len(v) for v in by_id.values())}
        print("D. 外掛對帳 stats.export2dLinesCategory=%s；本腳本算出 %s" % (ex, want))
        if ex != want:
            print("   FAIL"); ok = False
        else:
            print("   OK")
    else:
        print("D. 略過（沒有 stats.export2dLinesCategory）")

    comps = dl.get("detailComponents") or []
    nolines = [c["id"] for c in comps if "drawn" in c and not c["drawn"]]
    print("E. 詳圖組件 %d 個；沒有畫出線者 %d 個 %s" % (len(comps), len(nolines), nolines[:10]))

    styles = collections.Counter((c.get("lineStyle") or {}).get("name") for c in dl["curves"])
    print("線樣式分布：", dict(styles))
    print("結果：", "全部通過" if ok else "有未通過項")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
