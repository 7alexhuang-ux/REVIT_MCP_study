#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""diag_symbols.py - 0.7 診斷：export_family_symbols 直接取的線，哪些是「多出」、哪些是「缺少」，依子類別／線樣式分類，並出疊圖。

輸入：export_view_2d 輸出（--revit）與 export_family_symbols 輸出（--direct，完整診斷檔；同目錄 *_symbols.json／*_instances.json）。
逐實例把「該型主符號」貼回（directFlip），對同 uid 的 Revit 匯出線：
  多出線＝貼回線上離 Revit 線 > tol 的長度；依該線的 (cat, sub, gsType, kind) 彙整。
  缺少線＝Revit 線上離貼回符號 > tol 的長度；依 Revit 線 cls／lineStyle 彙整。
另分 variant==0（符號與該實例同群）與 variant>0（同型另一群，翻轉烤進幾何）兩類，區分「可見性」與「同型多群」兩種原因。
--plots N：每個類別抽 N 個實例畫疊圖到 --outdir（綠＝Revit 線，紅＝貼回直接線，黑點＝實例原點）。

用法：python diag_symbols.py --revit l1_revit.json --direct l1_direct.json --outdir diag [--tol-mm 10] [--plots 3]
"""
import argparse
import json
import math
import os
import sys
from collections import defaultdict

import numpy as np
from scipy.spatial import cKDTree

M_TO_FT = 1.0 / 0.3048
STEP = 0.02


def load(path):
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def place(local_polys, origin, bx, by, flip):
    sx = -1.0 if flip and "x" in flip else 1.0
    sy = -1.0 if flip and "y" in flip else 1.0
    out = []
    for p in local_polys:
        x = origin[0] + sx * p[:, 0] * bx[0] + sy * p[:, 1] * by[0]
        y = origin[1] + sx * p[:, 0] * bx[1] + sy * p[:, 1] * by[1]
        out.append(np.stack([x, y], axis=1))
    return out


def sample(poly, step=STEP):
    pts = []
    wts = []
    for i in range(len(poly) - 1):
        a, b = poly[i], poly[i + 1]
        L = float(np.hypot(*(b - a)))
        if L < 1e-9:
            continue
        n = max(1, int(math.ceil(L / step)))
        t = (np.arange(n) + 0.5) / n
        pts.append(a[None, :] + t[:, None] * (b - a)[None, :])
        wts.append(np.full(n, L / n))
    if not pts:
        return np.zeros((0, 2)), np.zeros(0)
    return np.concatenate(pts), np.concatenate(wts)


def build_revit(rd):
    v = rd["view"]
    o, r, up = v["origin"], v["right"], v["up"]
    by_e = defaultdict(list)
    for ln in rd["lines"]:
        e = ln.get("e", -1)
        if e < 0 or ln.get("cls") == "annotation":
            continue
        p = np.asarray(ln["p"], dtype=float).reshape(-1, 2)
        xy = np.empty_like(p)
        xy[:, 0] = o[0] + p[:, 0] * r[0] + p[:, 1] * up[0]
        xy[:, 1] = o[1] + p[:, 0] * r[1] + p[:, 1] * up[1]
        by_e[e].append((xy, ln))
    elems = {}
    for el in rd["elements"]:
        if el.get("uidSynthetic"):
            continue
        elems[el["uid"]] = el
    return elems, by_e


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--revit", required=True)
    ap.add_argument("--direct", required=True)
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--tol-mm", type=float, default=10.0)
    ap.add_argument("--arc-tol-mm", type=float, default=25.0, help="弧／曲線的容差：Revit 匯出把弧切成粗折線，與精確弧差最多約 15-20 mm")
    ap.add_argument("--only-v0", action="store_true", help="只算 variant==0 的實例（排除同型多群造成的誤差）")
    ap.add_argument("--plots", type=int, default=0)
    ap.add_argument("--cats", nargs="*", default=None)
    a = ap.parse_args()
    os.makedirs(a.outdir, exist_ok=True)
    tol = a.tol_mm / 304.8
    arc_tol = max(tol, a.arc_tol_mm / 304.8)
    rd = load(a.revit)
    dd = load(a.direct)
    stem = a.direct[:-5]
    sy = load(stem + "_symbols.json")
    ins = load(stem + "_instances.json")
    elems, by_e = build_revit(rd)
    # 型 -> 主符號線（含 cat/sub 等屬性）
    types = {}
    for t in sy["types"]:
        lines = []
        for l in t["lines"]:
            if len(l["p"]) < 4:
                continue
            lines.append({"poly": np.asarray(l["p"], dtype=float).reshape(-1, 2) * M_TO_FT, "cat": l.get("cat"), "sub": l.get("sub"),
                          "gs": l.get("gsType"), "kind": l.get("kind"), "pen": l.get("pen"), "patName": l.get("patName")})
        types[t["typeUniqueId"]] = {"lines": lines, "category": t.get("category"), "name": (t.get("familyName") or "") + " : " + (t.get("typeName") or "")}
    extra = defaultdict(lambda: defaultdict(float))     # category -> key -> 長度
    placed_tot = defaultdict(lambda: defaultdict(float))
    miss = defaultdict(lambda: defaultdict(float))
    miss_tot = defaultdict(float)
    byvar = defaultdict(lambda: defaultdict(float))     # (cat, variant0?) -> sums
    cand = defaultdict(list)
    for it in ins["instances"]:
        uid = it["uid"]
        el = elems.get(uid)
        if el is None:
            continue
        rev = by_e.get(el["i"], [])
        if not rev:
            continue
        cat = it.get("category")
        if a.cats and cat not in a.cats:
            continue
        if a.only_v0 and it.get("variant", 0) != 0:
            continue
        ty = types.get(it["type"])
        if not ty or not ty["lines"]:
            continue
        o = [c * M_TO_FT for c in it["origin"]]
        placed = place([l["poly"] for l in ty["lines"]], o, it["basisX"], it["basisY"], it.get("flip"))
        revpts, revw = [], []
        for xy, ln in rev:
            P, W = sample(xy)
            revpts.append(P)
            revw.append(W)
        allrev = np.concatenate(revpts) if revpts else np.zeros((0, 2))
        tree = cKDTree(allrev) if len(allrev) else None
        plc_samples = []
        for pl, ln in zip(placed, ty["lines"]):
            P, W = sample(pl)
            plc_samples.append((P, W))
        allplc = np.concatenate([p for p, _ in plc_samples]) if plc_samples else np.zeros((0, 2))
        ptree = cKDTree(allplc) if len(allplc) else None
        vflag = "v0" if it.get("variant", 0) == 0 else "v>0"
        arcpts = [P for (P, W), ln in zip(plc_samples, ty["lines"]) if len(P) and ln["kind"] not in ("Line", "PolyLine")]
        atree = cKDTree(np.concatenate(arcpts)) if arcpts else None
        for (P, W), ln in zip(plc_samples, ty["lines"]):
            if len(P) == 0:
                continue
            d = tree.query(P)[0] if tree is not None else np.full(len(P), np.inf)
            isarc = ln["kind"] not in ("Line", "PolyLine")
            thr = arc_tol if isarc else tol
            key = "%s|%s|%s|%s" % (ln["cat"], ln["sub"], ln["gs"], ln["kind"])
            ext = float(W[d > thr].sum())
            extra[cat][key] += ext
            placed_tot[cat][key] += float(W.sum())
            byvar[(cat, vflag)]["plc"] += float(W.sum())
            byvar[(cat, vflag)]["ext"] += ext
        for (xy, ln), P, W in zip(rev, revpts, revw):
            if len(P) == 0:
                continue
            d = ptree.query(P)[0] if ptree is not None else np.full(len(P), np.inf)
            if atree is not None:
                d = np.where(atree.query(P)[0] <= arc_tol, 0.0, d)
            key = "%s|%s|pen%s|%s" % (ln.get("cls"), ln.get("cat"), ln.get("pen"), ln.get("patName") or ln.get("pat"))
            m = float(W[d > tol].sum())
            miss[cat][key] += m
            miss_tot[cat] += float(W.sum())
            byvar[(cat, vflag)]["rev"] += float(W.sum())
            byvar[(cat, vflag)]["miss"] += m
        cand[cat].append((uid, it["id"], it.get("variant", 0), allrev, allplc, o))
    out = {"extra": {}, "missing": {}, "byVariant": {}}
    for cat in sorted(extra):
        rows = []
        for k, v in sorted(extra[cat].items(), key=lambda kv: -kv[1]):
            rows.append({"key": k, "extraFt": round(v, 2), "placedFt": round(placed_tot[cat][k], 2), "extraPct": round(100 * v / placed_tot[cat][k], 1) if placed_tot[cat][k] else None})
        out["extra"][cat] = rows
        out["missing"][cat] = [{"key": k, "missFt": round(v, 2)} for k, v in sorted(miss[cat].items(), key=lambda kv: -kv[1])][:12]
    for (cat, vf), s in byvar.items():
        out["byVariant"]["%s/%s" % (cat, vf)] = {k: round(v, 2) for k, v in s.items()}
        if s.get("plc"):
            out["byVariant"]["%s/%s" % (cat, vf)]["extraPct"] = round(100 * s.get("ext", 0) / s["plc"], 1)
        if s.get("rev"):
            out["byVariant"]["%s/%s" % (cat, vf)]["missPct"] = round(100 * s.get("miss", 0) / s["rev"], 1)
    with open(os.path.join(a.outdir, "diag.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    for cat in out["extra"]:
        print("== %s" % cat)
        for r in out["extra"][cat][:8]:
            print("  extra %-60s %7.1f / %7.1f ft  %s%%" % (r["key"], r["extraFt"], r["placedFt"], r["extraPct"]))
        for r in out["missing"][cat][:6]:
            print("  miss  %-60s %7.1f ft" % (r["key"], r["missFt"]))
    print("-- by variant")
    for k, v in sorted(out["byVariant"].items()):
        print("  %-32s %s" % (k, v))
    if a.plots:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        for cat, lst in cand.items():
            # 挑「問題最大」的：以 allplc 離 allrev 的多出長度排序
            for (uid, eid, var, allrev, allplc, o) in lst[:a.plots]:
                fig, ax = plt.subplots(figsize=(5, 5))
                if len(allrev):
                    ax.scatter(allrev[:, 0], allrev[:, 1], s=2, c="green", label="Revit export")
                if len(allplc):
                    ax.scatter(allplc[:, 0], allplc[:, 1], s=1, c="red", alpha=0.6, label="direct")
                ax.plot([o[0]], [o[1]], "k+")
                ax.set_aspect("equal")
                ax.set_title("%s id=%s v%s" % (cat, eid, var), fontsize=8)
                ax.legend(fontsize=6)
                fn = os.path.join(a.outdir, "%s_%s.png" % (cat.replace(" ", "_"), eid))
                fig.savefig(fn, dpi=110)
                plt.close(fig)
                print("plot", fn)


if __name__ == "__main__":
    sys.exit(main())
