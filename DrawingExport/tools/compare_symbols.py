#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""compare_symbols.py — 比較「export_family_symbols（直接取族群符號）」與 Revit 匯出圖面（標準答案），
並與 family_symbols.py（由匯出圖面反算）並列。

做法：把符號貼到每個實例（P = origin.xy + sx·lx·basisX.xy + sy·ly·basisY.xy，與網頁 placeSymbols 相同），
與 export_view_2d 輸出（a101_l1_vN.json）裡「同 uid 的元件」的線逐一比對（預設容差 1 cm＝0.0328 英呎）。
  涵蓋率（recall）＝ Revit 該元件線的長度中，落在貼回符號 tol 內的比例（長度加權，沿線每 ~1.5 mm 取樣）
  多出率（extra）＝ 貼回符號的長度中，離「同 uid 的 Revit 線」超過 tol 的比例（extraAny＝離「圖面上任何 Revit 線」超過 tol）
  線涵蓋＝ Revit 線被涵蓋 ≥ 90% 長度者占全部線數的比例

變體（同一批實例＝兩邊都有的 uid，才能並列）：
  directFlip   新指令符號＋新指令輸出的 flip（正式流程；0.7 起 flip＝鏡像等價分群的相對翻轉）
  directNoFlip 新指令符號，不翻轉（看 flip 的貢獻）
  directPeek   新指令符號＋偷看 Revit 圖面選最佳翻轉（上限參考，0.6 資料用它估計「翻轉修好後」的數字）
弧線容差 --arc-tol-mm（預設 25）：Revit 匯出把弧切成粗折線，與精確弧差最多約 15–20 mm，不放寬會把弧整條算成多出／缺少。
  fsPeek       family_symbols.py 反算符號＋「偷看 Revit 圖面」選 asIs／x／y／xy 中吻合最多者（cmp2 的作法，實際流程沒有這份資料）
  fsNoFlip     family_symbols.py 反算符號，不翻轉
（fs 反算符號來自同一張圖，對 fsPeek 是循環論證，只當上限參考。）

用法：
  python compare_symbols.py --revit a101_l1_v5.json --direct-stem C:/Temp/drawing2d/sym/l1 --fs symbols_v2.json [--tol-mm 10] [--out cmp.json]
      --direct-stem：export_family_symbols 的 outPath 去掉 .json（會讀 <stem>_symbols.json、<stem>_instances.json）
  python compare_symbols.py --selftest
"""
import argparse
import json
import math
import os
import sys

import numpy as np
from scipy.spatial import cKDTree

M_TO_FT = 1.0 / 0.3048
FLIPS = (None, "x", "y", "xy")
GROUPS = [("Doors", "門"), ("Plumbing Fixtures", "衛浴"), ("Lighting Fixtures", "燈具"), ("Specialty Equipment", "設備"), ("Furniture", "家具")]
STEP_FT = 0.005  # 取樣間距 ≈ 1.5 mm


# ---------------------------------------------------------------- 載入
def load_revit(path, skip_cls=("annotation",)):
    with open(path, "r", encoding="utf-8") as f:
        d = json.load(f)
    v = d["view"]
    o, r, up = v["origin"], v["right"], v["up"]
    by_e = {}
    for ln in d["lines"]:
        e = ln.get("e", -1)
        if e < 0 or ln.get("cls") in skip_cls:
            continue
        p = np.asarray(ln["p"], dtype=float).reshape(-1, 2)
        xy = np.empty_like(p)
        xy[:, 0] = o[0] + p[:, 0] * r[0] + p[:, 1] * up[0]
        xy[:, 1] = o[1] + p[:, 0] * r[1] + p[:, 1] * up[1]
        by_e.setdefault(e, []).append(xy)
    elems = {}
    for el in d["elements"]:
        if el.get("uidSynthetic"):
            continue
        elems[el["uid"]] = el
    return d, elems, by_e


def place(local_polys, origin, bx, by, flip):
    sx = -1.0 if flip and "x" in flip else 1.0
    sy = -1.0 if flip and "y" in flip else 1.0
    out = []
    for p in local_polys:
        x = origin[0] + sx * p[:, 0] * bx[0] + sy * p[:, 1] * by[0]
        y = origin[1] + sx * p[:, 0] * bx[1] + sy * p[:, 1] * by[1]
        out.append(np.stack([x, y], axis=1))
    return out


# ---------------------------------------------------------------- 距離
def seg_arrays(polys):
    A, B = [], []
    for p in polys:
        if len(p) >= 2:
            A.append(p[:-1])
            B.append(p[1:])
    if not A:
        return np.zeros((0, 2)), np.zeros((0, 2))
    return np.concatenate(A), np.concatenate(B)


def sample_polys(polys, step=STEP_FT):
    """回傳 (點 N×2, 權重 N, 線索引 N)。權重＝該點代表的長度。"""
    pts, wts, idx = [], [], []
    for li, p in enumerate(polys):
        for i in range(len(p) - 1):
            a, b = p[i], p[i + 1]
            L = float(np.hypot(*(b - a)))
            if L < 1e-9:
                continue
            n = max(1, int(math.ceil(L / step)))
            t = (np.arange(n) + 0.5) / n
            pts.append(a[None, :] + t[:, None] * (b - a)[None, :])
            wts.append(np.full(n, L / n))
            idx.append(np.full(n, li))
    if not pts:
        return np.zeros((0, 2)), np.zeros(0), np.zeros(0, dtype=int)
    return np.concatenate(pts), np.concatenate(wts), np.concatenate(idx)


def tree_dist(P, tree):
    """P(N,2) 到 KD 樹內取樣點的最近距離（取樣點間距 step 造成的低估誤差 ≤ step/2，容差判斷已預留）。"""
    if len(P) == 0:
        return np.zeros(0)
    if tree is None:
        return np.full(len(P), np.inf)
    return tree.query(P, k=1)[0]


def make_tree(P):
    return cKDTree(P) if len(P) else None


class Scene:
    """全圖 Revit 線的取樣點 KD 樹（extraAny 用）。"""

    def __init__(self, by_e, step):
        polys = [p for ls in by_e.values() for p in ls]
        self.tree = make_tree(sample_polys(polys, step)[0])


def eval_inst(placed, rev, tol, scene=None, arcs=None, arc_tol=None):
    """placed／rev：折線（平面英呎）列表。回傳加總用的數字。取樣間距取 tol/4（上限 STEP_FT）。
    arcs：與 placed 等長的 bool 串列（True＝弧／曲線），arc_tol＞tol 時弧線改用 arc_tol。
    原因（0.7 診斷）：Revit 匯出把弧切成粗折線，與精確弧最多差約 15–20 mm；直接取的是精確弧（Tessellate 較細），
    用 10 mm 容差會把弧整條算成「多出」，這是量測假象不是可見性問題。"""
    step = min(STEP_FT * 4, max(tol / 4.0, 0.001))
    Pp, Wp, Ip = sample_polys(placed, step)
    Pr, Wr, Ir = sample_polys(rev, step)
    use_arc = bool(arcs) and arc_tol is not None and arc_tol > tol and any(arcs)
    if use_arc and len(Pp):
        ia = np.asarray(arcs, dtype=bool)[Ip]
        thr_p = np.where(ia, arc_tol, tol)
        arc_polys = [pl for pl, a in zip(placed, arcs) if a]
        arc_tree = make_tree(sample_polys(arc_polys, step)[0])
    else:
        ia = np.zeros(len(Pp), dtype=bool)
        thr_p = np.full(len(Pp), tol)
        arc_tree = None
    dr = tree_dist(Pr, make_tree(Pp))   # Revit 樣本到貼回符號
    cov_mask = dr <= tol
    if arc_tree is not None and len(Pr):
        cov_mask = cov_mask | (tree_dist(Pr, arc_tree) <= arc_tol)
    dp = tree_dist(Pp, make_tree(Pr))   # 貼回符號樣本到同 uid Revit 線
    rev_len = float(Wr.sum())
    cov_len = float(Wr[cov_mask].sum())
    plc_len = float(Wp.sum())
    ext_len = float(Wp[dp > thr_p].sum())
    ext_any = 0.0
    if scene is not None and len(Pp):
        dany = tree_dist(Pp, scene.tree)
        ext_any = float(Wp[dany > thr_p].sum())
    lines_cov = 0
    if len(Wr):
        tot = np.bincount(Ir, weights=Wr, minlength=len(rev))
        got = np.bincount(Ir, weights=np.where(cov_mask, Wr, 0.0), minlength=len(rev))
        lines_cov = int(np.sum((tot > 0) & (got >= 0.9 * tot)))
    n_lines = int(sum(1 for p in rev if len(p) >= 2))
    return {"revLen": rev_len, "covLen": cov_len, "plcLen": plc_len, "extLen": ext_len, "extAnyLen": ext_any,
            "revLines": n_lines, "linesCov": lines_cov}


def add(acc, r):
    for k, v in r.items():
        acc[k] = acc.get(k, 0) + v


def summarize(acc):
    rl, pl = acc.get("revLen", 0.0), acc.get("plcLen", 0.0)
    return {
        "instances": acc.get("n", 0),
        "recall": round(acc.get("covLen", 0.0) / rl, 4) if rl > 0 else None,
        "extra": round(acc.get("extLen", 0.0) / pl, 4) if pl > 0 else None,
        "extraAny": round(acc.get("extAnyLen", 0.0) / pl, 4) if pl > 0 else None,
        "lineRecall": round(acc.get("linesCov", 0) / acc["revLines"], 4) if acc.get("revLines") else None,
        "revLenFt": round(rl, 2), "placedLenFt": round(pl, 2),
    }


# ---------------------------------------------------------------- 主流程
def load_direct(stem):
    with open(stem + "_symbols.json", "r", encoding="utf-8") as f:
        sy = json.load(f)
    with open(stem + "_instances.json", "r", encoding="utf-8") as f:
        ins = json.load(f)
    types = {}
    for t in sy["types"]:
        ls = [l for l in t["lines"] if len(l["p"]) >= 4]
        polys = [np.asarray(l["p"], dtype=float).reshape(-1, 2) * M_TO_FT for l in ls]
        arcs = [l.get("kind") not in (None, "Line", "PolyLine", "SolidFootprint") for l in ls]
        types[t["typeUniqueId"]] = {"polys": polys, "arcs": arcs, "category": t.get("category"), "consistency": t.get("consistency")}
    return types, ins["instances"]


def load_fs(path):
    with open(path, "r", encoding="utf-8") as f:
        d = json.load(f)
    types = {}
    for t in d["symbols"]:
        polys = [np.asarray(l["p"], dtype=float).reshape(-1, 2) for l in t["lines"] if len(l["p"]) >= 4]
        types[t["typeUniqueId"]] = {"polys": polys, "category": t.get("category")}
    return types


def run(revit_path, direct_stem, fs_path, tol_ft, only_cats=None, with_any=True, worst=12, arc_tol_ft=None):
    rd, elems, by_e = load_revit(revit_path)
    dtypes, dinst = load_direct(direct_stem)
    ftypes = load_fs(fs_path) if fs_path else {}
    scene = Scene(by_e, min(STEP_FT * 4, max(tol_ft / 4.0, 0.001))) if with_any else None

    variants = ["directFlip", "directNoFlip", "directPeek"] + (["fsPeek", "fsNoFlip"] if ftypes else [])
    acc = {v: {} for v in variants}                       # 類別 -> acc
    allacc = {v: {} for v in variants}
    cat_acc = {v: {} for v in variants}
    stats = {"directInstances": len(dinst), "matchedUid": 0, "noRevitLines": 0, "notInRevit": 0, "typeMissing": 0, "fsTypeMissing": 0, "linkSkipped": 0}
    per_inst = []
    for it in dinst:
        uid = it["uid"]
        el = elems.get(uid)
        if el is None:
            stats["notInRevit"] += 1
            continue
        rev = by_e.get(el["i"], [])
        if not rev:
            stats["noRevitLines"] += 1
            continue
        cat = it.get("category")
        if only_cats and cat not in only_cats:
            continue
        dt = dtypes.get(it["type"])
        if dt is None or not dt["polys"]:
            stats["typeMissing"] += 1
            continue
        base_type = it["type"].split("#v")[0]   # 0.7：同型不同群的鍵為 <uid>#v<N>；family_symbols.py 以基底 uid 為鍵
        if ftypes and base_type not in ftypes:
            stats["fsTypeMissing"] += 1
            continue
        stats["matchedUid"] += 1
        # directFlip
        o = [c * M_TO_FT for c in it["origin"]]
        bx, by_ = it["basisX"], it["basisY"]
        res = {}
        res["directFlip"] = eval_inst(place(dt["polys"], o, bx, by_, it.get("flip")), rev, tol_ft, scene, dt["arcs"], arc_tol_ft)
        res["directNoFlip"] = eval_inst(place(dt["polys"], o, bx, by_, None), rev, tol_ft, scene, dt["arcs"], arc_tol_ft)
        # directPeek：直接符號＋偷看 Revit 圖面選吻合最多的翻轉（上限參考；正式流程由 0.7 的鏡像等價分群算 flip，不偷看）
        bestp = None
        for fl in FLIPS:
            r_ = eval_inst(place(dt["polys"], o, bx, by_, fl), rev, tol_ft, None, dt["arcs"], arc_tol_ft)
            if bestp is None or r_["covLen"] > bestp[1]["covLen"]:
                bestp = (fl, r_)
        res["directPeek"] = eval_inst(place(dt["polys"], o, bx, by_, bestp[0]), rev, tol_ft, scene, dt["arcs"], arc_tol_ft)
        if ftypes:
            ft = ftypes[base_type]
            xf = el.get("transform")
            if xf:
                best = None
                for fl in FLIPS:
                    r = eval_inst(place(ft["polys"], xf["origin"], xf["basisX"], xf["basisY"], fl), rev, tol_ft, None)
                    if best is None or r["covLen"] > best[1]["covLen"]:
                        best = (fl, r)
                res["fsPeek"] = eval_inst(place(ft["polys"], xf["origin"], xf["basisX"], xf["basisY"], best[0]), rev, tol_ft, scene)
                res["fsNoFlip"] = eval_inst(place(ft["polys"], xf["origin"], xf["basisX"], xf["basisY"], None), rev, tol_ft, scene)
                res["_fsFlip"] = best[0]
        for v in variants:
            if v not in res:
                continue
            r = dict(res[v]); r["n"] = 1
            add(cat_acc[v].setdefault(cat, {}), r)
            add(allacc[v], r)
        rv = res["directFlip"]
        per_inst.append({"uid": uid, "id": it.get("id"), "category": cat, "flip": it.get("flip"), "fit": it.get("fit"),
                         "recall": round(rv["covLen"] / rv["revLen"], 4) if rv["revLen"] > 0 else None,
                         "extra": round(rv["extLen"] / rv["plcLen"], 4) if rv["plcLen"] > 0 else None,
                         "fsFlip": res.get("_fsFlip")})

    table = {}
    cats = sorted({c for v in variants for c in cat_acc[v]})
    order = [g for g, _ in GROUPS if g in cats] + [c for c in cats if c not in dict(GROUPS)]
    for c in order:
        table[c] = {v: summarize(cat_acc[v].get(c, {})) for v in variants}
    table["ALL"] = {v: summarize(allacc[v]) for v in variants}
    per_inst.sort(key=lambda x: (x["recall"] if x["recall"] is not None else 9))
    return {"revit": os.path.basename(revit_path), "tolFt": tol_ft, "stats": stats, "table": table, "worstInstances": per_inst[:worst]}


def print_table(res):
    labels = dict(GROUPS)
    st = res["stats"]
    print("tol = %.4f ft（%.1f mm）  直接符號實例 %d，同 uid 並有 Revit 線 %d；Revit 無此 uid %d、無線 %d、型缺符號 %d" % (
        res["tolFt"], res["tolFt"] * 304.8, st["directInstances"], st["matchedUid"], st["notInRevit"], st["noRevitLines"], st["typeMissing"]))
    variants = list(next(iter(res["table"].values())).keys())
    hdr = "%-26s %5s " % ("類別", "實例") + " ".join("%-22s" % v for v in variants)
    print(hdr)
    print("%-26s %5s " % ("", "") + " ".join("%-22s" % "recall / extra / extraAny" for _ in variants))
    for c, row in res["table"].items():
        n = row[variants[0]]["instances"]
        cells = []
        for v in variants:
            s = row[v]
            f = lambda x: "  -  " if x is None else "%5.1f" % (x * 100)
            cells.append("%-22s" % ("%s/%s/%s" % (f(s["recall"]), f(s["extra"]), f(s["extraAny"]))))
        print("%-26s %5d " % ((labels.get(c, "") + " " + c).strip(), n) + " ".join(cells))


# ---------------------------------------------------------------- 自測
def _selftest():
    import tempfile
    tmp = tempfile.mkdtemp(prefix="cmpsym_")
    # 符號（本地英呎）：門扇線＋四分之一弧＋非對稱短線
    arc = [[3 * math.cos(math.radians(a)), 3 * math.sin(math.radians(a))] for a in range(0, 91, 6)]
    local = [[[0, 0], [3, 0]], arc, [[0, 0], [0, 1.5]]]
    ang = math.radians(30)
    bx = [math.cos(ang), math.sin(ang), 0.0]
    by = [-math.sin(ang), math.cos(ang), 0.0]
    origin = [20.0, 10.0, 0.0]
    view = {"id": 1, "name": "t", "viewType": "FloorPlan", "origin": [0.0, 0.0, 5.0], "right": [1, 0, 0], "up": [0, 1, 0], "viewDir": [0, 0, -1]}

    def rev_lines_for(flip):
        out = []
        for pts in local:
            P = place([np.asarray(pts, dtype=float)], origin, bx, by, flip)[0]
            out.append({"e": 0, "p": [float(c) for xy in P for c in (xy[0] - view["origin"][0], xy[1] - view["origin"][1])], "cls": "projection"})
        return out

    revit = {"view": view, "elements": [{"i": 0, "id": 11, "uid": "U1", "cat": "Doors", "transform": {
        "origin": origin, "basisX": bx, "basisY": by, "basisZ": [0, 0, 1], "typeUniqueId": "T1"}}],
        "lines": rev_lines_for("y")}  # Revit 實際畫的是 y 翻轉
    rp = os.path.join(tmp, "revit.json")
    json.dump(revit, open(rp, "w"))
    stem = os.path.join(tmp, "d")
    json.dump({"types": [{"typeUniqueId": "T1", "category": "Doors", "consistency": 1.0,
                          "lines": [{"p": [c * 0.3048 for xy in pts for c in xy]} for pts in local]}]}, open(stem + "_symbols.json", "w"))
    json.dump({"instances": [{"uid": "U1", "id": 11, "category": "Doors", "type": "T1",
                              "origin": [c * 0.3048 for c in origin], "basisX": bx, "basisY": by, "basisZ": [0, 0, 1], "flip": "y", "fit": 1.0}]},
              open(stem + "_instances.json", "w"))
    fsp = os.path.join(tmp, "fs.json")
    json.dump({"symbols": [{"typeUniqueId": "T1", "category": "Doors", "lines": [{"p": [c for xy in pts for c in xy]} for pts in local]}]}, open(fsp, "w"))
    res = run(rp, stem, fsp, 0.0328)
    t = res["table"]["Doors"]
    fails = []

    def chk(c, m):
        if not c:
            fails.append(m)

    chk(t["directFlip"]["recall"] >= 0.999 and t["directFlip"]["extra"] <= 0.001, "directFlip 應完全吻合 %s" % t["directFlip"])
    chk(t["directNoFlip"]["recall"] < 0.9 or t["directNoFlip"]["extra"] > 0.1, "directNoFlip 應明顯變差 %s" % t["directNoFlip"])
    chk(t["fsPeek"]["recall"] >= 0.999, "fsPeek 偷看後應吻合 %s" % t["fsPeek"])
    chk(t["fsNoFlip"]["recall"] < 0.9 or t["fsNoFlip"]["extra"] > 0.1, "fsNoFlip 應變差 %s" % t["fsNoFlip"])
    chk(res["worstInstances"][0]["fsFlip"] == "y", "偷看偵測的翻轉應為 y：%s" % res["worstInstances"][0])
    if fails:
        print("SELFTEST FAIL")
        for f in fails:
            print("  -", f)
        return 1
    print("SELFTEST OK: directFlip %.3f/%.3f，directNoFlip %.3f/%.3f，fsPeek %.3f，fsNoFlip %.3f" % (
        t["directFlip"]["recall"], t["directFlip"]["extra"], t["directNoFlip"]["recall"], t["directNoFlip"]["extra"],
        t["fsPeek"]["recall"], t["fsNoFlip"]["recall"]))
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser(description="export_family_symbols 與 Revit 匯出圖面／family_symbols.py 並列比對")
    ap.add_argument("--revit", help="export_view_2d 輸出（0.2.0 以上，元件含 transform）")
    ap.add_argument("--direct-stem", help="export_family_symbols outPath 去掉 .json")
    ap.add_argument("--fs", help="family_symbols.py 的 symbols.json（選用，沒給就不並列）")
    ap.add_argument("--tol-mm", type=float, default=10.0, help="容差（毫米，預設 10＝1 cm）")
    ap.add_argument("--categories", nargs="*", help="只比這些類別（預設全部）")
    ap.add_argument("--arc-tol-mm", type=float, default=25.0, help="弧線的容差（毫米，預設 25；Revit 匯出把弧切粗，與精確弧差約 15–20 mm；0＝與一般容差相同）")
    ap.add_argument("--no-any", action="store_true", help="不算 extraAny（較快）")
    ap.add_argument("--out", help="寫出 metrics JSON")
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args(argv)
    if a.selftest:
        return _selftest()
    if not (a.revit and a.direct_stem):
        ap.error("需要 --revit 與 --direct-stem（或 --selftest）")
    res = run(a.revit, a.direct_stem, a.fs, a.tol_mm / 304.8, set(a.categories) if a.categories else None, not a.no_any,
              arc_tol_ft=(a.arc_tol_mm / 304.8) if a.arc_tol_mm > 0 else None)
    print_table(res)
    if a.out:
        with open(a.out, "w", encoding="utf-8") as f:
            json.dump(res, f, ensure_ascii=False, indent=1)
        print("-> " + a.out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
