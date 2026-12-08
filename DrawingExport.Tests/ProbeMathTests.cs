using System;
using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>0.7.3：ProbeMath（Snap／controlMatch／Plan Region 命中／薄片 z 判斷）與 SectionMath（剖面覆寫幾何）。</summary>
    [TestFixture]
    public class ProbeMathTests
    {
        // ---------------------------------------------------------------- Snap（bestGuess 取整）
        // 區間端點用真實值（0.7.2 實機輸出為四捨五入到 4 位，上界剛好是 −23 吋 ＝ −1.9166667 ft）
        [TestCase(-1.9479, -1.9166666666666667, -1.9166666666666667, "1in")]   // 視圖剖切面 −23 in
        [TestCase(3.9896, 4.0208, 4.0, "1ft")]           // 區間含整數英呎
        [TestCase(-0.0104, 0.0208, 0.0, "1ft")]
        [TestCase(0.5208, 0.5521, 0.5416666666666666, "1/2in")]      // 6.5 吋
        [TestCase(-3.4792, -3.4167, -3.4583333333333335, "1/2in")]   // −41.5 吋
        [TestCase(5.5208, 5.5521, 5.541666666666667, "1/2in")]
        [TestCase(-2.4792, -2.4167, -2.4583333333333335, "1/2in")]
        [TestCase(-5.9167, -5.8542, -5.916666666666667, "1in")]      // −71 吋
        public void Snap_PicksRoundestValueInInterval(double lo, double hi, double expected, string grid)
        {
            string g;
            double v = ProbeMath.Snap(lo, hi, out g);
            Assert.AreEqual(expected, v, 1e-3);
            Assert.AreEqual(grid, g);
            Assert.GreaterOrEqual(v, lo - 1e-6);
            Assert.LessOrEqual(v, hi + 1e-6);
        }

        [Test]
        public void Snap_PrefersCoarserGrid()
        {
            string g;
            Assert.AreEqual(2.0, ProbeMath.Snap(1.6, 2.4, out g), 1e-9); Assert.AreEqual("1ft", g);
            Assert.AreEqual(1.5, ProbeMath.Snap(1.3, 1.7, out g), 1e-9); Assert.AreEqual("1/2ft", g);
            Assert.AreEqual(1.25, ProbeMath.Snap(1.2, 1.3, out g), 1e-9); Assert.AreEqual("1/4ft", g);
            Assert.AreEqual(1.0 / 12, ProbeMath.Snap(0.08, 0.09, out g), 1e-9); Assert.AreEqual("1in", g);
        }

        [Test]
        public void Snap_TinyIntervalFallsBackToMidpoint_AndNaNPropagates()
        {
            string g;
            // 區間比 1/8 吋格距小、又不含任何倍數
            double v = ProbeMath.Snap(0.0050, 0.0052, out g);
            Assert.AreEqual("midpoint", g);
            Assert.AreEqual(0.0051, v, 1e-9);
            Assert.IsTrue(double.IsNaN(ProbeMath.Snap(double.NaN, 1, out g)));
            Assert.IsNull(g);
            Assert.IsTrue(double.IsNaN(ProbeMath.Snap(1, double.NaN, out g)));
        }

        [Test]
        public void Snap_BoundaryValuesIncluded()
        {
            string g;
            Assert.AreEqual(4.0, ProbeMath.Snap(4.0, 4.0, out g), 1e-9);   // 區間退化成點，剛好是整數
            Assert.AreEqual("1ft", g);
            Assert.AreEqual(-2.0, ProbeMath.Snap(-2.3, -2.0, out g), 1e-9); // 上界剛好是整數
        }

        // ---------------------------------------------------------------- controlMatch
        [Test]
        public void ControlMatch_ViewCutPlaneInsideControlInterval()
        {
            // 0.7.2 的 A101 L1 對照組：區間 [−1.9479, −1.9167]，視圖剖切面 −1.9167
            Assert.IsTrue(ProbeMath.ControlMatch(-1.9167, -1.9479, -1.9167));
            Assert.IsTrue(ProbeMath.ControlMatch(-1.9167 + 0.019, -1.9479, -1.9167));   // 容差 0.02
            Assert.IsFalse(ProbeMath.ControlMatch(-1.9167 + 0.03, -1.9479, -1.9167));
            Assert.IsFalse(ProbeMath.ControlMatch(-1.9479 - 0.03, -1.9479, -1.9167));
            Assert.IsTrue(ProbeMath.ControlMatch(-1.95, -1.9479, -1.9167, 0.01));
        }

        [Test]
        public void ControlMatch_NaNIsFalse()
        {
            Assert.IsFalse(ProbeMath.ControlMatch(double.NaN, 0, 1));
            Assert.IsFalse(ProbeMath.ControlMatch(0.5, double.NaN, 1));
            Assert.IsFalse(ProbeMath.ControlMatch(0.5, 0, double.NaN));
        }

        // ---------------------------------------------------------------- Plan Region 命中（偶奇規則）
        private static double[] Rect(double x0, double y0, double x1, double y1)
        {
            return new[] { x0, y0, x1, y0, x1, y1, x0, y1 };
        }

        [Test]
        public void PointInLoops_SimpleRectangle()
        {
            var loops = new List<double[]> { Rect(0, 0, 10, 5) };
            Assert.IsTrue(ProbeMath.PointInLoops(loops, 5, 2));
            Assert.IsFalse(ProbeMath.PointInLoops(loops, 11, 2));
            Assert.IsFalse(ProbeMath.PointInLoops(loops, 5, -0.1));
            Assert.IsFalse(ProbeMath.PointInLoops(null, 5, 2));
            Assert.IsFalse(ProbeMath.PointInLoops(new List<double[]>(), 5, 2));
        }

        [Test]
        public void PointInLoops_InnerLoopIsAHole()
        {
            var loops = new List<double[]> { Rect(0, 0, 10, 10), Rect(4, 4, 6, 6) };
            Assert.IsTrue(ProbeMath.PointInLoops(loops, 1, 1));
            Assert.IsFalse(ProbeMath.PointInLoops(loops, 5, 5));   // 在洞裡
        }

        [Test]
        public void PointInLoops_ConcaveLShape()
        {
            // L 形：缺右上角
            var l = new[] { 0.0, 0, 10, 0, 10, 4, 4, 4, 4, 10, 0, 10 };
            var loops = new List<double[]> { l };
            Assert.IsTrue(ProbeMath.PointInLoops(loops, 2, 8));
            Assert.IsTrue(ProbeMath.PointInLoops(loops, 8, 2));
            Assert.IsFalse(ProbeMath.PointInLoops(loops, 8, 8));
        }

        [Test]
        public void FindRegionIndex_FirstHitWins()
        {
            var a = new List<double[]> { Rect(0, 0, 10, 10) };
            var b = new List<double[]> { Rect(5, 5, 15, 15) };
            var regions = new List<IList<double[]>> { a, b };
            Assert.AreEqual(0, ProbeMath.FindRegionIndex(regions, 7, 7));    // 兩區重疊，取第一個
            Assert.AreEqual(1, ProbeMath.FindRegionIndex(regions, 12, 12));
            Assert.AreEqual(-1, ProbeMath.FindRegionIndex(regions, 20, 20));
            Assert.AreEqual(-1, ProbeMath.FindRegionIndex(null, 1, 1));
        }

        // ---------------------------------------------------------------- 薄片 z 判斷
        [Test]
        public void ClassifyZ_SheetOnCutPlane_IsNotSkipped()
        {
            bool sheet, above, below;
            // 0.7.1 的失敗案例：門片 z＝剖切面（−1.9167），原條件 zlo >= cutZ 會砍掉
            ProbeMath.ClassifyZ(-1.9167, -1.9167, -1.9167, -5.9167, out sheet, out above, out below);
            Assert.IsTrue(sheet); Assert.IsFalse(above); Assert.IsFalse(below);
        }

        [Test]
        public void ClassifyZ_SheetToleranceEdges()
        {
            bool sheet, above, below;
            ProbeMath.ClassifyZ(0.0 + 0.019, 0.019, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsFalse(above);                                         // 在容差內
            ProbeMath.ClassifyZ(0.021, 0.021, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsTrue(above);                                          // 超出容差
            ProbeMath.ClassifyZ(-4.019, -4.019, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsFalse(below);
            ProbeMath.ClassifyZ(-4.021, -4.021, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsTrue(below);
        }

        [Test]
        public void ClassifyZ_ThickSolid_StrictBoundaries()
        {
            bool sheet, above, below;
            // 厚實體（高 1 ft）：底面剛好在剖切面上＝整個在剖切面以上，不畫
            ProbeMath.ClassifyZ(0.0, 1.0, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsFalse(sheet); Assert.IsTrue(above);
            // 頂面剛好在下緣＝整個在下緣以下，不畫
            ProbeMath.ClassifyZ(-5.0, -4.0, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsTrue(below);
            // 跨過剖切面：保留
            ProbeMath.ClassifyZ(-1.0, 1.0, 0.0, -4.0, out sheet, out above, out below);
            Assert.IsFalse(above); Assert.IsFalse(below);
        }

        [Test]
        public void ClassifyZ_NoRange_NeverSkips()
        {
            bool sheet, above, below;
            ProbeMath.ClassifyZ(-100, 100, double.PositiveInfinity, double.NegativeInfinity, out sheet, out above, out below);
            Assert.IsFalse(above); Assert.IsFalse(below);
            ProbeMath.ClassifyZ(3, 3, double.PositiveInfinity, double.NegativeInfinity, out sheet, out above, out below);
            Assert.IsFalse(above); Assert.IsFalse(below);
        }

        [Test]
        public void SheetSpansCut_DoorFrameTopFace()
        {
            // 742829：門原點 −5.92（剖切面 −1.917 之下 4 ft），片在 +2.417（高於原點 8.33 ft）→ 屬於跨剖切面的柱體頂面
            Assert.IsTrue(ProbeMath.SheetSpansCut(true, 2.417, -5.92, -1.917));
            // Plan Region 內：origin −3.46、cut 0.542、片 4.875
            Assert.IsTrue(ProbeMath.SheetSpansCut(true, 4.875, -3.46, 0.542));
        }

        [Test]
        public void SheetSpansCut_Rejections()
        {
            Assert.IsFalse(ProbeMath.SheetSpansCut(false, 2.417, -5.92, -1.917));       // 厚實體不適用
            Assert.IsFalse(ProbeMath.SheetSpansCut(true, 2.417, -1.0, -1.917));         // 原點本身就在剖切面以上
            Assert.IsFalse(ProbeMath.SheetSpansCut(true, 20.0, -5.92, -1.917));         // 比原點高 25.9 ft：不是門框
            Assert.IsFalse(ProbeMath.SheetSpansCut(true, -3.0, -5.92, -1.917));         // 片在剖切面以下：本來就不被篩
            Assert.IsFalse(ProbeMath.SheetSpansCut(true, 2.417, -5.92, double.PositiveInfinity)); // 沒有 View Range
            Assert.IsFalse(ProbeMath.SheetSpansCut(true, 2.417, double.NaN, -1.917));
        }

        // ---------------------------------------------------------------- SectionMath（剖面覆寫）
        // 範例剖面：看向 −Y（ViewDirection＝+Y），右＝+X，上＝+Z。X×Y... right × up = (1,0,0)×(0,0,1) = (0,−1,0) ≠ (0,1,0)，
        // 所以右手系要求 right＝−X：ViewDirection(+Y) = right × up → right = up × dir = (0,0,1)×(0,1,0) = (−1,0,0)。
        private static SectionPlan Base(Vec3? origin = null, Vec3? dir = null, double? w = null, double? h = null, double? far = null)
        {
            return SectionMath.Plan(new Vec3(10, 20, 0), new Vec3(-1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, 1, 0),
                -5, -2, -30, 5, 8, 0, origin, dir, w, h, far);
        }

        [Test]
        public void SectionMath_NoOverride_KeepsSource()
        {
            var p = Base();
            Assert.AreEqual(10, p.Origin.X, 1e-12); Assert.AreEqual(20, p.Origin.Y, 1e-12);
            Assert.AreEqual(1, p.ViewDir.Y, 1e-12);
            Assert.AreEqual(-30, p.MinZ, 1e-12); Assert.AreEqual(0, p.MaxZ, 1e-12);
            Assert.AreEqual(-5, p.MinX, 1e-12); Assert.AreEqual(5, p.MaxX, 1e-12);
            Assert.IsFalse(p.Reoriented);
        }

        [Test]
        public void SectionMath_ShiftAlongViewDir_MovesOriginKeepsLocalBox()
        {
            var p = Base(origin: new Vec3(10, 30, 0));   // 沿視向 +10 ft
            Assert.AreEqual(30, p.Origin.Y, 1e-12);
            Assert.AreEqual(-5, p.MinX, 1e-12); Assert.AreEqual(8, p.MaxY, 1e-12);
            Assert.AreEqual(-30, p.MinZ, 1e-12);
            Assert.IsFalse(p.Reoriented);
        }

        [Test]
        public void SectionMath_FlipViewDir_IsRightHandedAndMirrorsX()
        {
            // 反向：同一個平面，看向另一側。局部中心 x=0（−5..5）鏡射後仍在 0；改用偏心的框驗證鏡射
            var p = SectionMath.Plan(new Vec3(10, 20, 0), new Vec3(-1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, 1, 0),
                -2, -2, -30, 8, 8, 0, null, new Vec3(0, -1, 0), null, null, null);
            Assert.IsTrue(p.Reoriented);
            Assert.AreEqual(-1, p.ViewDir.Y, 1e-12);
            Assert.AreEqual(1, p.Right.X, 1e-12);          // 右變成 +X
            Assert.AreEqual(1, p.Up.Z, 1e-12);
            // 右手系：right × up = viewDir
            var c = p.Right.Cross(p.Up);
            Assert.AreEqual(p.ViewDir.X, c.X, 1e-12); Assert.AreEqual(p.ViewDir.Y, c.Y, 1e-12); Assert.AreEqual(p.ViewDir.Z, c.Z, 1e-12);
            // 原框 x∈[−2,8]（右＝−X，世界 x∈[10−8, 10+2]＝[2,12]）；新右＝+X、原點 x=10 → 局部 x∈[−8, 2]
            Assert.AreEqual(-8, p.MinX, 1e-9); Assert.AreEqual(2, p.MaxX, 1e-9);
            Assert.AreEqual(-30, p.MinZ, 1e-12); Assert.AreEqual(0, p.MaxZ, 1e-12);
        }

        [Test]
        public void SectionMath_FarClip_SetsMinZ()
        {
            var p = Base(far: 15);
            Assert.AreEqual(-15, p.MinZ, 1e-12);
            Assert.AreEqual(0, p.MaxZ, 1e-12);
        }

        [Test]
        public void SectionMath_WidthHeight_CenteredOnCurrentCenter()
        {
            var p = Base(w: 4, h: 2);
            Assert.AreEqual(-2, p.MinX, 1e-12); Assert.AreEqual(2, p.MaxX, 1e-12);
            Assert.AreEqual(2, p.MinY, 1e-12); Assert.AreEqual(4, p.MaxY, 1e-12);   // 原中心 y=3
        }

        [Test]
        public void SectionMath_RejectsBadInput()
        {
            Assert.Throws<ArgumentException>(() => Base(dir: new Vec3(0, 0, 0)));
            Assert.Throws<ArgumentException>(() => Base(dir: new Vec3(0, 0, 1)));   // 與向上平行
            Assert.Throws<ArgumentException>(() => Base(far: 0));
            Assert.Throws<ArgumentException>(() => Base(w: -1));
        }

        [Test]
        public void SectionMath_ZeroDepthSource_GetsDefaultDepth()
        {
            var p = SectionMath.Plan(new Vec3(0, 0, 0), new Vec3(-1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, 1, 0),
                -5, -2, 0, 5, 8, 0, null, null, null, null, null);
            Assert.AreEqual(-1, p.MinZ, 1e-12);
            Assert.IsNotEmpty(p.Notes);
        }
    }
}
