using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    [TestFixture]
    public class ViewMarkerMathTests
    {
        [Test]
        public void SectionLineFromCrop_AlongRight()
        {
            // A101 L1 Longitudinal Section：origin (0,5.75)、right (1,0)、crop u −88.74～96.84 → x −88.74～96.84、y＝5.75
            var l = ViewMarkerMath.SectionLineFromCrop(0, 5.75, 1, 0, -88.74, 96.84);
            Assert.AreEqual(new[] { -88.74, 5.75, 96.84, 5.75 }, l);
        }

        [Test]
        public void SectionLineFromCrop_Rotated()
        {
            var l = ViewMarkerMath.SectionLineFromCrop(10, 20, 0, 1, -2, 3);
            Assert.AreEqual(10, l[0], 1e-12); Assert.AreEqual(18, l[1], 1e-12);
            Assert.AreEqual(10, l[2], 1e-12); Assert.AreEqual(23, l[3], 1e-12);
        }

        [Test]
        public void RectCorners_AxisAligned_AndRotated()
        {
            var r = ViewMarkerMath.RectCorners(1, 2, 1, 0, 0, 1, 0, 0, 4, 3);
            Assert.AreEqual(new double[] { 1, 2, 5, 2, 5, 5, 1, 5 }, r);
            // 局部 X 軸朝世界 +Y、局部 Y 軸朝世界 −X（逆時針 90 度）
            var q = ViewMarkerMath.RectCorners(0, 0, 0, 1, -1, 0, 0, 0, 2, 1);
            Assert.AreEqual(0, q[0], 1e-12); Assert.AreEqual(0, q[1], 1e-12);
            Assert.AreEqual(0, q[2], 1e-12); Assert.AreEqual(2, q[3], 1e-12);
            Assert.AreEqual(-1, q[4], 1e-12); Assert.AreEqual(2, q[5], 1e-12);
            Assert.AreEqual(-1, q[6], 1e-12); Assert.AreEqual(0, q[7], 1e-12);
        }

        [Test]
        public void LookDirection_IsOppositeOfViewDirection()
        {
            var d = ViewMarkerMath.LookDirectionXY(0, 3);
            Assert.AreEqual(0, d[0], 1e-12); Assert.AreEqual(-1, d[1], 1e-12);
            Assert.AreEqual(-90, ViewMarkerMath.AngleDeg(d[0], d[1]), 1e-9);
            Assert.IsNull(ViewMarkerMath.LookDirectionXY(0, 0));
        }

        [Test]
        public void BoundsOf_Basic()
        {
            var b = ViewMarkerMath.BoundsOf(new double[] { 1, 5, -2, 3, 4, 0 });
            Assert.AreEqual(new double[] { -2, 0, 4, 5 }, b);
            Assert.IsNull(ViewMarkerMath.BoundsOf(new double[0]));
        }

        [Test]
        public void MarkerKind_CalloutWinsOverViewType()
        {
            Assert.AreEqual("callout", ViewMarkerMath.MarkerKind(true, "FloorPlan"));
            Assert.AreEqual("section", ViewMarkerMath.MarkerKind(false, "Section"));
            Assert.AreEqual("elevation", ViewMarkerMath.MarkerKind(false, "Elevation"));
            Assert.AreEqual("detail", ViewMarkerMath.MarkerKind(false, "Detail"));
            Assert.AreEqual("unknown", ViewMarkerMath.MarkerKind(false, "FloorPlan"));
        }
    }
}
