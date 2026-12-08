#!/usr/bin/env python3
"""check_footprint_categories.py（0.7.14）

核對 export_family_symbols 的 footprintCategories（只對指定類別取「沒有曲線實例」的實體輪廓）是否真的只動到指定類別。
輸入是 compare_symbols.py 的輸出（run_family_symbols.ps1 產生的 <Name>_cmp.json）：基準（不開）與開啟（footprintCategories）各一份。

  A. 範圍：不在 --categories 內的類別，recall／extra 與基準相同（容差 --tol 個百分點，預設 0.1）。
     不同＝輪廓漏到別的類別（0.7.13 整包開啟時的現象：豎框、柱、Site 的 extra 變糟）。
  B. 效益：在 --categories 內的類別，recall 不得低於基準（容差 --tol）；印出 recall／extra 的變化。
  C. 整體：ALL 的 extra 增加不超過 --max-extra-rise（預設 3 個百分點）；recall 不得下降。

用法：
  python DrawingExport/tools/check_footprint_categories.py <base_cmp.json> <fp_cmp.json> --categories Furniture "Specialty Equipment" [--key directFlip] [--tol 0.1] [--max-extra-rise 3]
  python DrawingExport/tools/check_footprint_categories.py --selftest
      離線：用內嵌的合成表驗證判斷邏輯（含「0.7.13 全類別開啟」的失敗案例應被抓到）；不代表外掛輸出。

單位：recall／extra 為 0–1 比例，輸出以百分比顯示。結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。不碰 Revit。
"""
import argparse
import json
import sys


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def norm(s):
    s = (s or "").strip().lower()
    if s.startswith("ost_"):
        s = s[4:]
    for ch in (" ", "_", "-"):
        s = s.replace(ch, "")
    return s.replace("speciality", "specialty")


def cell(table, cat, key):
    c = table.get(cat, {}).get(key)
    if not c:
        return None
    return c.get("recall"), c.get("extra"), c.get("instances")


def check(base, fp, cats, key="directFlip", tol=0.1, max_extra_rise=3.0, out=print):
    bt, ft = base.get("table", {}), fp.get("table", {})
    allowed = {norm(c) for c in cats}
    fails = 0
    out("類別                      基準 recall/extra      開啟 recall/extra      Δrecall  Δextra   n(比對實例數)  判定")
    for cat in sorted(set(bt) | set(ft)):
        if cat == "ALL":
            continue
        b, f = cell(bt, cat, key), cell(ft, cat, key)
        inlist0 = norm(cat) in allowed
        if (b is None or b[0] is None) and f is not None and f[0] is not None:
            # 基準沒有這個類別的比對實例、開啟後出現＝這個類別因輪廓才取得符號
            if inlist0:
                out("%-25s 基準無符號 → 開啟後 recall %.1f / extra %.1f   [指定] ok（新增）" % (cat, f[0] * 100, f[1] * 100))
            else:
                out("%-25s 基準無符號 → 開啟後 recall %.1f / extra %.1f   FAIL 範圍外類別新增了符號（輪廓漏到別的類別）" % (cat, f[0] * 100, f[1] * 100))
                fails += 1
            continue
        if b is None or f is None or b[0] is None or f[0] is None:
            out("%-25s 缺資料（開啟後沒有此類別）" % cat)
            continue
        dr, de = (f[0] - b[0]) * 100, (f[1] - b[1]) * 100
        inlist = norm(cat) in allowed
        verdict = "ok"
        if not inlist and (abs(dr) > tol or abs(de) > tol):
            verdict = "FAIL 範圍外類別被動到"
            fails += 1
        elif inlist and dr < -tol:
            verdict = "FAIL 指定類別 recall 下降"
            fails += 1
        out("%-25s %6.1f / %-6.1f        %6.1f / %-6.1f       %+7.1f  %+7.1f   n=%s→%s %s%s" % (
            cat, b[0] * 100, b[1] * 100, f[0] * 100, f[1] * 100, dr, de, b[2], f[2], "[指定] " if inlist else "", verdict))
    b, f = cell(bt, "ALL", key), cell(ft, "ALL", key)
    if b and f and b[0] is not None and f[0] is not None:
        dr, de = (f[0] - b[0]) * 100, (f[1] - b[1]) * 100
        verdict = "ok"
        if de > max_extra_rise:
            verdict = "FAIL ALL extra 上升超過 %.1f 點" % max_extra_rise
            fails += 1
        if dr < -tol:
            verdict = "FAIL ALL recall 下降"
            fails += 1
        out("%-25s %6.1f / %-6.1f        %6.1f / %-6.1f       %+7.1f  %+7.1f   %s" % ("ALL", b[0] * 100, b[1] * 100, f[0] * 100, f[1] * 100, dr, de, verdict))
    else:
        out("ALL 缺資料")
        fails += 1
    return fails


def _tbl(rows):
    return {"table": {k: {"directFlip": {"recall": v[0], "extra": v[1], "instances": 1}} for k, v in rows.items()}}


def selftest():
    base = _tbl({"Furniture": (0.40, 0.00), "Specialty Equipment": (0.55, 0.01), "Columns": (0.60, 0.02), "Site": (0.50, 0.03), "ALL": (0.558, 0.031)})
    good = _tbl({"Furniture": (1.00, 0.00), "Specialty Equipment": (0.80, 0.02), "Columns": (0.60, 0.02), "Site": (0.50, 0.03), "ALL": (0.62, 0.035)})
    # 0.7.13 全類別開啟：柱、Site 的 extra 暴增、ALL recall 掉到 10.8（審查實測數字）
    allcat = _tbl({"Furniture": (1.00, 0.00), "Specialty Equipment": (0.80, 0.02), "Columns": (0.55, 0.203), "Site": (0.20, 0.855), "ALL": (0.108, 0.247)})
    quiet = lambda *_a, **_k: None
    ok = True
    r1 = check(base, good, ["Furniture", "Specialty Equipment"], out=quiet)
    r2 = check(base, allcat, ["Furniture", "Specialty Equipment"], out=quiet)
    r3 = check(base, good, ["furniture", "OST_SpecialityEquipment"], out=quiet)
    leak = _tbl({"Furniture": (1.00, 0.00), "Specialty Equipment": (0.80, 0.02), "Columns": (0.60, 0.02), "Site": (0.50, 0.03), "Curtain Wall Mullions": (0.30, 0.272), "ALL": (0.62, 0.035)})
    r4 = check(base, leak, ["Furniture", "Specialty Equipment"], out=quiet)
    for name, got, want in (("只開兩類（合成）", r1, 0), ("全類別開啟（0.7.13 數字）應被抓到", r2, True), ("類別名大小寫／OST_／Speciality 拼法", r3, 0), ("基準沒有、開啟後多出範圍外類別應被抓到", r4, True)):
        good_ = (got > 0) if want is True else (got == want)
        print("selftest %-34s fails=%d  %s" % (name, got, "OK" if good_ else "NG"))
        ok = ok and good_
    return 0 if ok else 1


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("base", nargs="?")
    ap.add_argument("fp", nargs="?")
    ap.add_argument("--categories", nargs="+", default=["Furniture", "Specialty Equipment"])
    ap.add_argument("--key", default="directFlip")
    ap.add_argument("--tol", type=float, default=0.1)
    ap.add_argument("--max-extra-rise", type=float, default=3.0)
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args()
    if a.selftest:
        return selftest()
    if not a.base or not a.fp:
        print("需要 <base_cmp.json> <fp_cmp.json>（或 --selftest）")
        return 2
    try:
        base, fp = load(a.base), load(a.fp)
        assert "table" in base and "table" in fp
    except Exception as ex:
        print("輸入不合格：%s" % ex)
        return 2
    fails = check(base, fp, a.categories, a.key, a.tol, a.max_extra_rise)
    print("結果：", "全部通過" if fails == 0 else "有 %d 項未通過" % fails)
    return 0 if fails == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
