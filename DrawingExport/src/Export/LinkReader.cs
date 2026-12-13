using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    /// <summary>
    /// 0.3.0：讀主模型每個 RevitLinkInstance 在「來源視圖」的顯示設定，並收集連結模型的 Plan Region。
    ///
    /// API 查證（Revit 2024 RevitAPI.xml，Nice3point.Revit.Api.RevitAPI 2024.0.0）：
    ///   View.GetLinkOverrides(ElementId linkId)：linkId 可為 RevitLinkInstance 或 RevitLinkType 的 id；回傳
    ///     RevitLinkGraphicsSettings，實例在此視圖沒有覆寫時回 null；視圖不支援連結覆寫丟 InvalidOperationException。
    ///   RevitLinkGraphicsSettings.LinkVisibilityType（LinkVisibility：ByHostView／ByLinkView；文件另提 Custom，
    ///     「Custom 不支援經 API 設定」，讀取時可能回 Custom）、LinkedViewId（ByLinkView 時必須有效；無則 InvalidElementId）。
    ///   RevitLinkInstance.GetLinkDocument()、Instance.GetTotalTransform()（連結文件座標→主模型座標）。
    /// ByHostView：連結元件依主視圖的 View Range 與主視圖覆寫顯示，連結文件自己的 Plan Region 不作用。
    /// ByLinkView：依連結視圖（LinkedViewId）的 View Range、Plan Region 顯示。
    /// </summary>
    public static class LinkReader
    {
        public static void Read(Document doc, View source, ViewFrame frame, DrawingData data)
        {
            List<RevitLinkInstance> instances;
            try { instances = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList(); }
            catch (Exception ex) { data.Stats.Warnings.Add("links 收集失敗：" + ex.GetType().Name + " " + ex.Message); return; }

            var xfById = new Dictionary<long, Transform>();
            var docById = new Dictionary<long, Document>();
            var instById = new Dictionary<long, RevitLinkInstance>();
            foreach (var li in instances)
            {
                try
                {
                    var rec = ReadOne(doc, source, li, data, out Transform xf, out Document ldoc, out View lv);
                    data.Links.Add(rec);
                    xfById[rec.Id] = xf; docById[rec.Id] = ldoc; instById[rec.Id] = li;
                    // 連結視圖（ByLinkView／Custom 且有 LinkedViewId）的 Plan Region
                    if (rec.ViewRangeSource == "linkedView" && ldoc != null && lv != null)
                        PlanRegionReader.ReadLinkedView(ldoc, lv, li, xf, frame, data, "linkedView");
                }
                catch (Exception ex) { data.Stats.Warnings.Add("link " + SafeId(li) + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // 元件數：每個連結實際匯出了幾個元件
            var counts = new Dictionary<long, int>();
            foreach (var e in data.Elements)
            {
                if (e.LinkInstanceId < 0) continue;
                int c; counts.TryGetValue(e.LinkInstanceId, out c); counts[e.LinkInstanceId] = c + 1;
            }
            foreach (var lk in data.Links) { int c; counts.TryGetValue(lk.Id, out c); lk.ElementCount = c; }

            // 匯出回呼實際出現的連結 Plan Region 元件：反查補進 planRegions（連結視圖路徑沒抓到的也不漏）
            foreach (var e in data.Elements)
            {
                if (e.LinkInstanceId < 0 || e.Bic != "OST_PlanRegion") continue;
                Document ldoc; Transform xf; RevitLinkInstance li;
                if (!docById.TryGetValue(e.LinkInstanceId, out ldoc) || ldoc == null) continue;
                xfById.TryGetValue(e.LinkInstanceId, out xf);
                instById.TryGetValue(e.LinkInstanceId, out li);
                if (li == null) continue;
                PlanRegionReader.ReadLinkedById(ldoc, e.Id, li, xf ?? Transform.Identity, frame, data, "exportElement");
            }
        }

        private static LinkRec ReadOne(Document doc, View source, RevitLinkInstance li, DrawingData data,
            out Transform xf, out Document ldoc, out View linkedView)
        {
            var rec = new LinkRec { Id = li.Id.Value, Uid = li.UniqueId, Name = SafeName(li) };
            linkedView = null;
            try { var lt = doc.GetElement(li.GetTypeId()) as RevitLinkType; if (lt != null) rec.TypeName = lt.Name; } catch { }
            ldoc = null;
            try { ldoc = li.GetLinkDocument(); } catch { }
            rec.Loaded = ldoc != null;
            if (ldoc != null) { try { rec.DocTitle = ldoc.Title; } catch { } }
            xf = Transform.Identity;
            try { xf = li.GetTotalTransform(); } catch (Exception ex) { rec.Note = "GetTotalTransform 失敗：" + ex.Message; }
            rec.Origin = V(xf.Origin); rec.BasisX = V(xf.BasisX); rec.BasisY = V(xf.BasisY); rec.BasisZ = V(xf.BasisZ);

            // ---- 顯示設定 ----
            RevitLinkGraphicsSettings gs = null;
            try
            {
                gs = source.GetLinkOverrides(li.Id);
                if (gs != null) rec.OverridesFrom = "instance";
                else
                {
                    gs = source.GetLinkOverrides(li.GetTypeId());
                    if (gs != null) rec.OverridesFrom = "type";
                }
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { rec.Visibility = "unsupported"; }
            catch (Exception ex) { rec.Visibility = "error:" + ex.GetType().Name; rec.Note = ex.Message; }

            if (gs != null)
            {
                try
                {
                    rec.Visibility = Lower(gs.LinkVisibilityType.ToString());
                    var lvid = gs.LinkedViewId;
                    if (lvid != null && lvid.Value > 0 && ldoc != null)
                    {
                        rec.LinkedViewId = lvid.Value;
                        linkedView = ldoc.GetElement(lvid) as View;
                        if (linkedView != null) { rec.LinkedViewName = linkedView.Name; rec.LinkedViewType = linkedView.ViewType.ToString(); }
                    }
                }
                catch (Exception ex) { rec.Note = (rec.Note ?? "") + " LinkVisibilityType 讀取失敗：" + ex.Message; }
            }
            else if (rec.Visibility == "none")
            {
                // 沒有任何覆寫＝預設「依主視圖」
                rec.Note = "此視圖沒有此連結的覆寫設定；Revit 預設為依主視圖（byHostView）";
            }

            // ---- View Range ----
            bool useLinked = linkedView is ViewPlan && (rec.Visibility == "bylinkview" || rec.Visibility == "custom");
            if (useLinked)
            {
                rec.ViewRangeSource = "linkedView";
                var vr = ViewOverrides.ReadViewRange(ldoc, linkedView);
                if (vr != null)
                {
                    foreach (var p in vr.Planes)
                    {
                        if (!p.HasAbs) continue;
                        try { p.HostAbsFt = xf.OfPoint(new XYZ(0, 0, p.AbsFt)).Z; p.HasHostAbs = true; } catch { }
                    }
                }
                rec.ViewRange = vr;
                if (rec.Visibility == "custom")
                    rec.Note = (rec.Note ?? "") + " Custom：API 讀不到分項設定，這裡只能給 LinkedViewId 的 View Range 作參考";
            }
            else if (rec.Visibility == "custom")
            {
                rec.ViewRangeSource = "unknown";
                rec.Note = (rec.Note ?? "") + " Custom 且沒有有效的 LinkedViewId；View Range 無法取得";
            }
            else
            {
                rec.ViewRangeSource = "host";
                rec.ViewRange = data.View.ViewRange;
                if (rec.Visibility == "bylinkview")
                    rec.Note = (rec.Note ?? "") + " ByLinkView 但連結視圖不是平面視圖或讀不到，退回主視圖的 View Range";
            }
            if (rec.Visibility == "bylinkview") rec.Visibility = "byLinkView";
            else if (rec.Visibility == "byhostview") rec.Visibility = "byHostView";
            if (rec.Note != null) rec.Note = rec.Note.Trim();
            return rec;
        }

        private static string Lower(string s) { return (s ?? "").ToLowerInvariant(); }
        private static Vec3 V(XYZ p) { return new Vec3(p.X, p.Y, p.Z); }
        private static string SafeName(Element e) { try { return e.Name; } catch { return null; } }
        private static string SafeId(Element e) { try { return e.Id.Value.ToString(); } catch { return "?"; } }
    }
}
