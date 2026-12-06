# -*- coding: utf-8 -*-
import clr
import io
import traceback
clr.AddReference("RevitAPI")
from Autodesk.Revit.DB import *
from Autodesk.Revit.DB.Visual import AssetPropertyType

OUT = r"C:\Temp\imrevitperf\probe2_out.txt"
lines = []


def log(s):
    lines.append(u"%s" % s)


def ename(e):
    return Element.Name.GetValue(e)


def val(p):
    try:
        v = p.Value
    except Exception:
        return "<n/a>"
    try:
        if hasattr(v, "Count") and not isinstance(v, (str, unicode)):
            return "[" + ",".join("%s" % x for x in v) + "]"
    except Exception:
        pass
    try:
        # Color / DoubleArray4d etc
        if hasattr(v, "GetValueAsDoubles"):
            return "[" + ",".join("%.4f" % x for x in v.GetValueAsDoubles()) + "]"
    except Exception:
        pass
    return "%s" % (v,)


def dump(prop, indent, depth=0):
    try:
        extra = ""
        if prop.Type != AssetPropertyType.Asset and prop.Type != AssetPropertyType.Reference:
            extra = " = %s" % val(prop)
        try:
            unit = prop.DisplayUnitType if hasattr(prop, "DisplayUnitType") else ""
        except Exception:
            unit = ""
        log("%s%s [%s]%s conn=%d" % (indent, prop.Name, prop.Type, extra, prop.NumberOfConnectedProperties))
        for i in range(prop.NumberOfConnectedProperties):
            ca = prop.GetConnectedProperty(i)
            dump(ca, indent + "    ", depth + 1)
        if prop.Type == AssetPropertyType.Asset and depth < 5:
            sub = prop
            try:
                for j in range(sub.Size):
                    dump(sub[j], indent + "    ", depth + 1)
            except Exception as e:
                log("%s  (no sub-size: %s)" % (indent, e))
    except Exception as e:
        log("%sdump err %s" % (indent, e))


try:
    doc = None
    for d in __revit__.Application.Documents:
        doc = d
        break
    if doc is None:
        mp = ModelPathUtils.ConvertUserVisiblePathToModelPath(r"C:\Temp\imrevitperf\AR_CPC_dev.rvt")
        oo = OpenOptions()
        oo.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets
        doc = __revit__.Application.OpenDocumentFile(mp, oo)
    for mid in (3687346,):
        m = doc.GetElement(ElementId(mid))
        log("MATERIAL %s id=%s shininess=%s smoothness=%s color=%s,%s,%s transparency=%s" % (
            ename(m), mid, m.Shininess, m.Smoothness, m.Color.Red, m.Color.Green, m.Color.Blue, m.Transparency))
        ae = doc.GetElement(m.AppearanceAssetId)
        asset = ae.GetRenderingAsset()
        log(" asset %s size=%d" % (asset.Name, asset.Size))
        for i in range(asset.Size):
            dump(asset[i], "   ")
    # also: any other material with metal_perforations==1 in the model
    log("---- materials with metal_perforations=1 ----")
    for m in FilteredElementCollector(doc).OfClass(Material):
        try:
            ae = doc.GetElement(m.AppearanceAssetId)
            if ae is None:
                continue
            a = ae.GetRenderingAsset()
            for i in range(a.Size):
                p = a[i]
                if p.Name == "metal_perforations" and p.Value == 1:
                    log("PERF-ON material=%s id=%s" % (ename(m), m.Id.IntegerValue))
        except Exception:
            pass
    # geometry sample: triangle count & whether panel solids have openings (faces count)
    opts = Options()
    for pid in (3736385,):
        el = doc.GetElement(ElementId(pid))
        ge = el.get_Geometry(opts)
        faces = 0
        solids = 0
        for g in ge:
            if isinstance(g, Solid) and g.Faces.Size > 0:
                solids += 1
                faces += g.Faces.Size
            elif isinstance(g, GeometryInstance):
                for g2 in g.GetInstanceGeometry():
                    if isinstance(g2, Solid) and g2.Faces.Size > 0:
                        solids += 1
                        faces += g2.Faces.Size
        bb = el.get_BoundingBox(None)
        log("panel %s solids=%d faces=%d bbox=%s..%s" % (pid, solids, faces, bb.Min, bb.Max))
except Exception as e:
    log("FATAL %s" % e)
    log(traceback.format_exc())
with io.open(OUT, "w", encoding="utf-8") as f:
    f.write(u"\n".join(lines))
