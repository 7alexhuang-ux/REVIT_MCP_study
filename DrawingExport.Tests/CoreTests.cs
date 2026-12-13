using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    [TestFixture]
    public class LinePatternMathTests
    {
        private static PatternSegment D(double l) { return new PatternSegment(SegType.Dash, l); }
        private static PatternSegment S(double l) { return new PatternSegment(SegType.Space, l); }
        private static PatternSegment Dot() { return new PatternSegment(SegType.Dot, 0); }

        [Test]
        public void Empty_IsSolid()
        {
            Assert.AreEqual(0, LinePatternMath.ToDashArray(null).Length);
            Assert.AreEqual(0, LinePatternMath.ToDashArray(new List<PatternSegment>()).Length);
        }

        [Test]
        public void SingleDash_NoSpace_IsSolid()
        {
            Assert.AreEqual(0, LinePatternMath.ToDashArray(new[] { D(0.01) }).Length);
        }

        [Test]
        public void DashSpace_Basic()
        {
            var a = LinePatternMath.ToDashArray(new[] { D(0.02), S(0.01) });
            CollectionAssert.AreEqual(new[] { 0.02, 0.01 }, a);
            Assert.AreEqual(0.03, LinePatternMath.PeriodLength(a), 1e-12);
        }

        [Test]
        public void ConsecutiveDashes_Merge()
        {
            var a = LinePatternMath.ToDashArray(new[] { D(0.01), D(0.02), S(0.01) });
            CollectionAssert.AreEqual(new[] { 0.03, 0.01 }, a);
        }

        [Test]
        public void DashDotPattern_ZeroLengthDot()
        {
            // 點劃線：Dash S Dot S
            var a = LinePatternMath.ToDashArray(new[] { D(0.03), S(0.01), Dot(), S(0.01) });
            CollectionAssert.AreEqual(new[] { 0.03, 0.01, 0.0, 0.01 }, a);
        }

        [Test]
        public void DashThenDot_InsertsZeroSpace()
        {
            var a = LinePatternMath.ToDashArray(new[] { D(0.03), Dot(), S(0.02) });
            CollectionAssert.AreEqual(new[] { 0.03, 0.0, 0.0, 0.02 }, a);
        }

        [Test]
        public void StartsWithSpace_PrependsZeroDash()
        {
            var a = LinePatternMath.ToDashArray(new[] { S(0.01), D(0.02) });
            CollectionAssert.AreEqual(new[] { 0.0, 0.01, 0.02, 0.0 }, a);
        }

        [Test]
        public void AllSpace_IsInvisibleDashArray()
        {
            // 全空白＝看不見的線：保留 [0, 空白長]，不會被誤當實線
            CollectionAssert.AreEqual(new[] { 0.0, 0.01 }, LinePatternMath.ToDashArray(new[] { S(0.01) }));
        }

        [Test]
        public void IsOnAt_FollowsPattern()
        {
            var a = new[] { 2.0, 1.0 };
            Assert.IsTrue(LinePatternMath.IsOnAt(a, 0.5));
            Assert.IsTrue(LinePatternMath.IsOnAt(a, 1.99));
            Assert.IsFalse(LinePatternMath.IsOnAt(a, 2.5));
            Assert.IsTrue(LinePatternMath.IsOnAt(a, 3.1));
            Assert.IsFalse(LinePatternMath.IsOnAt(a, -0.5)); // -0.5 mod 3 = 2.5 → 落在空白
            Assert.IsTrue(LinePatternMath.IsOnAt(new double[0], 123.4)); // 實線恆為真
        }

        [Test]
        public void Scale_Multiplies()
        {
            CollectionAssert.AreEqual(new[] { 4.0, 2.0 }, LinePatternMath.Scale(new[] { 2.0, 1.0 }, 2.0));
        }
    }

    [TestFixture]
    public class GeoMathTests
    {
        [Test]
        public void ViewFrame_ProjectsAxes()
        {
            var f = new ViewFrame(new Vec3(10, 20, 30), new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1));
            double u, v, w;
            f.Project(new Vec3(13, 25, 31), out u, out v, out w);
            Assert.AreEqual(3, u, 1e-9); Assert.AreEqual(5, v, 1e-9); Assert.AreEqual(1, w, 1e-9);
        }

        [Test]
        public void ViewFrame_RotatedSection()
        {
            // 剖面視圖：Right=+Y、Up=+Z、ViewDir=+X（朝觀看者）
            var f = new ViewFrame(new Vec3(0, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1), new Vec3(1, 0, 0));
            double u, v, w;
            f.Project(new Vec3(7, 2, 3), out u, out v, out w);
            Assert.AreEqual(2, u, 1e-9); Assert.AreEqual(3, v, 1e-9); Assert.AreEqual(7, w, 1e-9);
        }

        [Test]
        public void Arc_EndpointsAndRadius()
        {
            var pts = CurveTessellator.SubdivideArc(new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 0, 1), 5.0, 0, Math.PI, 0.01);
            Assert.GreaterOrEqual(pts.Count, 3);
            Assert.AreEqual(5, pts.First().X, 1e-9);
            Assert.AreEqual(-5, pts.Last().X, 1e-9);
            foreach (var p in pts) Assert.AreEqual(5.0, Math.Sqrt(p.X * p.X + p.Y * p.Y), 1e-9);
            Assert.Greater(pts[pts.Count / 2].Y, 0); // 逆時針（法向 +Z）→ 上半圓
        }

        [Test]
        public void Arc_ChordDeviationWithinTolerance()
        {
            double r = 10, tol = 0.005;
            var pts = CurveTessellator.SubdivideArc(new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 0, 1), r, 0, 2 * Math.PI, tol);
            for (int i = 1; i < pts.Count; i++)
            {
                var m = (pts[i] + pts[i - 1]) * 0.5;
                double sag = r - Math.Sqrt(m.X * m.X + m.Y * m.Y);
                Assert.LessOrEqual(sag, tol * 1.01, "segment " + i);
            }
        }

        [Test]
        public void Arc_FinerToleranceMoreSegments()
        {
            var a = CurveTessellator.SubdivideArc(new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 0, 1), 5, 0, Math.PI, 0.1);
            var b = CurveTessellator.SubdivideArc(new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 0, 1), 5, 0, Math.PI, 0.001);
            Assert.Greater(b.Count, a.Count);
        }

        [Test]
        public void Arc_ZeroSweep_TwoPoints()
        {
            var a = CurveTessellator.SubdivideArc(new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 0, 1), 5, 1.0, 1.0, 0.01);
            Assert.AreEqual(2, a.Count);
        }

        [Test]
        public void Simplify_KeepsEndsAndCorner()
        {
            // 共線點被刪、轉角保留
            var uv = new double[] { 0, 0, 1, 0, 2, 0, 2, 2 };
            var keep = CurveTessellator.SimplifyIndices(uv, 0.01);
            CollectionAssert.AreEqual(new[] { 0, 2, 3 }, keep);
        }
    }

    [TestFixture]
    public class JsonAndClassifierTests
    {
        private static DrawingData Sample()
        {
            var d = new DrawingData
            {
                View = new ViewInfo { Id = 123, UniqueId = "abc", Name = "L1", ViewType = "FloorPlan", Scale = 96, Origin = new Vec3(0, 0, 4), Right = new Vec3(1, 0, 0), Up = new Vec3(0, 1, 0), ViewDir = new Vec3(0, 0, 1), CropUv = new[] { -10.0, -5.0, 10.0, 5.0 } },
                RevitVersion = "2024", ExportedAtUtc = "2026-12-08T00:00:00Z",
            };
            d.Elements.Add(new ElementRec { Index = 0, Id = 100, Uid = "u-wall", Cat = "Walls", Bic = "OST_Walls", Family = "Basic Wall", Type = "Generic - 200mm", CatCutPen = 5, CatProjPen = 1 });
            d.Elements.Add(new ElementRec { Index = 1, Id = 200, Uid = "u-dim", Cat = "Dimensions", IsAnnotation = true });
            d.Lines.Add(new LineRec { Elem = 0, Pts = new[] { 0.0, 0, 5, 0 }, Width = 0.0016, Color = "#000000", Src = "seg" });
            d.Lines.Add(new LineRec { Elem = 0, Pts = new[] { 0.0, 1, 5, 1 }, Width = 0.0004, Src = "seg" });
            d.Lines.Add(new LineRec { Elem = 1, Pts = new[] { 0.0, 2, 5, 2 }, Width = 0.0004, PatternId = 77, Src = "poly" });
            d.Lines.Add(new LineRec { Elem = -1, Pts = new[] { 0.0, 3, 5, 3 }, Src = "seg" });
            d.Texts.Add(new TextRec { Elem = 1, Text = "3200", U = 1, V = 2, DirU = 1, UpV = 1, Height = 0.01, FontHeight = 0.008, Font = "Arial", HAlign = "Center", VAlign = "Bottom" });
            d.Patterns[77] = new PatternRec { Id = 77, Name = "Dash", Dash = new[] { 0.01, 0.005 } };
            d.Fills.Add(new FillRec { Elem = 0, Pts = new[] { 0.0, 0, 1, 0, 1, 1 }, Color = "#808080" });
            return d;
        }

        [Test]
        public void Classifier_AnnotationWidthRankAndUnknown()
        {
            var d = Sample();
            LineClassifier.Run(d);
            Assert.AreEqual("cut", d.Lines[0].Cls);
            Assert.AreEqual("projection", d.Lines[1].Cls);
            Assert.AreEqual("annotation", d.Lines[2].Cls);
            Assert.AreEqual("unknown", d.Lines[3].Cls);
            Assert.AreEqual(1, d.Stats.LinesByClass["cut"]);
            Assert.AreEqual(2, d.Stats.LinesByClass["annotation"]); // 1 條註記線 + 1 段文字
        }

        [Test]
        public void Classifier_SingleWidthCategory_StaysUnknown()
        {
            var d = Sample();
            d.Lines.RemoveAt(1);
            LineClassifier.Run(d);
            Assert.AreEqual("unknown", d.Lines[0].Cls);
            Assert.AreEqual("singleWidth", d.Lines[0].ClsBasis);
        }

        [Test]
        public void Classifier_ProjectionHeavierOrEqual_StaysUnknown()
        {
            var d = Sample();
            d.Elements[0].CatCutPen = 1; d.Elements[0].CatProjPen = 3;
            LineClassifier.Run(d);
            Assert.AreEqual("unknown", d.Lines[0].Cls);
            Assert.AreEqual("cutNotHeavier", d.Lines[0].ClsBasis);
        }

        [Test]
        public void Json_RoundTrip_HasSchemaAndCounts()
        {
            var d = Sample();
            LineClassifier.Run(d);
            d.Stats.Polylines = d.Lines.Count;
            var j = JObject.Parse(DrawingJsonWriter.ToJson(d));
            Assert.AreEqual("revit-drawing2d", (string)j["schema"]);
            Assert.AreEqual(SchemaInfo.Version, (int)j["version"]);
            Assert.AreEqual("feet", (string)j["units"]);
            Assert.AreEqual(2, ((JArray)j["elements"]).Count);
            Assert.AreEqual(4, ((JArray)j["lines"]).Count);
            Assert.AreEqual(1, ((JArray)j["texts"]).Count);
            Assert.AreEqual(1, ((JArray)j["fills"]).Count);
            Assert.AreEqual("u-wall", (string)j["elements"][0]["uid"]);
            Assert.AreEqual("cut", (string)j["lines"][0]["cls"]);
            Assert.AreEqual(4, ((JArray)j["lines"][0]["p"]).Count);
            Assert.AreEqual(77, (long)j["lines"][2]["pat"]);
            Assert.AreEqual(2, ((JArray)j["linePatterns"]["77"]["dash"]).Count);
            Assert.AreEqual("3200", (string)j["texts"][0]["s"]);
            Assert.AreEqual(96, (int)j["view"]["scale"]);
            Assert.AreEqual(4, ((JArray)j["view"]["cropUv"]).Count);
        }

        [Test]
        public void Json_UsesInvariantCulture_AndRounds()
        {
            var d = Sample();
            d.Lines[0].Pts = new[] { 0.123456789, 1.0 / 3, 2, 3 };
            var s = DrawingJsonWriter.ToJson(d);
            StringAssert.Contains("0.12346", s);
            StringAssert.Contains("0.33333", s);
            StringAssert.DoesNotContain("0,12346", s);
        }

        [Test]
        public void Json_NaN_BecomesZero_NotInvalidJson()
        {
            var d = Sample();
            d.Lines[0].Pts = new[] { double.NaN, 1, 2, 3 };
            Assert.DoesNotThrow(() => JObject.Parse(DrawingJsonWriter.ToJson(d)));
        }
    }

    public class StyleFieldTests
    {
        private static DrawingData Base()
        {
            var d = new DrawingData
            {
                View = new ViewInfo { Id = 1, UniqueId = "u", Name = "L1", ViewType = "FloorPlan", Scale = 100, Origin = new Vec3(0, 0, 0), Right = new Vec3(1, 0, 0), Up = new Vec3(0, 1, 0), ViewDir = new Vec3(0, 0, 1) },
                RevitVersion = "2024", ExportedAtUtc = "x",
            };
            d.Elements.Add(new ElementRec { Index = 0, Id = 10, Uid = "wall", Cat = "Walls", CatCutPen = 5, CatProjPen = 1, Halftone = true });
            d.Elements.Add(new ElementRec { Index = 1, Id = 11, Uid = "dim", Cat = "Dimensions", IsAnnotation = true, CatProjPen = 2 });
            d.Elements.Add(new ElementRec { Index = 2, Id = 12, Uid = "door", Cat = "Doors", CatCutPen = 3, CatProjPen = 3 });
            d.Lines.Add(new LineRec { Elem = 0, Pts = new[] { 0.0, 0, 5, 0 }, Width = 0.0016, Src = "seg" });
            d.Lines.Add(new LineRec { Elem = 0, Pts = new[] { 0.0, 1, 5, 1 }, Width = 0.0004, Src = "seg" });
            d.Lines.Add(new LineRec { Elem = 1, Pts = new[] { 0.0, 2, 5, 2 }, Width = 0.0004, Src = "seg" });
            d.Lines.Add(new LineRec { Elem = 2, Pts = new[] { 0.0, 3, 5, 3 }, Width = 0.0004, Src = "seg" });
            return d;
        }

        [Test]
        public void PaperMm_Converts()
        {
            Assert.AreEqual(0.4877, PaperMm.ToMm(0.0016), 1e-3);
            Assert.AreEqual(304.8, PaperMm.ToMm(1.0), 1e-9);
        }

        [Test]
        public void Pen_FollowsClass_AndEqualPensKnown()
        {
            var d = Base();
            LineClassifier.Run(d);
            Assert.AreEqual(5, d.Lines[0].Pen);   // cut → CatCutPen
            Assert.AreEqual(1, d.Lines[1].Pen);   // projection → CatProjPen
            Assert.AreEqual(2, d.Lines[2].Pen);   // annotation → CatProjPen
            Assert.AreEqual(3, d.Lines[3].Pen);   // 切與投影筆號相同，unknown 也可確定
        }

        [Test]
        public void FillResolver_Priority()
        {
            var e = new ElementRec();
            Assert.IsNull(FillResolver.Resolve(e));
            e.Materials.Add(new MaterialFillRec { Id = 1, Name = "Concrete", Cut = new FillStyleRec { FgPattern = 11, FgColor = "#111111", Source = "materialCut" } });
            Assert.AreEqual(11, FillResolver.Resolve(e).FgPattern);
            e.CatFillOverride = new FillStyleRec { FgPattern = 22, Source = "categoryOverride" };
            Assert.AreEqual(22, FillResolver.Resolve(e).FgPattern);
            e.Fill = new FillStyleRec { FgPattern = 33, Source = "filledRegionType" };
            Assert.AreEqual(33, FillResolver.Resolve(e).FgPattern);
            e.FillOverride = new FillStyleRec { FgPattern = 44, Source = "elementOverride" };
            Assert.AreEqual(44, FillResolver.Resolve(e).FgPattern);
        }

        [Test]
        public void FillResolver_Apply_SetsFillFields()
        {
            var d = Base();
            d.Elements[0].Materials.Add(new MaterialFillRec { Id = 1, Name = "Concrete", Cut = new FillStyleRec { FgPattern = 7, FgColor = "#222222", BgPattern = 8, BgColor = "#eeeeee", Source = "materialCut" } });
            d.Fills.Add(new FillRec { Elem = 0, Pts = new[] { 0.0, 0, 1, 0, 1, 1 } });
            d.Fills.Add(new FillRec { Elem = 1, Pts = new[] { 0.0, 0, 1, 0, 1, 1 } });
            FillResolver.Apply(d);
            Assert.AreEqual(7, d.Fills[0].FgPattern);
            Assert.AreEqual("#eeeeee", d.Fills[0].BgColor);
            Assert.AreEqual("materialCut", d.Fills[0].StyleSource);
            Assert.AreEqual(-1, d.Fills[1].FgPattern);
            Assert.AreEqual("none", d.Fills[1].StyleSource);
        }

        [Test]
        public void Json_Writes_StyleFields()
        {
            var d = Base();
            d.Lines[0].Color = "#ff0000"; d.Lines[0].PatternId = 77;
            d.Patterns[77] = new PatternRec { Id = 77, Name = "Dash", Dash = new[] { 0.01, 0.005 } };
            d.Elements[0].Fill = new FillStyleRec { FgPattern = 5, FgColor = "#123456", Source = "filledRegionType" };
            d.Elements[0].Materials.Add(new MaterialFillRec { Id = 3, Name = "Brick", Cut = new FillStyleRec { FgPattern = 5, FgColor = "#654321", Source = "materialCut" } });
            d.FillPatterns["5"] = new FillPatternRec { Id = 5, Name = "Diagonal crosshatch", Target = "Drafting", Grids = { new FillGridRec { AngleDeg = 45, OriginU = 0, OriginV = 0, Shift = 0, Offset = 0.01, Segments = new[] { 0.0 } } } };
            d.Fills.Add(new FillRec { Elem = 0, Pts = new[] { 0.0, 0, 1, 0, 1, 1 } });
            LineClassifier.Run(d); FillResolver.Apply(d);
            var j = JObject.Parse(DrawingJsonWriter.ToJson(d));
            Assert.AreEqual(0.4877, (double)j["lines"][0]["wmm"], 1e-3);
            Assert.AreEqual(5, (int)j["lines"][0]["pen"]);
            Assert.AreEqual(true, (bool)j["lines"][0]["ht"]);
            Assert.AreEqual(3.048, (double)j["linePatterns"]["77"]["dashMm"][0], 1e-3);
            Assert.AreEqual(true, (bool)j["elements"][0]["halftone"]);
            Assert.AreEqual(5, (int)j["elements"][0]["fill"]["fgPattern"]);
            Assert.AreEqual("Brick", (string)j["elements"][0]["materials"][0]["name"]);
            Assert.AreEqual("Diagonal crosshatch", (string)j["fillPatterns"]["5"]["name"]);
            Assert.AreEqual(45.0, (double)j["fillPatterns"]["5"]["grids"][0]["angleDeg"], 1e-6);
            Assert.AreEqual("#123456", (string)j["fills"][0]["fgColor"]);
            Assert.AreEqual("filledRegionType", (string)j["fills"][0]["styleSource"]);
        }

        [Test]
        public void Json_Writes_ViewRangeAndSectionBox()
        {
            var d = Base();
            var vr = new ViewRangeRec { GenLevelId = 5, GenLevelName = "L1", GenLevelElevFt = 0 };
            vr.Planes.Add(new PlaneRec { Name = "cut", Mode = "level", LevelId = 5, LevelName = "L1", LevelElevFt = 0, OffsetFt = 4, HasAbs = true, AbsFt = 4 });
            vr.Planes.Add(new PlaneRec { Name = "top", Mode = "unlimited" });
            d.View.ViewRange = vr; d.View.UsedTempView = true; d.View.SourceViewId = 99;
            d.View.OverrideLog.Add("viewRange.cut.offsetMm=1219.2");
            d.View.Section = new SectionBoxRec { Origin = new Vec3(0, 0, 0), Right = new Vec3(1, 0, 0), Up = new Vec3(0, 0, 1), ViewDir = new Vec3(0, -1, 0), MinX = -5, MaxX = 5, FarClipMode = "param=1", HasFarClip = true, FarClipOffsetFt = 10 };
            var j = JObject.Parse(DrawingJsonWriter.ToJson(d));
            Assert.AreEqual(4.0, (double)j["view"]["viewRange"]["cut"]["absFt"], 1e-6);
            Assert.AreEqual(1219.2, (double)j["view"]["viewRange"]["cut"]["absMm"], 0.1);
            Assert.AreEqual("unlimited", (string)j["view"]["viewRange"]["top"]["mode"]);
            Assert.AreEqual(true, (bool)j["view"]["usedTempView"]);
            Assert.AreEqual(99, (long)j["view"]["sourceViewId"]);
            Assert.AreEqual("param=1", (string)j["view"]["sectionBox"]["farClipMode"]);
            Assert.AreEqual(10.0, (double)j["view"]["sectionBox"]["farClipOffsetFt"], 1e-6);
        }
    }
}
