# -*- coding: utf-8 -*-
# Revit Realistic image of one Aluminium Sheet panel (on the model COPY; never saved).
import clr
import io
import os
import traceback
clr.AddReference("RevitAPI")
clr.AddReference("RevitAPIUI")
from Autodesk.Revit.DB import *
from Autodesk.Revit.UI import *
from System.Collections.Generic import List

OUT = r"C:\Temp\imrevitperf\probe3_out.txt"
IMG_DIR = r"C:\Temp\imrevitperf\img"
lines = []


def log(s):
    lines.append(u"%s" % s)


def flush():
    with io.open(OUT, "w", encoding="utf-8") as f:
        f.write(u"\n".join(lines))


def ename(e):
    return Element.Name.GetValue(e)


try:
    if not os.path.isdir(IMG_DIR):
        os.makedirs(IMG_DIR)
    uiapp = __revit__
    uidoc = uiapp.ActiveUIDocument
    if uidoc is None:
        mp = ModelPathUtils.ConvertUserVisiblePathToModelPath(r"C:\Temp\imrevitperf\AR_CPC_dev.rvt")
        oo = OpenOptions()
        oo.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets
        uidoc = uiapp.OpenAndActivateDocument(mp, oo, False)
    doc = uidoc.Document
    log("doc=%s active view=%s" % (doc.Title, ename(doc.ActiveView)))

    # a 3D view template-free: duplicate first non-template 3D view
    src = None
    for v in FilteredElementCollector(doc).OfClass(View3D):
        if not v.IsTemplate and not v.IsPerspective:
            src = v
            break
    log("src3d=%s" % (ename(src) if src else None))

    panel_ids = [3736385, 3736522]
    t = Transaction(doc, "probe views")
    t.Start()
    results = []
    for k, pid in enumerate(panel_ids):
        el = doc.GetElement(ElementId(pid))
        bb = el.get_BoundingBox(None)
        c = (bb.Min + bb.Max) / 2.0
        for side, sgn in (("minusX", -1.0), ("plusX", 1.0)):
            vid = src.Duplicate(ViewDuplicateOption.Duplicate)
            v = doc.GetElement(vid)
            v.Name = "perf_probe_%d_%s" % (pid, side)
            try:
                v.ViewTemplateId = ElementId.InvalidElementId
            except Exception as e:
                log("template clear err %s" % e)
            v.DisplayStyle = DisplayStyle.Realistic
            box = BoundingBoxXYZ()
            box.Min = XYZ(bb.Min.X - 1.5, bb.Min.Y - 0.5, bb.Min.Z + 10.0)
            box.Max = XYZ(bb.Max.X + 1.5, bb.Max.Y + 0.5, bb.Min.Z + 14.0)
            v.SetSectionBox(box)
            v.IsSectionBoxActive = True
            target = XYZ((bb.Min.X + bb.Max.X) / 2.0, c.Y, bb.Min.Z + 12.0)
            eye = XYZ(target.X + sgn * 10.0, target.Y, target.Z)
            fwd = XYZ(-sgn, 0, 0)
            v.SetOrientation(ViewOrientation3D(eye, XYZ.BasisZ, fwd))
            results.append((pid, side, vid))
    t.Commit()

    for pid, side, vid in results:
        try:
            opts = ImageExportOptions()
            opts.ExportRange = ExportRange.SetOfViews
            ids = List[ElementId]()
            ids.Add(vid)
            opts.SetViewsAndSheets(ids)
            opts.FilePath = os.path.join(IMG_DIR, "revit_%d_%s" % (pid, side))
            opts.HLRandWFViewsFileType = ImageFileType.PNG
            opts.ShadowViewsFileType = ImageFileType.PNG
            opts.ImageResolution = ImageResolution.DPI_150
            opts.PixelSize = 1400
            opts.ZoomType = ZoomFitType.FitToPage
            doc.ExportImage(opts)
            log("exported %s %s" % (pid, side))
        except Exception as e:
            log("export err %s %s: %s" % (pid, side, e))
    log("files=%s" % os.listdir(IMG_DIR))
except Exception as e:
    log("FATAL %s" % e)
    log(traceback.format_exc())
flush()
