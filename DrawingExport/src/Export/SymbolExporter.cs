using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Newtonsoft.Json;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    public sealed class SymbolExportOptions
    {
        /// <summary>類別名稱或 BuiltInCategory 名（不分大小寫）；null／空＝視圖內所有模型類別的 FamilyInstance。</summary>
        public HashSet<string> Categories;
        public bool IncludeLinks = true;
        /// <summary>true＝連視圖 V/G 已隱藏的子類別的線也輸出（預設 false，丟棄並計數）。</summary>
        public bool IncludeHiddenSubcategories;
        /// <summary>同型實例符號一致、貼回吻合度的容差（毫米）。</summary>
        public double TolMm = 1.0;
        /// <summary>
        /// 0.7.0：true＝另取每個實例「實體」的平面輪廓（Revit 匯出圖面裡門框／門扇／設備本體的線來自實體，不在曲線裡）。
        /// 0.7.2：預設改為 true，但只對 <see cref="SolidFootprintCategories"/> 的類別做（預設門＋衛浴）；false＝完全關閉。
        /// </summary>
        public bool IncludeSolidFootprints = true;
        /// <summary>
        /// 0.7.2：加實體輪廓的 BuiltInCategory 名（預設 OST_Doors、OST_PlumbingFixtures）；null＝全部類別（請求 includeSolidFootprints:true 且沒給類別時的舊行為）。
        /// 0.7.1 實測全類別會混入柱、Site、Hardscape、豎框等，使「全部」extra 3.2% → 15.7%；只留門與衛浴時這些不受影響。
        /// </summary>
        public HashSet<string> SolidFootprintCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OST_Doors", "OST_PlumbingFixtures" };
        /// <summary>
        /// 0.7.2：Plan Region 實際生效的視圖範圍（絕對高程，英呎；通常取自 probe_plan_regions 的 bestGuess）。
        /// 實例原點落在該區域邊界內時，實體輪廓的 z 篩選改用該區域的剖切面／下緣，而不是主視圖的（API 讀不到區域的 View Range，見 schema §20.4）。
        /// </summary>
        public List<RegionRangeSpec> PlanRegionRanges = new List<RegionRangeSpec>();
        /// <summary>0.7.0：true（預設）＝完整診斷檔的符號線附 z0／z1／vis／elem，用來判斷 Revit 為何不畫某些線。</summary>
        public bool DiagCurves = true;
        /// <summary>
        /// 0.7.1：這些 BuiltInCategory 名的實例，若實例原點高於視圖剖切面（整個元件在剖切面以上）就整個略過（skipped=aboveCutModelLines）。
        /// 依據：A101 L1 的植栽（RPC 樹）原點高於剖切面的 6 棵，其 3D 模型線十字（本地 z 1.83／3.75）Revit 全不畫；原點在地面（低於剖切面）的樹，其十字（z 18）Revit 有畫。
        /// 預設只含 OST_Planting（其他類別如門的平面開啟弧，原點在剖切面以上仍會畫，不能一概過濾）。空集合＝不過濾。經驗規則，單一範例驗證。
        /// </summary>
        public HashSet<string> DropAboveCutCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OST_Planting" };
        /// <summary>
        /// 0.7.13：true＝「沒有任何曲線（skipped=noCurves）但有實體」的實例，不論類別是否在 <see cref="SolidFootprintCategories"/>，都改取實體平面輪廓當符號線
        /// （含 <see cref="IncludeSolidFootprints"/>=false 時）。預設 false（行為同 0.7.12）。
        /// 動機：L2 實測 export_family_symbols 只涵蓋 267／1,235；其中 noCurves 一類（家具、燈具、設備、柱、嵌板、豎框…）全是實體族群，預設不出符號。
        /// 風險：0.7.1 實測對全部類別開輪廓會多出柱、Site、豎框的線（extra 3.2%→15.7%）；本選項只作用於「本來完全沒有符號」的實例，不會動已有曲線者，但輪廓仍可能與 Revit 的切面＋投影不同。
        /// </summary>
        public bool FootprintForNoCurves;
        /// <summary>
        /// 0.7.14：<see cref="FootprintForNoCurves"/> 只作用於這些類別（BuiltInCategory 名或顯示名，不分大小寫，OST_ 前綴與空白可省；比對見 <see cref="Core.FootprintCategoryMath"/>）；
        /// null＝全部類別（舊版布林值 true 的行為）。0.7.13 審查實測整包開啟時 ALL recall 55.8→10.8、extra 3.1→24.7
        /// （豎框 27.2、結構柱 34.2、柱 20.3、Site 85.5），只有 Furniture（recall 100／extra 0）與 Specialty Equipment 受益，所以建議只開這兩類。
        /// </summary>
        public HashSet<string> FootprintNoCurveCategories;
        /// <summary>
        /// 0.7.22：<c>"view"</c>（預設，同 0.7.21：只輸出視圖內可見的 FamilyInstance）｜<c>"model"</c>＝輸出模型中**所有**族群實例（主文件整份文件、所有已載入連結實例，連結的標 linkInstanceId），
        /// 不看視圖的可見性（隱藏、被過濾器關掉、視圖範圍外、剖切面以上的植栽也輸出），每個實例附世界座標 bbox3d；符號線仍用 viewId 指定的平面視圖當 Options.View（只決定詳細程度與子類別可見性，
        /// 不決定哪些實例出現）。目的：網頁的符號實例清單不再來自任何答案視圖。
        /// </summary>
        public string Scope = "view";
        public bool ModelScope { get { return string.Equals(Scope, "model", StringComparison.OrdinalIgnoreCase); } }
    }

    public sealed class RegionRangeSpec
    {
        public long Id;
        public double CutFt, BottomFt;
    }

    /// <summary>
    /// 0.6.0：export_family_symbols（唯讀）。直接由 Revit 取每個 FamilyInstance 在「該平面視圖」下的符號曲線，不經匯出圖面反算：
    ///   Options{View=view, ComputeReferences=false} → get_Geometry → 遞迴展開 GeometryInstance。
    ///   GetSymbolGeometry()＝族群本地座標的符號（主要輸出）；GetInstanceGeometry()＝實際畫在模型座標的線（用來驗證與算 fit）。
    /// 兩者的差異（線數、貼回偏差）逐實例記錄在完整檔的 instances[].symbolVsInstance。
    /// 翻轉：由 FamilyInstance.GetTotalTransform（貼回基底）與 GeometryInstance.Transform（Revit 實際用的變換）的平面線性部分推導，
    ///   不看 Mirrored／HandFlipped／FacingFlipped 旗標（它們與實際翻轉不一一對應，旗標僅資訊用）。
    /// 輸出三個檔：完整診斷檔（outPath，英呎）＋ 網頁資料包 &lt;stem&gt;_symbols.json／&lt;stem&gt;_instances.json（公尺，格式同 kunyufixr SCHEMA）。
    /// 不開交易、不改模型。
    /// </summary>
    public static class SymbolExporter
    {
        private const double FtToM = 0.3048;
        private const double MmPerFt = 304.8;

        internal sealed class StyleRec
        {
            public string Cat, Sub, GsType, Color, PatName;
            public int Pen = -1;
            public long Pat = -1;
            public bool Hidden;
        }

        private sealed class RawCurve
        {
            public List<XYZ> Pts;
            public ElementId StyleId;
            public string Kind;
            public bool Direct; // 頂層直接的曲線（非來自 GeometryInstance）
            public double Z0, Z1; // 曲線點的 z 範圍（該幾何的座標系）
            public string Vis; public bool IsElem;
        }

        private sealed class LineRec
        {
            public List<P2> Pts;
            public string Kind, Cat, Sub, GsType, Color, PatName, Src, Vis;
            public int Pen = -1;
            public long Pat = -1;
            public double Z0, Z1; public bool IsElem;
        }

        private sealed class SolidRec { public Solid S; public bool Direct; public double ZMin, ZMax; }

        private sealed class Counters
        {
            public int Nested, Solids, Meshes, Points, SolidRejected;
            public List<SolidRec> SolidList = new List<SolidRec>();
            /// <summary>0.7.1：每個實體的 體積／面數／邊數／包圍盒錯誤／是否收下，最多 8 筆（診斷門的實體為何沒出輪廓）。</summary>
            public List<string> SolidDiag = new List<string>();
        }

        private sealed class InstRec
        {
            public long Id; public string Uid, Category, Bic, TypeUid, Family, TypeName; public long TypeId;
            public bool FacingFlipped, HandFlipped, Mirrored; public long HostId = -1;
            public Vec3 Origin, BX, BY, BZ; public Vec3 GOrigin, GBX, GBY, GBZ; public bool HasGi; public int GiCount;
            public double Det, GDet;
            public List<LineRec> Sym = new List<LineRec>();
            public List<List<P2>> SymPts = new List<List<P2>>();
            public List<List<P2>> InstPts = new List<List<P2>>();
            public int NestedInstances, Solids;
            public int DroppedHidden;
            public string Flip; public bool FlipOk; public string FlipGeo;
            public int SolidFootprints, SolidsSkippedByZ, SolidErrors, SolidRejected, SolidFaceNull, SolidFallback; public string SolidErrorSample;
            public List<string> SolidDiag = new List<string>();
            public string TypeKey;
            public double OwnFit = -1, TypeFit = -1, MaxDev = -1;
            public Dictionary<string, double> FlipFits = new Dictionary<string, double>();
            public string BestFlipByFit;
            public int Variant;
            public string Skip;
            public long LinkId = -1; public string LinkUid, LinkName;
            public double ZOrigin;
            public bool FootprintForNoCurvesUsed;   // 0.7.13：因 footprintForNoCurves 才取實體輪廓
            public long RegionId = -1;   // 0.7.2：實例原點所在、且有給 View Range 的 Plan Region
            public CanopyRec Canopy;     // 0.7.4：植栽（OST_Planting）的樹冠資訊（外框、型別名、樹冠／直徑類參數）
            public double[] Bbox3d;      // 0.7.22：世界座標（主模型）3D 外框 [minX,minY,minZ,maxX,maxY,maxZ]，英呎；連結實例已套連結轉換
        }

        private sealed class RegionRange { public long Id; public double Cut, Bottom; public List<double[]> Loops; }

        private static RegionRange FindRegion(List<RegionRange> rs, double x, double y)
        {
            if (rs == null) return null;
            foreach (var r in rs)
                if (ProbeMath.PointInLoops(r.Loops, x, y)) return r;   // 0.7.3：偶奇規則抽到 ProbeMath（有單元測試）
            return null;
        }

        public static object Export(Document doc, View view, SymbolExportOptions opt, string outPath)
        {
            if (!(view is ViewPlan))
                throw new ArgumentException("export_family_symbols 只支援平面視圖（FloorPlan／CeilingPlan／EngineeringPlan／AreaPlan），這個是 " + view.ViewType);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double tol = opt.TolMm / MmPerFt;
            var warnings = new List<string>();
            var patterns = new Dictionary<long, object>();
            var styleCache = new Dictionary<string, StyleRec>();
            var recs = new List<InstRec>();
            var skipCounts = new Dictionary<string, int>();
            var skipCat = new Dictionary<string, Dictionary<string, int>>();
            Action<string> skipped = k => { int c; skipCounts.TryGetValue(k, out c); skipCounts[k] = c + 1; };
            // 0.7.13：收集階段（CollectInstances）略過的實例也記類別，涵蓋率才能說出「被哪個條件濾掉」
            var collectSkipCat = new Dictionary<string, Dictionary<string, int>>();
            Action<string, string> skippedC = (k, cn) =>
            {
                skipped(k);
                Dictionary<string, int> m; if (!collectSkipCat.TryGetValue(k, out m)) collectSkipCat[k] = m = new Dictionary<string, int>();
                int v; string ck = cn ?? "(none)"; m.TryGetValue(ck, out v); m[ck] = v + 1;
            };
            // 0.7.13：視圖內全部元件（主模型）的類別分布——分母不只是 FamilyInstance（牆、樓板、樓梯、欄杆…根本不是族群實例，不可能有族群符號）
            var viewAll = new Dictionary<string, int>(); var viewFi = new Dictionary<string, int>(); int viewAllN = 0, viewFiN = 0;
            try
            {
                var allCol = opt.ModelScope ? new FilteredElementCollector(doc) : new FilteredElementCollector(doc, view.Id);
                foreach (var e in allCol.WhereElementIsNotElementType())
                {
                    string cn = null; try { cn = e.Category != null ? e.Category.Name : null; } catch { }
                    cn = cn ?? "(none)";
                    viewAllN++; int v0; viewAll.TryGetValue(cn, out v0); viewAll[cn] = v0 + 1;
                    if (e is FamilyInstance) { viewFiN++; int v1; viewFi.TryGetValue(cn, out v1); viewFi[cn] = v1 + 1; }
                }
            }
            catch (Exception ex) { warnings.Add("統計視圖內元件失敗：" + ex.GetType().Name + " " + ex.Message); }

            // 視圖的剖切高度與下緣（模型座標英呎）：實體輪廓用來判斷「被剖切／在剖切面以下」；讀不到＝不限
            double[] zRange = { double.PositiveInfinity, double.NegativeInfinity };
            try
            {
                var vr = ViewOverrides.ReadViewRange(doc, view);
                if (vr != null)
                    foreach (var pl in vr.Planes)
                    {
                        if (!pl.HasAbs) continue;
                        if (pl.Name == "cut") zRange[0] = pl.AbsFt; else if (pl.Name == "bottom") zRange[1] = pl.AbsFt;
                    }
            }
            catch (Exception ex) { warnings.Add("讀取視圖剖切高度失敗：" + ex.Message); }
            // 0.7.22：scope＝model 不看視圖的剖切高度（植栽原點高於剖切面也要輸出；實體輪廓 z 不限）
            if (opt.ModelScope)
            {
                zRange = new[] { double.PositiveInfinity, double.NegativeInfinity };
                warnings.Add("0.7.22：scope＝model：輸出主文件所有族群實例與所有已載入連結實例（不看視圖可見性、不套視圖剖切高度；植栽原點高於剖切面也輸出）；符號線的 Options.View 仍用 viewId 指定的平面視圖（只影響詳細程度與子類別可見性）。");
            }

            // 0.7.2：Plan Region 的 View Range（呼叫端給，通常取自探針結果）→ 區域邊界＋剖切面／下緣
            var regionRanges = new List<RegionRange>();
            var regionNotes = new List<object>();
            if (opt.PlanRegionRanges != null && opt.PlanRegionRanges.Count > 0)
            {
                try
                {
                    var frame = new ViewFrame(new Vec3(view.Origin.X, view.Origin.Y, view.Origin.Z), new Vec3(view.RightDirection.X, view.RightDirection.Y, view.RightDirection.Z),
                        new Vec3(view.UpDirection.X, view.UpDirection.Y, view.UpDirection.Z), new Vec3(view.ViewDirection.X, view.ViewDirection.Y, view.ViewDirection.Z));
                    var owned = PlanRegionReader.CollectOwned(doc, view.Id);
                    foreach (var spec in opt.PlanRegionRanges)
                    {
                        var e = owned.FirstOrDefault(x => x.Id.Value == spec.Id);
                        if (e == null) { warnings.Add("planRegionRanges：視圖沒有 Plan Region " + spec.Id); regionNotes.Add(new { id = spec.Id, note = "視圖沒有此區域" }); continue; }
                        try
                        {
                            var rr = PlanRegionReader.ReadPublic(doc, view, frame, e);
                            if (rr.Loops.Count == 0) { warnings.Add("planRegionRanges：區域 " + spec.Id + " 讀不到邊界"); regionNotes.Add(new { id = spec.Id, note = "沒有邊界" }); continue; }
                            regionRanges.Add(new RegionRange { Id = spec.Id, Cut = spec.CutFt, Bottom = spec.BottomFt, Loops = rr.Loops });
                        }
                        catch (Exception ex) { warnings.Add("planRegionRanges：讀取區域 " + spec.Id + " 失敗：" + ex.Message); }
                    }
                }
                catch (Exception ex) { warnings.Add("planRegionRanges 處理失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // ---------------- 主模型 ----------------
            var hostOpt = new Options { View = view, ComputeReferences = false, IncludeNonVisibleObjects = false };
            foreach (var fi in CollectInstances(doc, opt.ModelScope ? null : view.Id, opt, skippedC))
                ReadInstance(doc, view, fi, null, hostOpt, true, opt, styleCache, patterns, recs, skipped, warnings, null, zRange, regionRanges);

            // ---------------- 連結模型 ----------------
            var linkNotes = new List<object>();
            if (opt.IncludeLinks)
            {
                List<RevitLinkInstance> lis;
                // 0.7.22：scope＝model 取文件內所有連結實例（不限視圖可見）；view 維持只取視圖內可見的連結實例
                try { lis = (opt.ModelScope ? new FilteredElementCollector(doc) : new FilteredElementCollector(doc, view.Id)).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList(); }
                catch (Exception ex) { lis = new List<RevitLinkInstance>(); warnings.Add("連結收集失敗：" + ex.Message); }
                foreach (var li in lis)
                {
                    Document ldoc = null;
                    try { ldoc = li.GetLinkDocument(); } catch { }
                    if (ldoc == null) { linkNotes.Add(new { id = li.Id.Value, name = li.Name, note = "未載入" }); continue; }
                    string how; View lv = PickLinkedView(doc, view, li, ldoc, out how);
                    // 0.7.22：model 範圍找不到連結視圖時仍輸出（Options 不帶 View＝預設詳細程度），連結視圖只決定符號線的詳細程度／子類別可見性
                    if (lv == null && !opt.ModelScope) { linkNotes.Add(new { id = li.Id.Value, name = li.Name, note = "找不到可用的連結視圖：" + how }); continue; }
                    int before = recs.Count;
                    try
                    {
                        Transform lxf = li.GetTotalTransform();
                        var lopt = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
                        if (lv != null) lopt.View = lv;
                        foreach (var fi in CollectInstances(ldoc, opt.ModelScope ? null : (lv != null ? lv.Id : null), opt, skippedC))
                            ReadInstance(ldoc, view, fi, li, lopt, false, opt, styleCache, patterns, recs, skipped, warnings, lxf, zRange, regionRanges);
                        linkNotes.Add(new { id = li.Id.Value, name = li.Name, linkedView = lv != null ? lv.Name : null, viewSource = lv != null ? how : "none（scope＝model，Options 不帶 View）", instances = recs.Count - before });
                    }
                    catch (Exception ex)
                    {
                        linkNotes.Add(new { id = li.Id.Value, name = li.Name, linkedView = lv != null ? lv.Name : null, viewSource = how, error = ex.GetType().Name + ": " + ex.Message });
                    }
                }
            }

            // ---------------- 同型分群、翻轉、貼回吻合度 ----------------
            var byType = new Dictionary<string, List<InstRec>>();
            foreach (var r in recs.Where(x => x.Skip == null))
            {
                List<InstRec> l;
                if (!byType.TryGetValue(r.TypeUid, out l)) byType[r.TypeUid] = l = new List<InstRec>();
                l.Add(r);
            }
            var typeOut = new List<object>();
            var packTypes = new List<object>();
            foreach (var kv in byType)
            {
                var list = kv.Value;
                int[] sizes; string[] relFlip;
                // 0.7.0：鏡像等價算同一群；r.Flip＝把「群主符號」貼成該實例自己的符號所需的翻轉（SymPts 已含 GeometryInstance 推導的翻轉，見 ReadInstance）
                var cl = SymbolMath.ClusterMirror(list.Select(x => x.SymPts).ToList(), tol, out sizes, out relFlip);
                for (int i = 0; i < list.Count; i++) { list[i].Variant = cl[i]; list[i].Flip = relFlip[i]; }
                var first = list[0];
                double consistency = Math.Round((double)sizes[0] / list.Count, 4);
                // 0.7.0：每個「真正不同的符號群」各輸出一筆 types[]：群 0 沿用 typeUniqueId，其他群為 <typeUniqueId>#v<N>（舊的只認 typeUniqueId 的讀取端不會被蓋掉），
                // 實例的 type 指向自己群的鍵；群內實例以 flip（鏡像）相對該群主符號貼回。同型但幾何真的不同（實例參數造成）的情況因此也能貼對。
                for (int c = 0; c < sizes.Length; c++)
                {
                    var primary = list[Array.IndexOf(cl, c)];
                    string key = c == 0 ? kv.Key : kv.Key + "#v" + c;
                    foreach (var r in list) if (r.Variant == c) r.TypeKey = key;
                    var lines = primary.Sym;
                    typeOut.Add(new
                    {
                        typeUniqueId = key, baseTypeUniqueId = kv.Key, variant = c, typeId = first.TypeId, familyName = first.Family, typeName = first.TypeName, category = first.Category,
                        instances = sizes[c], typeInstances = list.Count, consistentInstances = sizes[0], consistency,
                        variants = c == 0 ? sizes.Select((n, idx) => new { index = idx, instances = n, lineCount = list[Array.IndexOf(cl, idx)].Sym.Count }).ToList() : null,
                        mirrorEquivalent = list.Count(x => x.Variant == c && x.Flip != null),
                        referenceElementId = primary.Id,
                        lines = lines.Select(l => LineJson(l, 1.0, opt.DiagCurves)).ToList(),
                    });
                    packTypes.Add(new
                    {
                        typeUniqueId = key, baseTypeUniqueId = kv.Key, variant = c, familyName = first.Family, typeName = first.TypeName, category = first.Category,
                        instances = sizes[c], typeInstances = list.Count, consistentInstances = sizes[0], consistency, source = "geometry",
                        lines = lines.Select(l => LineJson(l, FtToM, false)).ToList(),
                    });
                    // 貼回吻合度：用「該群主符號」貼到群內每個實例（網頁實際會做的事）
                    foreach (var r in list)
                    {
                        if (r.Variant != c || r.InstPts.Count == 0) continue;
                        var placed = SymbolMath.Place(primary.SymPts, r.Origin, r.BX, r.BY, r.Flip);
                        r.TypeFit = Math.Round(SymbolMath.Fit(r.InstPts, placed, tol), 4);
                    }
                }
            }

            // ---------------- 輸出 ----------------
            var instOut = new List<object>();
            var packInst = new List<object>();
            var catStats = new Dictionary<string, int[]>(); // [實例, 有 fit, fit>=0.9, 線數不同, 翻轉旗標 true]
            foreach (var r in recs)
            {
                if (r.Skip != null)
                {
                    string rk = r.Skip.StartsWith("error:") ? "error" : r.Skip;
                    Dictionary<string, int> sc; if (!skipCat.TryGetValue(rk, out sc)) skipCat[rk] = sc = new Dictionary<string, int>();
                    int scv; string ck = r.Category ?? "(none)"; sc.TryGetValue(ck, out scv); sc[ck] = scv + 1;
                    instOut.Add(new { id = r.Id, uid = r.Uid, category = r.Category, type = r.TypeUid, skipped = r.Skip, family = r.Canopy != null ? r.Family : null, typeName = r.Canopy != null ? r.TypeName : null, origin = r.Canopy != null ? new[] { r.Origin.X, r.Origin.Y, r.Origin.Z } : null, canopy = r.Canopy != null ? r.Canopy.ToJObject() : null,
                        bbox3d = BboxOut(r.Bbox3d, 1.0), linkInstanceId = r.LinkId > 0 ? (long?)r.LinkId : null });
                    continue;
                }
                int[] cs;
                if (!catStats.TryGetValue(r.Category ?? "", out cs)) catStats[r.Category ?? ""] = cs = new int[5];
                cs[0]++;
                if (r.TypeFit >= 0) { cs[1]++; if (r.TypeFit >= 0.9) cs[2]++; }
                if (r.SymPts.Count != r.InstPts.Count) cs[3]++;
                if (r.Flip != null) cs[4]++;
                instOut.Add(new
                {
                    id = r.Id, uid = r.Uid, category = r.Category, type = r.TypeUid, typeKey = r.TypeKey, variant = r.Variant,
                    origin = new[] { r.Origin.X, r.Origin.Y, r.Origin.Z }, basisX = Arr(r.BX), basisY = Arr(r.BY), basisZ = Arr(r.BZ),
                    giOrigin = r.HasGi ? Arr(r.GOrigin) : null, giBasisX = r.HasGi ? Arr(r.GBX) : null, giBasisY = r.HasGi ? Arr(r.GBY) : null, giBasisZ = r.HasGi ? Arr(r.GBZ) : null,
                    det = Math.Round(r.Det, 6), giDet = r.HasGi ? (double?)Math.Round(r.GDet, 6) : null,
                    mirrored = r.Mirrored, facingFlipped = r.FacingFlipped, handFlipped = r.HandFlipped,
                    flip = r.Flip, flipGeo = r.FlipGeo, flipDerived = r.FlipOk, flipFitByGeometry = r.BestFlipByFit,
                    flipFits = r.FlipFits.ToDictionary(k => k.Key, k => Math.Round(k.Value, 4)),
                    symbolVsInstance = new { symbolCurves = r.SymPts.Count, instanceCurves = r.InstPts.Count, ownFit = Math.Round(r.OwnFit, 4), maxDevFt = Math.Round(r.MaxDev, 5), typeFit = r.TypeFit },
                    droppedHiddenLines = r.DroppedHidden, nestedInstances = r.NestedInstances, giCount = r.GiCount,
                solids = r.Solids, solidFootprints = opt.IncludeSolidFootprints ? (int?)r.SolidFootprints : null, solidsSkippedByZ = opt.IncludeSolidFootprints ? (int?)r.SolidsSkippedByZ : null,
                solidErrors = r.SolidErrors > 0 ? (int?)r.SolidErrors : null, solidErrorSample = r.SolidErrorSample,
                    solidRejected = r.SolidRejected > 0 ? (int?)r.SolidRejected : null, solidFaceNull = r.SolidFaceNull > 0 ? (int?)r.SolidFaceNull : null,
                    solidFallback = r.SolidFallback > 0 ? (int?)r.SolidFallback : null,
                    solidDiag = opt.DiagCurves && r.SolidDiag != null && r.SolidDiag.Count > 0 ? r.SolidDiag : null,
                    region = r.RegionId > 0 ? (long?)r.RegionId : null,
                    canopy = r.Canopy != null ? r.Canopy.ToJObject() : null,
                    link = r.LinkId > 0 ? new { id = r.LinkId, uid = r.LinkUid, name = r.LinkName } : null,
                    linkInstanceId = r.LinkId > 0 ? (long?)r.LinkId : null,
                    bbox3d = BboxOut(r.Bbox3d, 1.0),
                });
                packInst.Add(new
                {
                    uid = r.Uid, id = r.Id, category = r.Category, type = r.TypeKey ?? r.TypeUid,
                    origin = new[] { r.Origin.X * FtToM, r.Origin.Y * FtToM, r.Origin.Z * FtToM },
                    basisX = Arr(r.BX), basisY = Arr(r.BY), basisZ = Arr(r.BZ),
                    mirrored = r.Mirrored, facingFlipped = r.FacingFlipped, handFlipped = r.HandFlipped,
                    flip = r.Flip, fit = r.TypeFit >= 0 ? (double?)r.TypeFit : null, det = Math.Round(r.Det, 6),
                    variant = r.Variant, source = "geometry",
                    linkUid = r.LinkUid,
                    linkInstanceId = r.LinkId > 0 ? (long?)r.LinkId : null,
                    bbox3d = BboxOut(r.Bbox3d, FtToM),
                    canopyFt = r.Canopy != null ? r.Canopy.ToJObject() : null,   // 單位英呎（本檔其餘座標是公尺；欄名帶 Ft 以免混用）
                });
            }

            var info = new
            {
                id = view.Id.Value, uniqueId = view.UniqueId, name = view.Name, viewType = view.ViewType.ToString(), scale = SafeScale(view),
                origin = Arr(new Vec3(view.Origin.X, view.Origin.Y, view.Origin.Z)),
            };
            var patObj = patterns;

            // 0.7.13：涵蓋率——每一個「沒有符號」的元件被哪個條件濾掉（收集階段＋讀取階段合併），以及根本不是 FamilyInstance 的元件類別
            var reasonAll = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
            Action<string, Dictionary<string, int>> mergeReason = (rk, m) =>
            {
                SortedDictionary<string, int> t; if (!reasonAll.TryGetValue(rk, out t)) reasonAll[rk] = t = new SortedDictionary<string, int>(StringComparer.Ordinal);
                foreach (var kv2 in m) { int v; t.TryGetValue(kv2.Key, out v); t[kv2.Key] = v + kv2.Value; }
            };
            foreach (var kv2 in collectSkipCat) mergeReason("collect:" + kv2.Key, kv2.Value);
            foreach (var kv2 in skipCat) mergeReason("read:" + kv2.Key, kv2.Value);
            var usedByCat = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var r2 in recs.Where(x => x.Skip == null)) { int v; string ck = r2.Category ?? "(none)"; usedByCat.TryGetValue(ck, out v); usedByCat[ck] = v + 1; }
            var notFiHost = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv2 in viewAll) { int fi2; viewFi.TryGetValue(kv2.Key, out fi2); if (kv2.Value - fi2 > 0) notFiHost[kv2.Key] = kv2.Value - fi2; }
            var coverage = new
            {
                note = "分母不是只有 FamilyInstance：hostNotFamilyInstance（牆、樓板、樓梯、欄杆、帷幕牆…）不是族群實例，不會有族群符號；真正的涵蓋率看 familyInstancesTotal 對 used。",
                hostViewElements = viewAllN,
                hostFamilyInstances = viewFiN,
                hostNotFamilyInstanceTotal = viewAllN - viewFiN,
                hostNotFamilyInstance = notFiHost,
                collectSkippedTotal = collectSkipCat.Values.Sum(m => m.Values.Sum()),
                readAttemptedTotal = recs.Count,
                familyInstancesTotal = collectSkipCat.Values.Sum(m => m.Values.Sum()) + recs.Count,
                used = recs.Count(x => x.Skip == null),
                usedHost = recs.Count(x => x.Skip == null && x.LinkId < 0),
                usedLinked = recs.Count(x => x.Skip == null && x.LinkId > 0),
                usedByCategory = usedByCat,
                notUsedByReason = reasonAll,
                footprintForNoCurvesInstances = recs.Count(x => x.FootprintForNoCurvesUsed),
                footprintForNoCurvesEnabled = opt.FootprintForNoCurves,
                footprintCategories = opt.FootprintForNoCurves ? Core.FootprintCategoryMath.Describe(opt.FootprintNoCurveCategories) : null,
                footprintCategoriesAll = opt.FootprintForNoCurves && opt.FootprintNoCurveCategories == null,
            };
            var stats = new
            {
                coverage,
                scope = opt.ModelScope ? "model" : "view",
                instancesWithBbox3d = recs.Count(x => x.Bbox3d != null),
                instancesLinked = recs.Count(x => x.LinkId > 0),
                instancesRead = recs.Count,
                instancesUsed = recs.Count(x => x.Skip == null),
                types = byType.Count,
                skippedReasons = skipCounts,
                droppedHiddenLines = recs.Sum(x => x.DroppedHidden),
                solidFootprints = opt.IncludeSolidFootprints ? (int?)recs.Sum(x => x.SolidFootprints) : null,
                solidsRejected = opt.IncludeSolidFootprints ? (int?)recs.Sum(x => x.SolidRejected) : null,
                solidsFaceNull = opt.IncludeSolidFootprints ? (int?)recs.Sum(x => x.SolidFaceNull) : null,
                solidFallbackFootprints = opt.IncludeSolidFootprints ? (int?)recs.Sum(x => x.SolidFallback) : null,
                viewDetailLevel = ViewDetail(view), cutZFt = double.IsInfinity(zRange[0]) ? (double?)null : zRange[0], bottomZFt = double.IsInfinity(zRange[1]) ? (double?)null : zRange[1],
                byCategory = catStats.ToDictionary(k => k.Key, k => new { instances = k.Value[0], withFit = k.Value[1], fitGe90 = k.Value[2], curveCountDiffersFromInstanceGeometry = k.Value[3], flipped = k.Value[4] }),
                flipDerivedFailed = recs.Count(x => x.Skip == null && !x.FlipOk && x.HasGi),
                // 0.7.0：SymPts 已含 GeometryInstance 推導的翻轉，自己的符號以 total transform 貼回應最吻合於「不翻」；最佳為其他翻轉＝推導假設不成立
                flipDisagreesWithGeometry = recs.Count(x => x.Skip == null && x.HasGi && x.BestFlipByFit != null && x.BestFlipByFit != "none" && x.FlipFits.Count > 0 && FlipFitTop(x) > 0),
                mirrorEquivalentInstances = recs.Count(x => x.Skip == null && x.Flip != null),
                skippedByReasonAndCategory = skipCat.ToDictionary(k => k.Key, k => k.Value),
                links = linkNotes,
                regionRangeNotes = regionNotes.Count > 0 ? regionNotes : null,
                regionRangesApplied =regionRanges.Select(x => new { id = x.Id, cutFt = x.Cut, bottomFt = x.Bottom, instances = recs.Count(q => q.RegionId == x.Id) }).ToList(),
                elapsedMs = sw.ElapsedMilliseconds,
            };

            var exporter = "RevitDrawingExport " + Server.CommandRouter.Version;
            var full = new
            {
                schema = "revit-family-symbols-direct", version = 1, units = "feet", exporter,
                exportedAtUtc = DateTime.UtcNow.ToString("o"), view = info,
                options = new { scope = opt.ModelScope ? "model" : "view", categories = opt.Categories == null ? null : opt.Categories.ToArray(), opt.IncludeLinks, opt.IncludeHiddenSubcategories, tolMm = opt.TolMm, opt.IncludeSolidFootprints, solidFootprintCategories = opt.SolidFootprintCategories == null ? null : opt.SolidFootprintCategories.ToArray(), planRegionRanges = opt.PlanRegionRanges.Select(x => new { id = x.Id, cutFt = x.CutFt, bottomFt = x.BottomFt }).ToArray(), opt.DiagCurves, dropAboveCutCategories = opt.DropAboveCutCategories == null ? null : opt.DropAboveCutCategories.ToArray(), footprintForNoCurves = opt.FootprintForNoCurves, footprintCategories = opt.FootprintForNoCurves ? Core.FootprintCategoryMath.Describe(opt.FootprintNoCurveCategories) : null },
                linePatterns = patObj, stats, warnings, symbols = typeOut, instances = instOut,
            };
            var pack1 = new
            {
                schema = "drawing2d-symbols", version = 1, units = "m",
                source = new { exporter, source = "geometry", view = info, tolMm = opt.TolMm, note = "直接取自 Revit 族群幾何（GetSymbolGeometry），非匯出圖面反算；線只有筆號 pen 與顏色，沒有逐線 w／wmm（拿不到）" },
                linePatterns = patObj, types = packTypes,
            };
            var pack2 = new { schema = "drawing2d-symbol-instances", version = 1, units = "m", instances = packInst };

            string symPath = null, instPath = null; long bytes = 0;
            if (!string.IsNullOrWhiteSpace(outPath))
            {
                var dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string stem = Path.Combine(dir ?? "", Path.GetFileNameWithoutExtension(outPath));
                symPath = stem + "_symbols.json"; instPath = stem + "_instances.json";
                Write(outPath, full); Write(symPath, pack1); Write(instPath, pack2);
                bytes = new FileInfo(outPath).Length;
            }
            sw.Stop();
            return new
            {
                outPath, symbolsPath = symPath, instancesPath = instPath, bytes,
                view = info, stats, warnings,
            };
        }

        /// <summary>0.7.22：bbox3d 輸出（乘 factor：英呎→公尺用 FtToM）；沒有外框回 null。</summary>
        private static double[] BboxOut(double[] bb, double factor)
        {
            if (bb == null || bb.Length < 6) return null;
            var o = new double[6];
            for (int i = 0; i < 6; i++) o[i] = Math.Round(bb[i] * factor, 5);
            return o;
        }

        private static double FlipFitTop(InstRec r) { return r.FlipFits.Count == 0 ? 0 : r.FlipFits.Values.Max(); }

        private static void Write(string path, object o)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                var ser = new JsonSerializer { Formatting = Formatting.None, NullValueHandling = NullValueHandling.Ignore };
                ser.Serialize(w, o);
            }
        }

        private static object LineJson(LineRec l, double scale, bool diag)
        {
            var p = new double[l.Pts.Count * 2];
            for (int i = 0; i < l.Pts.Count; i++) { p[2 * i] = Math.Round(l.Pts[i].X * scale, 7); p[2 * i + 1] = Math.Round(l.Pts[i].Y * scale, 7); }
            return new
            {
                p, cls = "symbol", kind = l.Kind, cat = l.Cat, sub = l.Sub, gsType = l.GsType,
                pen = l.Pen >= 0 ? (int?)l.Pen : null, c = l.Color, pat = l.Pat > 0 ? (long?)l.Pat : null, patName = l.PatName, src = l.Src,
                // 診斷（0.7.0）：曲線在其幾何座標系的 z 範圍、Visibility、是否直接來自元件；Revit 沒畫但這裡有的線，用這些欄位找規則
                z0 = diag ? (double?)Math.Round(l.Z0 * scale, 5) : null, z1 = diag ? (double?)Math.Round(l.Z1 * scale, 5) : null,
                vis = diag ? l.Vis : null, elem = diag ? (bool?)l.IsElem : null,
            };
        }

        private static double[] Arr(Vec3 v) { return new[] { Math.Round(v.X, 9), Math.Round(v.Y, 9), Math.Round(v.Z, 9) }; }
        private static int SafeScale(View v) { try { return v.Scale; } catch { return 0; } }
        private static string ViewDetail(View v) { try { return v.DetailLevel.ToString(); } catch { return null; } }

        // ---------------------------------------------------------------- 收集
        private static IEnumerable<FamilyInstance> CollectInstances(Document d, ElementId viewId, SymbolExportOptions opt, Action<string, string> skipped)
        {
            // 0.7.22：viewId＝null（scope＝model）→ 整份文件的所有族群實例，不看視圖可見性
            var col = (viewId == null ? new FilteredElementCollector(d) : new FilteredElementCollector(d, viewId)).OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType();
            foreach (var e in col)
            {
                var fi = e as FamilyInstance;
                if (fi == null || fi.Symbol == null) continue;
                var cat = fi.Category;
                if (cat == null) { skipped("noCategory", null); continue; }
                try { if (fi.OwnerViewId != null && fi.OwnerViewId.Value > 0) { skipped("viewSpecific", cat.Name); continue; } } catch { }
                if (cat.CategoryType != CategoryType.Model) { skipped("annotationCategory", cat.Name); continue; }
                if (opt.Categories != null && opt.Categories.Count > 0)
                {
                    string bic = null;
                    try { bic = cat.BuiltInCategory.ToString(); } catch { }
                    if (!opt.Categories.Contains(cat.Name.ToLowerInvariant()) && (bic == null || !opt.Categories.Contains(bic.ToLowerInvariant())))
                    { skipped("categoryFilter", cat.Name); continue; }
                }
                try { if (fi.SuperComponent != null) { skipped("subComponent", cat.Name); continue; } } catch { }
                yield return fi;
            }
        }

        /// <summary>連結視圖：優先用主視圖的 GetLinkOverrides（ByLinkView）；沒有則找連結文件內標高最接近的平面視圖（啟發式，how 會標明）。</summary>
        private static View PickLinkedView(Document host, View hostView, RevitLinkInstance li, Document ldoc, out string how)
        {
            how = null;
            try
            {
                var gs = hostView.GetLinkOverrides(li.Id) ?? hostView.GetLinkOverrides(li.GetTypeId());
                if (gs != null && gs.LinkedViewId != null && gs.LinkedViewId.Value > 0)
                {
                    var v = ldoc.GetElement(gs.LinkedViewId) as View;
                    if (v != null) { how = "linkOverride"; return v; }
                }
            }
            catch (Exception ex) { how = "GetLinkOverrides 失敗：" + ex.Message; }
            try
            {
                double hostZ = double.NaN;
                var vp = hostView as ViewPlan;
                if (vp != null && vp.GenLevel != null) hostZ = vp.GenLevel.ProjectElevation;
                if (double.IsNaN(hostZ)) { how = (how ?? "") + " 主視圖沒有 GenLevel"; return null; }
                var lxf = li.GetTotalTransform();
                View best = null; double bestD = double.MaxValue;
                foreach (var v in new FilteredElementCollector(ldoc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>())
                {
                    if (v.IsTemplate || v.ViewType != ViewType.FloorPlan) continue;
                    try { if (v.GetPrimaryViewId() != null && v.GetPrimaryViewId().Value > 0) continue; } catch { }
                    if (v.GenLevel == null) continue;
                    double z = lxf.OfPoint(new XYZ(0, 0, v.GenLevel.ProjectElevation)).Z;
                    double dz = Math.Abs(z - hostZ);
                    if (dz < bestD) { bestD = dz; best = v; }
                }
                if (best != null) { how = "heuristic:nearestLevel(dz=" + bestD.ToString("0.###", CultureInfo.InvariantCulture) + "ft)"; return best; }
            }
            catch (Exception ex) { how = (how ?? "") + " 找連結視圖失敗：" + ex.Message; }
            return null;
        }

        // ---------------------------------------------------------------- 單一實例
        private static void ReadInstance(Document d, View hostView, FamilyInstance fi, RevitLinkInstance li, Options gopt, bool isHost,
            SymbolExportOptions opt, Dictionary<string, StyleRec> styleCache, Dictionary<long, object> patterns,
            List<InstRec> recs, Action<string> skipped, List<string> warnings, Transform linkXf = null, double[] zRange = null, List<RegionRange> regionRanges = null)
        {
            var r = new InstRec
            {
                Id = fi.Id.Value, Uid = fi.UniqueId, Category = fi.Category != null ? fi.Category.Name : null,
                TypeUid = fi.Symbol.UniqueId, TypeId = fi.Symbol.Id.Value,
                Family = fi.Symbol.Family != null ? fi.Symbol.Family.Name : fi.Symbol.FamilyName, TypeName = fi.Symbol.Name,
                FacingFlipped = fi.FacingFlipped, HandFlipped = fi.HandFlipped, Mirrored = fi.Mirrored,
            };
            try { if (fi.Category != null) r.Bic = fi.Category.BuiltInCategory.ToString(); } catch { }
            try { if (fi.Host != null) r.HostId = fi.Host.Id.Value; } catch { }
            if (li != null) { r.LinkId = li.Id.Value; r.LinkUid = li.UniqueId; r.LinkName = li.Name; }
            // 0.7.22：世界座標 3D 外框（連結實例套連結轉換；用 ElementExtent.ReadBox，與 export_view_2d 的 bbox3d 同法）。所有實例都有（含被略過者）
            try { var tmpBox = new ElementRec(); ElementExtent.ReadBox(fi, linkXf, tmpBox); r.Bbox3d = tmpBox.Bbox3d; } catch { }
            // 0.7.4：植栽輸出樹冠資訊（含被略過的實例：網頁要用它們合成樹冠圓）
            try { if (r.Bic == "OST_Planting") r.Canopy = ElementExtent.ReadCanopy(d, fi, linkXf, null); } catch { }
            // 連結元件的 UniqueId 只在連結文件內唯一：與 export_view_2d 一致，不另行合成，link 欄位另外標示
            try
            {
                Transform tot = fi.GetTotalTransform();
                if (linkXf != null) tot = linkXf.Multiply(tot);
                r.Origin = V(tot.Origin); r.BX = V(tot.BasisX); r.BY = V(tot.BasisY); r.BZ = V(tot.BasisZ);
                r.Det = SymbolMath.Det3(r.BX, r.BY, r.BZ);
                r.ZOrigin = tot.Origin.Z;

                if (Math.Abs(r.BX.Z) > 1e-6 || Math.Abs(r.BY.Z) > 1e-6) { r.Skip = "nonVertical"; recs.Add(r); return; }

                // 0.7.1：植栽等「元件整個在剖切面以上」者，Revit 不畫其 3D 模型線（十字），略過整個實例（Revit 匯出的線照用）
                if (opt.DropAboveCutCategories != null && opt.DropAboveCutCategories.Count > 0 && r.Bic != null && opt.DropAboveCutCategories.Contains(r.Bic)
                    && zRange != null && !double.IsInfinity(zRange[0]) && r.ZOrigin > zRange[0] + 1e-6)
                { r.Skip = "aboveCutModelLines"; recs.Add(r); return; }

                GeometryElement ge = fi.get_Geometry(gopt);
                if (ge == null) { r.Skip = "noGeometry"; recs.Add(r); return; }

                // --- 符號（族群本地座標）與實際畫出的線（模型座標） ---
                var symRaw = new List<RawCurve>(); var instRaw = new List<RawCurve>();
                var cs = new Counters(); var ci = new Counters();
                Transform giXf = null; int giCount = 0;
                foreach (var go in ge)
                {
                    var gi = go as GeometryInstance;
                    if (gi != null)
                    {
                        giCount++;
                        if (giXf == null) giXf = gi.Transform;
                        Walk(gi.GetSymbolGeometry(), 1, symRaw, cs, false);
                        Walk(gi.GetInstanceGeometry(), 1, instRaw, ci, false);
                    }
                    else
                    {
                        Walk2(go, symRaw, cs, true);
                        Walk2(go, instRaw, ci, true);
                    }
                }
                r.GiCount = giCount; r.NestedInstances = cs.Nested; r.Solids = cs.Solids;
                r.SolidRejected = cs.SolidRejected; r.SolidDiag = cs.SolidDiag;
                if (giXf != null)
                {
                    Transform g = linkXf != null ? linkXf.Multiply(giXf) : giXf;
                    r.HasGi = true; r.GOrigin = V(g.Origin); r.GBX = V(g.BasisX); r.GBY = V(g.BasisY); r.GBZ = V(g.BasisZ);
                    r.GDet = SymbolMath.Det3(r.GBX, r.GBY, r.GBZ);
                    bool ok; r.FlipGeo = SymbolMath.DeriveFlip(r.BX, r.BY, r.GBX, r.GBY, out ok); r.FlipOk = ok;
                }
                // 0.7.0：本地符號一律換算成「以 GetTotalTransform 貼回」的座標（把 GeometryInstance 推導的翻轉先吃掉），之後 SymPts 對 total transform 不再需要翻轉
                double fsx = r.FlipGeo != null && r.FlipGeo.IndexOf('x') >= 0 ? -1 : 1;
                double fsy = r.FlipGeo != null && r.FlipGeo.IndexOf('y') >= 0 ? -1 : 1;

                Transform inv = null;
                Transform totForInv = fi.GetTotalTransform();
                try { inv = totForInv.Inverse; } catch { }
                foreach (var c in symRaw)
                {
                    var pts = new List<P2>(c.Pts.Count);
                    foreach (var p in c.Pts)
                    {
                        XYZ q = p;
                        if (c.Direct)
                        {
                            // 頂層直接曲線在 GetInstanceGeometry 之外，視為模型座標（連結為連結文件座標），以 GetTotalTransform 反推本地
                            if (inv == null) { q = null; break; }
                            q = inv.OfPoint(p);
                        }
                        pts.Add(c.Direct ? new P2(q.X, q.Y) : new P2(fsx * q.X, fsy * q.Y));
                    }
                    if (pts.Count < 2) continue;
                    var st = ResolveStyle(d, hostView, c.StyleId, isHost, styleCache, patterns);
                    if (st.Hidden && !opt.IncludeHiddenSubcategories) { r.DroppedHidden++; continue; }
                    r.Sym.Add(new LineRec
                    {
                        Pts = pts, Kind = c.Kind, Cat = st.Cat, Sub = st.Sub, GsType = st.GsType, Color = st.Color, PatName = st.PatName,
                        Pen = st.Pen, Pat = st.Pat, Src = c.Direct ? "direct" : "symbolGeometry",
                        Z0 = c.Z0, Z1 = c.Z1, Vis = c.Vis, IsElem = c.IsElem,
                    });
                    r.SymPts.Add(pts);
                }
                // 實體的平面輪廓。Revit 匯出圖面中門框／門扇／設備本體的線來自實體（切面與投影），不是曲線。
                // 0.7.2：只對 SolidFootprintCategories 的類別做（預設門＋衛浴）；實例若在有給 View Range 的 Plan Region 內，z 篩選改用該區域的剖切面／下緣
                // 0.7.13：footprintForNoCurves＝完全沒有曲線的實例不論類別都取實體輪廓
                bool catWantsFootprint = opt.IncludeSolidFootprints && (opt.SolidFootprintCategories == null || (r.Bic != null && opt.SolidFootprintCategories.Contains(r.Bic)));
                bool noCurveFallback = opt.FootprintForNoCurves && r.Sym.Count == 0 && !catWantsFootprint && Core.FootprintCategoryMath.Matches(opt.FootprintNoCurveCategories, r.Bic, r.Category);
                if (cs.SolidList.Count > 0 && (catWantsFootprint || noCurveFallback))
                {
                    if (noCurveFallback) r.FootprintForNoCurvesUsed = true;
                    double[] zEff = zRange;
                    var reg = FindRegion(regionRanges, r.Origin.X, r.Origin.Y);
                    if (reg != null) { zEff = new[] { reg.Cut, reg.Bottom }; r.RegionId = reg.Id; }
                    AddSolidFootprints(d, hostView, cs.SolidList,
                        giXf != null ? (linkXf != null ? linkXf.Multiply(giXf) : giXf) : (linkXf != null ? linkXf.Multiply(totForInv) : totForInv),
                        linkXf, inv, fsx, fsy, isHost, opt, styleCache, patterns, r, zEff);
                }
                foreach (var c in instRaw)
                {
                    var pts = new List<P2>(c.Pts.Count);
                    foreach (var p in c.Pts)
                    {
                        XYZ q = linkXf != null ? linkXf.OfPoint(p) : p;
                        pts.Add(new P2(q.X, q.Y));
                    }
                    if (pts.Count < 2) continue;
                    var st = ResolveStyle(d, hostView, c.StyleId, isHost, styleCache, patterns);
                    if (st.Hidden && !opt.IncludeHiddenSubcategories) continue;
                    r.InstPts.Add(pts);
                }
                if (r.SymPts.Count == 0) { r.Skip = "noCurves"; recs.Add(r); return; }

                // --- 吻合度：以各種翻轉把本實例自己的符號貼回，對實際畫出的線 ---
                double tol = opt.TolMm / MmPerFt;
                if (r.InstPts.Count > 0)
                {
                    foreach (var f in new string[] { null, "x", "y", "xy" })
                    {
                        var placed = SymbolMath.Place(r.SymPts, r.Origin, r.BX, r.BY, f);
                        r.FlipFits[f ?? "none"] = SymbolMath.Fit(r.InstPts, placed, tol);
                    }
                    r.BestFlipByFit = r.FlipFits.OrderByDescending(k => k.Value).First().Key;
                    var own = SymbolMath.Place(r.SymPts, r.Origin, r.BX, r.BY, null);
                    r.OwnFit = SymbolMath.Fit(r.InstPts, own, tol);
                    r.MaxDev = SymbolMath.MaxDeviation(own, r.InstPts);
                }
                recs.Add(r);
            }
            catch (Exception ex)
            {
                r.Skip = "error:" + ex.GetType().Name + ":" + ex.Message;
                recs.Add(r);
                if (warnings.Count < 20) warnings.Add("實例 " + r.Id + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static Vec3 V(XYZ p) { return new Vec3(p.X, p.Y, p.Z); }

        // ---------------------------------------------------------------- 幾何遞迴
        /// <summary>展開 GeometryElement 內的曲線；巢狀 GeometryInstance 以 GetInstanceGeometry() 展開（座標落在其父層座標系）。</summary>
        private static void Walk(GeometryElement ge, int depth, List<RawCurve> res, Counters c, bool direct)
        {
            if (ge == null || depth > 6) return;
            foreach (var go in ge)
            {
                var gi = go as GeometryInstance;
                if (gi != null) { c.Nested++; Walk(gi.GetInstanceGeometry(), depth + 1, res, c, direct); }
                else Walk2(go, res, c, direct);
            }
        }

        private static void Walk2(GeometryObject go, List<RawCurve> res, Counters c, bool direct)
        {
            var curve = go as Curve;
            if (curve != null)
            {
                if (!curve.IsBound) return;
                IList<XYZ> pts;
                try { pts = curve.Tessellate(); } catch { return; }
                var rc = new RawCurve { Pts = pts.ToList(), StyleId = curve.GraphicsStyleId, Kind = curve.GetType().Name, Direct = direct };
                Diag(rc, go);
                res.Add(rc);
                return;
            }
            var pl = go as PolyLine;
            if (pl != null)
            {
                var rp = new RawCurve { Pts = pl.GetCoordinates().ToList(), StyleId = pl.GraphicsStyleId, Kind = "PolyLine", Direct = direct };
                Diag(rp, go);
                res.Add(rp);
                return;
            }
            var sol = go as Solid;
            if (sol != null)
            {
                c.Solids++;
                // 0.7.1：0.7.0 的門 83 個實體 0 個出輪廓、也沒錯誤（原因不明：體積／面數檢查或包圍盒例外被靜默吞掉）。
                // 改成：面數>0 就收（體積≤0 的開殼實體也收，由 ExtrusionAnalyzer 或平面面備案處理）；包圍盒失敗改由邊的端點算 z 範圍；每個實體記一筆診斷字串
                double vol = double.NaN; int faces = -1, edges = -1; string bbErr = null; bool accepted = false;
                try { vol = sol.Volume; } catch (Exception ex) { bbErr = "volume:" + ex.GetType().Name; }
                try { faces = sol.Faces.Size; } catch (Exception ex) { bbErr = (bbErr ?? "") + " faces:" + ex.GetType().Name; }
                try { edges = sol.Edges.Size; } catch { }
                if (faces > 0)
                {
                    double zmin = double.MaxValue, zmax = double.MinValue;
                    try
                    {
                        var bb = sol.GetBoundingBox();
                        foreach (var x in new[] { bb.Min.X, bb.Max.X }) foreach (var y in new[] { bb.Min.Y, bb.Max.Y }) foreach (var z in new[] { bb.Min.Z, bb.Max.Z })
                        { var q = bb.Transform.OfPoint(new XYZ(x, y, z)); zmin = Math.Min(zmin, q.Z); zmax = Math.Max(zmax, q.Z); }
                    }
                    catch (Exception ex)
                    {
                        bbErr = (bbErr ?? "") + " bbox:" + ex.GetType().Name;
                        zmin = double.MaxValue; zmax = double.MinValue;
                        try
                        {
                            foreach (Edge e in sol.Edges) foreach (XYZ q in e.Tessellate()) { zmin = Math.Min(zmin, q.Z); zmax = Math.Max(zmax, q.Z); }
                        }
                        catch (Exception ex2) { bbErr += " edges:" + ex2.GetType().Name; }
                    }
                    if (zmin <= zmax) { c.SolidList.Add(new SolidRec { S = sol, Direct = direct, ZMin = zmin, ZMax = zmax }); accepted = true; }
                }
                if (!accepted) c.SolidRejected++;
                if (c.SolidDiag.Count < 8)
                    c.SolidDiag.Add("vol=" + (double.IsNaN(vol) ? "?" : vol.ToString("0.#####", CultureInfo.InvariantCulture)) + " faces=" + faces + " edges=" + edges
                        + " direct=" + direct + " accepted=" + accepted + (bbErr != null ? " err=" + bbErr : ""));
                return;
            }
            if (go is Solid) c.Solids++;
            else if (go is Mesh) c.Meshes++;
            else if (go is Autodesk.Revit.DB.Point) c.Points++;
        }

        private static void Diag(RawCurve rc, GeometryObject go)
        {
            double z0 = double.MaxValue, z1 = double.MinValue;
            foreach (var p in rc.Pts) { z0 = Math.Min(z0, p.Z); z1 = Math.Max(z1, p.Z); }
            rc.Z0 = z0; rc.Z1 = z1;
            try { rc.Vis = go.Visibility.ToString(); } catch { }
            try { rc.IsElem = go.IsElementGeometry; } catch { }
        }

        /// <summary>
        /// 0.7.0（實驗）：每個實體用 ExtrusionAnalyzer 沿 z 投影到平面，取外輪廓（含孔）當成平面線。
        /// 只收「z 範圍與 [視圖下緣, 剖切面] 有交集」的實體（被剖或在剖切面以下，Revit 會畫；整個在剖切面以上者不畫）。
        /// 座標：GeometryInstance 內的實體在族群本地座標，直接當符號線（已套 GeometryInstance 推導的翻轉）；頂層實體在模型座標，以 inv 反推本地。
        /// z 判斷用 toModel（GeometryInstance.Transform，含連結變換）把實體 z 範圍轉到主模型。
        /// 限制：Revit 畫的是「切面輪廓＋剖切面以下的投影外緣」，非柱狀（越往上越寬）的實體輪廓會與 Revit 不同；實體被遮擋、
        /// 族群「平面不顯示」（FamilyElementVisibility）的實體 API 讀不到，可能多出線——所以預設關，用 compare_symbols.py 按類別驗證。
        /// </summary>
        private static void AddSolidFootprints(Document d, View hostView, List<SolidRec> solids, Transform toModel, Transform linkXf, Transform inv,
            double fsx, double fsy, bool isHost, SymbolExportOptions opt, Dictionary<string, StyleRec> styleCache, Dictionary<long, object> patterns,
            InstRec r, double[] zRange)
        {
            double cutZ = zRange != null ? zRange[0] : double.PositiveInfinity;
            double botZ = zRange != null ? zRange[1] : double.NegativeInfinity;
            foreach (var sr in solids)
            {
                try
                {
                    double zlo = sr.ZMin, zhi = sr.ZMax;
                    if (!sr.Direct && toModel != null)
                    {
                        double a = toModel.OfPoint(new XYZ(0, 0, sr.ZMin)).Z, b = toModel.OfPoint(new XYZ(0, 0, sr.ZMax)).Z;
                        zlo = Math.Min(a, b); zhi = Math.Max(a, b);   // toModel＝本地→主模型（含實例高度、連結變換）
                    }
                    else if (sr.Direct && linkXf != null)
                    {
                        zlo = linkXf.OfPoint(new XYZ(0, 0, sr.ZMin)).Z; zhi = linkXf.OfPoint(new XYZ(0, 0, sr.ZMax)).Z;
                    }
                    // 0.7.2：薄片（z 厚度 ≤ 0.01 ft 的單面「實體」，門的切面輪廓片就是這種）的 z 判斷改成含邊界（容差 0.02 ft）。
                    // 0.7.1 的 A101 L1 門：每個門有 1 片被 z 篩掉，推論是片剛好落在剖切面（本地 z＝剖切高度，例如門在 −5.9167、剖切面 −1.9167 ⇒ 片在 −1.9167，原條件 zlo >= cutZ 剛好砍掉）；
                    // 在 Plan Region 內的門則是因為用了主視圖的範圍。厚實體維持原本的嚴格判斷（剛好貼在剖切面上或下緣上的體積不畫）。
                    bool sheet, aboveCut, belowBottom;
                    ProbeMath.ClassifyZ(zlo, zhi, cutZ, botZ, out sheet, out aboveCut, out belowBottom);   // 0.7.3：抽到 ProbeMath（有單元測試）
                    string zInfo = "z=" + zlo.ToString("0.###", CultureInfo.InvariantCulture) + (sheet ? "(sheet)" : ".." + zhi.ToString("0.###", CultureInfo.InvariantCulture))
                        + " cut=" + (double.IsInfinity(cutZ) ? "-" : cutZ.ToString("0.###", CultureInfo.InvariantCulture)) + " bot=" + (double.IsInfinity(botZ) ? "-" : botZ.ToString("0.###", CultureInfo.InvariantCulture))
                        + (r.RegionId > 0 ? " region=" + r.RegionId : "");
                    // 0.7.3：剖切面以上的薄片若是「底在剖切面以下的垂直柱體」的頂面（門框、門扇片），Revit 畫的是柱體在剖切面的切面輪廓＝頂面輪廓，不能篩掉
                    if (aboveCut && !belowBottom && ProbeMath.SheetSpansCut(sheet, zlo, r.ZOrigin, cutZ))
                    {
                        aboveCut = false;
                        zInfo += " spanCut=origin" + r.ZOrigin.ToString("0.###", CultureInfo.InvariantCulture);
                    }
                    if (aboveCut || belowBottom)
                    {
                        r.SolidsSkippedByZ++;
                        if (r.SolidDiag.Count < 16) r.SolidDiag.Add(zInfo + " skip=" + (aboveCut ? "aboveCut" : "belowBottom"));
                        continue;
                    }
                    IList<CurveLoop> loops = null; string via = null;
                    if (sheet)
                    {
                        // 薄片：ExtrusionAnalyzer 一定失敗（沒有體積），直接取水平平面面的邊界
                        loops = PlanarFootprintLoops(sr.S);
                        if (loops != null && loops.Count > 0) { r.SolidFallback++; via = "planar"; }
                    }
                    if (loops == null || loops.Count == 0)
                    {
                        try
                        {
                            var plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, sr.ZMin - 1.0));
                            var ea = ExtrusionAnalyzer.Create(sr.S, plane, XYZ.BasisZ);
                            var face = ea.GetExtrusionBase();
                            if (face == null) r.SolidFaceNull++; else { loops = face.GetEdgesAsCurveLoops(); via = "analyzer"; }
                        }
                        catch (Exception ex) { r.SolidErrors++; if (r.SolidErrorSample == null) r.SolidErrorSample = "ExtrusionAnalyzer " + ex.GetType().Name + ": " + ex.Message; }
                    }
                    // 0.7.1 備案：ExtrusionAnalyzer 沒結果（開殼、非實體、失敗）時，直接取朝下（沒有則朝上）的水平平面面的邊界
                    if (loops == null || loops.Count == 0)
                    {
                        loops = PlanarFootprintLoops(sr.S);
                        if (loops != null && loops.Count > 0) { r.SolidFallback++; via = "planar"; }
                    }
                    if (r.SolidDiag.Count < 16) r.SolidDiag.Add(zInfo + " via=" + (via ?? "none") + " loops=" + (loops == null ? 0 : loops.Count));
                    if (loops == null || loops.Count == 0) continue;
                    var st = ResolveStyle(d, hostView, sr.S.GraphicsStyleId, isHost, styleCache, patterns);
                    foreach (CurveLoop loop in loops)
                    {
                        var pts = new List<P2>();
                        foreach (Curve c in loop)
                        {
                            IList<XYZ> tess; try { tess = c.Tessellate(); } catch { continue; }
                            for (int i = 0; i < tess.Count; i++)
                            {
                                if (i == 0 && pts.Count > 0) continue;
                                XYZ q = tess[i];
                                if (sr.Direct) { if (inv == null) { pts.Clear(); break; } q = inv.OfPoint(q); pts.Add(new P2(q.X, q.Y)); }
                                else pts.Add(new P2(fsx * q.X, fsy * q.Y));
                            }
                        }
                        if (pts.Count < 2) continue;
                        r.Sym.Add(new LineRec { Pts = pts, Kind = "SolidFootprint", Cat = st.Cat, Sub = st.Sub, GsType = st.GsType, Color = st.Color, PatName = st.PatName, Pen = st.Pen, Pat = st.Pat, Src = "solidFootprint", Z0 = zlo, Z1 = zhi, Vis = "Visible" });
                        r.SymPts.Add(pts);
                        r.SolidFootprints++;
                    }
                }
                catch (Exception ex) { r.SolidErrors++; if (r.SolidErrorSample == null) r.SolidErrorSample = ex.GetType().Name + ": " + ex.Message; }
            }
        }

        /// <summary>0.7.1 備案：實體朝下的水平平面面（沒有則朝上）的邊界迴圈；座標與實體同一座標系。</summary>
        private static IList<CurveLoop> PlanarFootprintLoops(Solid s)
        {
            var bottom = new List<CurveLoop>(); var top = new List<CurveLoop>();
            foreach (Face f in s.Faces)
            {
                var pf = f as PlanarFace;
                if (pf == null) continue;
                double nz = pf.FaceNormal.Z;
                if (nz < -0.999) bottom.AddRange(pf.GetEdgesAsCurveLoops());
                else if (nz > 0.999) top.AddRange(pf.GetEdgesAsCurveLoops());
            }
            return bottom.Count > 0 ? bottom : top;
        }

        // ---------------------------------------------------------------- 樣式
        private static string Hex(Color c)
        {
            try { return c != null && c.IsValid ? "#" + c.Red.ToString("x2") + c.Green.ToString("x2") + c.Blue.ToString("x2") : null; } catch { return null; }
        }

        internal static StyleRec ResolveStyle(Document d, View hostView, ElementId styleId, bool isHost, Dictionary<string, StyleRec> cache, Dictionary<long, object> patterns)
        {
            long sid = styleId != null ? styleId.Value : -1;
            string key = d.GetHashCode() + ":" + sid;
            StyleRec s;
            if (cache.TryGetValue(key, out s)) return s;
            s = new StyleRec { Cat = "(none)" };
            try
            {
                var gs = sid > 0 ? d.GetElement(styleId) as GraphicsStyle : null;
                if (gs != null)
                {
                    var cat = gs.GraphicsStyleCategory;
                    var type = gs.GraphicsStyleType;
                    s.GsType = type.ToString();
                    if (cat != null)
                    {
                        var parent = cat.Parent;
                        s.Cat = parent != null ? parent.Name : cat.Name;
                        s.Sub = parent != null ? cat.Name : null;
                        try { var w = cat.GetLineWeight(type); if (w.HasValue) s.Pen = w.Value; } catch { }
                        s.Color = Hex(cat.LineColor);
                        try
                        {
                            var pid = cat.GetLinePatternId(type);
                            if (pid != null && pid.Value > 0)
                            {
                                s.Pat = pid.Value;
                                NotePattern(d, pid, patterns, s);
                            }
                        }
                        catch { }
                        // 視圖 V/G 對子類別的隱藏只對主模型有意義（連結文件的類別 id 與主視圖無關）
                        if (isHost) { try { s.Hidden = hostView.GetCategoryHidden(cat.Id); } catch { } }
                    }
                }
            }
            catch { }
            cache[key] = s;
            return s;
        }

        private static void NotePattern(Document d, ElementId pid, Dictionary<long, object> patterns, StyleRec s)
        {
            var el = d.GetElement(pid) as LinePatternElement;
            if (el == null) return;
            var lp = el.GetLinePattern();
            s.PatName = lp.Name;
            if (patterns.ContainsKey(pid.Value)) return;
            var segs = new List<PatternSegment>(); var raw = new List<string>();
            foreach (var g in lp.GetSegments())
            {
                SegType t = g.Type == LinePatternSegmentType.Space ? SegType.Space : g.Type == LinePatternSegmentType.Dot ? SegType.Dot : SegType.Dash;
                segs.Add(new PatternSegment(t, g.Length));
                raw.Add(g.Type + ":" + g.Length.ToString("0.#######", CultureInfo.InvariantCulture));
            }
            var dash = LinePatternMath.ToDashArray(segs);
            patterns[pid.Value] = new { name = lp.Name, raw, dash, dashMm = dash.Select(x => Math.Round(x * MmPerFt, 4)).ToArray(), solid = dash.Length == 0, doc = d.Title };
        }
    }
}
