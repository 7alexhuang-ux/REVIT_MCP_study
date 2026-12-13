using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;

namespace RevitDrawingExport.Export
{
    public sealed class StyleExportOptions
    {
        /// <summary>true＝掃描視圖內每個元件的 GetElementOverrides（A101 L1 這類視圖約數千件，數秒內完成）。</summary>
        public bool IncludeElementOverrides = true;
        /// <summary>元件層級覆寫逐筆輸出的上限（總數與各欄位統計不受限）。</summary>
        public int MaxElementOverrides = 3000;
        /// <summary>true＝輸出文件內全部材料；false（預設）只輸出被類別物件樣式引用的材料。</summary>
        public bool IncludeAllMaterials;
    }

    /// <summary>
    /// 0.7.6 唯讀：把 Revit 的「圖面屬性規則」本身匯出，網頁不必從匯出線反推。
    /// 物件樣式（類別／子類別的切面與投影線寬筆號、線色、線型、材料）、線型定義（LinePatternElement 的段）、
    /// 填充圖樣定義（FillPatternElement 的格線）、材料的表面／切面填充、該視圖的類別／過濾器／元件層級覆寫。
    /// 線寬表（筆號→毫米）API 讀不到，見 <see cref="LineWeightProbe"/>（probe_line_weights）。
    /// </summary>
    public static class StyleExporter
    {
        private const double MmPerFt = 304.8;

        public static JObject Export(Document doc, View view, StyleExportOptions opt)
        {
            var warnings = new List<string>();
            var pensUsed = new SortedSet<int>();
            var materialIds = new HashSet<long>();
            var root = new JObject
            {
                ["schema"] = "revit-styles",
                ["version"] = 1,
                ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                ["units"] = "feet",
                ["document"] = doc.Title,
            };

            // ---- 視圖 ----
            if (view != null) root["view"] = ViewJson(doc, view);

            // ---- 類別與子類別（物件樣式＋此視圖的覆寫） ----
            var cats = new JArray();
            int nCat = 0, nSub = 0, nHiddenInView = 0, nCatOverride = 0;
            try
            {
                foreach (Category c in doc.Settings.Categories)
                {
                    if (c == null) continue;
                    CategoryType ct;
                    try { ct = c.CategoryType; } catch { continue; }
                    if (ct == CategoryType.Internal) continue;
                    var rec = CategoryJson(doc, view, c, null, pensUsed, materialIds, warnings);
                    cats.Add(rec); nCat++;
                    CountCat(rec, ref nHiddenInView, ref nCatOverride);
                    try
                    {
                        foreach (Category sc in c.SubCategories)
                        {
                            if (sc == null) continue;
                            var srec = CategoryJson(doc, view, sc, c, pensUsed, materialIds, warnings);
                            cats.Add(srec); nSub++;
                            CountCat(srec, ref nHiddenInView, ref nCatOverride);
                        }
                    }
                    catch (Exception ex) { warnings.Add("子類別讀取失敗 " + SafeName(c) + "：" + ex.GetType().Name + " " + ex.Message); }
                }
            }
            catch (Exception ex) { warnings.Add("類別列舉失敗：" + ex.GetType().Name + " " + ex.Message); }
            root["categories"] = cats;

            // ---- 線型定義 ----
            var lps = new JArray();
            try
            {
                lps.Add(new JObject { ["id"] = LinePatternElement.GetSolidPatternId().Value, ["name"] = "Solid", ["solid"] = true, ["segments"] = new JArray() });
                foreach (var el in new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)).Cast<LinePatternElement>())
                {
                    var o = new JObject { ["id"] = el.Id.Value, ["name"] = SafeName(el) };
                    var segs = new JArray();
                    try
                    {
                        foreach (var s in el.GetLinePattern().GetSegments())
                            segs.Add(new JObject { ["type"] = s.Type.ToString(), ["lengthFt"] = Round(s.Length, 8), ["lengthMm"] = Round(s.Length * MmPerFt, 4) });
                    }
                    catch (Exception ex) { warnings.Add("線型段讀取失敗 " + SafeName(el) + "：" + ex.Message); }
                    o["segments"] = segs; o["solid"] = segs.Count == 0;
                    lps.Add(o);
                }
            }
            catch (Exception ex) { warnings.Add("線型列舉失敗：" + ex.GetType().Name + " " + ex.Message); }
            root["linePatterns"] = lps;

            // ---- 填充圖樣定義 ----
            var fps = new JArray();
            try
            {
                foreach (var el in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>())
                {
                    var o = new JObject { ["id"] = el.Id.Value, ["name"] = SafeName(el) };
                    try
                    {
                        var fp = el.GetFillPattern();
                        o["name"] = fp.Name; o["target"] = fp.Target.ToString(); o["solid"] = fp.IsSolidFill;
                        var grids = new JArray();
                        if (!fp.IsSolidFill)
                        {
                            foreach (var g in fp.GetFillGrids())
                            {
                                var go = new JObject
                                {
                                    ["angleDeg"] = Round(g.Angle * 180.0 / Math.PI, 6),
                                    ["originU"] = Round(g.Origin.U, 8), ["originV"] = Round(g.Origin.V, 8),
                                    ["shiftFt"] = Round(g.Shift, 8), ["offsetFt"] = Round(g.Offset, 8),
                                };
                                try { go["segmentsFt"] = new JArray(g.GetSegments().Select(x => (object)Round(x, 8)).ToArray()); } catch { }
                                grids.Add(go);
                            }
                        }
                        o["grids"] = grids;
                    }
                    catch (Exception ex) { warnings.Add("填充圖樣讀取失敗 " + SafeName(el) + "：" + ex.Message); }
                    fps.Add(o);
                }
            }
            catch (Exception ex) { warnings.Add("填充圖樣列舉失敗：" + ex.GetType().Name + " " + ex.Message); }
            root["fillPatterns"] = fps;

            // ---- 材料（被類別物件樣式引用者，或全部） ----
            var mats = new JArray();
            try
            {
                IEnumerable<Material> src = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>();
                foreach (var m in src)
                {
                    if (!opt.IncludeAllMaterials && !materialIds.Contains(m.Id.Value)) continue;
                    var o = new JObject { ["id"] = m.Id.Value, ["name"] = SafeName(m), ["color"] = Hex(m.Color), ["transparency"] = SafeInt(() => m.Transparency) };
                    // 0.7.7：材料沒有圖樣（patternId 無效）時只剩顏色的 surfaceFg／cutFg 等沒有意義，不輸出
                    var fg = PatternJson(doc, m.SurfaceForegroundPatternId, m.SurfaceForegroundPatternColor, true); if (fg != null) o["surfaceFg"] = fg;
                    var bg = PatternJson(doc, m.SurfaceBackgroundPatternId, m.SurfaceBackgroundPatternColor, true); if (bg != null) o["surfaceBg"] = bg;
                    var cf = PatternJson(doc, m.CutForegroundPatternId, m.CutForegroundPatternColor, true); if (cf != null) o["cutFg"] = cf;
                    var cb = PatternJson(doc, m.CutBackgroundPatternId, m.CutBackgroundPatternColor, true); if (cb != null) o["cutBg"] = cb;
                    mats.Add(o);
                }
            }
            catch (Exception ex) { warnings.Add("材料列舉失敗：" + ex.GetType().Name + " " + ex.Message); }
            root["materials"] = mats;

            // ---- 視圖過濾器 ----
            int nFilters = 0;
            if (view != null)
            {
                var fl = new JArray();
                try
                {
                    foreach (var fid in view.GetFilters())
                    {
                        var fe = doc.GetElement(fid) as ParameterFilterElement;
                        var o = new JObject { ["id"] = fid.Value, ["name"] = fe != null ? fe.Name : null };
                        try { o["enabled"] = view.GetIsFilterEnabled(fid); } catch { }
                        try { o["visible"] = view.GetFilterVisibility(fid); } catch { }
                        try
                        {
                            var ov = OgsJson(doc, view.GetFilterOverrides(fid), pensUsed);
                            if (ov != null) o["override"] = ov;
                        }
                        catch { }
                        try { if (fe != null) o["categories"] = new JArray(fe.GetCategories().Select(x => (object)CatLabel(doc, x)).ToArray()); } catch { }
                        fl.Add(o); nFilters++;
                    }
                }
                catch (Exception ex) { warnings.Add("視圖過濾器讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
                root["filters"] = fl;
            }

            // ---- 元件層級覆寫 ----
            JObject elOv = null;
            if (view != null && opt.IncludeElementOverrides) elOv = ElementOverrides(doc, view, opt, pensUsed, warnings);
            if (elOv != null) root["elementOverrides"] = elOv;

            // ---- 線寬表 ----
            root["lineWeightTable"] = new JObject
            {
                ["status"] = "api-unavailable",
                ["note"] = "Revit API 沒有公開「線寬表」（Manage → Additional Settings → Line Weights：Model／Perspective／Annotation 各 16 筆）。"
                    + "已對照 RevitAPI 2024.3.60 的型別與 XML 文件：只有 DGN／DWG 匯出的 ExportLineweightTable（對應到目的檔線寬名稱，不是厚度）。"
                    + "筆號→毫米請用 probe_line_weights 校準（在暫存視圖畫 1–16 號線、讀 CustomExporter 回報的 LineWidth，結束 RollBack）；"
                    + "Annotation／Perspective 兩張表目前沒有探測方法（未查證）。",
                ["penNumbersUsed"] = new JArray(pensUsed.Where(x => x >= 1).Select(x => (object)x).ToArray()),   // 0.7.7：濾掉 -1／0（未設）
                ["probeCommand"] = "probe_line_weights",
            };

            root["stats"] = new JObject
            {
                ["categories"] = nCat, ["subCategories"] = nSub,
                ["linePatterns"] = lps.Count, ["fillPatterns"] = fps.Count, ["materials"] = mats.Count,
                ["filters"] = nFilters,
                ["categoriesHiddenInView"] = view != null ? (int?)nHiddenInView : null,
                ["categoriesWithViewOverride"] = view != null ? (int?)nCatOverride : null,
                ["elementOverrides"] = elOv != null ? elOv["total"] : null,
            };
            root["warnings"] = new JArray(warnings.Select(x => (object)x).ToArray());
            return root;
        }

        private static void CountCat(JObject rec, ref int hidden, ref int overrides)
        {
            JToken t;
            if (rec.TryGetValue("hiddenInView", out t) && t.Type == JTokenType.Boolean && t.Value<bool>()) hidden++;
            if (rec.TryGetValue("viewOverride", out t) && t.Type == JTokenType.Object) overrides++;
        }

        private static JObject ViewJson(Document doc, View view)
        {
            var o = new JObject
            {
                ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name,
                ["viewType"] = view.ViewType.ToString(),
                ["scale"] = SafeInt(() => view.Scale),
                ["detailLevel"] = SafeStr(() => view.DetailLevel.ToString()),
                ["displayStyle"] = SafeStr(() => view.DisplayStyle.ToString()),
            };
            try
            {
                var tid = view.ViewTemplateId;
                if (tid != null && tid.Value > 0) { o["templateId"] = tid.Value; o["templateName"] = SafeName(doc.GetElement(tid)); }
            }
            catch { }
            return o;
        }

        private static JObject CategoryJson(Document doc, View view, Category c, Category parent, SortedSet<int> pens, HashSet<long> materialIds, List<string> warnings)
        {
            long id = c.Id.Value;
            var o = new JObject { ["id"] = id, ["name"] = SafeName(c) };
            if (parent != null) { o["parentId"] = parent.Id.Value; o["parentName"] = SafeName(parent); }
            else { try { o["categoryType"] = c.CategoryType.ToString(); } catch { } }
            if (id < 0 && id > int.MinValue) { try { o["bic"] = ((BuiltInCategory)(int)id).ToString(); } catch { } }
            try { o["isCuttable"] = c.IsCuttable; } catch { }

            // 物件樣式（Manage → Object Styles）
            var style = new JObject();
            int? cutPen = PenOf(c, GraphicsStyleType.Cut), projPen = PenOf(c, GraphicsStyleType.Projection);
            if (cutPen.HasValue) { style["cutPen"] = cutPen.Value; pens.Add(cutPen.Value); }
            if (projPen.HasValue) { style["projPen"] = projPen.Value; pens.Add(projPen.Value); }
            style["lineColor"] = SafeStr(() => Hex(c.LineColor));
            AddPattern(doc, style, "cutPattern", () => c.GetLinePatternId(GraphicsStyleType.Cut));
            AddPattern(doc, style, "projPattern", () => c.GetLinePatternId(GraphicsStyleType.Projection));
            try
            {
                var m = c.Material;
                if (m != null && m.Id.Value > 0) { style["materialId"] = m.Id.Value; style["materialName"] = m.Name; materialIds.Add(m.Id.Value); }
            }
            catch { }
            o["style"] = style;

            // 此視圖的覆寫（V/G）
            if (view != null)
            {
                try { o["hiddenInView"] = view.GetCategoryHidden(c.Id); } catch { }
                try
                {
                    var ov = OgsJson(doc, view.GetCategoryOverrides(c.Id), pens);
                    if (ov != null) o["viewOverride"] = ov;
                }
                catch { }
            }
            return o;
        }

        private static int? PenOf(Category c, GraphicsStyleType t)
        {
            try { return c.GetLineWeight(t); } catch { return null; }
        }

        private static void AddPattern(Document doc, JObject target, string key, Func<ElementId> get)
        {
            try
            {
                var pid = get();
                if (pid == null) return;
                if (pid.Value == LinePatternElement.GetSolidPatternId().Value) { target[key + "Id"] = pid.Value; target[key + "Name"] = "Solid"; return; }
                if (pid.Value <= 0) return;
                target[key + "Id"] = pid.Value; target[key + "Name"] = SafeName(doc.GetElement(pid));
            }
            catch { }
        }

        /// <summary>OverrideGraphicSettings → JSON，只含「有設」的欄位；全部預設回 null。</summary>
        internal static JObject OgsJson(Document doc, OverrideGraphicSettings g, SortedSet<int> pens)
        {
            if (g == null) return null;
            var o = new JObject();
            if (g.ProjectionLineWeight != OverrideGraphicSettings.InvalidPenNumber) { o["projWeight"] = g.ProjectionLineWeight; if (pens != null) pens.Add(g.ProjectionLineWeight); }
            if (g.CutLineWeight != OverrideGraphicSettings.InvalidPenNumber) { o["cutWeight"] = g.CutLineWeight; if (pens != null) pens.Add(g.CutLineWeight); }
            var pc = Hex(g.ProjectionLineColor); if (pc != null) o["projColor"] = pc;
            var cc = Hex(g.CutLineColor); if (cc != null) o["cutColor"] = cc;
            AddPattern(doc, o, "projPattern", () => g.ProjectionLinePatternId.Value > 0 ? g.ProjectionLinePatternId : null);
            AddPattern(doc, o, "cutPattern", () => g.CutLinePatternId.Value > 0 ? g.CutLinePatternId : null);
            if (g.Halftone) o["halftone"] = true;
            if (g.Transparency != 0) o["transparency"] = g.Transparency;
            if (g.DetailLevel != ViewDetailLevel.Undefined) o["detailLevel"] = g.DetailLevel.ToString();
            var sf = PatternJson(doc, g.SurfaceForegroundPatternId, g.SurfaceForegroundPatternColor); if (sf != null) { SetVisible(sf, () => g.IsSurfaceForegroundPatternVisible); o["surfaceFg"] = sf; }
            var sb = PatternJson(doc, g.SurfaceBackgroundPatternId, g.SurfaceBackgroundPatternColor); if (sb != null) { SetVisible(sb, () => g.IsSurfaceBackgroundPatternVisible); o["surfaceBg"] = sb; }
            var cf = PatternJson(doc, g.CutForegroundPatternId, g.CutForegroundPatternColor); if (cf != null) { SetVisible(cf, () => g.IsCutForegroundPatternVisible); o["cutFg"] = cf; }
            var cb = PatternJson(doc, g.CutBackgroundPatternId, g.CutBackgroundPatternColor); if (cb != null) { SetVisible(cb, () => g.IsCutBackgroundPatternVisible); o["cutBg"] = cb; }
            return o.Count == 0 ? null : o;
        }

        private static void SetVisible(JObject o, Func<bool> f) { try { o["visible"] = f(); } catch { } }

        /// <summary>填充圖樣＋顏色；圖樣無效且顏色無效回 null。</summary>
        private static JObject PatternJson(Document doc, ElementId pid, Color col, bool requirePattern = false)
        {
            bool hasP = pid != null && pid.Value > 0;
            string hex = Hex(col);
            if (!hasP && hex == null) return null;
            if (requirePattern && !hasP) return null;
            var o = new JObject();
            if (hasP) { o["patternId"] = pid.Value; o["patternName"] = SafeName(doc.GetElement(pid)); }
            if (hex != null) o["color"] = hex;
            return o;
        }

        private static JObject ElementOverrides(Document doc, View view, StyleExportOptions opt, SortedSet<int> pens, List<string> warnings)
        {
            var items = new JArray();
            var byCat = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var fields = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int scanned = 0, total = 0, errors = 0;
            try
            {
                foreach (var e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
                {
                    scanned++;
                    JObject ov;
                    try { ov = OgsJson(doc, view.GetElementOverrides(e.Id), pens); }
                    catch { errors++; continue; }
                    if (ov == null) continue;
                    total++;
                    foreach (var p in ov.Properties())
                    {
                        string k = p.Name;
                        if (k == "projPatternName" || k == "cutPatternName") continue;
                        if (k == "projPatternId") k = "projPattern"; else if (k == "cutPatternId") k = "cutPattern";
                        int n; fields.TryGetValue(k, out n); fields[k] = n + 1;
                    }
                    string cat = SafeStr(() => e.Category != null ? e.Category.Name : null) ?? "(none)";
                    int cn; byCat.TryGetValue(cat, out cn); byCat[cat] = cn + 1;
                    if (items.Count < opt.MaxElementOverrides)
                    {
                        var io = new JObject { ["id"] = e.Id.Value, ["cat"] = cat };
                        try
                        {
                            var ty = doc.GetElement(e.GetTypeId()) as ElementType;
                            if (ty != null) { io["family"] = ty.FamilyName; io["type"] = ty.Name; }
                        }
                        catch { }
                        io["override"] = ov;
                        items.Add(io);
                    }
                }
            }
            catch (Exception ex) { warnings.Add("元件層級覆寫掃描失敗：" + ex.GetType().Name + " " + ex.Message); }
            var res = new JObject
            {
                ["scanned"] = scanned, ["total"] = total, ["readErrors"] = errors,
                ["truncated"] = total > items.Count,
                ["byField"] = JObject.FromObject(fields),
                ["byCategory"] = JObject.FromObject(byCat),
                ["items"] = items,
            };
            return res;
        }

        private static string CatLabel(Document doc, ElementId id)
        {
            try
            {
                if (id == null) return null;
                var c = Category.GetCategory(doc, id);
                return c != null ? c.Name : id.Value.ToString(CultureInfo.InvariantCulture);
            }
            catch { return id != null ? id.Value.ToString(CultureInfo.InvariantCulture) : null; }
        }

        private static string Hex(Color c)
        {
            try
            {
                if (c == null || !c.IsValid) return null;
                return "#" + c.Red.ToString("x2") + c.Green.ToString("x2") + c.Blue.ToString("x2");
            }
            catch { return null; }
        }

        private static string SafeName(Element e) { try { return e != null ? e.Name : null; } catch { return null; } }
        private static string SafeName(Category c) { try { return c != null ? c.Name : null; } catch { return null; } }
        private static string SafeStr(Func<string> f) { try { return f(); } catch { return null; } }
        private static int? SafeInt(Func<int> f) { try { return f(); } catch { return null; } }
        private static double Round(double d, int n) { return Math.Round(d, n); }
    }
}
