#!/usr/bin/env python3
"""check_annot.py（0.7.12）

核對 export_tags／export_dimensions 的輸出與 export_view_2d（同一視圖、0.7.7 之後的匯出）是否互相吻合（主線部署 0.7.9 後用）：
  A. 數量：tags.json 的標籤數 ＝ export_view_2d 裡 *Tags 類別的元件數；dims.json 的尺寸數 ＝ OST_Dimensions 元件數（依 id 比對，列出缺的）。
  B. 標籤：tagHead（視圖座標）落在同元件匯出線／文字外框（外擴 --tol-ft）內；text（TagText）＝同元件匯出文字串接（去空白後比對）。
  C. 尺寸：curve 兩端點到同元件匯出線（折線）的最短距離 <= --tol-ft（0.7.10 起未綁定直線的 points 由各段範圍算出，pointsKind＝spanExtent；
     0.7.9 的檔 curve 沒有 points，會標「無 points」）；valueStringDisplay（0.7.10，依尺寸類型單位格式）出現在同元件匯出文字裡，
     沒有該欄位（0.7.9 檔）或為 null 才用 valueString（0.7.12 起退回時會逐筆印出，避免悄悄放寬）。
     curve 沒有 points 但有 origin／direction（0.7.9 檔或 points 缺）時，用 origin／direction＋各段（單段＝整體）origin 與 valueM 備援推算兩端點，並標「備援」。

用法：
  python DrawingExport/tools/check_annot.py <tags.json> <dims.json> <export_view_2d.json> [--tol-ft 0.5]

單位：tags／dims 的 uv 是公尺（÷0.3048＝英呎）；export_view_2d 的 p 是視圖座標英呎。
結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。這支腳本只做「外掛輸出 vs 匯出圖面」的互驗，不碰 Revit。
"""
import argparse
import json
import math
import re
import sys

FT = 0.3048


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


def uv_ft(pt):
    """{xy, uv} 物件 → 視圖座標英呎 (u, v)；沒有回 None。"""
    if not pt or not pt.get("uv"):
        return None
    return pt["uv"][0] / FT, pt["uv"][1] / FT


def span_fallback(d):
    """curve 沒有 points 時的備援：用 curve.origin／direction 與各段（單段＝整體）origin、valueM 推算兩端點（同外掛 SpanExtent：段 origin 沿線位置 ± 長度／2）。
    回 [(u_ft, v_ft), (u_ft, v_ft)]；資料不足回 []。"""
    cj = d.get("curve") or {}
    o, dr = uv_ft(cj.get("origin")), cj.get("direction")
    if not o or not dr:
        return []
    ln = math.hypot(dr[0], dr[1])
    if ln < 1e-12:
        return []
    ux, uy = dr[0] / ln, dr[1] / ln
    spans = []
    for owner in (d.get("segments") or [d]):
        so, vm = uv_ft(owner.get("origin")), owner.get("valueM")
        if so and isinstance(vm, (int, float)):
            spans.append((so[0], so[1], abs(vm) / FT))
    if not spans:
        return []
    lo = min((x - o[0]) * ux + (y - o[1]) * uy - h / 2 for x, y, h in spans)
    hi = max((x - o[0]) * ux + (y - o[1]) * uy + h / 2 for x, y, h in spans)
    return [(o[0] + lo * ux, o[1] + lo * uy), (o[0] + hi * ux, o[1] + hi * uy)]


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("tags")
    ap.add_argument("dims")
    ap.add_argument("export")
    ap.add_argument("--tol-ft", type=float, default=0.5)
    a = ap.parse_args()
    tf, df, ex = load(a.tags), load(a.dims), load(a.export)
    ok = True
    for name, f, schema in (("tags", tf, "drawing2d-tags"), ("dims", df, "drawing2d-dimensions")):
        if f.get("schema") != schema:
            print("%s.json 的 schema 不是 %s（是 %s）" % (name, schema, f.get("schema")))
            return 2
    print("tags:", tf["source"]["exporter"], " dims:", df["source"]["exporter"], " export_view_2d:", ex.get("exporter"), " view=", ex.get("view", {}).get("name"))

    elems = {e["id"]: e for e in ex.get("elements", []) if "id" in e and not e.get("linkInstanceId")}
    idx_of = {}
    for e in ex.get("elements", []):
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

    # ---- A. 數量 ----
    tag_bic = {"OST_WallTags", "OST_DoorTags", "OST_RoomTags", "OST_AreaTags", "OST_MEPSpaceTags", "OST_WindowTags", "OST_GenericModelTags",
               "OST_PlantingTags", "OST_FurnitureTags", "OST_CurtainWallPanelTags", "OST_MultiCategoryTags"}
    ex_tag_ids = {e["id"] for e in ex.get("elements", []) if (e.get("bic") in tag_bic or str(e.get("bic", "")).endswith("Tags"))}
    ex_dim_ids = {e["id"] for e in ex.get("elements", []) if e.get("bic") == "OST_Dimensions"}
    tag_ids = {t["id"] for t in tf["tags"]}
    dim_ids = {d["id"] for d in df["dimensions"]}
    print("\n[A] 數量")
    print("    標籤：export_tags %d 個；export_view_2d 的 *Tags 元件 %d 個；兩邊都有 %d、只在 export_tags %d、只在匯出圖面 %d" % (
        len(tag_ids), len(ex_tag_ids), len(tag_ids & ex_tag_ids), len(tag_ids - ex_tag_ids), len(ex_tag_ids - tag_ids)))
    print("    尺寸：export_dimensions %d 個；export_view_2d 的 OST_Dimensions 元件 %d 個；兩邊都有 %d、只在 export_dimensions %d、只在匯出圖面 %d" % (
        len(dim_ids), len(ex_dim_ids), len(dim_ids & ex_dim_ids), len(dim_ids - ex_dim_ids), len(ex_dim_ids - dim_ids)))
    for lbl, a_only, b_only in (("標籤", tag_ids - ex_tag_ids, ex_tag_ids - tag_ids), ("尺寸", dim_ids - ex_dim_ids, ex_dim_ids - dim_ids)):
        if a_only:
            print("    %s只在外掛輸出（前 10）：%s" % (lbl, sorted(a_only)[:10]))
        if b_only:
            print("    %s只在匯出圖面（前 10）：%s" % (lbl, sorted(b_only)[:10]))
    passA = tag_ids == ex_tag_ids and dim_ids == ex_dim_ids
    print("    A：%s" % ("通過" if passA else "未通過（可能是 *Tags 以外的標籤類別或視圖內被裁掉，看上面清單判斷）"))
    ok = ok and passA

    # ---- B. 標籤 ----
    nb = nh = nt = 0
    miss_head, miss_text = [], []
    for t in tf["tags"]:
        ls, ts = own(t["id"])
        if not ls and not ts:
            continue
        nb += 1
        h = uv_ft(t.get("tagHead"))
        xs = [v for p in ls for v in p[0::2]] + [x["p"][0] for x in ts]
        ys = [v for p in ls for v in p[1::2]] + [x["p"][1] for x in ts]
        if h and xs and (min(xs) - a.tol_ft <= h[0] <= max(xs) + a.tol_ft) and (min(ys) - a.tol_ft <= h[1] <= max(ys) + a.tol_ft):
            nh += 1
        else:
            miss_head.append((t["id"], t.get("category"), h, (min(xs), min(ys), max(xs), max(ys)) if xs else None))
        want = norm(t.get("text"))
        got = norm("".join(x.get("s", "") for x in ts))
        if want and want == got:
            nt += 1
        else:
            miss_text.append((t["id"], t.get("category"), t.get("text"), "".join(x.get("s", "") for x in ts)))
    print("\n[B] 標籤（有對上匯出元件的 %d 個）" % nb)
    print("    tagHead 落在匯出線／文字外框（外擴 %.2f ft）內：%d / %d" % (a.tol_ft, nh, nb))
    print("    text 與匯出文字一致：%d / %d" % (nt, nb))
    for m in miss_head[:8]:
        print("      tagHead 未命中 id=%s %s head=%s bbox=%s" % m)
    for m in miss_text[:8]:
        print("      文字不一致 id=%s %s TagText=%r 匯出=%r" % m)
    passB = nb > 0 and nh == nb and nt == nb
    print("    B：%s（tagHead 不一定在文字／框內，未命中不代表錯；請看清單與 schema §28）" % ("通過" if passB else "未通過"))
    ok = ok and passB

    # ---- C. 尺寸 ----
    nc = nd = nv = nvs = 0
    miss_d, miss_v = [], []
    fb_pts, fb_str = [], []   # 退回備援的尺寸 id／（id, 欄位）
    for d in df["dimensions"]:
        ls, ts = own(d["id"])
        if not ls and not ts:
            continue
        nc += 1
        cj = d.get("curve") or {}
        pts = [uv_ft(p) for p in cj.get("points", [])]
        pts = [p for p in pts if p]
        if not pts:
            pts = span_fallback(d)
            if pts:
                fb_pts.append(d["id"])
        if pts:
            worst = max(dist_to_lines(p[0], p[1], ls) for p in pts) if ls else float("inf")
            if worst <= a.tol_ft:
                nd += 1
            else:
                miss_d.append((d["id"], d.get("typeName"), round(worst, 3)))
        else:
            miss_d.append((d["id"], d.get("typeName"), "無 points（curve=%s）" % (d.get("curve"),)))
        # 0.7.10：優先用 valueStringDisplay（依尺寸類型單位格式），沒有（0.7.9 檔）或為 null 才用 valueString
        vals = []   # (預期字串, 來源欄位, 原 valueString)
        for owner in [d] + list(d.get("segments", [])):
            disp, raw = owner.get("valueStringDisplay"), owner.get("valueString")
            if disp:
                vals.append((disp, "valueStringDisplay", raw))
            elif raw:
                vals.append((raw, "valueString", raw))
                fb_str.append((d["id"], "valueStringDisplay 為 null／缺 → 退回 valueString=%r" % raw))
        got = norm("".join(x.get("s", "") for x in ts))
        if vals:
            nvs += 1
            if all(norm(v[0]) in got for v in vals):
                nv += 1
            else:
                miss_v.append((d["id"], [v for v in vals if norm(v[0]) not in got][:4], "".join(x.get("s", "") for x in ts)[:60]))
    print("\n[C] 尺寸（有對上匯出元件的 %d 個）" % nc)
    print("    curve 端點到匯出線最短距離 <= %.2f ft：%d / %d" % (a.tol_ft, nd, nc))
    print("    數值字串（valueStringDisplay，沒有則 valueString；含各段）出現在匯出文字：%d / %d（有數值字串者）" % (nv, nvs))
    if fb_pts:
        print("    備援：%d 個尺寸的 curve 沒有 points，改用 origin／direction／各段推算兩端點（前 10）：%s" % (len(fb_pts), fb_pts[:10]))
    if fb_str:
        print("    退回 valueString 比對的尺寸／各段 %d 筆（valueStringDisplay 為 null 或缺欄位；前 10）：" % len(fb_str))
        for m in fb_str[:10]:
            print("      id=%s %s" % m)
    for m in miss_d[:8]:
        print("      curve 未命中 id=%s type=%s 最遠端點距離=%s ft" % m)
    for m in miss_v[:8]:
        print("      數值字串未命中 id=%s 未命中（預期字串, 來源欄位, 原 valueString）=%s 匯出文字=%r" % m)
    passC = nc > 0 and nd == nc and nv == nvs
    print("    C：%s" % ("通過" if passC else "未通過"))
    ok = ok and passC

    print("\n結論：%s" % ("全部通過" if ok else "有未通過項（見上）"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
