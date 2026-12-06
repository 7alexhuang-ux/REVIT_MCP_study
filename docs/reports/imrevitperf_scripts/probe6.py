# -*- coding: utf-8 -*-
# Run the NEW exporter context (loaded by reflection from a copy of the R25 build) over a small section box on the COPY.
import clr
import io
import os
import traceback
import System
from System import Activator
from System.Reflection import Assembly, BindingFlags
clr.AddReference("RevitAPI")
clr.AddReference("RevitAPIUI")
from Autodesk.Revit.DB import *

OUT = r"C:\Temp\imrevitperf\probe6_out.txt"
DLL = r"C:\Temp\imrevitperf\bin25\RevitMCP.dll"
GLB = r"C:\Temp\imrevitperf\perf_panel.glb"
lines = []


def log(s):
    lines.append(u"%s" % s)


def flush():
    with io.open(OUT, "w", encoding="utf-8") as f:
        f.write(u"\n".join(lines))


try:
    asm = Assembly.LoadFile(DLL)
    log("loaded %s" % asm.FullName)
    t_builder = asm.GetType("RevitMCP.Core.Walkthrough.GltfBuilder")
    t_ctx = asm.GetType("RevitMCP.Core.Walkthrough.RevitGltfExportContext")
    t_vec = asm.GetType("RevitMCP.Core.Walkthrough.Vec3")
    log("types %s %s %s" % (t_builder, t_ctx, t_vec))

    uiapp = __revit__
    uidoc = uiapp.ActiveUIDocument
    if uidoc is None:
        mp = ModelPathUtils.ConvertUserVisiblePathToModelPath(r"C:\Temp\imrevitperf\AR_CPC_dev.rvt")
        oo = OpenOptions()
        oo.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets
        uidoc = uiapp.OpenAndActivateDocument(mp, oo, False)
    doc = uidoc.Document

    src = None
    for v in FilteredElementCollector(doc).OfClass(View3D):
        if not v.IsTemplate and not v.IsPerspective:
            src = v
            break
    el = doc.GetElement(ElementId(3736385))
    bb = el.get_BoundingBox(None)
    t = Transaction(doc, "probe export view")
    t.Start()
    vid = src.Duplicate(ViewDuplicateOption.Duplicate)
    v = doc.GetElement(vid)
    v.Name = "perf_export_probe"
    v.ViewTemplateId = ElementId.InvalidElementId
    box = BoundingBoxXYZ()
    box.Min = XYZ(bb.Min.X - 1.5, bb.Min.Y - 4.0, bb.Min.Z + 8.0)
    box.Max = XYZ(bb.Max.X + 1.5, bb.Max.Y + 4.0, bb.Min.Z + 16.0)
    v.SetSectionBox(box)
    v.IsSectionBoxActive = True
    t.Commit()

    vec = Activator.CreateInstance(t_vec, System.Array[object]([0.0, 0.0, 0.0]))
    builder = Activator.CreateInstance(t_builder)
    ctx = Activator.CreateInstance(t_ctx, System.Array[object]([doc, builder, vec]))

    def setp(name, value):
        p = t_ctx.GetProperty(name)
        p.SetValue(ctx, value, None)

    setp("TrackElements", True)
    setp("TriangleBudget", 2000000)
    setp("DiagPath", r"C:\Temp\imrevitperf\perf_panel.diag.log")
    setp("MaxElementTriangles", 100000)
    setp("OverCapMode", "simplify")
    setp("SimplifyRatio", 0.1)
    setp("LevelOfDetail", -1)
    setp("PerforatedMask", True)
    setp("PerforatedAlphaCutoff", 0.5)
    setp("PerforatedDiameterScale", 1.0)
    exporter = CustomExporter(doc, ctx)
    exporter.IncludeGeometricObjects = False
    exporter.ShouldStopOnError = False
    exporter.Export(doc.GetElement(vid))
    t_ctx.GetMethod("Flush").Invoke(ctx, None)
    glb = t_builder.GetMethod("BuildGlb").Invoke(builder, None)
    System.IO.File.WriteAllBytes(GLB, glb)
    log("glb bytes=%d" % len(glb))
    pm = t_ctx.GetProperty("PerforatedMaterials").GetValue(ctx, None)
    for kv in pm:
        log("PERF %s => %s" % (kv.Key, kv.Value))
    sk = t_ctx.GetProperty("PerforatedSkipped").GetValue(ctx, None)
    for kv in sk:
        log("SKIPPED %s => %s" % (kv.Key, kv.Value))
    log("triangles=%s" % t_builder.GetProperty("TriangleCount").GetValue(builder, None))
except Exception as e:
    log("FATAL %s" % e)
    log(traceback.format_exc())
flush()
