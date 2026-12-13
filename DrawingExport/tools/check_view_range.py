#!/usr/bin/env python3
"""check_view_range.py（0.7.16）

核對 export_view_2d 的 viewRangeOverride（暫時改平面視圖 View Range、匯出後 RollBack）：

  每個 --case（輸出檔、要求本文、回應檔）：
    A. 輸出的 view.viewRange 等於「要求值」：要求的平面＝模式 level、參照樓層＝GenLevel、offsetFt＝要求值（容差 --tol-ft，預設 1e-4）。
       要求值取自 run_view_range.ps1 寫的 body_<case>.json（Parameters.viewRangeOverride），不是外掛自己回報的 viewRangeOverride.requestedOffsetFt（再核對兩者一致）。
    B. 沒要求的平面維持原值：與 view.viewRangeOriginal 相同（模式、參照樓層、offsetFt）。
    C. view.viewRangeOriginal 等於 baseline（沒改過的匯出）的 view.viewRange。
    D. 回應：Success＝true、rolledBack＝true、viewRangeRestored＝true；輸出內 view.viewRangeOverride.applied＝true、viewRangeRestored＝true；warnings 無「RollBack」字樣。
  --after（改完後再匯出一次、不帶覆寫）：
    E. view.viewRange 等於 baseline 的 view.viewRange；元件數、線數、文字數、填色數與 baseline 相同（暫改確實 RollBack、文件沒留任何改動）。
  --invalid（不合法組合的回應檔，例：depth 高於 bottom）：
    F. Success＝false，Error 含「viewRangeOverride」（直接報錯、沒有匯出、沒改文件；文件沒改由 E 項證明）。
  另印每個 case 與 baseline 的元件／線數差異（資訊，不判定通過與否：View Range 改變後畫面內容本來就會不同）。

用法：
  python DrawingExport/tools/check_view_range.py --baseline base.json --after base_after.json [--invalid resp_invalid.json]
         --case d_m4.json body_d_m4.json resp_d_m4.json [--case ...] [--tol-ft 1e-4]
  python DrawingExport/tools/check_view_range.py --selftest <任一平面 export_view_2d.json>
      離線：以該檔為底合成 baseline／case／after（含應通過案例與「沒還原／值不符／回應失敗」失敗案例），只證明判斷邏輯，不代表外掛輸出。

結束碼 0＝全部通過、1＝有未通過項、2＝輸入不合格。不碰 Revit。
"""
import argparse
import copy
import json
import sys

NAMES = ["top", "cut", "bottom", "viewDepth"]
KEYS = {"topOffsetFt": "top", "cutOffsetFt": "cut", "bottomOffsetFt": "bottom", "depthOffsetFt": "viewDepth"}


def load(p):
    with open(p, encoding="utf-8") as f:
        return json.load(f)


def plane(vr, name):
    return (vr or {}).get(name) or {}


def same_plane(a, b, tol):
    return (a.get("mode") == b.get("mode") and a.get("levelId") == b.get("levelId")
            and abs((a.get("offsetFt") or 0) - (b.get("offsetFt") or 0)) <= tol)


def counts(d):
    return {"elements": len(d.get("elements", [])), "lines": len(d.get("lines", [])), "texts": len(d.get("texts", [])), "fills": len(d.get("fills", []))}


def requested_from_body(body):
    params = (body or {}).get("Parameters") or {}
    ov = params.get("viewRangeOverride") or {}
    req = {}
    for k, v in ov.items():
        if k in KEYS and v is not None:
            req[KEYS[k]] = float(v)
    return req


def check(baseline, after, cases, invalid=None, tol=1e-4, out=print):
    """cases: [(name, out_json, body_json, resp_json)]。回傳 True＝全部通過。"""
    ok = True
    bvr = (baseline.get("view") or {}).get("viewRange")
    if not bvr:
        out("baseline 沒有 view.viewRange（不是平面視圖？）")
        return False
    bc = counts(baseline)
    out("baseline：GenLevel %s（%s），view range %s；元件 %d、線 %d、文字 %d、填色 %d" % (
        bvr.get("genLevelName"), bvr.get("genLevelId"),
        "、".join("%s %s%+.4f" % (n, plane(bvr, n).get("mode"), plane(bvr, n).get("offsetFt") or 0) for n in NAMES), bc["elements"], bc["lines"], bc["texts"], bc["fills"]))
    for name, d, body, resp in cases:
        out("")
        out("[case %s]" % name)
        v = d.get("view") or {}
        vr = v.get("viewRange") or {}
        orig = v.get("viewRangeOriginal") or {}
        ov = v.get("viewRangeOverride") or {}
        req = requested_from_body(body)
        case_ok = True
        if not req:
            out("   FAIL：要求本文沒有 viewRangeOverride 的任何平面"); ok = False; continue
        # A
        bad = []
        for n, val in req.items():
            p = plane(vr, n)
            if p.get("mode") != "level" or p.get("levelId") != vr.get("genLevelId"):
                bad.append("%s 參照不是 GenLevel（mode=%s levelId=%s）" % (n, p.get("mode"), p.get("levelId")))
            elif abs((p.get("offsetFt") or 0) - val) > tol:
                bad.append("%s offsetFt %s ≠ 要求 %s" % (n, p.get("offsetFt"), val))
        echo = ov.get("requestedOffsetFt") or {}
        for n, val in req.items():
            if abs((echo.get(n) if echo.get(n) is not None else 1e9) - val) > tol:
                bad.append("外掛回報的 requestedOffsetFt.%s＝%s 與要求 %s 不一致" % (n, echo.get(n), val))
        out("   A. 匯出當下 view.viewRange 等於要求值（%s）：%s" % ("、".join("%s=%+.4f" % (n, x) for n, x in req.items()), "OK" if not bad else "FAIL " + "；".join(bad)))
        case_ok &= not bad
        # B
        bad = [n for n in NAMES if n not in req and not same_plane(plane(vr, n), plane(orig, n), tol)]
        out("   B. 沒要求的平面維持原值：%s" % ("OK" if not bad else "FAIL（%s 與 viewRangeOriginal 不同）" % "、".join(bad)))
        case_ok &= not bad
        # C
        bad = [n for n in NAMES if not same_plane(plane(orig, n), plane(bvr, n), tol)]
        if orig.get("genLevelId") != bvr.get("genLevelId"):
            bad.append("genLevel")
        out("   C. viewRangeOriginal 等於 baseline 的 view range：%s" % ("OK" if not bad else "FAIL（%s）" % "、".join(bad)))
        case_ok &= not bad
        # D
        data = (resp or {}).get("Data") or {}
        warns = " ".join(str(w) for w in (data.get("warnings") or []))
        probs = []
        if (resp or {}).get("Success") is not True:
            probs.append("回應 Success≠true（%s）" % (resp or {}).get("Error"))
        if data.get("rolledBack") is not True:
            probs.append("回應 rolledBack≠true")
        if data.get("viewRangeRestored") is not True:
            probs.append("回應 viewRangeRestored≠true")
        if ov.get("applied") is not True:
            probs.append("輸出 viewRangeOverride.applied≠true")
        if ov.get("viewRangeRestored") is not True:
            probs.append("輸出 viewRangeOverride.viewRangeRestored≠true")
        if v.get("rolledBack") is not True:
            probs.append("輸出 view.rolledBack≠true")
        if "RollBack" in warns:
            probs.append("warnings 含 RollBack：" + warns[:200])
        out("   D. 回應與 RollBack 還原核對：%s%s" % ("OK" if not probs else "FAIL " + "；".join(probs), "（樣板已暫時脫離並還原）" if ov.get("templateDetached") else ""))
        case_ok &= not probs
        # G（0.7.21）：planRegions＝follow（暫時移除視圖擁有的 Plan Region，RollBack 後要全部回來）
        want_follow = ((((body or {}).get("Parameters") or {}).get("viewRangeOverride") or {}).get("planRegions") or "").strip().lower() == "follow"
        if want_follow:
            pr = ov.get("planRegions") or {}
            gp = []
            if pr.get("mode") != "follow":
                gp.append("輸出 viewRangeOverride.planRegions.mode≠follow（%s）" % pr.get("mode"))
            if pr.get("restored") is not True:
                gp.append("輸出 viewRangeOverride.planRegions.restored≠true（區域沒有確認全部回來）")
            if data.get("planRegionsRestored") is not True:
                gp.append("回應 planRegionsRestored≠true")
            if not isinstance(pr.get("removedIds"), list):
                gp.append("沒有 removedIds")
            elif pr.get("removedCount") != len(pr["removedIds"]):
                gp.append("removedCount 與 removedIds 長度不一致")
            if (d.get("planRegions") or []) and pr.get("removedIds"):
                gp.append("follow 時匯出內容的 planRegions 應為空（區域已暫時移除），卻有 %d 個" % len(d["planRegions"]))
            out("   G. planRegions＝follow：移除 %s 個、RollBack 後全部回來：%s" % (pr.get("removedCount"), "OK" if not gp else "FAIL " + "；".join(gp)))
            case_ok &= not gp
        cc = counts(d)
        out("   資訊：元件 %d（%+d）、線 %d（%+d）、文字 %d（%+d）、填色 %d（%+d）相對 baseline" % (
            cc["elements"], cc["elements"] - bc["elements"], cc["lines"], cc["lines"] - bc["lines"], cc["texts"], cc["texts"] - bc["texts"], cc["fills"], cc["fills"] - bc["fills"]))
        ok &= case_ok
    out("")
    # E
    avr = (after.get("view") or {}).get("viewRange")
    bad = [n for n in NAMES if not same_plane(plane(avr, n), plane(bvr, n), tol)]
    ac = counts(after)
    diffc = {k: (bc[k], ac[k]) for k in bc if bc[k] != ac[k]}
    e_ok = not bad and not diffc
    out("E. 改完再匯出（不帶覆寫）等於 baseline：view range %s；數量 %s → %s" % (
        "相同" if not bad else "不同（%s）" % "、".join(bad), "相同" if not diffc else "不同 %s（baseline,after）" % diffc, "OK" if e_ok else "FAIL（暫改沒有確實 RollBack？）"))
    ok &= e_ok
    # F
    if invalid is not None:
        err = (invalid or {}).get("Error") or ""
        f_ok = (invalid or {}).get("Success") is False and "viewRangeOverride" in err
        out("F. 不合法組合被拒絕：Success=%s Error=%s → %s" % ((invalid or {}).get("Success"), err[:160], "OK" if f_ok else "FAIL（應 Success＝false 且 Error 含 viewRangeOverride）"))
        ok &= f_ok
    out("結果：%s" % ("全部通過" if ok else "有未通過項"))
    return ok


# ---------------------------------------------------------------- selftest
def synth(base, req, after_depth_restored=True, follow=None):
    """以 base（真實匯出）為底合成 case 輸出／要求本文／回應。req：{"bottom":0,"viewDepth":-4}。"""
    d = copy.deepcopy(base)
    v = d["view"]
    v["viewRangeOriginal"] = copy.deepcopy(base["view"]["viewRange"])
    for n, val in req.items():
        p = v["viewRange"][n]
        p["mode"] = "level"; p["levelId"] = v["viewRange"]["genLevelId"]; p["offsetFt"] = val
        p.pop("absFt", None); p.pop("absMm", None)
    v["viewRangeOverride"] = {"requestedOffsetFt": dict(req), "applied": True, "viewRangeRestored": after_depth_restored, "templateDetached": False, "notes": []}
    v["rolledBack"] = True
    keys = {"top": "topOffsetFt", "cut": "cutOffsetFt", "bottom": "bottomOffsetFt", "viewDepth": "depthOffsetFt"}
    body = {"CommandName": "export_view_2d", "Parameters": {"viewId": 1, "outPath": "x.json", "viewRangeOverride": {keys[n]: val for n, val in req.items()}}}
    resp = {"Success": True, "Data": {"rolledBack": True, "viewRangeRestored": after_depth_restored, "warnings": []}, "Error": None}
    if follow is not None:   # follow＝{"removed":[id…],"restored":True}
        body["Parameters"]["viewRangeOverride"]["planRegions"] = "follow"
        v["viewRangeOverride"]["planRegions"] = {"mode": "follow", "removedIds": list(follow["removed"]), "removedCount": len(follow["removed"]), "restored": follow["restored"]}
        resp["Data"]["planRegionsRestored"] = follow["restored"]
        d["planRegions"] = []
    return d, body, resp


def selftest(path):
    base = load(path)
    vr = (base.get("view") or {}).get("viewRange")
    if not vr or not all(n in vr for n in NAMES):
        print("selftest 需要平面視圖的 export_view_2d.json（view.viewRange 有 top／cut／bottom／viewDepth）")
        return 2
    fails = 0

    def run(label, expect_ok, **kw):
        nonlocal fails
        lines = []
        got = check(kw["baseline"], kw["after"], kw["cases"], kw.get("invalid"), out=lines.append)
        print("%s %s：期望%s，實際%s" % ("OK  " if got == expect_ok else "FAIL", label, "通過" if expect_ok else "未通過", "通過" if got else "未通過"))
        if got != expect_ok:
            fails += 1
            print("\n".join("   | " + l for l in lines))

    after = copy.deepcopy(base)
    d4 = synth(base, {"bottom": 0.0, "viewDepth": -4.0})
    d8 = synth(base, {"bottom": 0.0, "viewDepth": -8.0})
    inv_ok = {"Success": False, "Data": None, "Error": "ArgumentException: viewRangeOverride：View Range 不合法：viewDepth（2 ft，要求值）高於 bottom（0 ft，要求值）…"}
    run("兩個 case＋還原後相同＋不合法被拒", True, baseline=base, after=after, cases=[("d4",) + d4, ("d8",) + d8], invalid=inv_ok)

    wrong = synth(base, {"bottom": 0.0, "viewDepth": -4.0})
    wrong[0]["view"]["viewRange"]["viewDepth"]["offsetFt"] = -3.5
    run("輸出 viewRange 與要求值不符", False, baseline=base, after=after, cases=[("wrong",) + wrong])

    nr = synth(base, {"bottom": 0.0, "viewDepth": -4.0}, after_depth_restored=False)
    run("viewRangeRestored＝false", False, baseline=base, after=after, cases=[("notrestored",) + nr])

    leaked = copy.deepcopy(base)
    leaked["view"]["viewRange"]["viewDepth"]["offsetFt"] = -4.0
    run("改完再匯出的 view range 沒還原", False, baseline=base, after=leaked, cases=[("d4",) + d4])

    fewer = copy.deepcopy(base)
    if fewer.get("lines"):
        fewer["lines"] = fewer["lines"][:-1]
    run("改完再匯出的線數與 baseline 不同", False, baseline=base, after=fewer, cases=[("d4",) + d4])

    drift = synth(base, {"bottom": 0.0, "viewDepth": -4.0})
    drift[0]["view"]["viewRange"]["cut"]["offsetFt"] = (drift[0]["view"]["viewRange"]["cut"].get("offsetFt") or 0) + 1.0
    run("沒要求的平面被動到", False, baseline=base, after=after, cases=[("drift",) + drift])

    failed_resp = synth(base, {"bottom": 0.0, "viewDepth": -4.0})
    failed_resp[2]["Success"] = False; failed_resp[2]["Error"] = "x"
    run("回應 Success＝false", False, baseline=base, after=after, cases=[("fail",) + failed_resp])

    inv_bad = {"Success": True, "Data": {}, "Error": None}
    run("不合法組合沒被拒絕", False, baseline=base, after=after, cases=[("d4",) + d4], invalid=inv_bad)

    fo = synth(base, {"bottom": 0.0, "viewDepth": -1.0}, follow={"removed": [1350641], "restored": True})
    run("planRegions＝follow：區域移除後全部回來", True, baseline=base, after=after, cases=[("follow",) + fo])
    fo_bad = synth(base, {"bottom": 0.0, "viewDepth": -1.0}, follow={"removed": [1350641], "restored": False})
    run("planRegions＝follow：區域沒有全部回來", False, baseline=base, after=after, cases=[("followbad",) + fo_bad])

    print("selftest：%s" % ("全部符合預期" if not fails else "%d 項不符預期" % fails))
    return 0 if not fails else 1


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("--baseline")
    ap.add_argument("--after")
    ap.add_argument("--invalid")
    ap.add_argument("--case", nargs=3, action="append", metavar=("OUT", "BODY", "RESP"), default=[])
    ap.add_argument("--tol-ft", type=float, default=1e-4)
    ap.add_argument("--selftest", metavar="EXPORT_VIEW_2D_JSON")
    a = ap.parse_args()
    if a.selftest:
        return selftest(a.selftest)
    if not (a.baseline and a.after and a.case):
        print("需要 --baseline、--after 與至少一個 --case（或 --selftest）")
        return 2
    try:
        baseline, after = load(a.baseline), load(a.after)
        cases = [(c[0].replace("\\", "/").rsplit("/", 1)[-1].rsplit(".", 1)[0], load(c[0]), load(c[1]), load(c[2])) for c in a.case]
        invalid = load(a.invalid) if a.invalid else None
    except (OSError, ValueError) as e:
        print("讀檔失敗：%s" % e)
        return 2
    return 0 if check(baseline, after, cases, invalid, tol=a.tol_ft) else 1


if __name__ == "__main__":
    sys.exit(main())
