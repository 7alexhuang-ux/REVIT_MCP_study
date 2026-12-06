# -*- coding: utf-8 -*-
# IronPython (pyRevit run). Read-only probe: Aluminium Sheet curtain panels -> materials -> appearance asset properties.
import clr
import io
import traceback
clr.AddReference("RevitAPI")
from Autodesk.Revit.DB import *

def ename(e):
    return Element.Name.GetValue(e)


OUT = r"C:\Temp\imrevitperf\probe_out.txt"
lines = []


def log(s):
    lines.append(u"%s" % s)


def flush():
    with io.open(OUT, "w", encoding="utf-8") as f:
        f.write(u"\n".join(lines))


try:
    try:
        doc = __revit__.ActiveUIDocument.Document
    except Exception:
        doc = None
    if doc is None:
        for d in __revit__.Application.Documents:
            doc = d
            break
    if doc is None:
        log("no open doc; opening copy with detach")
        mp = ModelPathUtils.ConvertUserVisiblePathToModelPath(r"C:\Temp\imrevitperf\AR_CPC_dev.rvt")
        oo = OpenOptions()
        oo.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets
        oo.Audit = False
        doc = __revit__.Application.OpenDocumentFile(mp, oo)
    log("doc=%s" % (doc.Title if doc else None))

    # 1. wall types named Aluminium Sheet (curtain panels use WallType 'Basic Wall' family type)
    mats_used = {}
    for wt in FilteredElementCollector(doc).OfClass(WallType):
        nm = wt.get_Parameter(BuiltInParameter.SYMBOL_NAME_PARAM)
        name = ename(wt)
        if "luminium" in name or "erforat" in name:
            log("WallType: %s id=%s" % (name, wt.Id.IntegerValue))
            try:
                cs = wt.GetCompoundStructure()
                if cs:
                    for layer in cs.GetLayers():
                        mid = layer.MaterialId
                        log("   layer w=%.4f ft material=%s" % (layer.Width, mid.IntegerValue))
                        mats_used[mid.IntegerValue] = 1
            except Exception as e:
                log("   compound err %s" % e)

    # 2. curtain panel instances in host named Aluminium Sheet: material ids from geometry
    cnt = 0
    for el in FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_CurtainWallPanels).WhereElementIsNotElementType():
        try:
            n = ename(el)
        except Exception:
            continue
        if n != "Aluminium Sheet":
            continue
        cnt += 1
        if cnt <= 3:
            try:
                for mid in el.GetMaterialIds(False):
                    log("panel %s paint/mat %s" % (el.Id.IntegerValue, mid.IntegerValue))
                    mats_used[mid.IntegerValue] = 1
            except Exception as e:
                log("panel mat err %s" % e)
            try:
                et = doc.GetElement(el.GetTypeId())
                pm = et.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM)
                log("panel %s type=%s typeMatParam=%s" % (el.Id.IntegerValue, ename(et), pm.AsElementId().IntegerValue if pm else None))
            except Exception as e:
                log("panel type err %s" % e)
    log("Aluminium Sheet panel instances: %d" % cnt)

    # 3. all materials whose name suggests aluminium / perforated, plus the ones used
    cands = []
    for m in FilteredElementCollector(doc).OfClass(Material):
        if m.Id.IntegerValue in mats_used or "luminum" in ename(m) or "luminium" in ename(m) or "erforat" in ename(m) or "沖孔" in ename(m):
            cands.append(m)
    log("candidate materials: %d" % len(cands))

    def dump_prop(prop, indent):
        try:
            nm = prop.Name
        except Exception:
            nm = "?"
        extra = ""
        try:
            if hasattr(prop, "Value"):
                extra = " = %s" % (prop.Value,)
        except Exception:
            pass
        log("%s%s [%s]%s connected=%s" % (indent, nm, prop.Type, extra, prop.NumberOfConnectedProperties))
        if prop.NumberOfConnectedProperties > 0:
            try:
                for i in range(prop.NumberOfConnectedProperties):
                    ca = prop.GetConnectedProperty(i)
                    dump_prop(ca, indent + "    ")
            except Exception as e:
                log("%s  connected err %s" % (indent, e))

    for m in cands:
        tag = "USED" if m.Id.IntegerValue in mats_used else ""
        log("MATERIAL %s id=%s transparency=%s %s" % (ename(m), m.Id.IntegerValue, m.Transparency, tag))
        try:
            aid = m.AppearanceAssetId
            log("  appearanceAssetId=%s" % aid.IntegerValue)
            if aid.IntegerValue > 0:
                ae = doc.GetElement(aid)
                asset = ae.GetRenderingAsset()
                log("  asset=%s size=%s" % (asset.Name, asset.Size))
                for i in range(asset.Size):
                    p = asset[i]
                    nm = p.Name
                    low = nm.lower()
                    if ("cutout" in low or "perfor" in low or "transp" in low or "opacity" in low or "diffuse" in low or "color" == low[-5:]
                            or p.NumberOfConnectedProperties > 0 or "pattern" in low):
                        dump_prop(p, "    ")
        except Exception as e:
            log("  asset err %s" % e)
            log(traceback.format_exc())
except Exception as e:
    log("FATAL %s" % e)
    log(traceback.format_exc())
flush()
