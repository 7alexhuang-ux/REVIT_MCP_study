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
    /// 0.7.11（0.7.12 改線與文字來源）唯讀 export_view_markers：一張平面視圖裡「視圖標記」（剖面線＝Viewer、立面標記＝ElevationMarker＋各方向 Viewer、詳圖／放大平面框＝callout Viewer）的真資料：
    /// 標記元件、對應的視圖（剖面／立面／callout）、編號文字、在本視圖的實際線與文字（0.7.12 起取自 2D 匯出管線，依元件 id 過濾）與樣式。不開交易、不改模型。
    /// 座標同 export_grids：每個點／每條線輸出世界 XY（公尺）與視圖座標 uv（u 向右、v 向上，相對視圖原點，公尺；與 export_view_2d 同座標系）。
    /// 0.7.12：Viewer／ElevationMarker 的 <c>get_Geometry</c> 實測不回傳曲線，線與文字改取自 2D 匯出管線（見 <see cref="AttachDrawn"/>）；另附「由視圖定義推出」的 <c>derived</c>（標 derived，不是 Revit 實際畫出的線）。
    /// </summary>
    public static class ViewMarkerExporter
    {
        private static readonly string[] ExtraCategoryNames = { "OST_Callouts", "OST_CalloutHeads", "OST_CalloutBoundary", "OST_ReferenceViewer" };

        public static JObject Export(Document doc, View view)
        {
            var warnings = new List<string>();
            var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);
            var stats = new SortedDictionary<string, int>(StringComparer.Ordinal);
            Action<string> inc = k => { int c; stats.TryGetValue(k, out c); stats[k] = c + 1; };

            // ---- 1. 本視圖可見的標記元件 ----
            var viewers = Collect(warnings, "OST_Viewers", () => new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().ToElements());
            var markers = new List<ElevationMarker>();
            try { foreach (var e in new FilteredElementCollector(doc, view.Id).OfClass(typeof(ElevationMarker)).ToElements()) { var m = e as ElevationMarker; if (m != null) markers.Add(m); } }
            catch (Exception ex) { warnings.Add("列舉 ElevationMarker 失敗：" + ex.GetType().Name + " " + ex.Message); }
            var seen = new HashSet<long>(viewers.Select(x => x.Id.Value));
            foreach (var m in markers) seen.Add(m.Id.Value);
            var extras = new List<Element>();
            foreach (var name in ExtraCategoryNames)
            {
                BuiltInCategory bic;
                if (!Enum.TryParse(name, out bic)) continue;
                try
                {
                    foreach (var e in new FilteredElementCollector(doc, view.Id).OfCategory(bic).WhereElementIsNotElementType().ToElements())
                        if (seen.Add(e.Id.Value)) { extras.Add(e); inc("extraCategory:" + name); }
                }
                catch { }
            }

            // ---- 2. Viewer 元件 → 它對應的視圖（API 沒有直接屬性：用各候選視圖的 GetDependentElements(OST_Viewers)） ----
            var viewerToView = BuildViewerToViewMap(doc, warnings);

            var typeInfos = new JArray();
            var typesDumped = new HashSet<long>();
            var viewerRecs = new Dictionary<long, JObject>();
            var viewerViewId = new Dictionary<long, long>();
            foreach (var e in viewers.OrderBy(x => x.Id.Value))
            {
                try
                {
                    View lv = null; string linkSrc = null;
                    long vid;
                    if (viewerToView.TryGetValue(e.Id.Value, out vid)) { lv = doc.GetElement(new ElementId(vid)) as View; if (lv != null) linkSrc = "GetDependentElements"; }
                    if (lv == null)
                    {
                        // 後備：本專案實測 viewer id＝視圖 id − 1，但這不是 API 保證，標 inferred
                        var guess = doc.GetElement(new ElementId(e.Id.Value + 1)) as View;
                        if (guess != null && !guess.IsTemplate && IsMarkerViewType(guess)) { lv = guess; linkSrc = "idPlusOne(inferred)"; inc("viewLinkInferred"); }
                    }
                    if (lv == null) inc("viewerWithoutView");
                    var rec = BuildElementRecord(doc, view, frame, e, lv, linkSrc, typeInfos, typesDumped, warnings);
                    viewerRecs[e.Id.Value] = rec;
                    if (lv != null) viewerViewId[e.Id.Value] = lv.Id.Value;
                }
                catch (Exception ex) { warnings.Add("Viewer " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            var arr = new JArray();
            var foldedViewers = new HashSet<long>();

            // ---- 3. 立面標記：圓心、四個方向各自的視圖與箭頭 Viewer ----
            foreach (var m in markers.OrderBy(x => x.Id.Value))
            {
                try
                {
                    var mo = BuildElementRecord(doc, view, frame, m, null, null, typeInfos, typesDumped, warnings);
                    mo["kind"] = "elevationMarker"; inc("elevationMarker");
                    try { var lp = m.Location as LocationPoint; if (lp != null) { mo["center"] = Pt(lp.Point, frame); mo["centerSource"] = "Location(LocationPoint)"; } } catch { }
                    if (mo["center"] == null)
                    {
                        var bb = TryRef(() => m.get_BoundingBox(view));
                        if (bb != null) { mo["center"] = Pt((bb.Min + bb.Max) * 0.5, frame); mo["centerSource"] = "bboxCenter(approx)"; }
                    }
                    mo["isReference"] = Bool(Try(() => m.IsReference));
                    int maxCount = Try(() => m.MaximumViewCount) ?? 4;
                    mo["maximumViewCount"] = maxCount;
                    var cur = Try(() => m.CurrentViewCount);
                    mo["currentViewCount"] = cur.HasValue ? (JToken)cur.Value : JValue.CreateNull();
                    var slots = new JArray();
                    for (int i = 0; i < maxCount; i++)
                    {
                        var so = new JObject { ["index"] = i };
                        ElementId sid = null;
                        try { sid = m.GetViewId(i); } catch { }
                        bool occupied = sid != null && sid.Value > 0;
                        so["enabled"] = occupied;
                        if (occupied)
                        {
                            var ev = doc.GetElement(sid) as View;
                            if (ev != null)
                            {
                                so["view"] = ViewBrief(doc, ev);
                                var vd = ev.ViewDirection;
                                so["viewDir"] = new JArray(Round(vd.X), Round(vd.Y), Round(vd.Z));
                                var look = ViewMarkerMath.LookDirectionXY(vd.X, vd.Y);
                                if (look != null)
                                {
                                    so["lookDirXY"] = new JArray(Round(look[0]), Round(look[1]));
                                    so["lookAngleDeg"] = ViewMarkerMath.AngleDeg(look[0], look[1]);
                                    double du, dv;
                                    frame.ProjectDir(new Vec3(look[0], look[1], 0), out du, out dv);
                                    so["lookDirUv"] = new JArray(Round(du), Round(dv));
                                }
                                // 對應的箭頭 Viewer 元件（與本標記同一個視圖；不在本視圖可見清單＝null）
                                var evId = ev.Id.Value;
                                var vw = viewerViewId.Where(kv => kv.Value == evId).Select(kv => kv.Key).ToList();
                                if (vw.Count > 0)
                                {
                                    so["viewerId"] = vw[0];
                                    JObject vr; if (viewerRecs.TryGetValue(vw[0], out vr)) so["viewer"] = vr;
                                    foreach (var k in vw) foldedViewers.Add(k);
                                }
                                else so["viewerId"] = JValue.CreateNull();
                            }
                        }
                        slots.Add(so);
                    }
                    mo["slots"] = slots;
                    arr.Add(mo);
                }
                catch (Exception ex) { warnings.Add("立面標記 " + m.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // ---- 4. 剖面／詳圖／callout／未連到標記的立面 Viewer，與其他類別元件 ----
            foreach (var kv in viewerRecs.OrderBy(x => x.Key))
            {
                if (foldedViewers.Contains(kv.Key)) continue;
                var r = kv.Value;
                string k = r["kind"] != null ? (string)r["kind"] : "unknown";
                if (k == "elevation") { r["kind"] = "elevationViewer"; k = "elevationViewer"; }
                inc(k);
                arr.Add(r);
            }
            foreach (var e in extras.OrderBy(x => x.Id.Value))
            {
                try
                {
                    var r = BuildElementRecord(doc, view, frame, e, null, null, typeInfos, typesDumped, warnings);
                    r["kind"] = "other"; inc("other"); arr.Add(r);
                }
                catch (Exception ex) { warnings.Add("元件 " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            // ---- 5. 標記線與文字：整張視圖跑一次 2D 匯出，依元件 id 歸到各記錄 ----
            AttachDrawn(doc, view, AllRecords(arr), warnings, stats);
            foreach (var t in arr) if ((string)t["kind"] == "elevationMarker") AddLabelTexts((JObject)t);
            stats["markers"] = arr.Count;

            // 0.7.21：host 是剖面／立面／詳圖（垂直視圖）時的說明
            string hostKind = CutPatternMath.ViewKind(vinfo.ViewType);
            if (hostKind == "section" || hostKind == "elevation" || hostKind == "detail")
            {
                notes.Add("0.7.21：本視圖是垂直視圖（" + vinfo.ViewType + "）。標記清單照樣取 FilteredElementCollector(doc, view.Id)：剖面／立面視圖裡看得到的是其他剖面線、詳圖／callout 框、立面標記（Revit 在垂直視圖通常只畫其中一部分）；沒有標記時 markers＝[]、stats.markers＝0 是正常結果，不代表漏讀。");
                notes.Add("0.7.21：derived 的 xy／uv（sectionLine／cropPolygon）只用世界 XY、並以本視圖原點高度投影，host 是垂直視圖時 uv 不可信；另附 derived.sectionLine3d／cropPolygon3d（世界 XYZ 與以真實 Z 投影的 uv，公尺），host 是垂直視圖時請用 3d 版。bbox／center 的 uv 已用真實 Z，不受影響。");
            }
            notes.Add("標記清單＝本視圖的 FilteredElementCollector(doc, view.Id)：OST_Viewers（剖面、立面箭頭、callout 的 Viewer 元件，Revit 類別名 Views）＋ElevationMarker（立面標記圓，類別名 Elevations）。連結模型內的標記不收。立面標記的各方向箭頭 Viewer 收在該標記的 slots[].viewer 裡，不重複出現在頂層。");
            notes.Add("Viewer→視圖：API 沒有 Viewer.GetView 之類屬性。用 doc 內剖面／立面／詳圖／callout 視圖各自的 Element.GetDependentElements(ElementCategoryFilter(OST_Viewers)) 建對照；對不上時才退回「viewer id＋1 ＝ 視圖 id」（view.linkSource＝idPlusOne(inferred)，本專案觀察到、非 API 保證）。");
            notes.Add("線與文字 lines[]／texts[]（0.7.12）：Element.get_Geometry(Options{View}) 對 Viewer／ElevationMarker 不回傳任何曲線（0.7.11 實測 41／41 為 0），所以改跑一次 2D 匯出（ViewExporter.ExportData＝CustomExporter＋IExportContext2D，選項同 export_view_2d 預設），依元件 id 把線與文字歸到各記錄；整張視圖都會匯出（CustomExporter 無法只針對部分元件），耗時約等於一次 export_view_2d。lines[].uv 是視圖座標（公尺；÷0.3048＝export_view_2d 的 p），w／wmm／pen／c／linePattern／cls 與 export_view_2d 的同欄位同規則；沒有世界 XY（2D 匯出只給視圖座標）。");
            notes.Add("編號文字歸屬（0.7.12，Snowdon A101 L1 實測）：剖面與 callout 的編號畫在 Viewer 自己身上；立面標記的圖面編號畫在 ElevationMarker（立面標記圓）上——sheetNumber（如 A404）一律在標記圓；室內立面（四方向）的 detailNumber 各在該方向的 Viewer，外部立面（單方向）的 detailNumber 與 sheetNumber 都在標記圓（其 Viewer 文字為空）。立面標記記錄另附 labelTexts[]＝標記圓與各方向 Viewer 文字合併（含 ownerId）。");
            notes.Add("derived（由視圖定義推出，不是 Revit 實際畫的線）：剖面／詳圖＝CropBox 的 Min.X～Max.X 在原點線上的兩端點（derived.sectionLine）＋CropBox 世界座標原樣（derived.cropBox）；callout＝CropBox 四角（derived.cropPolygon）與裁剪形狀（GetCropRegionShapeManager，座標以 CropBox.Transform 轉世界，座標系未實機驗證）；立面＝ViewDirection 取反＝看的方向。網頁端實測（cmp_annot notes.md 第 9 節）剖面線實際比 crop 範圍兩端外伸 2.6／9.0 ft，所以 derived.sectionLine 只是下限。");
            notes.Add("bbox＝Element.get_BoundingBox(本視圖) 的 Min／Max（同 export_tags，座標系未實機驗證）；對 Viewer 預期涵蓋線與標頭。");
            notes.Add("立面標記 slots[]：ElevationMarker.GetViewId(i)（有視圖＝enabled）；方向＝該立面視圖 ViewDirection 取反（lookDirXY／lookAngleDeg，0＝+X、逆時針）。「某方向箭頭是否在本視圖顯示」API 沒有直接屬性，以該方向的 Viewer 元件是否在本視圖可見清單裡（viewerId 非 null）近似，未驗證。");
            notes.Add("編號文字：Viewer 元件參數 VIEWER_DETAIL_NUMBER（Detail Number）與 VIEWER_SHEET_NUMBER（Referencing Sheet）；沒有時退回該視圖的 VIEWPORT_DETAIL_NUMBER／VIEWPORT_SHEET_NUMBER（視圖放在圖紙上才有）。參數值是編號的來源；圖面上實際畫的文字在 texts[]／labelTexts[]。");

            return new JObject
            {
                ["schema"] = "drawing2d-view-markers",
                ["version"] = 3,
                ["units"] = "m",
                ["source"] = new JObject
                {
                    ["kind"] = "plugin-export_view_markers",
                    ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                    ["document"] = doc.Title,
                    ["note"] = "由 export_view_markers 直接從 Revit 模型讀取（Viewer／ElevationMarker 元件與對應視圖），不是從 export_view_2d 答案線反推。",
                },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["kind"] = CutPatternMath.ViewKind(vinfo.ViewType), ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["markers"] = arr,
                ["types"] = typeInfos,
                ["stats"] = JObject.FromObject(stats),
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
        }

        private static List<Element> Collect(List<string> warnings, string label, Func<IEnumerable<Element>> get)
        {
            var l = new List<Element>();
            try { l.AddRange(get()); } catch (Exception ex) { warnings.Add("列舉 " + label + " 失敗：" + ex.GetType().Name + " " + ex.Message); }
            return l;
        }

        private static bool IsMarkerViewType(View v)
        {
            try
            {
                if (v.IsCallout) return true;
                var t = v.ViewType;
                return t == ViewType.Section || t == ViewType.Elevation || t == ViewType.Detail;
            }
            catch { return false; }
        }

        /// <summary>doc 內所有可能被標記指到的視圖（剖面／立面／詳圖／callout），用 GetDependentElements 反查 Viewer。回 viewerId → viewId。</summary>
        private static Dictionary<long, long> BuildViewerToViewMap(Document doc, List<string> warnings)
        {
            var map = new Dictionary<long, long>();
            int fail = 0;
            try
            {
                var filter = new ElementCategoryFilter(BuiltInCategory.OST_Viewers);
                foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
                {
                    try
                    {
                        if (v.IsTemplate || !IsMarkerViewType(v)) continue;
                        foreach (var id in v.GetDependentElements(filter))
                            if (!map.ContainsKey(id.Value)) map[id.Value] = v.Id.Value;
                    }
                    catch { fail++; }
                }
            }
            catch (Exception ex) { warnings.Add("建立 Viewer→視圖對照失敗：" + ex.GetType().Name + " " + ex.Message); }
            if (fail > 0) warnings.Add("GetDependentElements 對 " + fail + " 個視圖失敗（略過）");
            return map;
        }

        private static JObject ViewBrief(Document doc, View v)
        {
            var o = new JObject { ["id"] = v.Id.Value, ["uniqueId"] = v.UniqueId, ["name"] = SafeName(v) };
            try { o["viewType"] = v.ViewType.ToString(); } catch { }
            try { o["scale"] = v.Scale; } catch { }
            try { o["isCallout"] = v.IsCallout; } catch { }
            try
            {
                var tid = v.GetTypeId();
                if (tid != null && tid.Value > 0) { var t = doc.GetElement(tid) as ElementType; if (t != null) { o["typeId"] = t.Id.Value; o["typeName"] = SafeName(t); } }
            }
            catch { }
            try
            {
                var o3 = v.Origin; var r = v.RightDirection; var vd = v.ViewDirection;
                o["origin"] = new JArray(Round(o3.X * FtToM), Round(o3.Y * FtToM), Round(o3.Z * FtToM));
                o["right"] = new JArray(Round(r.X), Round(r.Y), Round(r.Z));
                o["viewDir"] = new JArray(Round(vd.X), Round(vd.Y), Round(vd.Z));
            }
            catch { }
            return o;
        }

        private static string ParamText(Parameter p)
        {
            if (p == null) return null;
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String: return p.AsString();
                    case StorageType.Integer: return p.AsValueString() ?? p.AsInteger().ToString();
                    case StorageType.Double: return p.AsValueString();
                    case StorageType.ElementId: return p.AsValueString();
                }
            }
            catch { }
            return null;
        }

        private static JObject BuildElementRecord(Document doc, View host, ViewFrame frame, Element e, View linkedView, string linkSrc,
            JArray typeInfos, HashSet<long> typesDumped, List<string> warnings)
        {
            var o = ElementBrief(doc, e.Id, null);
            string kindName = "unknown";
            if (linkedView != null)
            {
                string vt = null; try { vt = linkedView.ViewType.ToString(); } catch { }
                kindName = ViewMarkerMath.MarkerKind(SafeIsCallout(linkedView), vt);
            }
            o["kind"] = kindName;
            var bb = TryRef(() => e.get_BoundingBox(host));
            if (bb != null) o["bbox"] = new JObject { ["min"] = Pt(bb.Min, frame), ["max"] = Pt(bb.Max, frame) };

            // 編號文字（標頭裡的字）
            var pmap = ParamMap(e);
            string detail = ParamText(TryRef(() => e.get_Parameter(BuiltInParameter.VIEWER_DETAIL_NUMBER)));
            string sheet = ParamText(TryRef(() => e.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)));
            if (linkedView != null)
            {
                if (string.IsNullOrEmpty(detail)) detail = ParamText(TryRef(() => linkedView.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)));
                if (string.IsNullOrEmpty(sheet)) sheet = ParamText(TryRef(() => linkedView.get_Parameter(BuiltInParameter.VIEWPORT_SHEET_NUMBER)));
            }
            o["detailNumber"] = Str(detail); o["sheetNumber"] = Str(sheet);
            var parentName = ParamText(TryRef(() => e.get_Parameter(BuiltInParameter.SECTION_PARENT_VIEW_NAME)));
            if (parentName != null) o["parentViewName"] = parentName;
            o["params"] = DumpParams(pmap);

            // 類型參數（Section Tag／Broken Section Display Style／Tail…）：元件類型與視圖的 ViewFamilyType 各記一次
            DumpType(doc, TryRef(() => e.GetTypeId()), typeInfos, typesDumped);
            if (linkedView != null) DumpType(doc, TryRef(() => linkedView.GetTypeId()), typeInfos, typesDumped);

            if (linkedView != null)
            {
                var vo = ViewBrief(doc, linkedView);
                vo["linkSource"] = linkSrc;
                if (kindName == "callout")
                {
                    try
                    {
                        var pid = linkedView.GetCalloutParentId();
                        if (pid != null && pid.Value > 0)
                        {
                            var pv = doc.GetElement(pid) as View;
                            vo["parentViewId"] = pid.Value; vo["parentViewName"] = SafeName(pv); vo["parentIsHostView"] = pid.Value == host.Id.Value;
                        }
                    }
                    catch { }
                }
                o["view"] = vo;
                o["derived"] = BuildDerived(linkedView, kindName, frame, warnings);
            }
            else o["view"] = JValue.CreateNull();

            return o;
        }

        private static bool SafeIsCallout(View v) { try { return v.IsCallout; } catch { return false; } }

        private static void DumpType(Document doc, ElementId tid, JArray typeInfos, HashSet<long> dumped)
        {
            try
            {
                if (tid == null || tid.Value <= 0 || !dumped.Add(tid.Value)) return;
                var t = doc.GetElement(tid) as ElementType;
                if (t == null) return;
                var tmap = ParamMap(t);
                var ti = new JObject { ["typeId"] = t.Id.Value, ["typeName"] = SafeName(t), ["clr"] = t.GetType().Name };
                try { ti["familyName"] = t.FamilyName; } catch { }
                // 剖面標頭／尾、斷開顯示、callout 標籤等已知內建參數（ElementId 解析成名稱；沒有該參數＝省略）
                var known = new JObject();
                foreach (var pair in new[]
                {
                    Tuple.Create("sectionHeadTag", BuiltInParameter.SECTION_ATTR_HEAD_TAG), Tuple.Create("sectionTailTag", BuiltInParameter.SECTION_ATTR_TAIL_TAG),
                    Tuple.Create("sectionTailLength", BuiltInParameter.SECTION_ATTR_TAIL_LENGTH), Tuple.Create("sectionTailWidth", BuiltInParameter.SECTION_ATTR_TAIL_WIDTH),
                    Tuple.Create("brokenSectionDisplayStyle", BuiltInParameter.SECTION_BROKEN_DISPLAY_STYLE), Tuple.Create("sectionTag", BuiltInParameter.SECTION_TAG),
                    Tuple.Create("calloutHeadTag", BuiltInParameter.CALLOUT_ATTR_HEAD_TAG), Tuple.Create("calloutTag", BuiltInParameter.CALLOUT_TAG),
                    Tuple.Create("calloutCornerRadius", BuiltInParameter.CALLOUT_CORNER_SHEET_RADIUS),
                    Tuple.Create("elevationShape", BuiltInParameter.ELEV_SHAPE), Tuple.Create("elevationSymbolId", BuiltInParameter.ELEV_SYMBOL_ID),
                    Tuple.Create("elevationArrowFilled", BuiltInParameter.ELEV_ARROW_FILLED), Tuple.Create("elevationArrowAngle", BuiltInParameter.ELEV_ARROW_ANGLE),
                })
                {
                    var bip = pair.Item2;
                    var sv = StyleValue(doc, TryRef(() => t.get_Parameter(bip)));
                    if (sv != null) known[pair.Item1] = sv;
                }
                ti["known"] = known;
                ti["typeParams"] = DumpParams(tmap);
                typeInfos.Add(ti);
            }
            catch { }
        }

        private static JObject BuildDerived(View v, string kind, ViewFrame frame, List<string> warnings)
        {
            var d = new JObject { ["note"] = "由視圖定義推出（derived），不是 Revit 實際畫出的線" };
            try
            {
                var cb = v.CropBox;
                if (cb == null) return d;
                var tr = cb.Transform;
                var bx = tr.BasisX; var by = tr.BasisY; var org = tr.Origin;
                d["cropBox"] = new JObject
                {
                    ["originM"] = new JArray(Round(org.X * FtToM), Round(org.Y * FtToM), Round(org.Z * FtToM)),
                    ["basisX"] = new JArray(Round(bx.X), Round(bx.Y), Round(bx.Z)),
                    ["basisY"] = new JArray(Round(by.X), Round(by.Y), Round(by.Z)),
                    ["basisZ"] = new JArray(Round(tr.BasisZ.X), Round(tr.BasisZ.Y), Round(tr.BasisZ.Z)),
                    ["minM"] = new JArray(Round(cb.Min.X * FtToM), Round(cb.Min.Y * FtToM), Round(cb.Min.Z * FtToM)),
                    ["maxM"] = new JArray(Round(cb.Max.X * FtToM), Round(cb.Max.Y * FtToM), Round(cb.Max.Z * FtToM)),
                    ["active"] = Bool(Try(() => v.CropBoxActive)),
                };
                var o3 = new[] { org.X, org.Y, org.Z }; var bx3 = new[] { bx.X, bx.Y, bx.Z }; var by3 = new[] { by.X, by.Y, by.Z };
                if (kind == "section" || kind == "detail")
                {
                    var l = ViewMarkerMath.SectionLineFromCrop(org.X, org.Y, bx.X, bx.Y, cb.Min.X, cb.Max.X);
                    d["sectionLine"] = LineObj(l, frame);
                    // 0.7.21：3D 版（host 是剖面／立面時，XY 版的 uv 以 host 原點高度投影，Z 被丟掉）
                    d["sectionLine3d"] = LineObj3(ViewMarkerMath.SectionLine3d(o3, bx3, by3, cb.Min.X, cb.Max.X), frame);
                }
                else if (kind == "callout")
                {
                    var c = ViewMarkerMath.RectCorners(org.X, org.Y, bx.X, bx.Y, by.X, by.Y, cb.Min.X, cb.Min.Y, cb.Max.X, cb.Max.Y);
                    d["cropPolygon"] = LineObj(c, frame);
                    d["cropPolygon3d"] = LineObj3(ViewMarkerMath.RectCorners3d(o3, bx3, by3, cb.Min.X, cb.Min.Y, cb.Max.X, cb.Max.Y), frame);
                    try
                    {
                        var mgr = v.GetCropRegionShapeManager();
                        if (mgr != null && mgr.ShapeSet)
                        {
                            var loops = new JArray();
                            foreach (var loop in mgr.GetCropShape())
                            {
                                var flat = new List<double>();
                                foreach (Curve cv in loop)
                                {
                                    var p0 = tr.OfPoint(cv.GetEndPoint(0));
                                    flat.Add(p0.X); flat.Add(p0.Y);
                                }
                                loops.Add(LineObj(flat.ToArray(), frame));
                            }
                            d["cropShape"] = new JObject { ["loops"] = loops, ["note"] = "GetCropShape 的曲線座標以 CropBox.Transform 轉世界座標，座標系未實機驗證" };
                        }
                    }
                    catch (Exception ex) { warnings.Add("callout " + v.Id.Value + " 裁剪形狀讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
                }
            }
            catch (Exception ex) { warnings.Add("視圖 " + v.Id.Value + " derived 幾何讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            return d;
        }

        /// <summary>flat 世界 XY（英呎）→ {xy:[…m], uv:[…m]}（uv 以視圖原點高度投影）。</summary>
        private static JObject LineObj(double[] flatFt, ViewFrame frame)
        {
            var xy = new JArray(); var uv = new JArray();
            for (int i = 0; i + 1 < flatFt.Length; i += 2)
            {
                xy.Add(Round(flatFt[i] * FtToM)); xy.Add(Round(flatFt[i + 1] * FtToM));
                double u, w, z; frame.Project(new Vec3(flatFt[i], flatFt[i + 1], frame.Origin.Z), out u, out w, out z);
                uv.Add(Round(u * FtToM)); uv.Add(Round(w * FtToM));
            }
            return new JObject { ["xy"] = xy, ["uv"] = uv };
        }

        /// <summary>0.7.21：flat 世界 XYZ（英呎）→ {xyz:[…m], uv:[…m]}（uv 用真實 Z 投影，剖面／立面 host 也正確）。</summary>
        private static JObject LineObj3(double[] flat3Ft, ViewFrame frame)
        {
            var xyz = new JArray(); var uv = new JArray();
            for (int i = 0; i + 2 < flat3Ft.Length; i += 3)
            {
                xyz.Add(Round(flat3Ft[i] * FtToM)); xyz.Add(Round(flat3Ft[i + 1] * FtToM)); xyz.Add(Round(flat3Ft[i + 2] * FtToM));
                double u, w, z; frame.Project(new Vec3(flat3Ft[i], flat3Ft[i + 1], flat3Ft[i + 2]), out u, out w, out z);
                uv.Add(Round(u * FtToM)); uv.Add(Round(w * FtToM));
            }
            return new JObject { ["xyz"] = xyz, ["uv"] = uv };
        }

        // ---- 0.7.12：標記線與文字改取自 2D 匯出管線（CustomExporter＋IExportContext2D，同 export_view_2d）----

        /// <summary>元件記錄列表：頂層記錄＋立面標記各方向的 viewer 記錄。</summary>
        private static List<JObject> AllRecords(JArray arr)
        {
            var recs = new List<JObject>();
            foreach (var t in arr)
            {
                var o = (JObject)t; recs.Add(o);
                var sl = o["slots"] as JArray;
                if (sl != null) foreach (var s in sl) { var v = s["viewer"] as JObject; if (v != null) recs.Add(v); }
            }
            return recs;
        }

        /// <summary>
        /// 以 <see cref="ViewExporter.ExportData"/> 對本視圖整張跑一次 2D 匯出（與 export_view_2d 預設選項相同），再依元件 id 把線段與文字歸到各記錄的 lines／texts。
        /// 代價：CustomExporter 不能只針對部分元件匯出，所以耗時約等於一次 export_view_2d（整張視圖）；結果不寫檔、不開交易。
        /// </summary>
        private static void AttachDrawn(Document doc, View view, IList<JObject> recs, List<string> warnings, SortedDictionary<string, int> stats)
        {
            DrawingData data = null;
            try { data = ViewExporter.ExportData(doc, view, new ExportOptionsEx()); }
            catch (Exception ex) { warnings.Add("2D 匯出失敗（標記線與文字取不到）：" + ex.GetType().Name + " " + ex.Message); }
            var byId = new Dictionary<long, List<int>>();
            var linesBy = new Dictionary<int, List<LineRec>>();
            var textsBy = new Dictionary<int, List<TextRec>>();
            if (data != null)
            {
                foreach (var e in data.Elements)
                {
                    if (e.LinkInstanceId > 0) continue;
                    List<int> l; if (!byId.TryGetValue(e.Id, out l)) { l = new List<int>(); byId[e.Id] = l; }
                    l.Add(e.Index);
                }
                foreach (var l in data.Lines) { List<LineRec> x; if (!linesBy.TryGetValue(l.Elem, out x)) { x = new List<LineRec>(); linesBy[l.Elem] = x; } x.Add(l); }
                foreach (var t in data.Texts) { List<TextRec> x; if (!textsBy.TryGetValue(t.Elem, out x)) { x = new List<TextRec>(); textsBy[t.Elem] = x; } x.Add(t); }
                stats["export2dElements"] = data.Elements.Count;
                stats["export2dLines"] = data.Lines.Count;
                if (data.Stats.Errors > 0) warnings.Add("2D 匯出有 " + data.Stats.Errors + " 個回呼錯誤（樣本：" + string.Join("；", data.Stats.ErrorSamples.Take(3)) + "）");
            }
            int nWith = 0, nWithout = 0, nLines = 0, nTexts = 0, nNotIn2d = 0;
            foreach (var r in recs)
            {
                var lines = new JArray(); var texts = new JArray();
                List<int> idxs;
                long id = (long)r["id"];
                if (data != null && byId.TryGetValue(id, out idxs))
                {
                    foreach (var ei in idxs)
                    {
                        List<LineRec> ls;
                        if (linesBy.TryGetValue(ei, out ls)) foreach (var l in ls) lines.Add(LineJson(data, l));
                        List<TextRec> ts;
                        if (textsBy.TryGetValue(ei, out ts)) foreach (var t in ts) texts.Add(TextJson(t));
                    }
                }
                else if (data != null) nNotIn2d++;
                r["lines"] = lines; r["texts"] = texts;
                nLines += lines.Count; nTexts += texts.Count;
                if (lines.Count > 0) nWith++; else nWithout++;
            }
            stats["lineCount"] = nLines; stats["textCount"] = nTexts;
            stats["recordsWithLines"] = nWith; stats["recordsWithoutLines"] = nWithout;
            if (nNotIn2d > 0) stats["recordsNotIn2dExport"] = nNotIn2d;
        }

        /// <summary>一條 2D 匯出線 → {uv（視圖座標，公尺）, w／wmm（Revit 實際輸出的線寬）, pen, c, linePattern, src, cls}。與 export_view_2d 的 lines[] 同一批資料與推定規則，只是座標單位改公尺（本檔 units＝m）。</summary>
        private static JObject LineJson(DrawingData data, LineRec l)
        {
            var uv = new JArray();
            foreach (var x in l.Pts) uv.Add(Round(x * FtToM));
            var o = new JObject { ["uv"] = uv };
            if (l.Width >= 0) { o["w"] = Math.Round(l.Width, 7); o["wmm"] = Math.Round(PaperMm.ToMm(l.Width), 4); }
            if (l.Pen >= 0) o["pen"] = l.Pen;
            if (l.Color != null) o["c"] = l.Color;
            if (l.PatternId >= 0)
            {
                o["patternId"] = l.PatternId;
                PatternRec pr; if (data.Patterns.TryGetValue(l.PatternId, out pr)) o["linePattern"] = pr.Name;
            }
            if (l.Transparency != 0) o["t"] = l.Transparency;
            o["src"] = l.Src; o["cls"] = l.Cls;
            return o;
        }

        /// <summary>一段 2D 匯出文字 → {s（原樣，含結尾 \r）, uv（公尺）, dir, up, h／fh（英呎，同 export_view_2d）, font, c, ha, va}。</summary>
        private static JObject TextJson(TextRec t)
        {
            var o = new JObject
            {
                ["s"] = t.Text, ["uv"] = new JArray(Round(t.U * FtToM), Round(t.V * FtToM)),
                ["dir"] = new JArray(Round(t.DirU), Round(t.DirV)), ["up"] = new JArray(Round(t.UpU), Round(t.UpV)),
                ["h"] = Round(t.Height), ["fh"] = Round(t.FontHeight), ["font"] = t.Font, ["ha"] = t.HAlign, ["va"] = t.VAlign,
            };
            if (t.Color != null) o["c"] = t.Color;
            return o;
        }

        /// <summary>立面標記的 labelTexts：標記圓元件與各方向 Viewer 的文字合併（標頭文字實際畫在哪個元件上不固定，見 schema §31.7）。</summary>
        private static void AddLabelTexts(JObject marker)
        {
            var lt = new JArray();
            Action<JObject> add = rec =>
            {
                var ts = rec["texts"] as JArray; if (ts == null) return;
                foreach (var t in ts) lt.Add(new JObject { ["ownerId"] = rec["id"], ["ownerBic"] = rec["bic"], ["s"] = t["s"], ["uv"] = t["uv"] });
            };
            add(marker);
            var sl = marker["slots"] as JArray;
            if (sl != null) foreach (var s in sl) { var v = s["viewer"] as JObject; if (v != null) add(v); }
            marker["labelTexts"] = lt;
        }
    }
}
