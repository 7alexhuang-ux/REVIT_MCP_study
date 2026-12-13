using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    /// <summary>export_view_2d 的可選覆寫（平面 View Range、剖面／立面剖面框）。</summary>
    public sealed class ViewOverrideSpec
    {
        public JObject ViewRange;   // { top|cutPlane|bottom|viewDepth: { level, offsetMm } }
        public JObject Section;     // { originMm, viewDir, widthMm, heightMm, farClipOffsetMm, farClipMode }
        /// <summary>
        /// 0.7.16：viewRangeOverride＝{ topOffsetFt, cutOffsetFt, bottomOffsetFt, depthOffsetFt }（英呎，相對視圖 GenLevel；省略＝不改），順序 [top, cut, bottom, viewDepth]。
        /// 與 <see cref="ViewRange"/> 不同：不複製視圖，直接在 TransactionGroup 內暫改來源視圖、匯出後 RollBack（同探針 hideBlockers）。
        /// </summary>
        public double?[] ViewRangeOverride;
        /// <summary>0.7.21：viewRangeOverride.planRegions："ignore"（預設）｜"follow"（暫時移除視圖擁有的 Plan Region，見 ViewRangeOverrideMath.ParsePlanRegions）。</summary>
        public string PlanRegionsMode = ViewRangeOverrideMath.PlanRegionsIgnore;
        /// <summary>需要走「複製視圖」路徑的覆寫（viewRange／section）。viewRangeOverride 走另一條路徑，不算在內。</summary>
        public bool Any { get { return ViewRange != null || Section != null; } }

        public static ViewOverrideSpec FromParams(JObject p)
        {
            var s = new ViewOverrideSpec();
            JToken t;
            if (p.TryGetValue("viewRange", out t) && t.Type == JTokenType.Object) s.ViewRange = (JObject)t;
            if (p.TryGetValue("section", out t) && t.Type == JTokenType.Object) s.Section = (JObject)t;
            if (p.TryGetValue("viewRangeOverride", out t) && t.Type != JTokenType.Null)
            {
                if (t.Type != JTokenType.Object) throw new ArgumentException("viewRangeOverride 必須是物件，例：{\"cutOffsetFt\":4,\"bottomOffsetFt\":0,\"depthOffsetFt\":-4}");
                s.ViewRangeOverride = ViewRangeOverrideMath.Parse((JObject)t);
                s.PlanRegionsMode = ViewRangeOverrideMath.ParsePlanRegions((JObject)t);
                if (s.ViewRange != null || s.Section != null)
                    throw new ArgumentException("viewRangeOverride 不能與 viewRange／section 併用（前者暫改來源視圖，後兩者複製視圖覆寫）");
            }
            return s;
        }
    }

    public static class ViewOverrides
    {
        private const double MmPerFt = 304.8;

        private static readonly string[] PlaneNames = { "top", "cut", "bottom", "viewDepth" };
        private static readonly PlanViewPlane[] Planes =
        {
            PlanViewPlane.TopClipPlane, PlanViewPlane.CutPlane, PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane,
        };
        // 覆寫參數的鍵（coordinator 規格用 cutPlane；內部統一用 cut）
        private static string[] SpecKeys(int i)
        {
            switch (i)
            {
                case 0: return new[] { "top" };
                case 1: return new[] { "cutPlane", "cut" };
                case 2: return new[] { "bottom" };
                default: return new[] { "viewDepth", "depth" };
            }
        }

        // ---------- 讀取實際套用值 ----------
        public static ViewRangeRec ReadViewRange(Document doc, View view)
        {
            var vp = view as ViewPlan;
            if (vp == null) return null;
            var rec = new ViewRangeRec();
            Level gen = null;
            try { gen = vp.GenLevel; } catch { }
            if (gen != null) { rec.GenLevelId = gen.Id.Value; rec.GenLevelName = gen.Name; rec.GenLevelElevFt = gen.Elevation; }
            PlanViewRange pvr;
            try { pvr = vp.GetViewRange(); } catch { return rec; }
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            for (int i = 0; i < 4; i++)
            {
                var p = new PlaneRec { Name = PlaneNames[i] };
                try
                {
                    ElementId lid = pvr.GetLevelId(Planes[i]);
                    p.OffsetFt = pvr.GetOffset(Planes[i]);
                    if (lid == null) { p.Mode = "unlimited"; }
                    else if (lid.Value == PlanViewRange.Unlimited.Value) { p.Mode = "unlimited"; }
                    else if (lid.Value == PlanViewRange.LevelAbove.Value || lid.Value == PlanViewRange.LevelBelow.Value)
                    {
                        bool above = lid.Value == PlanViewRange.LevelAbove.Value;
                        p.Mode = above ? "levelAbove" : "levelBelow";
                        if (gen != null)
                        {
                            Level nxt = above ? levels.FirstOrDefault(l => l.Elevation > gen.Elevation + 1e-6)
                                              : levels.LastOrDefault(l => l.Elevation < gen.Elevation - 1e-6);
                            if (nxt != null)
                            {
                                p.LevelId = nxt.Id.Value; p.LevelName = nxt.Name; p.LevelElevFt = nxt.Elevation;
                                p.HasAbs = true; p.AbsFt = nxt.Elevation + p.OffsetFt;
                            }
                        }
                    }
                    else
                    {
                        var lv = doc.GetElement(lid) as Level;
                        p.Mode = "level";
                        if (lv != null)
                        {
                            p.LevelId = lv.Id.Value; p.LevelName = lv.Name; p.LevelElevFt = lv.Elevation;
                            p.HasAbs = true; p.AbsFt = lv.Elevation + p.OffsetFt;
                        }
                    }
                }
                catch (Exception ex) { p.Mode = "error:" + ex.GetType().Name; }
                rec.Planes.Add(p);
            }
            return rec;
        }

        public static SectionBoxRec ReadSection(View view)
        {
            var vs = view as ViewSection;
            if (vs == null) return null;
            var rec = new SectionBoxRec();
            try
            {
                var cb = view.CropBox;
                var t = cb.Transform;
                rec.Origin = new Vec3(t.Origin.X, t.Origin.Y, t.Origin.Z);
                rec.Right = new Vec3(t.BasisX.X, t.BasisX.Y, t.BasisX.Z);
                rec.Up = new Vec3(t.BasisY.X, t.BasisY.Y, t.BasisY.Z);
                rec.ViewDir = new Vec3(t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z);
                rec.MinX = cb.Min.X; rec.MinY = cb.Min.Y; rec.MinZ = cb.Min.Z;
                rec.MaxX = cb.Max.X; rec.MaxY = cb.Max.Y; rec.MaxZ = cb.Max.Z;
            }
            catch { }
            try
            {
                var pf = view.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                if (pf != null) { rec.HasFarClip = true; rec.FarClipOffsetFt = pf.AsDouble(); }
                var pm = view.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING);
                // 整數值代表的意義（0／1／2 各是哪種）官方文件未列，未驗證，原值照記。
                rec.FarClipMode = pm != null ? "param=" + pm.AsInteger().ToString(CultureInfo.InvariantCulture) : "unknown";
            }
            catch { rec.FarClipMode = "unknown"; }
            return rec;
        }

        // ---------- 0.7.16：viewRangeOverride（直接暫改來源視圖，交易內呼叫；呼叫端的 TransactionGroup 負責 RollBack） ----------
        /// <summary>
        /// 把要求的平面改成「參照 GenLevel、偏移＝要求值」，其餘平面不動（SetViewRange 一次寫入；違反 Top ≥ Cut ≥ Bottom ≥ ViewDepth 時 Revit 會丟例外）。
        /// 呼叫前應已用 <see cref="ViewRangeOverrideMath.Validate"/> 檢查過，這裡不再重複。
        /// </summary>
        public static void ApplyViewRangeOffsets(ViewPlan vp, double?[] req)
        {
            var gen = vp.GenLevel;
            if (gen == null) throw new InvalidOperationException("此平面視圖沒有 GenLevel，無法用 viewRangeOverride（偏移相對 GenLevel）");
            var pvr = vp.GetViewRange();
            for (int i = 0; i < 4; i++)
            {
                if (!req[i].HasValue) continue;
                pvr.SetLevelId(Planes[i], gen.Id);
                pvr.SetOffset(Planes[i], req[i].Value);
            }
            vp.SetViewRange(pvr);
        }

        // ---------- 套用覆寫（在臨時複製視圖、交易內呼叫） ----------
        public static void Apply(Document doc, View v, ViewOverrideSpec spec, List<string> log)
        {
            if (spec.ViewRange != null) ApplyViewRange(doc, v, spec.ViewRange, log);
            if (spec.Section != null) throw new InvalidOperationException("section 覆寫由 CreateSectionTemp 處理（0.7.3），不經 Apply");
        }

        private static Level FindLevel(Document doc, JToken tok)
        {
            if (tok.Type == JTokenType.Integer)
                return doc.GetElement(new ElementId(tok.Value<long>())) as Level;
            string s = tok.Value<string>();
            long id;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
            {
                var byId = doc.GetElement(new ElementId(id)) as Level;
                if (byId != null) return byId;
            }
            return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .FirstOrDefault(l => string.Equals(l.Name, s, StringComparison.OrdinalIgnoreCase));
        }

        private static void ApplyViewRange(Document doc, View v, JObject spec, List<string> log)
        {
            var vp = v as ViewPlan;
            if (vp == null) throw new ArgumentException("viewRange 只適用平面視圖（ViewPlan），此視圖是 " + v.ViewType);
            var pvr = vp.GetViewRange();
            for (int i = 0; i < 4; i++)
            {
                JToken ps = null;
                foreach (var k in SpecKeys(i)) { JToken tmp; if (spec.TryGetValue(k, out tmp)) { ps = tmp; break; } }
                if (ps == null || ps.Type != JTokenType.Object) continue;
                var po = (JObject)ps;
                JToken lv;
                if (po.TryGetValue("level", out lv) && lv.Type != JTokenType.Null)
                {
                    string ls = lv.Type == JTokenType.String ? lv.Value<string>() : null;
                    if (ls != null && ls.Equals("unlimited", StringComparison.OrdinalIgnoreCase)) pvr.SetLevelId(Planes[i], PlanViewRange.Unlimited);
                    else if (ls != null && ls.Equals("above", StringComparison.OrdinalIgnoreCase)) pvr.SetLevelId(Planes[i], PlanViewRange.LevelAbove);
                    else if (ls != null && ls.Equals("below", StringComparison.OrdinalIgnoreCase)) pvr.SetLevelId(Planes[i], PlanViewRange.LevelBelow);
                    else
                    {
                        var level = FindLevel(doc, lv);
                        if (level == null) throw new ArgumentException("viewRange." + PlaneNames[i] + ".level 找不到樓層：" + lv);
                        pvr.SetLevelId(Planes[i], level.Id);
                        log.Add("viewRange." + PlaneNames[i] + ".level=" + level.Name + "(" + level.Id.Value + ")");
                    }
                }
                JToken off;
                if (po.TryGetValue("offsetMm", out off) && off.Type != JTokenType.Null)
                {
                    pvr.SetOffset(Planes[i], off.Value<double>() / MmPerFt);
                    log.Add("viewRange." + PlaneNames[i] + ".offsetMm=" + off.Value<double>().ToString(CultureInfo.InvariantCulture));
                }
            }
            vp.SetViewRange(pvr);  // 違反 Top≥Cut≥Bottom≥ViewDepth 時 Revit 會丟例外，由呼叫端回報
        }

        private static XYZ Vec(JToken t, double scale)
        {
            var a = (JArray)t;
            if (a.Count != 3) throw new ArgumentException("向量需 3 個數字");
            return new XYZ(a[0].Value<double>() * scale, a[1].Value<double>() * scale, a[2].Value<double>() * scale);
        }

        private static Vec3? VecOpt(JObject spec, string key, double scale)
        {
            JToken x;
            if (!spec.TryGetValue(key, out x) || x.Type != JTokenType.Array) return null;
            var a = (JArray)x;
            if (a.Count != 3) throw new ArgumentException("section." + key + " 需 3 個數字");
            return new Vec3(a[0].Value<double>() * scale, a[1].Value<double>() * scale, a[2].Value<double>() * scale);
        }

        private static double? NumOpt(JObject spec, string key, double scale)
        {
            JToken x;
            if (!spec.TryGetValue(key, out x) || x.Type == JTokenType.Null) return null;
            return x.Value<double>() * scale;
        }

        // ---------- 0.7.3：剖面覆寫 ----------
        // 0.7.2 以前：複製視圖後改 CropBox.Transform。官方文件：「the Transform of the input BoundingBoxXYZ is ignored. Only Max and Min members are used」
        // （View.CropBox 說明），實機（D2b 參數矩陣）也證實 originMm／viewDir 不生效。
        // 0.7.3：改用 ViewSection.CreateSection(doc, 類型, BoundingBoxXYZ) 建暫存剖面（Transform 與 Min/Max 都由我們給定），
        // 再把來源視圖的屬性（詳細程度、V/G 覆寫、樣板、相位、在視圖中隱藏的元件）複製過去；整個 TransactionGroup 匯出後 RollBack。

        /// <summary>在交易內呼叫：依 spec 建暫存剖面並複製來源視圖屬性。回傳暫存視圖（尚未 Regenerate）。</summary>
        public static ViewSection CreateSectionTemp(Document doc, View source, JObject spec, List<string> log, SectionOverrideRec rep)
        {
            var src = source as ViewSection;
            if (src == null) throw new ArgumentException("section 只適用剖面／立面視圖（ViewSection），此視圖是 " + source.ViewType);
            rep.Mode = "createSection";
            rep.RequestedJson = spec.ToString(Newtonsoft.Json.Formatting.None);
            rep.Source = ReadSection(src);
            var cb0 = src.CropBox;
            if (cb0 == null) throw new InvalidOperationException("來源剖面視圖沒有 CropBox，無法建立暫存剖面");
            var t0 = cb0.Transform;

            var plan = SectionMath.Plan(
                new Vec3(t0.Origin.X, t0.Origin.Y, t0.Origin.Z), new Vec3(t0.BasisX.X, t0.BasisX.Y, t0.BasisX.Z),
                new Vec3(t0.BasisY.X, t0.BasisY.Y, t0.BasisY.Z), new Vec3(t0.BasisZ.X, t0.BasisZ.Y, t0.BasisZ.Z),
                cb0.Min.X, cb0.Min.Y, cb0.Min.Z, cb0.Max.X, cb0.Max.Y, cb0.Max.Z,
                VecOpt(spec, "originMm", 1.0 / MmPerFt), VecOpt(spec, "viewDir", 1.0),
                NumOpt(spec, "widthMm", 1.0 / MmPerFt), NumOpt(spec, "heightMm", 1.0 / MmPerFt), NumOpt(spec, "farClipOffsetMm", 1.0 / MmPerFt));
            foreach (var n in plan.Notes) rep.Notes.Add(n);
            double? farReq = NumOpt(spec, "farClipOffsetMm", 1.0 / MmPerFt);
            if (farReq.HasValue) rep.FarClipDepthRequestedFt = farReq.Value;

            // 0.7.4：CreateSection 的 BasisZ 是「看向的方向」，與讀回的 CropBox（BasisZ＝朝向觀看者）差 180°（SectionMath.ToCreateSectionInput）
            var inp = SectionMath.ToCreateSectionInput(plan);
            var t1 = Transform.Identity;
            t1.Origin = new XYZ(inp.Origin.X, inp.Origin.Y, inp.Origin.Z);
            t1.BasisX = new XYZ(inp.BasisX.X, inp.BasisX.Y, inp.BasisX.Z);
            t1.BasisY = new XYZ(inp.BasisY.X, inp.BasisY.Y, inp.BasisY.Z);
            t1.BasisZ = new XYZ(inp.BasisZ.X, inp.BasisZ.Y, inp.BasisZ.Z);
            var box = new BoundingBoxXYZ { Transform = t1, Min = new XYZ(inp.MinX, inp.MinY, inp.MinZ), Max = new XYZ(inp.MaxX, inp.MaxY, inp.MaxZ) };
            for (int i = 0; i < 3; i++) { box.set_MinEnabled(i, true); box.set_MaxEnabled(i, true); }
            log.Add("section.plan origin(ft)=" + F(plan.Origin) + " viewDir=" + F(plan.ViewDir) + " minZ=" + plan.MinZ.ToString("0.####", CultureInfo.InvariantCulture)
                + " maxZ=" + plan.MaxZ.ToString("0.####", CultureInfo.InvariantCulture) + (plan.Reoriented ? " reoriented" : "")
                + " | createInput basisZ(look)=" + F(inp.BasisZ) + " z=[" + inp.MinZ.ToString("0.####", CultureInfo.InvariantCulture) + "," + inp.MaxZ.ToString("0.####", CultureInfo.InvariantCulture) + "]");

            // 類型：優先用來源視圖的類型；不是 Section 家族（立面、詳圖…）就改用第一個 Section 類型
            ElementId typeId = src.GetTypeId();
            var vft = doc.GetElement(typeId) as ViewFamilyType;
            if (vft == null || vft.ViewFamily != ViewFamily.Section)
            {
                vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                    .Where(x => x.ViewFamily == ViewFamily.Section).OrderBy(x => x.Name, StringComparer.Ordinal).FirstOrDefault();
                if (vft == null) throw new InvalidOperationException("專案裡沒有 Section 類型的 ViewFamilyType，無法建立暫存剖面");
                rep.TypeFallback = true;
                rep.Notes.Add("來源視圖類型不是 Section 家族（" + src.ViewType + "），暫存剖面改用類型「" + vft.Name + "」");
            }
            rep.ViewFamilyTypeUsed = vft.Name;

            var temp = ViewSection.CreateSection(doc, vft.Id, box);
            log.Add("section.CreateSection 成功 id=" + temp.Id.Value + " type=" + vft.Name);

            // 0.7.4 自我檢查：讀回的視向與近面位置必須吻合期望（SectionMath.ToCreateSectionInput 的 180° 約定來自 0.7.3 實機）；
            // 不吻合（例如其他 Revit 版本的約定不同）就刪掉重建一次，改用 0.7.3 的未轉換輸入，並記進 notes。
            try
            {
                if (!SectionMatchesPlan(temp, plan))
                {
                    var td = Transform.Identity;
                    td.Origin = new XYZ(plan.Origin.X, plan.Origin.Y, plan.Origin.Z);
                    td.BasisX = new XYZ(plan.Right.X, plan.Right.Y, plan.Right.Z);
                    td.BasisY = new XYZ(plan.Up.X, plan.Up.Y, plan.Up.Z);
                    td.BasisZ = new XYZ(plan.ViewDir.X, plan.ViewDir.Y, plan.ViewDir.Z);
                    var box2 = new BoundingBoxXYZ { Transform = td, Min = new XYZ(plan.MinX, plan.MinY, plan.MinZ), Max = new XYZ(plan.MaxX, plan.MaxY, plan.MaxZ) };
                    for (int i = 0; i < 3; i++) { box2.set_MinEnabled(i, true); box2.set_MaxEnabled(i, true); }
                    var temp2 = ViewSection.CreateSection(doc, vft.Id, box2);
                    if (SectionMatchesPlan(temp2, plan))
                    {
                        doc.Delete(temp.Id); temp = temp2;
                        rep.Notes.Add("CreateSection 以 180° 轉換輸入建出的剖面方向不符，改用未轉換輸入（0.7.3 約定）後吻合");
                        log.Add("section.CreateSection 改用未轉換輸入 id=" + temp.Id.Value);
                    }
                    else
                    {
                        doc.Delete(temp2.Id);
                        rep.Notes.Add("CreateSection 兩種輸入約定讀回的視向／近面都與預期不符，保留轉換輸入的結果（見 sectionOverride.applied）");
                    }
                }
            }
            catch (Exception ex) { rep.Notes.Add("CreateSection 自我檢查失敗：" + ex.GetType().Name + " " + ex.Message); }

            CopyViewProperties(doc, src, temp, log, rep);

            // 遠裁：CreateSection 後預設啟用遠裁；沿用來源模式（0＝No clip、1＝Clip with line、2＝Clip without line）。
            // 若要求了遠裁深度而來源是 No clip，改成 Clip with line（否則深度沒有意義）。
            try
            {
                var ps = src.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING);
                var pt = temp.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING);
                int mode = ps != null ? ps.AsInteger() : 1;
                JToken fm;
                if (spec.TryGetValue("farClipMode", out fm) && fm.Type != JTokenType.Null) mode = fm.Value<int>();
                else if (farReq.HasValue && mode == 0) { mode = 1; rep.Notes.Add("來源剖面為 No clip，要求了遠裁深度，暫存剖面改為 Clip with line"); }
                if (pt != null && !pt.IsReadOnly && pt.AsInteger() != mode) { pt.Set(mode); log.Add("section.farClipMode=" + mode); }
                else if (pt != null && pt.IsReadOnly && pt.AsInteger() != mode) rep.Notes.Add("暫存剖面的 Far Clipping 參數唯讀（可能由視圖樣板控制），未複製模式（暫存=" + pt.AsInteger() + "、預期=" + mode + "）");
            }
            catch (Exception ex) { rep.Notes.Add("複製 Far Clipping 模式失敗：" + ex.GetType().Name + " " + ex.Message); }
            return temp;
        }

        /// <summary>讀回暫存剖面的 CropBox，檢查視向與近面位置（沿視向）是否吻合期望（視向內積 ≥ 0.99999、近面差 ≤ 0.01 ft）。</summary>
        private static bool SectionMatchesPlan(ViewSection v, SectionPlan plan)
        {
            var cb = v.CropBox; var t = cb.Transform;
            var dir = new Vec3(t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z).Normalized();
            if (dir.Dot(plan.ViewDir.Normalized()) < 0.99999) return false;
            var nearA = new Vec3(t.Origin.X, t.Origin.Y, t.Origin.Z) + dir * cb.Max.Z;
            var nearE = plan.Origin + plan.ViewDir.Normalized() * plan.MaxZ;
            return Math.Abs((nearA - nearE).Dot(dir)) <= 0.01;
        }

        private static string F(Vec3 v)
        {
            return "[" + v.X.ToString("0.####", CultureInfo.InvariantCulture) + "," + v.Y.ToString("0.####", CultureInfo.InvariantCulture) + "," + v.Z.ToString("0.####", CultureInfo.InvariantCulture) + "]";
        }

        /// <summary>把來源視圖的顯示屬性複製到暫存剖面（各步驟獨立 try，失敗記進 rep.Notes，不中斷）。</summary>
        private static void CopyViewProperties(Document doc, View src, View dst, List<string> log, SectionOverrideRec rep)
        {
            // 1) 視圖樣板：先掛同一個樣板，再把「不受樣板控制」的參數（含 V/G 覆寫、詳細程度、可見性設定）整批套用
            try
            {
                ElementId tpl = src.ViewTemplateId;
                if (tpl != null && tpl.Value > 0 && dst.IsValidViewTemplate(tpl)) { dst.ViewTemplateId = tpl; log.Add("section.viewTemplate=" + tpl.Value); }
            }
            catch (Exception ex) { rep.Notes.Add("掛視圖樣板失敗：" + ex.GetType().Name + " " + ex.Message); }
            try { dst.ApplyViewTemplateParameters(src); rep.TemplateApplied = 1; }
            catch (Exception ex) { rep.Notes.Add("ApplyViewTemplateParameters 失敗：" + ex.GetType().Name + " " + ex.Message); }
            // 2) 明確再設一次（樣板控制時寫入會丟例外，忽略）
            try { dst.DetailLevel = src.DetailLevel; } catch { }
            try { dst.DisplayStyle = src.DisplayStyle; } catch { }
            try { if (dst.Scale != src.Scale) dst.Scale = src.Scale; } catch { }
            // 3) 相位與相位篩選器（相位決定哪些元件顯示；新建的剖面用預設相位）
            foreach (var bip in new[] { BuiltInParameter.VIEW_PHASE, BuiltInParameter.VIEW_PHASE_FILTER })
            {
                try
                {
                    var a = src.get_Parameter(bip); var b = dst.get_Parameter(bip);
                    if (a != null && b != null && !b.IsReadOnly && a.StorageType == StorageType.ElementId && b.AsElementId() != a.AsElementId()) { b.Set(a.AsElementId()); log.Add("section.copy " + bip); }
                }
                catch (Exception ex) { rep.Notes.Add("複製 " + bip + " 失敗：" + ex.GetType().Name); }
            }
            // 3.5) 0.7.4：逐類別核對可見性／圖形覆寫與過濾器，不一致就補上（ApplyViewTemplateParameters 對「非樣板」來源是否套用 V/G 覆寫未驗證）
            try { RepairVisibilityGraphics(doc, src, dst, log, rep); }
            catch (Exception ex) { rep.Notes.Add("核對可見性／覆寫失敗：" + ex.GetType().Name + " " + ex.Message); }
            // 4) 在視圖中隱藏的元件（Hide in View）：掃描文件、時間上限 30 秒
            try { CopyHiddenElements(doc, src, dst, log, rep); }
            catch (Exception ex) { rep.Notes.Add("複製隱藏元件失敗：" + ex.GetType().Name + " " + ex.Message); }
        }

        private static bool SameColor(Color a, Color b)
        {
            bool va = a != null && a.IsValid, vb = b != null && b.IsValid;
            if (va != vb) return false;
            return !va || (a.Red == b.Red && a.Green == b.Green && a.Blue == b.Blue);
        }

        private static bool SameOverrides(OverrideGraphicSettings a, OverrideGraphicSettings b)
        {
            return a.ProjectionLineWeight == b.ProjectionLineWeight && a.CutLineWeight == b.CutLineWeight
                && a.Halftone == b.Halftone && a.Transparency == b.Transparency
                && a.ProjectionLinePatternId == b.ProjectionLinePatternId && a.CutLinePatternId == b.CutLinePatternId
                && SameColor(a.ProjectionLineColor, b.ProjectionLineColor) && SameColor(a.CutLineColor, b.CutLineColor)
                && a.SurfaceForegroundPatternId == b.SurfaceForegroundPatternId && a.CutForegroundPatternId == b.CutForegroundPatternId
                && a.IsSurfaceForegroundPatternVisible == b.IsSurfaceForegroundPatternVisible && a.IsCutForegroundPatternVisible == b.IsCutForegroundPatternVisible
                && a.DetailLevel == b.DetailLevel;
        }

        private sealed class VgCounters { public int Compared, NotHideable, Unreadable, HiddenDiff, OverrideDiff, Repaired, Failed, Locked, FilterMissing, FilterDiff; }

        /// <summary>視圖樣板是否「控制」某個樣板參數（沒有樣板、讀不到都回 false）。</summary>
        private static bool TemplateControls(Document doc, View v, BuiltInParameter bip)
        {
            try
            {
                var tid = v.ViewTemplateId;
                if (tid == null || tid.Value <= 0) return false;
                var tpl = doc.GetElement(tid) as View;
                if (tpl == null) return false;
                return !tpl.GetNonControlledTemplateParameterIds().Contains(new ElementId(bip));
            }
            catch { return false; }
        }

        private static long TplId(View v) { try { var t = v.ViewTemplateId; return (t != null && t.Value > 0) ? t.Value : -1; } catch { return -1; } }

        /// <summary>
        /// 0.7.4：來源與暫存剖面逐類別（含子類別）比對 Hide／圖形覆寫、逐過濾器比對可見性與覆寫；不一致就把來源值寫進暫存視圖。結果記進 notes。
        /// 0.7.5：0.7.4 實機（sec074 五案）「categories=0」——來源視圖掛樣板時 <c>CanCategoryBeHidden</c> 對樣板控制的類別回 false（推測，未取得官方文件佐證），
        /// 0.7.4 把它當前置條件，結果一個類別都沒核對。0.7.5 不再用它當閘門：照樣讀來源與暫存的「有效值」比對（讀不到才計 unreadable）；
        /// 暫存視圖掛了同一樣板且樣板控制該區 V/G 時，類別設定由樣板決定、無法也不需要寫入，只比對、不寫（差異記 templateLocked）。
        /// </summary>
        private static void RepairVisibilityGraphics(Document doc, View src, View dst, List<string> log, SectionOverrideRec rep)
        {
            var n = new VgCounters();
            long sTpl = TplId(src), dTpl = TplId(dst);
            bool sameTpl = sTpl > 0 && sTpl == dTpl;
            bool lockModel = sameTpl && TemplateControls(doc, dst, BuiltInParameter.VIS_GRAPHICS_MODEL);
            bool lockAnno = sameTpl && TemplateControls(doc, dst, BuiltInParameter.VIS_GRAPHICS_ANNOTATION);
            bool lockFilters = sameTpl && TemplateControls(doc, dst, BuiltInParameter.VIS_GRAPHICS_FILTERS);
            log.Add("section.vgTemplate src=" + sTpl + " dst=" + dTpl + " sameTemplate=" + sameTpl + " controlsModel=" + lockModel + " controlsAnnotation=" + lockAnno + " controlsFilters=" + lockFilters);
            foreach (Category c in doc.Settings.Categories)
            {
                try
                {
                    if (c.CategoryType != CategoryType.Model && c.CategoryType != CategoryType.Annotation) continue;
                    bool locked = c.CategoryType == CategoryType.Model ? lockModel : lockAnno;
                    RepairCategory(src, dst, c, n, locked);
                    foreach (Category sc in c.SubCategories) RepairCategory(src, dst, sc, n, locked);
                }
                catch { }
            }
            int srcFilters = -1, dstFiltersBefore = -1, dstFiltersAfter = -1;
            try
            {
                var dstFilters = new HashSet<long>(dst.GetFilters().Select(x => x.Value));
                var srcIds = src.GetFilters();
                srcFilters = srcIds.Count; dstFiltersBefore = dstFilters.Count;
                foreach (var fid in srcIds)
                {
                    try
                    {
                        bool vs = src.GetFilterVisibility(fid);
                        var os = src.GetFilterOverrides(fid);
                        if (!dstFilters.Contains(fid.Value))
                        {
                            n.FilterMissing++;
                            dst.AddFilter(fid); dst.SetFilterVisibility(fid, vs); dst.SetFilterOverrides(fid, os); n.Repaired++;
                        }
                        else if (dst.GetFilterVisibility(fid) != vs || !SameOverrides(os, dst.GetFilterOverrides(fid)))
                        {
                            n.FilterDiff++;
                            if (lockFilters) n.Locked++;
                            else { dst.SetFilterVisibility(fid, vs); dst.SetFilterOverrides(fid, os); n.Repaired++; }
                        }
                    }
                    catch { n.Failed++; }
                }
                dstFiltersAfter = dst.GetFilters().Count;
            }
            catch { }
            log.Add("section.vgCheck categories=" + n.Compared + " notHideable=" + n.NotHideable + " unreadable=" + n.Unreadable + " hiddenDiff=" + n.HiddenDiff + " overrideDiff=" + n.OverrideDiff
                + " templateLocked=" + n.Locked + " filterMissing=" + n.FilterMissing + " filterDiff=" + n.FilterDiff + " repaired=" + n.Repaired + " failed=" + n.Failed);
            log.Add("section.vgFilters src=" + srcFilters + " dstBefore=" + dstFiltersBefore + " dstAfter=" + dstFiltersAfter
                + "（新建剖面沒有來源視圖自己的過濾器：過濾器是視圖設定，ApplyViewTemplateParameters 不會從非樣板視圖複製，缺的由 AddFilter 補上；dstAfter 應等於 src）");
            if (n.Compared == 0)
                rep.Notes.Add("V/G 核對：一個類別都沒有比對成功（unreadable=" + n.Unreadable + "、notHideable=" + n.NotHideable + "），請看 overrideLog 的 section.vgCheck／section.vgTemplate");
            if (n.HiddenDiff + n.OverrideDiff + n.FilterMissing + n.FilterDiff > 0)
                rep.Notes.Add("V/G 核對：類別 " + n.Compared + " 個，Hide 不一致 " + n.HiddenDiff + "、覆寫不一致 " + n.OverrideDiff + "、缺過濾器 " + n.FilterMissing + "、過濾器設定不一致 " + n.FilterDiff + "；已補 " + n.Repaired + "、由樣板鎖定未寫入 " + n.Locked + "、失敗 " + n.Failed);
        }

        private static void RepairCategory(View src, View dst, Category c, VgCounters n, bool locked)
        {
            bool canHide = false;
            try { canHide = src.CanCategoryBeHidden(c.Id); } catch { }
            if (!canHide) n.NotHideable++;   // 0.7.5：只計數，不再當閘門（見 RepairVisibilityGraphics 說明）
            try
            {
                bool hs = src.GetCategoryHidden(c.Id);
                bool hd = dst.GetCategoryHidden(c.Id);
                var os = src.GetCategoryOverrides(c.Id);
                var od = dst.GetCategoryOverrides(c.Id);
                n.Compared++;
                if (hs != hd)
                {
                    n.HiddenDiff++;
                    if (locked) n.Locked++;
                    else { try { dst.SetCategoryHidden(c.Id, hs); n.Repaired++; } catch { n.Failed++; } }
                }
                if (!SameOverrides(os, od))
                {
                    n.OverrideDiff++;
                    if (locked) n.Locked++;
                    else { try { dst.SetCategoryOverrides(c.Id, os); n.Repaired++; } catch { n.Failed++; } }
                }
            }
            catch { n.Unreadable++; }
        }

        private static void CopyHiddenElements(Document doc, View src, View dst, List<string> log, SectionOverrideRec rep)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var hiddenCat = new Dictionary<long, bool>();
            var ids = new List<ElementId>();
            int scanned = 0;
            foreach (var e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                if ((scanned & 1023) == 0 && sw.ElapsedMilliseconds > 30000) { rep.HiddenScanTimedOut = true; break; }
                scanned++;
                try
                {
                    var c = e.Category;
                    if (c == null) continue;
                    bool ch;
                    if (!hiddenCat.TryGetValue(c.Id.Value, out ch))
                    {
                        try { ch = src.GetCategoryHidden(c.Id); } catch { ch = false; }
                        hiddenCat[c.Id.Value] = ch;
                    }
                    if (ch) continue;                       // 類別整個隱藏：樣板／V-G 覆寫已處理
                    if (!e.CanBeHidden(src)) continue;
                    if (e.IsHidden(src)) ids.Add(e.Id);
                }
                catch { }
            }
            rep.HiddenElementsScanned = scanned;
            if (ids.Count == 0) { log.Add("section.hiddenElements=0（掃描 " + scanned + "）"); return; }
            int done = 0;
            try { dst.HideElements(ids); done = ids.Count; }
            catch
            {
                for (int i = 0; i < ids.Count; i += 200)
                {
                    var chunk = ids.Skip(i).Take(200).ToList();
                    try { dst.HideElements(chunk); done += chunk.Count; }
                    catch { foreach (var id in chunk) { try { dst.HideElements(new List<ElementId> { id }); done++; } catch { } } }
                }
            }
            rep.HiddenElementsCopied = done;
            log.Add("section.hiddenElements=" + done + "/" + ids.Count + "（掃描 " + scanned + "）");
        }

        /// <summary>Regenerate 之後呼叫：讀回暫存剖面的實際剖面框，與要求值、來源值比對，結果寫進 rep。</summary>
        public static void FinishSectionReport(SectionOverrideRec rep, View temp, JObject spec)
        {
            rep.Applied = ReadSection(temp);
            var a = rep.Applied; var s = rep.Source;
            if (a == null || s == null) { rep.Notes.Add("無法讀回暫存剖面框"); return; }
            Vec3? reqOrigin = VecOpt(spec, "originMm", 1.0 / MmPerFt), reqDir = VecOpt(spec, "viewDir", 1.0);
            Vec3 expOrigin = reqOrigin ?? s.Origin;
            Vec3 expDir = (reqDir ?? s.ViewDir).Normalized();
            // 近面中心（局部 z＝MaxZ 的點）相對來源近面中心，沿來源 viewDir 的位移：不受 Revit 重新選擇原點位置的影響
            var nearA = a.Origin + a.ViewDir * a.MaxZ; var nearS = s.Origin + s.ViewDir * s.MaxZ;
            rep.ShiftAlongSourceViewDirFt = (nearA - nearS).Dot(s.ViewDir.Normalized());
            rep.ViewDirDot = a.ViewDir.Normalized().Dot(expDir);
            // 預期近面位置：expOrigin + expDir*MaxZ(來源)；與實際近面中心的平面外距離（沿預期視向）
            var expNear = expOrigin + expDir * s.MaxZ;
            double planeDeltaFt = Math.Abs((nearA - expNear).Dot(expDir));
            rep.OriginRequestedDeltaMm = planeDeltaFt * MmPerFt;
            rep.FarClipDepthFt = a.MaxZ - a.MinZ;
            rep.OriginMatches = rep.OriginRequestedDeltaMm <= 0.5;
            rep.ViewDirMatches = rep.ViewDirDot >= 0.99999;
            rep.FarClipMatches = double.IsNaN(rep.FarClipDepthRequestedFt) || Math.Abs((-a.MinZ) - rep.FarClipDepthRequestedFt) * MmPerFt <= 0.5;
            rep.Notes.Add("originDeltaMm＝實際近面與預期近面沿視向的距離（英呎換算公釐）；shiftAlongSourceViewDirFt＝實際近面相對來源近面沿來源 viewDir 的位移");
        }
    }
}
