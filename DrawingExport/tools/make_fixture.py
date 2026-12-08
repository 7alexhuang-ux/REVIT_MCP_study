#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""make_fixture.py — 產生離線測試用的假資料（不需 Revit）。

輸出到 fixtures/：
  plan_ref.json   模擬「Revit 標準答案」的 export_view_2d 輸出（小平面：牆、門含弧、窗、尺寸、軸線、房間標籤、家具）
  plan_test.json  模擬「網頁從 3D 切出的圖」：少一組窗、少軸號文字、多一條家具線、門弧位置略偏
  fake_revit.pdf  把 plan_ref.json 以向量畫進一頁 PDF（偏移 + 外框雜訊 + 圖框文字），模擬 Revit 匯出的圖紙頁
注意：座標單位英呎、比例 1:96；線寬以「紙面英呎」記（0.0016 ft ≈ 0.5 mm）。
"""
import json
import math
import os
import sys

import fitz  # PyMuPDF

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "fixtures")

SCALE = 96
W_CUT, W_PROJ, W_THIN, W_ANNO = 0.0016, 0.0006, 0.0003, 0.0004


def _pat(name, dash):
    return {"name": name, "solid": False, "dash": dash, "dashMm": [round(x * 304.8, 4) for x in dash],
            "raw": ["seg:%s" % x for x in dash]}


PATTERNS = {"11": _pat("Dash", [0.012, 0.006]), "12": _pat("Dash dot", [0.012, 0.003, 0.0005, 0.003])}
FILL_PATTERNS = {
    "21": {"name": "Diagonal crosshatch", "target": "Drafting", "solid": False,
           "grids": [{"angleDeg": 45.0, "origin": [0, 0], "shift": 0, "offset": 0.0104, "segments": []},
                     {"angleDeg": 135.0, "origin": [0, 0], "shift": 0, "offset": 0.0104, "segments": []}]},
    "22": {"name": "Solid fill", "target": "Drafting", "solid": True, "grids": []},
}


def _rgb(h):
    return tuple(int(h[i:i + 2], 16) / 255.0 for i in (1, 3, 5))


def rect(x0, y0, x1, y1):
    return [x0, y0, x1, y0, x1, y1, x0, y1, x0, y0]


def arc(cx, cy, r, a0, a1, n=16):
    pts = []
    for i in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        pts += [cx + r * math.cos(a), cy + r * math.sin(a)]
    return pts


def build(variant):
    els = []

    def el(cat, bic, uid, cut=-1, proj=-1, anno=False, fam=None, typ=None):
        i = len(els)
        e = {"i": i, "id": 1000 + i, "uid": uid, "cat": cat, "bic": bic}
        if fam:
            e["fam"] = fam
        if typ:
            e["type"] = typ
        if anno:
            e["anno"] = True
        if cut >= 0:
            e["cutPen"] = cut
        if proj >= 0:
            e["projPen"] = proj
        els.append(e)
        return i

    wall = el("Walls", "OST_Walls", "wall-0001", 5, 1, fam="Basic Wall", typ="Generic - 200mm")
    wall2 = el("Walls", "OST_Walls", "wall-0002", 5, 1, fam="Basic Wall", typ="Generic - 200mm")
    door = el("Doors", "OST_Doors", "door-0001", 3, 2, fam="M_Single-Flush", typ="0915 x 2134")
    win = el("Windows", "OST_Windows", "win-0001", 3, 2, fam="M_Fixed", typ="0915 x 1220")
    dim = el("Dimensions", "OST_Dimensions", "dim-0001", anno=True)
    grid = el("Grids", "OST_Grids", "grid-0001", anno=True)
    room = el("Rooms", "OST_Rooms", "room-0001", anno=True)
    furn = el("Furniture", "OST_Furniture", "furn-0001", 2, 2, fam="Table", typ="1200x600")

    lines, fills, texts = [], [], []

    def L(e, pts, w, src="seg", pat=None, c="#000000"):
        d = {"e": e, "p": [round(x, 5) for x in pts], "w": w, "wmm": round(w * 304.8, 4), "src": src, "cls": "unknown"}
        if pat is not None:
            d["pat"] = pat
        if c:
            d["c"] = c
        lines.append(d)

    # 外牆：外輪廓與內輪廓（切面，粗），中間 poché 填充
    L(wall, rect(0, 0, 20, 14), W_CUT)
    L(wall, rect(0.67, 0.67, 19.33, 13.33), W_CUT)
    for bi, (a, b, c2, d2) in enumerate(((0, 0, 20, 0.67), (0, 13.33, 20, 14), (0, 0.67, 0.67, 13.33), (19.33, 0.67, 20, 13.33))):
        f = {"e": wall, "p": rect(a, b, c2, d2), "c": "#c8c8c8", "src": "poly",
             "fgPattern": 21, "fgColor": "#000000", "bgPattern": 22, "bgColor": "#c8c8c8", "styleSource": "materialCut"}
        if variant == "test" and bi == 1:
            # 刻意不符：圖樣改實心、顏色改粉紅（網頁端漏了斜線圖樣）
            f.update({"c": "#ffd0d0", "fgPattern": 22, "fgColor": "#ffd0d0", "bgPattern": 22, "bgColor": "#ffd0d0"})
        fills.append(f)
    # 內隔牆
    L(wall2, rect(10, 0.67, 10.5, 8), W_CUT)
    # 門：洞口下緣在南牆 x=4..7，門扇線＋弧（符號線，細）
    L(door, [4, 0.67, 4, 3.67], W_PROJ)
    L(door, arc(4, 0.67, 3.0, 0, 90), W_THIN, src="poly")
    # 窗：北牆 x=12..16 三條平行線
    if variant == "ref":
        # 窗台突出符號（畫在牆外，避開 poché 填充；填充內部的細線在「邊緣」比對裡本來就看不到）
        L(win, [12, 14.8, 16, 14.8], W_THIN)
        L(win, [12, 14.0, 12, 14.8], W_THIN)
        L(win, [16, 14.0, 16, 14.8], W_THIN)
    # 尺寸線 + 兩端刻度 + 文字
    # 測試端刻意不符：尺寸主線顏色變紅
    L(dim, [0, -2, 20, -2], W_ANNO, c=("#ff0000" if variant == "test" else "#000000"))
    L(dim, [0, -2.4, 0, -1.6], W_ANNO)
    L(dim, [20, -2.4, 20, -1.6], W_ANNO)
    texts.append({"e": dim, "s": "6096", "p": [10, -1.8], "dir": [1, 0], "up": [0, 1], "h": 0.9, "fh": 0.75, "wd": 0, "ws": 1,
                  "font": "Arial", "ha": "Center", "va": "Bottom", "cls": "annotation"})
    # 軸線（虛線）＋圖樣＋圓形軸號
    # 參考：軸線 = 紅色「Dash dot」(12)；測試端刻意不符：改成「Dash」(11)
    L(grid, [-3, 7, 23, 7], W_THIN, pat=(11 if variant == "test" else 12), c="#ff0000")
    L(grid, arc(-3.8, 7, 0.8, 0, 360, 24), W_THIN, src="poly")
    if variant == "ref":
        texts.append({"e": grid, "s": "A", "p": [-3.8, 7], "dir": [1, 0], "up": [0, 1], "h": 0.9, "fh": 0.75, "wd": 0, "ws": 1,
                      "font": "Arial", "ha": "Center", "va": "Middle", "cls": "annotation"})
    # 房間標籤
    texts.append({"e": room, "s": "ROOM 101", "p": [5, 9], "dir": [1, 0], "up": [0, 1], "h": 0.9, "fh": 0.75, "wd": 0, "ws": 1,
                  "font": "Arial", "ha": "Left", "va": "Bottom", "cls": "annotation"})
    # 家具（投影線）
    # 測試端刻意不符：家具外框線寬由 PROJ(0.18mm) 變成 THIN(0.09mm)
    L(furn, rect(13, 3, 17, 5), W_THIN if variant == "test" else W_PROJ, c="#606060")
    if variant == "test":
        L(furn, [13, 4, 17, 4], W_PROJ, c="#606060")  # 多畫一條
        # 門弧整體偏 0.15 ft（約 1.4 px @100dpi/1:96 → 在容差內）
        for l in lines:
            if l["e"] == door and l["src"] == "poly":
                l["p"] = [l["p"][i] + (0.15 if i % 2 == 0 else 0.0) for i in range(len(l["p"]))]

    # 本假資料的線類別（模擬 LineClassifier 會得到的結果）
    for l in lines:
        e = els[l["e"]]
        if e.get("anno"):
            l["cls"] = "annotation"
        elif e["cat"] == "Walls":
            l["cls"] = "cut"
        elif e["cat"] in ("Doors", "Windows"):
            l["cls"] = "unknown"
        else:
            l["cls"] = "projection"
        # 推定筆號（同 LineClassifier：cut→切面筆號、其餘→投影筆號）
        pen = e.get("cutPen", -1) if l["cls"] == "cut" else e.get("projPen", -1)
        if pen >= 0:
            l["pen"] = pen

    return {
        "schema": "revit-drawing2d", "version": 1, "exporter": "make_fixture.py (fixture)",
        "revitVersion": "fixture", "exportedAtUtc": "2026-12-08T00:00:00Z", "units": "feet",
        "coordinateSystem": "u=(p-origin).right, v=(p-origin).up, feet",
        "view": {"id": 1, "uniqueId": "fixture-view", "name": "L1 fixture " + variant, "viewType": "FloorPlan", "scale": SCALE,
                 "displayStyle": "HLR", "doc": "fixture", "origin": [0, 0, 4], "right": [1, 0, 0], "up": [0, 1, 0], "viewDir": [0, 0, 1],
                 "cropActive": True, "cropUv": [-6, -4, 24, 16]},
        "linePatterns": dict(PATTERNS),
        "fillPatterns": FILL_PATTERNS,
        "elements": els, "lines": lines, "fills": fills, "texts": texts,
        "stats": {"fixture": True},
    }


def make_pdf(d, path, off=(100.7, 200.3)):
    """把 JSON 向量畫進 PDF（pt）：1:96 → 每英呎 72*12/96 = 9 pt；Y 軸翻轉。"""
    k = 72.0 * 12 / SCALE
    page_w, page_h = 612, 792
    doc = fitz.open()
    page = doc.new_page(width=page_w, height=page_h)
    u0, v1 = -6.0, 16.0

    def P(u, v):
        return fitz.Point(off[0] + (u - u0) * k, off[1] + (v1 - v) * k)

    sh = page.new_shape()
    # 圖框與雜訊（不在視埠內的部分）
    sh.draw_rect(fitz.Rect(20, 20, page_w - 20, page_h - 20))
    sh.finish(width=1.5, color=(0, 0, 0))
    sh.draw_rect(fitz.Rect(20, page_h - 120, page_w - 20, page_h - 20))
    sh.finish(width=0.8, color=(0, 0, 0))
    for f in d["fills"]:
        pts = [P(u, v) for u, v in zip(f["p"][0::2], f["p"][1::2])]
        sh.draw_polyline(pts)
        sh.finish(width=0, color=None, fill=_rgb(f.get("c", "#c8c8c8")), closePath=True)
    for l in d["lines"]:
        pts = [P(u, v) for u, v in zip(l["p"][0::2], l["p"][1::2])]
        w_pt = l["w"] * 12 * 72
        dashes = None
        if l.get("pat") is not None:
            dash = d["linePatterns"][str(l["pat"])]["dash"]
            dashes = "[%s] 0" % " ".join("%.3f" % (x * 12 * 72) for x in dash)
        sh.draw_polyline(pts)
        sh.finish(width=w_pt, color=_rgb(l.get("c", "#000000")), dashes=dashes, closePath=False)
    sh.commit()
    for t in d["texts"]:
        p = P(t["p"][0], t["p"][1])
        size = t["fh"] / SCALE * 12 * 72 * 96 / 96  # 模型英呎 → 紙面 pt：fh*k
        size = t["fh"] * k
        w = fitz.get_text_length(t["s"], fontsize=size)
        x = p.x - (w / 2 if t["ha"] == "Center" else 0)
        y = p.y + (size * 0.35 if t["va"] == "Middle" else 0)
        page.insert_text(fitz.Point(x, y), t["s"], fontsize=size, color=(0, 0, 0))
    page.insert_text(fitz.Point(40, page_h - 60), "SHEET A101 - TITLE BLOCK (fixture)", fontsize=14)
    doc.save(path)
    doc.close()


def main():
    os.makedirs(OUT, exist_ok=True)
    ref = build("ref")
    test = build("test")
    for name, d in (("plan_ref.json", ref), ("plan_test.json", test)):
        with open(os.path.join(OUT, name), "w", encoding="utf-8") as f:
            json.dump(d, f, ensure_ascii=False)
        print("wrote", os.path.join(OUT, name))
    make_pdf(ref, os.path.join(OUT, "fake_revit.pdf"))
    print("wrote", os.path.join(OUT, "fake_revit.pdf"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
