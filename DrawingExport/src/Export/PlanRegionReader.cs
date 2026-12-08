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
    ///         PlanViewRange 的途徑，這裡原樣輸出 StorageType／AsString／AsValueString 等供實機判讀，viewRange 欄為 null。
    /// 0.3.0：新增連結模型的 Plan Region（ReadOne 帶 Transform，邊界轉回主模型座標；呼叫端見 LinkReader）。
    /// 失敗不中斷匯出，原因寫進 stats.warnings。
    /// </summary>
    public static class PlanRegionReader
    {
        /// <summary>
        /// 主模型：收集來源視圖的 Plan Region。
        /// 0.5.0：改為「全文件收集、以 OwnerViewId 篩」。0.4 以前用 FilteredElementCollector(doc, viewId)，
        /// 它只回傳在該視圖「可見」的元件；Plan Region 類別在可見性設定被關掉時（常見做法），區域照樣影響剖切卻收不到。
        /// hiddenInView＝不在視圖可見收集器內（類別或元件被隱藏）。
        /// </summary>
        public static void Read(Document doc, View source, ViewFrame frame, DrawingData data, string via)
        {
            try
            {
                foreach (var e in CollectOwned(doc, source.Id))
                {
                    try
                    {
                        var r = ReadOne(doc, source, frame, e, null);
                        if (r.Uid == null) { r.Uid = "host#" + r.Id; r.UidSynthetic = true; }
                        r.Source = "host"; if (via != null) r.Via = via;
                        r.HiddenInView = !IsVisibleIn(doc, source.Id, e.Id);
                        data.PlanRegions.Add(r);
                    }
                    catch (Exception ex) { data.Stats.Warnings.Add("planRegion " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
                }
            }
            catch (Exception ex) { data.Stats.Warnings.Add("planRegions 收集失敗：" + ex.GetType().Name + " " + ex.Message); }
        }

        /// <summary>
        /// 連結模型：收集連結視圖（linkedView）內的 Plan Region，邊界用 linkXf 轉回主模型座標。
        /// 已在 data.PlanRegions 的（同 linkInstanceId＋id）不重複加。回傳新增數。
        /// </summary>
        public static int ReadLinkedView(Document linkDoc, View linkedView, RevitLinkInstance li, Transform linkXf,
            ViewFrame frame, DrawingData data, string via)
        {
            int added = 0;
            try
            {
                var col = new FilteredElementCollector(linkDoc, linkedView.Id)
                    .OfCategory(BuiltInCategory.OST_PlanRegion).WhereElementIsNotElementType();
                foreach (var e in col)
                {
                    if (AddLinked(linkDoc, linkedView, li, linkXf, frame, data, e, via)) added++;
                }
            }
            catch (Exception ex) { data.Stats.Warnings.Add("連結 " + SafeName(li) + " 的 planRegions 收集失敗：" + ex.GetType().Name + " " + ex.Message); }
            return added;
        }

        /// <summary>連結模型：以元件 id 直接讀（匯出回呼實際出現的連結 Plan Region 元件反查用）。</summary>
        public static bool ReadLinkedById(Document linkDoc, long elementId, RevitLinkInstance li, Transform linkXf,
            ViewFrame frame, DrawingData data, string via)
        {
            try
            {
                var e = linkDoc.GetElement(new ElementId(elementId));
                if (e == null) { data.Stats.Warnings.Add("連結 " + SafeName(li) + " 找不到 Plan Region 元件 " + elementId); return false; }
                View ov = null;
                try { if (e.OwnerViewId != null && e.OwnerViewId.Value > 0) ov = linkDoc.GetElement(e.OwnerViewId) as View; } catch { }
                return AddLinked(linkDoc, ov, li, linkXf, frame, data, e, via);
            }
            catch (Exception ex)
            {
                data.Stats.Warnings.Add("連結 planRegion " + elementId + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message);
                return false;
            }
        }

        private static bool AddLinked(Document linkDoc, View view, RevitLinkInstance li, Transform linkXf,
            ViewFrame frame, DrawingData data, Element e, string via)
        {
            long linkId = li.Id.Value;
            foreach (var x in data.PlanRegions)
                if (x.LinkInstanceId == linkId && x.Id == e.Id.Value) return false;
            try
            {
                var r = ReadOne(linkDoc, view, frame, e, linkXf);
                r.Source = "link"; r.Via = via;
                r.LinkInstanceId = linkId; r.LinkInstanceUid = SafeUid(li); r.LinkName = SafeName(li);
                if (r.Uid == null) { r.Uid = (r.LinkInstanceUid ?? "link") + "#" + r.Id; r.UidSynthetic = true; }
                data.PlanRegions.Add(r);
                return true;
            }
            catch (Exception ex)
            {
                data.Stats.Warnings.Add("連結 planRegion " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message);
                return false;
            }
        }

        /// <summary>0.5.0：全文件中 OwnerViewId＝viewId 的 Plan Region（不受視圖可見性影響）。</summary>
        public static List<Element> CollectOwned(Document doc, ElementId viewId)
        {
            var list = new List<Element>();
            foreach (var e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PlanRegion).WhereElementIsNotElementType())
            {
                try { if (e.OwnerViewId == viewId) list.Add(e); } catch { }
            }
            return list;
        }

        /// <summary>元件是否在視圖的可見收集器內（FilteredElementCollector(doc, viewId) 只回傳可見元件）。</summary>
        public static bool IsVisibleIn(Document doc, ElementId viewId, ElementId id)
        {
            try
            {
                var ids = new List<ElementId> { id };
                return new FilteredElementCollector(doc, viewId).WherePasses(new ElementIdSetFilter(ids)).GetElementCount() > 0;
            }
            catch { return false; }
        }

        /// <summary>0.5.0：讀單一 Plan Region（inspect_elements 用；view 可為 null）。</summary>
        public static PlanRegionRec ReadPublic(Document doc, View view, ViewFrame frame, Element e) { return ReadOne(doc, view, frame, e, null); }

        private static XYZ Tx(Transform xf, XYZ p) { return xf == null ? p : xf.OfPoint(p); }

        private static PlanRegionRec ReadOne(Document doc, View view, ViewFrame frame, Element e, Transform xf)
        {
            string uid = null;
            try { uid = e.UniqueId; } catch { }
            var r = new PlanRegionRec
            {
                Id = e.Id.Value, Uid = string.IsNullOrEmpty(uid) ? null : uid, Name = SafeName(e), BoundarySource = "none",
                DocTitle = SafeTitle(doc),
            };
            try
            {
                if (e.OwnerViewId != null && e.OwnerViewId.Value > 0)
                {
                    r.OwnerViewId = e.OwnerViewId.Value;
                    var ov = doc.GetElement(e.OwnerViewId) as View;
                    if (ov != null) r.OwnerViewName = ov.Name;
                }
            }
            catch { }

            // ---- 邊界 ----
            try
            {
                foreach (var sid in e.GetDependentElements(new ElementClassFilter(typeof(Sketch))))
                {
                    var sk = doc.GetElement(sid) as Sketch;
                    if (sk == null || sk.Profile == null) continue;
                    try
                    {
                        if (sk.SketchPlane != null)
                            r.SketchZ = Tx(xf, new XYZ(0, 0, sk.SketchPlane.GetPlane().Origin.Z)).Z;
                    }
                    catch { }
                    foreach (CurveArray loop in sk.Profile)
                    {
                        var pts = new List<XYZ>();
                        foreach (Curve c in loop)
                        {
                            var tess = c.Tessellate();
                            for (int i = 0; i < tess.Count; i++)
                            {
                                var q = Tx(xf, tess[i]);
                                if (pts.Count > 0 && i == 0 && pts[pts.Count - 1].DistanceTo(q) < 1e-9) continue;
                                pts.Add(q);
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
                    var bb = view != null ? e.get_BoundingBox(view) : e.get_BoundingBox(null);
                    if (bb != null)
                    {
                        var pts = new List<XYZ>
                        {
                            Tx(xf, new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z)), Tx(xf, new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z)),
                            Tx(xf, new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z)), Tx(xf, new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z)),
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
                    try { r.VrHasValue = p.HasValue; } catch { }
                    try { r.VrReadOnly = p.IsReadOnly; } catch { }
                    try { r.VrDataType = p.Definition != null ? p.Definition.GetDataType().TypeId : null; } catch { }
                }
            }
            catch (Exception ex) { r.VrStorage = "error:" + ex.GetType().Name; }
            r.ViewRange = null;
            r.ViewRangeNote = "Revit 2024 API 無 PlanViewRegion／無法由 Plan Region 取得 PlanViewRange（RevitAPI.xml 只有 ViewPlan.GetViewRange 與 BuiltInParameter.PLAN_REGION_VIEW_RANGE）；只輸出參數原值（viewRangeRaw）與全部參數（params）。網頁端替代方案見 docs/schema.md §6.1";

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
        private static string SafeUid(Element e) { try { return e.UniqueId; } catch { return null; } }
        private static string SafeTitle(Document d) { try { return d.Title; } catch { return null; } }
    }
}
