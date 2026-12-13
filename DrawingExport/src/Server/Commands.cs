using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Export;

namespace RevitDrawingExport.Server
{
    public sealed class CommandRequest
    {
        public string CommandName { get; set; }
        public JObject Parameters { get; set; }
        public string RequestId { get; set; }
    }

    public sealed class CommandResponse
    {
        public bool Success { get; set; }
        public object Data { get; set; }
        public string Error { get; set; }
        public string RequestId { get; set; }
    }

    /// <summary>所有指令都在 Revit 主執行緒（ExternalEvent）執行。</summary>
    public static class CommandRouter
    {
        public const string Version = "0.7.22";

        public static CommandResponse Execute(UIApplication app, CommandRequest req)
        {
            var resp = new CommandResponse { RequestId = req.RequestId };
            try
            {
                var p = req.Parameters ?? new JObject();
                switch ((req.CommandName ?? "").Trim().ToLowerInvariant())
                {
                    case "ping": resp.Data = Ping(app); break;
                    case "list_sheets": resp.Data = ListSheets(app); break;
                    case "export_view_2d":
                        {
                            resp.Data = ExportView2D(app, p);
                            // 0.7.5：暫存視圖沒確實 RollBack（或元件數變了）＝文件可能殘留，指令回 Success=false，Data 仍附完整結果供診斷
                            var ej = JObject.FromObject(resp.Data);
                            resp.Data = ej;
                            JToken rb;
                            if (ej.TryGetValue("rolledBack", out rb) && rb.Type == JTokenType.Boolean && !rb.Value<bool>())
                            {
                                resp.Success = false;
                                resp.Error = ej["viewRangeOverride"] != null
                                    ? "export_view_2d：暫改的 View Range 未確認復原（RollBack 失敗、View Range／視圖樣板與原值不同或模型元件數改變），文件的視圖設定可能被改動；詳見 data.warnings、data.viewRangeOverride"
                                    : "export_view_2d：暫存視圖未確認復原（RollBack 失敗或模型元件數改變），文件可能殘留暫存視圖；詳見 data.warnings";
                                return resp;
                            }
                            break;
                        }
                    case "inspect_elements": resp.Data = InspectElements(app, p); break;
                    case "export_family_symbols": resp.Data = ExportFamilySymbols(app, p); break;
                    case "probe_plan_regions":
                        {
                            resp.Data = ProbePlanRegions(app, p);
                            // 0.7.3：探針沒復原乾淨（RollBack 失敗或元件數變了）＝ ok=false，指令回 Success=false 並帶錯誤，Data 仍附完整結果供診斷
                            var pj = JObject.FromObject(resp.Data);
                            resp.Data = pj;
                            JToken okTok;
                            if (pj.TryGetValue("ok", out okTok) && okTok.Type == JTokenType.Boolean && !okTok.Value<bool>())
                            {
                                resp.Success = false;
                                resp.Error = "probe_plan_regions：" + (pj["error"] != null ? pj["error"].ToString() : "探針未確認復原");
                                return resp;
                            }
                            break;
                        }
                    case "export_styles": resp.Data = ExportStyles(app, p); break;
                    case "export_cut_patterns": resp.Data = ExportCutPatterns(app, p); break;
                    case "export_grids": resp.Data = ExportGrids(app, p); break;
                    case "export_levels": resp.Data = ExportLevels(app, p); break;
                    case "export_tags": resp.Data = ExportTags(app, p); break;
                    case "export_dimensions": resp.Data = ExportDimensions(app, p); break;
                    case "export_view_markers": resp.Data = ExportViewMarkers(app, p); break;
                    case "export_tag_symbols": resp.Data = ExportTagSymbols(app, p); break;
                    case "export_detail_lines": resp.Data = ExportDetailLines(app, p); break;
                    case "probe_line_weights":
                        {
                            resp.Data = ProbeLineWeights(app, p);
                            // 0.7.6：沒量到線寬、或暫存視圖沒復原乾淨＝ ok=false，指令回 Success=false，Data 仍附完整結果供診斷
                            var lj = JObject.FromObject(resp.Data);
                            resp.Data = lj;
                            JToken lok;
                            if (lj.TryGetValue("ok", out lok) && lok.Type == JTokenType.Boolean && !lok.Value<bool>())
                            {
                                resp.Success = false;
                                resp.Error = "probe_line_weights：" + (lj["error"] != null && lj["error"].Type != JTokenType.Null ? lj["error"].ToString() : "未量到線寬或未確認復原");
                                return resp;
                            }
                            break;
                        }
                    case "export_sheet_2d":
                        // D4 預留：整張圖紙匯出。目前建議做法＝list_sheets 取每個視埠的 viewId，逐一 export_view_2d，
                        // 網頁依 sheetBox 組合。CustomExporter 能否直接對 ViewSheet 執行尚未實測（見 docs/schema.md）。
                        resp.Error = "export_sheet_2d 尚未實作（D4）。請用 list_sheets 取視埠，逐一 export_view_2d。";
                        return resp;
                    default:
                        resp.Error = "未知指令：" + req.CommandName + "（可用：ping, list_sheets, export_view_2d, export_styles, export_cut_patterns, export_grids, export_levels, export_tags, export_dimensions, export_view_markers, probe_line_weights, inspect_elements, export_family_symbols, probe_plan_regions）";
                        return resp;
                }
                resp.Success = true;
            }
            catch (Exception ex)
            {
                resp.Success = false;
                resp.Error = ex.GetType().Name + ": " + ex.Message;
                Log.Error("指令失敗 " + req.CommandName, ex);
            }
            return resp;
        }

        private static Document RequireDoc(UIApplication app)
        {
            var doc = app.ActiveUIDocument != null ? app.ActiveUIDocument.Document : null;
            if (doc == null) throw new InvalidOperationException("沒有開啟的文件");
            return doc;
        }

        private static object Ping(UIApplication app)
        {
            string title = null;
            try { title = app.ActiveUIDocument != null ? app.ActiveUIDocument.Document.Title : null; } catch { }
            return new
            {
                pong = true,
                exporter = "RevitDrawingExport",
                version = Version,
                schemaVersion = Core.SchemaInfo.Version,
                revit = app.Application.VersionNumber,
                revitBuild = app.Application.VersionBuild,
                document = title,
                time = DateTime.UtcNow.ToString("o"),
            };
        }

        private static string ViewTypeOf(View v) { try { return v.ViewType.ToString(); } catch { return null; } }

        private static object ListSheets(UIApplication app)
        {
            var doc = RequireDoc(app);
            var sheets = new List<object>();
            var col = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase);
            foreach (var sh in col)
            {
                var vps = new List<object>();
                foreach (var vpId in sh.GetAllViewports())
                {
                    var vp = doc.GetElement(vpId) as Viewport;
                    if (vp == null) continue;
                    var view = doc.GetElement(vp.ViewId) as View;
                    object box = null;
                    try
                    {
                        var o = vp.GetBoxOutline(); var c = vp.GetBoxCenter();
                        box = new
                        {
                            center = new[] { c.X, c.Y, c.Z },
                            min = new[] { o.MinimumPoint.X, o.MinimumPoint.Y },
                            max = new[] { o.MaximumPoint.X, o.MaximumPoint.Y },
                        };
                    }
                    catch { }
                    vps.Add(new
                    {
                        viewportId = vpId.Value,
                        viewId = vp.ViewId.Value,
                        viewUniqueId = view != null ? view.UniqueId : null,
                        viewName = view != null ? view.Name : null,
                        viewType = view != null ? ViewTypeOf(view) : null,
                        scale = view != null ? SafeScale(view) : 0,
                        sheetBox = box,
                    });
                }
                sheets.Add(new
                {
                    sheetNumber = sh.SheetNumber,
                    name = sh.Name,
                    uniqueId = sh.UniqueId,
                    id = sh.Id.Value,
                    isPlaceholder = sh.IsPlaceholder,
                    viewports = vps,
                });
            }
            return new { document = doc.Title, count = sheets.Count, sheets };
        }

        private static int SafeScale(View v) { try { return v.Scale; } catch { return 0; } }

        private static View ResolveView(Document doc, JObject p)
        {
            View v = null;
            JToken t;
            if (p.TryGetValue("viewId", out t) && t.Type != JTokenType.Null)
                v = doc.GetElement(new ElementId(t.Value<long>())) as View;
            else if ((p.TryGetValue("viewUniqueId", out t) || p.TryGetValue("uniqueId", out t)) && t.Type != JTokenType.Null)
                v = doc.GetElement(t.Value<string>()) as View;
            else throw new ArgumentException("需要 viewId 或 viewUniqueId");
            if (v == null) throw new ArgumentException("找不到視圖");
            if (v.IsTemplate) throw new ArgumentException("視圖樣板不可匯出");
            return v;
        }

        /// <summary>
        /// 0.5.0 唯讀：viewId（或 viewUniqueId）＋ elementIds（long 陣列）或 elementUniqueIds（字串陣列）；
        /// 選用 includeParams（預設 true）、includeTypeParams（預設 false）、outPath（.json，有給就寫檔、回傳只含摘要）。
        /// </summary>
        private static object InspectElements(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var ids = new List<ElementId>();
            JToken t;
            if (p.TryGetValue("elementIds", out t) && t is JArray a1)
                foreach (var x in a1) ids.Add(new ElementId(x.Value<long>()));
            if (p.TryGetValue("elementUniqueIds", out t) && t is JArray a2)
                foreach (var x in a2) { var e = doc.GetElement(x.Value<string>()); if (e != null) ids.Add(e.Id); }
            bool inclParams = !p.TryGetValue("includeParams", out t) || t.Value<bool>();
            bool inclType = p.TryGetValue("includeTypeParams", out t) && t.Value<bool>();
            var result = ElementInspector.Inspect(doc, view, ids, inclParams, inclType);
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, Newtonsoft.Json.JsonConvert.SerializeObject(result, Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            return new { outPath, bytes = new FileInfo(outPath).Length, elements = ids.Count };
        }

        /// <summary>
        /// 0.6.0 唯讀：viewId（或 viewUniqueId，平面視圖）＋ outPath（絕對路徑 .json；另寫 &lt;stem&gt;_symbols.json／&lt;stem&gt;_instances.json）；
        /// 選用 categories（字串陣列，類別名或 BuiltInCategory 名）、includeLinks（預設 true）、includeHiddenSubcategories（預設 false）、tolMm（預設 1）。
        /// </summary>
        private static object ExportFamilySymbols(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) throw new ArgumentException("需要 outPath");
            if (!Path.IsPathRooted(outPath)) throw new ArgumentException("outPath 必須是絕對路徑");
            if (!outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("outPath 副檔名必須是 .json");
            var opt = new SymbolExportOptions();
            JToken t;
            if (p.TryGetValue("categories", out t) && t.Type != JTokenType.Null)
            {
                opt.Categories = new HashSet<string>();
                if (t is JArray ca) { foreach (var c in ca) opt.Categories.Add(c.Value<string>().Trim().ToLowerInvariant()); }
                else opt.Categories.Add(t.Value<string>().Trim().ToLowerInvariant());
                if (opt.Categories.Count == 0) opt.Categories = null;
            }
            // 0.7.22：scope＝"view"（預設，視圖內可見的實例）｜"model"（模型中所有族群實例，含所有已載入連結實例；viewId 仍要給，只當符號線的 Options.View）
            if (p.TryGetValue("scope", out t) && t.Type != JTokenType.Null)
            {
                string sc = (t.Value<string>() ?? "").Trim().ToLowerInvariant();
                if (sc != "view" && sc != "model") throw new ArgumentException("scope 必須是 \"view\"（預設）或 \"model\"");
                opt.Scope = sc;
            }
            if (p.TryGetValue("includeLinks", out t) && t.Type != JTokenType.Null) opt.IncludeLinks = t.Value<bool>();
            if (p.TryGetValue("includeHiddenSubcategories", out t) && t.Type != JTokenType.Null) opt.IncludeHiddenSubcategories = t.Value<bool>();
            if (p.TryGetValue("tolMm", out t) && t.Type != JTokenType.Null) opt.TolMm = t.Value<double>();
            // 0.7.2：實體輪廓預設開啟、只對門＋衛浴。includeSolidFootprints:false＝全關；includeSolidFootprints:true 且沒給 solidFootprintCategories＝全部類別（0.7.1 行為）；
            // solidFootprintCategories＝BuiltInCategory 名陣列（空陣列＝全關）、或字串 "all"（全部類別）／"default"（門＋衛浴）。
            bool footprintsExplicitTrue = false;
            if (p.TryGetValue("includeSolidFootprints", out t) && t.Type != JTokenType.Null) { opt.IncludeSolidFootprints = t.Value<bool>(); footprintsExplicitTrue = opt.IncludeSolidFootprints; }
            if (p.TryGetValue("solidFootprintCategories", out t) && t.Type != JTokenType.Null)
            {
                if (t is JArray sa)
                {
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var x in sa) { var sx = x.Value<string>(); if (!string.IsNullOrWhiteSpace(sx)) set.Add(sx.Trim()); }
                    if (set.Count == 0) opt.IncludeSolidFootprints = false; else { opt.SolidFootprintCategories = set; opt.IncludeSolidFootprints = true; }
                }
                else if (string.Equals(t.Value<string>(), "all", StringComparison.OrdinalIgnoreCase)) { opt.SolidFootprintCategories = null; opt.IncludeSolidFootprints = true; }
                else if (!string.Equals(t.Value<string>(), "default", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("solidFootprintCategories 必須是 BuiltInCategory 名陣列、\"all\" 或 \"default\"");
            }
            else if (footprintsExplicitTrue) opt.SolidFootprintCategories = null;
            // 0.7.2：planRegionRanges＝[{id, cutFt, bottomFt}]（絕對高程英呎；也接受 cut／bottom 欄名），通常取自 probe_plan_regions 的 regions[].bestGuess
            if (p.TryGetValue("planRegionRanges", out t) && t is JArray pr)
            {
                foreach (var x in pr)
                {
                    var xo = x as JObject; if (xo == null) continue;
                    JToken ti = xo["id"] ?? xo["regionId"], tc = xo["cutFt"] ?? xo["cut"], tb = xo["bottomFt"] ?? xo["bottom"];
                    if (ti == null || tc == null || tb == null) throw new ArgumentException("planRegionRanges 每項需要 id、cutFt、bottomFt");
                    opt.PlanRegionRanges.Add(new RegionRangeSpec { Id = ti.Value<long>(), CutFt = tc.Value<double>(), BottomFt = tb.Value<double>() });
                }
            }
            if (p.TryGetValue("diagCurves", out t) && t.Type != JTokenType.Null) opt.DiagCurves = t.Value<bool>();
            // 0.7.13：沒有任何曲線的實體族群實例（家具、燈具、設備、柱…）也取實體平面輪廓（預設 false，行為同 0.7.12）
            // 0.7.14：footprintCategories＝類別名陣列（BuiltInCategory 名或顯示名，如 ["Furniture","Specialty Equipment"]）→ 只對這些類別開啟（並自動開啟本功能）；
            // 字串 "all"＝全部類別；空陣列＝關閉。舊布林值 footprintForNoCurves:true（沒給 footprintCategories）＝全部類別（相容）；footprintForNoCurves:false 一律關閉。
            bool? fpFlag = null;
            if (p.TryGetValue("footprintForNoCurves", out t) && t.Type != JTokenType.Null) fpFlag = t.Value<bool>();
            if (p.TryGetValue("footprintCategories", out t) && t.Type != JTokenType.Null)
            {
                if (t is JArray fa)
                {
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var x in fa) { var sx = x.Value<string>(); if (!string.IsNullOrWhiteSpace(sx)) set.Add(sx.Trim()); }
                    // 0.7.15：未知類別名直接報錯（0.7.14 實機：命令列把 "Specialty Equipment" 拆壞成 'Equipment"'，靜默沒有任何類別符合）
                    var unknown = Core.FootprintCategoryMath.Unknown(set, Enum.GetNames(typeof(Autodesk.Revit.DB.BuiltInCategory)));
                    if (unknown.Count > 0) throw new ArgumentException("footprintCategories 有不認得的類別名：" + string.Join("、", unknown.Select(u => "'" + u + "'")) + "；請用 BuiltInCategory 名（OST_Furniture、OST_SpecialityEquipment）或英文顯示名（Furniture、Specialty Equipment），不分大小寫");
                    if (set.Count > 0) { opt.FootprintNoCurveCategories = set; opt.FootprintForNoCurves = true; }
                    else opt.FootprintForNoCurves = false;
                }
                else if (string.Equals(t.Value<string>(), "all", StringComparison.OrdinalIgnoreCase)) { opt.FootprintNoCurveCategories = null; opt.FootprintForNoCurves = true; }
                else throw new ArgumentException("footprintCategories 必須是類別名陣列（例 [\"Furniture\",\"Specialty Equipment\"]）或 \"all\"");
                if (fpFlag == false) opt.FootprintForNoCurves = false;
            }
            else if (fpFlag.HasValue) { opt.FootprintForNoCurves = fpFlag.Value; opt.FootprintNoCurveCategories = null; }
            // 0.7.1：dropAboveCutCategories＝BuiltInCategory 名陣列（預設 ["OST_Planting"]；給空陣列＝不過濾）
            if (p.TryGetValue("dropAboveCutCategories", out t) && t is JArray da)
            {
                opt.DropAboveCutCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var x in da) opt.DropAboveCutCategories.Add(x.Value<string>().Trim());
            }
            return SymbolExporter.Export(doc, view, opt, outPath);
        }

        private static ProbeOptions ParseProbeOptions(JObject p)
        {
            var po = new ProbeOptions();
            JToken t;
            if (p.TryGetValue("stepFt", out t) && t.Type != JTokenType.Null) po.StepFt = t.Value<double>();
            if (p.TryGetValue("fineStepFt", out t) && t.Type != JTokenType.Null) po.FineStepFt = t.Value<double>();
            if (p.TryGetValue("zMinFt", out t) && t.Type != JTokenType.Null) po.ZMinFt = t.Value<double>();
            if (p.TryGetValue("zMaxFt", out t) && t.Type != JTokenType.Null) po.ZMaxFt = t.Value<double>();
            if (p.TryGetValue("coarseOnly", out t) && t.Type != JTokenType.Null) po.CoarseOnly = t.Value<bool>();
            if (p.TryGetValue("regionIds", out t) && t is JArray ra && ra.Count > 0)
            {
                po.OnlyRegions = new HashSet<long>();
                foreach (var x in ra) po.OnlyRegions.Add(x.Value<long>());
            }
            if (p.TryGetValue("probeKind", out t) && t.Type != JTokenType.Null) po.ProbeKind = t.Value<string>();
            if (p.TryGetValue("maxSeconds", out t) && t.Type != JTokenType.Null) po.MaxSeconds = t.Value<double>();
            if (p.TryGetValue("maxProbes", out t) && t.Type != JTokenType.Null) po.MaxProbes = t.Value<int>();
            if (p.TryGetValue("batchPerSite", out t) && t.Type != JTokenType.Null) po.BatchPerSite = t.Value<int>();
            if (p.TryGetValue("hideBlockers", out t) && t.Type != JTokenType.Null) po.HideBlockers = t.Value<bool>();
            if (p.TryGetValue("widenScanFt", out t) && t.Type != JTokenType.Null) po.WidenScanFt = t.Value<double>();
            if (po.WidenScanFt < 0 || po.WidenScanFt > 200) throw new ArgumentException("widenScanFt 必須在 0–200 英呎之間（0＝不擴）");
            if (po.StepFt < 0.02 || po.FineStepFt < 0.005) throw new ArgumentException("stepFt／fineStepFt 太小（最小 0.02／0.005 英呎）");
            if (po.MaxSeconds < 10 || po.MaxSeconds > 3600) throw new ArgumentException("maxSeconds 必須在 10–3600 之間");
            if (po.MaxProbes < 10) throw new ArgumentException("maxProbes 太小（最小 10）");
            if (po.BatchPerSite < 1 || po.BatchPerSite > 100) throw new ArgumentException("batchPerSite 必須在 1–100 之間");
            return po;
        }

        /// <summary>
        /// 0.7.0：viewId（平面視圖）、outPath（選用，.json；有給就寫完整結果、回傳摘要）、選用 stepFt（預設 0.25）、fineStepFt（預設 1/32）、
        /// zMinFt／zMaxFt（絕對高程，預設標高 −2／+14）、coarseOnly、regionIds（只探這些 Plan Region）。
        /// 0.7.1 新增：probeKind（auto｜directshape｜wall，預設 auto）、maxSeconds（預設 300）、maxProbes（預設 1000）、batchPerSite（預設 12）。
        /// 在 TransactionGroup 內放臨時探針元件，結束一定 RollBack（回傳 modelElementCount 對照前後數量）。見 PlanRegionProbe。
        /// </summary>
        private static object ProbePlanRegions(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var po = ParseProbeOptions(p);
            var result = PlanRegionProbe.Run(doc, view, po);
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, Newtonsoft.Json.JsonConvert.SerializeObject(result, Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            var jo = Newtonsoft.Json.Linq.JObject.FromObject(result);
            jo.Remove("sites");
            jo["outPath"] = outPath; jo["bytes"] = new FileInfo(outPath).Length;
            return jo;
        }

        /// <summary>
        /// 0.7.6 唯讀：物件樣式、線型定義、填充圖樣定義、材料、該視圖的類別／過濾器／元件層級覆寫。
        /// 選用 viewId／viewUniqueId（沒給＝只匯出文件層級的規則，不含視圖覆寫）；outPath（絕對路徑 .json，有給就寫檔、回傳摘要）；
        /// includeElementOverrides（預設 true）、maxElementOverrides（預設 3000）、includeAllMaterials（預設 false）。
        /// </summary>
        private static object ExportStyles(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            View view = null;
            JToken t;
            if ((p.TryGetValue("viewId", out t) || p.TryGetValue("viewUniqueId", out t) || p.TryGetValue("uniqueId", out t)) && t.Type != JTokenType.Null)
                view = ResolveView(doc, p);
            var opt = new StyleExportOptions();
            if (p.TryGetValue("includeElementOverrides", out t) && t.Type != JTokenType.Null) opt.IncludeElementOverrides = t.Value<bool>();
            if (p.TryGetValue("maxElementOverrides", out t) && t.Type != JTokenType.Null) opt.MaxElementOverrides = Math.Max(0, t.Value<int>());
            if (p.TryGetValue("includeAllMaterials", out t) && t.Type != JTokenType.Null) opt.IncludeAllMaterials = t.Value<bool>();
            var sw = Stopwatch.StartNew();
            var result = StyleExporter.Export(doc, view, opt);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, result.ToString(Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            var summary = new JObject
            {
                ["outPath"] = outPath, ["bytes"] = new FileInfo(outPath).Length,
                ["stats"] = result["stats"], ["view"] = result["view"],
                ["elementOverrides"] = result["elementOverrides"] != null
                    ? new JObject { ["scanned"] = result["elementOverrides"]["scanned"], ["total"] = result["elementOverrides"]["total"], ["byField"] = result["elementOverrides"]["byField"], ["byCategory"] = result["elementOverrides"]["byCategory"] }
                    : null,
                ["lineWeightTable"] = result["lineWeightTable"],
                ["warnings"] = result["warnings"], ["elapsedMs"] = result["elapsedMs"],
            };
            return summary;
        }

        /// <summary>
        /// 0.7.17 唯讀：視圖內被剖切元件的切面填充圖樣（逐層材料、覆寫、解析結果、FillPattern 線族定義與對齊基準）。必填 viewId（或 viewUniqueId）；
        /// 選用 elementIds（只輸出這些元件 id）、maxElements（預設 5000）、outPath（絕對路徑 .json，有給就寫檔並回傳摘要）。
        /// 內部會跑一次與 export_view_2d 相同的匯出（不寫檔、不改文件）找出 cls＝cut 的元件。
        /// </summary>
        private static object ExportCutPatterns(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var opt = new CutPatternOptions();
            JToken t;
            if (p.TryGetValue("elementIds", out t) && t.Type == JTokenType.Array)
                opt.OnlyElementIds = new HashSet<long>(t.Select(x => x.Value<long>()));
            if (p.TryGetValue("maxElements", out t) && t.Type != JTokenType.Null) opt.MaxElements = Math.Max(0, t.Value<int>());
            var sw = Stopwatch.StartNew();
            var result = CutPatternExporter.Export(doc, view, new ExportOptionsEx(), opt);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, result.ToString(Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            return new JObject
            {
                ["outPath"] = outPath, ["bytes"] = new FileInfo(outPath).Length,
                ["view"] = result["view"], ["stats"] = result["stats"], ["warnings"] = result["warnings"], ["elapsedMs"] = result["elapsedMs"],
            };
        }

        /// <summary>
        /// 0.7.7 唯讀：軸線（Grid）定義，輸出格式＝網頁端 GridsFile（drawing2d-grids）。必填 viewId（或 viewUniqueId）；
        /// 選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）、includeHidden（預設 false，連此視圖看不到的 Grid 也輸出）、includeTypeParams（預設 true）。
        /// </summary>
        private static object ExportGrids(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var opt = new GridExportOptions();
            JToken t;
            if (p.TryGetValue("includeHidden", out t) && t.Type != JTokenType.Null) opt.IncludeHidden = t.Value<bool>();
            if (p.TryGetValue("includeTypeParams", out t) && t.Type != JTokenType.Null) opt.IncludeTypeParams = t.Value<bool>();
            var sw = Stopwatch.StartNew();
            var result = GridExporter.Export(doc, view, opt);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, result.ToString(Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            return new JObject
            {
                ["outPath"] = outPath, ["bytes"] = new FileInfo(outPath).Length,
                ["stats"] = result["stats"], ["head"] = result["head"], ["view"] = result["view"],
                ["notes"] = result["notes"], ["warnings"] = result["warnings"], ["elapsedMs"] = result["elapsedMs"],
            };
        }

        /// <summary>
        /// 0.7.21 唯讀：樓層線（Level）定義——剖面／立面視圖看到的 Level 線、標頭符號、文字、樣式。必填 viewId（或 viewUniqueId）；
        /// 選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）、includeHidden（預設 false）、includeTypeParams（預設 true）。
        /// </summary>
        private static object ExportLevels(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var opt = new LevelExportOptions();
            JToken t;
            if (p.TryGetValue("includeHidden", out t) && t.Type != JTokenType.Null) opt.IncludeHidden = t.Value<bool>();
            if (p.TryGetValue("includeTypeParams", out t) && t.Type != JTokenType.Null) opt.IncludeTypeParams = t.Value<bool>();
            var sw = Stopwatch.StartNew();
            var result = LevelExporter.Export(doc, view, opt);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, result.ToString(Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            return new JObject
            {
                ["outPath"] = outPath, ["bytes"] = new FileInfo(outPath).Length,
                ["stats"] = result["stats"], ["head"] = result["head"], ["view"] = result["view"],
                ["notes"] = result["notes"], ["warnings"] = result["warnings"], ["elapsedMs"] = result["elapsedMs"],
            };
        }

        /// <summary>0.7.9 唯讀：標籤定義（IndependentTag／RoomTag／AreaTag／SpaceTag）。必填 viewId（或 viewUniqueId）；選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）。</summary>
        private static object ExportTags(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var sw = Stopwatch.StartNew();
            var result = TagExporter.Export(doc, view);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            return WriteAnnotationResult(p, result);
        }

        /// <summary>0.7.9 唯讀：尺寸定義（Dimension／DimensionSegment／Reference／DimensionType）。必填 viewId（或 viewUniqueId）；選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）。</summary>
        private static object ExportDimensions(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var sw = Stopwatch.StartNew();
            var result = DimensionExporter.Export(doc, view);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            return WriteAnnotationResult(p, result);
        }

        /// <summary>0.7.11 唯讀：視圖標記（剖面線、立面標記、詳圖／放大平面框）。必填 viewId（或 viewUniqueId）；選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）。</summary>
        private static object ExportViewMarkers(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var sw = Stopwatch.StartNew();
            var result = ViewMarkerExporter.Export(doc, view);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            return WriteAnnotationResult(p, result);
        }

        /// <summary>
        /// 0.7.13 唯讀：標籤族群符號（Window／Door／Room／Wall Tags 的框、菱形、長圓角的線與填充，標籤本地座標）＋每個標籤實例的變換。必填 viewId（或 viewUniqueId）；
        /// 選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）、tolMm（預設 2）、consensusFrac（預設 0.6）、probeApiGeometry（預設 true）。
        /// </summary>
        private static object ExportTagSymbols(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var opt = new TagSymbolOptions();
            JToken t;
            if (p.TryGetValue("tolMm", out t) && t.Type != JTokenType.Null) opt.TolMm = t.Value<double>();
            if (p.TryGetValue("consensusFrac", out t) && t.Type != JTokenType.Null) opt.ConsensusFrac = t.Value<double>();
            if (p.TryGetValue("probeApiGeometry", out t) && t.Type != JTokenType.Null) opt.ProbeApiGeometry = t.Value<bool>();
            var sw = Stopwatch.StartNew();
            var result = TagSymbolExporter.Export(doc, view, opt);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            return WriteAnnotationResult(p, result);
        }

        /// <summary>
        /// 0.7.13 唯讀：視圖專屬詳圖線（DetailCurve）、詳圖組件、選用 Filled Region 邊界。必填 viewId（或 viewUniqueId）；
        /// 選用 outPath（絕對路徑 .json，有給就寫檔、回傳摘要）、includeDetailComponents（預設 true）、includeFilledRegions（預設 false）、includeDrawn（預設 true，跑一次 2D 匯出取逐線線寬並對帳）。
        /// </summary>
        private static object ExportDetailLines(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            var opt = new DetailLineOptions();
            JToken t;
            if (p.TryGetValue("includeDetailComponents", out t) && t.Type != JTokenType.Null) opt.IncludeDetailComponents = t.Value<bool>();
            if (p.TryGetValue("includeFilledRegions", out t) && t.Type != JTokenType.Null) opt.IncludeFilledRegions = t.Value<bool>();
            if (p.TryGetValue("includeDrawn", out t) && t.Type != JTokenType.Null) opt.IncludeDrawn = t.Value<bool>();
            var sw = Stopwatch.StartNew();
            var result = DetailLineExporter.Export(doc, view, opt);
            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            return WriteAnnotationResult(p, result);
        }

        /// <summary>export_tags／export_dimensions／export_view_markers 共用：沒給 outPath 回完整 JSON；有給就寫檔（UTF-8 無 BOM）並回傳摘要。</summary>
        private static object WriteAnnotationResult(JObject p, JObject result)
        {
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, result.ToString(Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            return new JObject
            {
                ["outPath"] = outPath, ["bytes"] = new FileInfo(outPath).Length,
                ["stats"] = result["stats"], ["view"] = result["view"],
                ["notes"] = result["notes"], ["warnings"] = result["warnings"], ["elapsedMs"] = result["elapsedMs"],
            };
        }

        /// <summary>
        /// 0.7.6：線寬校準（臨時修改後一定 RollBack）。選用 viewId（讀其比例當預設比例之一）、scales（整數陣列，預設＝來源視圖比例＋50／100／200，最多 8 個）、
        /// pens（1–16，預設全部）、kind（auto｜drafting｜plan）、outPath（.json，有給就寫完整結果、回傳摘要）。
        /// </summary>
        private static object ProbeLineWeights(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            View view = null;
            JToken t;
            if ((p.TryGetValue("viewId", out t) || p.TryGetValue("viewUniqueId", out t) || p.TryGetValue("uniqueId", out t)) && t.Type != JTokenType.Null)
                view = ResolveView(doc, p);
            var o = new LineWeightProbeOptions();
            if (p.TryGetValue("pens", out t) && t is JArray pa) o.Pens = Core.LineWeightMath.NormalizePens(pa.Select(x => x.Value<int>()));
            var scales = new List<int>();
            if (p.TryGetValue("scales", out t) && t is JArray sa) scales.AddRange(sa.Select(x => x.Value<int>()));
            else
            {
                if (view != null) { try { scales.Add(view.Scale); } catch { } }
                scales.AddRange(new[] { 50, 100, 200 });
            }
            o.Scales = Core.LineWeightMath.NormalizeScales(scales);
            if (o.Scales.Count == 0) throw new ArgumentException("scales 必須是 1–100000 的整數陣列");
            if (p.TryGetValue("kind", out t) && t.Type != JTokenType.Null)
            {
                var k = t.Value<string>().Trim().ToLowerInvariant();
                if (k != "auto" && k != "drafting" && k != "plan") throw new ArgumentException("kind 必須是 auto／drafting／plan");
                o.Kind = k;
            }
            var result = LineWeightProbe.Run(doc, view, o);
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) return result;
            if (!Path.IsPathRooted(outPath) || !outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("outPath 必須是絕對路徑且副檔名 .json");
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, result.ToString(Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
            var jo = (JObject)result.DeepClone();
            jo.Remove("samples");
            jo["outPath"] = outPath; jo["bytes"] = new FileInfo(outPath).Length;
            return jo;
        }

        private static double? Nn(double d) { return double.IsNaN(d) || double.IsInfinity(d) ? (double?)null : Math.Round(d, 6); }
        private static double[] Arr(Core.Vec3 v) { return new[] { Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6) }; }

        private static object SectionBoxJson(Core.SectionBoxRec s)
        {
            if (s == null) return null;
            return new
            {
                origin = Arr(s.Origin), right = Arr(s.Right), up = Arr(s.Up), viewDir = Arr(s.ViewDir),
                min = new[] { s.MinX, s.MinY, s.MinZ }, max = new[] { s.MaxX, s.MaxY, s.MaxZ },
                farClipMode = s.FarClipMode, farClipOffsetFt = s.HasFarClip ? (double?)s.FarClipOffsetFt : null,
            };
        }

        /// <summary>0.7.3：指令回應用的剖面覆寫報告（NaN 一律轉 null，避免回出非法 JSON 的 NaN）；輸出檔的版本在 DrawingJsonWriter。</summary>
        private static object SectionOverrideJson(Core.SectionOverrideRec so)
        {
            if (so == null) return null;
            return new
            {
                mode = so.Mode, rolledBack = so.RolledBack, viewFamilyTypeUsed = so.ViewFamilyTypeUsed, typeFallback = so.TypeFallback, requested = so.RequestedJson,
                originMatches = so.OriginMatches, viewDirMatches = so.ViewDirMatches, farClipMatches = so.FarClipMatches,
                originDeltaMm = Nn(so.OriginRequestedDeltaMm), viewDirDot = Nn(so.ViewDirDot), shiftAlongSourceViewDirFt = Nn(so.ShiftAlongSourceViewDirFt),
                farClipDepthFt = Nn(so.FarClipDepthFt), farClipDepthRequestedFt = Nn(so.FarClipDepthRequestedFt),
                templateApplied = so.TemplateApplied != 0, hiddenElementsCopied = so.HiddenElementsCopied, hiddenElementsScanned = so.HiddenElementsScanned, hiddenScanTimedOut = so.HiddenScanTimedOut,
                source = SectionBoxJson(so.Source), applied = SectionBoxJson(so.Applied), notes = so.Notes,
            };
        }

        private static object ExportView2D(UIApplication app, JObject p)
        {
            var doc = RequireDoc(app);
            var view = ResolveView(doc, p);
            string outPath = (string)p["outPath"];
            if (string.IsNullOrWhiteSpace(outPath)) throw new ArgumentException("需要 outPath");
            if (!Path.IsPathRooted(outPath)) throw new ArgumentException("outPath 必須是絕對路徑");
            if (!outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("outPath 副檔名必須是 .json");

            var opt = new ExportOptionsEx();
            JToken t;
            if (p.TryGetValue("selfTessellate", out t)) opt.SelfTessellate = t.Value<bool>();
            if (p.TryGetValue("arcTolerance", out t)) opt.ArcTolerance = t.Value<double>();
            if (p.TryGetValue("includeGeometricObjects", out t)) opt.IncludeGeometricObjects = t.Value<bool>();
            if (p.TryGetValue("includeAnnotations", out t)) opt.IncludeAnnotations = t.Value<bool>();
            if (p.TryGetValue("includePatternLines", out t)) opt.IncludePatternLines = t.Value<bool>();
            if (p.TryGetValue("includeFaces", out t)) opt.IncludeFaces = t.Value<bool>();
            if (p.TryGetValue("forceDisplayStyle", out t) && t.Type != JTokenType.Null) opt.ForceDisplayStyle = t.Value<string>();

            var sw = Stopwatch.StartNew();
            long bytes;
            var spec = ViewOverrideSpec.FromParams(p);
            // 0.7.0：probePlanRegions＝匯出後以探針法量各 Plan Region 實際 View Range，寫進 planRegions[].viewRangeProbed（不可與覆寫參數併用）
            bool probe = p.TryGetValue("probePlanRegions", out t) && t.Type != JTokenType.Null && t.Value<bool>();
            Action<Core.DrawingData> post = null;
            string probeNote = null;
            if (probe && spec != null && (spec.Any || spec.ViewRangeOverride != null)) probeNote = "probePlanRegions 不能與 viewRange／viewRangeOverride／section 覆寫併用，已略過";
            else if (probe && !(view is ViewPlan)) probeNote = "probePlanRegions 只支援平面視圖，已略過";
            else if (probe)
            {
                var po = ParseProbeOptions(p);
                post = d =>
                {
                    if (d.PlanRegions.Count == 0) { d.Stats.Warnings.Add("probePlanRegions：此視圖沒有 Plan Region，略過"); return; }
                    po.OnlyRegions = new HashSet<long>(d.PlanRegions.Where(x => x.Source == "host" && x.OwnerViewId == view.Id.Value).Select(x => x.Id));
                    var pr = PlanRegionProbe.Run(doc, view, po);
                    var res = PlanRegionProbe.RegionResults(pr);
                    foreach (var r in d.PlanRegions) { object o; if (res.TryGetValue(r.Id, out o)) r.ViewRangeProbed = o; }
                    var jo = Newtonsoft.Json.Linq.JObject.FromObject(pr);
                    if (jo["ok"] != null && jo["ok"].Type == Newtonsoft.Json.Linq.JTokenType.Boolean && !jo["ok"].Value<bool>())
                        d.Stats.Warnings.Add("probePlanRegions：探針未確認復原（ok=false）：" + (jo["error"] != null ? jo["error"].ToString() : "?"));
                    d.Stats.Warnings.Add("probePlanRegions：controlMatch=" + (jo["controlMatch"] != null ? jo["controlMatch"].ToString() : "?") + "，模型元件數不變=" + (jo["modelElementCount"] != null ? jo["modelElementCount"]["unchanged"].ToString() : "?"));
                };
            }
            var data = ViewExporter.Export(doc, view, opt, spec, outPath, out bytes, post);
            if (probeNote != null) data.Stats.Warnings.Add(probeNote);
            sw.Stop();
            var s = data.Stats;
            return new
            {
                outPath,
                bytes,
                schemaVersion = Core.SchemaInfo.Version,
                view = new { id = view.Id.Value, uniqueId = view.UniqueId, name = view.Name, viewType = data.View.ViewType, scale = data.View.Scale },
                elements = s.Elements,
                polylines = s.Polylines,
                segments = s.Segments,
                texts = s.Texts,
                fills = s.Fills,
                faceEdges = s.FaceEdges,
                errors = s.Errors,
                depthSpanFeet = s.MaxOffPlane,
                linesByCategory = s.LinesByCategory,
                linesByClass = s.LinesByClass,
                callbacks = s.Callbacks,
                errorSamples = s.ErrorSamples,
                warnings = s.Warnings,
                usedTempView = data.View.UsedTempView,
                rolledBack = data.View.RolledBack,
                tempViewSelfSkipped = data.View.TempViewSelfSkipped,
                overrideLog = data.View.OverrideLog,
                viewRange = data.View.ViewRange,
                viewRangeOriginal = data.View.ViewRangeOriginal,
                viewRangeOverride = data.View.ViewRangeOverride,
                viewRangeRestored = data.View.ViewRangeOverride != null ? data.View.ViewRangeOverride.Restored : null,
                planRegionsMode = data.View.ViewRangeOverride != null ? data.View.ViewRangeOverride.PlanRegionsMode : null,
                planRegionsRemoved = data.View.ViewRangeOverride != null ? (int?)data.View.ViewRangeOverride.RegionsRemoved.Count : null,
                planRegionsRestored = data.View.ViewRangeOverride != null ? data.View.ViewRangeOverride.RegionsRestored : null,
                sectionBox = data.View.Section,
                sectionOverride = SectionOverrideJson(data.View.SectionOverride),
                fillPatterns = data.FillPatterns.Count,
                planRegions = data.PlanRegions.Count,
                planRegionsFromLinks = data.PlanRegions.Count(x => x.Source == "link"),
                links = data.Links.Count,
                familyInstances = data.Elements.Count(x => x.Xform != null),
                elapsedMs = sw.ElapsedMilliseconds,
                exporterElapsedMs = s.ElapsedMs,
            };
        }
    }
}
