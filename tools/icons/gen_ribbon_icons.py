# -*- coding: utf-8 -*-
"""產生「黃道資訊」功能區全部按鈕圖示（32x32 / 16x16 透明 PNG）＋預覽圖。

用法（在 repo 根目錄）：
    python tools/icons/gen_ribbon_icons.py [預覽圖輸出路徑]

規則：同一面板同一主色、同一風格（圓角色磚＋白色線條圖形）；不同面板不同主色，素雅不高飽和。
  Add-Ins 頁籤（江碩濤原版功能）：
  - MCP Tools：中性灰藍（slate）
  「黃道資訊」頁籤（黃任遠自己的功能）：
  - Issue Manager 連線：藍
  - 相機管理：紫灰
  - 整地圖說：綠
輸出檔名 <key>_32.png / <key>_16.png 放在 MCP/Resources/icons/，csproj 以 EmbeddedResource 嵌入 DLL，
Application.cs 依 key 載入。新增按鈕時在 ICONS 與 PANELS 各加一行即可。
（取代舊的 MCP/Resources/icons/gen_badge_icons.py：舊版整地圖說各按鈕各一色，與本次「同面板同色」規則衝突。）
"""
import math
import os
import sys

from PIL import Image, ImageDraw, ImageFont

OUT = os.path.join("MCP", "Resources", "icons")
os.makedirs(OUT, exist_ok=True)

m = 8  # supersample：64 格 -> 512px，再縮 32 / 16
WHITE = (255, 255, 255)
SLATE = (96, 106, 116)    # MCP Tools（Add-Ins 頁籤，上游原版）
BLUE = (62, 119, 168)     # Issue Manager 連線
PLUM = (122, 98, 150)     # 相機管理
GREEN = (110, 139, 61)    # 整地圖說


def blend(bg, a):
    """白色以透明度 a 疊在 bg 上（預先合成為不透明色）。"""
    return tuple(int(bg[i] * (1 - a) + 255 * a) for i in range(3))


def sc(box):
    return [v * m for v in box]


def scp(pl):
    return [(x * m, y * m) for x, y in pl]


def xf(pts, dx=0.0, dy=0.0, s=1.0, cx=32.0, cy=32.0):
    return [((x - cx) * s + cx + dx, (y - cy) * s + cy + dy) for x, y in pts]


def bx(box, dx=0.0, dy=0.0, s=1.0, cx=32.0, cy=32.0):
    (nx0, ny0), (nx1, ny1) = xf([(box[0], box[1]), (box[2], box[3])], dx, dy, s, cx, cy)
    return [nx0, ny0, nx1, ny1]


def stroke(d, pts, color, w):
    d.line(pts, fill=color, width=w, joint="curve")
    r = w / 2
    for x, y in (pts[0], pts[-1]):
        d.ellipse([x - r, y - r, x + r, y + r], fill=color)


def canvas():
    img = Image.new("RGBA", (64 * m, 64 * m), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def tile(d, color):
    d.rounded_rectangle(sc([6, 6, 58, 58]), radius=15 * m, fill=color)


# ───────────────────────── Issue Manager 連線（藍） ─────────────────────────

def ic_conn_toggle():
    img, d = canvas(); tile(d, SLATE)
    # 電源符號：缺口朝上的圓弧＋一條直線。
    d.arc(sc([18, 20, 46, 48]), start=-60, end=240, fill=WHITE, width=int(4.6 * m))
    stroke(d, scp([(32, 13), (32, 33)]), WHITE, int(4.6 * m))
    return img


def _ring(d, box, color, w):
    d.rounded_rectangle(sc(box), radius=8 * m, outline=color, width=int(w * m))


def ic_conn_pair():
    img, d = canvas(); tile(d, BLUE)
    # 兩個相扣的鏈環＝配對。
    _ring(d, [10, 22, 38, 42], WHITE, 4)
    _ring(d, [26, 22, 54, 42], blend(BLUE, 0.6), 4)
    stroke(d, scp([(26, 32), (38, 32)]), WHITE, int(4 * m))
    return img


def ic_conn_revoke():
    img, d = canvas(); tile(d, BLUE)
    # 斷開的鏈環（左右分離）＋斜線＝撤銷配對。
    _ring(d, [8, 24, 30, 40], WHITE, 4)
    _ring(d, [34, 24, 56, 40], WHITE, 4)
    stroke(d, scp([(22, 49), (42, 15)]), BLUE, int(8 * m))
    stroke(d, scp([(22, 49), (42, 15)]), WHITE, int(3.6 * m))
    return img


def ic_conn_log():
    img, d = canvas(); tile(d, SLATE)
    # 文件頁＋文字行。
    d.rounded_rectangle(sc([17, 11, 47, 53]), radius=4 * m, fill=WHITE)
    for y, x1 in ((22, 40), (31, 40), (40, 33)):
        stroke(d, scp([(23, y), (x1, y)]), SLATE, int(3 * m))
    return img


def ic_conn_settings():
    img, d = canvas(); tile(d, SLATE)
    # 齒輪：8 齒。
    cx = cy = 32
    for k in range(8):
        a = math.radians(k * 45)
        ux, uy = math.cos(a), math.sin(a)
        px, py = -uy, ux
        r0, r1, hw = 13, 21, 3.6
        pts = [(cx + ux * r0 + px * hw, cy + uy * r0 + py * hw), (cx + ux * r1 + px * hw, cy + uy * r1 + py * hw),
               (cx + ux * r1 - px * hw, cy + uy * r1 - py * hw), (cx + ux * r0 - px * hw, cy + uy * r0 - py * hw)]
        d.polygon(scp(pts), fill=WHITE)
    d.ellipse(sc([cx - 16, cy - 16, cx + 16, cy + 16]), fill=WHITE)
    d.ellipse(sc([cx - 6.5, cy - 6.5, cx + 6.5, cy + 6.5]), fill=SLATE)
    return img


# ───────────────────────── 相機管理（紫灰） ─────────────────────────

def ic_cam_manager():
    img, d = canvas(); tile(d, PLUM)
    d.rounded_rectangle(sc([22, 15, 40, 24]), radius=2.5 * m, fill=WHITE)
    d.rounded_rectangle(sc([10, 21, 54, 49]), radius=5 * m, fill=WHITE)
    d.ellipse(sc([22, 24, 42, 44]), fill=PLUM)
    d.ellipse(sc([27, 29, 37, 39]), fill=WHITE)
    d.ellipse(sc([46, 25, 50, 29]), fill=PLUM)
    return img


# ───────────────────────── 整地圖說（綠） ─────────────────────────
G_SOFT = blend(GREEN, 0.62)
G_SOFTER = blend(GREEN, 0.38)


def ic_new():
    img, d = canvas(); tile(d, GREEN)
    stroke(d, scp([(14, 44), (26, 44), (36, 30), (50, 30)]), WHITE, int(4.5 * m))
    stroke(d, scp([(14, 50), (42, 50)]), G_SOFT, int(4.5 * m))
    d.ellipse(sc([37, 11, 53, 27]), fill=WHITE)
    stroke(d, scp([(45, 14.5), (45, 23.5)]), GREEN, int(3 * m))
    stroke(d, scp([(40.5, 19), (49.5, 19)]), GREEN, int(3 * m))
    return img


def ic_overview():
    img, d = canvas(); tile(d, GREEN)
    T = dict(dx=6, dy=6, s=0.82, cx=32, cy=32)
    for cy in (22, 32, 42):
        d.ellipse(sc(bx([17, cy - 3, 23, cy + 3], **T)), fill=WHITE)
    d.rounded_rectangle(sc(bx([27, 19.5, 48, 24.5], **T)), radius=2.5 * T["s"] * m, fill=WHITE)
    d.rounded_rectangle(sc(bx([27, 29.5, 48, 34.5], **T)), radius=2.5 * T["s"] * m, fill=WHITE)
    d.rounded_rectangle(sc(bx([27, 39.5, 42, 44.5], **T)), radius=2.5 * T["s"] * m, fill=WHITE)
    return img


def ic_duplicate():
    img, d = canvas(); tile(d, GREEN)
    d.rounded_rectangle(sc([11, 11, 41, 33]), radius=3 * m, fill=G_SOFT)
    d.rounded_rectangle(sc([22, 29, 53, 51]), radius=3 * m, fill=WHITE)
    stroke(d, scp([(27, 40), (48, 40)]), GREEN, int(2.2 * m))
    stroke(d, scp([(27, 46), (42, 46)]), GREEN, int(2.2 * m))
    return img


def ic_elev():
    img, d = canvas(); tile(d, GREEN)
    stroke(d, scp([(14, 44), (50, 44)]), WHITE, int(4 * m))
    stroke(d, scp([(14, 34), (42, 34)]), G_SOFT, int(4 * m))
    stroke(d, scp([(14, 24), (34, 24)]), G_SOFTER, int(4 * m))
    stroke(d, scp([(44, 30), (44, 14)]), WHITE, int(4 * m))
    d.polygon(scp([(44, 9), (38.5, 17), (49.5, 17)]), fill=WHITE)
    return img


def ic_edge():
    img, d = canvas(); tile(d, GREEN)
    outline = [(16, 18), (48, 18), (48, 40), (32, 50), (16, 40)]
    d.polygon(scp(outline), outline=G_SOFT, width=int(3.5 * m))
    stroke(d, scp([(16, 40), (32, 50)]), WHITE, int(6 * m))
    return img


def ic_balance():
    img, d = canvas(); tile(d, GREEN)
    stroke(d, scp([(32, 16), (32, 48)]), WHITE, int(3.2 * m))
    stroke(d, scp([(16, 24), (48, 24)]), WHITE, int(3.2 * m))
    d.rounded_rectangle(sc([20, 48, 44, 54]), radius=1.5 * m, fill=WHITE)
    stroke(d, scp([(16, 24), (16, 36)]), WHITE, int(2.2 * m))
    stroke(d, scp([(48, 24), (48, 36)]), WHITE, int(2.2 * m))
    d.arc(sc([9, 33, 23, 41]), start=0, end=180, fill=WHITE, width=int(2.4 * m))
    d.arc(sc([41, 33, 55, 41]), start=0, end=180, fill=WHITE, width=int(2.4 * m))
    return img


# key -> (繪圖函式, 面板, 按鈕名稱, 編號角章或 None)
ICONS = {
    "conn_toggle": (ic_conn_toggle, "MCP Tools", "MCP 服務 (開/關)", None),
    "conn_log": (ic_conn_log, "MCP Tools", "開啟日誌", None),
    "conn_settings": (ic_conn_settings, "MCP Tools", "MCP 設定", None),
    "conn_pair": (ic_conn_pair, "Issue Manager 連線", "網頁配對", None),
    "conn_revoke": (ic_conn_revoke, "Issue Manager 連線", "撤銷網頁配對", None),
    "cam_manager": (ic_cam_manager, "相機管理", "相機管理", None),
    "new": (ic_new, "整地圖說", "新整地方案", 1),
    "overview": (ic_overview, "整地圖說", "方案總覽", 2),
    "duplicate": (ic_duplicate, "整地圖說", "複製樓板", None),
    "elev": (ic_elev, "整地圖說", "板高程斜板", None),
    "edge": (ic_edge, "整地圖說", "邊坡坡率", None),
    "balance": (ic_balance, "整地圖說", "平衡高程試算", None),
}
PANEL_TAB = {"MCP Tools": "Add-Ins 頁籤", "Issue Manager 連線": "黃道資訊 頁籤", "相機管理": "黃道資訊 頁籤", "整地圖說": "黃道資訊 頁籤"}
PANEL_COLOR = {"MCP Tools": SLATE, "Issue Manager 連線": BLUE, "相機管理": PLUM, "整地圖說": GREEN}

_FONT_BOLD = [r"C:\Windows\Fonts\msjhbd.ttc", r"C:\Windows\Fonts\arialbd.ttf", r"C:\Windows\Fonts\segoeuib.ttf"]
_FONT_REG = [r"C:\Windows\Fonts\msjh.ttc", r"C:\Windows\Fonts\arial.ttf"]


def load_font(cands, size):
    for path in cands:
        if os.path.exists(path):
            try:
                return ImageFont.truetype(path, size)
            except Exception:
                continue
    return ImageFont.load_default()


def badge(d, tile_color, number, cx=18.0, cy=18.0, r=10.2, ring=1.8):
    d.ellipse(sc([cx - r - ring, cy - r - ring, cx + r + ring, cy + r + ring]), fill=tile_color)
    d.ellipse(sc([cx - r, cy - r, cx + r, cy + r]), fill=WHITE)
    font = load_font(_FONT_BOLD, int(r * 1.7 * m))
    text = str(number)
    bbox = d.textbbox((0, 0), text, font=font)
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
    d.text((cx * m - tw / 2 - bbox[0], cy * m - th / 2 - bbox[1]), text, font=font, fill=tile_color)


rendered = {}
for key, (fn, panel, label, num) in ICONS.items():
    big = fn()
    if num is not None:
        badge(ImageDraw.Draw(big), PANEL_COLOR[panel], num)
    rendered[key] = big
    for size in (32, 16):
        big.resize((size, size), Image.LANCZOS).save(os.path.join(OUT, f"{key}_{size}.png"))

# ───────────────────────── 預覽圖：32 與 16 並排、標按鈕名，依面板分區 ─────────────────────────
preview_path = sys.argv[1] if len(sys.argv) > 1 else os.path.join(OUT, "PREVIEW.png")
panels = []
for key, (_, panel, label, _) in ICONS.items():
    if not panels or panels[-1][0] != panel:
        panels.append((panel, []))
    panels[-1][1].append((key, label))

ZOOM = 2           # 預覽內把 32/16 放大 2 倍顯示（用最近鄰，看得到真實像素）
cellw, pad = 128, 18
rows_h = 32 * ZOOM + 16 * ZOOM + 70
head_h = 40
maxn = max(len(items) for _, items in panels)
W = pad * 2 + maxn * cellw
H = pad + len(panels) * (head_h + rows_h + 14) + pad
prev = Image.new("RGBA", (W, H), (250, 250, 248, 255))
pd = ImageDraw.Draw(prev)
f_head = load_font(_FONT_BOLD, 22)
f_lab = load_font(_FONT_REG, 15)
f_sm = load_font(_FONT_REG, 12)
y = pad
for panel, items in panels:
    col = PANEL_COLOR[panel]
    pd.rounded_rectangle([pad, y, W - pad, y + head_h + rows_h], radius=10, outline=blend(col, 0.55), width=2)
    pd.text((pad + 14, y + 8), PANEL_TAB[panel] + " ›  面板：" + panel, font=f_head, fill=col)
    for i, (key, label) in enumerate(items):
        x = pad + 10 + i * cellw
        big = rendered[key]
        i32 = big.resize((32, 32), Image.LANCZOS).resize((32 * ZOOM, 32 * ZOOM), Image.NEAREST)
        i16 = big.resize((16, 16), Image.LANCZOS).resize((16 * ZOOM, 16 * ZOOM), Image.NEAREST)
        top = y + head_h + 6
        prev.alpha_composite(i32, (x + 8, top))
        prev.alpha_composite(i16, (x + 8 + 32 * ZOOM + 14, top + 16 * ZOOM // 2))
        tw = pd.textlength(label, font=f_lab)
        pd.text((x + 8, top + 32 * ZOOM + 8), label, font=f_lab, fill=(60, 60, 60))
        pd.text((x + 8, top + 32 * ZOOM + 30), "32px / 16px", font=f_sm, fill=(140, 140, 140))
    y += head_h + rows_h + 14
os.makedirs(os.path.dirname(os.path.abspath(preview_path)), exist_ok=True)
prev.convert("RGB").save(preview_path)
print("icons:", len(ICONS) * 2, "files ->", os.path.abspath(OUT))
print("preview:", os.path.abspath(preview_path))
