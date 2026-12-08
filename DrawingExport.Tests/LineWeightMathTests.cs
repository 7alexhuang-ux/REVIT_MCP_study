using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>0.7.6：線寬校準（probe_line_weights）的純函式。</summary>
    [TestFixture]
    public class LineWeightMathTests
    {
        private const double FtPerMm = 1.0 / 304.8;

        private static List<WeightSample> Make(params double[][] rows)
        {
            // row＝{pen, scale, mm}（mm＜0 表示沒量到）
            return rows.Select(r => new WeightSample((int)r[0], (int)r[1], r[2] < 0 ? -1 : r[2] * FtPerMm)).ToList();
        }

        [Test]
        public void NormalizePens_FiltersDedupsSorts_EmptyMeansAll()
        {
            CollectionAssert.AreEqual(new[] { 1, 5, 16 }, LineWeightMath.NormalizePens(new[] { 16, 5, 5, 0, 17, 1 }));
            Assert.AreEqual(16, LineWeightMath.NormalizePens(null).Count);
            Assert.AreEqual(16, LineWeightMath.NormalizePens(new[] { 0, 99 }).Count);
        }

        [Test]
        public void NormalizeScales_KeepsOrder_DropsInvalid_CapsAtMax()
        {
            CollectionAssert.AreEqual(new[] { 96, 50, 100 }, LineWeightMath.NormalizeScales(new[] { 96, 0, 50, 96, -3, 100, 100001 }));
            var many = Enumerable.Range(1, 20);
            Assert.AreEqual(LineWeightMath.MaxScales, LineWeightMath.NormalizeScales(many).Count);
        }

        [Test]
        public void BuildTable_ConvertsFeetToMm_AndKeepsMaxPerCell()
        {
            var t = LineWeightMath.BuildTableMm(new[]
            {
                new WeightSample(1, 100, 0.25 * FtPerMm), new WeightSample(1, 100, 0.30 * FtPerMm),
                new WeightSample(2, 100, -1),
            });
            Assert.AreEqual(0.30, t[1][100], 1e-9);
            Assert.IsFalse(t.ContainsKey(2));
        }

        [Test]
        public void Analyze_ConstantAcrossScales_NotScaleDependent()
        {
            var s = Make(new[] { 1.0, 50, 0.1 }, new[] { 1.0, 100, 0.1 }, new[] { 2.0, 50, 0.2 }, new[] { 2.0, 100, 0.2 });
            var a = LineWeightMath.Analyze(s);
            Assert.IsFalse(a.ScaleDependent);
            Assert.IsTrue(a.MonotonicInPen);
            Assert.AreEqual(4, a.Measured);
        }

        [Test]
        public void Analyze_DifferentAcrossScales_ReportsDependentPens()
        {
            var s = Make(new[] { 1.0, 50, 0.13 }, new[] { 1.0, 100, 0.10 }, new[] { 2.0, 50, 0.18 }, new[] { 2.0, 100, 0.18 });
            var a = LineWeightMath.Analyze(s);
            Assert.IsTrue(a.ScaleDependent);
            CollectionAssert.AreEqual(new[] { 1 }, a.DependentPens);
        }

        [Test]
        public void Analyze_DecreasingInPen_NotMonotonic()
        {
            var s = Make(new[] { 1.0, 50, 0.30 }, new[] { 2.0, 50, 0.20 });
            Assert.IsFalse(LineWeightMath.Analyze(s).MonotonicInPen);
        }

        [Test]
        public void Analyze_CountsUnmeasured()
        {
            var a = LineWeightMath.Analyze(Make(new[] { 1.0, 50, 0.1 }, new[] { 2.0, 50, -1 }));
            Assert.AreEqual(2, a.Total);
            Assert.AreEqual(1, a.Measured);
        }

        [Test]
        public void NearestPen_FindsWithinTolerance_ElseNull()
        {
            var t = LineWeightMath.BuildTableMm(Make(new[] { 1.0, 96, 0.0762 }, new[] { 2.0, 96, 0.127 }, new[] { 3.0, 96, 0.2032 }));
            Assert.AreEqual(2, LineWeightMath.NearestPen(t, 96, 0.1271));
            Assert.IsNull(LineWeightMath.NearestPen(t, 96, 0.15));
            Assert.IsNull(LineWeightMath.NearestPen(t, 50, 0.127));   // 該比例沒取樣
        }

        [Test]
        public void WidthsNotInTable_ReturnsOnlyMisses()
        {
            var t = LineWeightMath.BuildTableMm(Make(new[] { 1.0, 96, 0.0762 }, new[] { 2.0, 96, 0.127 }));
            var miss = LineWeightMath.WidthsNotInTable(t, 96, new[] { 0.0762, 0.127, 0.127, 0.0, 0.3048, 0.3048 });
            CollectionAssert.AreEqual(new[] { 0.3048 }, miss);
            Assert.IsEmpty(LineWeightMath.WidthsNotInTable(t, 96, new[] { 0.0762, 0.127 }));
        }
    }
}
