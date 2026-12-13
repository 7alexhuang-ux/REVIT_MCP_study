#!/usr/bin/env python3
"""check_probe_hide.py（0.7.14）

核對 probe_plan_regions 的 hideBlockers（暫時隱藏擋路元件再量，量完 RollBack）：用「不帶 hideBlockers」與「帶 hideBlockers」兩次輸出比對。

  A. 文件未改：after 的 ok＝true、rolledBack＝true、modelElementCount.unchanged＝true。
  B. 隱藏已還原：after.hideBlockers.enabled＝true，restoredAfterRollback＝true 且 stillHiddenAfterRollback＝0（RollBack 後逐一核對 IsHidden）。
     另印 requested／hidden／alreadyHidden／cannotBeHidden／hideFailed 與每個放寬據點的隱藏元件擁有者。
  C. 原本量得到的區域不變：before 有 cutFt／bottomFt 的區域，after 的值在 --tol-ft（預設 0.02）內相同。
  D. 原本量不到的區域：after 是否量到（印 cutFt／bottomFt／bestGuess／confidence）；仍量不到則印 reason（hideBlockers 也救不了時的原因）。
  E. 對照組：after.controlMatch 為 true（探針法仍可靠）。

用法：
  python DrawingExport/tools/check_probe_hide.py <before.json> <after.json> [--tol-ft 0.02]
  python DrawingExport/tools/check_probe_hide.py --selftest <before.json>
      離線：以 before 為底合成 after（含應通過案例與「沒還原／文件被改」失敗案例），只證明判斷邏輯，不代表外掛輸出。

before／after 是 run_probe.ps1 的 -OutPath 輸出（含 regions、control、modelElementCount…）。結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。不碰 Revit。
"""
import argparse
import copy
import json
import sys


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def interval_ok(a, b, tol):
    if not a or not b or a[0] is None or b[0] is None:
        return a == b or (not a and not b)
    return abs(a[0] - b[0]) <= tol and abs(a[1] - b[1]) <= tol


def measured(r):
    cf = r.get("cutFt")
    return bool(cf) and cf[0] is not None


def check(before, after, tol=0.02, out=print):
    ok = True
    mc = after.get("modelElementCount") or {}
    out("A. 文件未改：ok=%s rolledBack=%s modelElementCount.unchanged=%s（before=%s after=%s）" % (after.get("ok"), after.get("rolledBack"), mc.get("unchanged"), mc.get("before"), mc.get("after")))
    if not (after.get("ok") is True and after.get("rolledBack") is True and mc.get("unchanged") is True):
        out("   FAIL"); ok = False
    else:
        out("   OK")
    hb = after.get("hideBlockers")
    out("B. hideBlockers：%s" % (json.dumps({k: v for k, v in (hb or {}).items() if k not in ("sitesRelaxed", "note")}, ensure_ascii=False) if hb else "（輸出沒有 hideBlockers——是否忘了帶 -HideBlockers？）"))
    if not hb or not hb.get("enabled"):
        out("   FAIL：after 沒有啟用 hideBlockers"); ok = False
    else:
        for s in hb.get("sitesRelaxed", []):
            out("   放寬據點 %s %s：點 %s→%s，隱藏 %s 個，擁有者 %s" % (s.get("kind"), s.get("regionId"), s.get("pointsBefore"), s.get("pointsAfter"), s.get("hiddenElements"), ", ".join((s.get("owners") or [])[:6])))
        if hb.get("restoredAfterRollback") is not True or hb.get("stillHiddenAfterRollback") not in (0, None):
            out("   FAIL：RollBack 後仍有元件被隱藏或未核對（restoredAfterRollback=%s stillHidden=%s）" % (hb.get("restoredAfterRollback"), hb.get("stillHiddenAfterRollback"))); ok = False
        else:
            out("   OK：RollBack 後全部還原")
        if hb.get("hideFailed"):
            out("   注意：hideFailed=%s（有元件隱藏失敗，見 warnings）" % hb.get("hideFailed"))
    bre, are = before.get("regions", {}), after.get("regions", {})
    out("C. 原本量得到的區域不變（容差 %.3f ft）：" % tol)
    c_ok = True
    for rid, r in sorted(bre.items()):
        if not measured(r):
            continue
        a = are.get(rid, {})
        same = interval_ok(r.get("cutFt"), a.get("cutFt"), tol) and interval_ok(r.get("bottomFt"), a.get("bottomFt"), tol)
        out("   %-9s before cut=%s bottom=%s  after cut=%s bottom=%s  %s" % (rid, r.get("cutFt"), r.get("bottomFt"), a.get("cutFt"), a.get("bottomFt"), "OK" if same else "FAIL"))
        c_ok = c_ok and same
    if not c_ok:
        ok = False
    out("D. 原本量不到的區域：")
    for rid, r in sorted(bre.items()):
        if measured(r):
            continue
        a = are.get(rid, {})
        if measured(a):
            out("   %-9s 量到了：cutFt=%s bottomFt=%s bestGuess=%s confidence=%s" % (rid, a.get("cutFt"), a.get("bottomFt"), json.dumps(a.get("bestGuess"), ensure_ascii=False), a.get("confidence")))
        else:
            out("   %-9s 仍量不到：note=%s" % (rid, a.get("note")))
            out("             reason=%s" % json.dumps(a.get("reason"), ensure_ascii=False)[:400])
            # 0.7.15：據點的高度切片全部不顯示時，說明量過的範圍（0.7.14 輸出沒有 reason.unmeasured，由 sites[].probes 推；0.7.15 起外掛會寫 reason.unmeasured）
            for s in after.get("sites", []):
                if str(s.get("regionId")) != str(rid) or not s.get("probes"):
                    continue
                pr = [p for p in s["probes"] if not p.get("fine")]
                if pr and all(p.get("status") == "none" for p in s["probes"]):
                    lo, hi = min(p["z0"] for p in pr), max(p["z1"] for p in pr)
                    um = (a.get("reason") or {}).get("unmeasured")
                    out("             %d 點 × %d 個高度切片（%.2f～%.2f ft）全部不顯示，沒有 error——剖切面／下緣很可能在此範圍外；reason.unmeasured=%s" % (s.get("points", 0), len(pr), lo, hi, "有" if um else "（無，外掛 < 0.7.15）"))
                    out("             → 重量：run_probe.ps1 -RegionIds \"%s\" -WidenScanFt 20 -HideBlockers" % rid)
    out("E. 對照組 controlMatch：before=%s after=%s" % (before.get("controlMatch"), after.get("controlMatch")))
    if after.get("controlMatch") is not True:
        out("   FAIL：對照組不符，探針法不可靠"); ok = False
    return ok


def selftest(before):
    quiet = lambda *_a, **_k: None
    base_regions = before.get("regions", {})
    good = copy.deepcopy(before)
    good["hideBlockers"] = {"enabled": True, "requestedElements": 4, "hiddenElements": 4, "alreadyHidden": 0, "cannotBeHidden": 0, "hideFailed": 0,
                            "restoredAfterRollback": True, "stillHiddenAfterRollback": 0,
                            "sitesRelaxed": [{"kind": "region", "regionId": 0, "pointsBefore": 0, "pointsAfter": 12, "hiddenElements": 4, "owners": ["Stairs#1"]}]}
    for rid, r in good["regions"].items():
        if not measured(r):
            r["cutFt"] = [7.5, 7.5521]; r["bottomFt"] = [7.3, 7.3333]; r["bestGuess"] = {"cutFt": 7.5, "bottomFt": 7.3333}; r["confidence"] = "medium"
    bad_restore = copy.deepcopy(good); bad_restore["hideBlockers"]["restoredAfterRollback"] = False; bad_restore["hideBlockers"]["stillHiddenAfterRollback"] = 3
    bad_doc = copy.deepcopy(good); bad_doc["modelElementCount"] = {"before": 10, "after": 14, "unchanged": False}
    bad_changed = copy.deepcopy(good)
    for rid, r in bad_changed["regions"].items():
        if rid in base_regions and measured(base_regions[rid]):
            r["cutFt"] = [r["cutFt"][0] + 1.0, r["cutFt"][1] + 1.0]; break
    no_hide = copy.deepcopy(good); no_hide.pop("hideBlockers")
    res = []
    for name, case, want in (("應通過", good, True), ("沒還原", bad_restore, False), ("文件元件數被改", bad_doc, False), ("原本量得到的區域值被改", bad_changed, False), ("沒啟用 hideBlockers", no_hide, False)):
        got = check(before, case, out=quiet)
        res.append(got == want)
        print("selftest %-18s 期望 %-5s 實際 %-5s %s" % (name, want, got, "OK" if got == want else "NG"))
    return 0 if all(res) else 1


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("files", nargs="*")
    ap.add_argument("--tol-ft", type=float, default=0.02)
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args()
    try:
        if a.selftest:
            if len(a.files) != 1:
                print("--selftest 需要 <before.json>"); return 2
            return selftest(load(a.files[0]))
        if len(a.files) != 2:
            print("需要 <before.json> <after.json>"); return 2
        before, after = load(a.files[0]), load(a.files[1])
        assert "regions" in before and "regions" in after
    except Exception as ex:
        print("輸入不合格：%s" % ex); return 2
    ok = check(before, after, a.tol_ft)
    print("結果：", "全部通過" if ok else "有未通過項")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
