using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    public static class ViewExporter
    {
        public static ViewInfo BuildViewInfo(Document doc, View view, out ViewFrame frame)
        {
            var o = view.Origin; var r = view.RightDirection; var u = view.UpDirection; var d = view.ViewDirection;
            frame = new ViewFrame(new Vec3(o.X, o.Y, o.Z), new Vec3(r.X, r.Y, r.Z), new Vec3(u.X, u.Y, u.Z), new Vec3(d.X, d.Y, d.Z));
            var info = new ViewInfo
            {
                Id = view.Id.Value,
                UniqueId = view.UniqueId,
                Name = view.Name,
                ViewType = view.ViewType.ToString(),
                Scale = SafeScale(view),
                Origin = frame.Origin, Right = frame.Right, Up = frame.Up, ViewDir = frame.ViewDir,
                CropActive = view.CropBoxActive,
                DisplayStyle = SafeStyle(view),
                DocTitle = doc.Title,
            };
            try
            {
                var cb = view.CropBox;
                if (cb != null)
                {
                    double minU = double.MaxValue, minV = double.MaxValue, maxU = double.MinValue, maxV = double.MinValue;
                    foreach (var x in new[] { cb.Min.X, cb.Max.X })
                        foreach (var y in new[] { cb.Min.Y, cb.Max.Y })
                        {
                            var pm = cb.Transform.OfPoint(new XYZ(x, y, 0));
                            double uu, vv, ww;
                            frame.Project(new Vec3(pm.X, pm.Y, pm.Z), out uu, out vv, out ww);
                            minU = Math.Min(minU, uu); maxU = Math.Max(maxU, uu);
                            minV = Math.Min(minV, vv); maxV = Math.Max(maxV, vv);
                        }
                    info.CropUv = new[] { minU, minV, maxU, maxV };
                }
            }
            catch { }
            return info;
        }

        private static int SafeScale(View v) { try { return v.Scale; } catch { return 0; } }
        private static string SafeStyle(View v) { try { return v.DisplayStyle.ToString(); } catch { return null; } }

        /// <summary>
        /// 在 Revit 主執行緒呼叫。有覆寫（spec.Any）時：TransactionGroup 內複製來源視圖→套覆寫→匯出→RollBack，
        /// 不留任何改動。回傳 DrawingData 並寫檔（outPath 非空時）。
        /// </summary>
        public static DrawingData Export(Document doc, View view, ExportOptionsEx opt, ViewOverrideSpec spec, string outPath, out long bytes, Action<DrawingData> beforeWrite = null)
        {
            if (spec == null || !spec.Any) return ExportCore(doc, view, view, opt, outPath, new List<string>(), out bytes, beforeWrite);

            var log = new List<string>();
            SectionOverrideRec sor = null;
            using (var tg = new TransactionGroup(doc, "RevitDrawingExport 臨時視圖"))
            {
                tg.Start();
                try
                {
                    View temp;
                    using (var t = new Transaction(doc, "RevitDrawingExport 複製視圖並套用覆寫"))
                    {
                        t.Start();
                        if (spec.Section != null)
                        {
                            // 0.7.3：剖面覆寫改用 ViewSection.CreateSection 建暫存剖面（改 CropBox.Transform 無效，見 ViewOverrides）
                            if (spec.ViewRange != null) log.Add("viewRange 不適用剖面視圖，已略過");
                            sor = new SectionOverrideRec();
                            temp = ViewOverrides.CreateSectionTemp(doc, view, spec.Section, log, sor);
                        }
                        else
                        {
                            if (!view.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
                                throw new InvalidOperationException("此視圖不能複製，無法套用覆寫");
                            var nid = view.Duplicate(ViewDuplicateOption.Duplicate);
                            temp = doc.GetElement(nid) as View;
                            if (temp == null) throw new InvalidOperationException("複製視圖失敗");
                            // 視圖樣板會鎖住 View Range 等參數：複製後脫離樣板（脫離時視圖保留樣板當下的設定，視覺不變）
                            try
                            {
                                if (temp.ViewTemplateId != null && temp.ViewTemplateId.Value > 0)
                                {
                                    log.Add("脫離視圖樣板（id " + temp.ViewTemplateId.Value + "）以便覆寫；視圖保留樣板設定");
                                    temp.ViewTemplateId = ElementId.InvalidElementId;
                                }
                            }
                            catch (Exception ex) { log.Add("脫離視圖樣板失敗：" + ex.Message); }
                            ViewOverrides.Apply(doc, temp, spec, log);
                        }
                        // 0.5.0：Regenerate 必須在交易內（0.4 在交易外呼叫，實機丟「Modification of the document is forbidden」，覆寫路徑全失敗）
                        doc.Regenerate();
                        if (sor != null) ViewOverrides.FinishSectionReport(sor, temp, spec.Section);
                        t.Commit();
                    }
                    return ExportCore(doc, temp, view, opt, outPath, log, out bytes, null, sor);
                }
                finally
                {
                    try { tg.RollBack(); } catch (Exception ex) { Log.Error("臨時視圖 RollBack 失敗", ex); }
                }
            }
        }

        /// <summary>0.7.0：直接匯出 view（不複製、不寫檔），回傳資料；探針流程在自己的 TransactionGroup 內呼叫。</summary>
        internal static DrawingData ExportData(Document doc, View view, ExportOptionsEx opt)
        {
            long b;
            return ExportCore(doc, view, view, opt, null, new List<string>(), out b);
        }

        private static DrawingData ExportCore(Document doc, View view, View source, ExportOptionsEx opt, string outPath, List<string> log, out long bytes, Action<DrawingData> beforeWrite = null, SectionOverrideRec sectionOverride = null)
        {
            ViewFrame frame;
            var info = BuildViewInfo(doc, view, out frame);
            info.ViewRange = ViewOverrides.ReadViewRange(doc, view);
            info.Section = ViewOverrides.ReadSection(view);
            info.OverrideLog = log;
            info.SectionOverride = sectionOverride;
            if (!ReferenceEquals(view, source))
            {
                info.UsedTempView = true;
                info.SourceViewId = source.Id.Value;
                info.Id = source.Id.Value; info.UniqueId = source.UniqueId; info.Name = source.Name;
            }
            var ctx = new DrawingExportContext(doc, view, info, frame, opt);
            using (var ce = new CustomExporter(doc, ctx))
            {
                ce.IncludeGeometricObjects = opt.IncludeGeometricObjects;
                ce.ShouldStopOnError = false;
                ce.Export2DIncludingAnnotationObjects = opt.IncludeAnnotations;
                ce.Export2DGeometricObjectsIncludingPatternLines = opt.IncludePatternLines;
                DisplayStyle ds;
                if (!string.IsNullOrEmpty(opt.ForceDisplayStyle) && Enum.TryParse(opt.ForceDisplayStyle, true, out ds))
                    ce.Export2DForceDisplayStyle = ds;
                ce.Export(view);
            }
            // Plan Region 屬於來源視圖（臨時複製視圖不一定帶 plan region），一律從來源視圖讀
            if (source is ViewPlan) PlanRegionReader.Read(doc, source, frame, ctx.Data, null);
            // 0.4.0：相依視圖（dependent view）的 Plan Region 屬於「主視圖」，來源視圖的收集器讀不到，另從主視圖讀
            try
            {
                var pid = source.GetPrimaryViewId();
                if (pid != null && pid.Value > 0)
                {
                    var pv = doc.GetElement(pid) as View;
                    if (pv != null)
                    {
                        info.PrimaryViewId = pid.Value; info.PrimaryViewName = pv.Name;
                        if (pv is ViewPlan) PlanRegionReader.Read(doc, pv, frame, ctx.Data, "primaryView");
                    }
                }
            }
            catch (Exception ex) { ctx.Data.Stats.Warnings.Add("主視圖（相依視圖）Plan Region 收集失敗：" + ex.GetType().Name + " " + ex.Message); }
            try
            {
                var vp = source as ViewPlan;
                if (vp != null)
                {
                    var ub = vp.GetUnderlayBaseLevel(); var ut = vp.GetUnderlayTopLevel();
                    if (ub != null && ub.Value > 0) { info.UnderlayBaseLevelId = ub.Value; info.UnderlayBaseLevelName = (doc.GetElement(ub) as Level)?.Name; }
                    if (ut != null && ut.Value > 0) { info.UnderlayTopLevelId = ut.Value; info.UnderlayTopLevelName = (doc.GetElement(ut) as Level)?.Name; }
                }
            }
            catch (Exception ex) { ctx.Data.Stats.Warnings.Add("Underlay 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            // 0.3.0：連結模型的顯示設定（links[]）與連結 Plan Region；用來源視圖的 GetLinkOverrides
            try { LinkReader.Read(doc, source, frame, ctx.Data); }
            catch (Exception ex) { ctx.Data.Stats.Warnings.Add("links 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            if (beforeWrite != null)
            {
                try { beforeWrite(ctx.Data); }
                catch (Exception ex) { ctx.Data.Stats.Warnings.Add("匯出後處理失敗：" + ex.GetType().Name + " " + ex.Message); }
            }
            bytes = 0;
            if (!string.IsNullOrEmpty(outPath))
            {
                var dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                    DrawingJsonWriter.Write(ctx.Data, sw);
                bytes = new FileInfo(outPath).Length;
            }
            return ctx.Data;
        }
    }
}
