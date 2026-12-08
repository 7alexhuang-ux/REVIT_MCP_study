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
        public bool Any { get { return ViewRange != null || Section != null; } }

        public static ViewOverrideSpec FromParams(JObject p)
        {
            var s = new ViewOverrideSpec();
            JToken t;
            if (p.TryGetValue("viewRange", out t) && t.Type == JTokenType.Object) s.ViewRange = (JObject)t;
            if (p.TryGetValue("section", out t) && t.Type == JTokenType.Object) s.Section = (JObject)t;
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

        // ---------- 套用覆寫（在臨時複製視圖、交易內呼叫） ----------
        public static void Apply(Document doc, View v, ViewOverrideSpec spec, List<string> log)
        {
            if (spec.ViewRange != null) ApplyViewRange(doc, v, spec.ViewRange, log);
            if (spec.Section != null) ApplySection(v, spec.Section, log);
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

        private static void ApplySection(View v, JObject spec, List<string> log)
        {
            if (!(v is ViewSection)) throw new ArgumentException("section 只適用剖面／立面視圖（ViewSection），此視圖是 " + v.ViewType);
            var cb = v.CropBox;
            var t = cb.Transform;
            JToken x;
            if (spec.TryGetValue("originMm", out x) && x.Type == JTokenType.Array)
            {
                t.Origin = Vec(x, 1.0 / MmPerFt);
                log.Add("section.originMm");
            }
            if (spec.TryGetValue("viewDir", out x) && x.Type == JTokenType.Array)
            {
                var dir = Vec(x, 1.0);
                if (dir.GetLength() < 1e-9) throw new ArgumentException("section.viewDir 長度為 0");
                dir = dir.Normalize();
                var up = t.BasisY;
                // 右手座標：right × up = viewDir；水平剖面時 up 維持原值
                var right = up.CrossProduct(dir);
                if (right.GetLength() < 1e-9) throw new ArgumentException("section.viewDir 不可與向上方向平行");
                right = right.Normalize();
                up = dir.CrossProduct(right).Normalize();
                t.BasisX = right; t.BasisY = up; t.BasisZ = dir;
                log.Add("section.viewDir");
            }
            cb.Transform = t;
            var min = cb.Min; var max = cb.Max;
            if (spec.TryGetValue("widthMm", out x) && x.Type != JTokenType.Null)
            {
                double w = x.Value<double>() / MmPerFt, c = (min.X + max.X) / 2;
                min = new XYZ(c - w / 2, min.Y, min.Z); max = new XYZ(c + w / 2, max.Y, max.Z);
                log.Add("section.widthMm");
            }
            if (spec.TryGetValue("heightMm", out x) && x.Type != JTokenType.Null)
            {
                double h = x.Value<double>() / MmPerFt, c = (min.Y + max.Y) / 2;
                min = new XYZ(min.X, c - h / 2, min.Z); max = new XYZ(max.X, c + h / 2, max.Z);
                log.Add("section.heightMm");
            }
            cb.Min = min; cb.Max = max;
            v.CropBoxActive = true;
            v.CropBox = cb;
            if (spec.TryGetValue("farClipOffsetMm", out x) && x.Type != JTokenType.Null)
            {
                var pf = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                if (pf == null || pf.IsReadOnly) throw new InvalidOperationException("此視圖的 Far Clip Offset 參數不可寫");
                pf.Set(x.Value<double>() / MmPerFt);
                log.Add("section.farClipOffsetMm");
            }
            if (spec.TryGetValue("farClipMode", out x) && x.Type != JTokenType.Null)
            {
                var pm = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING);
                if (pm == null || pm.IsReadOnly) throw new InvalidOperationException("此視圖的 Far Clipping 參數不可寫");
                pm.Set(x.Value<int>());   // 整數意義未驗證，原值寫入；先用 export 回傳的 sectionBox.farClipMode 對照
                log.Add("section.farClipMode=" + x.Value<int>());
            }
        }
    }
}
