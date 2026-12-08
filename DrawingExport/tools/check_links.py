#!/usr/bin/env python
"""驗收 RevitDrawingExport 0.3.0 匯出 JSON 的連結模型／Plan Region 欄位。

用法：python -I tools/check_links.py <export.json> [--expect-links N]
輸出每條檢查 PASS／FAIL／INFO；任一 FAIL 則結束碼 1。
（不判斷幾何對不對，只確認 0.3.0 新欄位有出現、uid 不為空、連結歸屬一致。）
"""
import argparse
import json
import sys
from collections import Counter


def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument('json')
    ap.add_argument('--expect-links', type=int, default=6, help='預期 links[] 筆數（預設 6）')
    a = ap.parse_args()
    with open(a.json, encoding='utf-8') as f:
        d = json.load(f)
    out = []

    def chk(ok, msg):
        out.append(('PASS' if ok else 'FAIL', msg))

    def info(msg):
        out.append(('INFO', msg))

    info('exporter=%s schema version=%s' % (d.get('exporter'), d.get('version')))
    chk(str(d.get('exporter', '')).endswith('0.3.0'), 'exporter 為 0.3.0')

    els = d.get('elements', [])
    empty = [e for e in els if not e.get('uid')]
    chk(not empty, 'elements 的 uid 全部非空（空的 %d 個）' % len(empty))
    syn = [e for e in els if e.get('uidSynthetic')]
    info('uidSynthetic 元件 %d 個（Element.UniqueId 讀不到而合成）' % len(syn))
    chk(all('docTitle' in e for e in els), 'elements 都有 docTitle')
    linked = [e for e in els if e.get('link')]
    host_titles = Counter(e.get('docTitle') for e in els if not e.get('link'))
    link_titles = Counter((e['link']['name'], e.get('docTitle')) for e in linked)
    info('主模型元件 docTitle：%s' % dict(host_titles))
    for (ln, dt), n in sorted(link_titles.items(), key=lambda x: str(x[0])):
        info('連結元件 %-60s → docTitle=%s ×%d' % (ln, dt, n))
    bad = [e for e in linked if e.get('docTitle') == d.get('view', {}).get('doc')]
    chk(not bad, '連結元件的 docTitle 都不等於主模型標題（違反 %d 個＝link 標記與文件不一致）' % len(bad))

    links = d.get('links')
    chk(isinstance(links, list), 'links[] 存在')
    links = links or []
    chk(len(links) == a.expect_links, 'links[] 有 %d 筆（預期 %d）' % (len(links), a.expect_links))
    for lk in links:
        info('link %s vis=%s from=%s linkedView=%s rangeSource=%s elems=%s loaded=%s%s' % (
            lk.get('name'), lk.get('visibility'), lk.get('overridesFrom'), lk.get('linkedViewName'),
            lk.get('viewRangeSource'), lk.get('elementCount'), lk.get('loaded'),
            ' note=' + lk['note'] if lk.get('note') else ''))
    chk(all(lk.get('viewRangeSource') != 'linkedView' or (lk.get('viewRange') and any('hostAbsFt' in lk['viewRange'].get(k, {}) for k in ('top', 'cut', 'bottom', 'viewDepth'))) for lk in links),
        'viewRangeSource=linkedView 的 link 都有 hostAbsFt（轉回主模型高度）')

    prs = d.get('planRegions', [])
    pl = [p for p in prs if p.get('source') == 'link']
    info('planRegions 共 %d（主模型 %d／連結 %d）' % (len(prs), len(prs) - len(pl), len(pl)))
    chk(all(p.get('uid') for p in prs), 'planRegions 的 uid 全部非空')
    plan_elems = [e for e in linked if e.get('bic') == 'OST_PlanRegion']
    info('匯出回呼中的連結 Plan Region 元件 %d 個' % len(plan_elems))
    if plan_elems:
        got = {(p.get('linkInstanceId'), p.get('id')) for p in pl}
        miss = [e for e in plan_elems if (e['link']['id'], e['id']) not in got]
        chk(not miss, '每個連結 Plan Region 元件都有對應的 planRegions[] 項（缺 %d）' % len(miss))
        ov = Counter((p.get('linkName'), p.get('ownerViewName')) for p in pl)
        for (ln, vn), n in ov.items():
            info('連結 Plan Region 所屬連結視圖：%s／%s ×%d' % (ln, vn, n))
    chk(len(prs) >= 1, 'planRegions ≥ 1')
    for p in pl[:3]:
        info('例 planRegion id=%s boundary=%s via=%s loops=%d vrRaw=%s' % (
            p.get('id'), p.get('boundarySource'), p.get('via'), len(p.get('loops', [])), json.dumps(p.get('viewRangeRaw'), ensure_ascii=False)))

    for tag, msg in out:
        print('%-4s %s' % (tag, msg))
    return 1 if any(t == 'FAIL' for t, _ in out) else 0


if __name__ == '__main__':
    sys.exit(main())
