using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    public sealed class ProbeOptions
    {
        /// <summary>粗掃的高度間距（英呎）。</summary>
        public double StepFt = 0.25;
        /// <summary>精修（轉折處）的高度間距（英呎），1/32 英呎≈9.5 mm。</summary>
        public double FineStepFt = 1.0 / 32.0;
        /// <summary>掃描範圍（絕對高程，英呎）；null＝視圖所屬標高 −2 到 +14。</summary>
        public double? ZMinFt, ZMaxFt;
        /// <summary>探針牆長度（英呎）。</summary>
        public double ProbeLenFt = 0.4;
        /// <summary>候選點格距（英呎）。</summary>
        public double SpacingFt = 1.0;
        /// <summary>true＝略過精修。</summary>
        public bool CoarseOnly;
        /// <summary>只探這些 Plan Region id（空＝全部，另一定探對照組）。</summary>
        public HashSet<long> OnlyRegions;
    }

    /// <summary>
    /// 0.7.0：用「探針」量 Plan Region 實際生效的 View Range（Revit 2024 API 讀不到區域的 PlanViewRange，見 PlanRegionReader）。
    /// 做法：TransactionGroup 內，在每個區域內的空地（以及區域外的對照組）逐高度放細小臨時牆（高度＝間距，連續堆疊），
    /// 以 2D 匯出判斷每個高度的探針是「被剖」「投影」或「不顯示」；轉折處再以細間距精修；最後 TransactionGroup.RollBack（不留任何改動）。
    /// 判讀：探針牆跨過剖切面→切面線；整個在剖切面以下、下緣以上→投影線；整個在下緣以下或剖切面以上→不顯示。
    /// 能量到：剖切面高度、「最低有顯示」高度（＝下緣／視圖深度兩者中較高者生效的那個，牆無法分辨）、最高有顯示高度。
    /// 量不到：Top（牆在剖切面以上不顯示，與 Top 無關）、下緣與視圖深度各自的值（兩者在牆上表現相同）。
    /// 對照組（區域外）理論上應得到視圖本身的 View Range；對照不符表示探針法不可靠，結果標 controlMatch=false。
    /// 未實機驗證。
    /// </summary>
    public static class PlanRegionProbe
    {
        private const double Eps = 1e-6;

        private sealed class Site
        {
            public string Kind;            // control｜region
            public long RegionId = -1;
            public bool HiddenInView;
            public List<double[]> Loops;   // 區域邊界（xy 交錯，英呎）；對照組為 null
            public List<XYZ> Points = new List<XYZ>();
            public List<Probe> Probes = new List<Probe>();
            public string Note;
        }

        private sealed class Probe
        {
            public double Z0, Z1;
            public long WallId = -1;
            public int PointIndex;
            public string Status = "unknown";   // none｜proj｜cut｜shown（顯示但分不出切／投）｜error
            public int Lines, Fills;
            public List<double> Widths = new List<double>();
            public string Error;
            public bool Fine;
        }

        // ================================================================ 入口
        public static object Run(Document doc, View view, ProbeOptions opt)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var vp = view as ViewPlan;
            if (vp == null) throw new ArgumentException("probe_plan_regions 只支援平面視圖");
            Level gen = vp.GenLevel;
            if (gen == null) throw new InvalidOperationException("視圖沒有 GenLevel，無法放置探針牆");
            var warnings = new List<string>();

            var expected = ViewOverrides.ReadViewRange(doc, view);
            double zMin = opt.ZMinFt ?? (gen.Elevation - 2.0);
            double zMax = opt.ZMaxFt ?? (gen.Elevation + 14.0);
            if (zMax <= zMin + opt.StepFt) throw new ArgumentException("掃描高度範圍太小");

            // ---- 區域與候選點（交易外，唯讀）----
            var frame = new ViewFrame(new Vec3(view.Origin.X, view.Origin.Y, view.Origin.Z), new Vec3(view.RightDirection.X, view.RightDirection.Y, view.RightDirection.Z),
                new Vec3(view.UpDirection.X, view.UpDirection.Y, view.UpDirection.Z), new Vec3(view.ViewDirection.X, view.ViewDirection.Y, view.ViewDirection.Z));
            var regionElems = PlanRegionReader.CollectOwned(doc, view.Id);
            var regions = new List<PlanRegionRec>();
            foreach (var e in regionElems)
            {
                try
                {
                    var rr = PlanRegionReader.ReadPublic(doc, view, frame, e);
                    rr.HiddenInView = !PlanRegionReader.IsVisibleIn(doc, view.Id, e.Id);
                    regions.Add(rr);
                }
                catch (Exception ex) { warnings.Add("讀取 Plan Region " + e.Id.Value + " 失敗：" + ex.Message); }
            }

            // 步驟 1（API 直接讀）：記錄各種取法的結果，探針法才有理由存在
            var apiTrial = new List<object>();
            foreach (var e in regionElems) apiTrial.Add(ApiTrial(e));

            var occ = BuildOccupancy(doc, view);
            Func<double, double, bool> inCrop = CropTester(view);
            var sites = new List<Site>();
            int needPts = (int)Math.Ceiling((zMax - zMin) / opt.StepFt) + 2;
            foreach (var rr in regions)
            {
                if (opt.OnlyRegions != null && opt.OnlyRegions.Count > 0 && !opt.OnlyRegions.Contains(rr.Id)) continue;
                var s = new Site { Kind = "region", RegionId = rr.Id, HiddenInView = rr.HiddenInView, Loops = rr.Loops };
                if (rr.Loops.Count == 0) { s.Note = "沒有邊界（Sketch 讀不到），略過"; sites.Add(s); continue; }
                PickPoints(s, rr.Loops, null, needPts, opt, occ, inCrop, null);
                sites.Add(s);
            }
            // 對照組：不在任何區域內；取離第一個區域中心最近的空地（同一帶，排除其他環境差異）
            {
                var s = new Site { Kind = "control" };
                double cx = 0, cy = 0; int cn = 0;
                foreach (var rr in regions) foreach (var l in rr.Loops) for (int i = 0; i + 1 < l.Length; i += 2) { cx += l[i]; cy += l[i + 1]; cn++; }
                if (cn > 0) { cx /= cn; cy /= cn; }
                else { var bb = occ.Union; cx = (bb[0] + bb[2]) / 2; cy = (bb[1] + bb[3]) / 2; }
                PickPoints(s, null, regions.Select(x => x.Loops).ToList(), needPts, opt, occ, inCrop, new[] { cx, cy });
                sites.Insert(0, s);
            }

            int elemBefore = CountElements(doc);
            var wallType = PickWallType(doc);
            if (wallType == null) throw new InvalidOperationException("找不到可用的基本牆類型");
            var allProbeIds = new HashSet<long>();
            var log = new List<string>();
            bool rolledBack = false;
            using (var tg = new TransactionGroup(doc, "RevitDrawingExport 探針"))
            {
                tg.Start();
                try
                {
                    // 牆類別在視圖被隱藏時（臨時）打開，TransactionGroup 結束會復原
                    using (var t = new Transaction(doc, "RevitDrawingExport 探針：牆可見"))
                    {
                        t.Start();
                        try
                        {
                            var wc = Category.GetCategory(doc, BuiltInCategory.OST_Walls);
                            if (wc != null && view.GetCategoryHidden(wc.Id)) { view.SetCategoryHidden(wc.Id, false); log.Add("牆類別在此視圖被隱藏，已臨時打開（會復原）"); }
                        }
                        catch (Exception ex) { warnings.Add("檢查牆類別可見性失敗：" + ex.Message); }
                        t.Commit();
                    }

                    // ---- 粗掃 ----
                    foreach (var s in sites)
                    {
                        s.Probes.Clear();
                        int j = 0;
                        for (double z = zMin; z < zMax - Eps && j < s.Points.Count; z += opt.StepFt, j++)
                            s.Probes.Add(new Probe { Z0 = z, Z1 = z + opt.StepFt, PointIndex = j });
                        if (s.Points.Count < needPts - 1 && s.Note == null) s.Note = "空地不足：只放了 " + s.Probes.Count + " / " + (needPts - 2) + " 個高度";
                    }
                    PlaceAndMeasure(doc, view, gen, wallType, sites, opt, allProbeIds, warnings);

                    // ---- 精修 ----
                    if (!opt.CoarseOnly)
                    {
                        var fineSites = new List<Site>();
                        foreach (var s in sites)
                        {
                            var fine = new List<Probe>();
                            var coarse = s.Probes.Where(p => p.Status != "error").OrderBy(p => p.Z0).ToList();
                            for (int i = 0; i + 1 < coarse.Count; i++)
                            {
                                if (Rank(coarse[i].Status) == Rank(coarse[i + 1].Status)) continue;
                                double lo = coarse[i].Z0, hi = coarse[i + 1].Z1;
                                for (double z = lo; z < hi - Eps; z += opt.FineStepFt) fine.Add(new Probe { Z0 = z, Z1 = z + opt.FineStepFt, Fine = true });
                            }
                            // 點位不夠就分批：每批最多 s.Points.Count 個
                            fineSites.Add(new Site { Kind = s.Kind, RegionId = s.RegionId, HiddenInView = s.HiddenInView, Points = s.Points, Probes = fine, Note = s.Note });
                        }
                        // 先刪掉粗掃探針，點位才空得出來
                        DeleteProbes(doc, sites);
                        int maxBatch = fineSites.Max(x => (x.Probes.Count + Math.Max(1, x.Points.Count) - 1) / Math.Max(1, x.Points.Count));
                        for (int b = 0; b < maxBatch; b++)
                        {
                            var bs = new List<Site>();
                            foreach (var fs in fineSites)
                            {
                                int cap = Math.Max(1, fs.Points.Count);
                                var slice = fs.Probes.Skip(b * cap).Take(cap).ToList();
                                var ns = new Site { Kind = fs.Kind, RegionId = fs.RegionId, Points = fs.Points, Probes = slice };
                                for (int k = 0; k < slice.Count; k++) slice[k].PointIndex = k;
                                bs.Add(ns);
                            }
                            PlaceAndMeasure(doc, view, gen, wallType, bs, opt, allProbeIds, warnings);
                            DeleteProbes(doc, bs);
                        }
                        for (int i = 0; i < sites.Count; i++) sites[i].Probes.AddRange(fineSites[i].Probes);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add("探針流程例外：" + ex.GetType().Name + " " + ex.Message);
                    throw;
                }
                finally
                {
                    try { tg.RollBack(); rolledBack = true; } catch (Exception ex) { Log.Error("探針 RollBack 失敗", ex); warnings.Add("RollBack 失敗：" + ex.Message); }
                }
            }
            int elemAfter = CountElements(doc);

            // ---- 判讀 ----
            double expCut = double.NaN, expBottom = double.NaN, expDepth = double.NaN, expTop = double.NaN;
            if (expected != null)
                foreach (var p in expected.Planes)
                {
                    if (!p.HasAbs) continue;
                    if (p.Name == "cut") expCut = p.AbsFt; else if (p.Name == "bottom") expBottom = p.AbsFt; else if (p.Name == "viewDepth") expDepth = p.AbsFt; else if (p.Name == "top") expTop = p.AbsFt;
                }
            Derived control = null;
            var siteOut = new List<object>();
            var results = new Dictionary<long, object>();
            foreach (var s in sites)
            {
                var d = Derive(s.Probes, opt);
                if (s.Kind == "control") control = d;
                siteOut.Add(SiteJson(s, d, true));
            }
            double ctrlCut = control != null ? control.CutMid : double.NaN;
            bool controlMatch = control != null && !double.IsNaN(ctrlCut) && !double.IsNaN(expCut) && Math.Abs(ctrlCut - expCut) <= 0.03;
            double lowestExpected = double.IsNaN(expBottom) ? expDepth : double.IsNaN(expDepth) ? expBottom : Math.Max(expBottom, expDepth);
            foreach (var s in sites)
            {
                if (s.Kind != "region") continue;
                var d = Derive(s.Probes, opt);
                results[s.RegionId] = new
                {
                    cutAbsFt = Rd(d.CutMid), cutIntervalFt = Interval(d.CutLo, d.CutHi),
                    lowestShownAbsFt = Rd(d.LowMid), lowestShownIntervalFt = Interval(d.LowLo, d.LowHi),
                    highestShownTopFt = Rd(d.HighTop),
                    confidence = d.Confidence, resolutionFt = Rd(d.Resolution),
                    cutDeltaFromControlFt = (control != null && !double.IsNaN(d.CutMid) && !double.IsNaN(ctrlCut)) ? Rd(d.CutMid - ctrlCut) : (double?)null,
                    lowestDeltaFromControlFt = (control != null && !double.IsNaN(d.LowMid) && !double.IsNaN(control.LowMid)) ? Rd(d.LowMid - control.LowMid) : (double?)null,
                    differsFromControl = (control != null && !double.IsNaN(d.CutMid) && !double.IsNaN(ctrlCut) && Math.Abs(d.CutMid - ctrlCut) > 0.03)
                                         || (control != null && !double.IsNaN(d.LowMid) && !double.IsNaN(control.LowMid) && Math.Abs(d.LowMid - control.LowMid) > 0.03),
                    controlMatch,
                    note = s.Note,
                    method = "probe-walls",
                    cannotMeasure = "Top、下緣與視圖深度各自的值（牆在剖切面以上不顯示、下緣與視圖深度對牆表現相同）；只量得到剖切面與最低有顯示高度",
                };
            }
            sw.Stop();
            return new
            {
                ok = true,
                view = new { id = view.Id.Value, name = view.Name, genLevel = gen.Name, genLevelElevFt = gen.Elevation },
                scanFt = new { min = zMin, max = zMax, stepFt = opt.StepFt, fineStepFt = opt.CoarseOnly ? (double?)null : opt.FineStepFt },
                expectedViewRangeFt = new { top = Rd(expTop), cut = Rd(expCut), bottom = Rd(expBottom), viewDepth = Rd(expDepth), lowestExpected = Rd(lowestExpected) },
                control = control == null ? null : new
                {
                    cutAbsFt = Rd(control.CutMid), cutIntervalFt = Interval(control.CutLo, control.CutHi),
                    lowestShownAbsFt = Rd(control.LowMid), lowestShownIntervalFt = Interval(control.LowLo, control.LowHi),
                    cutMatchesViewRange = controlMatch,
                    lowestMatchesViewRange = !double.IsNaN(lowestExpected) && !double.IsNaN(control.LowMid) && Math.Abs(control.LowMid - lowestExpected) <= 0.03,
                    confidence = control.Confidence,
                },
                controlMatch,
                regions = results,
                apiTrial,
                sites = siteOut,
                modelElementCount = new { before = elemBefore, after = elemAfter, unchanged = elemBefore == elemAfter },
                rolledBack,
                probesCreated = allProbeIds.Count,
                log, warnings,
                elapsedMs = sw.ElapsedMilliseconds,
            };
        }

        /// <summary>直接用 API 讀 Plan Region 的 View Range 的各種取法與結果（2024：參數存在但 StorageType=None，讀不到值）。</summary>
        private static object ApiTrial(Element e)
        {
            object byBuiltIn = null, byTypeId = null; var named = new List<string>();
            try
            {
                var p = e.get_Parameter(BuiltInParameter.PLAN_REGION_VIEW_RANGE);
                byBuiltIn = p == null ? (object)"null（get_Parameter 回 null）" : new { storage = p.StorageType.ToString(), hasValue = p.HasValue, asValueString = Safe(() => p.AsValueString()), asString = Safe(() => p.AsString()), isReadOnly = p.IsReadOnly };
            }
            catch (Exception ex) { byBuiltIn = "例外：" + ex.GetType().Name + " " + ex.Message; }
            try
            {
                var p = e.GetParameter(ParameterTypeId.PlanRegionViewRange);
                byTypeId = p == null ? (object)"null（GetParameter 回 null）" : new { storage = p.StorageType.ToString(), hasValue = p.HasValue, asValueString = Safe(() => p.AsValueString()), asString = Safe(() => p.AsString()), isReadOnly = p.IsReadOnly };
            }
            catch (Exception ex) { byTypeId = "例外：" + ex.GetType().Name + " " + ex.Message; }
            try
            {
                foreach (Parameter pa in e.Parameters)
                {
                    string n = pa.Definition != null ? pa.Definition.Name : "";
                    if (n.IndexOf("range", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("View", StringComparison.OrdinalIgnoreCase) >= 0)
                        named.Add(n + " [" + pa.StorageType + "] hasValue=" + pa.HasValue + " value=" + Safe(() => pa.AsValueString()));
                }
            }
            catch { }
            return new
            {
                regionId = e.Id.Value,
                getParameter_BuiltInParameter_PLAN_REGION_VIEW_RANGE = byBuiltIn,
                GetParameter_ParameterTypeId_PlanRegionViewRange = byTypeId,
                parametersNamedRangeOrView = named,
                note = "RevitAPI.xml（2024.3）無 PlanViewRegion 類別；PlanViewRange 只能由 ViewPlan.GetViewRange 取得（視圖本身）。以上兩種參數取法 StorageType 為 None 時讀不到值 → 改用探針法",
            };
        }

        private static string Safe(Func<string> f) { try { return f(); } catch { return null; } }

        /// <summary>供 export_view_2d 掛進 planRegions[].viewRangeProbed：region id → 物件。</summary>
        public static Dictionary<long, object> RegionResults(object runResult)
        {
            var res = new Dictionary<long, object>();
            var prop = runResult.GetType().GetProperty("regions");
            var dict = prop != null ? prop.GetValue(runResult) as Dictionary<long, object> : null;
            return dict ?? res;
        }

        // ================================================================ 放置與量測
        private static void PlaceAndMeasure(Document doc, View view, Level gen, WallType wt, List<Site> sites, ProbeOptions opt, HashSet<long> allIds, List<string> warnings)
        {
            using (var t = new Transaction(doc, "RevitDrawingExport 探針：放牆"))
            {
                t.Start();
                foreach (var s in sites)
                    foreach (var p in s.Probes)
                    {
                        try
                        {
                            if (p.PointIndex >= s.Points.Count) { p.Status = "error"; p.Error = "沒有可用點位"; continue; }
                            var pt = s.Points[p.PointIndex];
                            var a = new XYZ(pt.X, pt.Y, gen.Elevation);
                            var b = new XYZ(pt.X + opt.ProbeLenFt, pt.Y, gen.Elevation);
                            var w = Wall.Create(doc, Line.CreateBound(a, b), wt.Id, gen.Id, p.Z1 - p.Z0, p.Z0 - gen.Elevation, false, false);
                            p.WallId = w.Id.Value; allIds.Add(p.WallId);
                        }
                        catch (Exception ex) { p.Status = "error"; p.Error = ex.GetType().Name + ": " + ex.Message; if (warnings.Count < 30) warnings.Add("探針牆建立失敗 z=" + p.Z0.ToString("0.####", CultureInfo.InvariantCulture) + "：" + ex.Message); }
                    }
                doc.Regenerate();
                t.Commit();
            }

            var eo = new ExportOptionsEx { IncludeAnnotations = false, IncludePatternLines = false };
            var data = ViewExporter.ExportData(doc, view, eo);
            var elemIdx = new Dictionary<long, int>();
            for (int i = 0; i < data.Elements.Count; i++) elemIdx[data.Elements[i].Id] = i;
            var linesBy = new Dictionary<int, List<LineRec>>();
            foreach (var l in data.Lines) { List<LineRec> ll; if (!linesBy.TryGetValue(l.Elem, out ll)) linesBy[l.Elem] = ll = new List<LineRec>(); ll.Add(l); }
            var fillsBy = new Dictionary<int, int>();
            foreach (var f in data.Fills) { int c; fillsBy.TryGetValue(f.Elem, out c); fillsBy[f.Elem] = c + 1; }

            // 全部探針線寬（用來分切／投：同一類別的切面線寬 > 投影線寬）
            var widths = new SortedSet<double>();
            foreach (var s in sites) foreach (var p in s.Probes)
            {
                int ei; if (p.WallId < 0 || !elemIdx.TryGetValue(p.WallId, out ei)) continue;
                List<LineRec> ll; if (!linesBy.TryGetValue(ei, out ll)) continue;
                foreach (var l in ll) if (l.Width > 0) widths.Add(Math.Round(l.Width, 6));
            }
            double wMax = widths.Count > 0 ? widths.Max : -1;
            bool twoWidths = widths.Count >= 2;
            foreach (var s in sites)
                foreach (var p in s.Probes)
                {
                    if (p.Status == "error") continue;
                    int ei;
                    if (p.WallId < 0 || !elemIdx.TryGetValue(p.WallId, out ei)) { p.Status = "none"; continue; }
                    List<LineRec> ll; linesBy.TryGetValue(ei, out ll);
                    int fills; fillsBy.TryGetValue(ei, out fills);
                    p.Lines = ll != null ? ll.Count : 0; p.Fills = fills;
                    if (ll != null) foreach (var l in ll) { double w = Math.Round(l.Width, 6); if (w > 0 && !p.Widths.Contains(w)) p.Widths.Add(w); }
                    if (p.Lines == 0 && p.Fills == 0) { p.Status = "none"; continue; }
                    // 證據優先序：LineClassifier 的 cls（同類別線寬排名）→ 全部探針的線寬（兩種以上時最大者＝切面線）→ 有填充（切面才有 poche；投影面的表面填充可能誤判，所以最後才看）
                    bool clsCut = ll != null && ll.Any(l => l.Cls == "cut"), clsProj = ll != null && ll.Any(l => l.Cls == "projection");
                    if (clsCut || clsProj) p.Status = clsCut ? "cut" : "proj";
                    else if (twoWidths && p.Widths.Count > 0) p.Status = p.Widths.Any(w => Math.Abs(w - wMax) < 1e-9) ? "cut" : "proj";
                    else p.Status = fills > 0 ? "cut" : "shown";
                }
        }

        private static void DeleteProbes(Document doc, List<Site> sites)
        {
            var ids = new List<ElementId>();
            foreach (var s in sites) foreach (var p in s.Probes) if (p.WallId > 0) { ids.Add(new ElementId(p.WallId)); p.WallId = -1; }
            if (ids.Count == 0) return;
            using (var t = new Transaction(doc, "RevitDrawingExport 探針：刪牆"))
            {
                t.Start();
                try { doc.Delete(ids); } catch (Exception ex) { Log.Error("刪除探針牆失敗", ex); }
                t.Commit();
            }
        }

        private static int CountElements(Document doc)
        {
            return new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        }

        private static WallType PickWallType(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>()
                .Where(w => { try { return w.Kind == WallKind.Basic; } catch { return false; } })
                .OrderBy(w => { try { return w.Width; } catch { return 99.0; } }).FirstOrDefault();
        }

        // ================================================================ 候選點
        private sealed class Occupancy
        {
            public List<double[]> Boxes = new List<double[]>();   // minx, miny, maxx, maxy
            public double[] Union = { 0, 0, 0, 0 };
        }

        private static Occupancy BuildOccupancy(Document doc, View view)
        {
            var o = new Occupancy();
            double ux0 = double.MaxValue, uy0 = double.MaxValue, ux1 = double.MinValue, uy1 = double.MinValue;
            var skipCats = new HashSet<long>
            {
                (long)BuiltInCategory.OST_Levels, (long)BuiltInCategory.OST_Grids, (long)BuiltInCategory.OST_Cameras, (long)BuiltInCategory.OST_RvtLinks,
                (long)BuiltInCategory.OST_Floors, (long)BuiltInCategory.OST_Roofs, (long)BuiltInCategory.OST_Ceilings, (long)BuiltInCategory.OST_Topography,
                (long)BuiltInCategory.OST_Rooms, (long)BuiltInCategory.OST_Areas, (long)BuiltInCategory.OST_PlanRegion, (long)BuiltInCategory.OST_Mass,
                (long)BuiltInCategory.OST_VolumeOfInterest, (long)BuiltInCategory.OST_CLines, (long)BuiltInCategory.OST_IOSModelGroups,
            };
            try
            {
                foreach (var e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
                {
                    try
                    {
                        var cat = e.Category; if (cat == null) continue;
                        if (cat.CategoryType != CategoryType.Model) continue;
                        long cid = cat.Id.Value;
                        if (skipCats.Contains(cid)) continue;
                        var bb = e.get_BoundingBox(null); if (bb == null) continue;
                        double w = bb.Max.X - bb.Min.X, h = bb.Max.Y - bb.Min.Y;
                        if (w > 80 && h > 80) continue;
                        o.Boxes.Add(new[] { bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y });
                        ux0 = Math.Min(ux0, bb.Min.X); uy0 = Math.Min(uy0, bb.Min.Y); ux1 = Math.Max(ux1, bb.Max.X); uy1 = Math.Max(uy1, bb.Max.Y);
                    }
                    catch { }
                }
            }
            catch { }
            if (o.Boxes.Count > 0) o.Union = new[] { ux0, uy0, ux1, uy1 };
            return o;
        }

        private static Func<double, double, bool> CropTester(View view)
        {
            try
            {
                if (!view.CropBoxActive) return (x, y) => true;
                var cb = view.CropBox; var inv = cb.Transform.Inverse;
                return (x, y) =>
                {
                    var q = inv.OfPoint(new XYZ(x, y, cb.Transform.Origin.Z));
                    return q.X > cb.Min.X + 1 && q.X < cb.Max.X - 1 && q.Y > cb.Min.Y + 1 && q.Y < cb.Max.Y - 1;
                };
            }
            catch { return (x, y) => true; }
        }

        private static bool InLoops(double x, double y, List<double[]> loops)
        {
            bool c = false;
            foreach (var l in loops)
            {
                int n = l.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double xi = l[2 * i], yi = l[2 * i + 1], xj = l[2 * j], yj = l[2 * j + 1];
                    if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) c = !c;
                }
            }
            return c;
        }

        private static double DistToLoops(double x, double y, List<double[]> loops)
        {
            double best = double.MaxValue;
            foreach (var l in loops)
            {
                int n = l.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double d = SymbolMath.DistPtSeg(new P2(x, y), new P2(l[2 * j], l[2 * j + 1]), new P2(l[2 * i], l[2 * i + 1]));
                    if (d < best) best = d;
                }
            }
            return best;
        }

        /// <summary>region 點：在 inside 迴圈內（偶奇）、離邊界 ≥ 0.8 ft、探針牆外框不碰既有元件、在裁剪框內。對照組：不在任何 outsideRegions 內，取離 near 最近者。</summary>
        private static void PickPoints(Site s, List<double[]> inside, List<List<double[]>> outsideRegions, int need, ProbeOptions opt, Occupancy occ,
            Func<double, double, bool> inCrop, double[] near)
        {
            double x0, y0, x1, y1;
            if (inside != null)
            {
                x0 = double.MaxValue; y0 = double.MaxValue; x1 = double.MinValue; y1 = double.MinValue;
                foreach (var l in inside) for (int i = 0; i + 1 < l.Length; i += 2) { x0 = Math.Min(x0, l[i]); x1 = Math.Max(x1, l[i]); y0 = Math.Min(y0, l[i + 1]); y1 = Math.Max(y1, l[i + 1]); }
            }
            else
            {
                x0 = occ.Union[0] - 10; y0 = occ.Union[1] - 10; x1 = occ.Union[2] + 10; y1 = occ.Union[3] + 10;
                if (near != null) { x0 = Math.Max(x0, near[0] - 60); x1 = Math.Min(x1, near[0] + 60); y0 = Math.Max(y0, near[1] - 60); y1 = Math.Min(y1, near[1] + 60); }
            }
            double step = inside != null ? opt.SpacingFt : Math.Max(opt.SpacingFt, 2.0);
            int maxCand = Math.Max(need * 8, 200);
            // 格點上限：避免超大區域產生百萬候選
            while (((x1 - x0) / step) * ((y1 - y0) / step) > 40000) step *= 1.5;
            var cand = new List<XYZ>();
            double margin = 0.6;
            for (double x = x0 + 0.8; x < x1 - 0.8 && cand.Count < maxCand; x += step)
                for (double y = y0 + 0.8; y < y1 - 0.8 && cand.Count < maxCand; y += step)
                {
                    if (inside != null)
                    {
                        if (!InLoops(x, y, inside)) continue;
                        if (!InLoops(x + opt.ProbeLenFt, y, inside)) continue;
                        if (DistToLoops(x, y, inside) < 0.8 || DistToLoops(x + opt.ProbeLenFt, y, inside) < 0.8) continue;
                    }
                    else
                    {
                        bool inAny = false;
                        foreach (var rl in outsideRegions) { if (InLoops(x, y, rl) || InLoops(x + opt.ProbeLenFt, y, rl) || DistToLoops(x, y, rl) < 1.5) { inAny = true; break; } }
                        if (inAny) continue;
                    }
                    if (!inCrop(x, y) || !inCrop(x + opt.ProbeLenFt, y)) continue;
                    bool hit = false;
                    foreach (var b in occ.Boxes)
                    {
                        if (x + opt.ProbeLenFt + margin > b[0] && x - margin < b[2] && y + margin > b[1] && y - margin < b[3]) { hit = true; break; }
                    }
                    if (hit) continue;
                    cand.Add(new XYZ(x, y, 0));
                }
            if (near != null) cand = cand.OrderBy(p => (p.X - near[0]) * (p.X - near[0]) + (p.Y - near[1]) * (p.Y - near[1])).ToList();
            else cand = cand.OrderBy(p => p.X * 7919 + p.Y).ToList();
            // 取離最近點優先、再保持彼此相距：直接取前 need 個（格距 ≥ 1 ft 已避免探針牆重疊）
            s.Points = cand.Take(need).ToList();
            if (s.Points.Count == 0) s.Note = "找不到空地（候選 0），此區無法探測";
        }

        // ================================================================ 判讀
        private sealed class Derived
        {
            public double CutLo = double.NaN, CutHi = double.NaN, CutMid = double.NaN;
            public double LowLo = double.NaN, LowHi = double.NaN, LowMid = double.NaN;
            public double HighTop = double.NaN;
            public string Confidence = "none";
            public double Resolution = double.NaN;
        }

        private static int Rank(string st) { return st == "none" ? 0 : st == "error" ? -1 : st == "cut" ? 2 : 1; }

        private static Derived Derive(List<Probe> probes, ProbeOptions opt)
        {
            var d = new Derived();
            var ps = probes.Where(p => p.Status != "error" && p.Status != "unknown").OrderBy(p => p.Z0).ToList();
            if (ps.Count == 0) return d;
            var coarse = ps.Where(p => !p.Fine).ToList();   // 粗掃探針連續堆疊，單調性只看它們；精修探針只用來縮小轉折處的區間
            var shown = ps.Where(p => p.Status != "none").ToList();
            if (shown.Count == 0) { d.Confidence = "none"; return d; }
            // 剖切面：被剖探針的 [最小 z0, 最大 z1]；最細探針決定解析度
            var cuts = ps.Where(p => p.Status == "cut").ToList();
            if (cuts.Count > 0)
            {
                double fineH = cuts.Min(p => p.Z1 - p.Z0);
                var fineCuts = cuts.Where(p => Math.Abs((p.Z1 - p.Z0) - fineH) < 1e-9).ToList();
                d.CutLo = fineCuts.Min(p => p.Z0); d.CutHi = fineCuts.Max(p => p.Z1); d.CutMid = (d.CutLo + d.CutHi) / 2;
                d.Resolution = d.CutHi - d.CutLo;
            }
            // 最低有顯示：最低的有顯示探針，其下方最近的「不顯示」探針的頂（以最細探針為準）
            var finestShown = shown.Where(p => Math.Abs((p.Z1 - p.Z0) - shown.Min(q => q.Z1 - q.Z0)) < 1e-9).OrderBy(p => p.Z0).First();
            var firstShown = finestShown;
            d.LowLo = firstShown.Z0; d.LowHi = firstShown.Z1; d.LowMid = (d.LowLo + d.LowHi) / 2;
            // 最低有顯示探針是「剛好被下緣切到」的那一個：下緣∈(其 z0, z1)。若其下方還有更低的有顯示探針（非單調），信心低
            d.HighTop = shown.Max(p => p.Z1);
            bool monotonic = true;
            // 由下往上必須是 none* → proj* → cut{1,} → none*（允許 proj 為空，或 shown 取代 proj／cut）
            int phase = 0; // 0 none, 1 shown-below-cut, 2 cut, 3 none-above
            foreach (var p in coarse)
            {
                int r = Rank(p.Status);
                if (phase == 0) { if (r == 1) phase = 1; else if (r == 2) phase = 2; }
                else if (phase == 1) { if (r == 2) phase = 2; else if (r == 0) phase = 3; }
                else if (phase == 2) { if (r == 0) phase = 3; else if (r == 1) { monotonic = false; } }
                else if (phase == 3) { if (r != 0) monotonic = false; }
            }
            double fine = opt.FineStepFt * 1.01;
            bool resolved = !double.IsNaN(d.Resolution) && d.Resolution <= fine && (d.LowHi - d.LowLo) <= fine;
            d.Confidence = !monotonic ? "low" : resolved ? "high" : cuts.Count > 0 ? "medium" : "low";
            return d;
        }

        private static double? Rd(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : Math.Round(v, 4); }
        private static double?[] Interval(double lo, double hi) { return new[] { Rd(lo), Rd(hi) }; }

        private static object SiteJson(Site s, Derived d, bool withProbes)
        {
            return new
            {
                kind = s.Kind, regionId = s.RegionId >= 0 ? (long?)s.RegionId : null, hiddenInView = s.Kind == "region" ? (bool?)s.HiddenInView : null,
                points = s.Points.Count, note = s.Note,
                derived = new
                {
                    cutIntervalFt = Interval(d.CutLo, d.CutHi), cutMidFt = Rd(d.CutMid),
                    lowestShownIntervalFt = Interval(d.LowLo, d.LowHi), highestShownTopFt = Rd(d.HighTop), confidence = d.Confidence,
                },
                probes = withProbes ? s.Probes.OrderBy(p => p.Z0).Select(p => (object)new
                {
                    z0 = Math.Round(p.Z0, 4), z1 = Math.Round(p.Z1, 4), status = p.Status, lines = p.Lines, fills = p.Fills,
                    widths = p.Widths.Count > 0 ? p.Widths.ToArray() : null, fine = p.Fine ? (bool?)true : null, error = p.Error,
                }).ToList() : null,
            };
        }
    }
}
