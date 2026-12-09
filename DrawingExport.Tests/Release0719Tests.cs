using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.19：切面圖樣解析改成「依優先序取第一個明示來源」（0.7.18 審查小修）、視圖種類、模型原點在視圖 uv 的落點（剖面類視圖）。
    /// 純函式；Revit API 層（剖面視圖實際匯出的 cls＝cut 元件）要部署後跑 run_cut_patterns.ps1（見 verify_0.7.19.md）。
    /// </summary>
    [TestFixture]
    public class Release0719Tests
    {
        private static CutSlot Mat(long pat, string color = "#808080") { return new CutSlot { Pattern = pat, Color = color, Source = "materialCut" }; }

        [Test]
        public void ResolveSlot_HigherExplicitVisiblePattern_BeatsLowerHidden()
        {
            // 元件明示指定圖樣 3（Visible＝true）、類別把切面圖樣設不可見：最高優先序是元件 → 顯示圖樣 3，不能標 hidden
            var el = new CutSlot { Pattern = 3, Visible = true, Source = "elementOverride" };
            var cat = new CutSlot { Pattern = -1, Visible = false, Source = "categoryOverride" };
            var r = CutPatternMath.ResolveSlot(el, null, cat, Mat(5));
            Assert.IsFalse(r.Hidden);
            Assert.AreEqual(3, r.Pattern);
            Assert.AreEqual("elementOverride", r.Source);
            Assert.IsNull(r.Visible);
        }

        [Test]
        public void ResolveSlot_FirstFilterPattern_BeatsLaterFilterHidden()
        {
            var f1 = new CutSlot { Pattern = 7, Source = "filterOverride:a" };
            var f2 = new CutSlot { Pattern = -1, Visible = false, Source = "filterOverride:b" };
            var r = CutPatternMath.ResolveSlot(null, new List<CutSlot> { f1, f2 }, null, Mat(5));
            Assert.IsFalse(r.Hidden);
            Assert.AreEqual(7, r.Pattern);
        }

        [Test]
        public void ResolveSlot_FirstFilterHidden_BeatsLaterFilterPattern()
        {
            var f1 = new CutSlot { Pattern = -1, Visible = false, Source = "filterOverride:a" };
            var f2 = new CutSlot { Pattern = 7, Source = "filterOverride:b" };
            var r = CutPatternMath.ResolveSlot(null, new List<CutSlot> { f1, f2 }, null, Mat(5));
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(7, r.Pattern, "圖樣 id 往更低優先序找，僅供參考");
            Assert.AreEqual("filterOverride:a", r.Source, "0.7.20：hidden 時 Source＝關掉圖樣的覆寫");
            Assert.AreEqual("filterOverride:b", r.PatternSource);
        }

        [Test]
        public void ResolveSlot_OnlyCategoryHidden_IsHidden_WithMaterialPattern()
        {
            var cat = new CutSlot { Pattern = -1, Visible = false, Source = "categoryOverride" };
            var r = CutPatternMath.ResolveSlot(null, null, cat, Mat(5));
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(5, r.Pattern);
            Assert.AreEqual("categoryOverride", r.Source, "0.7.20：hidden 時 Source＝關掉圖樣的覆寫");
            Assert.AreEqual("materialCut", r.PatternSource);
        }

        [Test]
        public void ResolveSlot_ColorOnlyHigherOverride_DoesNotHideOrSteal_PatternFromLowerHiddenStillApplies()
        {
            // 元件只改色（沒說話於圖樣／可見性）、類別設不可見：最高明示來源是類別 → hidden；顏色仍用元件的
            var el = new CutSlot { Pattern = -1, Color = "#ff0000", Source = "elementOverride" };
            var cat = new CutSlot { Pattern = -1, Visible = false, Source = "categoryOverride" };
            var r = CutPatternMath.ResolveSlot(el, null, cat, Mat(5));
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual("#ff0000", r.Color);
            Assert.AreEqual("elementOverride", r.ColorSource);
        }

        [Test]
        public void ResolveSlot_HiddenWithOwnPattern_IsHiddenWithThatPattern()
        {
            // 同一個來源既指定圖樣又設不可見：hidden，圖樣 id 取它自己的
            var el = new CutSlot { Pattern = 3, Visible = false, Source = "elementOverride" };
            var r = CutPatternMath.ResolveSlot(el, null, null, Mat(5));
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(3, r.Pattern);
            Assert.AreEqual("elementOverride", r.Source);
        }

        [Test]
        public void ResolveSlot_NoExplicitSource_FallsBackToMaterial_NotHidden()
        {
            var r = CutPatternMath.ResolveSlot(null, null, null, Mat(5));
            Assert.IsFalse(r.Hidden);
            Assert.AreEqual(5, r.Pattern);
        }

        [Test]
        public void ViewKind_MapsRevitViewTypes()
        {
            Assert.AreEqual("plan", CutPatternMath.ViewKind("FloorPlan"));
            Assert.AreEqual("plan", CutPatternMath.ViewKind("CeilingPlan"));
            Assert.AreEqual("plan", CutPatternMath.ViewKind("EngineeringPlan"));
            Assert.AreEqual("plan", CutPatternMath.ViewKind("AreaPlan"));
            Assert.AreEqual("section", CutPatternMath.ViewKind("Section"));
            Assert.AreEqual("elevation", CutPatternMath.ViewKind("Elevation"));
            Assert.AreEqual("detail", CutPatternMath.ViewKind("Detail"));
            Assert.AreEqual("other", CutPatternMath.ViewKind("ThreeD"));
            Assert.AreEqual("other", CutPatternMath.ViewKind(null));
        }

        [Test]
        public void ModelOriginUv_Section_ProjectsProjectOriginOntoViewFrame()
        {
            // 沿 X 方向看的剖面：右＝X、上＝Z，視圖原點 (100,50,7) → 專案原點在 uv＝(−100,−7)
            var uv = CutPatternMath.ModelOriginUv(new[] { 100.0, 50.0, 7.0 }, new[] { 1.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 1.0 });
            Assert.AreEqual(-100.0, uv[0], 1e-9);
            Assert.AreEqual(-7.0, uv[1], 1e-9);
            // 斜向剖面：右＝(0.6,0.8,0)、上＝Z，原點 (10,5,3) → u＝−(6+4)＝−10、v＝−3
            uv = CutPatternMath.ModelOriginUv(new[] { 10.0, 5.0, 3.0 }, new[] { 0.6, 0.8, 0.0 }, new[] { 0.0, 0.0, 1.0 });
            Assert.AreEqual(-10.0, uv[0], 1e-9);
            Assert.AreEqual(-3.0, uv[1], 1e-9);
        }

        [Test]
        public void ModelOriginUv_PlanWithZeroXyOrigin_IsZero_AndBadInputIsZero()
        {
            var uv = CutPatternMath.ModelOriginUv(new[] { 0.0, 0.0, -15.25 }, new[] { 1.0, 0.0, 0.0 }, new[] { 0.0, 1.0, 0.0 });
            Assert.AreEqual(0.0, uv[0], 1e-12);
            Assert.AreEqual(0.0, uv[1], 1e-12);
            uv = CutPatternMath.ModelOriginUv(null, null, null);
            Assert.AreEqual(0.0, uv[0]);
            Assert.AreEqual(0.0, uv[1]);
        }
    }
}
