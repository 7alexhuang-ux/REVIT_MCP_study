using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    /// <summary>
    /// 讀視圖內的 Plan Region（OST_PlanRegion）。Revit 2024 API 沒有 PlanViewRegion 類別（RevitAPI.xml 查證：
    /// 只有 PlanViewRange／ViewPlan.GetViewRange，且 ViewPlan 只回視圖本身的範圍），所以：
    ///   邊界：Element.GetDependentElements(ElementClassFilter(Sketch)) → Sketch.Profile（CurveArrArray）；
    ///         讀不到 Sketch 才退回 BoundingBox 外框並標 boundaryApprox。
    ///   View Range：只有參數 BuiltInParameter.PLAN_REGION_VIEW_RANGE（"View Range"）。API 沒有把它轉成
    ///         PlanViewRange 的途徑，這裡原樣輸出 StorageType／AsString／AsValueString 供實機判讀，viewRange 欄為 null。
    /// 失敗不中斷匯出，原因寫進 stats.warnings。
    /// </summary>
    public static class PlanRegionReader
    {
        public static void Read(Document doc, View source, ViewFrame frame, DrawingData data)
        {
            try
            {
                var col = new FilteredElementCollector(doc, source.Id)
                    .OfCategory(BuiltInCategory.OST_PlanRegion).WhereElementIsNotElementType();
                foreach (var e in col)
                {
                    try { data.PlanRegions.Add(ReadOne(doc, source, frame, e)); }
                    catch (Exception ex) { data.Stats.Warnings.Add("planRegion " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
                }
            }
            catch (Exception ex) { data.Stats.Warnings.Add("planRegions 收集失敗：" + ex.GetType().Name + " " + ex.Message); }
        }

        private static PlanRegionRec ReadOne(Document doc, View source, ViewFrame frame, Element e)
        {
            var r = new PlanRegionRec { Id = e.Id.Value, Uid = e.UniqueId, Name = SafeName(e), BoundarySource = "none" };

            // ---- 邊界 ----
            try
            {
                foreach (var sid in e.GetDependentElements(new ElementClassFilter(typeof(Sketch))))
                {
                    var sk = doc.GetElement(sid) as Sketch;
                    if (sk == null || sk.Profile == null) continue;
                    try { r.SketchZ = sk.SketchPlane != null ? sk.SketchPlane.GetPlane().Origin.Z : double.NaN; } catch { }
                    foreach (CurveArray loop in sk.Profile)
                    {
                        var pts = new List<XYZ>();
                        foreach (Curve c in loop)
                        {
                            var tess = c.Tessellate();
                            for (int i = 0; i < tess.Count; i++)
                            {
                                if (pts.Count > 0 && i == 0 && pts[pts.Count - 1].DistanceTo(tess[i]) < 1e-9) continue;
                                pts.Add(tess[i]);
                            }
                        }
                        if (pts.Count >= 3) AddLoop(r, pts, frame);
                    }
                    if (r.Loops.Count > 0) { r.BoundarySource = "sketch"; break; }
                }
            }
            catch { }
            if (r.Loops.Count == 0)
            {
                try
                {
                    var bb = e.get_BoundingBox(source);
                    if (bb != null)
                    {
                        var pts = new List<XYZ>
                        {
                            new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z),
                            new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z),
                        };
                        AddLoop(r, pts, frame);
                        r.BoundarySource = "bbox"; r.BoundaryApprox = true;
                    }
                }
                catch { }
            }

            // ---- View Range（原樣輸出，無可靠轉換） ----
            try
            {
                var p = e.get_Parameter(BuiltInParameter.PLAN_REGION_VIEW_RANGE);
                if (p == null) { r.VrStorage = "(no parameter)"; }
                else
                {
                    r.VrStorage = p.StorageType.ToString();
                    try { r.VrString = p.AsString(); } catch { }
                    try { r.VrValueString = p.AsValueString(); } catch { }
                    try { if (p.StorageType == StorageType.ElementId) r.VrElementId = p.AsElementId().Value; } catch { }
                    try { if (p.StorageType == StorageType.Integer) r.VrInteger = p.AsInteger(); } catch { }
                }
            }
            catch (Exception ex) { r.VrStorage = "error:" + ex.GetType().Name; }
            r.ViewRange = null;
            r.ViewRangeNote = "Revit 2024 API 無 PlanViewRegion／無法由 Plan Region 取得 PlanViewRange；只輸出 PLAN_REGION_VIEW_RANGE 參數原值（viewRangeRaw）與全部參數（params），四平面數值需實機對照確認";

            // ---- 全部參數（實機探查用） ----
            try
            {
                foreach (Parameter pa in e.Parameters)
                {
                    try
                    {
                        string name = pa.Definition != null ? pa.Definition.Name : "?";
                        string val;
                        switch (pa.StorageType)
                        {
                            case StorageType.String: val = pa.AsString(); break;
                            case StorageType.Integer: val = pa.AsValueString() ?? pa.AsInteger().ToString(CultureInfo.InvariantCulture); break;
                            case StorageType.Double: val = pa.AsValueString() ?? pa.AsDouble().ToString("0.######", CultureInfo.InvariantCulture); break;
                            case StorageType.ElementId: val = "id:" + pa.AsElementId().Value; break;
                            default: val = null; break;
                        }
                        r.Params.Add(new[] { name + " [" + pa.StorageType + "]", val });
                    }
                    catch { }
                }
            }
            catch { }
            return r;
        }

        private static void AddLoop(PlanRegionRec r, List<XYZ> pts, ViewFrame frame)
        {
            var xy = new double[pts.Count * 2];
            var uv = new double[pts.Count * 2];
            for (int i = 0; i < pts.Count; i++)
            {
                xy[2 * i] = pts[i].X; xy[2 * i + 1] = pts[i].Y;
                double u, v, w;
                frame.Project(new Vec3(pts[i].X, pts[i].Y, pts[i].Z), out u, out v, out w);
                uv[2 * i] = u; uv[2 * i + 1] = v;
            }
            r.Loops.Add(xy); r.LoopsUv.Add(uv);
        }

        private static string SafeName(Element e) { try { return e.Name; } catch { return null; } }
    }
}
