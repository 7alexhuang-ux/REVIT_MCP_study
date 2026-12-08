#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""attrs.py — 向量屬性比對（線寬／線型／顏色／半色調／多畫／漏畫＋填充圖樣／顏色／面積 IoU）。

compare.py 用這個模組做「位置以外」的驗收：
  1. 把兩邊都轉成線段（座標統一成視圖 uv 英呎）：JSON 直接讀；PDF 用 PyMuPDF get_drawings 讀向量。
  2. 沿標準答案線段取樣點，在測試端線段取樣點找容差內、方向相近（|cos|>=0.8）的最近點（cKDTree）；
     一條線段 >= min_frac 的取樣點找到對應，就算「配對成功」，對應線段取得票最多的那條。
  3. 配對成功者逐項比：線寬（預設容差 ±0.05 mm）、線型（段長序列逐段比）、顏色、半色調。
  4. 標準答案沒配到＝漏畫；測試端沒配到＝多畫。
  5. 填充：兩邊多邊形各自點陣化算 IoU，取 IoU 最大者配對；比圖樣名稱與前景／背景顏色。
單位：線寬、線型段長一律換成「紙面毫米」比。PDF 模式無圖樣名稱可比（PDF 只剩線條或純色），會列在 unavailable。
"""
import math
import re

import cv2
import numpy as np
from scipy.spatial import cKDTree

MM_PER_FT = 304.8
PT_TO_MM = 25.4 / 72.0
LIST_CAP = 400


# ---------------------------------------------------------------- 小工具
def hex_rgb(h):
    if not h or not isinstance(h, str) or not h.startswith("#") or len(h) != 7:
        return None
    return (int(h[1:3], 16), int(h[3:5], 16), int(h[5:7], 16))


def rgb_hex(c):
    return "#%02x%02x%02x" % tuple(int(round(max(0.0, min(1.0, x)) * 255)) for x in c[:3])


def color_equal(a, b, tol):
    ra, rb = hex_rgb(a), hex_rgb(b)
    if ra is None or rb is None:
        return True  # 任一邊沒有顏色資訊就不判
    return max(abs(ra[i] - rb[i]) for i in range(3)) <= tol


def dash_equal(a, b):
    """線型是否相同。a、b：on/off 交錯長度（mm），空＝實線。相位忽略；段數要相同，逐段容差 max(15%, 0.15mm)。"""
    sa = [x for x in a] if a and sum(a) > 1e-6 else []
    sb = [x for x in b] if b and sum(b) > 1e-6 else []
    if not sa and not sb:
        return True
    if bool(sa) != bool(sb):
        return False
    if len(sa) != len(sb):
        return False
    for x, y in zip(sa, sb):
        if abs(x - y) > max(0.15 * max(x, y), 0.15):
            return False
    return True


def dash_text(d):
    return "solid" if not d or sum(d) <= 1e-6 else "[" + ",".join("%.2f" % x for x in d) + "]mm"


# ---------------------------------------------------------------- 讀 JSON
def strokes_from_json(d, lw_unit="auto"):
    """revit-drawing2d JSON → {'segs': [...], 'fills': [...]}（uv 英呎）。"""
    unit = lw_unit
    if unit == "auto":
        ws = [l["w"] for l in d["lines"] if l.get("w", -1) >= 0]
        m = max(ws) if ws else 0
        unit = "feet" if m <= 0.01 else ("inch" if m <= 0.2 else "mm")
    f_mm = {"feet": MM_PER_FT, "inch": 25.4, "mm": 1.0}[unit]
    pats = {}
    for k, v in d.get("linePatterns", {}).items():
        if v.get("solid"):
            pats[k] = []
        elif "dashMm" in v:
            pats[k] = list(v["dashMm"])
        else:
            pats[k] = [x * MM_PER_FT for x in v.get("dash", [])]   # 假設段長為紙面英呎
    elems = d.get("elements", [])
    segs = []
    for li, l in enumerate(d["lines"]):
        p = l["p"]
        wmm = l.get("wmm")
        if wmm is None and l.get("w", -1) is not None and l.get("w", -1) >= 0:
            wmm = l["w"] * f_mm
        dash = pats.get(str(l["pat"]), []) if l.get("pat") is not None else []
        e = l.get("e", -1)
        el = elems[e] if (e is not None and 0 <= e < len(elems)) else {}
        for i in range(len(p) // 2 - 1):
            x0, y0, x1, y1 = p[2 * i], p[2 * i + 1], p[2 * i + 2], p[2 * i + 3]
            if math.hypot(x1 - x0, y1 - y0) < 1e-9:
                continue
            segs.append({"line": li, "p0": (x0, y0), "p1": (x1, y1), "wmm": wmm, "color": l.get("c"), "dash": dash,
                         "ht": bool(l.get("ht")), "cls": l.get("cls"), "pen": l.get("pen"),
                         "elem": el.get("id"), "cat": el.get("cat"), "src": l.get("src")})
    fp_names = {k: v.get("name") for k, v in d.get("fillPatterns", {}).items()}
    fills = []
    for fi, f in enumerate(d.get("fills", [])):
        p = f["p"]
        poly = np.array(list(zip(p[0::2], p[1::2])), np.float64)
        if len(poly) < 3:
            continue
        e = f.get("e", -1)
        el = elems[e] if (e is not None and 0 <= e < len(elems)) else {}
        fills.append({"idx": fi, "poly": poly, "color": f.get("c"),
                      "fgName": fp_names.get(str(f.get("fgPattern"))) if f.get("fgPattern") is not None else None,
                      "fgColor": f.get("fgColor"), "bgName": fp_names.get(str(f.get("bgPattern"))) if f.get("bgPattern") is not None else None,
                      "bgColor": f.get("bgColor"), "elem": el.get("id"), "cat": el.get("cat"), "styleSource": f.get("styleSource")})
    return {"segs": segs, "fills": fills}


# ---------------------------------------------------------------- 讀 PDF
def _bezier(p0, c1, c2, p1, n=8):
    out = []
    for i in range(n + 1):
        t = i / n
        a, b, c, d = (1 - t) ** 3, 3 * (1 - t) ** 2 * t, 3 * (1 - t) * t * t, t ** 3
        out.append((a * p0.x + b * c1.x + c * c2.x + d * p1.x, a * p0.y + b * c1.y + c * c2.y + d * p1.y))
    return out


def _parse_dashes(s):
    if not s:
        return []
    m = re.search(r"\[(.*?)\]", s)
    if not m:
        return []
    return [float(x) for x in re.findall(r"[0-9.]+", m.group(1))]


def strokes_from_pdf(pdf, page_no, clip_pt, to_uv):
    """PDF 向量 → 同 strokes_from_json 的結構。to_uv(x_pt, y_pt) → (u, v)。clip_pt＝(x0,y0,x1,y1) 只收範圍內的線。"""
    import fitz
    doc = fitz.open(pdf)
    page = doc[page_no]
    clip = fitz.Rect(*clip_pt) if clip_pt else page.rect

    def inside(pt):
        return clip.x0 - 1 <= pt[0] <= clip.x1 + 1 and clip.y0 - 1 <= pt[1] <= clip.y1 + 1

    segs, fills = [], []
    for path in page.get_drawings():
        typ = path.get("type") or ""
        polylines = []   # 每個 item 一條短折線（供描邊用）
        outline = []     # 連續點（供填充用）
        for it in path["items"]:
            op = it[0]
            if op == "l":
                pl = [(it[1].x, it[1].y), (it[2].x, it[2].y)]
            elif op == "c":
                pl = _bezier(it[1], it[2], it[3], it[4])
            elif op == "re":
                r = it[1]
                pl = [(r.x0, r.y0), (r.x1, r.y0), (r.x1, r.y1), (r.x0, r.y1), (r.x0, r.y0)]
            elif op == "qu":
                q = it[1]
                pl = [(q.ul.x, q.ul.y), (q.ur.x, q.ur.y), (q.lr.x, q.lr.y), (q.ll.x, q.ll.y), (q.ul.x, q.ul.y)]
            else:
                continue
            polylines.append(pl)
            outline.extend(pl)
        if not polylines or not any(inside(p) for pl in polylines for p in pl):
            continue
        if "s" in typ:
            col = path.get("color")
            width = path.get("width")
            dash = [x * PT_TO_MM for x in _parse_dashes(path.get("dashes"))]
            hexc = rgb_hex(col) if col else None
            for pl in polylines:
                for a, b in zip(pl[:-1], pl[1:]):
                    if not (inside(a) or inside(b)):
                        continue
                    u0, v0 = to_uv(*a)
                    u1, v1 = to_uv(*b)
                    if math.hypot(u1 - u0, v1 - v0) < 1e-9:
                        continue
                    segs.append({"line": len(segs), "p0": (u0, v0), "p1": (u1, v1),
                                 "wmm": (width * PT_TO_MM) if width is not None else None, "color": hexc, "dash": dash,
                                 "ht": False, "cls": None, "pen": None, "elem": None, "cat": None, "src": "pdf"})
        if "f" in typ and path.get("fill") is not None:
            fc = rgb_hex(path["fill"])
            if fc.lower() == "#ffffff" or len(outline) < 3:
                continue
            poly = np.array([to_uv(*p) for p in outline], np.float64)
            fills.append({"idx": len(fills), "poly": poly, "color": fc, "fgName": None, "fgColor": None, "bgName": None,
                          "bgColor": None, "elem": None, "cat": None, "styleSource": None})
    doc.close()
    return {"segs": segs, "fills": fills}


# ---------------------------------------------------------------- 比對
def _sample(segs, spacing):
    pts, owner, offs = [], [], [0]
    for i, s in enumerate(segs):
        L = math.hypot(s["p1"][0] - s["p0"][0], s["p1"][1] - s["p0"][1])
        n = max(2, min(400, int(math.ceil(L / spacing)) + 1))
        t = np.linspace(0, 1, n)
        pts.append(np.stack([s["p0"][0] + (s["p1"][0] - s["p0"][0]) * t, s["p0"][1] + (s["p1"][1] - s["p0"][1]) * t], 1))
        owner.extend([i] * n)
        offs.append(offs[-1] + n)
    if not pts:
        return np.zeros((0, 2)), np.zeros(0, int), offs
    return np.vstack(pts), np.array(owner, int), offs


def _dirs(segs):
    d = np.array([[s["p1"][0] - s["p0"][0], s["p1"][1] - s["p0"][1]] for s in segs], np.float64).reshape(-1, 2)
    n = np.linalg.norm(d, axis=1, keepdims=True)
    n[n == 0] = 1
    return d / n


def match_segments(A, B, tol, spacing, min_cos=0.8):
    """A 每條線段 → (找到比例 frac, 票最多的 B 線段索引 best)。"""
    nA = len(A)
    frac = np.zeros(nA)
    best = np.full(nA, -1, int)
    if nA == 0 or len(B) == 0:
        return frac, best
    ap, ao, aoffs = _sample(A, spacing)
    bp, bo, _ = _sample(B, spacing)
    dA, dB = _dirs(A), _dirs(B)
    K = min(8, len(bp))
    tree = cKDTree(bp)
    dist, idx = tree.query(ap, k=K, distance_upper_bound=tol)
    if K == 1:
        dist, idx = dist[:, None], idx[:, None]
    ok = np.isfinite(dist)
    idx2 = np.where(ok, idx, 0)
    owners = bo[idx2]
    cos = np.abs(np.einsum("ij,ikj->ik", dA[ao], dB[owners]))
    valid = ok & (cos >= min_cos)
    first = np.argmax(valid, axis=1)
    has = valid[np.arange(len(ap)), first]
    pick = owners[np.arange(len(ap)), first]
    for i in range(nA):
        a, b = aoffs[i], aoffs[i + 1]
        h = has[a:b]
        frac[i] = float(h.sum()) / max(1, b - a)
        if h.any():
            best[i] = int(np.bincount(pick[a:b][h]).argmax())
    return frac, best


def _seglen(s):
    return math.hypot(s["p1"][0] - s["p0"][0], s["p1"][1] - s["p0"][1])


def _mid(s):
    return [round((s["p0"][0] + s["p1"][0]) / 2, 3), round((s["p0"][1] + s["p1"][1]) / 2, 3)]


def _pub(s):
    return {"wmm": None if s["wmm"] is None else round(s["wmm"], 4), "color": s["color"], "dash": dash_text(s["dash"]),
            "ht": s["ht"], "cls": s["cls"], "pen": s["pen"], "cat": s["cat"], "elem": s["elem"]}


def poly_iou(a, b, k):
    """兩多邊形（uv 英呎）的 IoU，點陣化 k px/ft。"""
    x0 = min(a[:, 0].min(), b[:, 0].min()); x1 = max(a[:, 0].max(), b[:, 0].max())
    y0 = min(a[:, 1].min(), b[:, 1].min()); y1 = max(a[:, 1].max(), b[:, 1].max())
    kk = k
    while (x1 - x0) * kk > 3000 or (y1 - y0) * kk > 3000:
        kk *= 0.5
    W = max(2, int(math.ceil((x1 - x0) * kk)) + 2)
    H = max(2, int(math.ceil((y1 - y0) * kk)) + 2)

    def mask(p):
        m = np.zeros((H, W), np.uint8)
        pts = np.stack([(p[:, 0] - x0) * kk, (y1 - p[:, 1]) * kk], 1)
        cv2.fillPoly(m, [np.round(pts).astype(np.int32)], 1)
        return m
    ma, mb = mask(a), mask(b)
    u = int((ma | mb).sum())
    return float((ma & mb).sum()) / u if u else 0.0, float(ma.sum()) / (kk * kk), float(mb.sum()) / (kk * kk)


def _bbox(p):
    return p[:, 0].min(), p[:, 1].min(), p[:, 0].max(), p[:, 1].max()


def compare_fills(ref, test, scale, color_tol, iou_min=0.5, log=print):
    out = {"ref_n": len(ref), "test_n": len(test)}
    lists = {"fill_missing": [], "fill_extra": [], "fill_iou_low": [], "fill_pattern_mismatch": [], "fill_color_mismatch": []}
    k = 100.0 * 12 / scale   # 100 dpi 紙面
    k = max(k, 8.0)
    used = set()
    ious, pat_bad, col_bad, matched = [], 0, 0, 0
    pat_cmp = 0
    for r in ref:
        rb = _bbox(r["poly"])
        best, bi = 0.0, -1
        for j, t in enumerate(test):
            tb = _bbox(t["poly"])
            if tb[0] > rb[2] or tb[2] < rb[0] or tb[1] > rb[3] or tb[3] < rb[1]:
                continue
            iou, _, _ = poly_iou(r["poly"], t["poly"], k)
            if iou > best:
                best, bi = iou, j
        if bi < 0 or best < iou_min:
            lists["fill_missing"].append({"ref": r["idx"], "cat": r["cat"], "elem": r["elem"], "bestIoU": round(best, 3), "bbox": [round(x, 2) for x in rb]})
            continue
        matched += 1
        used.add(bi)
        t = test[bi]
        ious.append(best)
        if best < 0.9:
            lists["fill_iou_low"].append({"ref": r["idx"], "test": t["idx"], "iou": round(best, 3), "cat": r["cat"]})
        # 圖樣名稱（兩邊都有才比）
        if r["fgName"] is not None and t["fgName"] is not None:
            pat_cmp += 1
            if (r["fgName"] or "").strip().lower() != (t["fgName"] or "").strip().lower() or \
               (r["bgName"] or "") != (t["bgName"] or ""):
                pat_bad += 1
                lists["fill_pattern_mismatch"].append({"ref": r["idx"], "test": t["idx"], "refPattern": [r["fgName"], r["bgName"]],
                                                       "testPattern": [t["fgName"], t["bgName"]], "cat": r["cat"]})
        # 顏色：前景、背景、填充色，雙方都有值的才比
        bad = []
        for key in ("fgColor", "bgColor", "color"):
            if r[key] and t[key] and not color_equal(r[key], t[key], color_tol):
                bad.append("%s %s≠%s" % (key, r[key], t[key]))
        if bad:
            col_bad += 1
            lists["fill_color_mismatch"].append({"ref": r["idx"], "test": t["idx"], "diff": bad, "cat": r["cat"]})
    for j, t in enumerate(test):
        if j not in used:
            tb = _bbox(t["poly"])
            lists["fill_extra"].append({"test": t["idx"], "cat": t["cat"], "elem": t["elem"], "bbox": [round(x, 2) for x in tb]})
    out.update({
        "matched": matched,
        "missing": len(lists["fill_missing"]), "extra": len(lists["fill_extra"]),
        "iou_mean": None if not ious else round(float(np.mean(ious)), 4),
        "iou_min": None if not ious else round(float(np.min(ious)), 4),
        "iou_below_0.9": len(lists["fill_iou_low"]),
        "pattern_compared": pat_cmp, "pattern_mismatch": pat_bad,
        "pattern_mismatch_rate": None if pat_cmp == 0 else round(pat_bad / pat_cmp, 4),
        "color_mismatch": col_bad,
        "color_mismatch_rate": None if matched == 0 else round(col_bad / matched, 4),
        "missing_rate": None if not ref else round(len(lists["fill_missing"]) / len(ref), 4),
        "extra_rate": None if not test else round(len(lists["fill_extra"]) / len(test), 4),
    })
    return out, lists


def compare_strokes(ref, test, scale, tol_mm=0.6, width_tol_mm=0.05, color_tol=8, min_frac=0.6, spacing_mm=0.8,
                    ref_is_pdf=False, ref_labels=None, log=print):
    """主函式。ref／test＝strokes_from_*() 的結果。回傳 (summary dict, lists dict)。"""
    ft_per_mm = scale / MM_PER_FT          # 紙面 1 mm ＝ 模型 scale/304.8 英呎
    tol, spacing = tol_mm * ft_per_mm, spacing_mm * ft_per_mm
    R, T = ref["segs"], test["segs"]
    fr_rt, best_rt = match_segments(R, T, tol, spacing)
    fr_tr, _ = match_segments(T, R, tol, spacing)
    # PDF 模式：用 labels-json 替 PDF 線段補類別／元件
    tags = None
    if ref_is_pdf and ref_labels and ref_labels["segs"]:
        _, tags = match_segments(R, ref_labels["segs"], tol, spacing)

    def ref_cat(i):
        s = R[i]
        if s["cat"] is not None:
            return s["cat"]
        if tags is not None and tags[i] >= 0:
            return ref_labels["segs"][tags[i]]["cat"]
        return "(pdf)"

    lists = {k: [] for k in ("width_mismatch", "pattern_mismatch", "color_mismatch", "halftone_mismatch", "missing", "extra")}
    # 以「來源折線」彙整清單：key=(kind, 折線索引)
    agg = {k: {} for k in lists}

    def add(kind, side, seg, other, cat, extra=None):
        key = seg["line"]
        a = agg[kind].get(key)
        if a is None:
            a = {"side": side, "line": seg["line"], "cat": cat, "elem": seg["elem"], "cls": seg["cls"], "segments": 0, "length_ft": 0.0,
                 "at": _mid(seg), "ref": None, "test": None}
            a["ref" if side == "ref" else "test"] = _pub(seg)
            if other is not None:
                a["test" if side == "ref" else "ref"] = _pub(other)
            if extra:
                a.update(extra)
            agg[kind][key] = a
        a["segments"] += 1
        a["length_ft"] = round(a["length_ft"] + _seglen(seg), 3)

    cnt = {"width": 0, "pattern": 0, "color": 0, "halftone": 0}
    cmpn = {"width": 0, "pattern": 0, "color": 0, "halftone": 0}
    ln = {"width": 0.0, "pattern": 0.0, "color": 0.0, "halftone": 0.0}
    lcmp = {"width": 0.0, "pattern": 0.0, "color": 0.0, "halftone": 0.0}
    cat_stats = {}

    def cs(cat):
        return cat_stats.setdefault(cat or "(none)", {"ref_segs": 0, "matched": 0, "missing": 0, "extra": 0, "width_bad": 0,
                                                       "pattern_bad": 0, "color_bad": 0, "halftone_bad": 0})
    matched = 0
    ref_len = sum(_seglen(s) for s in R)
    test_len = sum(_seglen(s) for s in T)
    matched_len = 0.0
    for i, s in enumerate(R):
        cat = ref_cat(i)
        c = cs(cat)
        c["ref_segs"] += 1
        L = _seglen(s)
        if fr_rt[i] < min_frac or best_rt[i] < 0:
            c["missing"] += 1
            add("missing", "ref", s, None, cat)
            continue
        t = T[best_rt[i]]
        matched += 1
        matched_len += L
        c["matched"] += 1
        # 線寬
        if s["wmm"] is not None and t["wmm"] is not None:
            cmpn["width"] += 1; lcmp["width"] += L
            if abs(s["wmm"] - t["wmm"]) > width_tol_mm:
                cnt["width"] += 1; ln["width"] += L; c["width_bad"] += 1
                add("width_mismatch", "ref", s, t, cat, {"diff_mm": round(t["wmm"] - s["wmm"], 4)})
        # 線型
        cmpn["pattern"] += 1; lcmp["pattern"] += L
        if not dash_equal(s["dash"], t["dash"]):
            cnt["pattern"] += 1; ln["pattern"] += L; c["pattern_bad"] += 1
            add("pattern_mismatch", "ref", s, t, cat)
        # 顏色
        if s["color"] and t["color"]:
            cmpn["color"] += 1; lcmp["color"] += L
            if not color_equal(s["color"], t["color"], color_tol):
                cnt["color"] += 1; ln["color"] += L; c["color_bad"] += 1
                add("color_mismatch", "ref", s, t, cat)
        # 半色調（PDF 沒有旗標，不比）
        if not ref_is_pdf:
            cmpn["halftone"] += 1; lcmp["halftone"] += L
            if bool(s["ht"]) != bool(t["ht"]):
                cnt["halftone"] += 1; ln["halftone"] += L; c["halftone_bad"] += 1
                add("halftone_mismatch", "ref", s, t, cat)
    extra = 0
    extra_len = 0.0
    for j, s in enumerate(T):
        if fr_tr[j] < min_frac:
            extra += 1
            extra_len += _seglen(s)
            cs(s["cat"])["extra"] += 1
            add("extra", "test", s, None, s["cat"])

    def rate(n, d):
        return None if d == 0 else round(n / d, 4)

    for k in lists:
        items = sorted(agg[k].values(), key=lambda a: -a["length_ft"])
        lists[k] = items
    summary = {
        "tolerances": {"position_mm": tol_mm, "width_mm": width_tol_mm, "color_rgb": color_tol, "min_fraction": min_frac,
                       "position_ft": round(tol, 4), "paper_scale": scale},
        "segments": {"ref": len(R), "test": len(T), "matched": matched, "missing": len(R) - matched, "extra": extra,
                     "ref_length_ft": round(ref_len, 2), "test_length_ft": round(test_len, 2)},
        "rates": {
            "recall_segments": rate(matched, len(R)), "recall_length": rate(matched_len, ref_len),
            "missing_rate": rate(len(R) - matched, len(R)), "missing_rate_length": rate(ref_len - matched_len, ref_len),
            "extra_rate": rate(extra, len(T)), "extra_rate_length": rate(extra_len, test_len),
            "width_mismatch_rate": rate(cnt["width"], cmpn["width"]), "width_mismatch_rate_length": rate(ln["width"], lcmp["width"]),
            "pattern_mismatch_rate": rate(cnt["pattern"], cmpn["pattern"]), "pattern_mismatch_rate_length": rate(ln["pattern"], lcmp["pattern"]),
            "color_mismatch_rate": rate(cnt["color"], cmpn["color"]), "color_mismatch_rate_length": rate(ln["color"], lcmp["color"]),
            "halftone_mismatch_rate": rate(cnt["halftone"], cmpn["halftone"]),
        },
        "counts": {"width_mismatch": cnt["width"], "pattern_mismatch": cnt["pattern"], "color_mismatch": cnt["color"],
                   "halftone_mismatch": cnt["halftone"], "compared": cmpn},
        "by_category": cat_stats,
        "list_sizes": {k: len(v) for k, v in lists.items()},
    }
    unavailable = []
    if ref_is_pdf:
        unavailable.append("PDF 標準答案：沒有線型名稱（只有段長）、沒有筆號、沒有半色調旗標、沒有填充圖樣名稱；線寬／線型／顏色用向量值比。")
    summary["unavailable"] = unavailable

    fsum, flists = compare_fills(ref["fills"], test["fills"], scale, color_tol, log=log)
    if ref_is_pdf:
        fsum["pattern_note"] = "PDF 沒有填充圖樣名稱，只比面積 IoU 與純色"
    summary["fills"] = fsum
    lists.update(flists)
    return summary, lists


def trim_lists(lists):
    out = {}
    for k, v in lists.items():
        out[k] = {"count": len(v), "items": v[:LIST_CAP]}
    return out
