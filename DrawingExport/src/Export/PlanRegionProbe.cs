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
        /// <summary>探針長度（英呎）。</summary>
        public double ProbeLenFt = 0.4;
        /// <summary>候選點格距（英呎）。</summary>
        public double SpacingFt = 1.0;
        /// <summary>true＝略過精修。</summary>
        public bool CoarseOnly;
        /// <summary>只探這些 Plan Region id（空＝全部，另一定探對照組）。</summary>
        public HashSet<long> OnlyRegions;
        /// <summary>
        /// 0.7.1：探針元件種類。auto（預設）＝先用 DirectShape（類別 Generic Models，一個長方體，不經牆的接合／複合層運算，不會有「Can't make Wall」）；
        /// 放不出來或整批都不顯示就改用 wall。directshape／wall＝只用該種。
        /// </summary>
        public string ProbeKind = "auto";
        /// <summary>0.7.1：總時間上限（秒，預設 300）。超過就停止放新探針，回傳已量到的部分（timedOut=true）。</summary>
        public double MaxSeconds = 300;
        /// <summary>0.7.1：探針總數上限（含精修，預設 1000）。</summary>
        public int MaxProbes = 1000;
        /// <summary>0.7.1：每個據點（對照組／各區域）一批最多同時放幾個探針（預設 12）。每批放完量測就刪掉，再放下一批；點位只需要這麼多。</summary>
        public int BatchPerSite = 12;
        /// <summary>
        /// 0.7.14：true＝空地不足（一批放不滿）的據點，不再被「視圖內既有元件外框」擋住：放寬占用判斷選點，並在 TransactionGroup 內的一個 Transaction
        /// 用 View.HideElements 暫時隱藏與探針重疊的元件再量；整個 TransactionGroup 結束時 RollBack，文件不留任何修改（結果的 hideBlockers 記錄隱藏數與還原核對）。預設 false。
        /// </summary>
        public bool HideBlockers;
        /// <summary>
        /// 0.7.15：&gt; 0 時，區域據點的粗掃全部「不顯示」（所有高度切片 lines＝0、fills＝0）就把掃描範圍往上下各擴 WidenScanFt 英呎再量一輪（只對那些據點）。
        /// 0.7.14 實機：1350650 隱藏 33 個擋路元件後 12 點×64 個高度切片（標高−2～+14）全部不顯示——該區域的剖切面／下緣很可能落在掃描範圍外。預設 0（不擴，行為同 0.7.14）。
        /// </summary>
        public double WidenScanFt;
    }

    /// <summary>
    /// 0.7.0：用「探針」量 Plan Region 實際生效的 View Range（Revit 2024 API 讀不到區域的 PlanViewRange，見 PlanRegionReader）。
    /// 做法：TransactionGroup 內，在每個區域內的空地（以及區域外的對照組）逐高度放細小臨時元件（高度＝間距，連續堆疊），
    /// 以 2D 匯出判斷每個高度的探針是「被剖」「投影」或「不顯示」；轉折處再以細間距精修；最後 TransactionGroup.RollBack（不留任何改動）。
    /// 判讀：探針跨過剖切面→切面線；整個在剖切面以下、下緣以上→投影線；整個在下緣以下→不顯示；剖切面以上是否顯示由實測決定（見 aboveCutShown）。
    /// 能量到：剖切面高度、「最低有顯示」高度（＝下緣／視圖深度兩者中較高者生效的那個，探針無法分辨）、最高有顯示高度。
    /// 量不到：下緣與視圖深度各自的值（兩者在探針上表現相同）。
    /// 對照組（區域外）理論上應得到視圖本身的 View Range；對照不符表示探針法不可靠，結果標 controlMatch=false。
    ///
    /// 0.7.1（主線 2024-12-09 01:03 實機：放牆探針跳出模態錯誤框「Can't make Wall」，Regenerate 例外，10 分鐘後被人按 Cancel 才失敗）：
    ///  - 每個放置交易都掛 IFailuresPreprocessor（警告刪除、錯誤＝刪掉出錯元件，刪不掉才回滾該批）＋ SetClearAfterRollback／SetForcedModalHandling(false)，
    ///    不再出現模態對話框；失敗訊息彙整在回傳的 failures（description＋次數），下一次實跑即可看到「Can't make Wall」的真正原因。
    ///  - 預設探針改為 DirectShape（Generic Models 的長方體）：不經牆型別的複合層／接合運算，不會 Can't make Wall。放不出來或整批都不顯示就改用牆（ProbeKind=auto）。
    ///  - 牆探針改選單層、厚度 0.1–1 ft 且最接近 0.25 ft 的基本牆類型（原本選「最薄」，可能是厚度極小或多層的類型）。
    ///  - 分批：每批每個據點最多 BatchPerSite 個，放完量測就刪，點位需求從 66 個降到 12 個；每批前檢查時間上限（預設 300 秒）與探針總數上限，超過回傳已量到的部分。
    ///  - 判讀修正：剖切面以上的探針若被顯示（投影），序列 none→投影→剖→投影→none 也算單調，並回報 aboveCutShown，highestShownTop 才可能是 Top。
    /// 尚未實機驗證。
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
            /// <summary>0.7.13：找不到空地時的原因統計（格點數、被各條件濾掉的點數、擋住的元件前幾名）；有候選時也附，方便對照。</summary>
            public Dictionary<string, object> Reason;
            /// <summary>0.7.14：hideBlockers 時要暫時隱藏的元件 id（與本據點探針重疊者）與其標籤「類別#id」。</summary>
            public HashSet<long> HideIds = new HashSet<long>();
            public List<string> HideLabels = new List<string>();
            /// <summary>0.7.15：widenScanFt 擴大後的掃描範圍（絕對高程 ft，[lo, hi]）；沒擴＝null。</summary>
            public double[] WidenedToFt;
        }

        private sealed class Probe
        {
            public double Z0, Z1;
            public long WallId = -1;           // 探針元件 id（牆或 DirectShape）
            public int PointIndex;
            public string Status = "unknown";   // none｜proj｜cut｜shown（顯示但分不出切／投）｜error｜unknown（還沒放）
            public int Lines, Fills;
            public List<double> Widths = new List<double>();
            public string Error;
            public bool Fine;
            public string Element;             // wall｜directshape
        }

        /// <summary>放置交易的失敗處理：警告刪除；錯誤＝刪掉出錯的元件（探針本來就會刪），刪不掉再試預設解法，最後才回滾該批。</summary>
        private sealed class ProbeFailuresPreprocessor : IFailuresPreprocessor
        {
            public readonly Dictionary<string, int> Counts = new Dictionary<string, int>();        // 由 IFailuresPreprocessor 記到的
            public readonly Dictionary<string, int> EventCounts = new Dictionary<string, int>();   // 0.7.2：由 Application.FailuresProcessing 事件記到的（第二條路，preprocessor 沒被呼叫時仍看得到）
            public readonly List<string> Recent = new List<string>();                              // 最近一次放置交易的失敗訊息（供 warnings／探針 error 附上）
            public readonly List<string> SetupErrors = new List<string>();                         // 0.7.2：設定失敗處理選項時丟的例外
            public int PreprocessorCalls, EventCalls;
            public int DeletedElements, DeletedWarnings, RolledBack;

            public void ResetRecent() { Recent.Clear(); }
            public string RecentText() { return Recent.Count == 0 ? null : string.Join("；", Recent.Take(6)); }

            /// <summary>事件路徑：只記錄，不改任何處理結果。</summary>
            public void RecordFromEvent(FailuresAccessor fa)
            {
                EventCalls++;
                IList<FailureMessageAccessor> msgs;
                try { msgs = fa.GetFailureMessages(); } catch { return; }
                foreach (var m in msgs)
                {
                    FailureSeverity sev = FailureSeverity.Error; string text = "?";
                    try { sev = m.GetSeverity(); } catch { }
                    try { text = m.GetDescriptionText(); } catch { }
                    string key = sev + "｜" + text;
                    int n; EventCounts.TryGetValue(key, out n); EventCounts[key] = n + 1;
                    if (!Recent.Contains(key)) Recent.Add(key);
                }
            }

            /// <summary>byMessage 輸出：兩條路徑各 key 取較大者。</summary>
            public Dictionary<string, int> Merged()
            {
                var res = new Dictionary<string, int>(Counts);
                foreach (var kv in EventCounts) { int n; if (!res.TryGetValue(kv.Key, out n) || kv.Value > n) res[kv.Key] = kv.Value; }
                return res;
            }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
            {
                PreprocessorCalls++;
                bool rollback = false;
                IList<FailureMessageAccessor> msgs;
                try { msgs = fa.GetFailureMessages(); } catch { return FailureProcessingResult.Continue; }
                foreach (var m in msgs)
                {
                    FailureSeverity sev = FailureSeverity.Error;
                    string text = "?";
                    try { sev = m.GetSeverity(); } catch { }
                    try { text = m.GetDescriptionText(); } catch { }
                    string key = sev + "｜" + text;
                    int n; Counts.TryGetValue(key, out n); Counts[key] = n + 1;
                    if (!Recent.Contains(key)) Recent.Add(key);
                    if (sev == FailureSeverity.Warning)
                    {
                        try { fa.DeleteWarning(m); DeletedWarnings++; } catch { }
                        continue;
                    }
                    bool done = false;
                    try
                    {
                        var ids = m.GetFailingElementIds();
                        if (ids != null && ids.Count > 0)
                        {
                            var list = ids.ToList();
                            if (fa.IsElementsDeletionPermitted(list)) { fa.DeleteElements(list); DeletedElements += list.Count; done = true; }
                        }
                    }
                    catch { }
                    if (!done)
                    {
                        try { if (m.HasResolutions()) { fa.ResolveFailure(m); done = true; } } catch { }
                    }
                    if (!done) rollback = true;
                }
                if (rollback) { RolledBack++; return FailureProcessingResult.ProceedWithRollBack; }
                return FailureProcessingResult.Continue;
            }
        }

        private sealed class Ctx
        {
            public Document Doc; public View View; public Level Gen; public WallType Wt; public ProbeOptions Opt;
            public HashSet<long> AllIds = new HashSet<long>();
            public List<string> Warnings = new List<string>(), Log = new List<string>();
            public ProbeFailuresPreprocessor Pre = new ProbeFailuresPreprocessor();
            public List<string> Kinds = new List<string>(); public int KindIdx; public bool KindLocked;
            public System.Diagnostics.Stopwatch Sw;
            public bool TimedOut, ProbeLimit;
            public int Batches, Placed, PlacedFailed;
            public HashSet<string> VisEnsured = new HashSet<string>();
            public Dictionary<string, int> PlacedByKind = new Dictionary<string, int>();
            public string Kind { get { return Kinds[KindIdx]; } }
            public bool TimeOk()
            {
                if (Sw.Elapsed.TotalSeconds > Opt.MaxSeconds) { TimedOut = true; return false; }
                if (Placed >= Opt.MaxProbes) { ProbeLimit = true; return false; }
                return true;
            }
        }

        // ================================================================ 入口
        public static object Run(Document doc, View view, ProbeOptions opt)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var vp = view as ViewPlan;
            if (vp == null) throw new ArgumentException("probe_plan_regions 只支援平面視圖");
            Level gen = vp.GenLevel;
            if (gen == null) throw new InvalidOperationException("視圖沒有 GenLevel，無法放置探針");
            var warnings = new List<string>();

            var expected = ViewOverrides.ReadViewRange(doc, view);
            double zMin = opt.ZMinFt ?? (gen.Elevation - 2.0);
            double zMax = opt.ZMaxFt ?? (gen.Elevation + 14.0);
            if (zMax <= zMin + opt.StepFt) throw new ArgumentException("掃描高度範圍太小");
            if (opt.BatchPerSite < 1) opt.BatchPerSite = 1;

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
            int needPts = Math.Max(1, opt.BatchPerSite);   // 0.7.1：分批放，一批只需要 BatchPerSite 個點位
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
            // 0.7.14：hideBlockers——空地不足的據點放寬占用判斷再選點，記下與探針重疊的全部元件（TransactionGroup 內暫時隱藏，結束 RollBack）
            var hideSites = new List<object>();
            if (opt.HideBlockers)
            {
                foreach (var s in sites)
                {
                    if (s.Points.Count >= needPts) continue;
                    if (s.Kind == "region" && (s.Loops == null || s.Loops.Count == 0)) continue;
                    var t = new Site { Kind = s.Kind, RegionId = s.RegionId, HiddenInView = s.HiddenInView, Loops = s.Loops };
                    var free = new Occupancy { Union = occ.Union };   // 沒有任何占用外框
                    if (s.Kind == "region") PickPoints(t, s.Loops, null, needPts, opt, free, inCrop, null);
                    else
                    {
                        double cx2 = 0, cy2 = 0; int cn2 = 0;
                        foreach (var rr in regions) foreach (var l in rr.Loops) for (int i = 0; i + 1 < l.Length; i += 2) { cx2 += l[i]; cy2 += l[i + 1]; cn2++; }
                        if (cn2 > 0) { cx2 /= cn2; cy2 /= cn2; } else { cx2 = (occ.Union[0] + occ.Union[2]) / 2; cy2 = (occ.Union[1] + occ.Union[3]) / 2; }
                        PickPoints(t, null, regions.Select(x => x.Loops).ToList(), needPts, opt, free, inCrop, new[] { cx2, cy2 });
                    }
                    if (t.Points.Count <= s.Points.Count) continue;   // 放寬也沒有更多點（區域太小／在裁剪框外等），維持原樣
                    var hitIds = new HashSet<long>(); var hitLabels = new List<string>();
                    foreach (var pt in t.Points)
                        foreach (int bi in ProbeMath.BoxesHit(occ.Boxes, pt.X, pt.Y, opt.ProbeLenFt, 0.6))
                            if (hitIds.Add(occ.Ids[bi])) hitLabels.Add(occ.Labels[bi]);
                    var before = s.Reason;
                    s.Points = t.Points; s.HideIds = hitIds; s.HideLabels = hitLabels;
                    s.Reason = t.Reason ?? new Dictionary<string, object>();
                    s.Reason["reasonBeforeHide"] = before;
                    s.Reason["hideBlockers"] = "已放寬占用判斷選出 " + t.Points.Count + " 個點；要暫時隱藏 " + hitIds.Count + " 個與探針重疊的元件（量完隨 TransactionGroup RollBack 還原）：" + string.Join("、", hitLabels.Take(12)) + (hitLabels.Count > 12 ? "…" : "");
                    s.Note = "空地不足，已暫時隱藏 " + hitIds.Count + " 個擋路元件後量測（hideBlockers）";
                    hideSites.Add(new { kind = s.Kind, regionId = s.RegionId >= 0 ? (long?)s.RegionId : null, pointsBefore = before == null ? 0 : (int)(before["candidates"] is int ci ? ci : 0), pointsAfter = t.Points.Count, hiddenElements = hitIds.Count, owners = hitLabels.Take(30).ToArray() });
                }
            }

            int elemBefore = CountElements(doc);
            string kindOpt = (opt.ProbeKind ?? "auto").Trim().ToLowerInvariant();
            if (kindOpt != "auto" && kindOpt != "directshape" && kindOpt != "wall") throw new ArgumentException("probeKind 只能是 auto／directshape／wall");
            var c = new Ctx { Doc = doc, View = view, Gen = gen, Opt = opt, Sw = sw };
            c.Warnings = warnings;
            if (kindOpt == "auto") { c.Kinds.Add("directshape"); c.Kinds.Add("wall"); } else c.Kinds.Add(kindOpt);
            object wallTypeInfo = null;
            if (c.Kinds.Contains("wall"))
            {
                c.Wt = PickWallType(doc, out wallTypeInfo);
                if (c.Wt == null)
                {
                    if (kindOpt == "wall") throw new InvalidOperationException("找不到可用的基本牆類型");
                    c.Kinds.Remove("wall"); c.Log.Add("找不到可用的基本牆類型，只用 DirectShape");
                }
            }

            // 全部高度先建好（未放置＝unknown）；放的時候分批
            foreach (var s in sites)
            {
                s.Probes.Clear();
                if (s.Points.Count == 0) continue;
                for (double z = zMin; z < zMax - Eps; z += opt.StepFt) s.Probes.Add(new Probe { Z0 = z, Z1 = z + opt.StepFt });
                if (s.Points.Count < needPts && s.Note == null) s.Note = "空地不足：一批只能放 " + s.Points.Count + " 個（較慢但仍量得到）";
            }

            bool rolledBack = false;
            HideInfo hideInfo = null;
            // 0.7.2：0.7.1 實機的牆探針有 176 支建立失敗（放置交易 RolledBack），但 failures.byMessage 是空的＝preprocessor 沒有被呼叫（或沒讀到訊息）。
            // 兩條補救：①SetFailureHandlingOptions 改在 Transaction.Start 之前設定（官方範例的順序），例外記進 failures.setupErrors；
            // ②訂閱 Application.FailuresProcessing 事件，只記錄訊息（不改處理結果），所以即使 preprocessor 沒被呼叫也能看到「Can't make Wall」的真正說法。
            EventHandler<Autodesk.Revit.DB.Events.FailuresProcessingEventArgs> failHandler = (sender, ea) =>
            {
                try { c.Pre.RecordFromEvent(ea.GetFailuresAccessor()); } catch { }
            };
            bool subscribed = false;
            try { doc.Application.FailuresProcessing += failHandler; subscribed = true; }
            catch (Exception ex) { warnings.Add("訂閱 FailuresProcessing 失敗：" + ex.GetType().Name + " " + ex.Message); }
            try
            {
            using (var tg = new TransactionGroup(doc, "RevitDrawingExport 探針"))
            {
                tg.Start();
                try
                {
                    // ---- 0.7.14 hideBlockers：暫時隱藏擋路元件（TransactionGroup RollBack 時一併還原）----
                    if (opt.HideBlockers) hideInfo = HideBlockerElements(c, sites);

                    // ---- 粗掃 ----
                    MeasureInBatches(c, sites);

                    // ---- 0.7.15 widenScanFt：粗掃全部不顯示的區域據點，掃描範圍往上下擴再量 ----
                    if (opt.WidenScanFt > 0 && c.TimeOk()) WidenUnmeasured(c, sites, zMin, zMax);

                    // ---- 精修 ----
                    if (!opt.CoarseOnly && c.TimeOk())
                    {
                        var fineSites = new List<Site>();
                        foreach (var s in sites)
                        {
                            var fine = new List<Probe>();
                            var coarse = s.Probes.Where(p => p.Status != "error" && p.Status != "unknown").OrderBy(p => p.Z0).ToList();
                            for (int i = 0; i + 1 < coarse.Count; i++)
                            {
                                if (Rank(coarse[i].Status) == Rank(coarse[i + 1].Status)) continue;
                                double lo = coarse[i].Z0, hi = coarse[i + 1].Z1;
                                for (double z = lo; z < hi - Eps; z += opt.FineStepFt) fine.Add(new Probe { Z0 = z, Z1 = z + opt.FineStepFt, Fine = true });
                            }
                            fineSites.Add(new Site { Kind = s.Kind, RegionId = s.RegionId, HiddenInView = s.HiddenInView, Points = s.Points, Probes = fine, Note = s.Note });
                        }
                        MeasureInBatches(c, fineSites);
                        for (int i = 0; i < sites.Count; i++) sites[i].Probes.AddRange(fineSites[i].Probes);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add("探針流程例外：" + ex.GetType().Name + " " + ex.Message);
                    Log.Error("探針流程例外", ex);
                    // 不再往外丟：已量到的部分照樣判讀回傳（RollBack 在 finally）
                }
                finally
                {
                    // 0.7.3：RollBack 丟例外時重試一次（0.7.2 審查建議）；兩次都失敗＝探針元件可能留在文件裡，下面 ok=false 並回報
                    for (int attempt = 1; attempt <= 2 && !rolledBack; attempt++)
                    {
                        try { tg.RollBack(); rolledBack = true; if (attempt > 1) warnings.Add("RollBack 第 " + attempt + " 次才成功"); }
                        catch (Exception ex)
                        {
                            Log.Error("探針 RollBack 失敗（第 " + attempt + " 次）", ex);
                            warnings.Add("RollBack 失敗（第 " + attempt + " 次）：" + ex.Message);
                            if (attempt == 1) { try { System.Threading.Thread.Sleep(200); } catch { } }
                        }
                    }
                }
            }
            }
            finally
            {
                if (subscribed) { try { doc.Application.FailuresProcessing -= failHandler; } catch { } }
            }
            int elemAfter = CountElements(doc);
            if (hideInfo != null) CheckHideRestored(c, hideInfo);
            if (c.TimedOut) warnings.Add("超過時間上限 " + opt.MaxSeconds + " 秒，只量到部分（見 unmeasuredProbes）");
            if (c.ProbeLimit) warnings.Add("達到探針總數上限 " + opt.MaxProbes + "，只量到部分（見 unmeasuredProbes）");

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
                else DiagnoseNoShow(s, opt);
                siteOut.Add(SiteJson(s, d, true));
            }
            double ctrlCut = control != null ? control.CutMid : double.NaN;
            // 0.7.2：對照組的剖切面區間必須含視圖的剖切面（容差 0.02 ft）；DirectShape 沒有 cut 狀態時區間由「最高有顯示探針」推得（見 Derive）
            bool controlMatch = control != null && ProbeMath.ControlMatch(expCut, control.CutLo, control.CutHi);
            double lowestExpected = double.IsNaN(expBottom) ? expDepth : double.IsNaN(expDepth) ? expBottom : Math.Max(expBottom, expDepth);
            foreach (var s in sites)
            {
                if (s.Kind != "region") continue;
                var d = Derive(s.Probes, opt);
                results[s.RegionId] = new
                {
                    cutAbsFt = Rd(d.CutMid), cutIntervalFt = Interval(d.CutLo, d.CutHi),
                    lowestShownAbsFt = Rd(d.LowMid), lowestShownIntervalFt = Interval(d.LowLo, d.LowHi),
                    highestShownTopFt = Rd(d.HighTop), aboveCutShown = d.AboveCutShown,
                    // 0.7.2：直接可用的區間（絕對高程，英呎）與最佳猜測
                    cutFt = Interval(d.CutLo, d.CutHi), bottomFt = Interval(d.BotLo, d.BotHi), bestGuess = BestGuess(d), cutFromShown = d.CutFromShown,
                    confidence = d.Confidence, resolutionFt = Rd(d.Resolution),
                    cutDeltaFromControlFt = (control != null && !double.IsNaN(d.CutMid) && !double.IsNaN(ctrlCut)) ? Rd(d.CutMid - ctrlCut) : (double?)null,
                    lowestDeltaFromControlFt = (control != null && !double.IsNaN(d.LowMid) && !double.IsNaN(control.LowMid)) ? Rd(d.LowMid - control.LowMid) : (double?)null,
                    differsFromControl = (control != null && !double.IsNaN(d.CutMid) && !double.IsNaN(ctrlCut) && Math.Abs(d.CutMid - ctrlCut) > 0.03)
                                         || (control != null && !double.IsNaN(d.LowMid) && !double.IsNaN(control.LowMid) && Math.Abs(d.LowMid - control.LowMid) > 0.03),
                    controlMatch,
                    note = s.Note, reason = s.Reason,
                    method = "probe-" + (c.Kinds.Count > 0 ? string.Join("+", c.PlacedByKind.Keys.DefaultIfEmpty(c.Kinds[0])) : "?"),
                    cannotMeasure = "下緣與視圖深度各自的值（探針對兩者表現相同）；只量得到剖切面與最低有顯示高度。剖切面以上有顯示時（aboveCutShown=true）highestShownTopFt 才是 Top 的上界",
                };
            }
            int unmeasured = sites.Sum(s => s.Probes.Count(p => p.Status == "unknown"));
            sw.Stop();
            // 0.7.3：模型元件數有變、或 RollBack 沒成功＝探針可能殘留在使用者文件中，不能回報 ok
            bool docUnchanged = elemBefore == elemAfter;
            bool probeOk = docUnchanged && rolledBack;
            string probeError = probeOk ? null
                : (!rolledBack ? "探針 RollBack 失敗（已重試一次），文件可能殘留探針元件，請關閉不存檔或手動復原；" : "")
                  + (!docUnchanged ? "模型元件數改變（before=" + elemBefore + "，after=" + elemAfter + "），探針可能殘留；" : "");
            if (probeError != null) warnings.Add(probeError);
            return new
            {
                ok = probeOk,
                error = probeError,
                view = new { id = view.Id.Value, name = view.Name, genLevel = gen.Name, genLevelElevFt = gen.Elevation },
                scanFt = new { min = zMin, max = zMax, stepFt = opt.StepFt, fineStepFt = opt.CoarseOnly ? (double?)null : opt.FineStepFt },
                expectedViewRangeFt = new { top = Rd(expTop), cut = Rd(expCut), bottom = Rd(expBottom), viewDepth = Rd(expDepth), lowestExpected = Rd(lowestExpected) },
                control = control == null ? null : new
                {
                    cutAbsFt = Rd(control.CutMid), cutIntervalFt = Interval(control.CutLo, control.CutHi),
                    lowestShownAbsFt = Rd(control.LowMid), lowestShownIntervalFt = Interval(control.LowLo, control.LowHi),
                    highestShownTopFt = Rd(control.HighTop), aboveCutShown = control.AboveCutShown,
                    cutFt = Interval(control.CutLo, control.CutHi), bottomFt = Interval(control.BotLo, control.BotHi), bestGuess = BestGuess(control), cutFromShown = control.CutFromShown,
                    cutMatchesViewRange = controlMatch,
                    lowestMatchesViewRange = !double.IsNaN(lowestExpected) && !double.IsNaN(control.LowMid) && Math.Abs(control.LowMid - lowestExpected) <= 0.03,
                    confidence = control.Confidence,
                },
                controlMatch,
                regions = results,
                apiTrial,
                sites = siteOut,
                modelElementCount = new { before = elemBefore, after = elemAfter, unchanged = elemBefore == elemAfter },
                hideBlockers = !opt.HideBlockers ? null : (object)new
                {
                    enabled = true,
                    sitesRelaxed = hideSites,
                    requestedElements = hideInfo == null ? 0 : hideInfo.Requested, hiddenElements = hideInfo == null ? 0 : hideInfo.Hidden,
                    alreadyHidden = hideInfo == null ? 0 : hideInfo.AlreadyHidden, cannotBeHidden = hideInfo == null ? 0 : hideInfo.CannotHide, hideFailed = hideInfo == null ? 0 : hideInfo.Failed,
                    restoredAfterRollback = hideInfo == null ? (bool?)null : hideInfo.RestoredChecked ? (bool?)(hideInfo.StillHidden == 0) : null,
                    stillHiddenAfterRollback = hideInfo == null ? (int?)null : hideInfo.StillHidden,
                    note = "暫時隱藏在 TransactionGroup 內，結束時隨 RollBack 還原；restoredAfterRollback＝RollBack 後逐一核對 Element.IsHidden(view) 皆回到隱藏前狀態",
                },
                rolledBack,
                probesCreated = c.AllIds.Count,
                options = new { hideBlockers = opt.HideBlockers },
                probeKind = new { requested = kindOpt, placedByKind = c.PlacedByKind, finalKind = c.Kinds.Count > 0 ? c.Kind : null, wallType = wallTypeInfo },
                batches = c.Batches,
                timedOut = c.TimedOut, probeLimitReached = c.ProbeLimit, unmeasuredProbes = unmeasured, maxSeconds = opt.MaxSeconds, maxProbes = opt.MaxProbes,
                failures = new
                {
                    byMessage = c.Pre.Merged().OrderByDescending(kv => kv.Value).Take(20).ToDictionary(kv => kv.Key, kv => kv.Value),
                    // 0.7.2：兩條收集路徑各自的呼叫次數與失敗處理選項的設定例外（byMessage 空、呼叫次數 0 ＝ preprocessor／事件都沒被呼叫）
                    preprocessorCalls = c.Pre.PreprocessorCalls, eventCalls = c.Pre.EventCalls, setupErrors = c.Pre.SetupErrors,
                    deletedElements = c.Pre.DeletedElements, deletedWarnings = c.Pre.DeletedWarnings, transactionsRolledBack = c.Pre.RolledBack,
                    probesLostToFailures = c.PlacedFailed,
                },
                log = c.Log, warnings,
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
        /// <summary>把各據點「還沒放」的探針分批放、量、刪。每批前檢查時間／數量上限；整批放不出來或整批都不顯示時，auto 模式改用下一種探針元件重做該批。</summary>
        private static void MeasureInBatches(Ctx c, List<Site> sites)
        {
            var queues = new Dictionary<Site, Queue<Probe>>();
            foreach (var s in sites) queues[s] = new Queue<Probe>(s.Probes.Where(p => p.Status == "unknown").OrderBy(p => p.Z0));
            int cap = c.Opt.BatchPerSite;
            while (queues.Values.Any(q => q.Count > 0))
            {
                if (!c.TimeOk()) return;
                var bs = new List<Site>();
                foreach (var s in sites)
                {
                    var q = queues[s];
                    if (q.Count == 0 || s.Points.Count == 0) continue;
                    int n = Math.Min(Math.Min(cap, s.Points.Count), q.Count);
                    // 探針總數上限：不要一批就超過太多
                    n = Math.Min(n, Math.Max(1, c.Opt.MaxProbes - c.Placed));
                    var slice = new List<Probe>();
                    for (int k = 0; k < n; k++) { var p = q.Dequeue(); p.PointIndex = k; slice.Add(p); }
                    bs.Add(new Site { Kind = s.Kind, RegionId = s.RegionId, Points = s.Points, Probes = slice });
                }
                if (bs.Count == 0) return;   // 剩下的據點沒有點位
                double t0 = c.Sw.Elapsed.TotalSeconds;
                RunBatch(c, bs);
                DeleteProbes(c, bs);
                double sec = c.Sw.Elapsed.TotalSeconds - t0;
                if (sec > 40 && cap > 2) { cap = Math.Max(2, cap / 2); c.Log.Add("一批耗時 " + sec.ToString("0.#", CultureInfo.InvariantCulture) + " 秒，每據點每批縮為 " + cap); }
                if (c.ProbeLimit) return;
            }
        }

        private static void RunBatch(Ctx c, List<Site> bs)
        {
            int startIdx = c.KindIdx;
            bool tentative = false;   // 因「整批不顯示」而暫時換了元件種類（不顯示也可能是合理的，例如探針都在地板底下），換了也沒用就退回原種類
            while (true)
            {
                c.Batches++;
                int created = PlaceAndMeasure(c, bs);
                int shown = bs.Sum(s => s.Probes.Count(p => p.Status == "cut" || p.Status == "proj" || p.Status == "shown"));
                bool noCreate = created == 0, noShow = created > 0 && shown == 0;
                bool canSwitch = !c.KindLocked && c.KindIdx + 1 < c.Kinds.Count;
                if (!tentative && canSwitch && (noCreate || noShow))
                {
                    c.Log.Add("探針元件 " + c.Kind + " 這一批 " + (noCreate ? "放不出來" : "全部不顯示") + "，改用 " + c.Kinds[c.KindIdx + 1] + (noShow ? "（暫時，沒改善會退回）" : ""));
                    ResetBatch(c, bs);
                    c.KindIdx++;
                    tentative = noShow;
                    continue;
                }
                if (tentative && (noCreate || noShow))
                {
                    c.Log.Add("改用 " + c.Kind + " 也沒有改善，退回 " + c.Kinds[startIdx]);
                    ResetBatch(c, bs);
                    c.KindIdx = startIdx; c.KindLocked = true; tentative = false;
                    continue;
                }
                if (!noCreate && !noShow) c.KindLocked = true;
                return;
            }
        }

        private static void ResetBatch(Ctx c, List<Site> bs)
        {
            DeleteProbes(c, bs);
            foreach (var s in bs) foreach (var p in s.Probes) { p.Status = "unknown"; p.Error = null; p.WallId = -1; p.Lines = 0; p.Fills = 0; p.Widths.Clear(); p.Element = null; }
        }

        private static void EnsureVisible(Ctx c, string kind)
        {
            if (!c.VisEnsured.Add(kind)) return;
            var bic = kind == "wall" ? BuiltInCategory.OST_Walls : BuiltInCategory.OST_GenericModel;
            using (var t = new Transaction(c.Doc, "RevitDrawingExport 探針：類別可見"))
            {
                StartWithFh(t, c.Pre);
                try
                {
                    var cat = Category.GetCategory(c.Doc, bic);
                    if (cat != null && c.View.GetCategoryHidden(cat.Id)) { c.View.SetCategoryHidden(cat.Id, false); c.Log.Add(cat.Name + " 類別在此視圖被隱藏，已臨時打開（TransactionGroup 結束會復原）"); }
                }
                catch (Exception ex) { c.Warnings.Add("檢查 " + kind + " 類別可見性失敗：" + ex.Message); }
                try { t.Commit(); } catch (Exception ex) { c.Warnings.Add("類別可見性交易失敗：" + ex.Message); try { if (t.HasStarted()) t.RollBack(); } catch { } }
            }
        }

        /// <summary>設定交易的失敗處理選項；回傳是否成功。例外記進 pre.SetupErrors（failures.setupErrors），不再只寫 log。</summary>
        private static bool TrySetFh(Transaction t, ProbeFailuresPreprocessor pre, string when)
        {
            try
            {
                var fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(pre);
                fho.SetClearAfterRollback(true);
                fho.SetForcedModalHandling(false);
                t.SetFailureHandlingOptions(fho);
                return true;
            }
            catch (Exception ex)
            {
                string msg = when + "：" + ex.GetType().Name + " " + ex.Message;
                if (pre.SetupErrors.Count < 6 && !pre.SetupErrors.Contains(msg)) pre.SetupErrors.Add(msg);
                Log.Error("設定失敗處理選項失敗（" + when + "）", ex);
                return false;
            }
        }

        /// <summary>0.7.2：先設選項再 Start（官方範例的順序）；先設失敗時 Start 之後補設一次。</summary>
        private static void StartWithFh(Transaction t, ProbeFailuresPreprocessor pre)
        {
            bool ok = TrySetFh(t, pre, "Start 之前");
            t.Start();
            if (!ok) TrySetFh(t, pre, "Start 之後");
        }

        private static ElementId CreateProbe(Ctx c, string kind, XYZ pt, double z0, double z1)
        {
            if (kind == "wall")
            {
                var a = new XYZ(pt.X, pt.Y, c.Gen.Elevation);
                var b = new XYZ(pt.X + c.Opt.ProbeLenFt, pt.Y, c.Gen.Elevation);
                var w = Wall.Create(c.Doc, Line.CreateBound(a, b), c.Wt.Id, c.Gen.Id, z1 - z0, z0 - c.Gen.Elevation, false, false);
                return w.Id;
            }
            // DirectShape：Generic Models 的長方體（長 ProbeLenFt、深 0.2 ft、高 z1−z0，底面在 z0）
            double L = c.Opt.ProbeLenFt, W = 0.2;
            var p0 = new XYZ(pt.X, pt.Y, z0); var p1 = new XYZ(pt.X + L, pt.Y, z0); var p2 = new XYZ(pt.X + L, pt.Y + W, z0); var p3 = new XYZ(pt.X, pt.Y + W, z0);
            var loop = new CurveLoop();
            loop.Append(Line.CreateBound(p0, p1)); loop.Append(Line.CreateBound(p1, p2)); loop.Append(Line.CreateBound(p2, p3)); loop.Append(Line.CreateBound(p3, p0));
            Solid solid = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, z1 - z0);
            var ds = DirectShape.CreateElement(c.Doc, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.SetShape(new List<GeometryObject> { solid });
            return ds.Id;
        }

        /// <summary>放一批探針、匯出視圖、判讀每個探針的狀態。回傳成功放置（元件在提交後還存在）的探針數。</summary>
        private static int PlaceAndMeasure(Ctx c, List<Site> sites)
        {
            var doc = c.Doc; string kind = c.Kind;
            EnsureVisible(c, kind);
            c.Pre.ResetRecent();
            using (var t = new Transaction(doc, "RevitDrawingExport 探針：放置"))
            {
                StartWithFh(t, c.Pre);
                foreach (var s in sites)
                    foreach (var p in s.Probes)
                    {
                        try
                        {
                            if (p.PointIndex >= s.Points.Count) { p.Status = "error"; p.Error = "沒有可用點位"; continue; }
                            var id = CreateProbe(c, kind, s.Points[p.PointIndex], p.Z0, p.Z1);
                            p.WallId = id.Value; p.Element = kind; c.AllIds.Add(p.WallId);
                        }
                        catch (Exception ex)
                        {
                            p.Status = "error"; p.Error = ex.GetType().Name + ": " + ex.Message;
                            if (c.Warnings.Count < 30) c.Warnings.Add("探針（" + kind + "）建立失敗 z=" + p.Z0.ToString("0.####", CultureInfo.InvariantCulture) + "：" + ex.Message);
                        }
                    }
                TransactionStatus st = TransactionStatus.Error;
                try { st = t.Commit(); }   // Commit 會重生並走失敗處理（preprocessor），不再另呼叫 Regenerate
                catch (Exception ex)
                {
                    c.Warnings.Add("放置交易 Commit 例外：" + ex.GetType().Name + " " + ex.Message);
                    try { if (t.HasStarted()) t.RollBack(); } catch { }
                }
                if (st != TransactionStatus.Committed)
                {
                    string why = c.Pre.RecentText();
                    string failTxt = "放置交易未提交（" + st + "）" + (why != null ? "：" + why : "（沒有收到任何失敗訊息）");
                    foreach (var s in sites) foreach (var p in s.Probes)
                        if (p.WallId > 0) { p.Status = "error"; p.Error = failTxt; p.WallId = -1; c.PlacedFailed++; }
                    if (c.Warnings.Count < 30) c.Warnings.Add(failTxt + "；這一批的探針全部作廢（完整訊息見 failures.byMessage）");
                }
            }
            // 失敗處理可能刪掉出錯的元件：確認每個探針元件還在
            int alive = 0;
            foreach (var s in sites)
                foreach (var p in s.Probes)
                {
                    if (p.WallId <= 0) continue;
                    bool exists = false;
                    try { exists = doc.GetElement(new ElementId(p.WallId)) != null; } catch { }
                    if (!exists) { p.Status = "error"; p.Error = "元件被失敗處理刪除"; p.WallId = -1; c.PlacedFailed++; }
                    else alive++;
                }
            c.Placed += alive;
            if (alive > 0) { int n; c.PlacedByKind.TryGetValue(kind, out n); c.PlacedByKind[kind] = n + alive; }
            if (alive == 0) return 0;

            var eo = new ExportOptionsEx { IncludeAnnotations = false, IncludePatternLines = false };
            var data = ViewExporter.ExportData(doc, c.View, eo);
            var elemIdx = new Dictionary<long, int>();
            for (int i = 0; i < data.Elements.Count; i++) elemIdx[data.Elements[i].Id] = i;
            var linesBy = new Dictionary<int, List<LineRec>>();
            foreach (var l in data.Lines) { List<LineRec> ll; if (!linesBy.TryGetValue(l.Elem, out ll)) linesBy[l.Elem] = ll = new List<LineRec>(); ll.Add(l); }
            var fillsBy = new Dictionary<int, int>();
            foreach (var f in data.Fills) { int cnt; fillsBy.TryGetValue(f.Elem, out cnt); fillsBy[f.Elem] = cnt + 1; }

            // 本批探針線寬（用來分切／投：同一類別的切面線寬 > 投影線寬）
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
                    // 證據優先序：LineClassifier 的 cls（同類別線寬排名）→ 本批探針的線寬（兩種以上時最大者＝切面線）→ 有填充（切面才有 poche；投影面的表面填充可能誤判，所以最後才看）
                    bool clsCut = ll != null && ll.Any(l => l.Cls == "cut"), clsProj = ll != null && ll.Any(l => l.Cls == "projection");
                    if (clsCut || clsProj) p.Status = clsCut ? "cut" : "proj";
                    else if (twoWidths && p.Widths.Count > 0) p.Status = p.Widths.Any(w => Math.Abs(w - wMax) < 1e-9) ? "cut" : "proj";
                    else p.Status = fills > 0 ? "cut" : "shown";
                }
            return alive;
        }

        private static void DeleteProbes(Ctx c, List<Site> sites)
        {
            var ids = new List<ElementId>();
            foreach (var s in sites) foreach (var p in s.Probes) if (p.WallId > 0) { ids.Add(new ElementId(p.WallId)); p.WallId = -1; }
            if (ids.Count == 0) return;
            using (var t = new Transaction(c.Doc, "RevitDrawingExport 探針：刪除"))
            {
                StartWithFh(t, c.Pre);
                try { c.Doc.Delete(ids); } catch (Exception ex) { Log.Error("刪除探針失敗", ex); if (c.Warnings.Count < 30) c.Warnings.Add("刪除探針失敗：" + ex.Message); }
                try { t.Commit(); } catch (Exception ex) { Log.Error("刪除探針交易失敗", ex); try { if (t.HasStarted()) t.RollBack(); } catch { } }
            }
        }

        private static int CountElements(Document doc)
        {
            return new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        }

        /// <summary>
        /// 牆探針的牆類型：基本牆、單層（沒有複合層／掃掠／凹槽的運算）、厚度 0.1–1 ft 中最接近 0.25 ft 者；找不到才退回最薄的基本牆。
        /// （0.7.0 選「最薄」，在 Snowdon 範例專案上放牆時出現 Can't make Wall，原因未確認；可能是厚度極小或多層類型，這次改選單層中等厚度並把失敗訊息記下來。）
        /// </summary>
        private static WallType PickWallType(Document doc, out object info)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>()
                .Where(w => { try { return w.Kind == WallKind.Basic; } catch { return false; } }).ToList();
            Func<WallType, int> layers = w => { try { var cs = w.GetCompoundStructure(); return cs == null ? 1 : cs.LayerCount; } catch { return 99; } };
            Func<WallType, double> width = w => { try { return w.Width; } catch { return 99.0; } };
            var good = all.Where(w => width(w) >= 0.1 && width(w) <= 1.0).ToList();
            WallType pick = good.Where(w => layers(w) == 1).OrderBy(w => Math.Abs(width(w) - 0.25)).FirstOrDefault()
                         ?? good.OrderBy(w => layers(w)).ThenBy(w => Math.Abs(width(w) - 0.25)).FirstOrDefault()
                         ?? all.OrderBy(w => width(w)).FirstOrDefault();
            info = pick == null ? null : new { id = pick.Id.Value, name = pick.Name, widthFt = Math.Round(width(pick), 4), layers = layers(pick), basicWallTypes = all.Count };
            return pick;
        }

        // ================================================================ 0.7.14 hideBlockers
        private sealed class HideInfo
        {
            public int Requested, Hidden, AlreadyHidden, CannotHide, Failed, StillHidden;
            public bool RestoredChecked;
            public List<long> HiddenIds = new List<long>();
        }

        /// <summary>在 TransactionGroup 內的一個 Transaction 暫時隱藏各據點的擋路元件（View.HideElements；已隱藏或無法隱藏者略過）。</summary>
        private static HideInfo HideBlockerElements(Ctx c, List<Site> sites)
        {
            var info = new HideInfo();
            var ids = new HashSet<long>();
            foreach (var s in sites) foreach (var id in s.HideIds) ids.Add(id);
            info.Requested = ids.Count;
            if (ids.Count == 0) { c.Log.Add("hideBlockers：沒有需要隱藏的元件"); return info; }
            var toHide = new List<ElementId>();
            foreach (var id in ids)
            {
                try
                {
                    var e = c.Doc.GetElement(new ElementId(id));
                    if (e == null) { info.Failed++; continue; }
                    if (e.IsHidden(c.View)) { info.AlreadyHidden++; continue; }
                    if (!e.CanBeHidden(c.View)) { info.CannotHide++; continue; }
                    toHide.Add(e.Id);
                }
                catch { info.Failed++; }
            }
            if (toHide.Count == 0) return info;
            using (var t = new Transaction(c.Doc, "RevitDrawingExport 探針：暫時隱藏擋路元件"))
            {
                StartWithFh(t, c.Pre);
                try { c.View.HideElements(toHide); info.Hidden = toHide.Count; info.HiddenIds.AddRange(toHide.Select(x => x.Value)); }
                catch (Exception ex)
                {
                    c.Warnings.Add("HideElements 整批失敗，改逐一隱藏：" + ex.GetType().Name + " " + ex.Message);
                    foreach (var eid in toHide)
                        try { c.View.HideElements(new List<ElementId> { eid }); info.Hidden++; info.HiddenIds.Add(eid.Value); } catch { info.Failed++; }
                }
                try { t.Commit(); }
                catch (Exception ex) { c.Warnings.Add("隱藏擋路元件交易失敗：" + ex.Message); info.Failed += info.Hidden; info.Hidden = 0; info.HiddenIds.Clear(); try { if (t.HasStarted()) t.RollBack(); } catch { } }
            }
            c.Log.Add("hideBlockers：暫時隱藏 " + info.Hidden + " 個元件（要求 " + info.Requested + "，已隱藏 " + info.AlreadyHidden + "，無法隱藏 " + info.CannotHide + "，失敗 " + info.Failed + "）；TransactionGroup RollBack 會還原");
            return info;
        }

        /// <summary>RollBack 之後核對：先前被我們隱藏的元件都不再隱藏（還原成功）；仍隱藏的數量記進 StillHidden 並寫 warning。</summary>
        private static void CheckHideRestored(Ctx c, HideInfo info)
        {
            info.RestoredChecked = true;
            foreach (var id in info.HiddenIds)
            {
                try { var e = c.Doc.GetElement(new ElementId(id)); if (e != null && e.IsHidden(c.View)) info.StillHidden++; }
                catch { }
            }
            if (info.StillHidden > 0) c.Warnings.Add("RollBack 後仍有 " + info.StillHidden + " 個元件在視圖 " + c.View.Id.Value + " 被隱藏，請手動「重設暫時隱藏／還原」或關閉不存檔");
        }

        // ================================================================ 候選點
        private sealed class Occupancy
        {
            public List<double[]> Boxes = new List<double[]>();   // minx, miny, maxx, maxy
            public List<long> Ids = new List<long>();            // 0.7.14：與 Boxes 一一對應的元件 id（hideBlockers 用）
            public List<string> Labels = new List<string>();      // 0.7.13：與 Boxes 一一對應的「類別#元件id」（找不到空地時用來說明是誰擋住）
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
                        o.Labels.Add(cat.Name + "#" + e.Id.Value);
                        o.Ids.Add(e.Id.Value);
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

        /// <summary>region 點：在 inside 迴圈內（偶奇）、離邊界 ≥ 0.8 ft、探針外框不碰既有元件、在裁剪框內。對照組：不在任何 outsideRegions 內，取離 near 最近者。</summary>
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
            // 0.7.13：原因統計（L2 的兩個區域 1350650、1607271 在 0.7.12 以前只回「找不到空地（候選 0）」，看不出是區域太小、在裁剪框外、還是被元件占滿）
            int gridPts = 0, rejNotInRegion = 0, rejNearEdge = 0, rejOutsideCrop = 0, rejOccupied = 0, rejInOtherRegion = 0;
            var blockers = new Dictionary<string, int>();
            for (double x = x0 + 0.8; x < x1 - 0.8 && cand.Count < maxCand; x += step)
                for (double y = y0 + 0.8; y < y1 - 0.8 && cand.Count < maxCand; y += step)
                {
                    gridPts++;
                    if (inside != null)
                    {
                        if (!InLoops(x, y, inside)) { rejNotInRegion++; continue; }
                        if (!InLoops(x + opt.ProbeLenFt, y, inside)) { rejNotInRegion++; continue; }
                        if (DistToLoops(x, y, inside) < 0.8 || DistToLoops(x + opt.ProbeLenFt, y, inside) < 0.8) { rejNearEdge++; continue; }
                    }
                    else
                    {
                        bool inAny = false;
                        foreach (var rl in outsideRegions) { if (InLoops(x, y, rl) || InLoops(x + opt.ProbeLenFt, y, rl) || DistToLoops(x, y, rl) < 1.5) { inAny = true; break; } }
                        if (inAny) { rejInOtherRegion++; continue; }
                    }
                    if (!inCrop(x, y) || !inCrop(x + opt.ProbeLenFt, y)) { rejOutsideCrop++; continue; }
                    bool hit = false;
                    for (int bi = 0; bi < occ.Boxes.Count; bi++)
                    {
                        var b = occ.Boxes[bi];
                        if (ProbeMath.ProbeHitsBox(x, y, opt.ProbeLenFt, margin, b))
                        {
                            hit = true;
                            string lb = bi < occ.Labels.Count ? occ.Labels[bi] : "?"; int bc; blockers.TryGetValue(lb, out bc); blockers[lb] = bc + 1;
                            break;
                        }
                    }
                    if (hit) { rejOccupied++; continue; }
                    cand.Add(new XYZ(x, y, 0));
                }
            {
                var rs = new Dictionary<string, object>
                {
                    ["searchBoxFt"] = new[] { Math.Round(x0, 3), Math.Round(y0, 3), Math.Round(x1, 3), Math.Round(y1, 3) },
                    ["searchSizeFt"] = new[] { Math.Round(x1 - x0, 3), Math.Round(y1 - y0, 3) },
                    ["stepFt"] = Math.Round(step, 3), ["gridPoints"] = gridPts,
                    ["rejectedNotInRegion"] = rejNotInRegion, ["rejectedNearBoundary(<0.8ft)"] = rejNearEdge, ["rejectedInOtherRegion"] = rejInOtherRegion,
                    ["rejectedOutsideCropBox"] = rejOutsideCrop, ["rejectedByExistingElement"] = rejOccupied, ["candidates"] = cand.Count,
                    // 0.7.14：改名。這是「格點被判定占用時，依序比對外框的第一個命中元件」的歸屬次數（找到第一個命中就停止，其他同時重疊的元件不計），
                    // 不是「擋住最多格點的元件」；要全部重疊者看 hideBlockers。
                    ["firstHitOwners"] = blockers.OrderByDescending(kv => kv.Value).Take(5).ToDictionary(kv => kv.Key, kv => kv.Value),
                    // 0.7.15：舊欄位 topBlockers／topBlockers_deprecated 已移除（0.7.14 改名時預告）
                    ["occupancyBoxes"] = occ.Boxes.Count,
                };
                s.Reason = rs;
            }
            if (near != null) cand = cand.OrderBy(p => (p.X - near[0]) * (p.X - near[0]) + (p.Y - near[1]) * (p.Y - near[1])).ToList();
            else cand = cand.OrderBy(p => p.X * 7919 + p.Y).ToList();
            // 取離最近點優先、再保持彼此相距：直接取前 need 個（格距 ≥ 1 ft 已避免探針重疊）
            s.Points = cand.Take(need).ToList();
            if (s.Points.Count == 0)
            {
                // 0.7.13：依最大宗的拒絕原因寫出人話
                var cause = new List<KeyValuePair<string, int>>
                {
                    new KeyValuePair<string, int>("區域太小（外框 " + Math.Round(x1 - x0, 1) + "×" + Math.Round(y1 - y0, 1) + " ft，邊界內縮 0.8 ft 後沒有格點）", gridPts == 0 ? 1 : 0),
                    new KeyValuePair<string, int>("格點不在區域邊界內（形狀不規則）", rejNotInRegion),
                    new KeyValuePair<string, int>("離邊界不足 0.8 ft", rejNearEdge),
                    new KeyValuePair<string, int>("在其他區域內／離其他區域 < 1.5 ft", rejInOtherRegion),
                    new KeyValuePair<string, int>("在視圖裁剪框外", rejOutsideCrop),
                    new KeyValuePair<string, int>("被視圖內既有元件的外框占住" + (blockers.Count > 0 ? "（第一個命中最多：" + blockers.OrderByDescending(kv => kv.Value).First().Key + "）" : ""), rejOccupied),
                };
                var top = cause.OrderByDescending(kv => kv.Value).First();
                s.Note = "找不到空地（候選 0；格點 " + gridPts + "）。主因：" + top.Key + (top.Value > 1 ? "，共 " + top.Value + " 點" : "") + "。詳見 reason";
                if (s.Reason != null) s.Reason["mainCause"] = top.Key;
            }
        }

        // ================================================================ 判讀
        private sealed class Derived
        {
            public double CutLo = double.NaN, CutHi = double.NaN, CutMid = double.NaN;
            public double LowLo = double.NaN, LowHi = double.NaN, LowMid = double.NaN;
            public double HighTop = double.NaN;
            public double BotLo = double.NaN, BotHi = double.NaN;   // 0.7.2：下緣區間＝(最後一個「不顯示」探針的頂, 最低「顯示」探針的頂]
            public bool CutFromShown;                              // 0.7.2：沒有 cut 狀態探針時，剖切面改由「最高有顯示探針」推得
            public bool AboveCutShown;
            public string Confidence = "none";
            public double Resolution = double.NaN;
        }

        // ================================================================ 0.7.15 量不到的原因（所有高度切片都不顯示）
        /// <summary>據點是否「放過探針、但沒有任何一個高度切片顯示」：有放（status＝none）、沒有任何顯示、沒有 error／unknown。</summary>
        private static bool AllNone(Site s)
        {
            if (s.Points.Count == 0 || s.Probes.Count == 0) return false;
            return s.Probes.All(p => p.Status == "none");
        }

        /// <summary>
        /// 粗掃全部不顯示的區域據點：在原範圍上下各補 widenFt 英呎的高度切片（未放＝unknown），再量一次。
        /// 補量後仍全部不顯示的據點由 <see cref="DiagnoseNoShow"/> 說明。
        /// </summary>
        private static void WidenUnmeasured(Ctx c, List<Site> sites, double zMin, double zMax)
        {
            double w = c.Opt.WidenScanFt, step = c.Opt.StepFt;
            var widened = new List<Site>();
            foreach (var s in sites)
            {
                if (s.Kind != "region" || !AllNone(s)) continue;
                int n = (int)Math.Ceiling(w / step - Eps);
                double lo = zMin - n * step, hi = zMax + n * step;
                for (double z = lo; z < zMin - Eps; z += step) s.Probes.Add(new Probe { Z0 = z, Z1 = z + step });
                for (double z = zMax; z < hi - Eps; z += step) s.Probes.Add(new Probe { Z0 = z, Z1 = z + step });
                s.WidenedToFt = new[] { lo, hi };
                widened.Add(s);
            }
            if (widened.Count == 0) return;
            c.Log.Add("widenScanFt：" + widened.Count + " 個區域據點粗掃全部不顯示，掃描範圍擴到各 ±" + w.ToString("0.#", CultureInfo.InvariantCulture) + " ft 再量（區域 " + string.Join("、", widened.Select(x => x.RegionId.ToString(CultureInfo.InvariantCulture))) + "）");
            MeasureInBatches(c, widened);
        }

        /// <summary>
        /// 區域據點有放探針、所有高度切片都「不顯示」：把原因寫進 reason.unmeasured 與 note。0.7.14 實機 1350650 的情形
        /// （隱藏 33 個擋路元件後 12 點×64 切片、標高−2～+14 全 none，沒有 error、failures 全空）。
        /// </summary>
        private static void DiagnoseNoShow(Site s, ProbeOptions opt)
        {
            if (s.Kind != "region" || !AllNone(s)) return;
            var coarse = s.Probes.Where(p => !p.Fine).ToList();
            double lo = coarse.Min(p => p.Z0), hi = coarse.Max(p => p.Z1);
            string rng = lo.ToString("0.##", CultureInfo.InvariantCulture) + "～" + hi.ToString("0.##", CultureInfo.InvariantCulture);
            string text = "已放探針（" + s.Points.Count + " 點 × " + coarse.Count + " 個高度切片，絕對高程 " + rng + " ft），全部不顯示任何線或填色（lines＝0、fills＝0，無 error）。"
                + "探針放置與量測本身沒出錯（每個切片都是 none，不是 error／unknown），所以可能是：①此區域的剖切面／下緣整個落在掃描範圍外（剖切面 < " + lo.ToString("0.##", CultureInfo.InvariantCulture)
                + " 或下緣 > " + hi.ToString("0.##", CultureInfo.InvariantCulture) + "）→ 用 widenScanFt（自動擴）或 zMinFt／zMaxFt＋regionIds 擴大重量；"
                + "②探針被視圖內更高的實心元件遮住（隱藏線）；③選到的點其實落在區域顯示範圍之外。①可由擴大後是否出現顯示切片判定。";
            if (s.WidenedToFt != null) text += " 已擴大到 " + s.WidenedToFt[0].ToString("0.##", CultureInfo.InvariantCulture) + "～" + s.WidenedToFt[1].ToString("0.##", CultureInfo.InvariantCulture) + " ft 仍全部不顯示→①的機率降低，優先查②③。";
            if (s.Reason == null) s.Reason = new Dictionary<string, object>();
            s.Reason["unmeasured"] = text;
            s.Reason["scanFtMeasured"] = new[] { Math.Round(lo, 4), Math.Round(hi, 4) };
            s.Note = (string.IsNullOrEmpty(s.Note) ? "" : s.Note + "；") + "有放探針但所有高度切片都不顯示（見 reason.unmeasured）";
        }

        private static int Rank(string st) { return st == "none" ? 0 : st == "error" ? -1 : st == "unknown" ? -2 : st == "cut" ? 2 : 1; }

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
            // 0.7.2：下緣∈(下方最近不顯示探針的頂, 最低顯示探針的頂]（探針只要有一部分在 [下緣, 剖切面] 內就顯示）
            {
                var below = ps.Where(p => p.Status == "none" && p.Z1 <= firstShown.Z0 + 1e-6).ToList();
                d.BotLo = below.Count > 0 ? below.Max(p => p.Z1) : firstShown.Z0;
                d.BotHi = firstShown.Z1;
            }
            // 0.7.2：DirectShape 在剖切面那格不會被標成 cut（單一線寬、LineClassifier 沒有切／投差）→ 0.7.1 對照組 cutAbsFt=null、controlMatch=false。
            // 改為：沒有 cut 探針時，剖切面∈(最高有顯示探針的 z0, z1]（探針有一部分在剖切面以下就顯示、完全在剖切面以上就不顯示）；以最高的、最細的有顯示探針為準。
            if (cuts.Count == 0)
            {
                double topZ1 = shown.Max(p => p.Z1);
                var top = shown.Where(p => Math.Abs(p.Z1 - topZ1) < 1e-6).OrderBy(p => p.Z1 - p.Z0).First();
                d.CutLo = top.Z0; d.CutHi = top.Z1; d.CutMid = (d.CutLo + d.CutHi) / 2; d.Resolution = d.CutHi - d.CutLo; d.CutFromShown = true;
            }
            // 最低有顯示探針是「剛好被下緣切到」的那一個：下緣∈(其 z0, z1)。若其下方還有更低的有顯示探針（非單調），信心低
            d.HighTop = shown.Max(p => p.Z1);
            d.AboveCutShown = !d.CutFromShown && !double.IsNaN(d.CutHi) && shown.Any(p => p.Status != "cut" && p.Z0 >= d.CutHi - 1e-6);
            bool monotonic = true;
            // 由下往上必須是 none* → proj* → cut{1,} → proj* → none*（0.7.1：剖切面以上若有顯示也算單調；proj 可為空，shown 可取代 proj／cut）
            int phase = 0; // 0 none-below, 1 shown-below-cut, 2 cut, 3 shown-above-cut, 4 none-above
            foreach (var p in coarse)
            {
                int r = Rank(p.Status);
                switch (phase)
                {
                    case 0: if (r == 1) phase = 1; else if (r == 2) phase = 2; break;
                    case 1: if (r == 2) phase = 2; else if (r == 0) phase = 4; break;
                    case 2: if (r == 1) phase = 3; else if (r == 0) phase = 4; break;
                    case 3: if (r == 2) monotonic = false; else if (r == 0) phase = 4; break;
                    default: if (r != 0) monotonic = false; break;
                }
            }
            double fine = opt.FineStepFt * 1.01;
            bool resolved = !double.IsNaN(d.Resolution) && d.Resolution <= fine && (d.LowHi - d.LowLo) <= fine;
            d.Confidence = !monotonic ? "low" : resolved ? "high" : (cuts.Count > 0 || d.CutFromShown) ? "medium" : "low";
            return d;
        }

        // 0.7.3：Snap 抽到 Core/ProbeMath（純函式，有單元測試）
        private static double Snap(double lo, double hi, out string grid) { return ProbeMath.Snap(lo, hi, out grid); }

        private static object BestGuess(Derived d)
        {
            string gc, gb;
            double cut = Snap(d.CutLo, d.CutHi, out gc);
            double bot = Snap(d.BotLo, d.BotHi, out gb);
            return new
            {
                cutFt = Rd(cut), bottomFt = Rd(bot),
                basis = "區間內最整的值：剖切面取 " + (gc ?? "?") + " 的倍數、下緣取 " + (gb ?? "?") + " 的倍數（無法驗證，僅供 export_family_symbols 的 planRegionRanges 使用）",
            };
        }

        private static double? Rd(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : Math.Round(v, 4); }
        private static double?[] Interval(double lo, double hi) { return new[] { Rd(lo), Rd(hi) }; }

        private static object SiteJson(Site s, Derived d, bool withProbes)
        {
            return new
            {
                kind = s.Kind, regionId = s.RegionId >= 0 ? (long?)s.RegionId : null, hiddenInView = s.Kind == "region" ? (bool?)s.HiddenInView : null,
                points = s.Points.Count, note = s.Note, reason = s.Reason,
                derived = new
                {
                    cutIntervalFt = Interval(d.CutLo, d.CutHi), cutMidFt = Rd(d.CutMid), bottomFt = Interval(d.BotLo, d.BotHi), bestGuess = BestGuess(d),
                    lowestShownIntervalFt = Interval(d.LowLo, d.LowHi), highestShownTopFt = Rd(d.HighTop), aboveCutShown = d.AboveCutShown, confidence = d.Confidence,
                },
                probes = withProbes ? s.Probes.OrderBy(p => p.Z0).Select(p => (object)new
                {
                    z0 = Math.Round(p.Z0, 4), z1 = Math.Round(p.Z1, 4), status = p.Status, lines = p.Lines, fills = p.Fills,
                    widths = p.Widths.Count > 0 ? p.Widths.ToArray() : null, fine = p.Fine ? (bool?)true : null, error = p.Error, element = p.Element,
                }).ToList() : null,
            };
        }
    }
}
