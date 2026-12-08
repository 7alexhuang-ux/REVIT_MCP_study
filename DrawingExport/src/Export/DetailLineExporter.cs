using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;
using static RevitDrawingExport.Export.AnnotationExportCommon;

namespace RevitDrawingExport.Export
{
    public sealed class DetailLineOptions
    {
        /// <summary>true（預設）＝順帶收視圖專屬的詳圖組件（FamilyInstance，類別 OST_DetailComponents）；它們的線取自 2D 匯出管線（依元件 id）。</summary>
        public bool IncludeDetailComponents = true;
        /// <summary>true＝另收 Filled Region 的邊界迴圈（預設 false）。</summary>
        public bool IncludeFilledRegions;
        /// <summary>true（預設）＝跑一次 2D 匯出（約 2–8 秒），把 Revit 實際畫出的線（線寬 w／wmm、cls）依元件 id 附在每條詳圖線上，並在 stats 與 Lines 類別的線數對帳。</summary>
        public bool IncludeDrawn = true;
    }

    /// <summary>
    /// 0.7.13 唯讀 export_detail_lines：視圖專屬的詳圖線（DetailCurve：DetailLine／DetailArc／DetailEllipse／DetailNurbSpline，類別 Lines）、
    /// 詳圖組件（OST_DetailComponents 的 FamilyInstance）、選用 Filled Region 邊界。不開交易、不改模型。
    /// 座標同 export_grids：每條線輸出世界 XY（公尺）與視圖座標 uv（u 向右、v 向上，相對視圖原點，公尺；÷0.3048＝英呎＝export_view_2d 的 p）。
    /// 起因：網頁第十五輪 A102 L2 有 8 條視圖專屬詳圖線（4 組 X 記號，Lines 類別），GLB 沒有，網頁畫不出（cmp_annot notes.md 11.3 第 4 點）。
    /// </summary>
    public static class DetailLineExporter
    {
        public static JObject Export(Document doc, View view, DetailLineOptions opt)
        {
            var warnings = new List<string>(); var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);
            var styleCache = new Dictionary<string, SymbolExporter.StyleRec>();
            var patterns = new Dictionary<long, object>();

            // ---- 2D 匯出（對帳與線寬）----
            DrawingData data = null;
            if (opt.IncludeDrawn)
            {
                try { data = ViewExporter.ExportData(doc, view, new ExportOptionsEx()); }
                catch (Exception ex) { warnings.Add("2D 匯出失敗（逐線線寬與對帳取不到）：" + ex.GetType().Name + " " + ex.Message); }
            }
            var idxById = new Dictionary<long, List<int>>(); var linesBy = new Dictionary<int, List<LineRec>>();
            int exLinesElems = 0, exLinesCount = 0;
            if (data != null)
            {
                foreach (var e in data.Elements)
                {
                    if (e.LinkInstanceId > 0) continue;
                    List<int> l; if (!idxById.TryGetValue(e.Id, out l)) idxById[e.Id] = l = new List<int>();
                    l.Add(e.Index);
                }
                foreach (var l in data.Lines) { List<LineRec> x; if (!linesBy.TryGetValue(l.Elem, out x)) linesBy[l.Elem] = x = new List<LineRec>(); x.Add(l); }
                foreach (var e in data.Elements)
                {
                    if (e.LinkInstanceId > 0 || e.Cat != "Lines") continue;
                    exLinesElems++;
                    List<LineRec> x; if (linesBy.TryGetValue(e.Index, out x)) exLinesCount += x.Count;
                }
            }

            // ---- 詳圖線 ----
            var curves = new JArray();
            var byKind = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var byStyle = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int modelCurvesSkipped = 0, withDrawn = 0, drawnLineTotal = 0, noGeometry = 0, otherOwner = 0;
            var elems = new List<Element>();
            try { elems = new FilteredElementCollector(doc, view.Id).OfClass(typeof(CurveElement)).ToElements().ToList(); }
            catch (Exception ex) { warnings.Add("列舉 CurveElement 失敗：" + ex.GetType().Name + " " + ex.Message); }
            foreach (var e in elems.OrderBy(x => x.Id.Value))
            {
                var dc = e as DetailCurve;
                if (dc == null) { modelCurvesSkipped++; continue; }
                try
                {
                    try { if (dc.OwnerViewId != null && dc.OwnerViewId.Value > 0 && dc.OwnerViewId.Value != view.Id.Value) { otherOwner++; } } catch { }
                    Curve c = TryRef(() => dc.GeometryCurve);
                    if (c == null) { noGeometry++; continue; }
                    IList<XYZ> pts;
                    try
                    {
                        if (!c.IsBound)
                        {
                            // 整圓（DetailArc 畫成圓）在 Revit 是 unbound Arc，Tessellate 會丟例外，自行取 64 點
                            var full = c as Arc; if (full == null) { noGeometry++; continue; }
                            pts = new List<XYZ>();
                            for (int k = 0; k <= 64; k++) pts.Add(full.Center + full.Radius * (Math.Cos(2 * Math.PI * k / 64) * full.XDirection + Math.Sin(2 * Math.PI * k / 64) * full.YDirection));
                        }
                        else pts = c is Line ? new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) } : c.Tessellate();
                    }
                    catch { noGeometry++; continue; }
                    string kind = c.GetType().Name;
                    int kc; byKind.TryGetValue(kind, out kc); byKind[kind] = kc + 1;
                    double lenFt; try { lenFt = c.IsBound ? c.Length : 2 * Math.PI * ((Arc)c).Radius; } catch { lenFt = double.NaN; }
                    var o = new JObject
                    {
                        ["id"] = dc.Id.Value, ["uniqueId"] = SafeUid(dc), ["kind"] = kind, ["elementClass"] = dc.GetType().Name,
                        ["xy"] = FlatXy(pts), ["uv"] = FlatUv(pts, frame), ["closed"] = IsClosed(pts),
                        ["lengthM"] = Num(double.IsNaN(lenFt) ? (double?)null : lenFt * FtToM),
                    };
                    var arc = c as Arc;
                    if (arc != null)
                    {
                        o["arc"] = new JObject { ["center"] = Pt(arc.Center, frame), ["radiusM"] = Round(arc.Radius * FtToM), ["isCircle"] = !arc.IsBound };
                    }
                    // 線樣式（物件樣式／線樣式子類別）
                    var ls = TryRef(() => dc.LineStyle) as GraphicsStyle;
                    if (ls != null)
                    {
                        var st = SymbolExporter.ResolveStyle(doc, view, ls.Id, true, styleCache, patterns);
                        o["lineStyle"] = new JObject { ["id"] = ls.Id.Value, ["name"] = SafeName(ls), ["cat"] = st.Cat, ["sub"] = st.Sub, ["gsType"] = st.GsType, ["pen"] = st.Pen >= 0 ? (JToken)st.Pen : JValue.CreateNull(), ["c"] = Str(st.Color), ["pat"] = st.Pat > 0 ? (JToken)st.Pat : JValue.CreateNull(), ["patName"] = Str(st.PatName), ["hiddenInView"] = st.Hidden };
                        string sk = st.Cat + (st.Sub != null ? "｜" + st.Sub : "") + "｜" + SafeName(ls);
                        int sc; byStyle.TryGetValue(sk, out sc); byStyle[sk] = sc + 1;
                    }
                    try { if (dc.Category != null) { o["category"] = dc.Category.Name; var bn = BicName(dc.Category); if (bn != null) o["bic"] = bn; } } catch { }
                    // 視圖覆寫（元件）
                    try
                    {
                        var og = view.GetElementOverrides(dc.Id);
                        var ov = new JObject();
                        if (og.ProjectionLineWeight > 0) ov["projLineWeight"] = og.ProjectionLineWeight;
                        if (og.ProjectionLineColor != null && og.ProjectionLineColor.IsValid) ov["projLineColor"] = "#" + og.ProjectionLineColor.Red.ToString("x2") + og.ProjectionLineColor.Green.ToString("x2") + og.ProjectionLineColor.Blue.ToString("x2");
                        if (og.ProjectionLinePatternId != null && og.ProjectionLinePatternId.Value > 0) ov["projLinePatternId"] = og.ProjectionLinePatternId.Value;
                        if (og.Halftone) ov["halftone"] = true;
                        if (ov.Count > 0) o["overrides"] = ov;
                    }
                    catch { }
                    // 2D 匯出實際畫的線（線寬、cls）
                    if (data != null)
                    {
                        var drawn = new JArray(); List<int> idxs;
                        if (idxById.TryGetValue(dc.Id.Value, out idxs))
                            foreach (var ei in idxs) { List<LineRec> lr; if (linesBy.TryGetValue(ei, out lr)) foreach (var l in lr) drawn.Add(DrawnJson(data, l)); }
                        o["drawn"] = drawn;
                        if (drawn.Count > 0) withDrawn++;
                        drawnLineTotal += drawn.Count;
                    }
                    curves.Add(o);
                }
                catch (Exception ex) { warnings.Add("詳圖線 " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // ---- 詳圖組件 ----
            var comps = new JArray(); int compsNoDrawn = 0;
            if (opt.IncludeDetailComponents)
            {
                try
                {
                    foreach (var e in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType().ToElements().OrderBy(x => x.Id.Value))
                    {
                        var fi = e as FamilyInstance; if (fi == null) continue;
                        string bn = BicName(fi.Category);
                        if (bn != "OST_DetailComponents") continue;
                        try { if (fi.OwnerViewId == null || fi.OwnerViewId.Value != view.Id.Value) continue; } catch { continue; }
                        var o = new JObject { ["id"] = fi.Id.Value, ["uniqueId"] = SafeUid(fi), ["category"] = fi.Category.Name, ["bic"] = bn };
                        try { var sym = fi.Symbol; if (sym != null) { o["typeId"] = sym.Id.Value; o["typeName"] = SafeName(sym); o["familyName"] = sym.FamilyName; } } catch { }
                        try { var lp = fi.Location as LocationPoint; if (lp != null) { o["origin"] = Pt(lp.Point, frame); o["rotationDeg"] = Round(lp.Rotation * 180.0 / Math.PI, 4); } } catch { }
                        try { var lc = fi.Location as LocationCurve; if (lc != null) { var cp = lc.Curve; o["locationCurve"] = new JObject { ["xy"] = FlatXy(new[] { cp.GetEndPoint(0), cp.GetEndPoint(1) }), ["uv"] = FlatUv(new[] { cp.GetEndPoint(0), cp.GetEndPoint(1) }, frame) }; } } catch { }
                        try { o["mirrored"] = fi.Mirrored; o["handFlipped"] = fi.HandFlipped; o["facingFlipped"] = fi.FacingFlipped; } catch { }
                        if (data != null)
                        {
                            var drawn = new JArray(); List<int> idxs;
                            if (idxById.TryGetValue(fi.Id.Value, out idxs))
                                foreach (var ei in idxs) { List<LineRec> lr; if (linesBy.TryGetValue(ei, out lr)) foreach (var l in lr) drawn.Add(DrawnJson(data, l)); }
                            o["drawn"] = drawn; if (drawn.Count == 0) compsNoDrawn++;
                        }
                        comps.Add(o);
                    }
                }
                catch (Exception ex) { warnings.Add("列舉詳圖組件失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // ---- Filled Region ----
            var regions = new JArray();
            if (opt.IncludeFilledRegions)
            {
                try
                {
                    foreach (var e in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FilledRegion)).ToElements().OrderBy(x => x.Id.Value))
                    {
                        var fr = e as FilledRegion; if (fr == null) continue;
                        var o = new JObject { ["id"] = fr.Id.Value, ["uniqueId"] = SafeUid(fr) };
                        try { var ty = doc.GetElement(fr.GetTypeId()); if (ty != null) { o["typeId"] = ty.Id.Value; o["typeName"] = SafeName(ty); } } catch { }
                        var loops = new JArray();
                        try
                        {
                            foreach (var loop in fr.GetBoundaries())
                            {
                                var pts = new List<XYZ>();
                                foreach (Curve cv in loop)
                                {
                                    var tp = cv is Line ? new List<XYZ> { cv.GetEndPoint(0), cv.GetEndPoint(1) } : cv.Tessellate().ToList();
                                    if (pts.Count > 0 && tp.Count > 0) tp.RemoveAt(0);
                                    pts.AddRange(tp);
                                }
                                loops.Add(new JObject { ["xy"] = FlatXy(pts), ["uv"] = FlatUv(pts, frame) });
                            }
                        }
                        catch (Exception ex) { o["boundaryError"] = ex.GetType().Name + ": " + ex.Message; }
                        o["loops"] = loops;
                        regions.Add(o);
                    }
                }
                catch (Exception ex) { warnings.Add("列舉 Filled Region 失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            notes.Add("詳圖線＝FilteredElementCollector(doc, view.Id).OfClass(CurveElement) 中的 DetailCurve（視圖專屬）；ModelCurve（模型線，非視圖專屬）不收，計入 stats.modelCurvesSkipped。座標：xy＝世界 XY（公尺）、uv＝視圖座標（公尺，÷0.3048＝export_view_2d 的 p）；皆 flat [x0,y0,x1,y1,…]；直線＝兩端點，弧與其他曲線用 Curve.Tessellate() 細分（弧另附精確的 arc.center／radiusM），整圓（unbound Arc）自取 64 點。");
            notes.Add("lineStyle＝線樣式（GraphicsStyle）的類別／子類別、筆號 pen（Category.GetLineWeight）、顏色、線型；覆寫 overrides 只列非預設者。紙面線寬 w／wmm（mm）只能從 2D 匯出取得，見每條的 drawn[]（與 export_view_2d 的 lines[] 同欄位、座標改公尺 uv）。");
            notes.Add("對帳：stats.export2dLinesCategory＝2D 匯出裡類別名為 Lines 的元件數與線數（含非 DetailCurve 的線，例如模型線若出現在視圖也算）；通常 elements＝detailCurves 且 lines＝drawnLines。不相等時看 stats.detailCurvesWithoutDrawn 與 warnings。");

            var stats = new JObject
            {
                ["detailCurves"] = curves.Count, ["byKind"] = JObject.FromObject(byKind), ["byLineStyle"] = JObject.FromObject(byStyle),
                ["modelCurvesSkipped"] = modelCurvesSkipped, ["noGeometry"] = noGeometry, ["ownedByOtherView"] = otherOwner,
                ["detailComponents"] = comps.Count, ["filledRegions"] = regions.Count,
            };
            if (data != null)
            {
                stats["detailCurvesWithDrawn"] = withDrawn; stats["detailCurvesWithoutDrawn"] = curves.Count - withDrawn; stats["drawnLines"] = drawnLineTotal;
                stats["export2dLinesCategory"] = new JObject { ["elements"] = exLinesElems, ["lines"] = exLinesCount };
                stats["detailComponentsWithoutDrawn"] = compsNoDrawn;
                stats["export2dElements"] = data.Elements.Count; stats["export2dLines"] = data.Lines.Count;
            }
            return new JObject
            {
                ["schema"] = "drawing2d-detail-lines", ["version"] = 1, ["units"] = "m",
                ["source"] = new JObject { ["kind"] = "plugin-export_detail_lines", ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version, ["document"] = doc.Title, ["note"] = "視圖專屬詳圖線／詳圖組件，直接取自 Revit 模型（DetailCurve），不是從 export_view_2d 答案線反推。" },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["curves"] = curves, ["detailComponents"] = comps, ["filledRegions"] = regions,
                ["stats"] = stats,
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
        }

        private static JArray FlatXy(IEnumerable<XYZ> pts)
        {
            var a = new JArray(); foreach (var p in pts) { a.Add(Round(p.X * FtToM)); a.Add(Round(p.Y * FtToM)); }
            return a;
        }

        private static JArray FlatUv(IEnumerable<XYZ> pts, ViewFrame frame)
        {
            var a = new JArray();
            foreach (var p in pts) { double u, v, w; frame.Project(new Vec3(p.X, p.Y, p.Z), out u, out v, out w); a.Add(Round(u * FtToM)); a.Add(Round(v * FtToM)); }
            return a;
        }

        private static bool IsClosed(IList<XYZ> pts) { return pts.Count > 2 && pts[0].DistanceTo(pts[pts.Count - 1]) < 1e-6; }

        private static JObject DrawnJson(DrawingData data, LineRec l)
        {
            var uv = new JArray(); foreach (var x in l.Pts) uv.Add(Round(x * FtToM));
            var o = new JObject { ["uv"] = uv };
            if (l.Width >= 0) { o["w"] = Math.Round(l.Width, 7); o["wmm"] = Math.Round(PaperMm.ToMm(l.Width), 4); }
            if (l.Pen >= 0) o["pen"] = l.Pen;
            if (l.Color != null) o["c"] = l.Color;
            if (l.PatternId >= 0) { PatternRec pr; if (data.Patterns.TryGetValue(l.PatternId, out pr)) o["linePattern"] = pr.Name; }
            o["src"] = l.Src; o["cls"] = l.Cls;
            return o;
        }
    }
}
