#!/usr/bin/env python3
"""check_model_scope.py（0.7.22）：export_family_symbols scope:"model" 的輸出核對（不碰 Revit，只讀輸出檔）。

用法：
  python -I DrawingExport/tools/check_model_scope.py <out>_direct.json [<out>_direct_instances.json]
  python -I DrawingExport/tools/check_model_scope.py --selftest

檢查（對完整檔 <out>_direct.json 的 instances[]；選用第二個參數是網頁實例包）：
  A. options.scope＝model、stats.scope＝model
  B. 每個實例（含被略過者）都有 bbox3d（6 個數、min ≤ max）；沒有的列出（連結實例讀不到外框時可能缺）
  C. 連結實例（link 不為 null）帶 linkInstanceId，且與 link.id 相同；主文件實例沒有
  D. Planting（category＝Planting）：canopy 有 bbox3d、bboxCenterXy；radiusFt／trunkRadiusFt 有值的比例（RPC 族群有沒有 Radius／Trunk Radius 參數未驗證，只報告）
  E.（資訊）instancesUsed／instancesRead／instancesLinked；被略過原因分布
  F.（若給網頁實例包）每筆有 bbox3d（公尺）與 origin 一致性：bbox 包含 origin（容差 1 m）的比例；linkInstanceId 與 linkUid 同有同無
結束碼：0＝A～C 全過；1＝有失敗；2＝輸入不合格。
"""
import json
import sys


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def bbox_ok(b):
    return isinstance(b, list) and len(b) == 6 and all(isinstance(x, (int, float)) for x in b) and b[0] <= b[3] and b[1] <= b[4] and b[2] <= b[5]


def check(full, pack=None, out=print):
    fails = []

    def rep(name, ok, extra=""):
        out(("OK    " if ok else "FAIL  ") + name + (("  " + extra) if extra else ""))
        if not ok:
            fails.append(name)

    opt = full.get("options") or {}
    st = full.get("stats") or {}
    rep("A. options.scope＝model、stats.scope＝model", opt.get("scope") == "model" and st.get("scope") == "model", "options=%s stats=%s" % (opt.get("scope"), st.get("scope")))
    ins = full.get("instances") or []
    rep("有實例", len(ins) > 0, "n=%d" % len(ins))
    nob = [i for i in ins if not bbox_ok(i.get("bbox3d"))]
    rep("B. 每個實例都有合法 bbox3d", not nob, "缺 %d／%d：%s" % (len(nob), len(ins), ",".join(str(i.get("id")) for i in nob[:10])))
    bad = []
    for i in ins:
        lk = i.get("link")
        if lk:
            if i.get("linkInstanceId") != lk.get("id"):
                bad.append(i.get("id"))
        elif i.get("linkInstanceId") is not None:
            bad.append(i.get("id"))
    rep("C. 連結實例帶 linkInstanceId（＝link.id）、主文件實例沒有", not bad, "不符 %d 筆：%s" % (len(bad), ",".join(str(x) for x in bad[:10])))
    pl = [i for i in ins if i.get("category") == "Planting"]
    withc = [i for i in pl if i.get("canopy") and bbox_ok(i["canopy"].get("bbox3d")) and i["canopy"].get("bboxCenterXy")]
    wr = [i for i in pl if i.get("canopy") and i["canopy"].get("radiusFt") is not None]
    wt = [i for i in pl if i.get("canopy") and i["canopy"].get("trunkRadiusFt") is not None]
    out("D.（資訊）Planting %d 個；canopy 有 bbox3d＋中心 %d；radiusFt 有值 %d；trunkRadiusFt 有值 %d" % (len(pl), len(withc), len(wr), len(wt)))
    out("E.（資訊）instancesUsed %s／instancesRead %s／instancesLinked %s；skippedReasons %s" % (st.get("instancesUsed"), st.get("instancesRead"), st.get("instancesLinked"), json.dumps(st.get("skippedReasons"), ensure_ascii=False)))
    if pack is not None:
        pi = pack.get("instances") or []
        nb = [i for i in pi if not bbox_ok(i.get("bbox3d"))]
        inside = 0
        n_or = 0
        for i in pi:
            b, o = i.get("bbox3d"), i.get("origin")
            if bbox_ok(b) and o and len(o) == 3:
                n_or += 1
                if all(b[k] - 1.0 <= o[k] <= b[k + 3] + 1.0 for k in range(3)):
                    inside += 1
        mism = [i for i in pi if (i.get("linkInstanceId") is None) != (i.get("linkUid") is None)]
        out("F. 網頁實例包 %d 筆：bbox3d 缺 %d；bbox 含 origin（±1 m）%d／%d；linkInstanceId 與 linkUid 不同有同無 %d" % (len(pi), len(nb), inside, n_or, len(mism)))
    out("結果：%s" % ("A～C 全過" if not fails else "有 %d 項未通過" % len(fails)))
    return 0 if not fails else 1


def selftest():
    good = {"options": {"scope": "model"}, "stats": {"scope": "model", "instancesUsed": 2, "instancesRead": 3, "instancesLinked": 1},
            "instances": [
                {"id": 1, "category": "Furniture", "bbox3d": [0, 0, 0, 1, 1, 1], "link": None, "linkInstanceId": None},
                {"id": 2, "category": "Planting", "bbox3d": [5, 5, 0, 9, 9, 20], "canopy": {"bbox3d": [5, 5, 0, 9, 9, 20], "bboxCenterXy": [7, 7], "radiusFt": 2.0, "trunkRadiusFt": 0.2}, "link": {"id": 77}, "linkInstanceId": 77}]}
    fails = []

    def ck(n, c):
        print(("PASS  " if c else "FAIL  ") + n)
        if not c:
            fails.append(n)
    lines = []
    ck("合格資料：結束碼 0", check(good, out=lines.append) == 0)
    bad = json.loads(json.dumps(good)); bad["instances"][0]["bbox3d"] = None
    ck("缺 bbox3d：結束碼 1", check(bad, out=lambda *_: None) == 1)
    bad2 = json.loads(json.dumps(good)); bad2["instances"][1]["linkInstanceId"] = None
    ck("連結實例沒有 linkInstanceId：結束碼 1", check(bad2, out=lambda *_: None) == 1)
    bad3 = json.loads(json.dumps(good)); bad3["options"]["scope"] = "view"
    ck("scope 不是 model：結束碼 1", check(bad3, out=lambda *_: None) == 1)
    bad4 = json.loads(json.dumps(good)); bad4["instances"][0]["bbox3d"] = [1, 1, 1, 0, 0, 0]
    ck("bbox min>max：結束碼 1", check(bad4, out=lambda *_: None) == 1)
    pack = {"instances": [{"bbox3d": [0, 0, 0, 1, 1, 1], "origin": [0.5, 0.5, 0.5], "linkInstanceId": None, "linkUid": None}]}
    pl = []
    check(good, pack, out=pl.append)
    ck("網頁實例包：bbox 含 origin 1／1", any("1／1" in x for x in pl))
    ck("Planting 資訊行有 radiusFt 1", any("radiusFt 有值 1" in x for x in lines))
    print("結果：%s" % ("全部通過" if not fails else "有 %d 項未通過" % len(fails)))
    return 0 if not fails else 1


def main(argv=None):
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    a = list(sys.argv[1:] if argv is None else argv)
    if a and a[0] == "--selftest":
        return selftest()
    if not a:
        print(__doc__)
        return 2
    try:
        full = load(a[0])
        pack = load(a[1]) if len(a) > 1 else None
    except Exception as ex:
        print("讀檔失敗：%s" % ex)
        return 2
    return check(full, pack)


if __name__ == "__main__":
    sys.exit(main())
