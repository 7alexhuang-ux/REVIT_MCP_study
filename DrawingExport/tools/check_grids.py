#!/usr/bin/env python3
"""check_grids.py（0.7.8）

核對兩件事（主線部署 0.7.7 後用）：
  A. export_view_2d（0.7.7 重匯）的軸號圓座標是否已修好：圓心＝同元件的軸號文字位置、半徑約 2 ft（1/4" Bubble × 比例 96）、落在裁切框內。
  B. export_grids 的資料是否與匯出圖面互相吻合：由 viewPathUv＋bubbleEnd0/1 算出的軸號圓心，應落在匯出圖面某個軸號圓的圓心上
     （同時驗證「viewPath 起點＝End0」的假設與 head.radiusPaperMm）。

用法：
  python DrawingExport/tools/check_grids.py <grids.json> <export_view_2d.json> [--tol-ft 0.5]

grids.json＝export_grids 的輸出（公尺）；export_view_2d.json＝同一個視圖、0.7.7 重匯的輸出（視圖座標英呎）。
0.7.8：viewPath 改取 GetCurvesInView(ViewSpecific)（0.7.7 的 Model 曲線每端少 8 ft），且沒有 Grid Head 符號的類型（Dimension Reference）不再報軸號圓。
離線核對 0.7.7 的舊 grids.json 時（exporter 版本 < 0.7.8）自動改用 viewSpecificPath（以 viewPathUv 與 viewPath 的起點差換成視圖座標，僅適用平移座標系），
並略過沒有 Grid Head 符號的 Grid（舊檔的 bubbleEnd 旗標沒排除它）；輸出會標「舊檔模式」。
結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格（例如匯出檔不是 0.7.7）。
"""
import argparse
import json
import math
import sys

FT = 0.3048


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def circle_of(pts):
    xs = pts[0::2]
    ys = pts[1::2]
    cx = (max(xs) + min(xs)) / 2
    cy = (max(ys) + min(ys)) / 2
    r = ((max(xs) - min(xs)) + (max(ys) - min(ys))) / 4
    return cx, cy, r


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("grids")
    ap.add_argument("export")
    ap.add_argument("--tol-ft", type=float, default=0.5)
    a = ap.parse_args()
    gf = load(a.grids)
    ex = load(a.export)
    ok = True

    view = ex.get("view", {})
    fix = view.get("annotationSymbolCoordFix")
    print("匯出檔：", ex.get("exporter"), " view=", view.get("name"), " scale=1:%s" % view.get("scale"), " annotationSymbolCoordFix=", fix,
          " annotationSymbolPoints=", ex.get("stats", {}).get("annotationSymbolPoints"))
    if not fix:
        print("匯出檔沒有 view.annotationSymbolCoordFix：不是 0.7.7 的匯出，座標修正不適用。")
        return 2
    crop = view.get("cropUv")
    elems = {e["i"]: e for e in ex.get("elements", [])}
    texts_by_el = {}
    for t in ex.get("texts", []):
        texts_by_el.setdefault(t["e"], []).append(t)
    circles = []   # (cx, cy, r, elemIndex)
    for l in ex.get("lines", []):
        e = elems.get(l["e"])
        if not e or e.get("bic") != "OST_Grids":
            continue
        pts = l["p"]
        if l.get("src") == "poly" and len(pts) == 26:
            cx, cy, r = circle_of(pts)
            circles.append((cx, cy, r, l["e"]))

    # ---- A. 圓心＝文字位置、半徑、裁切框 ----
    inside = 0
    textHit = 0
    radii = []
    for cx, cy, r, ei in circles:
        radii.append(r)
        if crop and crop[0] <= cx <= crop[2] and crop[1] <= cy <= crop[3]:
            inside += 1
        ts = texts_by_el.get(ei, [])
        if ts and min(math.hypot(cx - t["p"][0], cy - t["p"][1]) for t in ts) <= a.tol_ft:
            textHit += 1
    n = len(circles)
    rmed = sorted(radii)[len(radii) // 2] if radii else float("nan")
    print("\n[A] 軸號圓（Grids 類別、13 點 poly）：%d 個" % n)
    print("    落在裁切框內：%d / %d" % (inside, n))
    print("    圓心與同元件文字位置相距 <= %.2f ft：%d / %d" % (a.tol_ft, textHit, n))
    print("    半徑中位數：%.3f ft（預期約 2.0 ft＝1/4\" Bubble × 96）" % rmed)
    passA = n > 0 and inside == n and textHit == n and abs(rmed - 2.0) <= 0.2
    print("    A：%s" % ("通過" if passA else "未通過"))
    ok = ok and passA

    # ---- B. export_grids vs 匯出圖面的軸號圓 ----
    scale = float(view.get("scale") or gf.get("view", {}).get("scale") or 96)
    head = gf.get("head", {})
    rpm = head.get("radiusPaperMm")
    if rpm is None:
        print("\n[B] export_grids 沒有 head.radiusPaperMm（null），無法驗證圓心位置。")
        ok = False
        passB = False
    else:
        r_m = rpm / 1000.0 * scale
        expected = []
        gver = str(gf.get("source", {}).get("exporter", ""))
        legacy = gver.endswith("0.7.7") or gver.endswith("0.7.6")
        if legacy:
            print("    （舊檔模式：grids.json 是 %s；改用 viewSpecificPath，並略過沒有 Grid Head 符號的 Grid）" % gver)
        for g in gf.get("grids", []):
            path = g.get("viewPathUv")
            if legacy:
                vs, vp = g.get("viewSpecificPath"), g.get("viewPath")
                if not (vs and vp and path and len(vs) >= 4):
                    continue
                dx0, dy0 = path[0] - vp[0], path[1] - vp[1]
                path = [v + (dx0 if i % 2 == 0 else dy0) for i, v in enumerate(vs)]
                if not (g.get("head") or {}).get("symbolId"):
                    continue
            if not path or len(path) < 4:
                continue
            for end, flag in ((0, g.get("bubbleEnd0")), (1, g.get("bubbleEnd1"))):
                if not flag:
                    continue
                if end == 0:
                    ax, ay, bx, by = path[0], path[1], path[2], path[3]
                else:
                    ax, ay, bx, by = path[-2], path[-1], path[-4], path[-3]
                dx, dy = ax - bx, ay - by
                ln = math.hypot(dx, dy)
                if ln < 1e-9:
                    continue
                expected.append((g.get("name"), end, (ax + dx / ln * r_m) / FT, (ay + dy / ln * r_m) / FT))
        hit = 0
        miss = []
        for name, end, ex_, ey_ in expected:
            d = min((math.hypot(ex_ - cx, ey_ - cy) for cx, cy, r, ei in circles), default=1e9)
            if d <= a.tol_ft:
                hit += 1
            else:
                miss.append((name, end, round(d, 2)))
        gstats = gf.get("stats", {})
        print("\n[B] export_grids：grids=%s withViewPath=%s bubbleEnd0=%s bubbleEnd1=%s" % (
            gstats.get("grids"), gstats.get("withViewPath"), gstats.get("bubbleEnd0"), gstats.get("bubbleEnd1")))
        print("    由 viewPathUv＋bubbleEnd 算出的軸號圓心 %d 個；落在匯出圖面圓心 <= %.2f ft 內：%d" % (len(expected), a.tol_ft, hit))
        if miss:
            print("    未命中（名稱, 端, 最近距離 ft）：", miss[:12])
        passB = len(expected) > 0 and hit == len(expected) and len(expected) == n
        print("    圖面圓數 %d vs 算出圓數 %d：%s" % (n, len(expected), "一致" if n == len(expected) else "不一致"))
        print("    B：%s" % ("通過" if passB else "未通過"))
        ok = ok and passB
    print("\n結論：%s" % ("全部通過" if ok else "有未通過項（見上）"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
