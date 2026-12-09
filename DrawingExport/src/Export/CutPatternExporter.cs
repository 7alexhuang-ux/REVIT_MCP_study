using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    public sealed class CutPatternOptions
    {
        /// <summary>只輸出這些元件（來自 export_view_2d 的元件 id）；null＝視圖內所有 cls＝cut 的元件。</summary>
        public HashSet<long> OnlyElementIds;
        /// <summary>輸出元件上限（超過只計數）。</summary>
        public int MaxElements = 5000;
    }

    /// <summary>
    /// 0.7.17 唯讀：列出視圖中「被剖切」元件（export_view_2d 輸出 cls＝cut 線的元件）各自的切面填充圖樣——
    /// 複合結構（牆／樓板／屋頂）逐層的材料與材料切面前景／背景、元件／過濾器／類別覆寫、解析後的來源，
    /// 以及被引用的 FillPattern 線族定義（FillGrid：角度、原點、偏移、位移、虛線段）與圖樣對齊基準。
    /// 動機：網頁牆缺口主因疑似「混凝土切面圖樣（Revit 會輸出成短 projection 線）網頁沒畫」，需要外掛提供圖樣定義與解析結果。
    /// 不改文件、不開交易。要找出哪些元件被剖切，內部會跑一次與 export_view_2d 相同的 CustomExporter 匯出（不寫檔）。
    /// </summary>
    public static class CutPatternExporter
    {
        public static JObject Export(Document doc, View view, ExportOptionsEx exportOpt, CutPatternOptions opt)
        {
            var warnings = new List<string>();
            var data = ViewExporter.ExportData(doc, view, exportOpt);
            int scale = data.View.Scale;
            var elIdx = CutPatternMath.CutElementIndexes(data.Lines);
            // 0.7.19：視圖種類（plan／section／elevation／detail）與 Model 圖樣的專案原點在視圖 uv 的落點（剖面類視圖才非零）
            string viewKind = CutPatternMath.ViewKind(data.View.ViewType);
            var modelOriginUv = CutPatternMath.ModelOriginUv(
                new[] { data.View.Origin.X, data.View.Origin.Y, data.View.Origin.Z },
                new[] { data.View.Right.X, data.View.Right.Y, data.View.Right.Z },
                new[] { data.View.Up.X, data.View.Up.Y, data.View.Up.Z });
            if (viewKind == "elevation" && elIdx.Count == 0)
                warnings.Add("0.7.19：立面視圖通常沒有被剖切的元件（沒有 cls＝cut 線），cutElements＝0 是正常結果，不代表漏讀。");
            else if (elIdx.Count == 0)
                warnings.Add("本視圖沒有 cls＝cut 的元件（cutElements＝0）。");
            if (viewKind != "plan")
                warnings.Add("0.7.19：剖面類視圖（" + data.View.ViewType + "）：被剖切元件以本視圖 export_view_2d 的 cls＝cut 為準；圖樣座標用視圖 uv（u＝frame.right、v＝frame.up，相對 frame.origin，與 export_view_2d 同座標系）。Drafting 圖樣跟視圖對齊；Model 圖樣的專案原點落在 patterns[].alignment.modelOriginViewUvFt（推定，待實機核對）。");

            // 每個元件的線統計（cut／projection／短 projection：長度 < 1 ft，疑似圖樣虛線段）
            var cutLines = new Dictionary<int, int>(); var projLines = new Dictionary<int, int>(); var shortProj = new Dictionary<int, int>();
            foreach (var l in data.Lines)
            {
                if (l.Elem < 0) continue;
                if (l.Cls == "cut") Inc(cutLines, l.Elem);
                else if (l.Cls == "projection") { Inc(projLines, l.Elem); if (PolyLen(l.Pts) < 1.0) Inc(shortProj, l.Elem); }
            }

            // 視圖層級覆寫
            // 0.7.18：過濾器覆寫先看 GetIsFilterEnabled（與 export_styles 一致，停用的不算），再看 GetFilterVisibility（取消勾選＝符合的元件不顯示，覆寫無意義）；兩者都記在 view.filters
            var passFilters = new List<ElementId>();
            var viewFilters = new JArray();
            int disabledFilters = 0, hiddenFilters = 0;
            try
            {
                foreach (var fid in view.GetFilters())
                {
                    bool? enabled = null, vis = null;
                    try { enabled = view.GetIsFilterEnabled(fid); } catch { }
                    try { vis = view.GetFilterVisibility(fid); } catch { }
                    string fname = null;
                    try { var pf = doc.GetElement(fid) as ParameterFilterElement; if (pf != null) fname = pf.Name; } catch { }
                    var fo0 = new JObject { ["id"] = fid.Value, ["name"] = fname, ["enabled"] = enabled.HasValue ? (JToken)enabled.Value : JValue.CreateNull(), ["visibility"] = vis.HasValue ? (JToken)vis.Value : JValue.CreateNull() };
                    bool applies = enabled != false && vis != false;
                    fo0["overridesCounted"] = applies;
                    viewFilters.Add(fo0);
                    if (enabled == false) disabledFilters++;
                    else if (vis == false) hiddenFilters++;
                    if (applies) passFilters.Add(fid);
                }
            }
            catch { }
            string viewDetail = null;
            try { viewDetail = view.DetailLevel.ToString(); } catch { }
            bool viewCoarse = CutPatternMath.IsCoarse(viewDetail);
            int coarseResolved = 0;
            var catCache = new Dictionary<long, CatOv>();
            var patternIds = new Dictionary<string, PatRef>();
            var matCache = new Dictionary<long, JObject>();

            var linkDocs = new Dictionary<long, Document>();
            var els = new JArray();
            int skipped = 0, noDoc = 0, withOverride = 0, withPattern = 0;
            foreach (int idx in elIdx)
            {
                var er = data.Elements[idx];
                if (opt.OnlyElementIds != null && !opt.OnlyElementIds.Contains(er.Id)) continue;
                if (els.Count >= opt.MaxElements) { skipped++; continue; }
                bool host = er.LinkInstanceId < 0;
                Document edoc = doc;
                if (!host)
                {
                    if (!linkDocs.TryGetValue(er.LinkInstanceId, out edoc))
                    {
                        try { var li = doc.GetElement(new ElementId(er.LinkInstanceId)) as RevitLinkInstance; edoc = li != null ? li.GetLinkDocument() : null; } catch { edoc = null; }
                        linkDocs[er.LinkInstanceId] = edoc;
                    }
                }
                Element e = null;
                try { if (edoc != null) e = edoc.GetElement(new ElementId(er.Id)); } catch { }
                var o = new JObject
                {
                    ["id"] = er.Id, ["uid"] = er.Uid, ["cat"] = er.Cat, ["family"] = er.Family, ["type"] = er.Type,
                    ["host"] = host, ["docTitle"] = er.DocTitle,
                    ["cutLines"] = Get(cutLines, idx), ["projectionLines"] = Get(projLines, idx), ["shortProjectionLines"] = Get(shortProj, idx),
                };
                if (!host) { o["linkInstanceId"] = er.LinkInstanceId; o["linkName"] = er.LinkName; }
                if (er.Bbox3d != null) o["bbox3d"] = new JArray(er.Bbox3d.Select(x => (object)Math.Round(x, 4)).ToArray());
                if (er.LevelName != null) o["levelName"] = er.LevelName;
                if (e == null) { noDoc++; o["error"] = "找不到元件（連結文件未載入或元件已不存在）"; els.Add(o); continue; }

                // ---- 視圖覆寫（只有主模型元件讀得到；連結元件的覆寫走 GetLinkOverrides，這裡不處理） ----
                CutSlot elFg = null, elBg = null;
                var flFg = new List<CutSlot>(); var flBg = new List<CutSlot>();
                CutSlot catFg = null, catBg = null;
                string elDet = null, catDet = null; var flDet = new List<string>();
                var ovj = new JObject();
                if (host)
                {
                    try
                    {
                        var eo = view.GetElementOverrides(e.Id);
                        elFg = SlotOf(eo, true, "elementOverride"); elBg = SlotOf(eo, false, "elementOverride");
                        elDet = DetailOf(eo);
                        if (elFg != null || elBg != null) ovj["element"] = OvJson(elFg, elBg);
                    }
                    catch (Exception ex) { warnings.Add("元件覆寫讀取失敗 " + er.Id + "：" + ex.Message); }
                    try
                    {
                        if (e.Category != null)
                        {
                            CatOv co;
                            if (!catCache.TryGetValue(e.Category.Id.Value, out co))
                            {
                                co = new CatOv();
                                var cov = view.GetCategoryOverrides(e.Category.Id);
                                co.Fg = SlotOf(cov, true, "categoryOverride"); co.Bg = SlotOf(cov, false, "categoryOverride");
                                co.Det = DetailOf(cov);
                                catCache[e.Category.Id.Value] = co;
                            }
                            catFg = co.Fg; catBg = co.Bg; catDet = co.Det;
                            if (catFg != null || catBg != null) ovj["category"] = OvJson(catFg, catBg);
                        }
                    }
                    catch (Exception ex) { warnings.Add("類別覆寫讀取失敗 " + er.Id + "：" + ex.Message); }
                    var fj = new JArray();
                    foreach (var fid in passFilters)
                    {
                        try
                        {
                            var pfe = doc.GetElement(fid) as ParameterFilterElement;
                            if (pfe == null || e.Category == null) continue;
                            if (!pfe.GetCategories().Contains(e.Category.Id)) continue;
                            var ef = pfe.GetElementFilter();
                            if (ef != null && !ef.PassesFilter(doc, e.Id)) continue;
                            var fo = view.GetFilterOverrides(fid);
                            var sf = SlotOf(fo, true, "filterOverride:" + pfe.Name); var sb = SlotOf(fo, false, "filterOverride:" + pfe.Name);
                            if (sf != null) flFg.Add(sf);
                            if (sb != null) flBg.Add(sb);
                            flDet.Add(DetailOf(fo));
                            if (sf != null || sb != null) { var x = OvJson(sf, sb); x["filterId"] = fid.Value; x["filterName"] = pfe.Name; fj.Add(x); }
                        }
                        catch { }
                    }
                    if (fj.Count > 0) ovj["filters"] = fj;
                }
                else o["overridesNote"] = "連結模型元件：元件／類別／過濾器覆寫走 RevitLinkInstance 的連結覆寫，本指令不處理，resolved 只含材料層。";
                bool anyOv = ovj.Count > 0;
                if (anyOv) withOverride++;
                o["overrides"] = ovj; o["hasOverride"] = anyOv;
                // 0.7.18：有效詳細程度（元件覆寫＞過濾器＞類別＞視圖，推定）；Coarse 時牆／樓板等型別改用「Coarse Scale Fill Pattern」
                string detSrc;
                string effDetail = CutPatternMath.EffectiveDetailLevel(elDet, flDet, catDet, viewDetail, out detSrc);
                o["detailLevel"] = effDetail; o["detailLevelSource"] = detSrc;
                bool coarse = CutPatternMath.IsCoarse(effDetail);

                // ---- 複合結構逐層 ----
                var parts = new JArray();
                try { BuildParts(edoc, host ? -1L : er.LinkInstanceId, e, parts, coarse, elFg, elBg, flFg, flBg, catFg, catBg, patternIds, matCache, warnings); }
                catch (Exception ex) { warnings.Add("逐層讀取失敗 " + er.Id + "：" + ex.GetType().Name + " " + ex.Message); }
                o["parts"] = parts;
                // 0.7.22：牆的側面（外／內）法向、與視圖右方向的夾角（sinToView）、面的 Origin／XVector／YVector——斜視牆面上的「表面圖樣」（材料 Surface 前景／背景，layers[].materialSurface）
                // 在剖面／立面被橫向壓縮；check_cut_patterns.py 用 sinToView 解釋這些短 projection 線。只做主文件的牆（連結牆未做，需套連結轉換）。
                if (host)
                {
                    var wl = e as Wall;
                    if (wl != null)
                    {
                        try { var sfj = SurfaceFaces(wl, data.View.Right, data.View.ViewDir); if (sfj != null) o["surfaceFaces"] = sfj; }
                        catch (Exception ex) { warnings.Add("牆側面讀取失敗 " + er.Id + "：" + ex.GetType().Name + " " + ex.Message); }
                    }
                }
                if (coarse && parts.Any(pt => (bool?)pt["coarseScaleFill"]?["usedForResolve"] == true)) coarseResolved++;
                // 元件摘要：第一個有（可見）圖樣的層（核心層優先）
                JObject firstResolved = null;
                foreach (JObject part in parts)
                    foreach (JObject ly in (JArray)part["layers"])
                    {
                        var rs = ly["resolved"] as JObject;
                        if (rs == null) continue;
                        bool has = Visible(rs["fg"]) || Visible(rs["bg"]);
                        if (!has) continue;
                        if (firstResolved == null || (string)ly["function"] == "Structure" && (string)firstResolved["function"] != "Structure")
                            firstResolved = new JObject { ["function"] = ly["function"], ["materialName"] = ly["materialName"], ["fg"] = rs["fg"], ["bg"] = rs["bg"] };
                    }
                if (firstResolved != null) { o["summary"] = firstResolved; withPattern++; }
                els.Add(o);
            }

            // ---- 被引用的圖樣定義 ----
            // 0.7.20：連結模型元件的圖樣 id 屬於「連結文件」，用主文件的 id 查會找不到（0.7.19 實機：Structural 連結的 748／1121 全是 name＝null、沒有 grids，
            // 該圖樣的短線全判成方向不符）；改成逐圖樣記錄來源文件，連結的用「L<連結實例id>:<圖樣id>」當 key（不與主文件同 id 的圖樣混用），並寫 linkInstanceId／patternId
            var pats = new JObject();
            foreach (var pr in patternIds.Values.OrderBy(x => x.LinkId).ThenBy(x => x.Pid))
            {
                string pkey = PatKey(pr.Pid, pr.LinkId);
                long pid = pr.Pid;
                var po = new JObject { ["id"] = pid };
                if (pr.LinkId >= 0) { po["linkInstanceId"] = pr.LinkId; po["key"] = pkey; po["docTitle"] = pr.Doc != null ? pr.Doc.Title : null; }
                try
                {
                    var fpe = pr.Doc != null ? pr.Doc.GetElement(new ElementId(pid)) as FillPatternElement : null;
                    if (fpe == null) { po["name"] = null; po["error"] = "找不到 FillPatternElement" + (pr.LinkId >= 0 ? "（連結文件）" : ""); pats[pkey] = po; continue; }
                    var fp = fpe.GetFillPattern();
                    string tgt = fp.Target.ToString();
                    po["name"] = fp.Name; po["target"] = tgt; po["solid"] = fp.IsSolidFill;
                    po["basis"] = CutPatternMath.Basis(tgt);
                    var al = new JObject();
                    if (tgt == "Model")
                    {
                        if (viewKind == "plan")
                            al["origin"] = "專案內部原點（模型座標 0,0）；平面視圖剖面的圖樣線落在水平面，u／v 軸＝模型 X／Y（推定，待實機核對）";
                        else
                            al["origin"] = "專案內部原點（模型座標 0,0,0）投影到視圖 uv 的落點＝modelOriginViewUvFt（剖面／立面／詳圖；圖樣線落在剖切面上，u／v 是視圖的 right／up；推定，待實機核對）";
                        al["originModelFt"] = new JArray(0.0, 0.0);
                        al["modelOriginViewUvFt"] = new JArray(Math.Round(modelOriginUv[0], 6), Math.Round(modelOriginUv[1], 6));
                    }
                    else
                    {
                        al["origin"] = "視圖（紙面）：圖樣原點相對視圖，不隨元件移動；長度單位是紙面英呎，換成模型要乘視圖比例";
                        al["originViewUvFt"] = null;
                        al["note"] = "圖樣原點落在視圖哪個 uv 座標 API 讀不到（未測量）；check_cut_patterns.py 用匯出的短 projection 線反推相位";
                    }
                    al["scaleToModel"] = tgt == "Drafting" ? scale : 1;
                    po["alignment"] = al;
                    var grids = new JArray();
                    if (!fp.IsSolidFill)
                        foreach (var g in fp.GetFillGrids())
                        {
                            double[] seg = new double[0];
                            try { seg = g.GetSegments().ToArray(); } catch { }
                            var go = new JObject
                            {
                                ["angleDeg"] = Math.Round(g.Angle * 180.0 / Math.PI, 6),
                                ["originU"] = Math.Round(g.Origin.U, 8), ["originV"] = Math.Round(g.Origin.V, 8),
                                ["shiftFt"] = Math.Round(g.Shift, 8), ["offsetFt"] = Math.Round(g.Offset, 8),
                                ["segmentsFt"] = new JArray(seg.Select(x => (object)Math.Round(x, 8)).ToArray()),
                                ["spacingModelFt"] = Math.Round(CutPatternMath.SpacingModelFt(g.Offset, tgt, scale), 6),
                                ["shiftModelFt"] = Math.Round(CutPatternMath.ToModelFt(g.Shift, tgt, scale), 6),
                                ["segmentsModelFt"] = new JArray(CutPatternMath.SegmentsModelFt(seg, tgt, scale).Select(x => (object)Math.Round(x, 6)).ToArray()),
                            };
                            grids.Add(go);
                        }
                    po["grids"] = grids;
                }
                catch (Exception ex) { po["error"] = ex.GetType().Name + " " + ex.Message; warnings.Add("圖樣 " + pkey + " 讀取失敗：" + ex.Message); }
                pats[pkey] = po;
            }

            warnings.AddRange(data.Stats.Warnings.Where(w => w.StartsWith("uid") || w.StartsWith("export", StringComparison.OrdinalIgnoreCase)));
            warnings.Add("resolved 的優先序（元件覆寫＞過濾器覆寫＞類別覆寫＞材料）是依 Revit 行為的推定，官方 API 文件沒有逐層規則；實機請以 check_cut_patterns.py 與 Revit 畫面核對。");
            warnings.Add("複合結構：元件／類別／過濾器的切面圖樣覆寫套用到整個元件（所有層），resolved 對每一層都先看覆寫；這一點同樣是推定。");
            warnings.Add("0.7.18：覆寫沒有 patternId 但 IsCutForeground／BackgroundPatternVisible＝false 時，該覆寫記成 patternId＝null、visible＝false；resolved 標 hidden＝true（來源 source 為關掉它的覆寫，圖樣 id 仍保留材料的）。只改顏色的覆寫＝沿用材料圖樣、color 用覆寫（colorSource 標明來源）。三個欄位（圖樣、顏色、可見性）各取優先序最高、有說話的來源，屬推定。");
            warnings.Add("0.7.18：過濾器覆寫只算 GetIsFilterEnabled＝true 且 GetFilterVisibility＝true 的過濾器（view.filters 列出全部與判斷）。");
            warnings.Add("0.7.20：連結模型元件的圖樣（resolved.fg／bg 帶 patternKey）從「連結文件」讀定義，patterns 的 key 是 L<連結實例id>:<圖樣id>；主文件元件的 key 仍是圖樣 id。連結元件的覆寫未處理（見 overridesNote），圖樣只可能來自材料或型別粗略填充。");
            warnings.Add("0.7.18：詳細程度（元件覆寫＞過濾器＞類別＞視圖，推定）為 Coarse 時，有 Coarse Scale Fill Pattern 參數的型別改用該型別參數（前景，無背景）當底層來源，不看材料切面圖樣；參數沒設圖樣＝resolved.fg 為 null；沒有這組參數的型別（族群、柱…）仍用材料。Medium／Fine 一律用材料。此對應為推定，待實機以 Coarse 視圖核對。");
            warnings.Add("0.7.21：Coarse 時只有 HostObject（型別是 HostObjAttributes：牆、樓板、屋頂、天花板）用型別粗略填充；族群實例（柱、結構柱…）退回材料切面圖樣（part.coarseScaleFill.hostObject＝false，resolvedFrom＝materialCut）。依據：L3 柱 1275855 等答案短線與材料 Gypsum Wall Board 的 Sand 重合。");

            warnings.Add("0.7.22：layers[].materialSurface＝材料的表面圖樣（Surface Pattern）前景／背景；牆另輸出 surfaceFaces（外／內側面法向、sinToView、Origin／XVector／YVector）。斜視牆面時 Revit 把表面圖樣輸出成短 projection 線（面內角度 θ 在視圖變成 atan(tanθ／sinToView)），不是切面填充，resolved 不用它；check_cut_patterns.py 用 sinToView 解釋這批線。Revit API 層（HostObjectUtils.GetSideFaces）未實機驗證。");

            var vf = data.View;
            var root = new JObject
            {
                ["schema"] = "revit-cut-patterns",
                ["version"] = 1,
                ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                ["units"] = "feet",
                ["document"] = doc.Title,
                ["view"] = new JObject
                {
                    ["id"] = vf.Id, ["uniqueId"] = vf.UniqueId, ["name"] = vf.Name, ["viewType"] = vf.ViewType, ["kind"] = viewKind, ["scale"] = scale,
                    ["modelOriginViewUvFt"] = new JArray(Math.Round(modelOriginUv[0], 6), Math.Round(modelOriginUv[1], 6)),
                    ["templateId"] = TemplateId(view),
                    ["detailLevel"] = viewDetail,
                    ["filters"] = viewFilters,
                    ["frame"] = new JObject
                    {
                        ["origin"] = Vec(vf.Origin), ["right"] = Vec(vf.Right), ["up"] = Vec(vf.Up), ["viewDir"] = Vec(vf.ViewDir),
                    },
                },
                ["cutElements"] = els,
                ["patterns"] = pats,
                ["stats"] = new JObject
                {
                    ["cutElements"] = elIdx.Count, ["exported"] = els.Count, ["skippedByMax"] = skipped, ["notFound"] = noDoc,
                    ["withOverride"] = withOverride, ["withResolvedPattern"] = withPattern, ["patterns"] = pats.Count,
                    ["linkedCutElements"] = elIdx.Count(i => data.Elements[i].LinkInstanceId >= 0),
                    ["viewFilters"] = viewFilters.Count, ["disabledFiltersIgnored"] = disabledFilters, ["hiddenFiltersIgnored"] = hiddenFilters,
                    ["viewIsCoarse"] = viewCoarse, ["resolvedByCoarseFill"] = coarseResolved,
                },
                ["warnings"] = new JArray(warnings.Distinct().ToArray()),
            };
            return root;
        }

        // ---------------- 牆側面（0.7.22） ----------------

        /// <summary>牆的外側／內側面：法向、與視圖方向的夾角、面的 Origin／XVector／YVector。沒有平面側面回 null。未在 Revit 實機驗證（API 層）。</summary>
        private static JArray SurfaceFaces(Wall wall, Vec3 right, Vec3 viewDir)
        {
            var arr = new JArray();
            foreach (var side in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
            {
                IList<Reference> refs = null;
                try { refs = HostObjectUtils.GetSideFaces(wall, side); } catch { }
                if (refs == null) continue;
                foreach (var rf in refs)
                {
                    PlanarFace pf = null;
                    try { pf = wall.GetGeometryObjectFromReference(rf) as PlanarFace; } catch { }
                    if (pf == null) continue;
                    var n = pf.FaceNormal;
                    double? s = CutPatternMath.VerticalFaceSinToView(new[] { n.X, n.Y, n.Z }, new[] { right.X, right.Y, right.Z });
                    var fo = new JObject
                    {
                        ["side"] = side.ToString(),
                        ["normal"] = new JArray(Math.Round(n.X, 6), Math.Round(n.Y, 6), Math.Round(n.Z, 6)),
                        ["dotViewDir"] = Math.Round(n.X * viewDir.X + n.Y * viewDir.Y + n.Z * viewDir.Z, 6),
                        ["sinToView"] = s.HasValue ? (JToken)Math.Round(s.Value, 6) : JValue.CreateNull(),
                        ["origin"] = new JArray(Math.Round(pf.Origin.X, 5), Math.Round(pf.Origin.Y, 5), Math.Round(pf.Origin.Z, 5)),
                        ["xVector"] = new JArray(Math.Round(pf.XVector.X, 6), Math.Round(pf.XVector.Y, 6), Math.Round(pf.XVector.Z, 6)),
                        ["yVector"] = new JArray(Math.Round(pf.YVector.X, 6), Math.Round(pf.YVector.Y, 6), Math.Round(pf.YVector.Z, 6)),
                        ["areaFt2"] = Math.Round(pf.Area, 4),
                    };
                    arr.Add(fo);
                }
            }
            return arr.Count > 0 ? arr : null;
        }

        // ---------------- 逐層 ----------------

        private static void BuildParts(Document edoc, long linkId, Element e, JArray parts, bool coarse,
            CutSlot elFg, CutSlot elBg, List<CutSlot> flFg, List<CutSlot> flBg, CutSlot catFg, CutSlot catBg,
            Dictionary<string, PatRef> patternIds, Dictionary<long, JObject> matCache, List<string> warnings)
        {
            var wall = e as Wall;
            if (wall != null)
            {
                bool stacked = false;
                try { stacked = wall.IsStackedWall; } catch { }
                if (stacked)
                {
                    foreach (var mid in wall.GetStackedWallMemberIds())
                    {
                        var mw = edoc.GetElement(mid) as Wall;
                        if (mw == null) continue;
                        parts.Add(PartOf(edoc, linkId, mw, "stackedMember", coarse, elFg, elBg, flFg, flBg, catFg, catBg, patternIds, matCache, warnings));
                    }
                    if (parts.Count > 0) return;
                }
            }
            parts.Add(PartOf(edoc, linkId, e, "self", coarse, elFg, elBg, flFg, flBg, catFg, catBg, patternIds, matCache, warnings));
        }

        private static JObject PartOf(Document edoc, long linkId, Element e, string role, bool coarse,
            CutSlot elFg, CutSlot elBg, List<CutSlot> flFg, List<CutSlot> flBg, CutSlot catFg, CutSlot catBg,
            Dictionary<string, PatRef> patternIds, Dictionary<long, JObject> matCache, List<string> warnings)
        {
            var part = new JObject { ["role"] = role, ["id"] = e.Id.Value };
            var type = edoc.GetElement(e.GetTypeId()) as ElementType;
            part["typeName"] = type != null ? type.Name : null;
            // 0.7.18：Coarse 時牆／樓板等型別用「Coarse Scale Fill Pattern／Color」（型別參數）取代材料切面圖樣（推定）；沒有這組參數的型別（族群、柱）仍用材料
            CutSlot coarseSlot = null; bool coarseUsed = false;
            if (type != null)
            {
                var cinfo = CoarseInfo(type);
                // 0.7.21：只有 HostObject（型別是 HostObjAttributes：牆、樓板、屋頂、天花板）在 Coarse 時用型別粗略填充；族群實例（柱…）退回材料圖樣
                bool hostObj = type is HostObjAttributes;
                if (cinfo != null)
                {
                    bool useType = CutPatternMath.UseTypeCoarseFill(true, hostObj);
                    coarseSlot = cinfo.Slot; // 可能為 null＝型別有這組參數但沒設圖樣
                    coarseUsed = coarse && useType;
                    part["coarseScaleFill"] = new JObject
                    {
                        ["hasParameter"] = true, ["hostObject"] = hostObj, ["patternId"] = coarseSlot != null ? (JToken)coarseSlot.Pattern : JValue.CreateNull(), ["patternKey"] = coarseSlot != null && linkId >= 0 ? (JToken)CutPatternMath.PatternKey(coarseSlot.Pattern, linkId) : JValue.CreateNull(), ["color"] = cinfo.Color,
                        ["usedForResolve"] = coarseUsed,
                        ["note"] = !useType ? "0.7.21：型別不是 HostObject（族群實例，例：柱），Coarse 時也用材料切面圖樣；此欄只供參考"
                            : coarse ? "元件有效詳細程度＝Coarse：resolved 的前景改用此型別粗略填充，背景無（推定）" : "元件詳細程度不是 Coarse，resolved 仍用材料切面圖樣；此欄只供參考",
                    };
                }
                else part["coarseScaleFill"] = new JObject { ["hasParameter"] = false, ["hostObject"] = hostObj, ["usedForResolve"] = false };
            }
            var layers = new JArray();
            CompoundStructure cs = null;
            try { var hoa = type as HostObjAttributes; if (hoa != null) cs = hoa.GetCompoundStructure(); } catch { }
            if (cs != null)
            {
                part["source"] = "compoundStructure";
                try { part["totalWidthFt"] = Math.Round(cs.GetWidth(), 6); } catch { }
                int i = 0;
                foreach (var ly in cs.GetLayers())
                {
                    layers.Add(LayerJson(edoc, linkId, i++, ly.Function.ToString(), ly.Width, ly.MaterialId, coarseSlot, coarseUsed, elFg, elBg, flFg, flBg, catFg, catBg, patternIds, matCache));
                }
            }
            else
            {
                // 沒有複合結構（族群、柱、curtain wall…）：用元件的材料清單
                part["source"] = "materialIds";
                int i = 0;
                try
                {
                    foreach (var mid in e.GetMaterialIds(false))
                    {
                        if (i >= 12) break;
                        layers.Add(LayerJson(edoc, linkId, i++, null, double.NaN, mid, coarseSlot, coarseUsed, elFg, elBg, flFg, flBg, catFg, catBg, patternIds, matCache));
                    }
                }
                catch (Exception ex) { warnings.Add("材料清單讀取失敗 " + e.Id.Value + "：" + ex.Message); }
            }
            part["layers"] = layers;
            return part;
        }

        private static JObject LayerJson(Document edoc, long linkId, int index, string function, double widthFt, ElementId matId, CutSlot coarseSlot, bool coarseUsed,
            CutSlot elFg, CutSlot elBg, List<CutSlot> flFg, List<CutSlot> flBg, CutSlot catFg, CutSlot catBg,
            Dictionary<string, PatRef> patternIds, Dictionary<long, JObject> matCache)
        {
            var o = new JObject { ["index"] = index, ["function"] = function };
            if (!double.IsNaN(widthFt)) { o["widthFt"] = Math.Round(widthFt, 6); o["widthMm"] = Math.Round(widthFt * 304.8, 2); }
            CutSlot mFg = null, mBg = null;
            CutSlot rFg = null, rBg = null; // 進入 ResolveSlot 的「底層來源」：材料，或 Coarse 時的型別粗略填充
            if (matId == null || matId.Value <= 0) { o["materialId"] = null; o["materialName"] = null; }
            else
            {
                var mat = edoc.GetElement(matId) as Material;
                o["materialId"] = matId.Value;
                if (mat == null) o["materialName"] = null;
                else
                {
                    o["materialName"] = mat.Name;
                    mFg = MatSlot(mat.CutForegroundPatternId, mat.CutForegroundPatternColor);
                    mBg = MatSlot(mat.CutBackgroundPatternId, mat.CutBackgroundPatternColor);
                    o["materialCut"] = new JObject { ["fg"] = SlotJson(mFg, linkId), ["bg"] = SlotJson(mBg, linkId), ["materialColor"] = Hex(mat.Color) };
                    // 0.7.22：材料的「表面」圖樣（Surface Pattern）前景／背景——斜視牆面時 Revit 把它輸出成短 projection 線（A301 的 619623：Sand）。不是切面填充，resolved 不用它。
                    try
                    {
                        var sFg = SurfSlot(mat.SurfaceForegroundPatternId, mat.SurfaceForegroundPatternColor);
                        var sBg = SurfSlot(mat.SurfaceBackgroundPatternId, mat.SurfaceBackgroundPatternColor);
                        if (sFg != null || sBg != null)
                        {
                            o["materialSurface"] = new JObject { ["fg"] = SlotJson(sFg, linkId), ["bg"] = SlotJson(sBg, linkId) };
                            if (sFg != null) AddPat(patternIds, sFg.Pattern, edoc, linkId);
                            if (sBg != null) AddPat(patternIds, sBg.Pattern, edoc, linkId);
                        }
                    }
                    catch { }
                }
            }
            if (coarseUsed) { rFg = coarseSlot; rBg = null; o["resolvedFrom"] = "typeCoarseScaleFill"; }
            else { rFg = mFg; rBg = mBg; o["resolvedFrom"] = "materialCut"; }
            var rf = CutPatternMath.ResolveSlot(elFg, flFg, catFg, rFg);
            var rb = CutPatternMath.ResolveSlot(elBg, flBg, catBg, rBg);
            o["resolved"] = new JObject { ["fg"] = SlotJson(rf, linkId), ["bg"] = SlotJson(rb, linkId) };
            if (rf != null && rf.IsSet) AddPat(patternIds, rf.Pattern, edoc, linkId);
            if (rb != null && rb.IsSet) AddPat(patternIds, rb.Pattern, edoc, linkId);
            if (mFg != null && mFg.IsSet) AddPat(patternIds, mFg.Pattern, edoc, linkId);
            if (mBg != null && mBg.IsSet) AddPat(patternIds, mBg.Pattern, edoc, linkId);
            return o;
        }

        // ---------------- 小工具 ----------------

        private sealed class CatOv { public CutSlot Fg, Bg; public string Det; }

        /// <summary>被引用的圖樣：來源文件（主文件或連結文件）與圖樣 id。LinkId＜0＝主文件。</summary>
        private sealed class PatRef { public Document Doc; public long Pid; public long LinkId; }

        private static string PatKey(long pid, long linkId)
        {
            return CutPatternMath.PatternKey(pid, linkId);
        }

        private static void AddPat(Dictionary<string, PatRef> d, long pid, Document doc, long linkId)
        {
            string k = PatKey(pid, linkId);
            if (!d.ContainsKey(k)) d[k] = new PatRef { Doc = doc, Pid = pid, LinkId = linkId };
        }

        private sealed class CoarseRec { public CutSlot Slot; public string Color; }

        /// <summary>讀型別的 Coarse Scale Fill Pattern／Color 參數。型別沒有這組參數＝null；有但沒設圖樣＝Slot 為 null。</summary>
        private static CoarseRec CoarseInfo(ElementType type)
        {
            Parameter pp = null, pc = null;
            try { pp = type.get_Parameter(BuiltInParameter.COARSE_SCALE_FILL_PATTERN_ID_PARAM); } catch { }
            try { pc = type.get_Parameter(BuiltInParameter.COARSE_SCALE_FILL_PATTERN_COLOR); } catch { }
            if (pp == null) return null;
            var r = new CoarseRec();
            try { if (pc != null && pc.HasValue) r.Color = CutPatternMath.ColorFromRevitInt(pc.AsInteger()); } catch { }
            long pid = -1;
            try { var id = pp.AsElementId(); if (id != null && id.Value > 0) pid = id.Value; } catch { }
            if (pid > 0) r.Slot = new CutSlot { Pattern = pid, Color = r.Color, Source = "typeCoarseScaleFill" };
            return r;
        }

        private static string DetailOf(OverrideGraphicSettings o)
        {
            try { var d = o.DetailLevel; return d == ViewDetailLevel.Undefined ? null : d.ToString(); } catch { return null; }
        }

        /// <summary>resolved 的 fg／bg JSON 是否算「會畫出圖樣」（有圖樣 id 且沒被設成不可見）。</summary>
        private static bool Visible(JToken t)
        {
            var o = t as JObject;
            if (o == null) return false;
            return o["patternId"] != null && o["patternId"].Type != JTokenType.Null && !((bool?)o["hidden"] ?? false);
        }

        private static CutSlot SurfSlot(ElementId pid, Color c)
        {
            if (pid == null || pid.Value <= 0) return null;
            return new CutSlot { Pattern = pid.Value, Color = Hex(c), Source = "materialSurface" };
        }

        private static CutSlot MatSlot(ElementId pid, Color c)
        {
            if (pid == null || pid.Value <= 0) return null;
            return new CutSlot { Pattern = pid.Value, Color = Hex(c), Source = "materialCut" };
        }

        /// <summary>
        /// 覆寫的切面圖樣欄位。0.7.18：沒有 patternId 但「切面圖樣不可見（Is*Visible＝false）」或只改了顏色也要記錄（HasInfo），
        /// 否則 resolved 看不到「覆寫把圖樣關掉」或「只改色、沿用材料圖樣」。什麼都沒設＝null。
        /// </summary>
        private static CutSlot SlotOf(OverrideGraphicSettings o, bool fg, string source)
        {
            var pid = fg ? o.CutForegroundPatternId : o.CutBackgroundPatternId;
            var s = new CutSlot { Pattern = (pid == null || pid.Value <= 0) ? -1 : pid.Value, Color = Hex(fg ? o.CutForegroundPatternColor : o.CutBackgroundPatternColor), Source = source };
            try { s.Visible = fg ? o.IsCutForegroundPatternVisible : o.IsCutBackgroundPatternVisible; } catch { }
            // Is*Visible 預設 true；只有 false 才是「有說話」。true 且沒圖樣沒顏色＝沒覆寫。
            if (!s.HasInfo) return null;
            return s;
        }

        private static JObject SlotJson(CutSlot s, long linkId)
        {
            if (s == null) return null;
            var o = new JObject { ["patternId"] = s.IsSet ? (JToken)s.Pattern : JValue.CreateNull(), ["color"] = s.Color, ["source"] = s.Source };
            // 0.7.20：連結文件的圖樣另給 patternKey（patterns 的 key）；主文件元件沒有此欄，key 就是 patternId
            if (s.IsSet && linkId >= 0) o["patternKey"] = PatKey(s.Pattern, linkId);
            if (s.PatternSource != null) o["patternSource"] = s.PatternSource;
            if (s.ColorSource != null) o["colorSource"] = s.ColorSource;
            if (s.Visible.HasValue) o["visible"] = s.Visible.Value;
            if (s.Hidden) o["hidden"] = true;
            return o;
        }

        private static JObject OvJson(CutSlot fg, CutSlot bg)
        {
            return new JObject { ["fg"] = SlotJson(fg, -1L), ["bg"] = SlotJson(bg, -1L) };
        }

        private static string Hex(Color c)
        {
            try
            {
                if (c == null || !c.IsValid) return null;
                return "#" + c.Red.ToString("x2") + c.Green.ToString("x2") + c.Blue.ToString("x2");
            }
            catch { return null; }
        }

        private static JArray Vec(Vec3 v) { return new JArray(Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6)); }
        private static long TemplateId(View v) { try { var id = v.ViewTemplateId; return id == null ? -1 : id.Value; } catch { return -1; } }
        private static void Inc(Dictionary<int, int> d, int k) { int n; d.TryGetValue(k, out n); d[k] = n + 1; }
        private static int Get(Dictionary<int, int> d, int k) { int n; d.TryGetValue(k, out n); return n; }

        private static double PolyLen(double[] p)
        {
            double s = 0;
            for (int i = 0; i + 3 < p.Length; i += 2) s += Math.Sqrt((p[i + 2] - p[i]) * (p[i + 2] - p[i]) + (p[i + 3] - p[i + 1]) * (p[i + 3] - p[i + 1]));
            return s;
        }
    }
}
