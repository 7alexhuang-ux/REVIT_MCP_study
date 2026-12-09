using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.18：切面圖樣解析的覆寫與詳細程度（純函式）。Revit API 層（SlotOf 讀 OverrideGraphicSettings、過濾器 GetIsFilterEnabled、
    /// 型別 Coarse Scale Fill 參數）單元測試蓋不到，部署後跑 run_cut_patterns.ps1。
    /// </summary>
    [TestFixture]
    public class Release0718Tests
    {
        private static CutSlot Mat(long pat, string color = "#808080") { return new CutSlot { Pattern = pat, Color = color, Source = "materialCut" }; }

        [Test]
        public void HiddenOverride_WithoutPatternId_MarksResolvedHidden()
        {
            var el = new CutSlot { Pattern = -1, Visible = false, Source = "elementOverride" };
            Assert.IsTrue(el.HasInfo);
            var r = CutPatternMath.ResolveSlot(el, null, null, Mat(21874));
            Assert.IsNotNull(r);
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(21874, r.Pattern, "圖樣 id 保留材料的，供參考");
            Assert.AreEqual("elementOverride", r.Source, "0.7.20：hidden 時 Source＝關掉圖樣的覆寫");
            Assert.AreEqual("materialCut", r.PatternSource, "0.7.20：保留的圖樣 id 的來源");
            Assert.AreEqual(false, r.Visible);
        }

        [Test]
        public void HiddenOverride_NoMaterialPattern_StillReturnsHiddenSlot()
        {
            var cat = new CutSlot { Pattern = -1, Visible = false, Source = "categoryOverride" };
            var r = CutPatternMath.ResolveSlot(null, null, cat, null);
            Assert.IsNotNull(r);
            Assert.IsTrue(r.Hidden);
            Assert.IsFalse(r.IsSet);
            Assert.AreEqual("categoryOverride", r.Source);
        }

        [Test]
        public void ColorOnlyOverride_KeepsMaterialPattern_UsesOverrideColor()
        {
            var el = new CutSlot { Pattern = -1, Color = "#ff0000", Source = "elementOverride" };
            Assert.IsTrue(el.HasInfo);
            var r = CutPatternMath.ResolveSlot(el, null, null, Mat(5, "#00ff00"));
            Assert.AreEqual(5, r.Pattern);
            Assert.AreEqual("materialCut", r.Source);
            Assert.AreEqual("#ff0000", r.Color);
            Assert.AreEqual("elementOverride", r.ColorSource);
            Assert.IsFalse(r.Hidden);
        }

        [Test]
        public void NoColorAnywhereInChain_FallsBackToMaterialColor()
        {
            var cat = new CutSlot { Pattern = 9, Color = null, Source = "categoryOverride" };
            var r = CutPatternMath.ResolveSlot(null, null, cat, Mat(5, "#00ff00"));
            Assert.AreEqual(9, r.Pattern);
            Assert.AreEqual("#00ff00", r.Color);
            Assert.AreEqual("materialCut", r.ColorSource);
        }

        [Test]
        public void EmptySlot_HasNoInfo()
        {
            Assert.IsFalse(new CutSlot { Pattern = -1, Visible = true }.HasInfo);
            Assert.IsFalse(new CutSlot { Pattern = -1 }.HasInfo);
        }

        [Test]
        public void LowerPriorityPattern_HigherPriorityHidden_IsHidden()
        {
            var el = new CutSlot { Pattern = -1, Visible = false, Source = "elementOverride" };
            var f = new CutSlot { Pattern = 7, Source = "filterOverride:x" };
            var r = CutPatternMath.ResolveSlot(el, new List<CutSlot> { f }, null, Mat(5));
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(7, r.Pattern, "圖樣仍依優先序取過濾器的");
        }

        [Test]
        public void EffectiveDetailLevel_Priority_And_Undefined()
        {
            string src;
            Assert.AreEqual("Coarse", CutPatternMath.EffectiveDetailLevel("Coarse", new[] { "Fine" }, "Medium", "Fine", out src));
            Assert.AreEqual("elementOverride", src);
            Assert.AreEqual("Fine", CutPatternMath.EffectiveDetailLevel(null, new string[] { null, "Fine" }, "Medium", "Coarse", out src));
            Assert.AreEqual("filterOverride", src);
            Assert.AreEqual("Medium", CutPatternMath.EffectiveDetailLevel("Undefined", null, "Medium", "Coarse", out src));
            Assert.AreEqual("categoryOverride", src);
            Assert.AreEqual("Coarse", CutPatternMath.EffectiveDetailLevel(null, null, null, "Coarse", out src));
            Assert.AreEqual("view", src);
        }

        [Test]
        public void IsCoarse_CaseInsensitive()
        {
            Assert.IsTrue(CutPatternMath.IsCoarse("Coarse"));
            Assert.IsTrue(CutPatternMath.IsCoarse("coarse"));
            Assert.IsFalse(CutPatternMath.IsCoarse("Fine"));
            Assert.IsFalse(CutPatternMath.IsCoarse(null));
        }

        [Test]
        public void ColorFromRevitInt_RgbPacking()
        {
            Assert.AreEqual("#ff0000", CutPatternMath.ColorFromRevitInt(255));
            Assert.AreEqual("#00ff00", CutPatternMath.ColorFromRevitInt(255 * 256));
            Assert.AreEqual("#0000ff", CutPatternMath.ColorFromRevitInt(255 * 65536));
            Assert.AreEqual("#010203", CutPatternMath.ColorFromRevitInt(1 + 2 * 256 + 3 * 65536));
            Assert.IsNull(CutPatternMath.ColorFromRevitInt(-1));
            Assert.IsNull(CutPatternMath.ColorFromRevitInt(0x1000000));
        }
    }
}
