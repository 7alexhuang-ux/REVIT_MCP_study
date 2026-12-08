using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;
using static RevitDrawingExport.Export.AnnotationExportCommon;

namespace RevitDrawingExport.Export
{
    /// <summary>
    /// 0.7.9 唯讀 export_dimensions：一張視圖內所有尺寸（Dimension，含 Spot 類）的定義，
    /// 供網頁端用 annotations2d.resolveDimension 重算位置、依類型樣式重畫。不開交易、不改模型。
    /// 座標：每個點輸出 <c>{xy, uv}</c>（同 export_tags）；長度欄位（value／mm）一律公尺或毫米，另附 Revit 顯示字串 valueString。
    /// </summary>
    public static class DimensionExporter
    {
        public static JObject Export(Document doc, View view)
        {
            var warnings = new List<string>();
            var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);

            var dims = new List<Dimension>();
            try { dims = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().OrderBy(d => d.Id.Value).ToList(); }
            catch (Exception ex) { warnings.Add("視圖內 Dimension 列舉失敗：" + ex.GetType().Name + " " + ex.Message); }

            var typeInfos = new JArray();
            var typeSeen = new HashSet<long>();
            var arr = new JArray();
            var byShape = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int nMulti = 0, nLocked = 0, nRefs = 0, nRefsLink = 0, nNoRef = 0, nOverride = 0;

            foreach (var d in dims)
            {
                try
                {
                    var o = new JObject { ["id"] = d.Id.Value, ["uniqueId"] = SafeUid(d) };
                    try { if (d.Category != null) { o["category"] = d.Category.Name; var b = BicName(d.Category); if (b != null) o["bic"] = b; } } catch { }
                    var shape = TryRef(() => d.DimensionShape.ToString()) ?? "Unknown";
                    o["shape"] = shape; int c; byShape.TryGetValue(shape, out c); byShape[shape] = c + 1;
                    o["className"] = d.GetType().Name;   // Dimension／SpotDimension

                    // ---- 類型與樣式 ----
                    DimensionType dt = TryRef(() => d.DimensionType);
                    if (dt != null)
                    {
                        o["typeId"] = dt.Id.Value; o["typeName"] = SafeName(dt);
                        var st = TryRef(() => dt.StyleType.ToString()); if (st != null) o["styleType"] = st;
                        if (typeSeen.Add(dt.Id.Value))
                        {
                            var pmap = ParamMap(dt);
                            var ti = new JObject { ["typeId"] = dt.Id.Value, ["typeName"] = SafeName(dt), ["styleType"] = Str(st), ["style"] = StyleFrom(doc, dt, pmap), ["typeParams"] = DumpParams(pmap) };
                            typeInfos.Add(ti);
                        }
                    }

                    // ---- 尺寸線（Curve）、整體值 ----
                    var curve = TryRef(() => d.Curve);
                    if (curve != null)
                    {
                        var cj = new JObject { ["kind"] = curve.GetType().Name };
                        try
                        {
                            if (curve.IsBound)
                            {
                                var pts = curve is Line ? new List<XYZ> { curve.GetEndPoint(0), curve.GetEndPoint(1) } : curve.Tessellate().ToList();
                                cj["points"] = new JArray(pts.Select(p => Pt(p, frame)).ToArray());
                                cj["lengthM"] = Round(curve.Length * FtToM);
                            }
                        }
                        catch { }
                        o["curve"] = cj;
                    }
                    int nSeg = Try(() => d.NumberOfSegments) ?? 0;
                    o["numberOfSegments"] = nSeg;
                    bool multi = nSeg > 1; o["isMultiSegment"] = multi; if (multi) nMulti++;
                    var locked = Try(() => d.IsLocked); o["isLocked"] = Bool(locked); if (locked == true) nLocked++;
                    var val = Try(() => d.Value ?? double.NaN);
                    o["valueM"] = val.HasValue && !double.IsNaN(val.Value) ? (JToken)Round(val.Value * FtToM) : JValue.CreateNull();
                    o["valueString"] = Str(TryRef(() => d.ValueString));
                    o["origin"] = Pt(TryRef(() => d.Origin), frame);
                    o["textPosition"] = Pt(TryRef(() => d.TextPosition), frame);
                    o["leaderEndPosition"] = Pt(TryRef(() => d.LeaderEndPosition), frame);
                    o["hasLeader"] = Bool(Try(() => d.HasLeader));
                    var vo = TryRef(() => d.ValueOverride); o["valueOverride"] = Str(string.IsNullOrEmpty(vo) ? null : vo); if (!string.IsNullOrEmpty(vo)) nOverride++;
                    o["prefix"] = Str(TryRef(() => d.Prefix)); o["suffix"] = Str(TryRef(() => d.Suffix));
                    o["above"] = Str(TryRef(() => d.Above)); o["below"] = Str(TryRef(() => d.Below));
                    o["areSegmentsEqual"] = Bool(Try(() => d.AreSegmentsEqual));
                    o["areReferencesAvailable"] = Bool(Try(() => d.AreReferencesAvailable));

                    // ---- 參照 ----
                    var refs = new JArray();
                    ReferenceArray ra = null;
                    try { ra = d.References; } catch (Exception ex) { warnings.Add("尺寸 " + d.Id.Value + " References 失敗：" + ex.GetType().Name + " " + ex.Message); }
                    int refCount = 0;
                    if (ra != null)
                    {
                        int i = 0;
                        foreach (Reference r in ra)
                        {
                            try { refs.Add(RefJson(doc, r, i, frame)); }
                            catch (Exception ex) { warnings.Add("尺寸 " + d.Id.Value + " 參照 " + i + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
                            i++;
                        }
                        refCount = i;
                    }
                    o["references"] = refs;
                    nRefs += refCount; if (refCount == 0) nNoRef++;
                    nRefsLink += refs.OfType<JObject>().Count(x => x["linkInstanceId"] != null);

                    // ---- 各段 ----
                    var segs = new JArray();
                    DimensionSegmentArray sa = null;
                    try { sa = d.Segments; } catch { }
                    int segSize = sa != null ? sa.Size : 0;
                    if (segSize > 0)
                    {
                        int si = 0;
                        foreach (DimensionSegment s in sa)
                        {
                            var so = new JObject { ["index"] = si };
                            so["valueM"] = Num(Try(() => s.Value.HasValue ? s.Value.Value * FtToM : double.NaN));
                            so["valueString"] = Str(TryRef(() => s.ValueString));
                            so["origin"] = Pt(TryRef(() => s.Origin), frame);
                            so["textPosition"] = Pt(TryRef(() => s.TextPosition), frame);
                            so["leaderEndPosition"] = Pt(TryRef(() => s.LeaderEndPosition), frame);
                            so["isLocked"] = Bool(Try(() => s.IsLocked));
                            var sv = TryRef(() => s.ValueOverride); so["valueOverride"] = Str(string.IsNullOrEmpty(sv) ? null : sv); if (!string.IsNullOrEmpty(sv)) nOverride++;
                            so["prefix"] = Str(TryRef(() => s.Prefix)); so["suffix"] = Str(TryRef(() => s.Suffix));
                            so["above"] = Str(TryRef(() => s.Above)); so["below"] = Str(TryRef(() => s.Below));
                            var ix = AnnotationExportMath.SegmentRefIndices(segSize, refCount, si);
                            so["fromRefIndex"] = ix != null ? (JToken)ix[0] : JValue.CreateNull();
                            so["toRefIndex"] = ix != null ? (JToken)ix[1] : JValue.CreateNull();
                            segs.Add(so);
                            si++;
                        }
                    }
                    o["segments"] = segs;
                    arr.Add(o);
                }
                catch (Exception ex) { warnings.Add("尺寸 " + d.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            notes.Add("尺寸線 curve＝Dimension.Curve（整條尺寸線；端點為尺寸線兩端，不是延伸線端點）。DimensionSegment 沒有自己的曲線／端點屬性：各段位置只有 origin（該段尺寸線中點）與 textPosition；段端點請由參照（references）＋ resolveDimension 重算。");
            notes.Add("references[]：Dimension.References 順序。fromRefIndex／toRefIndex＝鏈式尺寸「n 段有 n＋1 個參照，第 i 段量第 i 與 i＋1 個參照」的慣例推定（AnnotationExportMath.SegmentRefIndices），參照數不符時為 null；未逐一用 Revit 驗證，網頁端請以兩參照距離與 valueM 交叉比對。");
            notes.Add("參照種類 referenceType＝Reference.ElementReferenceType（Linear／Surface／Instance…）；geometryKind／normal／direction 取自 Element.GetGeometryObjectFromReference（Face 的法向、Line 的方向），取不到為 null。API 沒有直接給「牆中心線／牆面 A／牆面 B」這種語意，網頁端需用法向與被標牆的位置自行判斷（對應 annotations2d 的 RefKind）。");
            notes.Add("Dimension.Value 在多段尺寸與 Spot 類為 null（valueM＝null），請讀 segments[].valueM；Origin／TextPosition／LeaderEndPosition 在不適用的尺寸（多段、Spot Slope 等）API 會丟例外，輸出為 null。");

            return new JObject
            {
                ["schema"] = "drawing2d-dimensions",
                ["version"] = 1,
                ["units"] = "m",
                ["source"] = new JObject
                {
                    ["kind"] = "plugin-export_dimensions",
                    ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                    ["document"] = doc.Title,
                    ["note"] = "由 export_dimensions 直接從 Revit 模型讀取（Dimension／DimensionSegment／Reference），不是從 export_view_2d 答案線反推。",
                },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["dimensionTypes"] = typeInfos,
                ["dimensions"] = arr,
                ["stats"] = new JObject
                {
                    ["dimensions"] = arr.Count, ["byShape"] = JObject.FromObject(byShape), ["multiSegment"] = nMulti, ["locked"] = nLocked,
                    ["references"] = nRefs, ["linkReferences"] = nRefsLink, ["noReference"] = nNoRef, ["textOverrides"] = nOverride, ["dimensionTypes"] = typeInfos.Count,
                },
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
        }

        private static JObject RefJson(Document doc, Reference r, int index, ViewFrame frame)
        {
            var o = new JObject { ["index"] = index };
            var brief = ElementBrief(doc, r.ElementId, r.LinkedElementId);
            foreach (var kv in brief) o[kv.Key] = kv.Value;
            var rt = TryRef(() => r.ElementReferenceType.ToString()); o["referenceType"] = Str(rt);
            o["globalPoint"] = Pt(TryRef(() => r.GlobalPoint), frame);
            // 幾何：只對本文件元件讀（連結內的參照不處理）
            bool inLink = brief["linkInstanceId"] != null;
            if (!inLink)
            {
                try
                {
                    var e = doc.GetElement(r.ElementId);
                    var go = e != null ? e.GetGeometryObjectFromReference(r) : null;
                    if (go != null)
                    {
                        o["geometryKind"] = go.GetType().Name;
                        var pf = go as PlanarFace;
                        if (pf != null) { o["normal"] = Xy3(pf.FaceNormal); o["faceOrigin"] = Pt(pf.Origin, frame); }
                        else
                        {
                            var ln = go as Line;
                            if (ln != null) { o["direction"] = Xy3(ln.Direction); o["start"] = Pt(ln.GetEndPoint(0), frame); o["end"] = Pt(ln.GetEndPoint(1), frame); }
                            else
                            {
                                var ed = go as Edge;
                                if (ed != null)
                                {
                                    var ec = ed.AsCurve() as Line;
                                    if (ec != null) { o["direction"] = Xy3(ec.Direction); o["start"] = Pt(ec.GetEndPoint(0), frame); o["end"] = Pt(ec.GetEndPoint(1), frame); }
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return o;
        }

        private static JArray Xy3(XYZ v) { return new JArray(Round(v.X, 6), Round(v.Y, 6), Round(v.Z, 6)); }

        /// <summary>類型樣式摘要（名稱找不到的欄位為 null；全部類型參數另見 typeParams）。</summary>
        private static JObject StyleFrom(Document doc, DimensionType dt, Dictionary<string, Parameter> pmap)
        {
            var o = new JObject();
            o["textSize"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.TEXT_SIZE)) ?? JValue.CreateNull();
            o["textFont"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.TEXT_FONT)) ?? JValue.CreateNull();
            o["textWidthScale"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)) ?? JValue.CreateNull();
            o["linePen"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.LINE_PEN)) ?? JValue.CreateNull();
            o["lineColor"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.LINE_COLOR)) ?? JValue.CreateNull();
            // Tick Mark：Revit 依尺寸線位置分內部／引線／中心線三種（內建參數存在）
            o["tickMark"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.DIM_STYLE_INTERIOR_TICK_MARK)) ?? NamedStyle(doc, pmap, "Tick Mark");
            o["tickMarkCenterline"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.DIM_STYLE_CENTERLINE_TICK_MARK)) ?? JValue.CreateNull();
            o["tickMarkLeader"] = StyleValue(doc, dt.get_Parameter(BuiltInParameter.DIM_STYLE_LEADER_TICK_MARK)) ?? JValue.CreateNull();
            // 延伸線／尺寸線延伸（沒有對應的內建參數列舉，依英文 UI 名稱找；中文版名稱不同則為 null，內容仍在 typeParams）
            o["witnessLineExtension"] = NamedStyle(doc, pmap, "Witness Line Extension", "Extension Line Extension");
            o["witnessLineGap"] = NamedStyle(doc, pmap, "Witness Line Gap to Element", "Extension Line Gap to Element", "Witness Line Gap");
            o["witnessLineControl"] = NamedStyle(doc, pmap, "Witness Line Control", "Extension Line Control");
            o["dimensionLineExtension"] = NamedStyle(doc, pmap, "Dimension Line Extension");
            o["fixedWitnessLength"] = NamedStyle(doc, pmap, "Fixed Dimension Line Witness Length", "Witness Line Length", "Fixed Witness Line Length");
            o["interiorTickMarkFlag"] = NamedStyle(doc, pmap, "Interior Tick Mark");
            return o;
        }

        private static JToken NamedStyle(Document doc, Dictionary<string, Parameter> pmap, params string[] names)
        {
            var key = AnnotationExportMath.FirstMatchingName(pmap.Keys, names);
            if (key == null) return JValue.CreateNull();
            return StyleValue(doc, pmap[key]) ?? JValue.CreateNull();
        }
    }
}
