#!/usr/bin/env python3
"""check_line_widths.py（0.7.6；0.7.7 補筆號核對）

驗證「匯出檔的 wmm 是否等於 Revit 給該筆號、在該視圖比例下的線寬表值」。
這只證明「匯出線寬＝Revit 回報的值」；「紙面毫米」另需 PDF 或 UI 線寬表對照
（1:96 與 1:100 的線寬表值相同，本測分不出這兩個比例）。

輸入：
  1. export_view_2d 的輸出 JSON（lines[].wmm、view.scale）
  2. probe_line_weights 的輸出 JSON（tableMm＝{筆號: {比例: 毫米}}）

做法（不假設任何換算公式）：
  - 取匯出檔 view.scale；probe 沒有這個比例就列出已有的比例並結束（要重跑 probe_line_weights 並把 scales 帶上該比例）。
  - 匯出檔裡每一種出現的線寬（wmm）都去找該比例下的線寬表是否有相同值（容差 --tol，預設 0.002 mm）。
  - 全部命中＝wmm 就是線寬表在該比例的厚度（含比例）；有沒命中的列出來，並提示最接近的筆號與其他比例是否命中。

用法：
  python DrawingExport/tools/check_line_widths.py <export.json> <probe.json> [--tol 0.002]
"""
import argparse
import json
import sys
from collections import Counter


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def nearest(table, scale, w):
    best = None
    for pen, row in table.items():
        v = row.get(str(scale))
        if v is None:
            continue
        d = abs(v - w)
        if best is None or d < best[0]:
            best = (d, int(pen), v)
    return best


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("export")
    ap.add_argument("probe")
    ap.add_argument("--tol", type=float, default=0.002)
    a = ap.parse_args()
    ex = load(a.export)
    pr = load(a.probe)
    table = pr.get("tableMm") or {}
    scale = int(ex["view"]["scale"])
    scales = sorted({int(s) for row in table.values() for s in row})
    print("匯出檔：view=%s scale=1:%d  lines=%d" % (ex["view"].get("name"), scale, len(ex.get("lines", []))))
    print("probe：kind=%s scales=%s analysis=%s" % (pr.get("kind"), scales, json.dumps(pr.get("analysis"), ensure_ascii=False)))
    if str(scale) not in {str(s) for s in scales}:
        print("probe 沒有比例 1:%d 的取樣；請重跑 probe_line_weights 並在 scales 帶上 %d。" % (scale, scale))
        return 2
    cnt = Counter(round(l["wmm"], 4) for l in ex.get("lines", []) if l.get("wmm") and l["wmm"] > 0)
    total = sum(cnt.values())
    miss_lines = 0
    print("\n%-10s %8s  %s" % ("wmm", "線數", "線寬表（1:%d）最接近筆號" % scale))
    for w, n in sorted(cnt.items()):
        b = nearest(table, scale, w)
        hit = b is not None and b[0] <= a.tol
        if not hit:
            miss_lines += n
        others = []
        if not hit:
            for s2 in scales:
                if s2 != scale:
                    b2 = nearest(table, s2, w)
                    if b2 is not None and b2[0] <= a.tol:
                        others.append("1:%d 的筆號 %d" % (s2, b2[1]))
        print("%-10.4f %8d  %s%s" % (
            w, n,
            ("筆號 %d（表值 %.4f）" % (b[1], b[2])) if hit else ("未命中；最接近 筆號 %d（表值 %.4f，差 %.4f）" % (b[1], b[2], b[0]) if b else "（該比例無資料）"),
            ("；其他比例命中：" + "、".join(others)) if others else ""))
    print("\n結論：%s（未命中 %d / %d 線）" % (
        "全部命中＝匯出線寬是 Revit 給該筆號在該比例的線寬表值（紙面毫米另待 PDF／UI 對照）" if miss_lines == 0 else "有線寬不在線寬表裡（可能是 hairline／元件覆寫／換算假設不成立，見上表）",
        miss_lines, total))

    # 0.7.7：筆號核對。匯出線的 pen 欄位只是「類別物件樣式筆號」推定（元件層級覆寫不反映），以 wmm 為準；
    # 這裡由 wmm 反查該比例下哪些筆號有同樣厚度，數 pen 欄位不在其中的線。
    by_w = {}
    for pen, row in table.items():
        v = row.get(str(scale))
        if v is not None:
            by_w.setdefault(round(v, 4), set()).add(int(pen))

    def pens_of(w):
        out = set()
        for tw, ps in by_w.items():
            if abs(tw - w) <= a.tol:
                out |= ps
        return out

    mism = Counter()
    nopen = 0
    checked = 0
    for l in ex.get("lines", []):
        w = l.get("wmm")
        if not w or w <= 0:
            continue
        cand = pens_of(w)
        if not cand:
            continue
        checked += 1
        pn = l.get("pen")
        if pn is None or pn < 1:
            nopen += 1
            continue
        if pn not in cand:
            mism[(pn, tuple(sorted(cand)))] += 1
    mtotal = sum(mism.values())
    print("\n筆號核對（pen 欄位 vs 由 wmm 反查的筆號）：可反查 %d 線；pen 欄位無效（<1 或缺）%d；pen 欄位與反查筆號不一致 %d" % (checked, nopen, mtotal))
    for (pn, cand), n in mism.most_common(8):
        print("  pen=%d 但 wmm 對應筆號 %s：%d 線" % (pn, "/".join(str(x) for x in cand), n))
    if mtotal or nopen:
        print("  → pen 欄位由類別物件樣式推定，不可信；以 wmm（與反查筆號）為準。")
    return 0 if miss_lines == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
