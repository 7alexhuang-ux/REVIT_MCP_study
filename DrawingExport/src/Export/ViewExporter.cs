using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
            if (spec != null && spec.ViewRangeOverride != null) return ExportWithViewRangeOverride(doc, view, opt, spec.ViewRangeOverride, spec.PlanRegionsMode, outPath, out bytes, beforeWrite);
            if (spec == null || !spec.Any) return ExportCore(doc, view, view, opt, outPath, new List<string>(), out bytes, beforeWrite);

            var log = new List<string>();
            SectionOverrideRec sor = null;
            DrawingData result = null;
            bool rolledBack = false;
            var rbWarnings = new List<string>();
            int elemBefore = CountModelElements(doc);
            // 0.7.6：暫存剖面的剖面線是 Viewer 元素（OST_Viewers），不是視圖本身；先記下既有 Viewer，建完暫存視圖後取差集
            var viewersBefore = CollectViewerIds(doc);
            HashSet<long> skipIds = null;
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
                    skipIds = new HashSet<long> { temp.Id.Value };
                    foreach (var vid in CollectViewerIds(doc)) if (!viewersBefore.Contains(vid)) skipIds.Add(vid);
                    log.Add("tempView.selfSkipIds=" + string.Join(",", skipIds));
                    // 0.7.5：檔案改到 RollBack 之後才寫（才能把 rolledBack 結果寫進去），這裡 outPath 傳 null
                    long b0;
                    result = ExportCore(doc, temp, view, opt, null, log, out b0, beforeWrite, sor, skipIds);
                }
                finally
                {
                    // 0.7.5：比照 PlanRegionProbe——RollBack 丟例外時重試一次；兩次都失敗＝暫存視圖可能留在使用者文件
                    for (int attempt = 1; attempt <= 2 && !rolledBack; attempt++)
                    {
                        try { tg.RollBack(); rolledBack = true; if (attempt > 1) rbWarnings.Add("臨時視圖 RollBack 第 " + attempt + " 次才成功"); }
                        catch (Exception ex)
                        {
                            Log.Error("臨時視圖 RollBack 失敗（第 " + attempt + " 次）", ex);
                            rbWarnings.Add("臨時視圖 RollBack 失敗（第 " + attempt + " 次）：" + ex.Message);
                            if (attempt == 1) { try { System.Threading.Thread.Sleep(200); } catch { } }
                        }
                    }
                }
            }
            // result 為 null＝上面丟了例外（已在 finally 嘗試 RollBack、例外繼續往外傳，不會走到這裡）
            int elemAfter = CountModelElements(doc);
            bool ok = rolledBack && elemBefore == elemAfter;
            foreach (var w in rbWarnings) result.Stats.Warnings.Add(w);
            if (!ok)
                result.Stats.Warnings.Add((!rolledBack ? "臨時視圖 RollBack 失敗（已重試一次），文件可能殘留暫存視圖，請關閉不存檔或手動復原；" : "")
                    + (elemBefore != elemAfter ? "模型元件數改變（before=" + elemBefore + "，after=" + elemAfter + "），暫存視圖可能殘留；" : ""));
            result.View.RolledBack = ok;
            if (sor != null) sor.RolledBack = ok;
            bytes = WriteJsonFile(result, outPath);
            return result;
        }

        /// <summary>
        /// 0.7.16：viewRangeOverride——在 TransactionGroup 內「直接」暫改平面視圖的 View Range（不複製視圖），在改過的範圍下匯出，匯出後一定 RollBack（例外路徑也是），
        /// 不存檔。RollBack 後重新讀回 View Range 與原值核對（viewRangeOverride.viewRangeRestored）；沒還原或模型元件數改變＝rolledBack:false（呼叫端視為失敗）。
        /// 匯出檔的 view.viewRange＝匯出當下（已套要求值）、view.viewRangeOriginal＝改之前。
        /// </summary>
        private static DrawingData ExportWithViewRangeOverride(Document doc, View view, ExportOptionsEx opt, double?[] req, string planRegionsMode, string outPath, out long bytes, Action<DrawingData> beforeWrite)
        {
            bool followRegions = planRegionsMode == ViewRangeOverrideMath.PlanRegionsFollow;
            var vp = view as ViewPlan;
            if (vp == null) throw new ArgumentException("viewRangeOverride 只適用平面視圖（ViewPlan），此視圖是 " + view.ViewType);
            var original = ViewOverrides.ReadViewRange(doc, view);
            if (original == null || original.GenLevelId < 0 || original.Planes.Count < 4)
                throw new InvalidOperationException("讀不到視圖的 GenLevel 或 View Range，無法用 viewRangeOverride");
            // 先檢查合法性（不動文件）：要求值蓋過現值後 Top ≥ Cut ≥ Bottom ≥ ViewDepth
            double?[] eff;
            string bad = ViewRangeOverrideMath.Validate(req, ViewRangeOverrideMath.CurrentRelative(original), out eff);
            if (bad != null) throw new ArgumentException("viewRangeOverride：" + bad);

            var rec = new ViewRangeOverrideRec { PlanRegionsMode = followRegions ? ViewRangeOverrideMath.PlanRegionsFollow : ViewRangeOverrideMath.PlanRegionsIgnore };
            for (int i = 0; i < 4; i++) rec.RequestedOffsetFt[i] = req[i];
            var log = new List<string>();
            // 0.7.21：planRegions＝follow → 先記下視圖（與相依視圖的主視圖）擁有的 Plan Region id，RollBack 後核對全部回來
            List<long> regionsBefore = followRegions ? CollectRegionIds(doc, view) : null;
            if (followRegions) log.Add("viewRangeOverride.planRegions＝follow：暫時移除視圖擁有的 Plan Region（" + regionsBefore.Count + " 個：" + string.Join(",", regionsBefore) + "），整張視圖套視圖自己的範圍，匯出後隨 RollBack 還原");
            bool anyOffset = req.Any(x => x.HasValue);
            for (int i = 0; i < 4; i++)
                if (req[i].HasValue) log.Add("viewRangeOverride." + ViewRangeOverrideMath.PlaneNames[i] + "＝GenLevel（" + original.GenLevelName + "）+ " + req[i].Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + " ft");

            DrawingData result = null;
            Exception failure = null;
            bool rolledBack = false;
            var rbWarnings = new List<string>();
            int elemBefore = CountModelElements(doc);
            long templateBefore = TemplateIdOf(view);
            using (var tg = new TransactionGroup(doc, "RevitDrawingExport 暫改 View Range"))
            {
                tg.Start();
                try
                {
                    using (var t = new Transaction(doc, "RevitDrawingExport 暫改 View Range（匯出後 RollBack）"))
                    {
                        t.Start();
                        // 0.7.21：planRegions＝follow：暫時刪除視圖擁有的 Plan Region（Revit 2024 API 無法改區域的 View Range，見 ViewRangeOverrideMath.ParsePlanRegions）；整個 TransactionGroup RollBack 會還原
                        if (followRegions && regionsBefore.Count > 0)
                        {
                            var deleted = doc.Delete(regionsBefore.Select(x => new ElementId(x)).ToList());
                            rec.RegionsRemoved.AddRange(regionsBefore);
                            log.Add("planRegions＝follow：Document.Delete 回傳 " + (deleted != null ? deleted.Count : 0) + " 個被刪元件（Plan Region 與其 Sketch）");
                        }
                        // 0.7.17：第一次套用若丟例外（例如視圖樣板鎖住 View Range）也走「脫離樣板重套」補救，不只是讀回不符
                        string firstErr = null;
                        List<string> mism = null;
                        try
                        {
                            if (anyOffset) ViewOverrides.ApplyViewRangeOffsets(vp, req);
                            doc.Regenerate();
                            mism = ViewRangeOverrideMath.Mismatches(ViewOverrides.ReadViewRange(doc, view), req);
                        }
                        catch (Exception ex) { firstErr = ex.GetType().Name + "：" + ex.Message; }
                        bool hasTemplate = view.ViewTemplateId != null && view.ViewTemplateId.Value > 0;
                        if ((firstErr != null || mism.Count > 0) && hasTemplate)
                        {
                            // 視圖樣板可能鎖住 View Range：暫時脫離樣板（脫離時視圖保留樣板當下的設定；整個 TransactionGroup RollBack 會還原）後重套
                            log.Add((firstErr != null ? "第一次套用丟例外（" + firstErr + "）" : "改完讀回與要求不符（" + string.Join("；", mism) + "）") + "，視圖有樣板（id " + view.ViewTemplateId.Value + "）→ 暫時脫離樣板後重套");
                            view.ViewTemplateId = ElementId.InvalidElementId;
                            rec.TemplateDetached = true;
                            ViewOverrides.ApplyViewRangeOffsets(vp, req);
                            doc.Regenerate();
                            mism = ViewRangeOverrideMath.Mismatches(ViewOverrides.ReadViewRange(doc, view), req);
                            firstErr = null;
                        }
                        if (firstErr != null) throw new InvalidOperationException("暫改 View Range 失敗：" + firstErr);
                        if (mism.Count > 0) throw new InvalidOperationException("暫改 View Range 後讀回與要求不符：" + string.Join("；", mism));
                        var cst = t.Commit();
                        if (cst != TransactionStatus.Committed) throw new InvalidOperationException("暫改 View Range 的交易沒有提交（TransactionStatus＝" + cst + "）");
                    }
                    // 0.7.17：提交後再讀一次確認，才算 applied
                    var mism2 = ViewRangeOverrideMath.Mismatches(ViewOverrides.ReadViewRange(doc, view), req);
                    if (mism2.Count > 0) throw new InvalidOperationException("暫改 View Range 提交後讀回與要求不符：" + string.Join("；", mism2));
                    rec.Applied = true;
                    long b0;
                    result = ExportCore(doc, view, view, opt, null, log, out b0, beforeWrite);
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    // 例外路徑也要 RollBack：失敗重試一次（同臨時視圖路徑）
                    for (int attempt = 1; attempt <= 2 && !rolledBack; attempt++)
                    {
                        try { tg.RollBack(); rolledBack = true; if (attempt > 1) rbWarnings.Add("暫改 View Range 的 RollBack 第 " + attempt + " 次才成功"); }
                        catch (Exception ex)
                        {
                            Log.Error("暫改 View Range RollBack 失敗（第 " + attempt + " 次）", ex);
                            rbWarnings.Add("暫改 View Range 的 RollBack 失敗（第 " + attempt + " 次）：" + ex.Message);
                            if (attempt == 1) { try { System.Threading.Thread.Sleep(200); } catch { } }
                        }
                    }
                }
            }
            // RollBack 後重新讀回 View Range 與原值核對（文件有沒有真的還原）
            string diff = null;
            bool restored = false;
            try { restored = ViewRangeOverrideMath.Same(original, ViewOverrides.ReadViewRange(doc, view), out diff); }
            catch (Exception ex) { diff = "RollBack 後讀回失敗：" + ex.GetType().Name + " " + ex.Message; }
            long templateAfter = TemplateIdOf(view);
            bool templateRestored = templateBefore == templateAfter;
            // 0.7.21：follow 時另核對 Plan Region 是否全部回來（重新收集 id，與移除前比對）
            bool regionsRestored = true; string regionDiff = null;
            if (followRegions)
            {
                try { regionsRestored = ViewRangeOverrideMath.SameIdSet(regionsBefore, CollectRegionIds(doc, view), out regionDiff); }
                catch (Exception ex) { regionsRestored = false; regionDiff = "RollBack 後重新收集 Plan Region 失敗：" + ex.GetType().Name + " " + ex.Message; }
                rec.RegionsRestored = regionsRestored;
            }
            rec.Restored = restored && templateRestored && regionsRestored;
            int elemAfter = CountModelElements(doc);
            bool ok = rolledBack && rec.Restored.Value && elemBefore == elemAfter;
            string problem = (!rolledBack ? "RollBack 失敗（已重試一次），文件的 View Range 可能仍是暫改值，請關閉不存檔或手動復原；" : "")
                + (!regionsRestored ? "RollBack 後 Plan Region 與移除前不同（" + regionDiff + "），區域可能被刪除，請關閉不存檔或手動復原；" : "")
                + (!restored ? "RollBack 後 View Range 與原值不同（" + diff + "）；" : "")
                + (!templateRestored ? "RollBack 後視圖樣板 id 與原值不同（before=" + templateBefore + "，after=" + templateAfter + "）；" : "")
                + (elemBefore != elemAfter ? "模型元件數改變（before=" + elemBefore + "，after=" + elemAfter + "）；" : "");

            if (failure != null)
            {
                // 例外：已盡力 RollBack；把還原核對結果帶在訊息裡一起丟出
                throw new InvalidOperationException(failure.Message + "（已 RollBack：" + (ok ? "文件已還原，View Range 與原值相同" : "還原未確認——" + problem) + "）", failure);
            }
            foreach (var w in rbWarnings) result.Stats.Warnings.Add(w);
            if (!ok) result.Stats.Warnings.Add(problem);
            if (followRegions)
                rec.Notes.Add("planRegions＝follow：Revit 2024 API 無法讀寫 Plan Region 的 View Range（PLAN_REGION_VIEW_RANGE 參數 StorageType 為 None），所以「跟隨」＝暫時移除視圖擁有的 Plan Region " + rec.RegionsRemoved.Count + " 個，整張視圖套視圖自己（已位移）的範圍；不是逐區域位移同樣的偏移。匯出內容的 planRegions[] 因此為空。RollBack 後區域" + (regionsRestored ? "全部回來（id 與移除前相同）" : "未全部回來（見 warnings）"));
            if (rec.TemplateDetached) rec.Notes.Add("視圖樣板鎖住 View Range：已暫時脫離樣板後重套；RollBack 後樣板 id " + (templateRestored ? "已還原（" + templateBefore + "）" : "未還原（見 warnings）"));
            result.View.ViewRangeOriginal = original;
            result.View.ViewRangeOverride = rec;
            result.View.RolledBack = ok;
            bytes = WriteJsonFile(result, outPath);
            return result;
        }

        /// <summary>0.7.21：視圖擁有的 Plan Region 元件 id（升冪）；相依視圖另含主視圖擁有的（Plan Region 屬於主視圖）。</summary>
        private static List<long> CollectRegionIds(Document doc, View view)
        {
            var ids = new HashSet<long>();
            foreach (var e in PlanRegionReader.CollectOwned(doc, view.Id)) ids.Add(e.Id.Value);
            try
            {
                var pid = view.GetPrimaryViewId();
                if (pid != null && pid.Value > 0)
                    foreach (var e in PlanRegionReader.CollectOwned(doc, pid)) ids.Add(e.Id.Value);
            }
            catch { }
            var l = new List<long>(ids);
            l.Sort();
            return l;
        }

        private static long TemplateIdOf(View v)
        {
            try { var id = v.ViewTemplateId; return id == null ? -1 : id.Value; } catch { return -1; }
        }

        private static HashSet<long> CollectViewerIds(Document doc)
        {
            var set = new HashSet<long>();
            try
            {
                foreach (var id in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().ToElementIds())
                    set.Add(id.Value);
            }
            catch { }
            return set;
        }

        private static int CountModelElements(Document doc)
        {
            try { return new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount(); } catch { return -1; }
        }

        private static long WriteJsonFile(DrawingData data, string outPath)
        {
            if (string.IsNullOrEmpty(outPath)) return 0;
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                DrawingJsonWriter.Write(data, sw);
            return new FileInfo(outPath).Length;
        }

        /// <summary>0.7.0：直接匯出 view（不複製、不寫檔），回傳資料；探針流程在自己的 TransactionGroup 內呼叫。</summary>
        internal static DrawingData ExportData(Document doc, View view, ExportOptionsEx opt)
        {
            long b;
            return ExportCore(doc, view, view, opt, null, new List<string>(), out b);
        }

        private static DrawingData ExportCore(Document doc, View view, View source, ExportOptionsEx opt, string outPath, List<string> log, out long bytes, Action<DrawingData> beforeWrite = null, SectionOverrideRec sectionOverride = null, HashSet<long> skipSelfIds = null)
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
            // 0.7.5／0.7.6：臨時視圖自身的元素（暫存剖面線＝Viewer 元素，cat=Views／bic=OST_Viewers）不是來源視圖看得到的東西，匯出時排除；
            // 來源視圖自己的剖面線不受影響。0.7.5 只排除視圖 id（實機沒生效），0.7.6 改排除視圖 id＋新出現的 Viewer id
            if (!ReferenceEquals(view, source))
            {
                var ids = skipSelfIds != null ? new HashSet<long>(skipSelfIds) : new HashSet<long>();
                ids.Add(view.Id.Value);
                ctx.SkipSelfElementIds = ids;
            }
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
            if (ctx.SkippedSelfCount > 0) info.TempViewSelfSkipped = ctx.SkippedSelfCount;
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
            bytes = WriteJsonFile(ctx.Data, outPath);
            return ctx.Data;
        }
    }
}
