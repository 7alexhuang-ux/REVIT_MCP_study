using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    public sealed class GridExportOptions
    {
        /// <summary>true＝連此視圖看不到（類別隱藏、不在範圍）的 Grid 也輸出（visibleInView=false、沒有視圖內範圍）。</summary>
        public bool IncludeHidden;
        /// <summary>true（預設）＝每個 Grid 類型附全部類型參數（typeParams）。</summary>
        public bool IncludeTypeParams = true;
    }

    /// <summary>
    /// 0.7.7 唯讀 export_grids：把一張視圖裡的軸線（Grid）定義直接從模型匯出，供網頁端 grid-view.ts（GridsFile）渲染，
    /// 不必再從 export_view_2d 的答案線反推。不開交易、不改模型。
    /// 輸出格式＝網頁端 <c>GridsFile</c>（schema=drawing2d-grids、version=1、units=m、source.kind=plugin-export_grids），
    /// 另有額外欄位（leader、延伸狀態、多段軸線、viewPathUv、typeParams…）供比對與診斷，網頁端可忽略。
    /// 座標：<c>viewPath／modelPath／leader</c> 是 Revit 世界座標的 X、Y（公尺）；<c>viewPathUv</c> 是視圖座標（u 向右、v 向上，相對視圖原點，公尺）。
    /// </summary>
    public static class GridExporter
    {
        private const double FtToM = 0.3048;
        private const double FtToMm = 304.8;

        internal sealed class HeadInfo
        {
            public long TypeId;
            public string TypeName;
            public long SymbolId = -1;
            public string SymbolFamily, SymbolType;
            public double? RadiusMm, TextHeightFt;
            public string RadiusSource, TextHeightSource;
            public JArray SymbolParams = new JArray();
        }

        public static JObject Export(Document doc, View view, GridExportOptions opt)
        {
            var warnings = new List<string>();
            var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);

            var visibleIds = new HashSet<long>();
            try { foreach (var id in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).ToElementIds()) visibleIds.Add(id.Value); }
            catch (Exception ex) { warnings.Add("視圖內 Grid 列舉失敗：" + ex.GetType().Name + " " + ex.Message); }

            IEnumerable<Grid> src = opt.IncludeHidden
                ? new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>()
                : new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>();
            var grids = src.OrderBy(g => SafeName(g), StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id.Value).ToList();

            var heads = new Dictionary<long, HeadInfo>();
            var typeParamsDumped = new HashSet<long>();
            var typeInfos = new JArray();
            var arr = new JArray();
            int nPath = 0, nB0 = 0, nB1 = 0, nCurved = 0, nMulti = 0, nLeader = 0, n2d0 = 0, n2d1 = 0, nHidden = 0, nMixed = 0;

            foreach (var g in grids)
            {
                var o = new JObject { ["id"] = g.Id.Value, ["uniqueId"] = SafeUid(g), ["name"] = SafeName(g) };
                bool visible = visibleIds.Contains(g.Id.Value);
                o["visibleInView"] = visible;
                if (!visible) nHidden++;

                // ---- 類型與樣式 ----
                ElementType gt = null;
                try { var tid = g.GetTypeId(); if (tid != null && tid.Value > 0) gt = doc.GetElement(tid) as ElementType; } catch { }
                if (gt != null)
                {
                    o["typeId"] = gt.Id.Value; o["typeName"] = SafeName(gt);
                    var pmap = ParamMap(gt);
                    o["style"] = StyleFrom(doc, pmap);
                    if (typeParamsDumped.Add(gt.Id.Value))
                    {
                        var ti = new JObject { ["typeId"] = gt.Id.Value, ["typeName"] = SafeName(gt) };
                        if (opt.IncludeTypeParams) ti["typeParams"] = DumpParams(pmap);
                        var hi = ReadHead(doc, gt, pmap);
                        heads[gt.Id.Value] = hi;
                        ti["head"] = HeadJson(hi);
                        typeInfos.Add(ti);
                    }
                    HeadInfo h;
                    if (heads.TryGetValue(gt.Id.Value, out h)) o["head"] = HeadJson(h);
                }

                try { if (g.IsCurved) { o["isCurved"] = true; nCurved++; } } catch { }

                // ---- 模型範圍（Grid.Curve，3D extents，XY 投影） ----
                try
                {
                    var mc = g.Curve;
                    if (mc != null && mc.IsBound) o["modelPath"] = FlatXY(Pts(mc));
                }
                catch (Exception ex) { warnings.Add("Grid " + SafeName(g) + " 模型範圍讀取失敗：" + ex.Message); }

                // ---- 多段軸線 ----
                try
                {
                    var mid = MultiSegmentGrid.GetMultiSegementGridId(g);
                    if (mid != null && mid.Value > 0)
                    {
                        var ms = doc.GetElement(mid) as MultiSegmentGrid;
                        var mo = new JObject { ["id"] = mid.Value };
                        if (ms != null)
                        {
                            try { mo["text"] = ms.Text; } catch { }
                            try { mo["gridIds"] = new JArray(ms.GetGridIds().Select(x => (object)x.Value).ToArray()); } catch { }
                        }
                        o["multiSegment"] = mo; nMulti++;
                    }
                }
                catch { }

                // ---- 視圖內資訊（只有此視圖看得到才讀；GetCurvesInView 對看不到的會丟 ArgumentException） ----
                bool canShow = false;
                try { canShow = g.CanBeVisibleInView(view); } catch { }
                if (!canShow) { arr.Add(o); continue; }

                DatumExtentType e0 = DatumExtentType.Model, e1 = DatumExtentType.Model;
                bool extOk = true;
                try { e0 = g.GetDatumExtentTypeInView(DatumEnds.End0, view); e1 = g.GetDatumExtentTypeInView(DatumEnds.End1, view); }
                catch (Exception ex) { extOk = false; warnings.Add("Grid " + SafeName(g) + " 延伸狀態讀取失敗：" + ex.Message); }
                if (extOk)
                {
                    o["extentEnd0"] = e0.ToString(); o["extentEnd1"] = e1.ToString();
                    o["is2dEnd0"] = e0 == DatumExtentType.ViewSpecific; o["is2dEnd1"] = e1 == DatumExtentType.ViewSpecific;
                    if (e0 == DatumExtentType.ViewSpecific) n2d0++;
                    if (e1 == DatumExtentType.ViewSpecific) n2d1++;
                }

                var vsCurves = CurvesIn(g, DatumExtentType.ViewSpecific, view, warnings);
                var mdCurves = CurvesIn(g, DatumExtentType.Model, view, warnings);
                var vsPts = vsCurves.Count > 0 ? Pts(vsCurves[0]) : null;
                var mdPts = mdCurves.Count > 0 ? Pts(mdCurves[0]) : null;
                if (vsPts != null) o["viewSpecificPath"] = FlatXY(vsPts);
                if (mdPts != null) o["modelInViewPath"] = FlatXY(mdPts);
                o["viewCurveCount"] = Math.Max(vsCurves.Count, mdCurves.Count);

                // 實際顯示的範圍（0.7.8 修正）：一律取 GetCurvesInView(ViewSpecific)。
                // 0.7.7 依 GetDatumExtentTypeInView 兩端皆 Model 時取 Model 曲線，A101 L1 實測 16／16 條軸線畫出來的線（export_view_2d 的 seg）
                // ＝ViewSpecific 曲線，Model 曲線每端少 8 ft（2.4384 m），軸號圓因此推算位置差 8 ft（schema §27.5）。Model 曲線只在取不到 ViewSpecific 時當後備。
                List<XYZ> path = null; string kind = null;
                if (vsPts != null) { path = vsPts; kind = "ViewSpecific"; }
                else if (mdPts != null) { path = mdPts; kind = "Model(fallback)"; }
                if (extOk && e0 != e1) nMixed++;
                if (path != null)
                {
                    o["viewPath"] = FlatXY(path); o["viewPathUv"] = FlatUv(path, frame); o["viewPathKind"] = kind; nPath++;
                }

                // ---- 軸號圓是否顯示、引線 ----
                // 0.7.8：IsBubbleVisibleInView 只是「旗標」，類型沒有 Grid Head 符號（Symbol＝<none>，例：Dimension Reference 的 NE Corner）時圖面上沒有圓，
                // 所以 bubbleEnd0／1＝旗標且類型有符號；原始旗標另輸出 bubbleApiEnd0／1。
                bool hasHeadSymbol = o["head"] is JObject hj && hj["symbolId"] != null;
                bool? b0 = SafeBubble(g, DatumEnds.End0, view), b1 = SafeBubble(g, DatumEnds.End1, view);
                if (b0.HasValue) { o["bubbleApiEnd0"] = b0.Value; o["bubbleEnd0"] = b0.Value && hasHeadSymbol; if (b0.Value && hasHeadSymbol) nB0++; }
                if (b1.HasValue) { o["bubbleApiEnd1"] = b1.Value; o["bubbleEnd1"] = b1.Value && hasHeadSymbol; if (b1.Value && hasHeadSymbol) nB1++; }
                bool? h0 = SafeHasBubble(g, DatumEnds.End0, view), h1 = SafeHasBubble(g, DatumEnds.End1, view);
                if (h0.HasValue) o["hasBubbleEnd0"] = h0.Value;
                if (h1.HasValue) o["hasBubbleEnd1"] = h1.Value;
                var l0 = LeaderJson(g, DatumEnds.End0, view); var l1 = LeaderJson(g, DatumEnds.End1, view);
                if (l0 != null) { o["leaderEnd0"] = l0; nLeader++; }
                if (l1 != null) { o["leaderEnd1"] = l1; nLeader++; }
                arr.Add(o);
            }

            // ---- 頂層 head：取最多數的半徑／文字高度（各類型的細節在 headTypes） ----
            double? rMm = Mode(heads.Values.Select(x => x.RadiusMm)), tFt = Mode(heads.Values.Select(x => x.TextHeightFt));
            if (heads.Values.Select(x => x.RadiusMm).Distinct().Count() > 1) notes.Add("軸號圓大小在不同 Grid 類型之間不一致，頂層 head 取最多數者；各類型見 headTypes。");
            if (!rMm.HasValue) notes.Add("軸號圓半徑查不到（族群類型參數沒有直徑／半徑、類型名也解析不出尺寸），head.radiusPaperMm 為 null。");
            if (!tFt.HasValue) notes.Add("軸號文字高度查不到（Revit API 沒有讀標籤字高的方法；族群類型參數也沒有字高類參數），head.text.fontHeightFt 為 null；網頁端需自備（A101 L1 實測匯出文字 fh＝0.75 ft＝3/32 英吋×96，僅供參考，不是來自本指令）。");
            notes.Add("viewPath＝GetCurvesInView(ViewSpecific)（0.7.8；0.7.7 的 Model 曲線每端少 8 ft）；起點對應 DatumEnds.End0、終點對應 End1（A101 L1 實測 21 個軸號圓位置驗證，見 schema §27.5）；圓心＝端點外側再延伸 radiusPaperMm × 比例。bubbleEnd0／1 已排除沒有 Grid Head 符號的類型，原始旗標見 bubbleApiEnd0／1。");
            notes.Add("style 取自 Grid 類型參數（End Segment Pattern／Weight／Color、Center Segment…）；V/G 對 Grids 類別的覆寫未套用（見 export_styles）；wmm 不輸出（筆號→毫米請用 probe_line_weights）。Center Segment 為 Continuous 時中段實線、兩端依 End Segment 畫（實際畫法未用 PDF 驗證）。");
            notes.Add("連結模型內的 Grid 不輸出；Scope Box 範圍、半色調、過濾器造成的隱藏未處理。");

            var root = new JObject
            {
                ["schema"] = "drawing2d-grids",
                ["version"] = 1,
                ["units"] = "m",
                ["source"] = new JObject
                {
                    ["kind"] = "plugin-export_grids",
                    ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                    ["document"] = doc.Title,
                    ["note"] = "由 export_grids 直接從 Revit 模型讀取（Grid.GetCurvesInView／Grid.Curve／IsBubbleVisibleInView／GetLeader），不是從 export_view_2d 答案線反推。",
                },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["head"] = new JObject
                {
                    ["radiusPaperMm"] = rMm.HasValue ? (JToken)Round(rMm.Value, 4) : JValue.CreateNull(),
                    ["gapPaperMm"] = 0,
                    ["segments"] = 12,
                    ["text"] = new JObject
                    {
                        ["fontHeightFt"] = tFt.HasValue ? (JToken)Round(tFt.Value, 6) : JValue.CreateNull(),
                    },
                },
                ["headTypes"] = typeInfos,
                ["grids"] = arr,
                ["stats"] = new JObject
                {
                    ["grids"] = arr.Count, ["withViewPath"] = nPath, ["mixedExtents"] = nMixed,
                    ["bubbleEnd0"] = nB0, ["bubbleEnd1"] = nB1, ["curved"] = nCurved, ["multiSegment"] = nMulti, ["leaders"] = nLeader,
                    ["is2dEnd0"] = n2d0, ["is2dEnd1"] = n2d1, ["notVisibleInView"] = nHidden, ["gridTypes"] = typeInfos.Count,
                },
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
            return root;
        }

        // ---------- 工具 ----------
        private static string SafeName(Element e) { try { return e != null ? e.Name : null; } catch { return null; } }
        private static string SafeUid(Element e) { try { return e.UniqueId; } catch { return null; } }
        private static double Round(double d, int n = 6) { return Math.Round(d, n); }

        internal static double? Mode(IEnumerable<double?> xs)
        {
            var l = xs.Where(x => x.HasValue).Select(x => Math.Round(x.Value, 6)).ToList();
            if (l.Count == 0) return null;
            return l.GroupBy(x => x).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).First().Key;
        }

        private static List<Curve> CurvesIn(Grid g, DatumExtentType t, View v, List<string> warnings)
        {
            try { return g.GetCurvesInView(t, v).Where(c => c != null && c.IsBound).ToList(); }
            catch (Exception ex) { warnings.Add("Grid " + SafeName(g) + " GetCurvesInView(" + t + ") 失敗：" + ex.GetType().Name + " " + ex.Message); return new List<Curve>(); }
        }

        /// <summary>直線取兩端點；弧形等其他曲線用 Tessellate 離散化。</summary>
        private static List<XYZ> Pts(Curve c)
        {
            if (c is Line) return new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) };
            return c.Tessellate().ToList();
        }

        private static JArray FlatXY(List<XYZ> pts)
        {
            var a = new JArray();
            foreach (var p in pts) { a.Add(Round(p.X * FtToM)); a.Add(Round(p.Y * FtToM)); }
            return a;
        }

        private static JArray FlatUv(List<XYZ> pts, ViewFrame frame)
        {
            var a = new JArray();
            foreach (var p in pts)
            {
                double u, v, w;
                frame.Project(new Vec3(p.X, p.Y, p.Z), out u, out v, out w);
                a.Add(Round(u * FtToM)); a.Add(Round(v * FtToM));
            }
            return a;
        }

        private static bool? SafeBubble(Grid g, DatumEnds e, View v) { try { return g.IsBubbleVisibleInView(e, v); } catch { return null; } }
        private static bool? SafeHasBubble(Grid g, DatumEnds e, View v) { try { return g.HasBubbleInView(e, v); } catch { return null; } }

        private static JObject LeaderJson(Grid g, DatumEnds e, View v)
        {
            try
            {
                var ld = g.GetLeader(e, v);
                if (ld == null) return null;
                var o = new JObject();
                try { o["shape"] = ld.LeaderShape.ToString(); } catch { }
                try { o["anchor"] = Xy(ld.Anchor); } catch { }
                try { o["elbow"] = Xy(ld.Elbow); } catch { }
                try { o["end"] = Xy(ld.End); } catch { }
                return o.Count == 0 ? null : o;
            }
            catch { return null; }   // 沒有引線時 API 可能丟 InvalidOperationException
        }

        private static JArray Xy(XYZ p) { return new JArray(Round(p.X * FtToM), Round(p.Y * FtToM)); }

        // ---------- 類型參數 ----------
        internal static Dictionary<string, Parameter> ParamMap(Element e)
        {
            var d = new Dictionary<string, Parameter>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Parameter p in e.Parameters)
                {
                    try { string n = p.Definition != null ? p.Definition.Name : null; if (!string.IsNullOrEmpty(n) && !d.ContainsKey(n)) d[n] = p; } catch { }
                }
            }
            catch { }
            return d;
        }

        internal static Parameter Get(Dictionary<string, Parameter> m, string name) { Parameter p; return m.TryGetValue(name, out p) ? p : null; }

        internal static JObject DumpParams(Dictionary<string, Parameter> m)
        {
            var o = new JObject();
            foreach (var kv in m.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var p = kv.Value;
                try
                {
                    var po = new JObject { ["storage"] = p.StorageType.ToString() };
                    switch (p.StorageType)
                    {
                        case StorageType.String: po["value"] = p.AsString(); break;
                        case StorageType.Integer: po["value"] = p.AsInteger(); break;
                        case StorageType.Double: po["value"] = Round(p.AsDouble(), 8); break;
                        case StorageType.ElementId: po["id"] = p.AsElementId().Value; break;
                    }
                    try { var dv = p.AsValueString(); if (dv != null) po["display"] = dv; } catch { }
                    o[kv.Key] = po;
                }
                catch { }
            }
            return o;
        }

        private static JObject StyleFrom(Document doc, Dictionary<string, Parameter> m)
        {
            var o = new JObject();
            ReadSegment(doc, m, "End Segment", o);
            var center = new JObject();
            var cs = Get(m, "Center Segment");
            if (cs != null)
            {
                try { center["mode"] = cs.AsValueString() ?? cs.AsInteger().ToString(CultureInfo.InvariantCulture); } catch { }
                o["centerSegment"] = center["mode"];
            }
            // Center Segment 為 Custom 時才有自己的 Pattern／Weight／Color（參數名依 Revit 版本，找不到就略過）
            var cust = new JObject();
            ReadSegment(doc, m, "Center Segment", cust);
            if (cust.Count > 0) o["center"] = cust;
            return o;
        }

        internal static void ReadSegment(Document doc, Dictionary<string, Parameter> m, string prefix, JObject o)
        {
            var w = Get(m, prefix + " Weight");
            if (w != null && w.StorageType == StorageType.Integer) o["pen"] = w.AsInteger();
            var c = Get(m, prefix + " Color");
            if (c != null && c.StorageType == StorageType.Integer) { try { o["c"] = GridHeadMath.ColorIntToHex(c.AsInteger()); } catch { } }
            var pt = Get(m, prefix + " Pattern");
            if (pt != null && pt.StorageType == StorageType.ElementId)
            {
                try
                {
                    var id = pt.AsElementId();
                    o["pat"] = id.Value;
                    if (id.Value == LinePatternElement.GetSolidPatternId().Value) o["patName"] = "Solid";
                    else o["patName"] = SafeName(doc.GetElement(id));
                }
                catch { }
            }
        }

        // ---------- 軸號圓（Grid Head 族群） ----------
        internal static HeadInfo ReadHead(Document doc, ElementType gridType, Dictionary<string, Parameter> pmap, BuiltInCategory headCategory = BuiltInCategory.OST_GridHeads)
        {
            var h = new HeadInfo { TypeId = gridType.Id.Value, TypeName = SafeName(gridType) };
            FamilySymbol sym = null;
            foreach (var p in pmap.Values)
            {
                try
                {
                    if (p.StorageType != StorageType.ElementId) continue;
                    var s = doc.GetElement(p.AsElementId()) as FamilySymbol;
                    if (s != null && s.Category != null && s.Category.BuiltInCategory == headCategory) { sym = s; break; }
                }
                catch { }
            }
            if (sym != null)
            {
                h.SymbolId = sym.Id.Value; h.SymbolType = SafeName(sym);
                try { h.SymbolFamily = sym.Family != null ? sym.Family.Name : sym.FamilyName; } catch { }
                var sp = ParamMap(sym);
                foreach (var kv in sp)
                {
                    try
                    {
                        var p = kv.Value;
                        if (p.StorageType != StorageType.Double) continue;
                        double v = p.AsDouble();
                        string disp = null; try { disp = p.AsValueString(); } catch { }
                        h.SymbolParams.Add(new JObject { ["name"] = kv.Key, ["valueFt"] = Round(v, 8), ["display"] = disp });
                        string kind = GridHeadMath.BubbleSizeParamKind(kv.Key);
                        if (kind != null && v > 0 && !h.RadiusMm.HasValue)
                        {
                            h.RadiusMm = Round((kind == "diameter" ? v / 2 : v) * FtToMm, 4);
                            h.RadiusSource = "symbolParam:" + kv.Key;
                        }
                        if (GridHeadMath.IsTextHeightParamName(kv.Key) && v > 0 && !h.TextHeightFt.HasValue)
                        {
                            h.TextHeightFt = Round(v, 6);
                            h.TextHeightSource = "symbolParam:" + kv.Key;
                        }
                    }
                    catch { }
                }
            }
            if (!h.RadiusMm.HasValue)
            {
                foreach (var cand in new[] { new[] { "symbolName", h.SymbolType }, new[] { "gridTypeName", h.TypeName } })
                {
                    var r = GridHeadMath.ParseRadiusMmFromName(cand[1]);
                    if (r.HasValue) { h.RadiusMm = r.Value; h.RadiusSource = "nameParse:" + cand[0]; break; }
                }
            }
            return h;
        }

        internal static JObject HeadJson(HeadInfo h)
        {
            var o = new JObject();
            if (h.SymbolId > 0) { o["symbolId"] = h.SymbolId; o["symbolFamily"] = h.SymbolFamily; o["symbolType"] = h.SymbolType; }
            o["radiusPaperMm"] = h.RadiusMm.HasValue ? (JToken)h.RadiusMm.Value : JValue.CreateNull();
            o["radiusSource"] = h.RadiusSource;
            o["textHeightFt"] = h.TextHeightFt.HasValue ? (JToken)h.TextHeightFt.Value : JValue.CreateNull();
            o["textHeightSource"] = h.TextHeightSource;
            if (h.SymbolParams.Count > 0) o["symbolParams"] = h.SymbolParams;
            return o;
        }
    }
}
