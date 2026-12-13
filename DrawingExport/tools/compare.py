#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""compare.py — 疊圖驗收：逐類別召回率、多畫率、overlay、各類別裁切小圖。

兩種比對模式（測試端永遠是 revit-drawing2d JSON，例如網頁自 3D 切出的圖或本外掛的輸出）：

  A) JSON 對 PDF（Revit 圖紙頁當標準答案）
     python compare.py --ref-pdf sheet.pdf --pdf-bbox 190 350 2545 1500 \\
            --labels-json revit_view.json --test-json web_cut.json --out out/cmp1
     --labels-json：同一視圖由 Revit 外掛匯出的 JSON，只用來「替 PDF 像素標類別」（也用來對位）；
                    省略時改用 --test-json 對位，且只能算「測試端各類別有多少線在 PDF 找得到」，
                    無法算 PDF 端的逐類別召回率。

  B) JSON 對 JSON（兩份同模型座標系的 2D JSON，不需要對位）
     python compare.py --ref-json revit_view.json --test-json web_cut.json --out out/cmp2

比對法（沿用 spike_bimcraft/compare.py）：兩邊各畫成墨跡遮罩 → 取邊緣 → 以容差 tol（像素，預設 1／3／6）互相找：
  recall   ＝ 標準答案的邊緣像素有多少在測試圖邊緣 tol 內
  precision＝ 測試圖的邊緣像素有多少在標準答案邊緣 tol 內；多畫率 extra ＝ 1 - precision
逐類別：
  recall_cat（any）      該類別的標準答案像素，在「測試圖任何類別」找得到的比例
  recall_cat（sameCat）  同上，但只在測試圖「同類別」找
  precision_cat／extra_cat  測試圖該類別的像素，在標準答案找得到／找不到的比例
輸出：overlay.png（標準答案黑、測試紅、重疊紫）、metrics.json、crops/*.png、aligned_test.png。

向量屬性（attrs.py，除位置以外再逐線比；結果在 metrics.json 的 "attributes"，清單在 attr_mismatches.json）：
  配對成功的線段逐項比 線寬（±0.05 mm）／線型（段長序列）／顏色／半色調；標準答案沒配到＝漏畫、測試端沒配到＝多畫。
  填充區比面積 IoU、圖樣名稱（僅 JSON 對 JSON）、前景／背景／填充色。--no-attrs 可關閉。

驗收門檻（--thr-cat 預設 0.90、--thr-all 預設 0.95、--max-extra 預設 0.05；屬性：--max-attr-bad 預設 0.05、--min-fill-iou）不過時 exit code=2。
"""
import argparse
import json
import math
import os
import re
import sys

import cv2
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import render2d as R  # noqa: E402

TOLS = (1, 3, 6)


# ---------------------------------------------------------------- 基礎影像
def edges_of(ink):
    er = cv2.erode(ink, np.ones((3, 3), np.uint8))
    return (ink & (1 - er)).astype(np.uint8)


def dilate(m, tol):
    if tol <= 0:
        return m
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * tol + 1, 2 * tol + 1))
    return cv2.dilate(m, k)


def found_rate(a, b_dil, mask=None):
    """a 的像素中，落在 b_dil 內的比例（mask 內才算）。回傳 (rate, n)。"""
    if mask is not None:
        a = a & mask
    n = int(a.sum())
    if n == 0:
        return None, 0
    return float((a & b_dil).sum()) / n, n


def blur(m, k=5):
    return cv2.GaussianBlur(m.astype(np.float32), (0, 0), k / 2)


def safe_name(s):
    s = re.sub(r"[^A-Za-z0-9_.-]+", "_", s or "none")
    return s.strip("_") or "none"


# ---------------------------------------------------------------- PDF
def pdf_to_gray(pdf, page_no, dpi, bbox_pt):
    import fitz
    doc = fitz.open(pdf)
    page = doc[page_no]
    clip = fitz.Rect(*bbox_pt) if bbox_pt else page.rect
    pm = page.get_pixmap(dpi=int(round(dpi)), clip=clip, colorspace=fitz.csGRAY)
    img = np.frombuffer(pm.samples, np.uint8).reshape(pm.h, pm.w).copy()
    s = dpi / 72.0
    words = []
    for w in page.get_text("words"):
        if clip.intersects(fitz.Rect(w[:4])):
            words.append(((w[0] - clip.x0) * s, (w[1] - clip.y0) * s, (w[2] - clip.x0) * s, (w[3] - clip.y0) * s))
    return img, words


def align(ref_edge, tmpl_ink, sc_lo, sc_hi, sc_step, log):
    """在 ref_edge 中找 tmpl_ink（render 的墨跡）的位置與微小縮放。回傳 (M 2x3, corr, scale)。"""
    Bedge = edges_of(tmpl_ink).astype(np.float32)
    r = blur(ref_edge)
    best = None
    sc = sc_lo
    while sc <= sc_hi + 1e-9:
        Bs = cv2.resize(Bedge, None, fx=sc, fy=sc, interpolation=cv2.INTER_AREA) if abs(sc - 1) > 1e-9 else Bedge
        ys, xs = np.nonzero(Bs > 0.05)
        if len(xs) == 0:
            sc += sc_step
            continue
        t = blur(Bs[ys.min():ys.max() + 1, xs.min():xs.max() + 1])
        img = r
        if t.shape[0] > img.shape[0] or t.shape[1] > img.shape[1]:
            pad_y = max(0, t.shape[0] - img.shape[0])
            pad_x = max(0, t.shape[1] - img.shape[1])
            img = cv2.copyMakeBorder(img, 0, pad_y, 0, pad_x, cv2.BORDER_CONSTANT, value=0)
        res = cv2.matchTemplate(img, t, cv2.TM_CCORR_NORMED)
        _, mx, _, loc = cv2.minMaxLoc(res)
        log("  scale %.3f corr %.4f at %s" % (sc, mx, loc))
        if best is None or mx > best[0]:
            best = (mx, sc, loc[0] - xs.min(), loc[1] - ys.min())
        sc += sc_step
    if best is None:
        raise RuntimeError("對位失敗：render 沒有任何墨跡")
    mx, sc, tx, ty = best
    return np.float32([[sc, 0, tx], [0, sc, ty]]), mx, sc


def warp_ink(ink, M, size_wh):
    w = cv2.warpAffine(ink.astype(np.float32), M, size_wh, flags=cv2.INTER_LINEAR, borderValue=0)
    return (w > 0.15).astype(np.uint8)


# ---------------------------------------------------------------- 主流程
def run(args, log=print):
    out = args.out
    os.makedirs(os.path.join(out, "crops"), exist_ok=True)
    dt = R.load_drawing(args.test_json)
    scale = args.scale or dt["view"].get("scale") or 96
    kw = dict(lw_unit=args.lw_unit, dash_space=args.dash_space, text_space=args.text_space)

    labels = None
    M = None
    words = []
    mode = None
    info = {}

    if args.ref_json:
        mode = "json-json"
        dr = R.load_drawing(args.ref_json)
        bbox = R.data_bbox(dr) if dr["view"].get("cropUv") else R.union_bbox(R.data_bbox(dr), R.data_bbox(dt))  # 有裁切框就只用標準答案的框
        fr = R.Frame(bbox, args.dpi, scale, margin_ft=1.0, ss=args.ss)
        ref_ink = R.render_ink(dr, fr, **kw)
        ref_text_ink = R.render_layer_ink(dr, fr, "(text)", **kw) if dr.get("texts") else np.zeros_like(ref_ink)
        labels = dr
        label_layers = {k: R.render_layer_ink(dr, fr, k, **kw) for k in R.layer_keys(dr)}
        test_all = R.render_ink(dt, fr, **kw)
        test_layers = {k: R.render_layer_ink(dt, fr, k, **kw) for k in R.layer_keys(dt)}
        H, W = ref_ink.shape
        ref_vis = np.where(ref_ink > 0, 0, 255).astype(np.uint8)
        info["frame"] = {"u0": fr.u0, "v1": fr.v1, "k": fr.k}
    else:
        mode = "json-pdf"
        gray, words = pdf_to_gray(args.ref_pdf, args.page, args.dpi, args.pdf_bbox)
        H, W = gray.shape
        ref_ink = (gray < 215).astype(np.uint8)
        ref_vis = gray
        prim = R.load_drawing(args.labels_json) if args.labels_json else dt
        bbox = R.data_bbox(prim)
        fr = R.Frame(bbox, args.dpi, scale, margin_ft=1.0, ss=args.ss)
        prim_ink = R.render_ink(prim, fr, **kw)
        log("對位（%s）..." % ("labels-json" if args.labels_json else "test-json"))
        M, corr, sc = align(edges_of(ref_ink), prim_ink, args.scale_range[0], args.scale_range[1], args.scale_range[2], log)
        info.update({"align_corr": float(corr), "align_scale": float(sc), "align_tx": float(M[0, 2]), "align_ty": float(M[1, 2])})
        log("對位結果 corr=%.4f scale=%.3f tx=%.1f ty=%.1f" % (corr, sc, M[0, 2], M[1, 2]))
        if args.labels_json:
            labels = prim
            label_layers = {k: warp_ink(R.render_layer_ink(prim, fr, k, **kw), M, (W, H)) for k in R.layer_keys(prim)}
            ref_text_ink = warp_ink(R.render_layer_ink(prim, fr, "(text)", **kw), M, (W, H)) if prim.get("texts") else np.zeros((H, W), np.uint8)
        else:
            label_layers = {}
            ref_text_ink = np.zeros((H, W), np.uint8)
        test_all = warp_ink(R.render_ink(dt, fr, **kw), M, (W, H))
        test_layers = {k: warp_ink(R.render_layer_ink(dt, fr, k, **kw), M, (W, H)) for k in R.layer_keys(dt)}

    # 文字遮罩（排除文字像素的「notext」版本）
    tm = np.zeros((H, W), np.uint8)
    for (a, b, c, d) in words:
        tm[max(int(b) - 2, 0):int(d) + 3, max(int(a) - 2, 0):int(c) + 3] = 1
    tm |= dilate(ref_text_ink, 2)
    if "(text)" in test_layers:
        tm |= dilate(test_layers["(text)"], 2)
    notext = (1 - tm).astype(np.uint8)

    ref_e = edges_of(ref_ink)
    test_e = edges_of(test_all)

    metrics = {"mode": mode, "dpi": args.dpi, "scale": scale, "size": [W, H], "tols": list(TOLS)}
    metrics.update(info)
    overall = {}
    for tol in TOLS:
        td, rd = dilate(test_e, tol), dilate(ref_e, tol)
        for label, mk in (("all", None), ("notext", notext)):
            rec, nr = found_rate(ref_e, td, mk)
            pre, nt = found_rate(test_e, rd, mk)
            overall["%s_tol%d" % (label, tol)] = {
                "recall": None if rec is None else round(rec, 4), "ref_px": nr,
                "precision": None if pre is None else round(pre, 4),
                "extra_rate": None if pre is None else round(1 - pre, 4), "test_px": nt}
    metrics["overall"] = overall

    # 逐類別
    tol = args.tol
    td_all = dilate(test_e, tol)
    rd_all = dilate(ref_e, tol)
    cats = {}
    for key in sorted(set(label_layers) | set(test_layers)):
        row = {}
        # 測試端：該類別像素在標準答案找得到的比例
        if key in test_layers:
            tl = edges_of(test_layers[key])
            pre, n = found_rate(tl, rd_all)
            row["test_px"] = n
            row["precision"] = None if pre is None else round(pre, 4)
            row["extra_rate"] = None if pre is None else round(1 - pre, 4)
        # 標準答案端：該類別像素在測試圖找得到
        if key in label_layers:
            la = edges_of(label_layers[key])
            if mode == "json-pdf":
                a = ref_e & dilate(la, args.label_tol)  # 把 PDF 像素分到類別
            else:
                a = la
            rec_any, n = found_rate(a, td_all)
            row["ref_px"] = n
            row["recall_any"] = None if rec_any is None else round(rec_any, 4)
            if key in test_layers:
                rec_same, _ = found_rate(a, dilate(edges_of(test_layers[key]), tol))
                row["recall_sameCat"] = None if rec_same is None else round(rec_same, 4)
            else:
                row["recall_sameCat"] = 0.0 if n else None
        cats[key] = row
    metrics["tol_used"] = tol
    metrics["categories"] = cats

    # 向量屬性（線寬／線型／顏色／半色調／多畫／漏畫／填充）
    attr_lists = None
    if not args.no_attrs:
        try:
            import attrs as A
            t_str = A.strokes_from_json(dt, args.lw_unit)
            if mode == "json-json":
                r_str = A.strokes_from_json(dr, args.lw_unit)
                lab = None
            else:
                Minv = cv2.invertAffineTransform(M)
                sdpi = args.dpi / 72.0
                cx0, cy0 = (args.pdf_bbox[0], args.pdf_bbox[1]) if args.pdf_bbox else (0.0, 0.0)

                def to_uv(x, y):
                    px, py = (x - cx0) * sdpi, (y - cy0) * sdpi
                    fx = Minv[0, 0] * px + Minv[0, 1] * py + Minv[0, 2]
                    fy = Minv[1, 0] * px + Minv[1, 1] * py + Minv[1, 2]
                    u, v = fr.to_model(float(fx), float(fy))
                    return float(u), float(v)
                r_str = A.strokes_from_pdf(args.ref_pdf, args.page, args.pdf_bbox, to_uv)
                lab = A.strokes_from_json(labels, args.lw_unit) if labels is not None else None
            asum, attr_lists = A.compare_strokes(r_str, t_str, scale, tol_mm=args.attr_tol_mm, width_tol_mm=args.width_tol_mm,
                                                 color_tol=args.color_tol, ref_is_pdf=(mode == "json-pdf"), ref_labels=lab, log=log)
            metrics["attributes"] = asum
            with open(os.path.join(out, "attr_mismatches.json"), "w", encoding="utf-8") as f:
                json.dump(A.trim_lists(attr_lists), f, indent=1, ensure_ascii=False)
        except Exception as ex:  # 屬性比對失敗不影響位置驗收，但要明講
            import traceback
            metrics["attributes"] = {"error": "%s: %s" % (type(ex).__name__, ex)}
            log("屬性比對失敗：" + traceback.format_exc())

    # 線類別（cut／projection／...）
    classes = {}
    if dt:
        for cls in ("cut", "projection", "symbol", "annotation", "unknown"):
            flt = R.Filter(classes=[cls], text=False)
            m = R.render_ink(dt, fr, flt, **kw)
            if mode == "json-pdf":
                m = warp_ink(m, M, (W, H))
            if int(m.sum()) == 0:
                continue
            pre, n = found_rate(edges_of(m), rd_all)
            classes[cls] = {"test_px": n, "precision": None if pre is None else round(pre, 4)}
    metrics["test_line_classes"] = classes

    # 輸出影像
    ov = np.full((H, W, 3), 255, np.uint8)
    rm = ref_ink > 0
    tmk = test_all > 0
    ov[tmk] = (0, 0, 255)
    ov[rm & ~tmk] = (0, 0, 0)
    ov[rm & tmk] = (160, 0, 120)
    cv2.imencode(".png", ov)[1].tofile(os.path.join(out, "overlay.png"))
    cv2.imencode(".png", cv2.cvtColor(ref_vis, cv2.COLOR_GRAY2BGR))[1].tofile(os.path.join(out, "ref.png"))
    cv2.imencode(".png", np.where(test_all > 0, 0, 255).astype(np.uint8))[1].tofile(os.path.join(out, "aligned_test.png"))

    # 各類別裁切（取該類別測試像素或標準答案像素最密的視窗）
    win = args.crop
    for idx, key in enumerate(sorted(cats)):
        dens = None
        if key in label_layers:
            dens = edges_of(label_layers[key])
        elif key in test_layers:
            dens = edges_of(test_layers[key])
        if dens is None or int(dens.sum()) < 20:
            continue
        ii = cv2.integral(dens.astype(np.float32))
        best = (-1, 0, 0)
        step = max(16, win // 4)
        for y in range(0, max(1, H - win + 1), step):
            for x in range(0, max(1, W - win + 1), step):
                y2, x2 = min(H, y + win), min(W, x + win)
                s = ii[y2, x2] - ii[y, x2] - ii[y2, x] + ii[y, x]
                if s > best[0]:
                    best = (s, x, y)
        _, x, y = best
        y2, x2 = min(H, y + win), min(W, x + win)
        crop = np.full((y2 - y, x2 - x, 3), 255, np.uint8)
        sub_ref = ref_ink[y:y2, x:x2] > 0
        sub_all = test_all[y:y2, x:x2] > 0
        sub_cat = (test_layers[key][y:y2, x:x2] > 0) if key in test_layers else np.zeros_like(sub_all)
        crop[sub_all] = (230, 160, 100)        # 其他類別：淡藍
        crop[sub_ref & ~sub_all] = (0, 0, 0)   # 只有標準答案有：黑（漏畫）
        crop[sub_cat] = (0, 0, 255)            # 該類別測試線：紅
        crop[sub_ref & sub_cat] = (160, 0, 120)
        crop = cv2.resize(crop, None, fx=2, fy=2, interpolation=cv2.INTER_NEAREST)
        cv2.imencode(".png", crop)[1].tofile(os.path.join(out, "crops", "cat_%02d_%s.png" % (idx, safe_name(key))))
    with open(os.path.join(out, "metrics.json"), "w", encoding="utf-8") as f:
        json.dump(metrics, f, indent=1, ensure_ascii=False)

    # 驗收
    failures = []
    o = metrics["overall"]["notext_tol%d" % tol] if ("notext_tol%d" % tol) in metrics["overall"] else metrics["overall"]["all_tol3"]
    if o["recall"] is not None and o["recall"] < args.thr_all:
        failures.append("overall recall %.3f < %.2f" % (o["recall"], args.thr_all))
    if o["extra_rate"] is not None and o["extra_rate"] > args.max_extra:
        failures.append("overall extra %.3f > %.2f" % (o["extra_rate"], args.max_extra))
    gate_key = "recall_sameCat" if args.gate == "same" else "recall_any"
    for k, row in cats.items():
        r = row.get(gate_key)
        if r is not None and r < args.thr_cat:
            failures.append("category %s %s %.3f < %.2f" % (k, gate_key, r, args.thr_cat))
    at = metrics.get("attributes")
    if at and "rates" in at:
        rt = at["rates"]
        for key in ("missing_rate", "extra_rate", "width_mismatch_rate", "pattern_mismatch_rate", "color_mismatch_rate"):
            v = rt.get(key)
            if v is not None and v > args.max_attr_bad:
                failures.append("attr %s %.3f > %.2f" % (key, v, args.max_attr_bad))
        fs = at.get("fills", {})
        for key in ("pattern_mismatch_rate", "color_mismatch_rate", "missing_rate", "extra_rate"):
            v = fs.get(key)
            if v is not None and v > args.max_attr_bad:
                failures.append("fill %s %.3f > %.2f" % (key, v, args.max_attr_bad))
        if fs.get("iou_mean") is not None and fs["iou_mean"] < (args.min_fill_iou if args.min_fill_iou is not None else (0.90 if mode == "json-json" else 0.80)):
            failures.append("fill iou_mean %.3f below limit" % fs["iou_mean"])
    metrics["failures"] = failures
    metrics["pass"] = not failures
    with open(os.path.join(out, "metrics.json"), "w", encoding="utf-8") as f:
        json.dump(metrics, f, indent=1, ensure_ascii=False)

    log("\n=== %s  tol=%dpx ===" % (mode, tol))
    log("overall(notext)  recall=%s  extra=%s" % (o["recall"], o["extra_rate"]))
    log("%-18s %8s %8s %8s %8s %8s" % ("category", "ref_px", "recall", "sameCat", "test_px", "extra"))
    for k, row in sorted(cats.items()):
        log("%-18s %8s %8s %8s %8s %8s" % (k[:18], row.get("ref_px", "-"), row.get("recall_any", "-"),
                                          row.get("recall_sameCat", "-"), row.get("test_px", "-"), row.get("extra_rate", "-")))
    if at and "rates" in at:
        s_, r_, c_ = at["segments"], at["rates"], at["counts"]
        log("--- 向量屬性（線段 ref=%d test=%d 配對=%d）---" % (s_["ref"], s_["test"], s_["matched"]))
        log("漏畫 %s  多畫 %s  線寬不符 %s(%d/%d)  線型不符 %s(%d/%d)  顏色不符 %s(%d/%d)  半色調不符 %s" % (
            r_["missing_rate"], r_["extra_rate"], r_["width_mismatch_rate"], c_["width_mismatch"], c_["compared"]["width"],
            r_["pattern_mismatch_rate"], c_["pattern_mismatch"], c_["compared"]["pattern"],
            r_["color_mismatch_rate"], c_["color_mismatch"], c_["compared"]["color"], r_["halftone_mismatch_rate"]))
        f_ = at["fills"]
        log("填充 ref=%d test=%d 配對=%d IoU平均=%s 漏填=%d 多填=%d 圖樣不符=%s 顏色不符=%s" % (
            f_["ref_n"], f_["test_n"], f_["matched"], f_["iou_mean"], f_["missing"], f_["extra"],
            f_["pattern_mismatch_rate"], f_["color_mismatch_rate"]))
    elif at:
        log("屬性比對：" + str(at))
    log("PASS" if metrics["pass"] else "FAIL: " + "; ".join(failures))
    return metrics


def main(argv=None):
    ap = argparse.ArgumentParser(description="2D 疊圖驗收：逐類別召回率／多畫率")
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--ref-pdf", help="Revit 圖紙 PDF（標準答案）")
    g.add_argument("--ref-json", help="標準答案 JSON（revit-drawing2d）")
    ap.add_argument("--test-json", required=True, help="測試端 JSON（revit-drawing2d）")
    ap.add_argument("--labels-json", help="（PDF 模式）替 PDF 像素標類別、並用於對位的 JSON")
    ap.add_argument("--page", type=int, default=0)
    ap.add_argument("--pdf-bbox", type=float, nargs=4, metavar=("X0", "Y0", "X1", "Y1"), help="PDF 視埠範圍（點，PDF 座標 y 向下）")
    ap.add_argument("--out", required=True)
    ap.add_argument("--dpi", type=float, default=100)
    ap.add_argument("--scale", type=float, default=None)
    ap.add_argument("--ss", type=int, default=2)
    ap.add_argument("--tol", type=int, default=3, help="逐類別比對容差（像素）")
    ap.add_argument("--label-tol", type=int, default=3, help="（PDF 模式）把 PDF 像素分到類別的容差")
    ap.add_argument("--scale-range", type=float, nargs=3, default=(0.97, 1.03, 0.005), metavar=("LO", "HI", "STEP"))
    ap.add_argument("--lw-unit", default="auto", choices=["auto", "feet", "inch", "mm"])
    ap.add_argument("--dash-space", default="paper", choices=["paper", "model"])
    ap.add_argument("--text-space", default="model", choices=["paper", "model"])
    ap.add_argument("--crop", type=int, default=240, help="各類別裁切視窗邊長（像素）")
    ap.add_argument("--gate", default="any", choices=["any", "same"],
                    help="類別召回率驗收用哪個欄：any＝測試圖任何類別找得到（外觀）；same＝同類別才算（外觀＋類別都對）")
    ap.add_argument("--thr-cat", type=float, default=0.90)
    ap.add_argument("--thr-all", type=float, default=0.95)
    ap.add_argument("--max-extra", type=float, default=0.05)
    ap.add_argument("--no-attrs", action="store_true", help="不做向量屬性比對（線寬／線型／顏色／填充）")
    ap.add_argument("--attr-tol-mm", type=float, default=0.8, help="屬性比對的位置容差（紙面 mm）")
    ap.add_argument("--width-tol-mm", type=float, default=0.05, help="線寬容差（mm）")
    ap.add_argument("--color-tol", type=int, default=8, help="顏色每通道容差（0–255）")
    ap.add_argument("--max-attr-bad", type=float, default=0.05, help="線寬／線型／顏色不符率、漏畫／多畫率上限")
    ap.add_argument("--min-fill-iou", type=float, default=None, help="填充面積 IoU 平均下限（預設 JSON 對 JSON 0.90、JSON 對 PDF 0.80，PDF 對位只到像素精度）")
    a = ap.parse_args(argv)
    m = run(a)
    return 0 if m["pass"] else 2


if __name__ == "__main__":
    sys.exit(main())
