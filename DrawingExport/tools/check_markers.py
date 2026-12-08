#!/usr/bin/env python3
"""check_markers.py（0.7.11）

核對 export_view_markers 的輸出與 export_view_2d（同一視圖）是否互相吻合（主線部署 0.7.11 後用）：
  A. 數量：markers.json 的標記元件 id（頂層記錄＋立面標記 slots[].viewer）＝ export_view_2d 裡 bic 為 OST_Viewers／OST_Elev 的元件 id（列出缺的）。
  B. 幾何：每條外掛輸出的曲線（geometry.curves[]）的每個頂點，到匯出圖面「同元件」折線的最短距離 <= --tol-ft 的比例
     （幾何數量為 0 的記錄不計入，另列「無幾何」清單與 derived 對照）。
  C. derived 對照（無幾何時的後備）：derived.sectionLine 兩端點到同元件匯出線的最短距離；並印匯出線外框比 derived.sectionLine 多外伸多少 ft。
  D. 編號文字：detailNumber／sheetNumber 出現在同元件（立面標記含各方向 Viewer）的匯出文字裡的比例。

用法：
  python DrawingExport/tools/check_markers.py <markers.json> <export_view_2d.json> [--tol-ft 0.5]
  python DrawingExport/tools/check_markers.py --selftest <export_view_2d.json>     # 離線：用匯出檔合成一份 markers.json 驗證本腳本邏輯（不代表外掛輸出正確）

單位：markers 的 uv／xy 是公尺（÷0.3048＝英呎）；export_view_2d 的 p 是視圖座標英呎。比對用 uv。
結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。只做「外掛輸出 vs 匯出圖面」互驗，不碰 Revit。
"""
import argparse
import json
import math
import re
import sys

FT = 0.3048
MARKER_BICS = ("OST_Viewers", "OST_Elev")


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def norm(s):
    return re.sub(r"\s+", "", s or "")


def pt_seg(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    L = dx * dx + dy * dy
    t = 0.0 if L == 0 else max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / L))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def dist_to_lines(px, py, lines):
    best = float("inf")
    for p in lines:
        n = len(p) // 2
        if n == 1:
            best = min(best, math.hypot(px - p[0], py - p[1]))
        for i in range(n - 1):
            best = min(best, pt_seg(px, py, p[2 * i], p[2 * i + 1], p[2 * i + 2], p[2 * i + 3]))
    return best


def flat_ft(uv):
    """uv 平面陣列（公尺）→ [(u_ft, v_ft), …]。"""
    return [(uv[i] / FT, uv[i + 1] / FT) for i in range(0, len(uv) - 1, 2)]


def all_records(markers):
    """頂層記錄＋立面標記各方向的 viewer 記錄（扁平化，附父記錄 id）。"""
    out = []
    for m in markers:
        out.append((m, None))
        for s in m.get("slots", []) or []:
            v = s.get("viewer")
            if isinstance(v, dict):
                out.append((v, m["id"]))
    return out


def synth_from_export(ex):
    """--selftest：用 export_view_2d 的 Views／Elevations 線合成 markers.json（每個元件一條 PolyLine 曲線；數字與匯出相同，故 B 應 100%）。"""
    lines_by = {}
    for l in ex.get("lines", []):
        lines_by.setdefault(l["e"], []).append(l["p"])
    texts_by = {}
    for t in ex.get("texts", []):
        texts_by.setdefault(t["e"], []).append(t)
    markers = []
    for e in ex.get("elements", []):
        if e.get("bic") not in MARKER_BICS or e.get("linkInstanceId"):
            continue
        curves = []
        for p in lines_by.get(e["i"], []):
            uv = [v * FT for v in p]
            curves.append({"kind": "PolyLine", "uv": uv, "xy": uv})
        ts = texts_by.get(e["i"], [])
        txt = "".join(t.get("s", "") for t in ts).strip()
        markers.append({
            "id": e["id"], "kind": "section" if e.get("bic") == "OST_Viewers" else "elevationMarker",
            "detailNumber": txt[:1] or None, "sheetNumber": None,
            "geometry": {"count": len(curves), "curves": curves},
        })
    return {"schema": "drawing2d-view-markers", "source": {"exporter": "selftest-synthetic"}, "markers": markers}


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("files", nargs="+")
    ap.add_argument("--tol-ft", type=float, default=0.5)
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args()
    if a.selftest:
        if len(a.files) != 1:
            print("--selftest 只要一個參數：export_view_2d.json")
            return 2
        ex = load(a.files[0])
        mf = synth_from_export(ex)
    else:
        if len(a.files) != 2:
            print("用法：check_markers.py <markers.json> <export_view_2d.json>")
            return 2
        mf, ex = load(a.files[0]), load(a.files[1])
    if mf.get("schema") != "drawing2d-view-markers":
        print("markers.json 的 schema 不是 drawing2d-view-markers（是 %s）" % mf.get("schema"))
        return 2
    print("markers:", mf.get("source", {}).get("exporter"), " export_view_2d:", ex.get("exporter"), " view=", ex.get("view", {}).get("name"))

    idx_of = {}
    for e in ex.get("elements", []):
        if e.get("linkInstanceId"):
            continue
        idx_of.setdefault(e["id"], []).append(e["i"])
    lines_by, texts_by = {}, {}
    for l in ex.get("lines", []):
        lines_by.setdefault(l["e"], []).append(l["p"])
    for t in ex.get("texts", []):
        texts_by.setdefault(t["e"], []).append(t)

    def own(eid):
        ls, ts = [], []
        for i in idx_of.get(eid, []):
            ls += lines_by.get(i, [])
            ts += texts_by.get(i, [])
        return ls, ts

    ex_ids = {e["id"] for e in ex.get("elements", []) if e.get("bic") in MARKER_BICS and not e.get("linkInstanceId")}
    recs = all_records(mf.get("markers", []))
    mk_ids = {r["id"] for r, _ in recs}
    ok = True

    # ---- A ----
    print("\n[A] 數量")
    print("    外掛標記元件 %d 個；export_view_2d 的 Views／Elevations（OST_Viewers／OST_Elev）元件 %d 個；兩邊都有 %d、只在外掛 %d、只在匯出圖面 %d" % (
        len(mk_ids), len(ex_ids), len(mk_ids & ex_ids), len(mk_ids - ex_ids), len(ex_ids - mk_ids)))
    if mk_ids - ex_ids:
        print("    只在外掛（前 10）：%s" % sorted(mk_ids - ex_ids)[:10])
    if ex_ids - mk_ids:
        print("    只在匯出圖面（前 10）：%s" % sorted(ex_ids - mk_ids)[:10])
    passA = mk_ids == ex_ids
    print("    A：%s" % ("通過" if passA else "未通過（看上面清單：本視圖看不到被裁掉、或其他類別的標記）"))
    ok = ok and passA

    # ---- B ----
    tot_pts = hit_pts = 0
    nrec_geo = nrec_hit = 0
    no_geo = []
    miss = []
    for r, parent in recs:
        g = r.get("geometry") or {}
        curves = g.get("curves") or []
        if not curves:
            no_geo.append(r["id"])
            continue
        ls, _ = own(r["id"])
        if not ls:
            continue
        nrec_geo += 1
        rp = rh = 0
        worst = 0.0
        for c in curves:
            for (u, v) in flat_ft(c.get("uv") or []):
                rp += 1
                d = dist_to_lines(u, v, ls)
                worst = max(worst, d if d != float("inf") else 1e9)
                if d <= a.tol_ft:
                    rh += 1
        tot_pts += rp
        hit_pts += rh
        if rp and rh == rp:
            nrec_hit += 1
        elif rp:
            miss.append((r["id"], r.get("kind"), rh, rp, round(worst, 3)))
    print("\n[B] 幾何（有曲線且對上匯出元件的記錄 %d 個；無曲線 %d 個）" % (nrec_geo, len(no_geo)))
    if tot_pts:
        print("    曲線頂點到同元件匯出線 <= %.2f ft：%d / %d（%.1f%%）；整個記錄全中：%d / %d" % (a.tol_ft, hit_pts, tot_pts, 100.0 * hit_pts / tot_pts, nrec_hit, nrec_geo))
    for m in miss[:8]:
        print("      未全中 id=%s kind=%s 命中 %d/%d 最遠 %.3f ft" % m)
    if no_geo:
        print("    無幾何的記錄（前 10）：%s —— get_Geometry 對這些元件沒有回傳曲線，見 C 的 derived" % no_geo[:10])
    passB = (tot_pts > 0 and hit_pts == tot_pts) or (tot_pts == 0 and not recs)
    if tot_pts == 0 and recs:
        print("    B：無法判定（沒有任何記錄帶幾何）——外掛的 get_Geometry 取不到 Viewer／標記曲線，改看 C（derived）")
        passB = False
    else:
        print("    B：%s" % ("通過" if passB else "未通過"))
    ok = ok and passB

    # ---- C ----
    print("\n[C] derived 對照（只看有 derived.sectionLine 的剖面／詳圖）")
    nc = nhit = 0
    for r, parent in recs:
        sl = (r.get("derived") or {}).get("sectionLine")
        if not sl:
            continue
        ls, _ = own(r["id"])
        if not ls:
            continue
        pts = flat_ft(sl.get("uv") or [])
        if len(pts) < 2:
            continue
        nc += 1
        d = max(dist_to_lines(p[0], p[1], ls) for p in pts)
        xs = [v for p in ls for v in p[0::2]]
        ys = [v for p in ls for v in p[1::2]]
        # 沿剖面線方向的外伸量：匯出線外框相對 derived 兩端點外框
        dx0, dy0 = pts[0][0] - pts[1][0], pts[0][1] - pts[1][1]
        horiz = abs(dx0) >= abs(dy0)
        a0, a1 = (min(p[0] for p in pts), max(p[0] for p in pts)) if horiz else (min(p[1] for p in pts), max(p[1] for p in pts))
        e0, e1 = (min(xs), max(xs)) if horiz else (min(ys), max(ys))
        print("    id=%s 端點到匯出線最遠 %.3f ft；匯出線沿線方向比 derived 外伸：起端 %.2f ft、末端 %.2f ft" % (r["id"], d, a0 - e0, e1 - a1))
        if d <= a.tol_ft:
            nhit += 1
    print("    derived 兩端點落在匯出線上（<= %.2f ft）：%d / %d（derived 是 CropBox 範圍，實際線兩端可能外伸，端點不一定在線上；僅供參考，不影響結論）" % (a.tol_ft, nhit, nc))

    # ---- D ----
    nd = nh = 0
    miss_d = []
    for r, parent in recs:
        want = [norm(x) for x in (r.get("detailNumber"), r.get("sheetNumber")) if x and norm(x)]
        if not want:
            continue
        ts = list(own(r["id"])[1])
        # 立面標記：各方向 viewer 的編號文字畫在圓裡（圓屬於標記元件），一併合併
        for s in r.get("slots", []) or []:
            v = s.get("viewer")
            if isinstance(v, dict):
                ts += own(v["id"])[1]
        got = norm("".join(t.get("s", "") for t in ts))
        nd += 1
        if all(w in got for w in want):
            nh += 1
        else:
            miss_d.append((r["id"], r.get("kind"), want, got[:30]))
    print("\n[D] 編號文字（detailNumber／sheetNumber 非空的記錄 %d 個）" % nd)
    print("    出現在同元件匯出文字：%d / %d" % (nh, nd))
    for m in miss_d[:8]:
        print("      未命中 id=%s kind=%s 預期=%s 匯出文字=%r" % m)
    passD = nd == 0 or nh == nd
    print("    D：%s" % ("通過" if passD else "未通過（標頭文字可能畫在別的元件，如立面圓屬 Elevations 元件；看清單判斷）"))
    ok = ok and passD

    print("\n結論：%s" % ("全部通過" if ok else "有未通過項（見上）"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
