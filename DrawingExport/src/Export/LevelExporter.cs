using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;
using static RevitDrawingExport.Export.AnnotationExportCommon;

namespace RevitDrawingExport.Export
{
    public sealed class LevelExportOptions
    {
        /// <summary>true＝連此視圖看不到的 Level 也輸出（visibleInView=false、沒有視圖內範圍）。</summary>
        public bool IncludeHidden;
        /// <summary>true（預設）＝每個 Level 類型附全部類型參數（typeParams）。</summary>
        public bool IncludeTypeParams = true;
    }

    /// <summary>
    /// 0.7.21 唯讀 export_levels：一張視圖裡的樓層線（Level）真資料——剖面／立面視圖看到的 Level 線（視圖範圍、兩端標頭符號是否顯示與位置、文字、線型線寬顏色）。
    /// 與 export_grids 同一套寫法（DatumPlane：GetCurvesInView／GetDatumExtentTypeInView／IsBubbleVisibleInView／GetLeader），不開交易、不改模型。
    /// 動機：網頁端缺口統計 Levels 65.0k（剖面／立面的 Level 線與標頭是前幾名缺口），export_grids 只輸出 Grid。
    /// 座標：Level 線在剖面／立面是 3D 世界座標的水平線，所以輸出 viewPath3dM（x、y、z，公尺）與 viewPathUv（視圖座標 uv，公尺，與 export_view_2d 同座標系）。
    /// 平面視圖不顯示 Level 線（stats.notes 會說明），輸出空清單。
    /// </summary>
    public static class LevelExporter
    {
        public static JObject Export(Document doc, View view, LevelExportOptions opt)
        {
            var warnings = new List<string>();
            var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);
            string viewKind = CutPatternMath.ViewKind(vinfo.ViewType);
            if (viewKind == "plan")
                notes.Add("本視圖是平面類視圖（" + vinfo.ViewType + "）：Revit 不在平面視圖畫 Level 線，預期沒有可見的 Level；Level 線出現在剖面、立面、詳圖視圖。");

            var visibleIds = new HashSet<long>();
            try { foreach (var id in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Level)).ToElementIds()) visibleIds.Add(id.Value); }
            catch (Exception ex) { warnings.Add("視圖內 Level 列舉失敗：" + ex.GetType().Name + " " + ex.Message); }

            IEnumerable<Level> src = opt.IncludeHidden
                ? new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                : new FilteredElementCollector(doc, view.Id).OfClass(typeof(Level)).Cast<Level>();
            var levels = src.OrderBy(l => SafeElevation(l)).ThenBy(l => l.Id.Value).ToList();

            var heads = new Dictionary<long, GridExporter.HeadInfo>();
            var typeDumped = new HashSet<long>();
            var typeInfos = new JArray();
            var arr = new JArray();
            int nPath = 0, nB0 = 0, nB1 = 0, nLeader = 0, n2d0 = 0, n2d1 = 0, nHidden = 0, nNotHoriz = 0, nWithHead = 0;

            foreach (var lv in levels)
            {
                double elev = SafeElevation(lv);
                var o = new JObject { ["id"] = lv.Id.Value, ["uniqueId"] = SafeUid(lv), ["name"] = SafeName(lv), ["elevationFt"] = Round(elev, 6), ["elevationM"] = Round(elev * FtToM, 6) };
                // 標頭裡的文字：樓層名稱＋高度顯示字串（專案單位，例 "100' - 0\""）；實際畫在圖面的字另見 export_view_2d 的 texts
                string elevDisplay = null;
                try { var pe = lv.get_Parameter(BuiltInParameter.LEVEL_ELEV); if (pe != null) elevDisplay = pe.AsValueString(); } catch { }
                o["text"] = new JObject { ["name"] = SafeName(lv), ["elevationDisplay"] = Str(elevDisplay) };
                try { var pb = lv.get_Parameter(BuiltInParameter.LEVEL_IS_STRUCTURAL); if (pb != null) o["isStructural"] = pb.AsInteger() != 0; } catch { }
                bool visible = visibleIds.Contains(lv.Id.Value);
                o["visibleInView"] = visible;
                if (!visible) nHidden++;

                // ---- 類型與樣式 ----
                ElementType lt = null;
                try { var tid = lv.GetTypeId(); if (tid != null && tid.Value > 0) lt = doc.GetElement(tid) as ElementType; } catch { }
                if (lt != null)
                {
                    o["typeId"] = lt.Id.Value; o["typeName"] = SafeName(lt);
                    var pmap = GridExporter.ParamMap(lt);
                    o["style"] = StyleFrom(doc, pmap);
                    if (typeDumped.Add(lt.Id.Value))
                    {
                        var ti = new JObject { ["typeId"] = lt.Id.Value, ["typeName"] = SafeName(lt) };
                        if (opt.IncludeTypeParams) ti["typeParams"] = GridExporter.DumpParams(pmap);
                        var hi = GridExporter.ReadHead(doc, lt, pmap, BuiltInCategory.OST_LevelHeads);
                        heads[lt.Id.Value] = hi;
                        ti["head"] = GridExporter.HeadJson(hi);
                        typeInfos.Add(ti);
                    }
                    GridExporter.HeadInfo h;
                    if (heads.TryGetValue(lt.Id.Value, out h)) { o["head"] = GridExporter.HeadJson(h); if (h.SymbolId > 0) nWithHead++; }
                }

                // ---- 視圖內資訊（只有此視圖看得到才讀；GetCurvesInView 對看不到的會丟 ArgumentException） ----
                bool canShow = false;
                try { canShow = lv.CanBeVisibleInView(view); } catch { }
                if (!canShow) { arr.Add(o); continue; }

                DatumExtentType e0 = DatumExtentType.Model, e1 = DatumExtentType.Model;
                bool extOk = true;
                try { e0 = lv.GetDatumExtentTypeInView(DatumEnds.End0, view); e1 = lv.GetDatumExtentTypeInView(DatumEnds.End1, view); }
                catch (Exception ex) { extOk = false; warnings.Add("Level " + SafeName(lv) + " 延伸狀態讀取失敗：" + ex.Message); }
                if (extOk)
                {
                    o["extentEnd0"] = e0.ToString(); o["extentEnd1"] = e1.ToString();
                    o["is2dEnd0"] = e0 == DatumExtentType.ViewSpecific; o["is2dEnd1"] = e1 == DatumExtentType.ViewSpecific;
                    if (e0 == DatumExtentType.ViewSpecific) n2d0++;
                    if (e1 == DatumExtentType.ViewSpecific) n2d1++;
                }

                var vsCurves = CurvesIn(lv, DatumExtentType.ViewSpecific, view, warnings);
                var mdCurves = CurvesIn(lv, DatumExtentType.Model, view, warnings);
                var vsPts = vsCurves.Count > 0 ? Pts(vsCurves[0]) : null;
                var mdPts = mdCurves.Count > 0 ? Pts(mdCurves[0]) : null;
                if (vsPts != null) o["viewSpecificPath3dM"] = Flat3(vsPts);
                if (mdPts != null) o["modelInViewPath3dM"] = Flat3(mdPts);
                o["viewCurveCount"] = Math.Max(vsCurves.Count, mdCurves.Count);

                // 實際顯示範圍：同 export_grids 0.7.8 的做法，優先取 GetCurvesInView(ViewSpecific)，取不到才用 Model 曲線
                List<XYZ> path = null; string kind = null;
                if (vsPts != null) { path = vsPts; kind = "ViewSpecific"; }
                else if (mdPts != null) { path = mdPts; kind = "Model(fallback)"; }
                if (path != null)
                {
                    o["viewPath3dM"] = Flat3(path); o["viewPathUv"] = FlatUv(path, frame); o["viewPathKind"] = kind; nPath++;
                    var uv = FlatUvFt(path, frame);
                    if (uv.Length >= 4)
                    {
                        double tolFt = 1e-3;
                        bool horiz = LevelMath.IsHorizontalInView(uv[1], uv[uv.Length - 1], tolFt);
                        o["horizontalInView"] = horiz;
                        if (!horiz) nNotHoriz++;
                        var exp = LevelMath.ExpectedV(elev, vinfo.Origin.Z, vinfo.Up.Z);
                        if (exp.HasValue) { o["expectedVFt"] = Round(exp.Value, 6); o["vFt"] = Round(uv[1], 6); }
                    }
                }

                // ---- 標頭圓／符號是否顯示、引線 ----
                bool hasHeadSymbol = o["head"] is JObject hj && hj["symbolId"] != null;
                bool? b0 = SafeBubble(lv, DatumEnds.End0, view), b1 = SafeBubble(lv, DatumEnds.End1, view);
                if (b0.HasValue) { o["bubbleApiEnd0"] = b0.Value; o["bubbleEnd0"] = b0.Value && hasHeadSymbol; if (b0.Value && hasHeadSymbol) nB0++; }
                if (b1.HasValue) { o["bubbleApiEnd1"] = b1.Value; o["bubbleEnd1"] = b1.Value && hasHeadSymbol; if (b1.Value && hasHeadSymbol) nB1++; }
                bool? h0 = SafeHasBubble(lv, DatumEnds.End0, view), h1 = SafeHasBubble(lv, DatumEnds.End1, view);
                if (h0.HasValue) o["hasBubbleEnd0"] = h0.Value;
                if (h1.HasValue) o["hasBubbleEnd1"] = h1.Value;
                var l0 = LeaderJson(lv, DatumEnds.End0, view, frame); var l1 = LeaderJson(lv, DatumEnds.End1, view, frame);
                if (l0 != null) { o["leaderEnd0"] = l0; nLeader++; }
                if (l1 != null) { o["leaderEnd1"] = l1; nLeader++; }
                arr.Add(o);
            }

            double? rMm = GridExporter.Mode(heads.Values.Select(x => x.RadiusMm)), tFt = GridExporter.Mode(heads.Values.Select(x => x.TextHeightFt));
            notes.Add("viewPath3dM／viewPathUv＝GetCurvesInView(ViewSpecific)（取不到才用 Model 曲線）；起點對應 DatumEnds.End0、終點對應 End1；剖面／立面視圖的 Level 線是水平線（horizontalInView 應為 true；expectedVFt＝Level 高度−視圖原點高度，與 vFt 應相等）。");
            notes.Add("style 取自 Level 類型參數 Line Weight（pen）、Color（c）、Line Pattern（pat／patName）；V/G 對 Levels 類別的覆寫未套用（見 export_styles）；wmm 不輸出（筆號→毫米請用 probe_line_weights）。");
            notes.Add("head＝類型參數裡類別為 OST_LevelHeads 的族群類型（標頭符號）；radiusPaperMm／textHeightFt 來源與 export_grids 相同（符號參數或名稱解析），查不到為 null。標頭文字內容＝text.name＋text.elevationDisplay（圖面實際畫的字請看 export_view_2d 的 texts）。");
            notes.Add("連結模型內的 Level 不輸出；Scope Box 範圍、半色調、過濾器造成的隱藏未處理。");
            if (!rMm.HasValue && heads.Count > 0) notes.Add("標頭符號半徑查不到，head.radiusPaperMm 為 null。");
            if (!tFt.HasValue && heads.Count > 0) notes.Add("標頭文字高度查不到，head.textHeightFt 為 null。");

            return new JObject
            {
                ["schema"] = "drawing2d-levels",
                ["version"] = 1,
                ["units"] = "m",
                ["source"] = new JObject
                {
                    ["kind"] = "plugin-export_levels",
                    ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                    ["document"] = doc.Title,
                    ["note"] = "由 export_levels 直接從 Revit 模型讀取（Level.GetCurvesInView／IsBubbleVisibleInView／GetLeader），不是從 export_view_2d 答案線反推。",
                },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["kind"] = viewKind, ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["head"] = new JObject
                {
                    ["radiusPaperMm"] = rMm.HasValue ? (JToken)Round(rMm.Value, 4) : JValue.CreateNull(),
                    ["textHeightFt"] = tFt.HasValue ? (JToken)Round(tFt.Value, 6) : JValue.CreateNull(),
                },
                ["headTypes"] = typeInfos,
                ["levels"] = arr,
                ["stats"] = new JObject
                {
                    ["levels"] = arr.Count, ["withViewPath"] = nPath, ["notHorizontal"] = nNotHoriz,
                    ["bubbleEnd0"] = nB0, ["bubbleEnd1"] = nB1, ["leaders"] = nLeader,
                    ["is2dEnd0"] = n2d0, ["is2dEnd1"] = n2d1, ["notVisibleInView"] = nHidden, ["levelTypes"] = typeInfos.Count, ["withHeadSymbol"] = nWithHead,
                },
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
        }

        // ---------- 工具 ----------
        private static double SafeElevation(Level l) { try { return l.Elevation; } catch { return 0; } }

        private static List<Curve> CurvesIn(Level l, DatumExtentType t, View v, List<string> warnings)
        {
            try { return l.GetCurvesInView(t, v).Where(c => c != null && c.IsBound).ToList(); }
            catch (Exception ex) { warnings.Add("Level " + SafeName(l) + " GetCurvesInView(" + t + ") 失敗：" + ex.GetType().Name + " " + ex.Message); return new List<Curve>(); }
        }

        private static List<XYZ> Pts(Curve c)
        {
            if (c is Line) return new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) };
            return c.Tessellate().ToList();
        }

        private static JArray Flat3(List<XYZ> pts)
        {
            var a = new JArray();
            foreach (var p in pts) { a.Add(Round(p.X * FtToM)); a.Add(Round(p.Y * FtToM)); a.Add(Round(p.Z * FtToM)); }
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

        /// <summary>視圖座標 uv（英呎），flat。</summary>
        private static double[] FlatUvFt(List<XYZ> pts, ViewFrame frame)
        {
            var r = new double[pts.Count * 2];
            for (int i = 0; i < pts.Count; i++)
            {
                double u, v, w;
                frame.Project(new Vec3(pts[i].X, pts[i].Y, pts[i].Z), out u, out v, out w);
                r[2 * i] = u; r[2 * i + 1] = v;
            }
            return r;
        }

        private static bool? SafeBubble(Level l, DatumEnds e, View v) { try { return l.IsBubbleVisibleInView(e, v); } catch { return null; } }
        private static bool? SafeHasBubble(Level l, DatumEnds e, View v) { try { return l.HasBubbleInView(e, v); } catch { return null; } }

        private static JObject LeaderJson(Level l, DatumEnds e, View v, ViewFrame frame)
        {
            try
            {
                var ld = l.GetLeader(e, v);
                if (ld == null) return null;
                var o = new JObject();
                try { o["shape"] = ld.LeaderShape.ToString(); } catch { }
                try { o["anchor"] = Pt3(ld.Anchor, frame); } catch { }
                try { o["elbow"] = Pt3(ld.Elbow, frame); } catch { }
                try { o["end"] = Pt3(ld.End, frame); } catch { }
                return o.Count == 0 ? null : o;
            }
            catch { return null; }   // 沒有引線時 API 可能丟 InvalidOperationException
        }

        /// <summary>{xyz（世界座標，公尺）, uv（視圖座標，公尺）}。</summary>
        private static JObject Pt3(XYZ p, ViewFrame frame)
        {
            return new JObject { ["xyz"] = new JArray(Round(p.X * FtToM), Round(p.Y * FtToM), Round(p.Z * FtToM)), ["uv"] = Uv(p, frame) };
        }

        // ---------- 樣式（Level 類型參數：Line Weight／Color／Line Pattern） ----------
        private static JObject StyleFrom(Document doc, Dictionary<string, Parameter> m)
        {
            var o = new JObject();
            var w = GridExporter.Get(m, "Line Weight");
            if (w != null && w.StorageType == StorageType.Integer) { try { o["pen"] = w.AsInteger(); } catch { } }
            var c = GridExporter.Get(m, "Color");
            if (c != null && c.StorageType == StorageType.Integer) { try { o["c"] = GridHeadMath.ColorIntToHex(c.AsInteger()); } catch { } }
            var pt = GridExporter.Get(m, "Line Pattern");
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
            return o;
        }
    }
}
