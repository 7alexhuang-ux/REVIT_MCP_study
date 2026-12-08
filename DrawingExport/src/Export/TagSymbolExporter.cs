using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;
using static RevitDrawingExport.Export.AnnotationExportCommon;

namespace RevitDrawingExport.Export
{
    public sealed class TagSymbolOptions
    {
        /// <summary>同型實例的符號線比對容差（模型座標毫米；標籤符號在視圖座標＝紙面尺寸×比例，所以比 export_family_symbols 的 1 mm 寬）。</summary>
        public double TolMm = 2.0;
        /// <summary>所有實例都有引線時，符號線只留「在這個比例以上的實例也找得到」的線（引線每個實例不同、框每個實例相同）。</summary>
        public double ConsensusFrac = 0.6;
        /// <summary>true（預設）＝每個標籤類型多試一次 Element.get_Geometry(Options{View})，只記錄曲線數（診斷，不用於輸出）。</summary>
        public bool ProbeApiGeometry = true;
    }

    /// <summary>
    /// 0.7.13 唯讀 export_tag_symbols：視圖內標籤（IndependentTag／RoomTag／AreaTag／SpaceTag）所用「標籤族群類型」的符號幾何
    /// （框、菱形、長圓角的線與填充），加上每個標籤實例到符號的變換（位置＝tagHead、旋轉、比例＝視圖比例）。不開交易、不改模型。
    ///
    /// 做法（為什麼不直接讀族群幾何）：標籤是註記元件，<c>Element.get_Geometry</c> 對 Viewer／ElevationMarker 已實測 41／41 取不到曲線（schema §31.7），標籤同為註記元件，
    /// 本版只記錄 get_Geometry 的曲線數供診斷（<c>apiGeometry</c>），輸出走與 export_view_2d 同一套 2D 匯出管線（<see cref="ViewExporter.ExportData"/>）：
    /// 依標籤元件 id 取 Revit 實際畫在圖面上的線與填充（族群內「可見性」Yes/No 參數、類型參數、細部層級都已由 Revit 套用），換算成標籤本地座標（<see cref="TagSymbolMath"/>）。
    /// 因此符號是「這張視圖、這個比例下實際畫出的樣子」，不是族群檔裡的原始座標；本地座標單位為公尺（模型座標＝紙面尺寸×視圖比例），<c>scale</c> 欄給比例，÷scale＝紙面尺寸。
    ///
    /// 引線：標籤元件畫出的線包含引線，引線每個實例不同。符號取法：同型有「沒有引線」的實例就只用它們；全部都有引線則取共識線（見 <see cref="TagSymbolOptions.ConsensusFrac"/>）。
    /// </summary>
    public static class TagSymbolExporter
    {
        private const double FtToMm = 304.8;

        private sealed class TagRec
        {
            public Element E;
            public long Id; public string Uid, Kind, Category, Bic, TypeName, FamilyName; public long TypeId;
            public double HeadU, HeadV; public double HeadX, HeadY; public bool HasHead;
            public double RotRad; public bool HasLeader; public string LeaderEnd, Orientation;
            public List<List<P2>> Lines = new List<List<P2>>();
            public List<LineRec> LineRecs = new List<LineRec>();
            public List<List<P2>> Fills = new List<List<P2>>();
            public List<FillRec> FillRecs = new List<FillRec>();
            public int TextCount;
            public bool InExport;
            public int Variant = -1;
            public JObject YesNoInst, YesNoType;
        }

        public static JObject Export(Document doc, View view, TagSymbolOptions opt)
        {
            var warnings = new List<string>();
            var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);
            double tol = opt.TolMm / FtToMm;

            var tagElems = TagExporter.CollectTags(doc, view, warnings);

            // ---- 一次 2D 匯出，依標籤 id 取線／填充／文字數 ----
            DrawingData data = null;
            try { data = ViewExporter.ExportData(doc, view, new ExportOptionsEx()); }
            catch (Exception ex) { warnings.Add("2D 匯出失敗（標籤符號線取不到）：" + ex.GetType().Name + " " + ex.Message); }
            var idxById = new Dictionary<long, List<int>>();
            var linesBy = new Dictionary<int, List<LineRec>>(); var fillsBy = new Dictionary<int, List<FillRec>>(); var textsBy = new Dictionary<int, int>();
            if (data != null)
            {
                foreach (var e in data.Elements)
                {
                    if (e.LinkInstanceId > 0) continue;
                    List<int> l; if (!idxById.TryGetValue(e.Id, out l)) idxById[e.Id] = l = new List<int>();
                    l.Add(e.Index);
                }
                foreach (var l in data.Lines) { List<LineRec> x; if (!linesBy.TryGetValue(l.Elem, out x)) linesBy[l.Elem] = x = new List<LineRec>(); x.Add(l); }
                foreach (var f in data.Fills) { List<FillRec> x; if (!fillsBy.TryGetValue(f.Elem, out x)) fillsBy[f.Elem] = x = new List<FillRec>(); x.Add(f); }
                foreach (var t in data.Texts) { int c; textsBy.TryGetValue(t.Elem, out c); textsBy[t.Elem] = c + 1; }
                if (data.Stats.Errors > 0) warnings.Add("2D 匯出有 " + data.Stats.Errors + " 個回呼錯誤（樣本：" + string.Join("；", data.Stats.ErrorSamples.Take(3)) + "）");
            }

            // ---- 每個標籤 ----
            var recs = new List<TagRec>();
            foreach (var e in tagElems)
            {
                try
                {
                    var r = new TagRec { E = e, Id = e.Id.Value, Uid = SafeUid(e), Kind = AnnotationExportMath.TagKindFromTypeName(e.GetType().Name) };
                    try { if (e.Category != null) { r.Category = e.Category.Name; r.Bic = BicName(e.Category); } } catch { }
                    try
                    {
                        var tid = e.GetTypeId();
                        var ty = tid != null && tid.Value > 0 ? doc.GetElement(tid) as ElementType : null;
                        if (ty != null) { r.TypeId = ty.Id.Value; r.TypeName = SafeName(ty); try { r.FamilyName = ty.FamilyName; } catch { } r.YesNoType = YesNoParams(ty); }
                    }
                    catch { }
                    r.YesNoInst = YesNoParams(e);
                    XYZ head = null; double? rot = null; bool? hl = null; string lec = null, ori = null;
                    var it = e as IndependentTag; var st = e as SpatialElementTag;
                    if (it != null) { head = TryRef(() => it.TagHeadPosition); rot = Try(() => it.RotationAngle); hl = Try(() => it.HasLeader); lec = TryRef(() => it.LeaderEndCondition.ToString()); ori = TryRef(() => it.TagOrientation.ToString()); }
                    else if (st != null) { head = TryRef(() => st.TagHeadPosition); rot = Try(() => st.RotationAngle); hl = Try(() => st.HasLeader); ori = TryRef(() => st.TagOrientation.ToString()); }
                    if (head != null)
                    {
                        r.HasHead = true; r.HeadX = head.X; r.HeadY = head.Y;
                        double u, v, w; frame.Project(new Vec3(head.X, head.Y, head.Z), out u, out v, out w); r.HeadU = u; r.HeadV = v;
                    }
                    r.RotRad = rot ?? 0; r.HasLeader = hl == true; r.LeaderEnd = lec; r.Orientation = ori;
                    List<int> idxs;
                    if (data != null && idxById.TryGetValue(r.Id, out idxs))
                    {
                        r.InExport = true;
                        foreach (var ei in idxs)
                        {
                            List<LineRec> ls; if (linesBy.TryGetValue(ei, out ls)) r.LineRecs.AddRange(ls);
                            List<FillRec> fs; if (fillsBy.TryGetValue(ei, out fs)) r.FillRecs.AddRange(fs);
                            int tc; if (textsBy.TryGetValue(ei, out tc)) r.TextCount += tc;
                        }
                        if (r.HasHead)
                        {
                            foreach (var l in r.LineRecs) r.Lines.Add(TagSymbolMath.PolyToLocal(l.Pts, r.HeadU, r.HeadV, r.RotRad));
                            foreach (var f in r.FillRecs) r.Fills.Add(TagSymbolMath.PolyToLocal(f.Pts, r.HeadU, r.HeadV, r.RotRad));
                        }
                    }
                    recs.Add(r);
                }
                catch (Exception ex) { warnings.Add("標籤 " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // ---- 依標籤族群類型彙整 ----
            var symbolsOut = new JObject();
            var instOut = new JArray();
            var byCatStats = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int typesNoLines = 0, typesConsensus = 0, typesNoLeaderRef = 0, typesLeaderUnfiltered = 0, tagsWithoutHead = 0, tagsNotIn2d = 0;
            var byType = recs.GroupBy(x => x.TypeId).OrderBy(g => g.Key).ToList();
            foreach (var g in byType)
            {
                var list = g.ToList();
                var first = list[0];
                string key = g.Key.ToString();
                int cc; string cn = first.Category ?? first.Kind; byCatStats.TryGetValue(cn, out cc); byCatStats[cn] = cc + list.Count;
                foreach (var x in list) { if (!x.HasHead) tagsWithoutHead++; if (!x.InExport) tagsNotIn2d++; }

                var usable = list.Where(x => x.HasHead && x.Lines.Count > 0).ToList();
                var so = new JObject
                {
                    ["typeId"] = g.Key, ["typeName"] = Str(first.TypeName), ["familyName"] = Str(first.FamilyName),
                    ["category"] = Str(first.Category), ["bic"] = Str(first.Bic), ["kind"] = first.Kind,
                    ["instances"] = list.Count, ["instancesWithLines"] = usable.Count,
                };
                if (usable.Count == 0)
                {
                    typesNoLines++;
                    so["lines"] = new JArray(); so["fills"] = new JArray(); so["note"] = "沒有任何實例在 2D 匯出有線（標籤沒畫線、或不在 2D 匯出內）";
                    symbolsOut[key] = so;
                    continue;
                }

                // 參考實例：優先「沒有引線」者；全部都有引線則全部（再取共識線）
                var noLeader = usable.Where(x => !x.HasLeader).ToList();
                string leaderMode;
                List<TagRec> refs;
                if (noLeader.Count > 0) { refs = noLeader; leaderMode = "noLeaderInstances"; typesNoLeaderRef++; }
                else { refs = usable; leaderMode = usable.Count >= 3 ? "consensus" : "unfiltered(all instances have a leader, fewer than 3)"; if (usable.Count >= 3) typesConsensus++; else typesLeaderUnfiltered++; }

                // 0.7.14：共識過濾在分群「之前」做（0.7.13 是先分群、只對第 0 群取共識線：全部有引線時每個實例的引線不同，
                // 同型標籤被分成每實例一群，variants 全是單例）。consensus 模式下，每個實例先只留與共識線吻合的線，再用這些線分群。
                var refLines = new List<List<List<P2>>>(); var refRecs = new List<List<LineRec>>();
                int consensusRef = -1; int[] linesBefore = refs.Select(x => x.Lines.Count).ToArray();
                if (leaderMode == "consensus")
                {
                    int ru;
                    var keepIdx = TagSymbolMath.ConsensusFilter(refs.Select(x => x.Lines).ToList(), tol, opt.ConsensusFrac, out ru);
                    consensusRef = ru;
                    for (int i = 0; i < refs.Count; i++)
                    {
                        refLines.Add(keepIdx[i].Select(j => refs[i].Lines[j]).ToList());
                        refRecs.Add(keepIdx[i].Select(j => refs[i].LineRecs[j]).ToList());
                    }
                }
                else
                {
                    foreach (var x in refs) { refLines.Add(x.Lines); refRecs.Add(x.LineRecs); }
                }

                // 分群（可見性／實例參數造成的不同符號）
                int[] sizes;
                var cl = SymbolMath.Cluster(refLines, tol, out sizes);
                var variants = new JArray();
                var primaryLines = new List<List<P2>>(); var primaryFills = new List<List<P2>>(); List<LineRec> primaryRecs = null; List<FillRec> primaryFillRecs = null;
                for (int c = 0; c < sizes.Length; c++)
                {
                    int ri = Array.IndexOf(cl, c);
                    var rep = refs[ri];
                    var lines = refLines[ri]; var lrecs = refRecs[ri]; var fills = rep.Fills; var frecs = rep.FillRecs;
                    if (c == 0) { primaryLines = lines; primaryFills = fills; primaryRecs = lrecs; primaryFillRecs = frecs; }
                    foreach (var x in refs.Where((t, i) => cl[i] == c)) x.Variant = c;
                    variants.Add(new JObject
                    {
                        ["index"] = c, ["instances"] = sizes[c], ["lineCount"] = lines.Count, ["referenceTagId"] = rep.Id,
                        ["lines"] = FlatArray(lines), ["fills"] = FlatArray(fills),
                        ["yesNoInstance"] = rep.YesNoInst, ["yesNoType"] = rep.YesNoType,
                    });
                }
                var b = TagSymbolMath.Bounds(primaryLines);
                var lineStyles = new JArray();
                foreach (var lr in primaryRecs) lineStyles.Add(LineStyle(data, lr));
                so["lines"] = FlatArray(primaryLines);
                so["lineStyles"] = lineStyles;
                so["fills"] = FlatArray(primaryFills);
                so["fillStyles"] = new JArray(primaryFillRecs.Select(f => (object)new JObject { ["c"] = Str(f.Color), ["t"] = f.Transparency, ["src"] = f.Src }).ToArray());
                so["lineCount"] = primaryLines.Count;
                so["boundsM"] = b == null ? null : new JArray(Round(b[0] * FtToM), Round(b[1] * FtToM), Round(b[2] * FtToM), Round(b[3] * FtToM));
                so["referenceInstances"] = refs.Count;
                so["leaderMode"] = leaderMode;
                if (consensusRef >= 0) { so["consensusReferenceTagId"] = refs[consensusRef].Id; so["linesBeforeConsensus"] = new JArray(linesBefore.Cast<object>().ToArray()); }
                so["consistency"] = Round((double)sizes[0] / refs.Count, 4);
                so["variants"] = variants;
                so["yesNoInstance"] = refs[Array.IndexOf(cl, 0)].YesNoInst; so["yesNoType"] = refs[Array.IndexOf(cl, 0)].YesNoType;
                if (opt.ProbeApiGeometry) so["apiGeometry"] = ProbeApiGeometry(view, first.E);
                symbolsOut[key] = so;

                // 每個實例到符號的變換與吻合度
                foreach (var x in list)
                {
                    double? cover = null; int extra = 0;
                    if (x.HasHead && x.Lines.Count > 0)
                    {
                        var cv = TagSymbolMath.Coverage(primaryLines, x.Lines, tol);
                        cover = cv < 0 ? (double?)null : Round(cv, 4);
                        int matched = 0;
                        foreach (var l in x.Lines) { foreach (var s in primaryLines) if (SymbolMath.PolyMatch(l, s, tol)) { matched++; break; } }
                        extra = x.Lines.Count - matched;
                    }
                    instOut.Add(new JObject
                    {
                        ["id"] = x.Id, ["uniqueId"] = Str(x.Uid), ["typeId"] = g.Key, ["symbol"] = key, ["category"] = Str(x.Category),
                        ["variant"] = x.Variant >= 0 ? (JToken)x.Variant : JValue.CreateNull(),
                        ["originXy"] = x.HasHead ? new JArray(Round(x.HeadX * FtToM), Round(x.HeadY * FtToM)) : null,
                        ["originUv"] = x.HasHead ? new JArray(Round(x.HeadU * FtToM), Round(x.HeadV * FtToM)) : null,
                        ["rotationDeg"] = Round(x.RotRad * 180.0 / Math.PI, 4), ["scale"] = vinfo.Scale, ["flip"] = JValue.CreateNull(),
                        ["orientation"] = Str(x.Orientation), ["hasLeader"] = x.HasLeader, ["leaderEndCondition"] = Str(x.LeaderEnd),
                        ["drawnLines"] = x.Lines.Count, ["drawnFills"] = x.Fills.Count, ["drawnTexts"] = x.TextCount,
                        ["symbolCoverage"] = cover.HasValue ? (JToken)cover.Value : JValue.CreateNull(), ["extraLines"] = extra,
                        ["inExport2d"] = x.InExport,
                    });
                }
            }

            notes.Add("符號線來源：與 export_view_2d 同一套 2D 匯出管線（ViewExporter.ExportData），依標籤元件 id 取線與填充；Element.get_Geometry 對註記元件（Viewer／ElevationMarker）已實測取不到曲線（schema §31.7），標籤同理，各類型的 apiGeometry 記錄本版實際回傳的曲線數供診斷（未用於輸出）。");
            notes.Add("座標：symbols[typeId].lines／fills 是 flat [x0,y0,x1,y1,…]（公尺），標籤本地座標：原點＝tagHead、座標軸已轉回標籤旋轉 0 度；數值＝紙面尺寸×視圖比例（scale）。貼回：視圖座標 P＝originUv＋R(rotationDeg)·(x,y)（TagSymbolMath.FromLocal）；網頁 TagSymbolPack 直接取 symbols[typeId].lines。");
            notes.Add("可見性參數：Revit 在 2D 匯出時已套用族群的 Yes/No 可見性與類型參數，lines 是實際畫出來的；各群組（variants）附代表實例的 yesNoInstance／yesNoType（Integer 型 Yes/No 參數）供對照。群組分開代表同型的不同實例畫出了不同的符號。");
            notes.Add("引線：標籤元件畫出的線包含引線。0.7.14 起 consensus 模式在分群之前先過濾（每個實例只留與共識線吻合的線）。leaderMode＝noLeaderInstances（只用沒有引線的實例，最可靠）／consensus（全部有引線，取 ≥ " + opt.ConsensusFrac + " 比例實例都有的線）／unfiltered（全部有引線且不到 3 個實例，符號可能含引線，未過濾）。");
            notes.Add("標籤旋轉：rotationDeg＝RotationAngle（弧度轉度）；水平標籤皆 0。非 0 旋轉的換算（轉 −rot）、翻轉（flip 恆 null）、垂直方向（orientation 非 Horizontal）0.7.14 仍未實測，見 schema §33.5。填充（fills）：標籤是否有實心填充取決於族群；A101／A102 的 Door／Window／Room／Wall Tag 預期沒有。");

            var stats = new JObject
            {
                ["tags"] = recs.Count, ["tagTypes"] = byType.Count, ["byCategory"] = JObject.FromObject(byCatStats),
                ["typesWithoutLines"] = typesNoLines, ["typesNoLeaderReference"] = typesNoLeaderRef, ["typesConsensus"] = typesConsensus, ["typesLeaderUnfiltered"] = typesLeaderUnfiltered,
                ["tagsWithoutHead"] = tagsWithoutHead, ["tagsNotIn2dExport"] = tagsNotIn2d,
                ["export2dElements"] = data != null ? (int?)data.Elements.Count : null, ["export2dLines"] = data != null ? (int?)data.Lines.Count : null,
                ["tolMm"] = opt.TolMm,
            };
            return new JObject
            {
                ["schema"] = "drawing2d-tag-symbols",
                ["version"] = 1,
                ["units"] = "m",
                ["source"] = new JObject
                {
                    ["kind"] = "plugin-export_tag_symbols", ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version, ["document"] = doc.Title,
                    ["note"] = "標籤實例在本視圖實際畫出的線（2D 匯出管線），換算成標籤本地座標；網頁 TagSymbolPack＝symbols[typeId].lines。",
                },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["symbols"] = symbolsOut,
                ["instances"] = instOut,
                ["stats"] = stats,
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
        }

        private static JArray FlatArray(IList<List<P2>> polys)
        {
            var a = new JArray();
            foreach (var l in polys)
            {
                var f = new JArray();
                foreach (var p in l) { f.Add(Round(p.X * FtToM)); f.Add(Round(p.Y * FtToM)); }
                a.Add(f);
            }
            return a;
        }

        private static JObject LineStyle(DrawingData data, LineRec l)
        {
            var o = new JObject();
            if (l.Width >= 0) { o["w"] = Math.Round(l.Width, 7); o["wmm"] = Math.Round(PaperMm.ToMm(l.Width), 4); }
            if (l.Pen >= 0) o["pen"] = l.Pen;
            if (l.Color != null) o["c"] = l.Color;
            if (l.PatternId >= 0) { PatternRec pr; if (data != null && data.Patterns.TryGetValue(l.PatternId, out pr)) o["linePattern"] = pr.Name; }
            o["src"] = l.Src; o["cls"] = l.Cls;
            return o;
        }

        /// <summary>元件上所有 Yes/No（Integer，資料型別 Boolean.YesNo）參數：{名稱:bool}；沒有則回 null。</summary>
        private static JObject YesNoParams(Element e)
        {
            var o = new JObject();
            try
            {
                foreach (Parameter p in e.Parameters)
                {
                    try
                    {
                        if (p.StorageType != StorageType.Integer || p.Definition == null) continue;
                        if (p.Definition.GetDataType() != SpecTypeId.Boolean.YesNo) continue;
                        string n = p.Definition.Name; if (string.IsNullOrEmpty(n) || o[n] != null) continue;
                        o[n] = p.AsInteger() != 0;
                    }
                    catch { }
                }
            }
            catch { }
            return o.Count == 0 ? null : o;
        }

        /// <summary>診斷：Element.get_Geometry(Options{View}) 回傳的曲線／GeometryInstance／其他物件數（標籤是註記元件，預期為 0）。</summary>
        private static JObject ProbeApiGeometry(View view, Element e)
        {
            var o = new JObject { ["tagId"] = e.Id.Value };
            try
            {
                var ge = e.get_Geometry(new Options { View = view, ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (ge == null) { o["geometryElement"] = false; return o; }
                int curves = 0, inst = 0, other = 0;
                Count(ge, ref curves, ref inst, ref other, 0);
                o["geometryElement"] = true; o["curves"] = curves; o["geometryInstances"] = inst; o["other"] = other;
            }
            catch (Exception ex) { o["error"] = ex.GetType().Name + ": " + ex.Message; }
            return o;
        }

        private static void Count(GeometryElement ge, ref int curves, ref int inst, ref int other, int depth)
        {
            if (ge == null || depth > 4) return;
            foreach (var go in ge)
            {
                if (go is Curve || go is PolyLine) curves++;
                else if (go is GeometryInstance) { inst++; Count(((GeometryInstance)go).GetSymbolGeometry(), ref curves, ref inst, ref other, depth + 1); }
                else other++;
            }
        }
    }
}
