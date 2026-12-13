#!/usr/bin/env python3
"""recompute_coarse_0721.py（0.7.21）

離線預演 0.7.21 的 Coarse 規則：只有 HostObject（牆、樓板、屋頂、天花板；型別是 HostObjAttributes）在 Coarse 時用「型別的 Coarse Scale Fill Pattern」，
族群實例（柱、結構柱、Slab Edge…）退回材料切面圖樣。用 0.7.20 的 export_cut_patterns 輸出（舊 resolved 把柱的前景判成 null）改寫成 0.7.21 的 resolved，
再餵給 check_cut_patterns.py 比較前後命中率。不碰 Revit。

判斷 HostObject 的代理：part.source＝"compoundStructure"（型別有複合結構＝HostObjAttributes 且有層）。這只是離線代理——
外掛 0.7.21 直接用 `type is HostObjAttributes`；差別只在「HostObjAttributes 但沒有複合結構」（例：帷幕牆型別），離線會被誤當成族群，實機以外掛輸出為準。
被改寫的元件：part.coarseScaleFill.usedForResolve＝true 且 part.source != compoundStructure。有覆寫（hasOverride）的元件不改（覆寫優先序與 Coarse 無關）。

用法：
  python -I DrawingExport/tools/recompute_coarse_0721.py CUT_0720.json OUT_0721.json
  python -I DrawingExport/tools/recompute_coarse_0721.py --selftest
"""
import json
import sys


def recompute(cp):
    """回傳 (新 cut.json dict, 被改寫的元件 [(id, cat, type)])。不修改輸入。"""
    cp = json.loads(json.dumps(cp))
    changed = []
    for ce in cp.get("cutElements", []):
        if ce.get("hasOverride"):
            continue
        touched = False
        for part in ce.get("parts", []):
            cs = part.get("coarseScaleFill") or {}
            if not cs.get("usedForResolve") or part.get("source") == "compoundStructure":
                continue
            for ly in part.get("layers", []):
                mc = ly.get("materialCut") or {}
                ly["resolved"] = {"fg": mc.get("fg"), "bg": mc.get("bg")}
                ly["resolvedFrom"] = "materialCut"
            cs["usedForResolve"] = False
            cs["hostObject"] = False
            cs["note"] = "0.7.21（離線預演）：非 HostObject（族群實例），Coarse 也用材料切面圖樣"
            touched = True
        if touched:
            changed.append((ce.get("id"), ce.get("cat"), ce.get("type")))
    st = cp.get("stats") or {}
    if "resolvedByCoarseFill" in st:
        st["resolvedByCoarseFill"] = sum(1 for ce in cp.get("cutElements", []) if any((p.get("coarseScaleFill") or {}).get("usedForResolve") for p in ce.get("parts", [])))
    return cp, changed


def selftest():
    fails = []

    def ck(name, cond):
        print(("PASS  " if cond else "FAIL  ") + name)
        if not cond:
            fails.append(name)

    wall_layer = {"resolved": {"fg": {"patternId": 1, "source": "typeCoarseScaleFill"}, "bg": None},
                  "materialCut": {"fg": {"patternId": 2, "source": "materialCut"}, "bg": None}}
    col_layer = {"resolved": {"fg": None, "bg": None},
                 "materialCut": {"fg": {"patternId": 21875, "color": "#000000", "source": "materialCut"}, "bg": None}}
    cp = {"stats": {"resolvedByCoarseFill": 2}, "cutElements": [
        {"id": 1, "cat": "Walls", "type": "w", "parts": [{"source": "compoundStructure", "coarseScaleFill": {"hasParameter": True, "usedForResolve": True}, "layers": [wall_layer]}]},
        {"id": 2, "cat": "Columns", "type": "c", "parts": [{"source": "materialIds", "coarseScaleFill": {"hasParameter": True, "usedForResolve": True}, "layers": [col_layer]}]},
        {"id": 3, "cat": "Columns", "type": "c", "hasOverride": True, "parts": [{"source": "materialIds", "coarseScaleFill": {"hasParameter": True, "usedForResolve": True}, "layers": [col_layer]}]},
    ]}
    out, ch = recompute(cp)
    ck("牆（compoundStructure）不改", out["cutElements"][0]["parts"][0]["layers"][0]["resolved"]["fg"]["patternId"] == 1)
    ck("柱改成材料圖樣 21875", out["cutElements"][1]["parts"][0]["layers"][0]["resolved"]["fg"]["patternId"] == 21875)
    ck("有覆寫的柱不動", out["cutElements"][2]["parts"][0]["layers"][0]["resolved"]["fg"] is None)
    ck("只回報改寫的柱 id 2", ch == [(2, "Columns", "c")])
    ck("輸入不被修改", cp["cutElements"][1]["parts"][0]["layers"][0]["resolved"]["fg"] is None)
    ck("stats.resolvedByCoarseFill 重算（牆 1＋有覆寫柱 1＝2）", out["stats"]["resolvedByCoarseFill"] == 2)
    print()
    print("結果：%s" % ("全部通過" if not fails else "有 %d 項未通過" % len(fails)))
    return 0 if not fails else 1


def main(argv):
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    if len(argv) == 1 and argv[0] == "--selftest":
        return selftest()
    if len(argv) != 2:
        print(__doc__)
        return 2
    with open(argv[0], encoding="utf-8") as f:
        cp = json.load(f)
    out, ch = recompute(cp)
    with open(argv[1], "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False)
    print("改寫 %d 個元件（非 HostObject、Coarse 時原本用型別粗略填充）：" % len(ch))
    for i, c, t in ch[:40]:
        print("  %s %s/%s" % (i, c, t))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
