# -*- coding: utf-8 -*-
# IronPython 2.7（pyRevit run）。imrevitlinkwarn 的 Revit 實機驗證：在模型「複本」上呼叫外掛真正的
# viewsync_get_selection／viewsync_open_link（經 CommandExecutor.ExecuteCommand，同一份程式），
# 驗證「存檔多次不提醒、移動超過門檻才提醒、刪除、視圖裁剪、舊連結、warnMode 三種、block 政策」。
# 只改複本；結果寫 C:\Temp\imrevitlinkwarn\revit_out.json。
import clr
import io
import json
import traceback
import System
from System import AppDomain, Activator, Type, String, Array, Object
from System.Reflection import BindingFlags
clr.AddReference("RevitAPI")
clr.AddReference("RevitAPIUI")
from Autodesk.Revit.DB import *
from Autodesk.Revit.UI import UIApplication
from System.Collections.Generic import List

OUT = r"C:\Temp\imrevitlinkwarn\revit_out.json"
res = {"steps": [], "errors": []}
FT = 304.8


def flush():
    text = json.dumps(res, ensure_ascii=True, indent=2)
    if isinstance(text, str):
        text = text.decode("ascii")
    with io.open(OUT, "w", encoding="utf-8") as f:
        f.write(text)


def step(name, ok, detail=None):
    res["steps"].append({"name": name, "pass": bool(ok), "detail": detail})
    flush()


try:
    uiapp = __revit__
    uidoc = uiapp.ActiveUIDocument
    if uidoc is None:
        # 範例檔沒有 PartAtom 串流，pyRevit 偵測不到版本，所以不帶模型啟動、由腳本自己開「複本」
        uidoc = uiapp.OpenAndActivateDocument("C:/Temp/imrevitlinkwarn/Snowdon_test.rvt")
    doc = uidoc.Document
    res["doc"] = doc.Title
    res["revit"] = uiapp.Application.VersionNumber + " " + uiapp.Application.VersionBuild

    import System.Reflection
    asm = System.Reflection.Assembly.LoadFrom("C:/Temp/imrevitlinkwarn/addin/RevitMCP.dll")
    res["addin_dll"] = asm.Location
    ce_t = asm.GetType("RevitMCP.Core.CommandExecutor")
    req_t = asm.GetType("RevitMCP.Models.RevitCommandRequest")
    flags_inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
    flags_static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public
    executor = ce_t.GetConstructor(Array[Type]([UIApplication])).Invoke(Array[Object]([uiapp]))
    jobject_t = ce_t.GetMethod("ViewSyncOpenLink", flags_inst).GetParameters()[0].ParameterType
    jparse = jobject_t.GetMethod("Parse", Array[Type]([String]))
    view_fp_method = ce_t.GetMethod("RevitLinkViewFingerprint", flags_static)

    def call(name, params):
        req = Activator.CreateInstance(req_t)
        req_t.GetProperty("CommandName").SetValue(req, name, None)
        req_t.GetProperty("Parameters").SetValue(req, jparse.Invoke(None, Array[Object]([json.dumps(params)])), None)
        resp = executor.ExecuteCommand(req)
        out = {"success": bool(resp.Success), "error": resp.Error, "code": resp.ErrorCode}
        if resp.Data is not None:
            out["data"] = json.loads(System.Convert.ToString(resp.Data))
        return out

    def view_fp(view):
        raw = view_fp_method.Invoke(None, Array[Object]([doc, view]))
        return json.loads(System.Convert.ToString(raw)) if raw is not None else None

    # ---- 選一面基本牆與一張樓層平面圖
    wall = None
    for w in FilteredElementCollector(doc).OfClass(Wall):
        try:
            if w.WallType.Kind == WallKind.Basic and w.Location is not None and w.LevelId != ElementId.InvalidElementId:
                wall = w
                break
        except Exception:
            pass
    def crop_modifiable(v):
        try:
            sb = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)
            if sb is not None and sb.AsElementId() != ElementId.InvalidElementId:
                return False  # 範圍框（scope box）控制裁剪框的視圖，改了會被還原
            t = Transaction(doc, "probe-crop")
            t.Start()
            v.CropBoxActive = True
            b = v.CropBox
            before = b.Max.X - b.Min.X
            b.Min = XYZ(b.Min.X - 20000 / FT, b.Min.Y - 20000 / FT, b.Min.Z)
            b.Max = XYZ(b.Max.X + 20000 / FT, b.Max.Y + 20000 / FT, b.Max.Z)
            v.CropBox = b
            after = v.CropBox.Max.X - v.CropBox.Min.X
            t.RollBack()
            return abs(after - before) > 1.0
        except Exception:
            try:
                t.RollBack()
            except Exception:
                pass
            return False

    plan = None
    tried = 0
    for v in FilteredElementCollector(doc).OfClass(ViewPlan):
        if (not v.IsTemplate) and v.ViewType == ViewType.FloorPlan and v.GenLevel is not None:
            tried += 1
            if crop_modifiable(v):
                plan = v
                break
            if tried >= 60:
                break
    res["plan_candidates_tried"] = tried
    WALL_UID = wall.UniqueId
    res["wall"] = {"uniqueId": WALL_UID, "id": str(wall.Id.Value)}
    res["plan"] = {"uniqueId": plan.UniqueId, "name": plan.Name}

    def select_wall():
        ids = List[ElementId]()
        ids.Add(wall.Id)
        uidoc.Selection.SetElementIds(ids)

    def bump_and_save(n):
        for i in range(n):
            t = Transaction(doc, "bump")
            t.Start()
            p = doc.ProjectInformation.get_Parameter(BuiltInParameter.PROJECT_STATUS)
            p.Set("linkwarn-%d" % i)
            t.Commit()
            doc.Save()

    def open_link(model_revision, fps, view_fp_stored, warn, policy="continue", with_view=True):
        link = {"elementUniqueIds": [WALL_UID]}
        if fps is not None:
            link["fingerprints"] = {WALL_UID: fps}
        if with_view:
            link["viewUniqueId"] = plan.UniqueId
        if view_fp_stored is not None:
            link["viewFingerprint"] = view_fp_stored
        params = {"model": {"title": doc.Title, "revision": model_revision}, "link": link, "allowFallback": True, "revisionPolicy": policy}
        if warn is not None:
            params["warnRules"] = warn
        return call("viewsync_open_link", params)

    # ---- S0：get_selection 量指紋（建連結時的樣子）
    select_wall()
    sel = call("viewsync_get_selection", {})
    ok = sel["success"] and len(sel["data"]["elements"]) == 1 and "fingerprint" in sel["data"]["elements"][0]
    step("S0 get_selection 回傳元件指紋與版次", ok, {"element_fingerprint": sel.get("data", {}).get("elements", [{}])[0].get("fingerprint"), "revision": sel.get("data", {}).get("model", {}).get("revision"), "view_has_fingerprint": sel.get("data", {}).get("view", {}).get("fingerprint") is not None, "error": sel.get("error")})
    fp0 = sel["data"]["elements"][0]["fingerprint"]
    rev0 = sel["data"]["model"]["revision"]
    vfp0 = view_fp(plan)
    step("S0b 視圖指紋", vfp0 is not None and vfp0.get("name") == plan.Name, vfp0)

    # ---- S1：沒動 → differs False、有比對
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural"})
    d = r.get("data", {})
    step("S1 沒動：modelRevisionDiffers=False、structureCompared=True、無變動", r["success"] and d.get("modelRevisionDiffers") is False and d.get("structureCompared") is True and d.get("structureChanges") == [], d)

    # ---- S2：存檔 5 次（版次變了）元件沒動 → 不提醒
    bump_and_save(5)
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural"})
    d = r.get("data", {})
    step("S2 存檔 5 次元件沒動：modelRevisionChanged=True 但 modelRevisionDiffers=False", r["success"] and d.get("modelRevisionChanged") is True and d.get("modelRevisionDiffers") is False and d.get("structureChanges") == [], {"changed": d.get("modelRevisionChanged"), "differs": d.get("modelRevisionDiffers"), "changes": d.get("structureChanges"), "revision_now": d.get("modelRevision"), "revision_link": rev0})

    # ---- S3：牆往東移 500 mm → 提醒
    def move_wall(dx_mm):
        t = Transaction(doc, "move")
        t.Start()
        ElementTransformUtils.MoveElement(doc, wall.Id, XYZ(dx_mm / FT, 0, 0))
        t.Commit()
        doc.Save()

    move_wall(500)
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural"})
    d = r.get("data", {})
    kinds = [c.get("kind") for c in d.get("structureChanges", [])]
    step("S3 牆移動 500 mm：modelRevisionDiffers=True、有 moved 與白話文字", r["success"] and d.get("modelRevisionDiffers") is True and "moved" in kinds, {"kinds": kinds, "texts": [c.get("text") for c in d.get("structureChanges", [])]})

    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural"}, policy="block")
    step("S3b revisionPolicy=block：結構變動時被擋（model_revision_differs）", (not r["success"]) and r.get("code") == "model_revision_differs", {"code": r.get("code"), "error": r.get("error")})

    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural"}, policy="sheet_only")
    d = r.get("data", {})
    step("S3c revisionPolicy=sheet_only：結構變動時不選元素", r["success"] and d.get("selectedCount") == 0, {"level": d.get("level"), "selectedCount": d.get("selectedCount")})

    # ---- S4：移回只剩 +30 mm（低於 100 mm 門檻）→ 不提醒
    move_wall(-470)
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural"})
    d = r.get("data", {})
    step("S4 淨移動 30 mm（低於門檻 100 mm）：不提醒", r["success"] and d.get("modelRevisionDiffers") is False, {"differs": d.get("modelRevisionDiffers"), "changes": d.get("structureChanges")})

    # ---- S4b：門檻改成 10 mm → 30 mm 就提醒（門檻可編輯）
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural", "moveToleranceMm": 10})
    d = r.get("data", {})
    step("S4b 門檻改成 10 mm：30 mm 也提醒", r["success"] and d.get("modelRevisionDiffers") is True, {"texts": [c.get("text") for c in d.get("structureChanges", [])]})

    # ---- S5：warnMode 三種
    r = open_link(rev0, fp0, vfp0, {"warnMode": "every_save"})
    d = r.get("data", {})
    step("S5a every_save：版次不同就提醒（舊行為）", r["success"] and d.get("modelRevisionDiffers") is True and d.get("structureCompared") is False, {"differs": d.get("modelRevisionDiffers"), "compared": d.get("structureCompared")})
    r = open_link(rev0, fp0, vfp0, {"warnMode": "off"})
    d = r.get("data", {})
    step("S5b off：不回 modelRevisionDiffers", r["success"] and "modelRevisionDiffers" not in d, {"keys": sorted(d.keys())})

    # ---- S6：舊連結（沒有指紋）
    r = open_link(rev0, None, None, {"warnMode": "structural"})
    d = r.get("data", {})
    step("S6a 舊連結＋structural：不提醒（沒有基準），但回目前指紋可補基準", r["success"] and "modelRevisionDiffers" not in d and WALL_UID in d.get("currentFingerprints", {}).get("elements", {}), {"has_current": WALL_UID in d.get("currentFingerprints", {}).get("elements", {}), "keys": sorted(d.keys())})
    r = open_link(rev0, None, None, None)
    d = r.get("data", {})
    step("S6b 舊網頁（沒送指紋也沒送 warnRules）：維持舊行為（版次不同就提醒）", r["success"] and d.get("modelRevisionDiffers") is True, {"differs": d.get("modelRevisionDiffers")})

    # ---- S7：視圖裁剪範圍改變 → view_cropped；改名（warnViewRename=true）→ view_renamed
    t = Transaction(doc, "crop")
    t.Start()
    plan.CropBoxActive = True
    big = plan.CropBox
    big.Min = XYZ(big.Min.X - 20000 / FT, big.Min.Y - 20000 / FT, big.Min.Z)
    big.Max = XYZ(big.Max.X + 20000 / FT, big.Max.Y + 20000 / FT, big.Max.Z)
    plan.CropBox = big
    st = t.Commit()
    step("S7-debug 改裁剪後的視圖指紋", True, {"commit": str(st), "after_fp": view_fp(plan), "before_fp": vfp0})
    # 以「改之前沒有啟用裁剪框」為基準時是 view_cropped（新開裁剪）；這裡用 vfp0（沒裁剪或原裁剪）比對
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural", "moveToleranceMm": 100000})
    d = r.get("data", {})
    vkinds = [c.get("kind") for c in d.get("structureChanges", []) if c.get("target") == "view"]
    step("S7 視圖裁剪範圍改變：回 view_cropped", r["success"] and "view_cropped" in vkinds, {"kinds": vkinds, "texts": [c.get("text") for c in d.get("structureChanges", []) if c.get("target") == "view"], "stored_crop": vfp0.get("cropCenter")})
    old_name = plan.Name
    t = Transaction(doc, "rename")
    t.Start()
    plan.Name = old_name + " 改"
    t.Commit()
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural", "moveToleranceMm": 100000, "warnViewRename": True})
    d = r.get("data", {})
    vkinds = [c.get("kind") for c in d.get("structureChanges", []) if c.get("target") == "view"]
    step("S7b 視圖改名且 warnViewRename=true：回 view_renamed", r["success"] and "view_renamed" in vkinds, {"kinds": vkinds})
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural", "moveToleranceMm": 100000})
    d = r.get("data", {})
    vkinds = [c.get("kind") for c in d.get("structureChanges", []) if c.get("target") == "view"]
    step("S7c 視圖改名但預設（warnViewRename=false）：不回 view_renamed", r["success"] and "view_renamed" not in vkinds, {"kinds": vkinds})

    # ---- S8：刪除牆 → deleted
    t = Transaction(doc, "delete")
    t.Start()
    doc.Delete(wall.Id)
    t.Commit()
    doc.Save()
    r = open_link(rev0, fp0, vfp0, {"warnMode": "structural", "moveToleranceMm": 100000})
    d = r.get("data", {})
    kinds = [c.get("kind") for c in d.get("structureChanges", [])]
    step("S8 牆被刪除：回 deleted，退到視圖（level=view）", r["success"] and "deleted" in kinds and d.get("level") in ("view", "sheet", "none"), {"kinds": kinds, "level": d.get("level"), "texts": [c.get("text") for c in d.get("structureChanges", [])]})

    res["all_pass"] = all(s["pass"] for s in res["steps"])
    res["model_saved_times_note"] = "只改複本 Snowdon_test.rvt"
    flush()
except Exception:
    res["errors"].append(traceback.format_exc())
    flush()
