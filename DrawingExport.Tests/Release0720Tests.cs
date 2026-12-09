using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.20：連結文件圖樣的 key（patterns 字典）、ResolveSlot 在「只設不可見」時 Source 與說明一致（0.7.19 審查小修）。
    /// 純函式；連結文件圖樣實際從連結文件讀取（Revit API 層）要部署後跑 run_cut_patterns.ps1（見 verify_0.7.20.md）。
    /// </summary>
    [TestFixture]
    public class Release0720Tests
    {
        [Test]
        public void PatternKey_Host_IsPlainId()
        {
            Assert.AreEqual("21874", CutPatternMath.PatternKey(21874, -1));
        }

        [Test]
        public void PatternKey_Link_IsLinkInstanceColonId()
        {
            Assert.AreEqual("L2409046:748", CutPatternMath.PatternKey(748, 2409046));
        }

        [Test]
        public void PatternKey_SameIdHostAndLink_DoNotCollide()
        {
            Assert.AreNotEqual(CutPatternMath.PatternKey(748, -1), CutPatternMath.PatternKey(748, 2409046));
            Assert.AreNotEqual(CutPatternMath.PatternKey(748, 1), CutPatternMath.PatternKey(748, 2));
        }

        [Test]
        public void ResolveSlot_HiddenOnly_SourceIsHidingOverride_PatternSourceIsPatternOrigin()
        {
            var cat = new CutSlot { Pattern = -1, Visible = false, Source = "categoryOverride" };
            var mat = new CutSlot { Pattern = 5, Source = "materialCut" };
            var r = CutPatternMath.ResolveSlot(null, null, cat, mat);
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(5, r.Pattern);
            Assert.AreEqual("categoryOverride", r.Source);
            Assert.AreEqual("materialCut", r.PatternSource);
        }

        [Test]
        public void ResolveSlot_HiddenOnly_NoPatternAnywhere_PatternSourceNull()
        {
            var el = new CutSlot { Pattern = -1, Visible = false, Source = "elementOverride" };
            var r = CutPatternMath.ResolveSlot(el, null, null, null);
            Assert.IsTrue(r.Hidden);
            Assert.IsFalse(r.IsSet);
            Assert.AreEqual("elementOverride", r.Source);
            Assert.IsNull(r.PatternSource);
        }

        [Test]
        public void ResolveSlot_HiddenWithOwnPattern_SourceIsThatOverride_PatternSourceSame()
        {
            var el = new CutSlot { Pattern = 3, Visible = false, Source = "elementOverride" };
            var r = CutPatternMath.ResolveSlot(el, null, null, new CutSlot { Pattern = 5, Source = "materialCut" });
            Assert.IsTrue(r.Hidden);
            Assert.AreEqual(3, r.Pattern);
            Assert.AreEqual("elementOverride", r.Source);
            Assert.AreEqual("elementOverride", r.PatternSource);
        }

        [Test]
        public void ResolveSlot_VisiblePattern_PatternSourceNull()
        {
            var el = new CutSlot { Pattern = 3, Source = "elementOverride" };
            var r = CutPatternMath.ResolveSlot(el, null, null, new CutSlot { Pattern = 5, Source = "materialCut" });
            Assert.IsFalse(r.Hidden);
            Assert.AreEqual("elementOverride", r.Source);
            Assert.IsNull(r.PatternSource, "PatternSource 只在 hidden 時才有意義");
        }
    }
}
