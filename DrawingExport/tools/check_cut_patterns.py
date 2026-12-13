#!/usr/bin/env python3
"""check_cut_patterns.py（0.7.22 加斜面表面圖樣；0.7.17；0.7.18 改多層試配與按圖樣分組；0.7.19 剖面座標與閘門報錯；0.7.20 連結圖樣補定義、同角度多組 FillGrid、非圖樣短線單獨計數；0.7.21 嚴格／預設兩個分母）

網頁牆缺口主因疑似「材料切面填充圖樣（例：混凝土 Cut Pattern）」：Revit 把圖樣輸出成大量短 projection 線，網頁沒畫。
本工具驗證 export_cut_patterns 的圖樣定義＋切面多邊形，能不能重建出 export_view_2d 裡那批短 projection 線。

模式（都不碰 Revit）：

  --estimate EXPORT_2D.json
      離線推估（只要 export_view_2d 輸出）：對「被剖切元件的材料切面前景圖樣」，取該元件的短 projection 線
      （長度 < --short-ft，預設 1 英呎），依方向配到圖樣的 FillGrid，再估計：
        每組線的實際垂直間距（Rayleigh 峰值，取最大且 ≥ 0.9×峰值的候選）、對照預期 |offset|×比例（Drafting）；
        線族相位（圖樣原點落在哪）與集中度 R（R 接近 1＝所有元件共用同一個圖樣原點，Drafting 圖樣跟視圖對齊）；
        虛線段長（短線長度的 95 百分位對照預期 dash 長）。
      供實機後與 export_cut_patterns 的 spacingModelFt／alignment 對照。

  --check CUT_PATTERNS.json EXPORT_2D.json
      export_cut_patterns 的輸出＋同視圖的 export_view_2d：對每個被剖切元件，用「解析後的前景圖樣」逐條檢查短 projection 線：
        命中＝方向對得上某個 FillGrid（±--ang-tol 度）、垂直距離離最近的圖樣線 ≤ --tol 英呎、線段落在該線的虛線段（dash）內。
      單層、切面邊界封閉的元件另算重建召回：切面多邊形（cls＝cut 的線，奇偶規則）內的圖樣 dash 有幾成在匯出圖面找得到。
      --shift du,dv：假設圖樣原點相對視圖 uv 原點位移（英呎，模型單位），預設 0,0。

  --from-export EXPORT_2D.json（搭配 --check 的第一個參數改填 -）
      沒有 export_cut_patterns 輸出時，用 export_view_2d 內的 elements[].materials[].cut＋fillPatterns 合成一份等效輸入（離線預演）。

  0.7.18 多層試配：多層元件（例：Rainscreen 外牆）的每一條短線，對「所有層」的前景圖樣逐一試配，任一層的圖樣命中就算命中，
      歸到命中的那個圖樣；全部未中時歸到該元件「命中最多（再看方向配得上最多）」的圖樣。覆寫（--from-export 的元件／類別覆寫、
      export_cut_patterns 的 resolved）已統一時只有一個候選。resolved 標 hidden（覆寫把圖樣關掉）的層不算候選。
  0.7.18 按圖樣分組：報告末尾列「各圖樣命中率」；結束碼改看 --gate-pattern（舊名 --gate-patterns；預設 Concrete，門檻 --min-hit；0.7.19：閘門圖樣在視圖沒出現＝報錯、結束碼 2），其他圖樣只列觀察
      （Wood - Finish、Crosshatch、Sand 的短線多半不是圖樣線）；--gate-pattern all＝改看整體命中率（0.7.17 的行為）。
  0.7.19 剖面類視圖：Model 圖樣的位移自動加上「模型原點 (0,0,0) 在視圖 uv 的落點」（由 export_view_2d 的 view.origin/right/up 算；--no-model-origin 關閉；平面為 0,0）；
      沒有可比對元件（立面）＝不適用、結束碼 0。

  0.7.20 判讀修正（規格 schema.md §39，分析 docs/research_cut_patterns_sections.md）：
      ①同角度多組 FillGrid（Earth 0°×3、Steel 45°×2）：所有角度符合的格逐一試，不再只試第一組；
      ②連結模型元件的圖樣（舊 cut.json 在主文件查不到，error／無 grids）用同視圖 export_view_2d 的 fillPatterns 補定義；新輸出用 patternKey；
      ③沒命中、且（不在元件切面範圍＝cls＝cut 線外框＋奇偶規則內，或線寬異於該元件命中線的眾數線寬）的短線單獨計數、不進命中率
        （多為斜視牆面上的表面圖樣、輪廓／邊界細線；命中的線照算命中；--no-region-filter 還原 0.7.19 算法；排除條數一律列在報表）；
      ④沒有可比對元件時：只有立面或 cutElements＝0 才「不適用」（結束碼 0），其他視圖＝未通過（結束碼 1）。

  0.7.21 兩個分母（0.7.20 審查：L3 預設 96.78％過、嚴格 93.64％不過，只印預設會掩蓋）：
      嚴格＝所有短 projection 線；預設＝排除「沒命中、且線寬異於該元件命中線眾數線寬」的線（輪廓／邊界細線）。
      只因「在切面範圍外」不再移出分母（0.7.20 會；L3 有 5 條帷幕框短線因此被移出）——範圍外但線寬正常的沒命中線算失敗，另列條數。
      報告（合計、各圖樣、結果行）兩個命中率都印；閘門 --gate-basis strict（預設，以嚴格為準）｜default｜both。

  0.7.22 斜視牆面上的表面圖樣（A301 619623 的 Sand 1,079 條；研究 docs/research_cut_patterns_sections.md §7）：
      切面圖樣沒配上的線，若元件有表面圖樣（cut.json layers[].materialSurface.fg；舊輸出用 export_view_2d 的 materials[].surface）與斜視係數 s
      （cut.json surfaceFaces[].sinToView；沒有時牆在非平面視圖由牆厚與切面寬推，derive_oblique_s），改當「表面圖樣投影到斜面」配（fit_surface）：
      面內 (fu,fv)→視圖 u＝u0＋sgn·s·fu、v＝v0＋fv，每元件以資料擬合**一組** (sgn,u0,v0) 套全部線，容差不放寬、不移出分母；命中歸到「<圖樣>（斜面表面）」。
      報告另有「沒命中的短線分類」（線寬異於命中線／平行且貼近切面邊界線／其他；只報告，不排除）。

  --selftest   合成資料驗證本工具自身的判斷邏輯（含「位移錯了命中率掉下來」的失敗案例）。

用法：
  python -I DrawingExport/tools/check_cut_patterns.py --estimate C:/Temp/drawing2d/p0/export_plan.json
  python -I DrawingExport/tools/check_cut_patterns.py --check cut_patterns.json export_plan.json
  python -I DrawingExport/tools/check_cut_patterns.py --check - export_plan.json --from-export
  python -I DrawingExport/tools/check_cut_patterns.py --selftest

結束碼：0＝完成（--check：閘門圖樣命中率達 --min-hit 才 0）、1＝--check 命中率不足、2＝輸入不合格。
"""
import argparse
import cmath
import collections
import json
import math
import sys


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


# ---------------------------------------------------------------- 圖樣幾何
class Grid:
    """FillGrid，已換成模型英呎（Drafting 乘比例）。n＝法向（d 逆時針轉 90°）。"""

    def __init__(self, g, mul):
        self.angle = float(g["angleDeg"])
        th = math.radians(self.angle)
        self.d = (math.cos(th), math.sin(th))
        self.n = (-math.sin(th), math.cos(th))
        o = g.get("origin")
        if o is None:
            o = [g.get("originU", 0.0), g.get("originV", 0.0)]
        self.ox, self.oy = float(o[0]) * mul, float(o[1]) * mul
        self.shift = float(g.get("shift", g.get("shiftFt", 0.0))) * mul
        self.offset = float(g.get("offset", g.get("offsetFt", 0.0))) * mul
        seg = g.get("segments", g.get("segmentsFt", [])) or []
        self.seg = [abs(float(x)) * mul for x in seg]
        self.period = sum(self.seg)
        # 虛線段：偶數索引＝線段（dash）、奇數＝空白
        self.dashes = []
        c = 0.0
        for i, s in enumerate(self.seg):
            if i % 2 == 0:
                self.dashes.append((c, c + s))
            c += s
        self.angle_line = self.angle % 180.0

    def line_point(self, k, shift):
        """第 k 條線的起點（含圖樣原點位移 shift＝(du,dv)）。"""
        bx = self.ox + shift[0] + k * (self.shift * self.d[0] + self.offset * self.n[0])
        by = self.oy + shift[1] + k * (self.shift * self.d[1] + self.offset * self.n[1])
        return bx, by


class Pattern:
    def __init__(self, pid, rec, scale):
        self.id = pid
        self.name = rec.get("name")
        self.target = rec.get("target")
        self.solid = bool(rec.get("solid"))
        mul = scale if self.target == "Drafting" else 1.0
        self.mul = mul
        self.grids = [] if self.solid else [Grid(g, mul) for g in rec.get("grids", [])]


def angdiff(a, b):
    d = abs(a - b) % 180.0
    return min(d, 180.0 - d)


def seg_list(p):
    """折線 → 線段 [(x0,y0,x1,y1)]。"""
    return [(p[i], p[i + 1], p[i + 2], p[i + 3]) for i in range(0, len(p) - 3, 2)]


def match_segment(seg, pat, shift, tol, ang_tol):
    """回傳 (gi, k, dash_key, resid, status)；status: ok／noangle／perp／dash。"""
    x0, y0, x1, y1 = seg
    ln = math.hypot(x1 - x0, y1 - y0)
    if ln < 1e-9:
        return None, None, None, None, "noangle"
    a = math.degrees(math.atan2(y1 - y0, x1 - x0)) % 180.0
    # 0.7.20：同角度可能有多組 FillGrid（Earth 0°×3、90°×3；Steel 45°×2；各組 origin／offset 不同）。
    # 0.7.19 只試「角度最接近的第一組」，其餘組的線全判成垂直距離超差；改成所有角度符合的格逐一試，取最好的結果。
    cand = [(angdiff(a, g.angle_line), gi) for gi, g in enumerate(pat.grids) if angdiff(a, g.angle_line) <= ang_tol]
    if not cand:
        return None, None, None, None, "noangle"
    best_res = None
    for _da, gi in cand:
        r = _match_grid(seg, pat.grids[gi], gi, shift, tol)
        rank = {"ok": 0, "dash": 1, "perp": 2}.get(r[4], 3)
        key = (rank, abs(r[3]) if r[3] is not None else 1e9)
        if best_res is None or key < best_res[0]:
            best_res = (key, r)
        if r[4] == "ok":
            break
    return best_res[1]


def _match_grid(seg, g, gi, shift, tol):
    x0, y0, x1, y1 = seg
    mx, my = (x0 + x1) / 2.0, (y0 + y1) / 2.0
    bx, by = g.line_point(0, shift)
    nm = (mx - bx) * g.n[0] + (my - by) * g.n[1]
    if abs(g.offset) < 1e-9:
        return gi, None, None, None, "perp"
    k = int(round(nm / g.offset))
    resid = nm - k * g.offset
    if abs(resid) > tol:
        return gi, k, None, resid, "perp"
    px, py = g.line_point(k, shift)
    ta = (x0 - px) * g.d[0] + (y0 - py) * g.d[1]
    tb = (x1 - px) * g.d[0] + (y1 - py) * g.d[1]
    lo, hi = min(ta, tb), max(ta, tb)
    if not g.dashes or g.period <= 0:
        return gi, k, (gi, k, 0, 0), resid, "ok"
    m0 = math.floor(lo / g.period)
    # 起點可能剛好在週期邊界（浮點誤差讓 floor 落到前一週期）：依序試 m0、m0+1、m0-1
    for m in (m0, m0 + 1, m0 - 1):
        u = lo - m * g.period
        for ci, (c0, c1) in enumerate(g.dashes):
            if c0 - tol <= u and u + (hi - lo) <= c1 + tol:
                return gi, k, (gi, k, m, ci), resid, "ok"
    return gi, k, None, resid, "dash"


# ---------------------------------------------------------------- 取資料
def element_lines(d):
    by = collections.defaultdict(lambda: {"cut": [], "proj": [], "pw": []})
    for l in d.get("lines", []):
        e = l.get("e", -1)
        if e < 0:
            continue
        if l.get("cls") == "cut":
            by[e]["cut"].append(l["p"])
        elif l.get("cls") == "projection":
            by[e]["proj"].append(l["p"])
            by[e]["pw"].append(l.get("w"))  # 0.7.20：線寬（英呎），圖樣線與輪廓／邊界線的筆不同
    return by


def poly_len(p):
    return sum(math.hypot(p[i + 2] - p[i], p[i + 3] - p[i + 1]) for i in range(0, len(p) - 3, 2))


def synth_from_export(d):
    """從 export_view_2d 的 elements[].materials[].cut＋覆寫＋fillPatterns 合成 export_cut_patterns 的等效輸入。"""
    scale = d["view"]["scale"]
    els = d["elements"]
    by = element_lines(d)
    out = []
    for idx, ln in by.items():
        if not ln["cut"]:
            continue
        e = els[idx]
        fg = None
        src = None
        cands = []
        for key, nm in (("fillOverride", "elementOverride"), ("fill", "filledRegionType"), ("catFillOverride", "categoryOverride")):
            s = e.get(key)
            if s and s.get("fgPattern", -1) is not None and s.get("fgPattern", -1) >= 0:
                fg, src = s.get("fgPatternKey", s["fgPattern"]), nm   # 0.7.21：連結文件的圖樣另給 fgPatternKey（fillPatterns 的 key）
                cands = [fg]  # 覆寫套用到所有層：只有一個候選
                break
        if fg is None:
            for m in e.get("materials", []):
                c = m.get("cut") or {}
                p = c.get("fgPattern", -1)
                if p is not None and p >= 0:
                    p = c.get("fgPatternKey", p)   # 0.7.21：連結文件的圖樣用 patternKey
                    if fg is None:
                        fg, src = p, "materialCut"
                    if p not in cands:
                        cands.append(p)
        out.append({"id": e["id"], "index": idx, "cat": e.get("cat"), "type": e.get("type"),
                    "layers": max(1, len(e.get("materials", []))),
                    "fg": fg, "source": src, "cands": cands})
    pats = {str(k): v for k, v in d.get("fillPatterns", {}).items()}
    return scale, out, pats


def from_cut_patterns(cp, d):
    """export_cut_patterns 輸出 → 同上格式；用元件 id 對回 export_view_2d 的 elements 索引。"""
    scale = cp["view"]["scale"]
    idx_by_id = {e["id"]: e["i"] if "i" in e else i for i, e in enumerate(d["elements"])}
    by_lines = element_lines(d)
    out = []
    for ce in cp.get("cutElements", []):
        if ce.get("error") or ce["id"] not in idx_by_id:
            continue
        fg, src = None, None
        nlayers = 0
        cands = []
        for part in ce.get("parts", []):
            for ly in part.get("layers", []):
                nlayers += 1
                r = (ly.get("resolved") or {}).get("fg")
                # 0.7.18：hidden（覆寫把圖樣關掉）或沒有 patternId 的層不算候選
                if r and r.get("patternId") is not None and not r.get("hidden"):
                    pk = r.get("patternKey", r["patternId"])  # 0.7.20：連結文件的圖樣用 patternKey（"L<連結實例id>:<圖樣id>"）
                    if fg is None:
                        fg, src = pk, r["source"]
                    if pk not in cands:
                        cands.append(pk)
        rec = {"id": ce["id"], "index": idx_by_id[ce["id"]], "cat": ce.get("cat"), "type": ce.get("type"),
               "layers": max(1, nlayers), "fg": fg, "source": src, "cands": cands}
        rec["surface"] = _surface_info(cp, d, ce, idx_by_id[ce["id"]], by_lines)
        out.append(rec)
    pats = dict(cp.get("patterns", {}))
    # 0.7.20：連結模型元件的圖樣 id 屬於連結文件，0.7.19 以前的 export_cut_patterns 在主文件找不到（error＝找不到 FillPatternElement、
    # name＝null、沒有 grids）→ 該圖樣所有短線判成方向不符。舊輸出沒有 patternKey 時，改用同視圖 export_view_2d 的 fillPatterns（它讀連結文件）補圖樣定義。
    fp2d = {str(k): v for k, v in (d.get("fillPatterns") or {}).items()}
    for k, rec in list(pats.items()):
        if (rec.get("error") or (rec.get("name") is None and not rec.get("grids"))) and k in fp2d:
            fixed = dict(fp2d[k]); fixed["fromExport2d"] = True
            pats[k] = fixed
    # 0.7.22：表面圖樣的定義（舊 cut.json 的 patterns 沒有它們）用 export_view_2d 的 fillPatterns 補
    for e in out:
        for pk in ((e.get("surface") or {}).get("cands") or []):
            if str(pk) not in pats and str(pk) in fp2d:
                pats[str(pk)] = dict(fp2d[str(pk)], fromExport2d=True)
    return scale, out, pats


def _surface_info(cp, d, ce, idx, by):
    """0.7.22：元件的「表面圖樣」候選與斜視係數 s。
    候選：cut.json layers[].materialSurface.fg（0.7.22 輸出，patternKey 優先）；舊輸出改用 export_view_2d 的 elements[].materials[].surface。
    s：cut.json surfaceFaces[].sinToView（0.7.22 外掛輸出）；沒有時，牆（Walls）在非平面視圖由「牆厚（parts[0].totalWidthFt）與切面寬」推（derive_oblique_s）。
    都沒有回 None（不做表面圖樣比對）。"""
    cands = []
    for part in ce.get("parts", []):
        for ly in part.get("layers", []):
            sf = ((ly.get("materialSurface") or {}).get("fg")) or None
            if sf and sf.get("patternId") is not None:
                pk = sf.get("patternKey", sf["patternId"])
                if pk not in cands:
                    cands.append(pk)
    if not cands:
        for m in (d["elements"][idx].get("materials") or []):
            sf = m.get("surface") or {}
            p = sf.get("fgPattern", -1)
            if p is not None and p >= 0:
                p = sf.get("fgPatternKey", p)
                if p not in cands:
                    cands.append(p)
    if not cands:
        return None
    s, src = None, None
    ss = [f.get("sinToView") for f in (ce.get("surfaceFaces") or []) if f.get("sinToView") is not None]
    if ss:
        s, src = max(ss), "surfaceFaces（外掛）"
    else:
        kind = (cp.get("view") or {}).get("kind")
        if ce.get("cat") == "Walls" and kind not in (None, "plan"):
            parts = ce.get("parts") or []
            t = parts[0].get("totalWidthFt") if parts else None
            polys = by[idx]["cut"] if idx in by else []
            s = derive_oblique_s(t, polys)
            if s is not None:
                src = "由牆厚 %.4f ft 與切面寬推得（cut.json 沒有 surfaceFaces）" % t
    return {"cands": cands, "s": s, "s_src": src}


# ---------------------------------------------------------------- 推估
def rayleigh(ns, s):
    z = sum(cmath.exp(2j * math.pi * n / s) for n in ns) / len(ns)
    return abs(z), cmath.phase(z)


def estimate_spacing(ns, expect):
    """回傳 (spacing, R, 可信度說明)。"""
    if len(ns) < 8:
        return None, 0.0, "樣本太少（%d）" % len(ns)
    rng = max(ns) - min(ns)
    if rng < 2.5 * expect:
        return None, 0.0, "n 範圍 %.2f ft 不到 2.5 個預期間距，無法分辨間距" % rng
    sub = ns if len(ns) <= 300 else ns[:: len(ns) // 300]
    cands = [0.3 + i * 0.005 for i in range(int((6.0 - 0.3) / 0.005) + 1)]
    rs = [(s, rayleigh(sub, s)[0]) for s in cands]
    rmax = max(r for _, r in rs)
    best_s = max(s for s, r in rs if r >= 0.9 * rmax)
    fine = [best_s + i * 0.0002 for i in range(-50, 51) if best_s + i * 0.0002 > 0.1]
    fr = [(s, rayleigh(ns, s)[0]) for s in fine]
    fmax = max(r for _, r in fr)
    s_fin = max(s for s, r in fr if r >= 0.98 * fmax)
    return s_fin, rayleigh(ns, s_fin)[0], ""


def estimate(d, short_ft, ang_tol, out=print):
    scale, els, pats = synth_from_export(d)
    by = element_lines(d)
    byp = collections.defaultdict(list)
    for e in els:
        if e["fg"] is not None and str(e["fg"]) in pats and not pats[str(e["fg"])].get("solid"):
            byp[e["fg"]].append(e)
    out("視圖 %s 比例 1:%d；被剖切元件 %d 個、有非實心切面前景圖樣者 %d 個" % (d["view"].get("name"), scale, len(els), sum(len(v) for v in byp.values())))
    result = {}
    for pid, elist in byp.items():
        pat = Pattern(pid, pats[str(pid)], scale)
        shortsegs = []
        for e in elist:
            for p in by[e["index"]]["proj"]:
                if poly_len(p) < short_ft:
                    shortsegs.extend((e["index"], s) for s in seg_list(p))
        out("")
        out("圖樣 %s「%s」target=%s grids=%d（%s）；來源元件 %d 個（%s）；短 projection 線段 %d 條" % (
            pid, pat.name, pat.target, len(pat.grids), "紙面英呎×%d" % scale if pat.target == "Drafting" else "模型英呎",
            len(elist), ", ".join(sorted({"%s/%s" % (e["cat"], e["type"]) for e in elist}))[:120], len(shortsegs)))
        groups = collections.defaultdict(list)
        unassigned = 0
        for ei, s in shortsegs:
            a = math.degrees(math.atan2(s[3] - s[1], s[2] - s[0])) % 180.0
            best = None
            for gi, g in enumerate(pat.grids):
                da = angdiff(a, g.angle_line)
                if da <= ang_tol and (best is None or da < best[0]):
                    best = (da, gi)
            if best is None:
                unassigned += 1
            else:
                groups[best[1]].append(s)
        out("  方向配得上 FillGrid 的線段 %d 條（%.1f%%）；配不上 %d 條" % (len(shortsegs) - unassigned, 100.0 * (len(shortsegs) - unassigned) / max(1, len(shortsegs)), unassigned))
        out("  %-3s %-9s %-7s %-12s %-12s %-6s %-7s %-14s %s" % ("格", "角度", "線段", "預期間距ft", "實測間距ft", "比值", "R", "相位(實/預期)", "dash長p95/預期"))
        rec = []
        for gi, g in enumerate(pat.grids):
            segs = groups.get(gi, [])
            if not segs:
                out("  %-3d %-9.3f %-7d (無線段)" % (gi, g.angle, 0))
                continue
            ns = sorted(((s[0] + s[2]) / 2.0 * g.n[0] + (s[1] + s[3]) / 2.0 * g.n[1]) for s in segs)
            exp_sp = abs(g.offset)
            est, r, note = estimate_spacing(ns, exp_sp) if exp_sp > 1e-9 else (None, 0.0, "offset=0")
            # 相位：以預期間距量
            n0 = g.ox * g.n[0] + g.oy * g.n[1]
            rr, ph = rayleigh([n - n0 for n in ns], exp_sp) if exp_sp > 1e-9 else (0.0, 0.0)
            phase_ft = (ph / (2 * math.pi)) * exp_sp
            lens = sorted(math.hypot(s[2] - s[0], s[3] - s[1]) for s in segs)
            p95 = lens[int(0.95 * (len(lens) - 1))]
            exp_dash = max((b - a for a, b in g.dashes), default=0.0)
            out("  %-3d %-9.3f %-7d %-12.4f %-12s %-6s %-7.3f %-14s %.3f/%.3f" % (
                gi, g.angle, len(segs), exp_sp, ("%.4f" % est) if est else ("—（%s）" % note),
                ("%.3f" % (est / exp_sp)) if est and exp_sp else "—", rr, "%.3f" % phase_ft, p95, exp_dash))
            rec.append({"grid": gi, "angleDeg": g.angle, "segments": len(segs), "expectedSpacingFt": exp_sp,
                        "estimatedSpacingFt": est, "rAtExpected": round(rr, 4), "phaseFt": round(phase_ft, 4),
                        "dashP95Ft": round(p95, 4), "expectedDashFt": round(exp_dash, 4)})
        result[str(pid)] = {"name": pat.name, "target": pat.target, "scale": scale, "grids": rec, "segments": len(shortsegs), "unassigned": unassigned}
    return result


# ---------------------------------------------------------------- 檢查
def crossings(poly_edges, g, k, shift):
    """第 k 條圖樣線與多邊形邊的交點參數 t（沿 d）；半開規則避免頂點重複計數。回傳 sorted list。"""
    px, py = g.line_point(k, shift)
    ts = []
    for x0, y0, x1, y1 in poly_edges:
        s0 = (x0 - px) * g.n[0] + (y0 - py) * g.n[1]
        s1 = (x1 - px) * g.n[0] + (y1 - py) * g.n[1]
        if (s0 < 0 <= s1) or (s1 < 0 <= s0):
            f = s0 / (s0 - s1)
            x = x0 + f * (x1 - x0)
            y = y0 + f * (y1 - y0)
            ts.append((x - px) * g.d[0] + (y - py) * g.d[1])
    ts.sort()
    return ts


def recon_dashes(poly_edges, pat, shift, min_len):
    """切面多邊形（奇偶規則）內的圖樣 dash：回傳 (keys, odd_lines)。keys＝{(gi,k,m,ci)}；odd_lines＝交點數為奇數的線數。"""
    keys = set()
    odd = 0
    xs = [v for e in poly_edges for v in (e[0], e[2])]
    ys = [v for e in poly_edges for v in (e[1], e[3])]
    if not xs:
        return keys, 0
    for gi, g in enumerate(pat.grids):
        if abs(g.offset) < 1e-9:
            continue
        nvals = [x * g.n[0] + y * g.n[1] for x in (min(xs), max(xs)) for y in (min(ys), max(ys))]
        n0 = (g.ox + shift[0]) * g.n[0] + (g.oy + shift[1]) * g.n[1]  # 0.7.19：含圖樣原點位移（0.7.18 漏了，shift 很大時 k 範圍會錯）
        ks = sorted(((v - n0) / g.offset) for v in (min(nvals), max(nvals)))
        for k in range(int(math.floor(ks[0])) - 1, int(math.ceil(ks[1])) + 2):
            ts = crossings(poly_edges, g, k, shift)
            if len(ts) % 2:
                odd += 1
                continue
            px, py = g.line_point(k, shift)
            # g.line_point 已含 shift 項：參數 t 從 line_point 起算，與 match_segment 一致
            for i in range(0, len(ts), 2):
                a, b = ts[i], ts[i + 1]
                if not g.dashes or g.period <= 0:
                    if b - a >= min_len:
                        keys.add((gi, k, 0, 0))
                    continue
                m0 = int(math.floor(a / g.period))
                m1 = int(math.floor(b / g.period))
                for m in range(m0, m1 + 1):
                    for ci, (c0, c1) in enumerate(g.dashes):
                        lo, hi = max(a, m * g.period + c0), min(b, m * g.period + c1)
                        if hi - lo >= min_len:
                            keys.add((gi, k, m, ci))
    return keys, odd




class CutRegion:
    """0.7.20：元件的切面範圍（cls＝cut 的線）。切面圖樣線一定畫在切面範圍內；範圍外的短 projection 線
    不是切面圖樣（例：斜視牆面上的表面圖樣、投影細線），不該算進切面圖樣命中率。
    判斷：先看外框（含容差），再用 +x、+y 兩個方向的奇偶規則；兩者一致才下結論，不一致（邊界不封閉）保守算「區內」。
    貼近邊界（≤ edge_tol）一律算區內。"""

    def __init__(self, cut_polys, edge_tol=0.03):
        self.edges = []
        for p in cut_polys:
            self.edges.extend(seg_list(p))
        xs = [v for e in self.edges for v in (e[0], e[2])]
        ys = [v for e in self.edges for v in (e[1], e[3])]
        self.tol = edge_tol
        self.ok = bool(self.edges)
        if self.ok:
            self.x0, self.x1, self.y0, self.y1 = min(xs) - edge_tol, max(xs) + edge_tol, min(ys) - edge_tol, max(ys) + edge_tol

    @staticmethod
    def _dist(px, py, e):
        x0, y0, x1, y1 = e
        dx, dy = x1 - x0, y1 - y0
        L2 = dx * dx + dy * dy
        t = 0.0 if L2 < 1e-18 else max(0.0, min(1.0, ((px - x0) * dx + (py - y0) * dy) / L2))
        return math.hypot(px - (x0 + t * dx), py - (y0 + t * dy))

    def inside(self, px, py):
        if not self.ok:
            return True
        if px < self.x0 or px > self.x1 or py < self.y0 or py > self.y1:
            return False
        for e in self.edges:
            if self._dist(px, py, e) <= self.tol:
                return True
        cx = cy = 0
        for x0, y0, x1, y1 in self.edges:
            if (y0 > py) != (y1 > py):
                xi = x0 + (py - y0) / (y1 - y0) * (x1 - x0)
                if xi > px:
                    cx += 1
            if (x0 > px) != (x1 > px):
                yi = y0 + (px - x0) / (x1 - x0) * (y1 - y0)
                if yi > py:
                    cy += 1
        if (cx % 2) == (cy % 2):
            return bool(cx % 2)
        return True


def poly_mid(p):
    n = len(p) // 2
    return (sum(p[0::2]) / n, sum(p[1::2]) / n) if n else (0.0, 0.0)


def _label(e, cands, pats, primary):
    nm = (pats.get(str(primary)) or {}).get("name")
    return "%s %s%s" % (primary, nm, ("＋%d" % (len(cands) - 1)) if len(cands) > 1 else "")


def model_origin_uv(d):
    """0.7.19：模型原點 (0,0,0) 投影到視圖 uv：u＝(0−origin)·right、v＝(0−origin)·up（d＝export_view_2d 輸出，取 d["view"]）。
    Model 圖樣的專案原點落在這裡；平面視圖 origin xy＝(0,0) 時為 (0,0)，剖面／立面／詳圖才非零。缺欄位回 (0,0)。"""
    v = (d or {}).get("view") or {}
    o, r, u = v.get("origin"), v.get("right"), v.get("up")
    if not (o and r and u and len(o) >= 3 and len(r) >= 3 and len(u) >= 3):
        return (0.0, 0.0)
    du = -sum(float(o[i]) * float(r[i]) for i in range(3)) + 0.0
    dv = -sum(float(o[i]) * float(u[i]) for i in range(3)) + 0.0
    return (du, dv)


# ---------------------------------------------------------------- 0.7.22 斜視牆面上的表面圖樣
def derive_oblique_s(thickness_ft, cut_polys):
    """0.7.22：沒有外掛輸出 surfaceFaces（舊 cut.json）時，由牆厚與切面寬推斜視係數 s（牆軸與視線夾角 α 的 sin）。
    牆被垂直於視線的平面剖切，切口寬 w＝厚度 t／cosα → s＝sinα＝sqrt(1−(t/w)²)。
    w＝該元件 cls＝cut 線的 u（x）方向範圍。w ≤ t（正交，側面是邊視）或資料不足回 None。"""
    if not thickness_ft or thickness_ft <= 0 or not cut_polys:
        return None
    xs = [v for p in cut_polys for v in p[0::2]]
    if not xs:
        return None
    w = max(xs) - min(xs)
    if w <= thickness_ft * 1.0005:
        return None
    return math.sqrt(max(0.0, 1.0 - (thickness_ft / w) ** 2))


def oblique_angle_deg(theta_deg, s):
    """面內角度 θ（度）經橫向壓縮 s（view u＝s×面內 u，v 不變）後在視圖的角度 [0,180)。"""
    th = math.radians(theta_deg)
    return math.degrees(math.atan2(math.sin(th), s * math.cos(th))) % 180.0


def oblique_spacing(spacing, theta_deg, s):
    th = math.radians(theta_deg)
    return spacing / math.sqrt(math.sin(th) ** 2 / (s * s) + math.cos(th) ** 2)


def fit_surface(segs, spat, s, tol, ang_tol, max_sample=80, u_span=40.0):
    """0.7.22：把一批「切面圖樣沒配上」的短線，當成斜視牆面上的表面圖樣（Drafting，跟面）配配看。

    模型：面內座標 (fu,fv)——fu 沿牆面水平、fv＝世界 Z；視圖 u＝u0＋sgn·s·fu、v＝v0＋fv（sgn＝±1，s＝橫向壓縮）。
    圖樣在面內座標用 FillGrid 原定義（Drafting 長度乘視圖比例）。**u0、v0、sgn 外掛目前沒輸出，這裡用資料擬合**：
      v0 候選＝0（Drafting 跟視圖原點）與水平族線的相位眾數；u0 候選＝由一條取樣線的法向條件解出的等差數列（步距 s·|offset|／|n0|）；
      逐候選對取樣線做完整比對（角度、垂直距離、虛線段），取命中最多者；命中不到取樣（面內角度配得上的線）的 50% 就不採用。
    採用後，所有線用同一組 (sgn,u0,v0) 逐條比對（容差與一般圖樣相同，不放寬）。
    回傳 dict：ok（命中的 index 集合）、sgn、u0、v0、sample（取樣數）、sampleHit。找不到回 None。"""
    if not segs or not spat.grids or s is None or s <= 1e-6:
        return None
    # 面內角度配得上某組 FillGrid 的線才參與擬合（sgn＝−1 時面內角度鏡像成 180°−θ，兩個符號都接受）
    def face_angle(sg, sgn):
        du, dv = sg[2] - sg[0], sg[3] - sg[1]
        if (abs(du) + abs(dv)) < 1e-12:
            return None
        return math.degrees(math.atan2(dv, sgn * du / s)) % 180.0

    face_ok = []
    for i, sg in enumerate(segs):
        if any(face_angle(sg, sg_) is not None and any(angdiff(face_angle(sg, sg_), g.angle_line) <= ang_tol for g in spat.grids) for sg_ in (1, -1)):
            face_ok.append(i)
    if len(face_ok) < 8:
        return None
    step = max(1, len(face_ok) // max_sample)
    sample = face_ok[::step][:max_sample]

    def to_face(sg, sgn, u0, v0):
        return ((sg[0] - u0) / (sgn * s), sg[1] - v0, (sg[2] - u0) / (sgn * s), sg[3] - v0)

    # v0 候選：0（Drafting 圖樣跟視圖原點）與水平族線的相位眾數
    v0s = [0.0]
    for g in spat.grids:
        if abs(g.n[0]) < 1e-6 and abs(g.offset) > 1e-9:
            cnt = collections.Counter()
            for i in face_ok:
                sg = segs[i]
                du, dv = sg[2] - sg[0], sg[3] - sg[1]
                if abs(dv) > 1e-9 and abs(du) > 1e-12:
                    continue  # 只取視圖中水平的線
                ph = ((sg[1] + sg[3]) / 2.0 - g.oy) % abs(g.offset)
                cnt[round(ph / 0.01)] += 1
            if cnt:
                v0s.append(cnt.most_common(1)[0][0] * 0.01)
            break
    best = None
    for sgn in (1, -1):
        # u0 候選：取第一條（依 sgn 換算面內角度後）法向有水平分量的取樣線當錨
        anchor = None
        for i in sample:
            sg = segs[i]
            a_face = face_angle(sg, sgn)
            if a_face is None:
                continue
            for g in spat.grids:
                if angdiff(a_face, g.angle_line) <= ang_tol and abs(g.n[0]) > 0.05 and abs(g.offset) > 1e-9:
                    anchor = (sg, g)
                    break
            if anchor:
                break
        if anchor is None:
            continue
        asg, ag = anchor
        um, vm = (asg[0] + asg[2]) / 2.0, (asg[1] + asg[3]) / 2.0
        for v0 in v0s:
            kmax = int(u_span * abs(ag.n[0]) / (s * abs(ag.offset))) + 1
            # u0(k)＝um − sgn·s·(k·offset＋n0·ox − n1·(vm−v0−oy))／n0；以 u0 最接近 um（面原點離這條線不遠）的 k 為中心，往兩側各 kmax 步（±u_span ft）
            base = um - sgn * s * (ag.n[0] * ag.ox - ag.n[1] * (vm - v0 - ag.oy)) / ag.n[0]
            dstep = -sgn * s * ag.offset / ag.n[0]
            kc = int(round((um - base) / dstep))
            for k in range(kc - kmax, kc + kmax + 1):
                u0 = um - sgn * s * (k * ag.offset + ag.n[0] * ag.ox - ag.n[1] * (vm - v0 - ag.oy)) / ag.n[0]
                hit = 0
                for i in sample:
                    r = match_segment(to_face(segs[i], sgn, u0, v0), spat, (0.0, 0.0), tol, ang_tol)
                    if r[4] == "ok":
                        hit += 1
                if best is None or hit > best[0]:
                    best = (hit, sgn, u0, v0)
    if best is None or best[0] < max(8, 0.5 * len(sample)):
        return None
    hit, sgn, u0, v0 = best
    oks = set()
    for i, sg in enumerate(segs):
        r = match_segment(to_face(sg, sgn, u0, v0), spat, (0.0, 0.0), tol, ang_tol)
        if r[4] == "ok":
            oks.add(i)
    return {"ok": oks, "sgn": sgn, "u0": u0, "v0": v0, "sample": len(sample), "sampleHit": hit}


def _resid_class(sg, cut_edges, ang_tol, near_ft=0.5):
    """0.7.22：沒命中的短線分類（只報告，不改分母）：平行於該元件自己的切面邊界線（同角度 ≤ ang_tol、離邊界線的垂直距離 ≤ near_ft）＝輪廓／邊界延伸線；其他。"""
    du, dv = sg[2] - sg[0], sg[3] - sg[1]
    ln = math.hypot(du, dv)
    if ln < 1e-12:
        return "其他（無長度）"
    a = math.degrees(math.atan2(dv, du)) % 180.0
    mx, my = (sg[0] + sg[2]) / 2.0, (sg[1] + sg[3]) / 2.0
    for e0 in cut_edges:
        eu, ev = e0[2] - e0[0], e0[3] - e0[1]
        el = math.hypot(eu, ev)
        if el < 1e-9:
            continue
        ea = math.degrees(math.atan2(ev, eu)) % 180.0
        if angdiff(a, ea) > ang_tol:
            continue
        dist = abs((mx - e0[0]) * (-ev / el) + (my - e0[1]) * (eu / el))
        if dist <= near_ft:
            return "平行且貼近切面邊界線（輪廓／邊界延伸線，非圖樣）"
    return "其他（方向與切面邊界無關）"


class GateError(Exception):
    pass


def check(scale, els, pats, d, shift, tol, ang_tol, short_ft, min_hit, min_len, out=print, gate=None, model_uv=(0.0, 0.0), region_filter=True, gate_basis="strict", stats_out=None, exclude_outside=False):
    """gate：圖樣名稱清單（不分大小寫）。有給（且不是 all）時結束判定只看這些圖樣的命中率；**0.7.19：閘門圖樣在本視圖沒出現就丟 GateError**
    （不再默默退回整體命中率；例外：整個視圖沒有可比對的元件＝不適用，回傳 ok＝True）。None／空／all＝看整體。
    model_uv：Model 圖樣額外位移（模型原點在視圖 uv 的落點，見 model_origin_uv）；Drafting 圖樣不加。
    0.7.21：命中率有兩個分母——
      嚴格＝所有短 projection 線（含被排除的）；預設＝排除「沒命中、且線寬異於該元件命中線眾數線寬」的線（輪廓／邊界細線，不是圖樣線）。
      0.7.20 還會因「只在切面範圍外」排除沒命中的線，0.7.21 起範圍外但線寬正常的線留在分母（算失敗，另列條數）。
    gate_basis：strict（預設，閘門以嚴格分母為準）｜default｜both（兩個都要達標）。兩個命中率報告一律都印。
    exclude_outside：True＝另把「沒命中、只因在切面範圍外」的線也從預設分母排除（0.7.20 的算法；A301 的 619623 斜視牆面 Sand 表面圖樣 1,072 條靠它排除）。預設 False。
    stats_out：dict，會寫入 {"default": 整體預設命中率, "strict": 整體嚴格命中率, "excluded": 被排除條數, "shorts": 嚴格分母}。
    回傳 (ok, 整體命中率（預設分母）, 各圖樣統計 dict)。"""
    by = element_lines(d)
    rows = []
    tot = collections.Counter()
    surface_notes = []          # 0.7.22：斜面表面圖樣的擬合說明
    resid_cnt = collections.Counter()   # 0.7.22：沒命中的線的分類（只報告，不改分母）
    resid_el = {}
    groups = {}  # pid -> {"els": set, "all": n, "ok": n, "noangle": n, "perp": n, "dash": n, "outside": n, "name": str}
    outside_only = []
    pat_cache = {}

    def get_pat(pid):
        if pid not in pat_cache:
            pat_cache[pid] = Pattern(pid, pats[str(pid)], scale)
        return pat_cache[pid]

    def shift_of(pat):
        if pat.target == "Model":
            return (shift[0] + model_uv[0], shift[1] + model_uv[1])
        return shift

    for e in els:
        cands_raw = e.get("cands")
        if cands_raw is None:
            cands_raw = [e["fg"]] if e.get("fg") is not None else []
        cands = []
        for c in cands_raw:
            if str(c) in pats and not pats[str(c)].get("solid") and c not in cands:
                cands.append(c)
        if not cands:
            continue
        segs = []
        outs = []  # 0.7.20：每條線段是否落在元件切面範圍外（外框＋奇偶規則，見 CutRegion）
        ws = []    # 0.7.20：每條線段的線寬（英呎）
        region = CutRegion(by[e["index"]]["cut"]) if region_filter else None
        for p, pw in zip(by[e["index"]]["proj"], by[e["index"]]["pw"]):
            if poly_len(p) < short_ft:
                o = region is not None and not region.inside(*poly_mid(p))
                for sg in seg_list(p):
                    segs.append(sg)
                    outs.append(o)
                    ws.append(pw)
        if not segs:
            continue
        # 每個候選圖樣對每條線的比對結果
        res = {c: [match_segment(s, get_pat(c), shift_of(get_pat(c)), tol, ang_tol) for s in segs] for c in cands}
        # 0.7.22：斜視牆面上的表面圖樣——切面圖樣沒配上的線，改當「表面圖樣投影到斜面」再配（見 fit_surface）。不放寬容差、不移出分母。
        surf_hits = {}
        sfi = e.get("surface")
        if sfi and sfi.get("s") and sfi.get("cands"):
            unmatched = [i for i in range(len(segs)) if not any(res[c][i][4] == "ok" for c in cands)]
            for spid in sfi["cands"]:
                if str(spid) not in pats or pats[str(spid)].get("solid") or pats[str(spid)].get("target") != "Drafting" or not unmatched:
                    continue
                rest = [i for i in unmatched if i not in surf_hits]
                fit = fit_surface([segs[i] for i in rest], get_pat(spid), sfi["s"], tol, ang_tol)
                if fit:
                    for j in fit["ok"]:
                        surf_hits[rest[j]] = (spid, fit)
                    surface_notes.append("元件 %d（%s/%s）表面圖樣 %s %s：斜視係數 s＝%.4f（%s）；沒配上切面圖樣的線 %d 條中，面內座標擬合 sgn＝%+d、u0＝%.4f、v0＝%.4f 後命中 %d 條（取樣 %d 條中 %d 條）" % (
                        e["id"], e.get("cat"), e.get("type"), spid, pats[str(spid)].get("name"), sfi["s"], sfi.get("s_src"), len(rest), fit["sgn"], fit["u0"], fit["v0"], len(fit["ok"]), fit["sample"], fit["sampleHit"]))
                else:
                    surface_notes.append("元件 %d（%s/%s）表面圖樣 %s %s：斜視係數 s＝%.4f（%s），%d 條沒配上的線擬合不出一組 (sgn,u0,v0) → 不採用" % (
                        e["id"], e.get("cat"), e.get("type"), spid, pats[str(spid)].get("name"), sfi["s"], sfi.get("s_src"), len(rest)))

        def score(c):
            ok = sum(1 for r in res[c] if r[4] == "ok")
            near = sum(1 for r in res[c] if r[4] != "noangle")
            return (ok, near)
        primary = cands[0]
        for c in cands[1:]:
            if score(c) > score(primary):
                primary = c
        st = collections.Counter()
        n_outmiss = 0
        hit_keys = {c: set() for c in cands}
        # 0.7.20：該元件命中線的眾數線寬；沒命中、線寬又明顯不同的短線＝輪廓／邊界線，不是圖樣線
        modal_w = None
        if region_filter:
            wc = collections.Counter(round(ws[i], 6) for i in range(len(segs)) if ws[i] is not None and any(res[c][i][4] == "ok" for c in cands))
            if wc:
                modal_w = wc.most_common(1)[0][0]
        cut_edges = [sg2 for p2 in by[e["index"]]["cut"] for sg2 in seg_list(p2)]
        for i in range(len(segs)):
            if i in surf_hits:
                spid = surf_hits[i][0]
                st["ok"] += 1
                tot["surface"] += 1
                gs = groups.setdefault("S:%s" % spid, {"els": set(), "all": 0, "ok": 0, "noangle": 0, "perp": 0, "dash": 0, "outside": 0, "name": "%s（斜面表面）" % pats[str(spid)].get("name")})
                gs["els"].add(e["id"])
                gs["all"] += 1
                gs["ok"] += 1
                continue
            pick = None
            if res[primary][i][4] == "ok":
                pick = primary
            else:
                for c in cands:
                    if res[c][i][4] == "ok":
                        pick = c
                        break
            if pick is None:
                pick = primary
            gi, k, key, resid, status = res[pick][i]
            diffw = modal_w is not None and ws[i] is not None and abs(ws[i] - modal_w) > 0.05 * modal_w
            if status != "ok":
                rc = "線寬異於命中線（輪廓／邊界細線）" if diffw else _resid_class(segs[i], cut_edges, ang_tol)
                resid_cnt[rc] += 1
                resid_el.setdefault(e["id"], [e.get("cat"), e.get("type"), collections.Counter()])[2][rc] += 1
            if status != "ok" and (diffw or (exclude_outside and outs[i])):
                # 沒命中、且線寬異於該元件命中線的眾數線寬＝輪廓／邊界細線，不是圖樣線：單獨計數、不進「預設」分母（「嚴格」分母仍含）。
                # 命中的線照算命中。0.7.21：只因「在切面範圍外」不再移出分母（0.7.20 會；範圍判斷對帷幕框、相鄰元件的切面線不可靠），改只記條數 kept_out。
                st["outside"] += 1
                n_outmiss += 1
                continue
            if status != "ok" and outs[i]:
                tot["kept_out"] += 1   # 範圍外、線寬正常、沒命中：留在分母（算失敗），另列條數（--exclude-outside 時不會走到這裡）
            st[status] += 1
            g = groups.setdefault(pick, {"els": set(), "all": 0, "ok": 0, "noangle": 0, "perp": 0, "dash": 0, "outside": 0, "name": pats[str(pick)].get("name")})
            g["els"].add(e["id"])
            g["all"] += 1
            g[status] += 1
            if key is not None:
                hit_keys[pick].add(key)
        pat = get_pat(primary)
        rec_txt = "n/a"
        recall = None
        if e["layers"] <= 1 and len(cands) == 1:
            edges = []
            for p in by[e["index"]]["cut"]:
                edges.extend(seg_list(p))
            keys, odd = recon_dashes(edges, pat, shift_of(pat), min_len)
            if keys and odd == 0:
                recall = len(keys & hit_keys[primary]) / float(len(keys))
                rec_txt = "%.1f%%（%d/%d）" % (100 * recall, len(keys & hit_keys[primary]), len(keys))
            elif keys:
                rec_txt = "n/a（%d 條圖樣線交點為奇數，切面邊界不封閉）" % odd
        n_cnt = len(segs) - n_outmiss
        if n_outmiss:
            groups.setdefault(primary, {"els": set(), "all": 0, "ok": 0, "noangle": 0, "perp": 0, "dash": 0, "outside": 0, "name": pats[str(primary)].get("name")})["outside"] += n_outmiss
        if n_cnt == 0:
            outside_only.append((e, n_outmiss))
            tot["outside"] += n_outmiss
            continue
        rows.append((e, pat, n_cnt, st, recall, rec_txt, _label(e, cands, pats, primary)))
        for k_, v in st.items():
            tot[k_] += v
        tot["all"] += n_cnt
    out("%-9s %-34s %-22s %-6s %-6s %-7s %-7s %-6s %s" % ("元件id", "類別/型別", "圖樣", "短線", "命中", "命中%", "非圖樣方向", "perp", "重建召回"))
    for e, pat, n, st, recall, rt, lab in sorted(rows, key=lambda r: -r[2])[:25]:
        out("%-9d %-34s %-22s %-6d %-6d %-7.1f %-7d %-6d %s" % (
            e["id"], ("%s/%s" % (e["cat"], e["type"]))[:34], lab[:22], n, st["ok"], 100.0 * st["ok"] / n, st["noangle"], st["perp"], rt))
    if outside_only:
        out("（另有 %d 個元件的短 projection 線全在切面範圍外且沒命中，不計：%s）" % (len(outside_only), "、".join("%d(%d)" % (e["id"], n) for e, n in sorted(outside_only, key=lambda t: -t[1])[:8])))
    if len(rows) > 25:
        out("…（其餘 %d 個元件略）" % (len(rows) - 25))
    allh = tot["ok"] / float(tot["all"]) if tot["all"] else 0.0
    strict_all = tot["all"] + tot["outside"]
    stricth = tot["ok"] / float(strict_all) if strict_all else 0.0
    if stats_out is not None:
        stats_out.update({"default": allh, "strict": stricth, "excluded": tot["outside"], "shorts": strict_all, "keptOutOfRange": tot["kept_out"],
                          "surfaceHits": tot["surface"], "hits": tot["ok"], "residual": dict(resid_cnt)})
    out("")
    out("合計：有圖樣且有短 projection 線的元件 %d 個（其中多層試配 %d 個）；短線 %d 條；命中 %d（預設分母 %.2f%%；嚴格分母 %d 條 %.2f%%）；方向不符 %d；垂直距離超差 %d；落在空白段 %d" % (
        len(rows), sum(1 for r in rows if "＋" in r[6]), tot["all"], tot["ok"], 100 * allh, strict_all, 100 * stricth, tot["noangle"], tot["perp"], tot["dash"]))
    if region_filter:
        out("預設分母排除：沒命中、且線寬異於該元件命中線眾數線寬的短 projection 線 %d 條（輪廓／邊界細線，不是圖樣線；嚴格分母仍含）；只因在切面範圍外、線寬正常而沒命中的 %d 條 0.7.21 起留在分母（算失敗）" % (tot["outside"], tot["kept_out"]))
    if tot["surface"]:
        out("0.7.22 斜面表面圖樣：%d 條切面圖樣沒配上的短線，依「表面圖樣投影到斜視牆面」配到（已含在上面的命中數與兩個分母，容差與一般圖樣相同；每個元件用同一組 (sgn,u0,v0) 擬合，不是逐條放寬）" % tot["surface"])
    for ln_ in surface_notes:
        out("  " + ln_)
    if resid_cnt:
        out("沒命中的短線分類（只報告，兩個分母都不因此排除；%d 條）：" % sum(resid_cnt.values()))
        for k_, v_ in resid_cnt.most_common():
            out("  %-48s %d" % (k_, v_))
        for eid_, (cat_, typ_, cn_) in sorted(resid_el.items(), key=lambda kv: -sum(kv[1][2].values()))[:8]:
            out("  元件 %d（%s/%s）：%s" % (eid_, cat_, typ_, "；".join("%s %d" % (k_, v_) for k_, v_ in cn_.most_common())))
    out("")
    out("各圖樣命中率（短線歸到命中的圖樣；全未中時歸到該元件命中最多的圖樣；預設＝排除異線寬未命中線，嚴格＝全部短線）：")
    out("  %-24s %-6s %-7s %-7s %-9s %-9s %-7s %-6s %-6s %s" % ("圖樣", "元件", "短線", "命中", "命中%預設", "命中%嚴格", "方向不符", "perp", "空白段", "異線寬排除"))
    gate_names = [x.strip().lower() for x in (gate or []) if x and x.strip().lower() != "all"]
    gate_hit = []
    for pid, g in sorted(groups.items(), key=lambda kv: -kv[1]["all"]):
        rate = g["ok"] / float(g["all"]) if g["all"] else 0.0
        g_strict_n = g["all"] + g["outside"]
        srate = g["ok"] / float(g_strict_n) if g_strict_n else 0.0
        is_gate = bool(g["name"]) and g["name"].lower() in gate_names
        out("  %-24s %-6d %-7d %-7d %-9.2f %-9.2f %-7d %-6d %-6d %-6d%s" % (
            ("%s %s" % (pid, g["name"]))[:24], len(g["els"]), g["all"], g["ok"], 100 * rate, 100 * srate, g["noangle"], g["perp"], g["dash"], g["outside"], "  ← 閘門" if is_gate else ""))
        if is_gate:
            gate_hit.append((g["name"], g["ok"], g["all"], rate, g_strict_n, srate))
    if not groups:
        # 0.7.20（0.7.19 審查建議）：只有「立面」或「沒有被剖切元件（cutElements＝0）」才是不適用；其他視圖沒有可比對的元件
        # 多半是漏判 cut、圖樣全是實心、或短線全被排除，靜默通過會掩蓋問題 → 失敗（結束碼 1）
        vtype = ((d or {}).get("view") or {}).get("viewType")
        if vtype == "Elevation" or not els:
            out("結果：不適用（%s；本視圖沒有「被剖切、有非實心圖樣、且有短 projection 線」的元件）" % ("立面通常沒有被剖切元件" if vtype == "Elevation" else "沒有被剖切元件（cutElements＝0）"))
            return True, 0.0, groups
        out("結果：未通過（本視圖有 %d 個被剖切元件，但沒有任何「有非實心圖樣、且有短 projection 線」的可比對元件；視圖類型 %s。可能漏判 cut、圖樣全是實心，或短線全被排除；確定是這種視圖請用 --gate-pattern all 並自行判讀）" % (len(els), vtype))
        return False, 0.0, groups

    def _pass(r_default, r_strict):
        if gate_basis == "default":
            return r_default >= min_hit
        if gate_basis == "both":
            return r_default >= min_hit and r_strict >= min_hit
        return r_strict >= min_hit

    if gate_names:
        present = set(g["name"].lower() for g in groups.values() if g["name"])
        missing = [n for n in gate_names if n not in present]
        if missing:
            raise GateError("閘門圖樣 %s 在本視圖沒有出現（出現的圖樣：%s）；請用 --gate-pattern 指定本視圖有的圖樣名稱，或 --gate-pattern all 改看整體命中率" % (
                "、".join(x.strip() for x in gate if x.strip().lower() in missing),"、".join(sorted(set(g["name"] for g in groups.values() if g["name"]))) or "無"))
        ok = all(_pass(rd, rs) for _, _, _, rd, _, rs in gate_hit)
        basis = "閘門圖樣 " + "、".join("%s 預設 %d/%d＝%.2f%%、嚴格 %d/%d＝%.2f%%" % (n, o, a, 100 * rd, o, sn, 100 * rs) for n, o, a, rd, sn, rs in gate_hit) + "；其他圖樣列觀察，不影響結果"
    else:
        ok = _pass(allh, stricth)
        basis = "整體命中率 預設 %.2f%%、嚴格 %.2f%%" % (100 * allh, 100 * stricth)
    out("結果：%s（%s；閘門以%s分母為準；命中率門檻 %.0f%%，位移 %s，Model 圖樣專案原點落點 %s，容差 %.3f ft，方向容差 %.2f°）" % (
        "通過" if ok else "未通過", basis, {"strict": "嚴格", "default": "預設", "both": "兩個"}.get(gate_basis, gate_basis), 100 * min_hit, shift, (round(model_uv[0], 4), round(model_uv[1], 4)), tol, ang_tol))
    return ok, allh, groups


# ---------------------------------------------------------------- 自測
def _synth_export(shift=(0.0, 0.0), scale=96, target="Drafting", grid_mul=1.0):
    """合成：1 個矩形元件 40×2 ft，Drafting 圖樣 2 組（45° 實線 spacing 0.01 紙面 ft、0° 虛線）；短 projection 線由本工具的生成器產生。"""
    m = grid_mul
    pat = {"name": "T", "target": target, "solid": False, "grids": [
        {"angleDeg": 45.0, "origin": [0.0, 0.0], "shift": 0.0, "offset": 0.012 * m, "segments": [0.004 * m, 0.006 * m]},
        {"angleDeg": 0.0, "origin": [0.001 * m, 0.002 * m], "shift": 0.003 * m, "offset": 0.02 * m, "segments": [0.005 * m, 0.005 * m]},
    ]}
    poly = [(0.0, 0.0, 40.0, 0.0), (40.0, 0.0, 40.0, 2.0), (40.0, 2.0, 0.0, 2.0), (0.0, 2.0, 0.0, 0.0)]
    P = Pattern(1, pat, scale)
    lines = [{"e": 0, "cls": "cut", "p": [e[0], e[1], e[2], e[3]]} for e in poly]
    keys, odd = recon_dashes(poly, P, shift, 0.001)
    assert odd == 0
    for gi, k, m, ci in sorted(keys):
        g = P.grids[gi]
        px, py = g.line_point(k, shift)
        c0, c1 = g.dashes[ci]
        t0, t1 = m * g.period + c0, m * g.period + c1
        # 與多邊形求交：只保留在 0<=x<=40,0<=y<=2 的部分（簡單裁剪）
        pts = []
        for t in (t0, t1):
            pts.append((px + t * g.d[0], py + t * g.d[1]))
        lines.append({"e": 0, "cls": "projection", "p": [pts[0][0], pts[0][1], pts[1][0], pts[1][1]]})
    d = {"view": {"scale": scale, "name": "synthetic"},
         "elements": [{"id": 1, "cat": "Walls", "type": "Synthetic 40x2", "materials": [{"name": "m", "cut": {"fgPattern": 1}}]}],
         "lines": lines, "fillPatterns": {"1": pat}}
    return d, len(keys)


def selftest():
    fails = []

    def ck(name, cond, extra=""):
        print(("PASS  " if cond else "FAIL  ") + name + (("  " + extra) if extra else ""))
        if not cond:
            fails.append(name)

    d, nk = _synth_export()
    ck("合成資料有 dash（>20）", nk > 20, "dash=%d" % nk)
    scale, els, pats = synth_from_export(d)
    ok, rate, _g = check(scale, els, pats, d, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None)
    ck("位移正確：命中率 ≥ 99%（原樣重建的線全部命中）", ok, "rate=%.4f" % rate)
    # 位移錯半個間距（Drafting 紙面 0.006 ft×96≈0.58 ft）：命中率應掉下來
    ok2, rate2, _g2 = check(scale, els, pats, d, (0.3, 0.4), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None)
    ck("位移錯 (0.3,0.4)：命中率明顯下降（< 50%）", (not ok2) and rate2 < 0.5, "rate=%.4f" % rate2)
    # 方向不符的線不算命中也不算垂直錯
    d3 = json.loads(json.dumps(d))
    d3["lines"].append({"e": 0, "cls": "projection", "p": [1.0, 1.0, 1.4, 1.0 + 0.4 * math.tan(math.radians(20))]})
    s3, e3, p3 = synth_from_export(d3)
    st = []
    check(s3, e3, p3, d3, (0.0, 0.0), 0.02, 0.75, 1.0, 0.0, 0.001, out=st.append)
    ck("20° 的線算『方向不符』", any("方向不符 1" in x for x in st), [x for x in st if x.startswith("合計")][0])
    # 單層元件的重建召回應為 100%
    st = []
    check(scale, els, pats, d, (0.0, 0.0), 0.02, 0.75, 1.0, 0.0, 0.001, out=st.append)
    ck("單層元件重建召回 100%", any("100.0%" in x for x in st), "\n".join(st[1:2]))
    # 推估：Drafting 紙面 offset 0.012×96＝1.152 ft（45°）；0.02×96＝1.92 ft（0°）。合成元件只有 2 ft 寬，n 範圍不足以推 0° 組間距，45° 組可
    d4, _ = _synth_export()
    res = estimate(d4, 1.0, 0.75, out=lambda *_: None)
    g45 = [g for g in res["1"]["grids"] if abs(g["angleDeg"] - 45.0) < 1e-6][0]
    ck("estimate：45° 組間距 1.152 ft（誤差 < 1%）", g45["estimatedSpacingFt"] is not None and abs(g45["estimatedSpacingFt"] / 1.152 - 1) < 0.01, str(g45["estimatedSpacingFt"]))
    ck("estimate：相位集中度 R > 0.9（原點與預期一致）", g45["rAtExpected"] > 0.9, str(g45["rAtExpected"]))
    # ---- 0.7.18：多層試配與按圖樣分組
    # 兩層元件：第一層是別的圖樣（O，90° 線），第二層才是畫出短線的圖樣（T）。0.7.17 只用第一個有圖樣的層（O）→ 全部不中。
    d5 = json.loads(json.dumps(d))
    d5["fillPatterns"]["2"] = {"name": "O", "target": "Drafting", "solid": False, "grids": [
        {"angleDeg": 90.0, "origin": [0.0, 0.0], "shift": 0.0, "offset": 0.05, "segments": [0.004, 0.006]}]}
    d5["elements"][0]["materials"] = [{"name": "a", "cut": {"fgPattern": 2}}, {"name": "b", "cut": {"fgPattern": 1}}]
    s5, e5, p5 = synth_from_export(d5)
    ck("synth：兩層元件有 2 個候選圖樣", e5[0]["cands"] == [2, 1], str(e5[0]["cands"]))
    legacy = [dict(e5[0], cands=[2])]
    okl, ratel, _gl = check(s5, legacy, p5, d5, (0.0, 0.0), 0.02, 0.75, 1.0, 0.0, 0.001, out=lambda *_: None)
    ck("只用第一層圖樣（0.7.17 行為）：命中率 < 10%", ratel < 0.10, "rate=%.4f" % ratel)
    st = []
    okm, ratem, gm = check(s5, e5, p5, d5, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=st.append, gate=["T"])
    ck("多層試配：命中率 ≥ 99%", ratem >= 0.99, "rate=%.4f" % ratem)
    ck("多層試配：命中歸到圖樣 T（1）、O（2）沒有短線", 1 in gm and gm[1]["ok"] > 20 and (2 not in gm or gm[2]["ok"] == 0), str({k: (v["ok"], v["all"]) for k, v in gm.items()}))
    ck("按圖樣分組：報告有「各圖樣命中率」且閘門圖樣 T 通過", okm and any("各圖樣命中率" in x for x in st) and any("← 閘門" in x for x in st), [x for x in st if x.startswith("結果")][0])
    okw, ratew, _gw = check(s5, e5, p5, d5, (0.3, 0.4), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, gate=["T"])
    ck("閘門圖樣位移錯：未通過", not okw, "rate=%.4f" % ratew)
    # 0.7.19：閘門圖樣沒出現＝明確報錯（不再默默退回整體）；all＝看整體
    gate_err = None
    try:
        check(s5, e5, p5, d5, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, gate=["Concrete"])
    except GateError as ex:
        gate_err = str(ex)
    ck("閘門圖樣未出現：丟 GateError（訊息列出本視圖有的圖樣）", gate_err is not None and "Concrete" in gate_err and "T" in gate_err, str(gate_err))
    st = []
    oka, ratea, _ga = check(s5, e5, p5, d5, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=st.append, gate=["all"])
    ck("--gate-pattern all：看整體命中率", oka and any("整體命中率" in x for x in st), [x for x in st if x.startswith("結果")][0])
    st = []
    oke, ratee, ge = check(s5, [], p5, d5, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=st.append, gate=["Concrete"])
    ck("沒有可比對的元件（立面）：不適用、不報錯、ok", oke and not ge and any("不適用" in x for x in st), " ".join(st))
    # 非閘門圖樣很差不影響結果：加一個 Crosshatch 元件（0 命中）
    d6 = json.loads(json.dumps(d5))
    d6["fillPatterns"]["3"] = {"name": "Concrete", "target": "Drafting", "solid": False, "grids": [d6["fillPatterns"]["1"]["grids"][0]]}
    d6["elements"].append({"id": 2, "cat": "Walls", "type": "Junk", "materials": [{"name": "c", "cut": {"fgPattern": 2}}]})
    # 0.7.20：Junk 元件的切面範圍要是封閉方塊，投影線才算在範圍內（範圍外沒命中的線不計，見 CutRegion）
    for q in ([5.0, 5.0, 6.0, 5.0], [6.0, 5.0, 6.0, 6.0], [6.0, 6.0, 5.0, 6.0], [5.0, 6.0, 5.0, 5.0]):
        d6["lines"].append({"e": 1, "cls": "cut", "p": q})
    d6["lines"].append({"e": 1, "cls": "projection", "p": [5.2, 5.2, 5.2, 5.7]})
    s6, e6, p6 = synth_from_export(d6)
    okj, ratej, gj = check(s6, e6, p6, d6, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, gate=["T"])
    ck("非閘門圖樣（O）全不中不影響閘門結果；整體略低", okj and ratej < 1.0 and gj[2]["ok"] == 0, "rate=%.4f" % ratej)
    # hidden 的層不算候選（from_cut_patterns）
    cp = {"view": {"scale": 96}, "patterns": {"1": d5["fillPatterns"]["1"]}, "cutElements": [{"id": 1, "cat": "Walls", "type": "x", "parts": [{"layers": [
        {"resolved": {"fg": {"patternId": 1, "source": "materialCut", "hidden": True}}},
        {"resolved": {"fg": {"patternId": None, "source": "categoryOverride", "hidden": True}}},
        {"resolved": {"fg": {"patternId": 2, "source": "materialCut"}}}]}]}]}
    _sc, ecp, _pp = from_cut_patterns(cp, d5)
    ck("from_cut_patterns：hidden 或無 patternId 的層不算候選", ecp[0]["cands"] == [2] and ecp[0]["fg"] == 2, str(ecp[0]["cands"]))
    # ---- 0.7.19：剖面類視圖的 Model 圖樣：專案原點落在視圖 uv 的 (u0,v0)
    mu = model_origin_uv({"view": {"origin": [100.0, 50.0, 7.0], "right": [1.0, 0.0, 0.0], "up": [0.0, 0.0, 1.0]}})
    ck("model_origin_uv：剖面（右＝X、上＝Z）origin (100,50,7) → (-100,-7)", abs(mu[0] + 100.0) < 1e-9 and abs(mu[1] + 7.0) < 1e-9, str(mu))
    mp = model_origin_uv({"view": {"origin": [0.0, 0.0, -15.25], "right": [1.0, 0.0, 0.0], "up": [0.0, 1.0, 0.0]}})
    ck("model_origin_uv：平面 origin xy＝0 → (0,0)（與 0.7.18 相容）", abs(mp[0]) < 1e-9 and abs(mp[1]) < 1e-9, str(mp))
    ck("model_origin_uv：缺欄位 → (0,0)", model_origin_uv({"view": {}}) == (0.0, 0.0))
    dm, nm = _synth_export(shift=(-100.0, -7.0), scale=1, target="Model", grid_mul=96.0)
    sm, em, pm = synth_from_export(dm)
    okm1, ratem1, _g1 = check(sm, em, pm, dm, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, model_uv=(-100.0, -7.0))
    ck("剖面 Model 圖樣：加上專案原點落點 → 命中率 ≥ 99%", okm1 and nm > 20, "rate=%.4f dash=%d" % (ratem1, nm))
    okm2, ratem2, _g2 = check(sm, em, pm, dm, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, model_uv=(0.0, 0.0))
    ck("剖面 Model 圖樣：不加落點（等於 0.7.18）→ 命中率明顯下降", (not okm2) and ratem2 < 0.5, "rate=%.4f" % ratem2)
    # Drafting 圖樣不受 model_uv 影響（跟視圖對齊）
    okd, rated, _gd = check(scale, els, pats, d, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, model_uv=(-100.0, -7.0))
    ck("Drafting 圖樣不加 model_uv：命中率仍 ≥ 99%", okd, "rate=%.4f" % rated)
    # ---- 0.7.20：同角度多組 FillGrid（Earth 0°×3／Steel 45°×2）：所有角度符合的格逐一試
    rec7 = {"name": "Dup", "target": "Model", "solid": False, "grids": [
        {"angleDeg": 0.0, "origin": [0.0, 0.0], "shift": 0.0, "offset": 1.0, "segments": [0.5, 0.5]},
        {"angleDeg": 0.0, "origin": [0.0, 0.3], "shift": 0.0, "offset": 1.0, "segments": [0.5, 0.5]}]}
    P7 = Pattern(7, rec7, 96)
    r7 = match_segment((0.0, 0.3, 0.5, 0.3), P7, (0.0, 0.0), 0.02, 0.75)
    ck("多組同角度 FillGrid：線落在第 2 組（0.7.19 只試第 1 組會判垂直超差）", r7[4] == "ok" and r7[0] == 1, str(r7))
    r7b = match_segment((0.0, 0.15, 0.5, 0.15), P7, (0.0, 0.0), 0.02, 0.75)
    ck("多組同角度 FillGrid：兩組都不在 → perp（不是 noangle）", r7b[4] == "perp", str(r7b))
    # ---- 0.7.20：切面範圍外且沒命中的線、線寬不同且沒命中的線不計入命中率
    d8 = json.loads(json.dumps(d))
    for l in d8["lines"]:
        if l["cls"] == "projection":
            l["w"] = 0.00025
    s8, e8, p8 = synth_from_export(d8)
    base_ok, base_rate, _gb = check(s8, e8, p8, d8, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None)
    d8["lines"].append({"e": 0, "cls": "projection", "p": [100.0, 100.0, 100.5, 100.0], "w": 0.00025})   # 範圍外、方向 0° 但相位不對
    d8["lines"].append({"e": 0, "cls": "projection", "p": [10.0, 1.0, 10.0, 1.4], "w": 0.001})            # 範圍內、90° 沒命中、線寬不同
    d8["lines"].append({"e": 0, "cls": "projection", "p": [20.0, 1.0, 20.0, 1.4], "w": 0.00025})          # 範圍內、90° 沒命中、線寬相同
    st8 = []
    st8d = {}
    ok8, rate8, g8 = check(s8, e8, p8, d8, (0.0, 0.0), 0.02, 0.75, 1.0, 0.0, 0.001, out=st8.append, stats_out=st8d)
    ck("0.7.21：線寬不同沒命中的線單獨排除（outside＝1）；範圍外但線寬相同的沒命中線留在分母（perp 1）、範圍內線寬相同的也算失敗（方向不符 1）",
       g8[1]["outside"] == 1 and g8[1]["noangle"] == 1 and g8[1]["perp"] == 1, str({k: g8[1][k] for k in ("all", "ok", "noangle", "perp", "outside")}))
    ck("0.7.21：嚴格分母 ＝ 預設分母 ＋ 被排除的線", abs(st8d["strict"] - g8[1]["ok"] / float(g8[1]["all"] + g8[1]["outside"])) < 1e-9 and st8d["strict"] < st8d["default"], str(st8d))
    ck("0.7.21：報告同時印預設與嚴格命中率", any("嚴格分母" in x and "預設分母" in x for x in st8) and any("命中%嚴格" in x for x in st8))
    st9 = []
    ok9, rate9, g9 = check(s8, e8, p8, d8, (0.0, 0.0), 0.02, 0.75, 1.0, 0.0, 0.001, out=st9.append, region_filter=False)
    ck("--no-region-filter 重現舊算法：3 條都算失敗（沒有任何排除）、命中率較低", g9[1]["outside"] == 0 and rate9 < rate8, "%.4f < %.4f" % (rate9, rate8))
    ck("報告有『預設分母排除』說明", any("預設分母排除" in x for x in st8))
    st8x = {}
    ok8x, rate8x, g8x = check(s8, e8, p8, d8, (0.0, 0.0), 0.02, 0.75, 1.0, 0.0, 0.001, out=lambda *_: None, stats_out=st8x, exclude_outside=True)
    ck("--exclude-outside（0.7.20 算法）：範圍外沒命中的線也排除（outside＝2），預設分母命中率較高", g8x[1]["outside"] == 2 and st8x["default"] > st8d["default"] and abs(st8x["strict"] - st8d["strict"]) < 1e-12, str(st8x))
    # 範圍外但「命中」的線照算命中：把一條完整重建的 dash 平移到範圍外不可能命中，改以範圍判斷的 inside 直接驗
    reg = CutRegion([[0.0, 0.0, 4.0, 0.0], [4.0, 0.0, 4.0, 2.0], [4.0, 2.0, 0.0, 2.0], [0.0, 2.0, 0.0, 0.0]])
    ck("CutRegion：方塊內／邊界上算區內、外面算區外", reg.inside(2.0, 1.0) and reg.inside(4.02, 1.0) and not reg.inside(4.5, 1.0) and not reg.inside(2.0, 3.0))
    # ---- 0.7.21：閘門分母。構造：閘門圖樣預設 100%（全部命中）但嚴格 < 門檻（加幾條線寬異常的失敗線 → 預設排除、嚴格含）
    d10 = json.loads(json.dumps(d))
    for l in d10["lines"]:
        if l["cls"] == "projection":
            l["w"] = 0.00025
    for i in range(10):
        d10["lines"].append({"e": 0, "cls": "projection", "p": [5.0 + i, 1.0, 5.0 + i, 1.4], "w": 0.001})   # 90° 沒命中、線寬異於眾數
    s10, e10, p10 = synth_from_export(d10)
    sd10 = {}
    okS, _r, _g = check(s10, e10, p10, d10, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, gate=["T"], gate_basis="strict", stats_out=sd10)
    okD, _r, _g = check(s10, e10, p10, d10, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, gate=["T"], gate_basis="default")
    okB, _r, _g = check(s10, e10, p10, d10, (0.0, 0.0), 0.02, 0.75, 1.0, 0.99, 0.001, out=lambda *_: None, gate=["T"], gate_basis="both")
    ck("閘門基準：default 通過、strict 與 both 未通過（排除了 10 條異線寬線）", okD and (not okS) and (not okB) and sd10["excluded"] == 10 and sd10["default"] >= 0.99 > sd10["strict"], str(sd10))
    # ---- 0.7.20：groups 空時只有立面／cutElements＝0 才算不適用，其他視圖有被剖切元件卻沒有可比對的＝失敗
    dsec = json.loads(json.dumps(d)); dsec["view"]["viewType"] = "Section"
    dsec["lines"] = [l for l in dsec["lines"] if l["cls"] != "projection"]
    ss, es, ps = synth_from_export(dsec)
    stz = []
    okz, _rz, _gz = check(ss, es, ps, dsec, (0.0, 0.0), 0.02, 0.75, 1.0, 0.95, 0.001, out=stz.append)
    ck("剖面有被剖切元件但沒有短線可比對：未通過（0.7.19 是靜默通過）", (not okz) and any("未通過" in x for x in stz), " ".join(stz)[-80:])
    delev = json.loads(json.dumps(dsec)); delev["view"]["viewType"] = "Elevation"
    okel, _re, _ge = check(ss, es, ps, delev, (0.0, 0.0), 0.02, 0.75, 1.0, 0.95, 0.001, out=lambda *_: None)
    ck("立面沒有可比對的元件：不適用、通過", okel)
    # ---- 0.7.21：export_view_2d 的 fillPatterns 用 patternKey；連結元件的 fgPatternKey 優先於 fgPattern（同 id 不同定義不互蓋）
    d11 = json.loads(json.dumps(d))
    d11["fillPatterns"] = {"1": d["fillPatterns"]["1"], "L9:1": {"name": "LinkedOther", "target": "Drafting", "solid": False, "grids": d["fillPatterns"]["1"]["grids"]}}
    d11["elements"][0]["materials"] = [{"name": "m", "cut": {"fgPattern": 1, "fgPatternKey": "L9:1"}}]
    _s11, e11, _p11 = synth_from_export(d11)
    ck("export_view_2d fgPatternKey 優先於 fgPattern（連結元件用 L9:1，不撞主文件的 1）", e11[0]["cands"] == ["L9:1"] and e11[0]["fg"] == "L9:1", str(e11[0]["cands"]))
    # ---- 0.7.20：連結模型圖樣（舊輸出主文件找不到）用同視圖 export_view_2d 的 fillPatterns 補；新輸出用 patternKey
    cpx = {"view": {"scale": 96}, "patterns": {"748": {"id": 748, "name": None, "error": "找不到 FillPatternElement"}},
           "cutElements": [{"id": 1, "cat": "Walls", "type": "x", "host": False, "parts": [{"layers": [
               {"resolved": {"fg": {"patternId": 748, "source": "typeCoarseScaleFill"}}}]}]}]}
    dx = json.loads(json.dumps(d)); dx["fillPatterns"]["748"] = d["fillPatterns"]["1"]
    _s, ex_, px_ = from_cut_patterns(cpx, dx)
    ck("舊輸出連結圖樣（error、無 grids）：以 export_view_2d 的 fillPatterns 補齊", px_["748"].get("name") == "T" and len(px_["748"]["grids"]) == 2 and ex_[0]["cands"] == [748], str(px_["748"].get("name")))
    cpk = {"view": {"scale": 96}, "patterns": {"L9:748": d["fillPatterns"]["1"]},
           "cutElements": [{"id": 1, "cat": "Walls", "type": "x", "host": False, "parts": [{"layers": [
               {"resolved": {"fg": {"patternId": 748, "patternKey": "L9:748", "source": "typeCoarseScaleFill"}}}]}]}]}
    _s2, ek, pk = from_cut_patterns(cpk, dx)
    ck("新輸出：patternKey 當候選圖樣鍵（連結文件的圖樣不與主文件同 id 混用）", ek[0]["cands"] == ["L9:748"] and "L9:748" in pk, str(ek[0]["cands"]))
    # ---- 0.7.22：斜視牆面上的表面圖樣（Sand 型：0°／120°／240°，Drafting，比例 96）
    sand = {"name": "SandLike", "target": "Drafting", "solid": False, "grids": [
        {"angleDeg": 0.0, "origin": [0.0, 0.0], "shift": 0.026667, "offset": 0.006667, "segments": [0.0011, 0.0189, 0.0011, 0.0189, 0.0011, 0.0389, 0.0011, 0.0189, 0.0011, 0.012233, 0.0011, 0.032233]},
        {"angleDeg": 120.0, "origin": [0.01, 0.003333], "shift": 0.026667, "offset": 0.006667, "segments": [0.0011, 0.0189, 0.0011, 0.0189, 0.0011, 0.0389, 0.0011, 0.0189, 0.0011, 0.012233, 0.0011, 0.032233]},
        {"angleDeg": 240.0, "origin": [0.013333, 0.016667], "shift": 0.026667, "offset": 0.006667, "segments": [0.0011, 0.0189, 0.0011, 0.0189, 0.0011, 0.0389, 0.0011, 0.0189, 0.0011, 0.012233, 0.0011, 0.032233]}]}
    SP = Pattern(2, sand, 96)
    s_obl, u0_t, sgn_t = math.sin(math.radians(7.5)), 1.37, -1

    def face_lines(u0, sgn, s):
        out_ = []
        for g in SP.grids:
            for k in range(-10, 60):
                bx, by_ = g.line_point(k, (0.0, 0.0))
                for m in range(-3, 12):
                    for c0, c1 in g.dashes:
                        p0 = (bx + (m * g.period + c0) * g.d[0], by_ + (m * g.period + c0) * g.d[1])
                        p1 = (bx + (m * g.period + c1) * g.d[0], by_ + (m * g.period + c1) * g.d[1])
                        if all(-20.0 <= q[0] <= 20.0 and 0.0 <= q[1] <= 8.0 for q in (p0, p1)):
                            out_.append((u0 + sgn * s * p0[0], p0[1], u0 + sgn * s * p1[0], p1[1]))
        return out_
    ofl = face_lines(u0_t, sgn_t, s_obl)
    ck("斜面合成資料有線（> 100 條）", len(ofl) > 100, "n=%d" % len(ofl))
    ang_set = sorted(set(round(math.degrees(math.atan2(l[3] - l[1], l[2] - l[0])) % 180.0, 1) for l in ofl))
    ck("斜面角度：0°／60°／120° → 0°／85.7°／94.3°（s＝sin7.5°）", any(abs(a - 85.7) < 0.2 for a in ang_set) and any(abs(a - 94.3) < 0.2 for a in ang_set) and 0.0 in ang_set, str(ang_set))
    ck("oblique_angle_deg(60, s)＝85.7、oblique_angle_deg(120, s)＝94.3", abs(oblique_angle_deg(60.0, s_obl) - 85.7) < 0.05 and abs(oblique_angle_deg(120.0, s_obl) - 94.3) < 0.05)
    ck("oblique_spacing：0° 不變、60° 縮成 d／6.64", abs(oblique_spacing(0.64, 0.0, s_obl) - 0.64) < 1e-9 and abs(oblique_spacing(0.64, 60.0, s_obl) - 0.64 / 6.6372) < 0.002, str(oblique_spacing(0.64, 60.0, s_obl)))
    fit = fit_surface(ofl, SP, s_obl, 0.02, 0.75)
    ck("fit_surface：全部命中（擬合 sgn、u0 正確）", fit is not None and len(fit["ok"]) == len(ofl) and fit["sgn"] == sgn_t, "None" if fit is None else "%d/%d sgn=%d u0=%.4f" % (len(fit["ok"]), len(ofl), fit["sgn"], fit["u0"]))
    fit_bad = fit_surface(ofl, SP, 1.0, 0.02, 0.75)   # 負對照：用錯的 s（當成沒壓縮）
    ck("負對照：s 用錯（1.0）配不上（None 或命中 < 20%）", fit_bad is None or len(fit_bad["ok"]) < 0.2 * len(ofl), "None" if fit_bad is None else str(len(fit_bad["ok"])))
    import random as _rnd
    _rnd.seed(7)
    junk = [(_rnd.uniform(-20, 20), _rnd.uniform(0, 8)) for _ in range(300)]
    junk_l = [(x, y, x + 0.03, y + 0.4) for x, y in junk]   # 隨機位置、近 85.7° 的短線
    fit_j = fit_surface(junk_l, SP, s_obl, 0.02, 0.75)
    ck("負對照：隨機位置的線（角度對、位置亂）不會被擬合收編（None 或命中 < 20%）", fit_j is None or len(fit_j["ok"]) < 0.2 * len(junk_l), "None" if fit_j is None else str(len(fit_j["ok"])))
    # 端到端：check() 中切面圖樣沒配上的線被表面圖樣收編，兩個分母都含，且 e["surface"] 沒給 s 時不收編
    dS = {"view": {"scale": 96, "viewType": "Section"}, "elements": [{"id": 5, "cat": "Walls", "type": "W"}],
          "lines": [{"e": 0, "cls": "cut", "p": [-20.0, 0.0, 20.0, 0.0]}, {"e": 0, "cls": "cut", "p": [20.0, 0.0, 20.0, 8.0]},
                    {"e": 0, "cls": "cut", "p": [20.0, 8.0, -20.0, 8.0]}, {"e": 0, "cls": "cut", "p": [-20.0, 8.0, -20.0, 0.0]}] +
                   [{"e": 0, "cls": "projection", "p": list(l), "w": 0.00025} for l in ofl]}
    patsS = {"1": d["fillPatterns"]["1"], "2": sand}
    eS = [{"id": 5, "index": 0, "cat": "Walls", "type": "W", "layers": 1, "fg": 1, "source": "materialCut", "cands": [1], "surface": {"cands": [2], "s": s_obl, "s_src": "合成"}}]
    stS = {}
    okS2, rateS2, gS = check(96, eS, patsS, dS, (0.0, 0.0), 0.02, 0.75, 1.0, 0.95, 0.001, out=lambda *_: None, stats_out=stS)
    ck("check()：表面圖樣收編全部斜面線（兩個分母 ≥ 99%、surfaceHits＝總數）", okS2 and stS["surfaceHits"] == len(ofl) and stS["strict"] >= 0.99 and "S:2" in gS, str(stS))
    eS0 = [dict(eS[0], surface={"cands": [2], "s": None, "s_src": None})]
    stS0 = {}
    okS0, _r0, _g0 = check(96, eS0, patsS, dS, (0.0, 0.0), 0.02, 0.75, 1.0, 0.95, 0.001, out=lambda *_: None, stats_out=stS0)
    ck("沒有斜視係數 s：不收編（命中率低、surfaceHits＝0）", (not okS0) and stS0["surfaceHits"] == 0 and stS0["strict"] < 0.2, str(stS0))
    ck("derive_oblique_s：牆厚 2.0、切面寬 2.0172 → s＝0.1305", abs(derive_oblique_s(2.0, [[0.0, 0.0, 2.0172, 0.0, 2.0172, 17.4, 0.0, 17.4]]) - 0.1305) < 0.0005)
    ck("derive_oblique_s：切面寬＝牆厚（正交）→ None", derive_oblique_s(2.0, [[0.0, 0.0, 2.0, 0.0]]) is None)
    print()
    print("結果：%s" % ("全部通過" if not fails else "有 %d 項未通過" % len(fails)))
    return 0 if not fails else 1


def main(argv=None):
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser(description="export_cut_patterns 驗證／離線推估", formatter_class=argparse.RawDescriptionHelpFormatter, epilog=__doc__)
    ap.add_argument("--estimate", metavar="EXPORT_2D")
    ap.add_argument("--check", nargs=2, metavar=("CUT_PATTERNS", "EXPORT_2D"))
    ap.add_argument("--from-export", action="store_true", help="--check 的第一個參數填 -，改用 export_view_2d 內的材料切面圖樣合成")
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--short-ft", type=float, default=1.0)
    ap.add_argument("--tol", type=float, default=0.02)
    ap.add_argument("--ang-tol", type=float, default=0.75)
    ap.add_argument("--min-hit", type=float, default=0.95)
    ap.add_argument("--gate-pattern", "--gate-patterns", dest="gate_patterns", default="Concrete", help="結束碼只看這些圖樣名稱（逗號分隔、不分大小寫，預設 Concrete）的命中率；本視圖沒出現就報錯（結束碼 2）；all＝改看整體命中率")
    ap.add_argument("--gate-basis", choices=["strict", "default", "both"], default="strict", help="0.7.21：閘門用哪個分母——strict（預設）＝所有短 projection 線；default＝排除沒命中且線寬異常的線；both＝兩個都要達標。報告一律印兩個命中率")
    ap.add_argument("--exclude-outside", action="store_true", help="0.7.20 算法：預設分母也排除「沒命中、只因在切面範圍外」的短線（A301 斜視牆面的表面圖樣靠它排除；範圍判斷對帷幕框、相鄰元件的切面線不可靠，所以 0.7.21 預設不排）")
    ap.add_argument("--no-model-origin", action="store_true", help="不替 Model 圖樣加上「模型原點在視圖 uv 的落點」位移（0.7.19 預設加；平面視圖本來就是 0,0）")
    ap.add_argument("--no-region-filter", action="store_true", help="不排除任何短 projection 線（預設分母會排除沒命中且線寬異常的線；加此旗標＝預設分母等於嚴格分母，重現 0.7.19 的算法）")
    ap.add_argument("--min-dash-ft", type=float, default=0.05)
    ap.add_argument("--shift", default="0,0")
    ap.add_argument("--json-out")
    a = ap.parse_args(argv)
    if a.selftest:
        return selftest()
    try:
        shift = tuple(float(x) for x in a.shift.split(","))
        assert len(shift) == 2
    except Exception:
        print("--shift 格式：du,dv（英呎）")
        return 2
    if a.estimate:
        d = load(a.estimate)
        res = estimate(d, a.short_ft, a.ang_tol)
        if a.json_out:
            with open(a.json_out, "w", encoding="utf-8") as f:
                json.dump(res, f, ensure_ascii=False, indent=1)
        return 0
    if a.check:
        cpp, ep = a.check
        d = load(ep)
        if a.from_export or cpp == "-":
            scale, els, pats = synth_from_export(d)
        else:
            scale, els, pats = from_cut_patterns(load(cpp), d)
        gate = [x for x in a.gate_patterns.split(",") if x.strip()]
        muv = (0.0, 0.0) if a.no_model_origin else model_origin_uv(d)
        try:
            ok, _, _g = check(scale, els, pats, d, shift, a.tol, a.ang_tol, a.short_ft, a.min_hit, a.min_dash_ft, gate=gate, model_uv=muv, region_filter=not a.no_region_filter, gate_basis=a.gate_basis, exclude_outside=a.exclude_outside)
        except GateError as ex:
            print("錯誤：%s" % ex)
            return 2
        return 0 if ok else 1
    ap.print_help()
    return 2


if __name__ == "__main__":
    sys.exit(main())
