using System;
using System.Collections.Generic;
using System.Diagnostics;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    public sealed class ExportOptionsEx
    {
        /// <summary>true：OnCurve 回傳 Skip 並自行細分曲線；false（預設）：回傳 Proceed，收 Revit 細分後的 LineSegment／PolylineSegments。</summary>
        public bool SelfTessellate;
        /// <summary>自行細分時的弦高容差（英呎，模型空間）。</summary>
        public double ArcTolerance = 0.002;
        /// <summary>CustomExporter.IncludeGeometricObjects。</summary>
        public bool IncludeGeometricObjects = true;
        public bool IncludeAnnotations = true;
        public bool IncludePatternLines = true;
        /// <summary>記錄朝向視圖的平面（OnFaceBegin）外輪廓為填充（實驗性）。</summary>
        public bool IncludeFaces;
        /// <summary>Undefined／Wireframe／HLR／...；空＝不強制。</summary>
        public string ForceDisplayStyle;
    }

    /// <summary>
    /// IExportContext2D 實作：把視圖的 2D 輸出收進 DrawingData。
    /// 所有回呼包 try/catch；單一回呼出錯只計數，不中斷匯出。
    /// </summary>
    public sealed class DrawingExportContext : IExportContext, IExportContext2D
    {
        private readonly Document _doc;
        private readonly ExportOptionsEx _opt;
        private readonly ViewFrame _frame;
        private readonly Stopwatch _sw = new Stopwatch();
        private readonly Stack<int> _elemStack = new Stack<int>();
        private readonly Stack<Transform> _xfStack = new Stack<Transform>();
        private readonly Dictionary<string, int> _elemIndex = new Dictionary<string, int>();
        private readonly Dictionary<long, int[]> _catPens = new Dictionary<long, int[]>();
        private double _wMin = double.MaxValue, _wMax = double.MinValue;

        public DrawingData Data { get; }

        /// <summary>
        /// 0.7.5／0.7.6：要排除的元素 id（臨時視圖本身，其剖面線會被 CustomExporter 當成視圖內元素輸出）。
        /// 0.7.5 只放了視圖 id，實機沒有生效：剖面線輸出的是 Viewer 元素（OST_Viewers；實測 id 剛好比視圖 id 小 1，但不是規則，所以用「建視圖前後 OST_Viewers 差集」取得），
        /// 不是視圖本身。0.7.6 改放「視圖 id＋建立暫存視圖後新出現的 OST_Viewers 元素 id」。null／空＝不排除。
        /// </summary>
        public HashSet<long> SkipSelfElementIds;
        public int SkippedSelfCount;

        private bool IsSelfSkipped(ElementNode node)
        {
            return SkipSelfElementIds != null && SkipSelfElementIds.Count > 0 && node.ElementId.Value > 0
                && SkipSelfElementIds.Contains(node.ElementId.Value) && (node.LinkInstanceId == null || node.LinkInstanceId.Value <= 0);
        }

        private readonly View _view;
        private readonly List<ElementId> _passFilters = new List<ElementId>();
        private readonly Dictionary<long, bool> _catHalftone = new Dictionary<long, bool>();
        private readonly Dictionary<long, FillStyleRec> _catFill = new Dictionary<long, FillStyleRec>();

        public DrawingExportContext(Document doc, View revitView, ViewInfo view, ViewFrame frame, ExportOptionsEx opt)
        {
            _doc = doc;
            _view = revitView;
            _frame = frame;
            _opt = opt;
            try
            {
                foreach (var fid in _view.GetFilters())
                {
                    try { if (_view.GetFilterVisibility(fid)) _passFilters.Add(fid); } catch { }
                }
            }
            catch { }
            Data = new DrawingData { View = view, RevitVersion = doc.Application.VersionNumber, ExportedAtUtc = DateTime.UtcNow.ToString("o") };
        }

        // ---------- 工具 ----------
        private void Count(string name)
        {
            int c; Data.Stats.Callbacks.TryGetValue(name, out c); Data.Stats.Callbacks[name] = c + 1;
        }

        private void Fail(string where, Exception ex)
        {
            Data.Stats.Errors++;
            if (Data.Stats.ErrorSamples.Count < 12) Data.Stats.ErrorSamples.Add(where + ": " + ex.GetType().Name + " " + ex.Message);
        }

        private int CurrentElem => _elemStack.Count > 0 ? _elemStack.Peek() : -1;

        private Vec3 ToVec(XYZ p)
        {
            if (_xfStack.Count > 0) p = _xfStack.Peek().OfPoint(p);
            return new Vec3(p.X, p.Y, p.Z);
        }

        /// <summary>
        /// 0.7.7：目前的實例變換是否帶比例（註記族群符號的變換含 x 視圖比例）。
        /// 這類符號內的線／曲線端點在回呼當下已是最終座標，再套一次實例變換就是 0.7.6 之前的座標錯誤（見 AnnotationXformMath）。
        /// </summary>
        private bool InScaledAnnotationXf()
        {
            if (_xfStack.Count == 0) return false;
            var t = _xfStack.Peek();
            return AnnotationXformMath.IsScaledBasis(t.BasisX.GetLength(), t.BasisY.GetLength());
        }

        /// <summary>幾何點（polyline／line／curve／face 外輪廓）的座標：註記符號內不再套實例變換；其餘同 ToVec。文字位置仍用 ToVec。</summary>
        private Vec3 ToVecGeom(XYZ p)
        {
            if (InScaledAnnotationXf())
            {
                Data.Stats.AnnotationSymbolPoints++;
                return new Vec3(p.X, p.Y, p.Z);
            }
            return ToVec(p);
        }

        private void ProjectInto(List<double> dst, XYZ p)
        {
            double u, v, w;
            _frame.Project(ToVecGeom(p), out u, out v, out w);
            if (w < _wMin) _wMin = w;
            if (w > _wMax) _wMax = w;
            dst.Add(u); dst.Add(v);
        }

        private static string Hex(Color c)
        {
            if (c == null || !c.IsValid) return null;
            return "#" + c.Red.ToString("x2") + c.Green.ToString("x2") + c.Blue.ToString("x2");
        }

        private int[] CatPens(Category cat)
        {
            if (cat == null) return new[] { -1, -1 };
            long key = cat.Id.Value;
            int[] r;
            if (_catPens.TryGetValue(key, out r)) return r;
            r = new[] { -1, -1 };
            try { var c = cat.GetLineWeight(GraphicsStyleType.Cut); if (c.HasValue) r[0] = c.Value; } catch { }
            try { var p = cat.GetLineWeight(GraphicsStyleType.Projection); if (p.HasValue) r[1] = p.Value; } catch { }
            _catPens[key] = r;
            return r;
        }

        private int ResolveElement(ElementNode n)
        {
            Document doc = n.Document ?? _doc;
            long id = n.ElementId.Value;
            long linkId = (n.LinkInstanceId != null) ? n.LinkInstanceId.Value : -1;
            string key = doc.GetHashCode() + ":" + id + ":" + linkId;
            int idx;
            if (_elemIndex.TryGetValue(key, out idx)) return idx;

            var rec = new ElementRec { Index = Data.Elements.Count, Id = id };
            try { rec.DocTitle = doc.Title; } catch { }
            try
            {
                Element e = doc.GetElement(n.ElementId);
                if (e != null)
                {
                    rec.Uid = e.UniqueId;
                    try { NoteOwnerView(doc, e, rec); } catch { }
                    Category cat = e.Category;
                    if (cat != null)
                    {
                        rec.Cat = cat.Name;
                        try { rec.Bic = cat.BuiltInCategory.ToString(); } catch { }
                        rec.IsAnnotation = cat.CategoryType == CategoryType.Annotation;
                        var pens = CatPens(cat);
                        rec.CatCutPen = pens[0]; rec.CatProjPen = pens[1];
                    }
                    try
                    {
                        if (e.OwnerViewId != null && e.OwnerViewId.Value > 0) rec.IsAnnotation = true; // 視圖專屬元素（細部線、填充區、文字等）
                    }
                    catch { }
                    var fi = e as FamilyInstance;
                    if (fi != null && fi.Symbol != null)
                    {
                        rec.Type = fi.Symbol.Name;
                        rec.Family = fi.Symbol.Family != null ? fi.Symbol.Family.Name : fi.Symbol.FamilyName;
                        try { rec.Xform = BuildXform(fi, rec); } catch (Exception exx) { Fail("InstanceXform", exx); }
                    }
                    else
                    {
                        var tid = e.GetTypeId();
                        var et = (tid != null && tid.Value > 0) ? doc.GetElement(tid) as ElementType : null;
                        if (et != null) { rec.Type = et.Name; rec.Family = et.FamilyName; }
                    }
                    _curLinkId = linkId > 0 ? linkId : -1;
                    try { DescribeStyles(doc, e, rec); } catch (Exception ex2) { Fail("DescribeStyles", ex2); }
                    _curLinkId = -1;
                    if (!rec.IsAnnotation)
                    {
                        Transform lxf = null;
                        if (linkId > 0)
                        {
                            try { var li0 = _doc.GetElement(n.LinkInstanceId) as RevitLinkInstance; if (li0 != null) lxf = li0.GetTotalTransform(); } catch { }
                        }
                        try { ElementExtent.Fill(doc, e, lxf, rec); } catch (Exception ex3) { Fail("ElementExtent", ex3); }
                    }
                }
            }
            catch (Exception ex) { Fail("ResolveElement", ex); }

            if (linkId > 0)
            {
                rec.LinkInstanceId = linkId;
                try
                {
                    var li = _doc.GetElement(n.LinkInstanceId) as RevitLinkInstance;
                    if (li != null) { rec.LinkInstanceUid = li.UniqueId; rec.LinkName = li.Name; }
                }
                catch { }
            }
            // 0.3.0：UniqueId 讀不到（實匯：連結模型的 Plan Region 為空字串）時填合成值，避免 uid 為空；標 uidSynthetic
            if (string.IsNullOrEmpty(rec.Uid))
            {
                rec.Uid = (rec.LinkInstanceUid ?? "host") + "#" + id;
                rec.UidSynthetic = true;
            }
            Data.Elements.Add(rec);
            _elemIndex[key] = rec.Index;
            Data.Stats.Elements = Data.Elements.Count;
            return rec.Index;
        }

        private readonly Dictionary<string, string[]> _viewInfoCache = new Dictionary<string, string[]>();

        /// <summary>視圖專屬元件（OwnerViewId 有效）記下所屬視圖；連結元件查的是連結文件內的視圖。</summary>
        private void NoteOwnerView(Document doc, Element e, ElementRec rec)
        {
            var oid = e.OwnerViewId;
            if (oid == null || oid.Value <= 0) return;
            rec.OwnerViewId = oid.Value;
            string k = doc.GetHashCode() + ":" + oid.Value;
            string[] vi;
            if (!_viewInfoCache.TryGetValue(k, out vi))
            {
                vi = new string[2];
                var v = doc.GetElement(oid) as View;
                if (v != null) { vi[0] = v.Name; vi[1] = v.ViewType.ToString(); }
                _viewInfoCache[k] = vi;
            }
            rec.OwnerViewName = vi[0]; rec.OwnerViewType = vi[1];
        }

        /// <summary>FamilyInstance 放置變換（模型座標，英呎）。連結模型內的實例為連結文件座標，需搭配 link 欄位。</summary>
        private static InstanceXformRec BuildXform(FamilyInstance fi, ElementRec rec)
        {
            var t = fi.GetTotalTransform();
            var x = new InstanceXformRec
            {
                Origin = new Vec3(t.Origin.X, t.Origin.Y, t.Origin.Z),
                BasisX = new Vec3(t.BasisX.X, t.BasisX.Y, t.BasisX.Z),
                BasisY = new Vec3(t.BasisY.X, t.BasisY.Y, t.BasisY.Z),
                BasisZ = new Vec3(t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z),
                FacingFlipped = fi.FacingFlipped,
                HandFlipped = fi.HandFlipped,
                Mirrored = fi.Mirrored,
                TypeId = fi.Symbol.Id.Value,
                TypeUniqueId = fi.Symbol.UniqueId,
                FamilyName = rec.Family,
                TypeName = rec.Type,
            };
            try { if (fi.Host != null) x.HostId = fi.Host.Id.Value; } catch { }
            return x;
        }

        // ---------- 半色調／填充樣式 ----------
        private static bool Valid(ElementId id) { return id != null && id != ElementId.InvalidElementId && id.Value > 0; }

        private FillStyleRec MakeStyle(Document doc, ElementId fg, Color fgc, ElementId bg, Color bgc, bool masking, string source)
        {
            var s = new FillStyleRec { Source = source, Masking = masking };
            // 0.7.21：連結文件元件的圖樣 id 屬於連結文件；fillPatterns 改用 patternKey 當 key（主檔＝圖樣 id、連結＝L<連結實例id>:<圖樣id>），同 id 不同定義不再互蓋
            long lid = ReferenceEquals(doc, _doc) ? -1 : _curLinkId;
            if (Valid(fg)) { s.FgPattern = fg.Value; if (lid >= 0) s.FgPatternKey = CutPatternMath.PatternKey(fg.Value, lid); NoteFill(doc, fg, lid); }
            if (Valid(bg)) { s.BgPattern = bg.Value; if (lid >= 0) s.BgPatternKey = CutPatternMath.PatternKey(bg.Value, lid); NoteFill(doc, bg, lid); }
            if (s.FgPattern >= 0) s.FgColor = Hex(fgc);
            if (s.BgPattern >= 0) s.BgColor = Hex(bgc);
            return s;
        }

        /// <summary>目前正在 ResolveElement 的元件所屬連結實例 id（-1＝主文件）；MakeStyle 用來給連結文件的圖樣 patternKey。</summary>
        private long _curLinkId = -1;

        private void NoteFill(Document doc, ElementId id, long linkId)
        {
            try
            {
                string key = CutPatternMath.PatternKey(id.Value, linkId);
                if (Data.FillPatterns.ContainsKey(key)) return;
                var rec = new FillPatternRec { Id = id.Value, LinkInstanceId = linkId >= 0 ? linkId : -1 };
                var fpe = doc.GetElement(id) as FillPatternElement;
                if (fpe == null) { rec.Name = "(unknown)"; Data.FillPatterns[key] = rec; return; }
                var fp = fpe.GetFillPattern();
                rec.Name = fp.Name; rec.IsSolid = fp.IsSolidFill; rec.Target = fp.Target.ToString();
                if (!rec.IsSolid)
                {
                    foreach (var g in fp.GetFillGrids())
                    {
                        var gr = new FillGridRec
                        {
                            AngleDeg = g.Angle * 180.0 / Math.PI, OriginU = g.Origin.U, OriginV = g.Origin.V,
                            Shift = g.Shift, Offset = g.Offset,
                        };
                        try { gr.Segments = new List<double>(g.GetSegments()).ToArray(); } catch { }
                        rec.Grids.Add(gr);
                    }
                }
                Data.FillPatterns[key] = rec;
            }
            catch (Exception ex) { Fail("NoteFill", ex); }
        }

        private static bool OverrideHasFill(OverrideGraphicSettings o, bool cut)
        {
            return cut ? (Valid(o.CutForegroundPatternId) || Valid(o.CutBackgroundPatternId))
                       : (Valid(o.SurfaceForegroundPatternId) || Valid(o.SurfaceBackgroundPatternId));
        }

        private FillStyleRec CutStyleOf(Document doc, OverrideGraphicSettings o, string source)
        {
            return MakeStyle(doc, o.CutForegroundPatternId, o.CutForegroundPatternColor,
                o.CutBackgroundPatternId, o.CutBackgroundPatternColor, false, source);
        }

        private void DescribeStyles(Document doc, Element e, ElementRec rec)
        {
            bool host = ReferenceEquals(doc, _doc);
            // 半色調：元件覆寫 → 類別覆寫 → 套用且可見的過濾器覆寫（只對本檔元件有效）
            if (host)
            {
                try
                {
                    var eo = _view.GetElementOverrides(e.Id);
                    if (eo.Halftone) rec.Halftone = true;
                    if (OverrideHasFill(eo, true)) rec.FillOverride = CutStyleOf(doc, eo, "elementOverride");
                }
                catch (Exception ex) { Fail("ElementOverrides", ex); }
                try
                {
                    if (e.Category != null)
                    {
                        long ck = e.Category.Id.Value;
                        bool ht;
                        if (!_catHalftone.TryGetValue(ck, out ht))
                        {
                            var co = _view.GetCategoryOverrides(e.Category.Id);
                            ht = co.Halftone;
                            _catHalftone[ck] = ht;
                            _catFill[ck] = OverrideHasFill(co, true) ? CutStyleOf(doc, co, "categoryOverride") : null;
                        }
                        if (ht) rec.Halftone = true;
                        FillStyleRec cf; _catFill.TryGetValue(ck, out cf);
                        if (cf != null) rec.CatFillOverride = cf;
                    }
                }
                catch (Exception ex) { Fail("CategoryOverrides", ex); }
                if (!rec.Halftone)
                {
                    foreach (var fid in _passFilters)
                    {
                        try
                        {
                            var pfe = doc.GetElement(fid) as ParameterFilterElement;
                            if (pfe == null || e.Category == null) continue;
                            if (!pfe.GetCategories().Contains(e.Category.Id)) continue;
                            var ef = pfe.GetElementFilter();
                            if (ef != null && !ef.PassesFilter(doc, e.Id)) continue;
                            if (_view.GetFilterOverrides(fid).Halftone) { rec.Halftone = true; break; }
                        }
                        catch { }
                    }
                }
            }
            // FilledRegion：型別的前景／背景圖樣與顏色
            var fr = e as FilledRegion;
            if (fr != null)
            {
                var frt = doc.GetElement(fr.GetTypeId()) as FilledRegionType;
                if (frt != null)
                    rec.Fill = MakeStyle(doc, frt.ForegroundPatternId, frt.ForegroundPatternColor,
                        frt.BackgroundPatternId, frt.BackgroundPatternColor, frt.IsMasking, "filledRegionType");
            }
            // 材料切面圖樣（最多 6 個）
            if (!(e is FilledRegion))
            {
                try
                {
                    int n = 0;
                    foreach (var mid in e.GetMaterialIds(false))
                    {
                        if (n >= 6) break;
                        var mat = doc.GetElement(mid) as Material;
                        if (mat == null) continue;
                        var mr = new MaterialFillRec { Id = mat.Id.Value, Name = mat.Name };
                        mr.Cut = MakeStyle(doc, mat.CutForegroundPatternId, mat.CutForegroundPatternColor,
                            mat.CutBackgroundPatternId, mat.CutBackgroundPatternColor, false, "materialCut");
                        mr.Surface = MakeStyle(doc, mat.SurfaceForegroundPatternId, mat.SurfaceForegroundPatternColor,
                            mat.SurfaceBackgroundPatternId, mat.SurfaceBackgroundPatternColor, false, "materialSurface");
                        rec.Materials.Add(mr);
                        n++;
                    }
                }
                catch (Exception ex) { Fail("Materials", ex); }
            }
        }

        private void NotePattern(LineProperties lp)
        {
            try
            {
                if (lp.PatternId == null) return;
                long pid = lp.PatternId.Value;
                if (pid <= 0 || Data.Patterns.ContainsKey(pid)) return;
                var rec = new PatternRec { Id = pid };
                var el = _doc.GetElement(lp.PatternId) as LinePatternElement;
                if (el == null) { rec.IsSolid = true; rec.Name = "(solid/unknown)"; }
                else
                {
                    var lpat = el.GetLinePattern();
                    rec.Name = lpat.Name;
                    var segs = new List<PatternSegment>();
                    foreach (var s in lpat.GetSegments())
                    {
                        SegType t = s.Type == LinePatternSegmentType.Space ? SegType.Space
                            : s.Type == LinePatternSegmentType.Dot ? SegType.Dot : SegType.Dash;
                        segs.Add(new PatternSegment(t, s.Length));
                        rec.RawSegments.Add(s.Type + ":" + s.Length.ToString("0.#######", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    rec.Dash = LinePatternMath.ToDashArray(segs);
                    rec.IsSolid = rec.Dash.Length == 0;
                }
                Data.Patterns[pid] = rec;
            }
            catch (Exception ex) { Fail("NotePattern", ex); }
        }

        private LineRec NewLine(List<double> pts, LineProperties lp, string src)
        {
            var l = new LineRec { Elem = CurrentElem, Pts = pts.ToArray(), Src = src };
            if (lp != null)
            {
                try
                {
                    l.Width = lp.LineWidth;
                    l.Color = Hex(lp.Color);
                    l.Transparency = lp.Transparency;
                    if (lp.PatternId != null && lp.PatternId.Value > 0) { l.PatternId = lp.PatternId.Value; NotePattern(lp); }
                }
                catch (Exception ex) { Fail("LineProps", ex); }
            }
            return l;
        }

        private void AddLine(LineRec l)
        {
            Data.Lines.Add(l);
            Data.Stats.Polylines++;
            Data.Stats.Segments += Math.Max(0, l.Pts.Length / 2 - 1);
            string cat = (l.Elem >= 0 ? Data.Elements[l.Elem].Cat : null) ?? "(none)";
            int c; Data.Stats.LinesByCategory.TryGetValue(cat, out c); Data.Stats.LinesByCategory[cat] = c + 1;
        }

        // ---------- IExportContext ----------
        public bool Start() { _sw.Start(); Count("Start"); return true; }

        public void Finish()
        {
            _sw.Stop();
            Count("Finish");
            Data.Stats.ElapsedMs = _sw.ElapsedMilliseconds;
            Data.Stats.Texts = Data.Texts.Count;
            Data.Stats.Fills = Data.Fills.Count;
            Data.Stats.MaxOffPlane = (_wMax >= _wMin) ? (_wMax - _wMin) : 0;
            try { LineClassifier.Run(Data); } catch (Exception ex) { Fail("Classify", ex); }
            try { FillResolver.Apply(Data); } catch (Exception ex) { Fail("FillResolve", ex); }
            AddApiGapWarnings();
            int syn = 0;
            foreach (var el in Data.Elements) if (el.UidSynthetic) syn++;
            if (syn > 0) Data.Stats.Warnings.Add("uid: " + syn + " 個元件的 Element.UniqueId 讀不到（空字串），uid 改填合成值 <連結實例uid|host>#<id> 並標 uidSynthetic；這些元件無法用 uid 與 3D 對應。");
        }

        private void AddApiGapWarnings()
        {
            var w = Data.Stats.Warnings;
            w.Add("pen: API 沒有逐線筆號；Line.pen 只由 cls 與類別物件樣式筆號推定（cut→類別切面筆號、projection／annotation→類別投影筆號），元件層級線寬覆寫（OverrideGraphicSettings.ProjectionLineWeight／CutLineWeight）不反映在 pen 上，但 w／wmm 是 Revit 實際輸出的線寬。");
            w.Add("wmm: 假設 LineProperties.LineWidth 是紙面英呎（×304.8＝mm）；官方文件未標單位，需用 PDF 向量線寬實測確認。筆號→毫米沒有 API（隨視圖比例與專案線寬表而定），故不另算。");
            w.Add("halftone: LineProperties／LineSegment 沒有半色調旗標；ht 由視圖覆寫（元件、類別、套用中且可見的過濾器）推定，視圖樣板或其他來源（例如連結模型、underlay）造成的半色調可能漏掉。");
            w.Add("fillPattern: 切面填充圖樣沒有走 IExportContext2D 的 OnPolylineSegments(IsFilled) 一定會送出的保證；實機若 fills 為 0，填充邊界需改用 includeFaces 或網頁自己由幾何算。填充圖樣名稱／線族來自元件的 FilledRegionType、元件覆寫、類別覆寫、材料切面圖樣（逐層對應不明時只能列出材料清單，resolved 為第一個有圖樣的材料）。");
            w.Add("fillPattern: 模型圖樣（Target=Model）的方位固定在模型座標，繪圖圖樣（Drafting）固定在紙面；此處只記 FillGrid 原始定義，不展開成線。");
        }

        public bool IsCanceled() { return false; }

        public RenderNodeAction OnViewBegin(ViewNode node) { Count("OnViewBegin"); return RenderNodeAction.Proceed; }
        public void OnViewEnd(ElementId elementId) { Count("OnViewEnd"); }

        public RenderNodeAction OnElementBegin(ElementId elementId) { Count("OnElementBegin(3D;不應在2D被呼叫)"); return RenderNodeAction.Proceed; }
        public void OnElementEnd(ElementId elementId) { }

        public RenderNodeAction OnInstanceBegin(InstanceNode node)
        {
            Count("OnInstanceBegin");
            try
            {
                var t = node.GetTransform();
                _xfStack.Push(_xfStack.Count > 0 ? _xfStack.Peek().Multiply(t) : t);
            }
            catch (Exception ex) { Fail("OnInstanceBegin", ex); _xfStack.Push(_xfStack.Count > 0 ? _xfStack.Peek() : Transform.Identity); }
            return RenderNodeAction.Proceed;
        }

        public void OnInstanceEnd(InstanceNode node) { if (_xfStack.Count > 0) _xfStack.Pop(); }

        public RenderNodeAction OnLinkBegin(LinkNode node)
        {
            Count("OnLinkBegin");
            try
            {
                var t = node.GetTransform();
                _xfStack.Push(_xfStack.Count > 0 ? _xfStack.Peek().Multiply(t) : t);
            }
            catch (Exception ex) { Fail("OnLinkBegin", ex); _xfStack.Push(_xfStack.Count > 0 ? _xfStack.Peek() : Transform.Identity); }
            return RenderNodeAction.Proceed;
        }

        public void OnLinkEnd(LinkNode node) { if (_xfStack.Count > 0) _xfStack.Pop(); }

        public RenderNodeAction OnFaceBegin(FaceNode node)
        {
            Count("OnFaceBegin");
            if (_opt.IncludeFaces)
            {
                try
                {
                    var pf = node.GetFace() as PlanarFace;
                    if (pf != null)
                    {
                        var n = pf.FaceNormal;
                        double d = Math.Abs(n.X * _frame.ViewDir.X + n.Y * _frame.ViewDir.Y + n.Z * _frame.ViewDir.Z);
                        if (d > 0.999)
                        {
                            var loops = pf.GetEdgesAsCurveLoops();
                            if (loops.Count > 0)
                            {
                                var pts = new List<double>();
                                foreach (var c in loops[0]) { foreach (var p in c.Tessellate()) ProjectInto(pts, p); }
                                if (pts.Count >= 6)
                                    Data.Fills.Add(new FillRec { Elem = CurrentElem, Pts = pts.ToArray() });
                            }
                        }
                    }
                }
                catch (Exception ex) { Fail("OnFaceBegin", ex); }
            }
            return RenderNodeAction.Proceed;
        }

        public void OnFaceEnd(FaceNode node) { }
        public void OnRPC(RPCNode node) { Count("OnRPC"); }
        public void OnLight(LightNode node) { }
        public void OnMaterial(MaterialNode node) { }
        public void OnPolymesh(PolymeshTopology node) { Count("OnPolymesh"); }

        // ---------- IExportContext2D ----------
        public RenderNodeAction OnElementBegin2D(ElementNode node)
        {
            Count("OnElementBegin2D");
            if (IsSelfSkipped(node))
            {
                SkippedSelfCount++;
                return RenderNodeAction.Skip;   // 不 push；OnElementEnd2D 對這個 id 也不 pop
            }
            try { _elemStack.Push(ResolveElement(node)); }
            catch (Exception ex) { Fail("OnElementBegin2D", ex); _elemStack.Push(-1); }
            return RenderNodeAction.Proceed;
        }

        public void OnElementEnd2D(ElementNode node)
        {
            if (IsSelfSkipped(node)) return;
            if (_elemStack.Count > 0) _elemStack.Pop();
        }

        public RenderNodeAction OnFaceEdge2D(FaceEdgeNode node)
        {
            Count("OnFaceEdge2D");
            Data.Stats.FaceEdges++;
            return RenderNodeAction.Proceed;
        }

        public RenderNodeAction OnFaceSilhouette2D(FaceSilhouetteNode node)
        {
            Count("OnFaceSilhouette2D");
            Data.Stats.FaceSilhouettes++;
            return RenderNodeAction.Proceed;
        }

        // ---------- IExportContextBase ----------
        public RenderNodeAction OnCurve(CurveNode node)
        {
            Count("OnCurve");
            if (!_opt.SelfTessellate) return RenderNodeAction.Proceed;
            try
            {
                var curve = node.GetCurve();
                var pts = new List<double>();
                var arc = curve as Arc;
                if (curve is Line)
                {
                    ProjectInto(pts, curve.GetEndPoint(0)); ProjectInto(pts, curve.GetEndPoint(1));
                }
                else if (arc != null && arc.IsBound)
                {
                    // 以 Arc 的起訖點與中點定義，用自己的細分
                    double a0 = arc.GetEndParameter(0), a1 = arc.GetEndParameter(1);
                    var xa = arc.XDirection; var nrm = arc.Normal; var c = arc.Center;
                    var list = CurveTessellator.SubdivideArc(new Vec3(c.X, c.Y, c.Z), new Vec3(xa.X, xa.Y, xa.Z),
                        new Vec3(nrm.X, nrm.Y, nrm.Z), arc.Radius, a0, a1, _opt.ArcTolerance);
                    foreach (var v in list) ProjectInto(pts, new XYZ(v.X, v.Y, v.Z));
                }
                else
                {
                    foreach (var p in curve.Tessellate()) ProjectInto(pts, p);
                }
                if (pts.Count >= 4) AddLine(NewLine(pts, node.LineProperties, "curve"));
            }
            catch (Exception ex) { Fail("OnCurve", ex); }
            return RenderNodeAction.Skip;
        }

        public RenderNodeAction OnPolyline(PolylineNode node)
        {
            Count("OnPolyline");
            return RenderNodeAction.Proceed;
        }

        public void OnLineSegment(LineSegment segment)
        {
            Count("OnLineSegment");
            try
            {
                var pts = new List<double>(4);
                ProjectInto(pts, segment.StartPoint);
                ProjectInto(pts, segment.EndPoint);
                AddLine(NewLine(pts, segment.LineProperties, "seg"));
            }
            catch (Exception ex) { Fail("OnLineSegment", ex); }
        }

        public void OnPolylineSegments(PolylineSegments segments)
        {
            Count("OnPolylineSegments");
            try
            {
                var verts = segments.GetVertices();
                var pts = new List<double>(verts.Count * 2);
                foreach (var p in verts) ProjectInto(pts, p);
                if (pts.Count < 4) return;
                if (segments.IsFilled && pts.Count >= 6)
                {
                    var lp = segments.LineProperties;
                    Data.Fills.Add(new FillRec { Elem = CurrentElem, Pts = pts.ToArray(), Color = lp != null ? Hex(lp.Color) : null, Transparency = lp != null ? lp.Transparency : 0 });
                }
                else
                {
                    AddLine(NewLine(pts, segments.LineProperties, "poly"));
                }
            }
            catch (Exception ex) { Fail("OnPolylineSegments", ex); }
        }

        public void OnText(TextNode node)
        {
            Count("OnText");
            try
            {
                var t = new TextRec { Elem = CurrentElem, Text = node.Text, Font = node.FontName, Color = Hex(node.Color) };
                double w;
                _frame.Project(ToVec(node.Position), out t.U, out t.V, out w);
                _frame.ProjectDir(DirVec(node.BaseDirection), out t.DirU, out t.DirV);
                _frame.ProjectDir(DirVec(node.UpDirection), out t.UpU, out t.UpV);
                t.Height = node.Height; t.FontHeight = node.FontHeight; t.Width = node.Width; t.WidthScale = node.WidthScale;
                t.HAlign = node.HorizontalAlignment.ToString(); t.VAlign = node.VerticalAlignment.ToString();
                t.Bold = node.IsBold; t.Italic = node.IsItalic; t.Underline = node.IsUnderlined;
                Data.Texts.Add(t);
            }
            catch (Exception ex) { Fail("OnText", ex); }
        }

        private Vec3 DirVec(XYZ d)
        {
            if (_xfStack.Count > 0) d = _xfStack.Peek().OfVector(d);
            return new Vec3(d.X, d.Y, d.Z);
        }
    }
}
