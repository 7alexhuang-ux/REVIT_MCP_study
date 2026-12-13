#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""render2d.py — 把 RevitDrawingExport 的 2D JSON（schema revit-drawing2d）畫成 PNG／SVG。

用途：離線檢視匯出結果，並供 compare.py 做疊圖驗收。座標系統與單位見 docs/schema.md。

用法範例：
  python render2d.py plan.json out.png --dpi 100                # 比例取 JSON 的 view.scale
  python render2d.py plan.json out.png --dpi 150 --scale 96     # 1:96，1 英呎模型 = 1/8 英吋紙
  python render2d.py plan.json out.png --idmap                  # 另存 out_idmap.png + out_idmap.json（像素→元件）
  python render2d.py plan.json out.png --svg out.svg            # 另存 SVG
  python render2d.py plan.json out.png --cats Walls,Doors       # 只畫某些類別
  python render2d.py plan.json out.png --classes cut,projection # 只畫某些線類別
  python render2d.py plan.json out.png --probe 120 340          # 印出像素 (x,y) 對到的元件（需 --idmap）

線寬單位（LineProperties.LineWidth）官方文件未標，預設 --lw-unit auto 依數值大小猜
（<=0.01 視為紙面英呎、<=0.2 視為英吋、否則毫米）；實測後請以 --lw-unit 明確指定。
線型段長（dash）同樣疑為紙面英呎（--dash-space paper）；若實測發現是模型英呎，改 --dash-space model。
"""
import argparse
import json
import math
import os
import sys

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

FT_IN = 12.0


# ---------------------------------------------------------------- 載入與範圍
def load_drawing(path):
    with open(path, encoding="utf-8") as f:
        d = json.load(f)
    if d.get("schema") != "revit-drawing2d":
        raise ValueError("不是 revit-drawing2d JSON：%s" % path)
    return d


def cat_of(d, e):
    """元件索引 → 類別名；-1 或缺值 → '(none)'。"""
    if e is None or e < 0 or e >= len(d["elements"]):
        return "(none)"
    return d["elements"][e].get("cat") or "(none)"


def data_bbox(d, use_crop=False, robust=True):
    """模型座標範圍（英呎）。優先序：
    1. 視圖裁切框 view.cropUv（cropActive 為真時預設採用；use_crop=True 時有框就用）；
    2. 沒有裁切框：robust=True 取全部座標的 1%～99% 分位數再外推 10%（避開 Site 線延伸很遠造成的巨大畫布）；
       robust=False 取全部座標極值（舊行為）。
    schema 註：外掛 JSON 的 cropUv 在視圖沒啟用裁切框時為 null，屆時走分位數。"""
    v = d.get("view") or {}
    a = v.get("cropUv")
    if a and (use_crop or v.get("cropActive")):
        return (a[0], a[1], a[2], a[3])
    xs, ys = [], []
    for l in d["lines"]:
        p = l["p"]
        xs += p[0::2]
        ys += p[1::2]
    for f in d.get("fills", []):
        p = f["p"]
        xs += p[0::2]
        ys += p[1::2]
    for t in d.get("texts", []):
        xs.append(t["p"][0])
        ys.append(t["p"][1])
    if not xs:
        return (0.0, 0.0, 1.0, 1.0)
    if not robust or len(xs) < 50:
        return (min(xs), min(ys), max(xs), max(ys))
    ax, ay = np.asarray(xs), np.asarray(ys)
    x0, x1 = np.percentile(ax, [1, 99])
    y0, y1 = np.percentile(ay, [1, 99])
    px, py = (x1 - x0) * 0.1, (y1 - y0) * 0.1
    return (float(x0 - px), float(y0 - py), float(x1 + px), float(y1 + py))


def union_bbox(a, b):
    return (min(a[0], b[0]), min(a[1], b[1]), max(a[2], b[2]), max(a[3], b[3]))


class Frame:
    """模型座標（英呎）→ 像素。k = 每模型英呎的像素數 = dpi * 12 / scale。ss = 超取樣倍率。"""

    def __init__(self, bbox, dpi, scale, margin_ft=1.0, ss=2, max_px=4000):
        self.dpi = float(dpi)
        self.scale = float(scale)
        self.k = self.dpi * FT_IN / self.scale
        self.ss = int(ss)
        self.u0 = bbox[0] - margin_ft
        self.v1 = bbox[3] + margin_ft
        u1 = bbox[2] + margin_ft
        v0 = bbox[1] - margin_ft
        # 最大像素上限（長邊）：超過就等比例降低 k（dpi 同步降低），避免 Site 線延伸造成數百 GiB 的畫布。
        if max_px:
            longest = max((u1 - self.u0) * self.k, (self.v1 - v0) * self.k)
            if longest > max_px:
                f = max_px / longest
                self.k *= f
                self.dpi *= f
        self.W = max(1, int(math.ceil((u1 - self.u0) * self.k)))
        self.H = max(1, int(math.ceil((self.v1 - v0) * self.k)))

    def xy(self, u, v, ss=None):
        s = self.ss if ss is None else ss
        return ((u - self.u0) * self.k * s, (self.v1 - v) * self.k * s)

    def to_model(self, x, y):
        return (self.u0 + x / self.k, self.v1 - y / self.k)


# ---------------------------------------------------------------- 單位
def detect_lw_unit(d):
    ws = [l["w"] for l in d["lines"] if l.get("w", -1) >= 0]
    if not ws:
        return "feet"
    m = max(ws)
    if m <= 0.01:
        return "feet"
    if m <= 0.2:
        return "inch"
    return "mm"


def lw_to_px(w, unit, dpi):
    if w is None or w < 0:
        return 0.1 / 25.4 * dpi  # 0.1 mm
    if unit == "feet":
        return w * FT_IN * dpi
    if unit == "inch":
        return w * dpi
    return w / 25.4 * dpi


def hex_to_bgr(h, default=(0, 0, 0)):
    if not h or not h.startswith("#") or len(h) != 7:
        return default
    r, g, b = int(h[1:3], 16), int(h[3:5], 16), int(h[5:7], 16)
    return (b, g, r)


# ---------------------------------------------------------------- 虛線
def dash_pieces(pts, dash, min_on):
    """pts: [(x,y)...]（像素）；dash: on/off 交錯長度（像素）；回傳一串折線片段。
    on 長度為 0（Dot）者以 min_on 當點長。"""
    if not dash or sum(dash) <= 1e-9:
        return [pts]
    out = []
    cur = []
    idx = 0
    remain = max(dash[0], min_on) if (len(dash) and dash[0] <= 1e-9) else dash[0]
    on = True
    for i in range(len(pts) - 1):
        x0, y0 = pts[i]
        x1, y1 = pts[i + 1]
        seg = math.hypot(x1 - x0, y1 - y0)
        if seg < 1e-9:
            continue
        ux, uy = (x1 - x0) / seg, (y1 - y0) / seg
        pos = 0.0
        if on and not cur:
            cur = [(x0, y0)]
        while pos < seg - 1e-9:
            step = min(remain, seg - pos)
            nx, ny = x0 + ux * (pos + step), y0 + uy * (pos + step)
            if on:
                if not cur:
                    cur = [(x0 + ux * pos, y0 + uy * pos)]
                cur.append((nx, ny))
            pos += step
            remain -= step
            if remain <= 1e-9:
                if on and cur:
                    out.append(cur)
                    cur = []
                on = not on
                idx = (idx + 1) % len(dash)
                remain = dash[idx]
                if on and remain <= 1e-9:
                    remain = min_on
    if cur and len(cur) >= 2:
        out.append(cur)
    return out


# ---------------------------------------------------------------- 字型
_FONT_CACHE = {}


def find_font(size_px):
    size_px = max(6, int(round(size_px)))
    if size_px in _FONT_CACHE:
        return _FONT_CACHE[size_px]
    cands = [
        "C:/Windows/Fonts/msjh.ttc", "C:/Windows/Fonts/arial.ttf", "C:/Windows/Fonts/segoeui.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    ]
    font = None
    for c in cands:
        if os.path.exists(c):
            try:
                font = ImageFont.truetype(c, size_px)
                break
            except Exception:
                pass
    if font is None:
        font = ImageFont.load_default()
    _FONT_CACHE[size_px] = font
    return font


def draw_text_mask(canvas_L, frame, t, text_space, dpi):
    """把一段文字畫到灰階遮罩（255＝墨）。座標在最終解析度（不超取樣）。"""
    fh = t.get("fh") or t.get("h") or 0.0
    size_px = fh * frame.k if text_space == "model" else fh * FT_IN * dpi
    if size_px < 3:
        size_px = 3
    font = find_font(size_px)
    s = str(t.get("s", ""))
    if not s:
        return
    tmp = Image.new("L", (8, 8))
    bb = ImageDraw.Draw(tmp).textbbox((0, 0), s, font=font)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    S = int(2 * (tw + th) + 16)
    layer = Image.new("L", (S, S), 0)
    ha = (t.get("ha") or "Left").lower()
    va = (t.get("va") or "Bottom").lower()
    ax = 0 if ha == "left" else (tw / 2 if ha == "center" else tw)
    ay = 0 if va == "top" else (th / 2 if va == "middle" else th)
    cx = cy = S // 2
    ImageDraw.Draw(layer).text((cx - ax - bb[0], cy - ay - bb[1]), s, fill=255, font=font)
    ang = math.degrees(math.atan2(t["dir"][1], t["dir"][0]))
    if abs(ang) > 0.01:
        layer = layer.rotate(ang, resample=Image.BICUBIC, center=(cx, cy))
    px, py = frame.xy(t["p"][0], t["p"][1], ss=1)
    x0 = int(round(px)) - cx
    y0 = int(round(py)) - cy
    arr = np.array(layer)
    H, W = canvas_L.shape
    ys0, xs0 = max(0, y0), max(0, x0)
    ys1, xs1 = min(H, y0 + S), min(W, x0 + S)
    if ys1 <= ys0 or xs1 <= xs0:
        return
    sub = arr[ys0 - y0:ys1 - y0, xs0 - x0:xs1 - x0]
    canvas_L[ys0:ys1, xs0:xs1] = np.maximum(canvas_L[ys0:ys1, xs0:xs1], sub)


# ---------------------------------------------------------------- 篩選
class Filter:
    def __init__(self, cats=None, classes=None, text=True, fills=True, lines=True):
        self.cats = set(cats) if cats else None
        self.classes = set(classes) if classes else None
        self.text = text
        self.fills = fills
        self.lines = lines

    def ok_cat(self, d, e):
        return self.cats is None or cat_of(d, e) in self.cats

    def ok_line(self, d, l):
        if not self.lines:
            return False
        if self.classes is not None and l.get("cls", "unknown") not in self.classes:
            return False
        return self.ok_cat(d, l.get("e", -1))


# ---------------------------------------------------------------- 渲染
def render_bgr(d, frame, flt=None, lw_unit="auto", dash_space="paper", text_space="model",
               min_lw_px=1.0, honor_color=True):
    """回傳 BGR uint8 影像（白底）。"""
    flt = flt or Filter()
    if lw_unit == "auto":
        lw_unit = detect_lw_unit(d)
    ss = frame.ss
    big = np.full((frame.H * ss, frame.W * ss, 3), 255, np.uint8)
    pats = d.get("linePatterns", {})

    if flt.fills:
        for f in d.get("fills", []):
            if not flt.ok_cat(d, f.get("e", -1)):
                continue
            pts = np.array([frame.xy(u, v) for u, v in zip(f["p"][0::2], f["p"][1::2])], np.float64)
            col = hex_to_bgr(f.get("c"), (200, 200, 200)) if honor_color else (200, 200, 200)
            cv2.fillPoly(big, [np.round(pts * 16).astype(np.int32)], col, lineType=cv2.LINE_8, shift=4)

    if flt.lines:
        for l in d["lines"]:
            if not flt.ok_line(d, l):
                continue
            pts = [frame.xy(u, v) for u, v in zip(l["p"][0::2], l["p"][1::2])]
            if len(pts) < 2:
                continue
            w_px = max(min_lw_px, lw_to_px(l.get("w", -1), lw_unit, frame.dpi))
            col = hex_to_bgr(l.get("c")) if honor_color else (0, 0, 0)
            pieces = [pts]
            pid = l.get("pat")
            if pid is not None and str(pid) in pats:
                dash = pats[str(pid)].get("dash") or []
                if dash:
                    mul = (FT_IN * frame.dpi * ss) if dash_space == "paper" else (frame.k * ss)
                    pieces = dash_pieces(pts, [x * mul for x in dash], w_px * ss)
            th = max(1, int(round(w_px * ss)))
            for pc in pieces:
                arr = np.round(np.array(pc, np.float64) * 16).astype(np.int32).reshape(-1, 1, 2)
                cv2.polylines(big, [arr], False, col, th, lineType=cv2.LINE_8, shift=4)

    img = cv2.resize(big, (frame.W, frame.H), interpolation=cv2.INTER_AREA) if ss > 1 else big

    if flt.text and d.get("texts"):
        mask = np.zeros((frame.H, frame.W), np.uint8)
        for t in d["texts"]:
            if not flt.ok_cat(d, t.get("e", -1)):
                continue
            try:
                draw_text_mask(mask, frame, t, text_space, frame.dpi)
            except Exception as ex:  # 單一文字失敗不中斷
                sys.stderr.write("text skip: %s\n" % ex)
        a = (mask.astype(np.float32) / 255.0)[..., None]
        img = (img.astype(np.float32) * (1 - a)).astype(np.uint8)
    return img


def ink_from_bgr(img, thr=215):
    g = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY) if img.ndim == 3 else img
    return (g < thr).astype(np.uint8)


def render_ink(d, frame, flt=None, **kw):
    return ink_from_bgr(render_bgr(d, frame, flt, **kw))


def layer_keys(d):
    """JSON 中出現的類別層（含 '(text)'）。"""
    ks = set()
    for l in d["lines"]:
        ks.add(cat_of(d, l.get("e", -1)))
    for f in d.get("fills", []):
        ks.add(cat_of(d, f.get("e", -1)))
    if d.get("texts"):
        ks.add("(text)")
    return sorted(ks)


def render_layer_ink(d, frame, key, **kw):
    """單一類別層的墨跡遮罩。'(text)' 層＝所有文字。"""
    if key == "(text)":
        flt = Filter(lines=False, fills=False, text=True)
    else:
        flt = Filter(cats=[key], text=False)
    return render_ink(d, frame, flt, **kw)


# ---------------------------------------------------------------- ID map
def encode_id(i):
    n = i + 1
    return (n & 255, (n >> 8) & 255, (n >> 16) & 255)  # BGR


def decode_id(bgr):
    b, g, r = int(bgr[0]), int(bgr[1]), int(bgr[2])
    n = (r << 16) | (g << 8) | b
    return n - 1  # -1＝背景


def render_idmap(d, frame, lw_unit="auto", id_width_px=3.0, text_space="model"):
    """每像素 → 元件索引（24-bit，BGR 編碼；背景＝黑＝-1；沒有歸屬元件的線畫 0xFFFFFF）。
    無抗鋸齒、線寬至少 id_width_px，方便抽測點選。"""
    if lw_unit == "auto":
        lw_unit = detect_lw_unit(d)
    img = np.zeros((frame.H, frame.W, 3), np.uint8)
    for f in d.get("fills", []):
        pts = np.array([frame.xy(u, v, ss=1) for u, v in zip(f["p"][0::2], f["p"][1::2])])
        e = f.get("e", -1)
        col = encode_id(e) if e >= 0 else (255, 255, 255)
        cv2.fillPoly(img, [np.round(pts).astype(np.int32)], col, lineType=cv2.LINE_8)
    for l in d["lines"]:
        pts = np.round(np.array([frame.xy(u, v, ss=1) for u, v in zip(l["p"][0::2], l["p"][1::2])])).astype(np.int32)
        if len(pts) < 2:
            continue
        e = l.get("e", -1)
        col = encode_id(e) if e >= 0 else (255, 255, 255)
        w = max(id_width_px, lw_to_px(l.get("w", -1), lw_unit, frame.dpi))
        cv2.polylines(img, [pts.reshape(-1, 1, 2)], False, col, max(1, int(round(w))), lineType=cv2.LINE_8)
    for t in d.get("texts", []):
        e = t.get("e", -1)
        col = encode_id(e) if e >= 0 else (255, 255, 255)
        fh = t.get("fh") or t.get("h") or 0.0
        size = max(3.0, fh * frame.k if text_space == "model" else fh * FT_IN * frame.dpi)
        s = str(t.get("s", ""))
        w_px, h_px = size * 0.6 * max(1, len(s)), size
        ang = math.atan2(t["dir"][1], t["dir"][0])
        px, py = frame.xy(t["p"][0], t["p"][1], ss=1)
        ca, sa = math.cos(ang), math.sin(ang)
        ha = (t.get("ha") or "Left").lower()
        va = (t.get("va") or "Bottom").lower()
        x0 = 0 if ha == "left" else (-w_px / 2 if ha == "center" else -w_px)
        y0 = 0 if va == "bottom" else (-h_px / 2 if va == "middle" else -h_px)  # 文字區往上長（v 向上）
        corners = []
        for (lx, ly) in ((x0, y0), (x0 + w_px, y0), (x0 + w_px, y0 + h_px), (x0, y0 + h_px)):
            # 文字局部（x 沿 dir、y 沿 up）→ 影像（y 向下）
            corners.append((px + lx * ca - ly * sa, py - (lx * sa + ly * ca)))
        cv2.fillPoly(img, [np.round(np.array(corners)).astype(np.int32)], col, lineType=cv2.LINE_8)
    return img


def idmap_legend(d):
    leg = {}
    for e in d["elements"]:
        leg[str(e["i"])] = {"id": e.get("id"), "uid": e.get("uid"), "cat": e.get("cat"),
                            "fam": e.get("fam"), "type": e.get("type")}
    return leg


def probe(idmap, d, x, y):
    n = decode_id(idmap[int(y), int(x)]) + 1
    if n == 0:
        return None  # 背景
    if n == 0xFFFFFF:
        return {"unattributed": True}
    i = n - 1
    return d["elements"][i] if 0 <= i < len(d["elements"]) else None


# ---------------------------------------------------------------- SVG
def write_svg(d, path, scale=None, lw_unit="auto", bbox=None, dash_space="paper"):
    """SVG：單位為「紙面英吋 × 96」像素（1in = 96px）。座標 y 向下。"""
    scale = scale or d["view"].get("scale") or 96
    if lw_unit == "auto":
        lw_unit = detect_lw_unit(d)
    bbox = bbox or data_bbox(d)
    k = FT_IN * 96.0 / scale  # px / ft
    u0, v1 = bbox[0] - 1, bbox[3] + 1
    W, H = (bbox[2] - bbox[0] + 2) * k, (bbox[3] - bbox[1] + 2) * k
    pats = d.get("linePatterns", {})
    out = ['<svg xmlns="http://www.w3.org/2000/svg" width="%.1f" height="%.1f" viewBox="0 0 %.1f %.1f">' % (W, H, W, H),
           '<rect width="100%" height="100%" fill="white"/>']
    for f in d.get("fills", []):
        pts = " ".join("%.2f,%.2f" % ((u - u0) * k, (v1 - v) * k) for u, v in zip(f["p"][0::2], f["p"][1::2]))
        out.append('<polygon points="%s" fill="%s"/>' % (pts, f.get("c") or "#cccccc"))
    for l in d["lines"]:
        pts = " ".join("%.2f,%.2f" % ((u - u0) * k, (v1 - v) * k) for u, v in zip(l["p"][0::2], l["p"][1::2]))
        w = max(0.5, lw_to_px(l.get("w", -1), lw_unit, 96))
        attrs = 'stroke="%s" stroke-width="%.2f" fill="none"' % (l.get("c") or "#000000", w)
        pid = l.get("pat")
        if pid is not None and str(pid) in pats and pats[str(pid)].get("dash"):
            mul = (FT_IN * 96.0) if dash_space == "paper" else k
            attrs += ' stroke-dasharray="%s"' % ",".join("%.2f" % max(x * mul, w if i % 2 == 0 else 0) for i, x in enumerate(pats[str(pid)]["dash"]))
        out.append('<polyline points="%s" %s data-e="%s"/>' % (pts, attrs, l.get("e", -1)))
    for t in d.get("texts", []):
        x, y = (t["p"][0] - u0) * k, (v1 - t["p"][1]) * k
        ang = -math.degrees(math.atan2(t["dir"][1], t["dir"][0]))
        size = max(3.0, (t.get("fh") or t.get("h") or 0.0) * k)
        anchor = {"left": "start", "center": "middle", "right": "end"}.get((t.get("ha") or "left").lower(), "start")
        s = str(t.get("s", "")).replace("&", "&amp;").replace("<", "&lt;")
        out.append('<text x="%.2f" y="%.2f" font-size="%.2f" text-anchor="%s" transform="rotate(%.2f %.2f %.2f)" fill="%s">%s</text>'
                   % (x, y, size, anchor, ang, x, y, t.get("c") or "#000000", s))
    out.append("</svg>")
    with open(path, "w", encoding="utf-8") as f:
        f.write("\n".join(out))


# ---------------------------------------------------------------- CLI
def main(argv=None):
    ap = argparse.ArgumentParser(description="revit-drawing2d JSON → PNG／SVG")
    ap.add_argument("json")
    ap.add_argument("png")
    ap.add_argument("--dpi", type=float, default=100)
    ap.add_argument("--scale", type=float, default=None, help="比例分母（預設取 JSON view.scale）")
    ap.add_argument("--bbox", type=float, nargs=4, metavar=("U0", "V0", "U1", "V1"), help="模型座標範圍（英呎）")
    ap.add_argument("--use-crop", action="store_true", help="強制以視圖裁剪框 view.cropUv 為範圍（預設：cropActive 為真時自動採用，否則用 1%%~99%% 分位數）")
    ap.add_argument("--max-px", type=int, default=4000, help="畫布長邊像素上限（超過等比例降低 dpi），0＝不限")
    ap.add_argument("--margin", type=float, default=1.0, help="邊界（英呎）")
    ap.add_argument("--ss", type=int, default=2, help="超取樣倍率")
    ap.add_argument("--lw-unit", default="auto", choices=["auto", "feet", "inch", "mm"])
    ap.add_argument("--dash-space", default="paper", choices=["paper", "model"])
    ap.add_argument("--text-space", default="model", choices=["paper", "model"])
    ap.add_argument("--cats", default=None, help="只畫這些類別（逗號分隔）")
    ap.add_argument("--classes", default=None, help="只畫這些線類別 cut,projection,symbol,annotation,unknown")
    ap.add_argument("--no-text", action="store_true")
    ap.add_argument("--no-fills", action="store_true")
    ap.add_argument("--mono", action="store_true", help="忽略 JSON 顏色，一律黑")
    ap.add_argument("--idmap", action="store_true", help="另存 <png>_idmap.png 與 <png>_idmap.json")
    ap.add_argument("--svg", default=None)
    ap.add_argument("--probe", type=int, nargs=2, metavar=("X", "Y"), default=None)
    a = ap.parse_args(argv)

    d = load_drawing(a.json)
    scale = a.scale or d["view"].get("scale") or 96
    bbox = tuple(a.bbox) if a.bbox else data_bbox(d, a.use_crop)
    fr = Frame(bbox, a.dpi, scale, a.margin, a.ss, a.max_px)
    flt = Filter(cats=a.cats.split(",") if a.cats else None,
                 classes=a.classes.split(",") if a.classes else None,
                 text=not a.no_text, fills=not a.no_fills)
    img = render_bgr(d, fr, flt, a.lw_unit, a.dash_space, a.text_space, honor_color=not a.mono)
    cv2.imencode(".png", img)[1].tofile(a.png)
    print("wrote %s  %dx%d px  k=%.3f px/ft  scale=1:%g  lw_unit=%s" %
          (a.png, fr.W, fr.H, fr.k, scale, detect_lw_unit(d) if a.lw_unit == "auto" else a.lw_unit))
    base = os.path.splitext(a.png)[0]
    idm = None
    if a.idmap or a.probe:
        idm = render_idmap(d, fr, a.lw_unit, text_space=a.text_space)
        cv2.imencode(".png", idm)[1].tofile(base + "_idmap.png")
        with open(base + "_idmap.json", "w", encoding="utf-8") as f:
            json.dump({"frame": {"u0": fr.u0, "v1": fr.v1, "k": fr.k, "W": fr.W, "H": fr.H},
                       "encoding": "n = R<<16 | G<<8 | B ; element index = n-1 ; 0=background ; 0xFFFFFF=unattributed",
                       "elements": idmap_legend(d)}, f, ensure_ascii=False)
        print("wrote %s_idmap.png / _idmap.json" % base)
    if a.svg:
        write_svg(d, a.svg, scale, a.lw_unit, bbox, a.dash_space)
        print("wrote", a.svg)
    if a.probe:
        x, y = a.probe
        print("probe (%d,%d) ->" % (x, y), json.dumps(probe(idm, d, x, y), ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
