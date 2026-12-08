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
    /// 0.7.11 唯讀 export_view_markers：一張平面視圖裡「視圖標記」（剖面線＝Viewer、立面標記＝ElevationMarker＋各方向 Viewer、詳圖／放大平面框＝callout Viewer）的真資料：
    /// 標記元件、對應的視圖（剖面／立面／callout）、編號文字、在本視圖的實際幾何（<c>Element.get_Geometry(Options{View=本視圖})</c>）與樣式。不開交易、不改模型。
    /// 座標同 export_grids：每個點／每條線輸出世界 XY（公尺）與視圖座標 uv（u 向右、v 向上，相對視圖原點，公尺；與 export_view_2d 同座標系）。
    /// 重要：Viewer 元件的 <c>get_Geometry</c> 是否真的回傳剖面線／標頭曲線，Revit API 文件沒有保證，未實機驗證——
    /// 取不到就在 <c>geometry.count＝0</c>，並另附「由視圖定義推出」的 <c>derived</c> 幾何（標 derived，不是 Revit 實際畫出的線）。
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

            int nGeom = 0, nCurves = 0, nNoGeom = 0;
            foreach (var t in arr)
            {
                var recs = new List<JObject> { (JObject)t };
                var sl = t["slots"] as JArray;
                if (sl != null) foreach (var s in sl) { var v = s["viewer"] as JObject; if (v != null) recs.Add(v); }
                foreach (var r in recs)
                {
                    int cnt = r["geometry"] != null && r["geometry"]["count"] != null ? (int)r["geometry"]["count"] : 0;
                    nCurves += cnt; if (cnt > 0) nGeom++; else nNoGeom++;
                }
            }
            stats["geometryCurves"] = nCurves; stats["recordsWithGeometry"] = nGeom; stats["recordsWithoutGeometry"] = nNoGeom;
            stats["markers"] = arr.Count;

            notes.Add("標記清單＝本視圖的 FilteredElementCollector(doc, view.Id)：OST_Viewers（剖面、立面箭頭、callout 的 Viewer 元件，Revit 類別名 Views）＋ElevationMarker（立面標記圓，類別名 Elevations）。連結模型內的標記不收。立面標記的各方向箭頭 Viewer 收在該標記的 slots[].viewer 裡，不重複出現在頂層。");
            notes.Add("Viewer→視圖：API 沒有 Viewer.GetView 之類屬性。用 doc 內剖面／立面／詳圖／callout 視圖各自的 Element.GetDependentElements(ElementCategoryFilter(OST_Viewers)) 建對照；對不上時才退回「viewer id＋1 ＝ 視圖 id」（view.linkSource＝idPlusOne(inferred)，本專案觀察到、非 API 保證）。");
            notes.Add("幾何 geometry.curves[]：Element.get_Geometry(Options{View=本視圖})，遞迴展開 GeometryInstance，收 Line／Arc／其他曲線（離散化）／PolyLine；每條附 GraphicsStyle 的類別、子類別、筆號（Category.GetLineWeight）、顏色、線型。**Viewer 元件這樣是否取得到實際剖面線與標頭線未實機驗證**；取不到時 geometry.count＝0，改看 derived。");
            notes.Add("derived（由視圖定義推出，不是 Revit 實際畫的線）：剖面／詳圖＝CropBox 的 Min.X～Max.X 在原點線上的兩端點（derived.sectionLine）＋CropBox 世界座標原樣（derived.cropBox）；callout＝CropBox 四角（derived.cropPolygon）與裁剪形狀（GetCropRegionShapeManager，座標以 CropBox.Transform 轉世界，座標系未實機驗證）；立面＝ViewDirection 取反＝看的方向。網頁端實測（cmp_annot notes.md 第 9 節）剖面線實際比 crop 範圍兩端外伸 2.6／9.0 ft，所以 derived.sectionLine 只是下限。");
            notes.Add("bbox＝Element.get_BoundingBox(本視圖) 的 Min／Max（同 export_tags，座標系未實機驗證）；對 Viewer 預期涵蓋線與標頭。");
            notes.Add("立面標記 slots[]：ElevationMarker.GetViewId(i)（有視圖＝enabled）；方向＝該立面視圖 ViewDirection 取反（lookDirXY／lookAngleDeg，0＝+X、逆時針）。「某方向箭頭是否在本視圖顯示」API 沒有直接屬性，以該方向的 Viewer 元件是否在本視圖可見清單裡（viewerId 非 null）近似，未驗證。");
            notes.Add("編號文字：Viewer 元件參數 VIEWER_DETAIL_NUMBER（Detail Number）與 VIEWER_SHEET_NUMBER（Referencing Sheet）；沒有時退回該視圖的 VIEWPORT_DETAIL_NUMBER／VIEWPORT_SHEET_NUMBER（視圖放在圖紙上才有）。標頭裡的文字不是幾何，只能由這些參數得到。");

            return new JObject
            {
                ["schema"] = "drawing2d-view-markers",
                ["version"] = 2,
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
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["scale"] = vinfo.Scale,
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

            o["geometry"] = ReadGeometry(doc, host, frame, e, warnings);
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
                if (kind == "section" || kind == "detail")
                {
                    var l = ViewMarkerMath.SectionLineFromCrop(org.X, org.Y, bx.X, bx.Y, cb.Min.X, cb.Max.X);
                    d["sectionLine"] = LineObj(l, frame);
                }
                else if (kind == "callout")
                {
                    var c = ViewMarkerMath.RectCorners(org.X, org.Y, bx.X, bx.Y, by.X, by.Y, cb.Min.X, cb.Min.Y, cb.Max.X, cb.Max.Y);
                    d["cropPolygon"] = LineObj(c, frame);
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

        // ---- 幾何 ----
        private sealed class GeoAcc
        {
            public JArray Curves = new JArray();
            public int Solids, Faces, Other, Instances, Errors;
            public string FirstError;
        }

        private static JObject ReadGeometry(Document doc, View host, ViewFrame frame, Element e, List<string> warnings)
        {
            var acc = new GeoAcc();
            var cache = new Dictionary<long, JToken>();
            try
            {
                var opt = new Options { View = host, ComputeReferences = false, IncludeNonVisibleObjects = false };
                var ge = e.get_Geometry(opt);
                if (ge != null) Walk(doc, ge, frame, acc, cache, 0);
            }
            catch (Exception ex) { acc.Errors++; acc.FirstError = ex.GetType().Name + " " + ex.Message; warnings.Add("元件 " + e.Id.Value + " get_Geometry 失敗：" + acc.FirstError); }
            var g = new JObject { ["count"] = acc.Curves.Count, ["curves"] = acc.Curves };
            if (acc.Solids + acc.Faces + acc.Other + acc.Instances > 0) g["ignored"] = new JObject { ["solids"] = acc.Solids, ["faces"] = acc.Faces, ["other"] = acc.Other, ["instances"] = acc.Instances };
            if (acc.FirstError != null) g["error"] = acc.FirstError;
            return g;
        }

        private static void Walk(Document doc, GeometryElement ge, ViewFrame frame, GeoAcc acc, Dictionary<long, JToken> styleCache, int depth)
        {
            if (depth > 6) return;
            foreach (var go in ge)
            {
                try
                {
                    var c = go as Curve;
                    if (c != null) { AddCurve(doc, c, go, frame, acc, styleCache); continue; }
                    var pl = go as PolyLine;
                    if (pl != null) { AddPoly(doc, pl, go, frame, acc, styleCache); continue; }
                    var gi = go as GeometryInstance;
                    if (gi != null) { acc.Instances++; Walk(doc, gi.GetInstanceGeometry(), frame, acc, styleCache, depth + 1); continue; }
                    if (go is Solid) acc.Solids++; else if (go is Face) acc.Faces++; else acc.Other++;
                }
                catch (Exception ex) { acc.Errors++; if (acc.FirstError == null) acc.FirstError = ex.GetType().Name + " " + ex.Message; }
            }
        }

        private static void AddCurve(Document doc, Curve c, GeometryObject go, ViewFrame frame, GeoAcc acc, Dictionary<long, JToken> styleCache)
        {
            var pts = (c is Line) ? new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) } : c.Tessellate().ToList();
            var o = new JObject { ["kind"] = c.GetType().Name };
            FillPoints(o, pts, frame);
            var arc = c as Arc;
            if (arc != null)
            {
                bool cyc = false; try { cyc = arc.IsCyclic; } catch { }
                o["arc"] = new JObject { ["center"] = Pt(arc.Center, frame), ["radiusM"] = Round(arc.Radius * FtToM), ["isCircle"] = cyc };
            }
            o["style"] = StyleOf(doc, go, styleCache);
            acc.Curves.Add(o);
        }

        private static void AddPoly(Document doc, PolyLine pl, GeometryObject go, ViewFrame frame, GeoAcc acc, Dictionary<long, JToken> styleCache)
        {
            var o = new JObject { ["kind"] = "PolyLine" };
            FillPoints(o, pl.GetCoordinates().ToList(), frame);
            o["style"] = StyleOf(doc, go, styleCache);
            acc.Curves.Add(o);
        }

        private static void FillPoints(JObject o, List<XYZ> pts, ViewFrame frame)
        {
            var xy = new JArray(); var uv = new JArray();
            foreach (var p in pts)
            {
                xy.Add(Round(p.X * FtToM)); xy.Add(Round(p.Y * FtToM));
                double u, v, w; frame.Project(new Vec3(p.X, p.Y, p.Z), out u, out v, out w);
                uv.Add(Round(u * FtToM)); uv.Add(Round(v * FtToM));
            }
            o["xy"] = xy; o["uv"] = uv;
        }

        private static string Hex(Color c)
        {
            if (c == null || !c.IsValid) return null;
            return "#" + c.Red.ToString("x2") + c.Green.ToString("x2") + c.Blue.ToString("x2");
        }

        /// <summary>GraphicsStyle → {graphicsStyleId, category, subCategory, styleType, pen, color, linePattern}；沒有樣式＝null（同一樣式快取）。</summary>
        private static JToken StyleOf(Document doc, GeometryObject go, Dictionary<long, JToken> cache)
        {
            ElementId sid = null;
            try { sid = go.GraphicsStyleId; } catch { }
            if (sid == null || sid.Value <= 0) return JValue.CreateNull();
            JToken hit;
            if (cache.TryGetValue(sid.Value, out hit)) return hit.DeepClone();
            JToken res = JValue.CreateNull();
            try
            {
                var gs = doc.GetElement(sid) as GraphicsStyle;
                if (gs != null)
                {
                    var o = new JObject { ["graphicsStyleId"] = sid.Value, ["name"] = SafeName(gs) };
                    GraphicsStyleType st = gs.GraphicsStyleType;
                    o["styleType"] = st.ToString();
                    var cat = gs.GraphicsStyleCategory;
                    if (cat != null)
                    {
                        Category parent = null; try { parent = cat.Parent; } catch { }
                        if (parent != null) { o["category"] = parent.Name; o["subCategory"] = cat.Name; }
                        else o["category"] = cat.Name;
                        try { var w = cat.GetLineWeight(st); if (w.HasValue) o["pen"] = w.Value; } catch { }
                        o["color"] = Str(Hex(TryRef(() => cat.LineColor)));
                        try
                        {
                            var pid = cat.GetLinePatternId(st);
                            if (pid != null) { if (pid.Value > 0) { var lp = doc.GetElement(pid); o["linePattern"] = SafeName(lp); } else o["linePattern"] = "Solid"; }
                        }
                        catch { }
                    }
                    res = o;
                }
            }
            catch { }
            cache[sid.Value] = res;
            return res.DeepClone();
        }
    }
}
