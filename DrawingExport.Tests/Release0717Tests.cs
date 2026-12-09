using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.17：export_cut_patterns 的純函式（優先序解析、紙面／模型長度換算、被剖切元件挑選）。
    /// Revit API 層（複合結構逐層、覆寫讀取、FillPattern 定義）單元測試蓋不到，要部署後跑 run_cut_patterns.ps1＋check_cut_patterns.py。
    /// </summary>
    [TestFixture]
    public class Release0717Tests
    {
        private static CutSlot S(long pat, string src, string color = "#000000") { return new CutSlot { Pattern = pat, Source = src, Color = color }; }

        [Test]
        public void ResolveSlot_Priority_Element_Filter_Category_Material()
        {
            var el = S(1, "elementOverride"); var f1 = S(2, "filterOverride:a"); var f2 = S(3, "filterOverride:b");
            var cat = S(4, "categoryOverride"); var mat = S(5, "materialCut");
            Assert.AreEqual(1, CutPatternMath.ResolveSlot(el, new List<CutSlot> { f1, f2 }, cat, mat).Pattern);
            Assert.AreEqual(2, CutPatternMath.ResolveSlot(null, new List<CutSlot> { f1, f2 }, cat, mat).Pattern, "先出現的過濾器勝");
            Assert.AreEqual(3, CutPatternMath.ResolveSlot(null, new List<CutSlot> { null, f2 }, cat, mat).Pattern);
            Assert.AreEqual(4, CutPatternMath.ResolveSlot(null, new List<CutSlot>(), cat, mat).Pattern);
            Assert.AreEqual(5, CutPatternMath.ResolveSlot(null, null, null, mat).Pattern);
            Assert.AreEqual("materialCut", CutPatternMath.ResolveSlot(null, null, null, mat).Source);
        }

        [Test]
        public void ResolveSlot_NoPattern_ReturnsNull_AndUnsetSlotsAreSkipped()
        {
            Assert.IsNull(CutPatternMath.ResolveSlot(null, null, null, null));
            var unset = new CutSlot { Pattern = -1, Color = "#ff0000", Source = "elementOverride" };
            Assert.IsNull(CutPatternMath.ResolveSlot(unset, null, null, null), "只有顏色沒有圖樣＝沒指定");
            Assert.AreEqual(5, CutPatternMath.ResolveSlot(unset, null, null, S(5, "materialCut")).Pattern);
        }

        [Test]
        public void ToModelFt_Drafting_MultipliesByScale_Model_DoesNot()
        {
            Assert.AreEqual(0.0025 * 96, CutPatternMath.ToModelFt(0.0025, "Drafting", 96), 1e-12);
            Assert.AreEqual(0.6667, CutPatternMath.ToModelFt(0.6667, "Model", 96), 1e-12);
            Assert.AreEqual(0.5, CutPatternMath.ToModelFt(0.5, "Drafting", 0), 1e-12, "比例無效當 1");
        }

        [Test]
        public void SpacingModelFt_UsesAbsoluteOffset()
        {
            // Snowdon Concrete（Drafting）第一組線：offset −0.01966 → 1:96 下垂直間距 1.887 ft
            Assert.AreEqual(1.88736, CutPatternMath.SpacingModelFt(-0.01966, "Drafting", 96), 1e-4);
            Assert.AreEqual(0.666667, CutPatternMath.SpacingModelFt(0.666667, "Model", 96), 1e-9);
        }

        [Test]
        public void SegmentsModelFt_ScalesAndAbsolute()
        {
            var r = CutPatternMath.SegmentsModelFt(new[] { 0.0025, -0.0275 }, "Drafting", 96);
            Assert.AreEqual(2, r.Length);
            Assert.AreEqual(0.24, r[0], 1e-9);
            Assert.AreEqual(2.64, r[1], 1e-9);
            Assert.AreEqual(0, CutPatternMath.SegmentsModelFt(null, "Model", 1).Length);
        }

        [Test]
        public void Basis_And_LineAngle()
        {
            Assert.AreEqual("view", CutPatternMath.Basis("Drafting"));
            Assert.AreEqual("model", CutPatternMath.Basis("Model"));
            Assert.AreEqual(175.0, CutPatternMath.LineAngleDeg(355.0), 1e-9);
            Assert.AreEqual(147.5, CutPatternMath.LineAngleDeg(-32.5), 1e-9);
            Assert.AreEqual(0.0, CutPatternMath.LineAngleDeg(180.0), 1e-9);
        }

        [Test]
        public void CutElementIndexes_OnlyCutClass_SortedUnique_IgnoresUnassigned()
        {
            var lines = new List<LineRec>
            {
                new LineRec { Elem = 5, Cls = "cut" }, new LineRec { Elem = 2, Cls = "cut" }, new LineRec { Elem = 5, Cls = "cut" },
                new LineRec { Elem = 7, Cls = "projection" }, new LineRec { Elem = -1, Cls = "cut" }, new LineRec { Elem = 9, Cls = "CUT" },
            };
            CollectionAssert.AreEqual(new[] { 2, 5, 9 }, CutPatternMath.CutElementIndexes(lines));
            Assert.AreEqual(0, CutPatternMath.CutElementIndexes(null).Count);
        }
    }
}
