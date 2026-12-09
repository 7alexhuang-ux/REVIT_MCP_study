#!/usr/bin/env python3
"""check_levels.py（0.7.21）

核對 export_levels 的輸出與同視圖 export_view_2d（剖面／立面視圖的 Level 線）：
  A. 每條有 viewPathUv 的 Level：horizontalInView＝true（剖面／立面的 Level 線是水平線）；
  B. 有 expectedVFt 時，vFt 與 expectedVFt 相等（Level 高度 − 視圖原點高度，容差 --tol-ft）；
  C. export_view_2d 裡類別 Levels 的線：每條 Level 都能找到一條水平線，v 與 export_levels 的 v 相差 ≤ --tol-ft（單位英呎；export_levels 的 uv 是公尺，內部換算）；
  D. export_view_2d 裡類別 Levels 的文字：每個可見 Level 的名稱都出現在文字中（標頭文字）。
  E. 數量：export_levels 的 levels（visibleInView）數與 export_view_2d 裡類別 Levels 的元件數相同（不同只報告，不判失敗：Level 線被 Scope Box／裁剪框截掉時 2D 匯出可能不含）。
用法：
  python -I DrawingExport/tools/check_levels.py LEVELS.json EXPORT_2D.json
  python -I DrawingExport/tools/check_levels.py --selftest
結束碼：0＝A～D 全過、1＝有失敗、2＝輸入不合格。
"""
import argparse
import json
import sys

M_PER_FT = 0.3048


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def level_lines_v(d2):
    """export_view_2d：類別 Levels 的元件 → [(元件 i, 水平線 v（英呎）)]；線端 v 相差 < 1e-3 ft 才算水平。"""
    idx = {e["i"] if "i" in e else k: e for k, e in enumerate(d2.get("elements", [])) if (e.get("cat") == "Levels")}
    out = []
    for l in d2.get("lines", []):
        e = l.get("e", -1)
        if e not in idx:
            continue
        p = l.get("p") or []
        if len(p) < 4:
            continue
        vs = p[1::2]
        if max(vs) - min(vs) < 1e-3:
            out.append((e, sum(vs) / len(vs)))
    return idx, out


def check(lv, d2, tol_ft=0.02, out=print):
    ok = True
    levels = [x for x in lv.get("levels", []) if x.get("visibleInView") and x.get("viewPathUv")]
    out("視圖 %s（%s）：可見且有線的 Level %d 條" % ((lv.get("view") or {}).get("name"), (lv.get("view") or {}).get("viewType"), len(levels)))
    if not levels:
        out("沒有可比對的 Level（平面視圖不畫 Level 線；剖面／立面視圖卻是 0 條＝請查 warnings）")
        return (lv.get("view") or {}).get("kind") == "plan"
    # A
    bad = [x["name"] for x in levels if x.get("horizontalInView") is not True]
    out("A. Level 線在視圖 uv 水平：%s" % ("OK" if not bad else "FAIL（%s）" % "、".join(bad)))
    ok &= not bad
    # B
    bad = []
    n = 0
    for x in levels:
        if "expectedVFt" in x:
            n += 1
            if abs(x["expectedVFt"] - x["vFt"]) > tol_ft:
                bad.append("%s（預期 %.3f、實際 %.3f）" % (x["name"], x["expectedVFt"], x["vFt"]))
    out("B. vFt＝Level 高度−視圖原點高度（%d 條有預期值）：%s" % (n, "OK" if not bad else "FAIL " + "；".join(bad)))
    ok &= not bad
    # C／D
    idx, lines = level_lines_v(d2)
    out("export_view_2d：類別 Levels 的元件 %d 個、水平線 %d 條" % (len(idx), len(lines)))
    vs = [v for _, v in lines]
    bad = []
    for x in levels:
        uv = x["viewPathUv"]
        v_ft = uv[1] / M_PER_FT
        if not any(abs(v_ft - v) <= tol_ft for v in vs):
            bad.append("%s（v＝%.3f ft）" % (x["name"], v_ft))
    out("C. 每個 Level 在 export_view_2d 找得到對應水平線（容差 %.3f ft）：%s" % (tol_ft, "OK" if not bad else "FAIL 找不到：" + "；".join(bad)))
    ok &= not bad
    texts = " ".join((t.get("s") or "") for t in d2.get("texts", []) if t.get("e") in idx)
    bad = [x["name"] for x in levels if (x.get("name") or "") not in texts]
    out("D. 每個可見 Level 的名稱出現在標頭文字（export_view_2d 的 Levels 文字）：%s" % ("OK" if not bad else "FAIL 找不到：" + "、".join(bad)))
    ok &= not bad
    out("E.（資訊）export_levels 可見 Level %d 個；export_view_2d 的 Levels 元件 %d 個%s" % (len(levels), len(idx), "" if len(levels) == len(idx) else "（不同，不判失敗）"))
    out("結果：%s" % ("全部通過" if ok else "有未通過項"))
    return ok


def _synth(break_name=False, shift=0.0):
    ft = 1.0
    lv = {"view": {"name": "S", "viewType": "Section", "kind": "section"}, "levels": [
        {"id": 1, "name": "L1", "visibleInView": True, "viewPathUv": [0.0, 3.0 * M_PER_FT, 10.0 * M_PER_FT, 3.0 * M_PER_FT], "horizontalInView": True, "expectedVFt": 3.0, "vFt": 3.0},
        {"id": 2, "name": "L2", "visibleInView": True, "viewPathUv": [0.0, 15.0 * M_PER_FT, 10.0 * M_PER_FT, 15.0 * M_PER_FT], "horizontalInView": True, "expectedVFt": 15.0, "vFt": 15.0 + shift},
        {"id": 3, "name": "hidden", "visibleInView": False},
    ]}
    d2 = {"elements": [{"i": 0, "cat": "Levels"}, {"i": 1, "cat": "Levels"}, {"i": 2, "cat": "Walls"}],
          "lines": [{"e": 0, "p": [0, 3.0, 10, 3.0]}, {"e": 1, "p": [0, 15.0, 10, 15.0]}, {"e": 2, "p": [0, 0, 0, 20]}],
          "texts": [{"e": 0, "s": "L1\r"}, {"e": 1, "s": "L2 15'-0\""}]}
    if break_name:
        d2["texts"] = [{"e": 0, "s": "L1\r"}]
    return lv, d2


def selftest():
    fails = []

    def ck(name, cond):
        print(("PASS  " if cond else "FAIL  ") + name)
        if not cond:
            fails.append(name)

    q = lambda *_: None
    lv, d2 = _synth()
    ck("全部對得上：通過", check(lv, d2, out=q))
    lv, d2 = _synth(break_name=True)
    ck("標頭文字少一個名稱：未通過", not check(lv, d2, out=q))
    lv, d2 = _synth(shift=0.5)
    ck("vFt 與預期差 0.5 ft：未通過", not check(lv, d2, out=q))
    lv, d2 = _synth()
    lv["levels"][0]["horizontalInView"] = False
    ck("Level 線不水平：未通過", not check(lv, d2, out=q))
    lv, d2 = _synth()
    d2["lines"][1]["p"] = [0, 14.0, 10, 14.0]
    ck("2D 匯出裡 L2 水平線在別的高度：未通過", not check(lv, d2, out=q))
    lv = {"view": {"name": "P", "viewType": "FloorPlan", "kind": "plan"}, "levels": []}
    ck("平面視圖沒有 Level 線：通過（預期）", check(lv, {"elements": [], "lines": [], "texts": []}, out=q))
    lv = {"view": {"name": "S", "viewType": "Section", "kind": "section"}, "levels": []}
    ck("剖面視圖卻 0 條 Level：未通過", not check(lv, {"elements": [], "lines": [], "texts": []}, out=q))
    print()
    print("結果：%s" % ("全部通過" if not fails else "有 %d 項未通過" % len(fails)))
    return 0 if not fails else 1


def main(argv=None):
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser(description="export_levels 驗證", formatter_class=argparse.RawDescriptionHelpFormatter, epilog=__doc__)
    ap.add_argument("levels", nargs="?")
    ap.add_argument("export2d", nargs="?")
    ap.add_argument("--tol-ft", type=float, default=0.02)
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args(argv)
    if a.selftest:
        return selftest()
    if not a.levels or not a.export2d:
        ap.print_help()
        return 2
    return 0 if check(load(a.levels), load(a.export2d), a.tol_ft) else 1


if __name__ == "__main__":
    sys.exit(main())
