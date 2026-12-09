using System;
using System.Collections.Generic;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.22：斜視牆面上的表面圖樣（A301 619623 的 Sand）、植栽 Radius／Trunk Radius、export_family_symbols scope＝model 的純函式部分。
    /// Revit API 層（HostObjectUtils.GetSideFaces、Material.SurfaceForegroundPatternId、scope＝model 的收集）要部署後跑 verify_0.7.22.md。
    /// </summary>
    [TestFixture]
    public class Release0722Tests
    {
        // ---------------- 牆側面：面內水平方向與橫向壓縮 ----------------
        [Test]
        public void VerticalFaceHorizontalDir_NormalAlongX_IsAlongY()
        {
            var e1 = CutPatternMath.VerticalFaceHorizontalDir(new[] { 1.0, 0.0, 0.0 });
            Assert.AreEqual(0.0, e1[0], 1e-12);
            Assert.AreEqual(1.0, e1[1], 1e-12);
            Assert.AreEqual(0.0, e1[2], 1e-12);
        }

        [Test]
        public void VerticalFaceHorizontalDir_HorizontalFaceNormalZ_ReturnsNull()
        {
            Assert.IsNull(CutPatternMath.VerticalFaceHorizontalDir(new[] { 0.0, 0.0, 1.0 }));
            Assert.IsNull(CutPatternMath.VerticalFaceHorizontalDir(null));
        }

        [Test]
        public void VerticalFaceSinToView_FaceParallelToView_IsOne()
        {
            // 視圖 right＝+X；牆面法向 −Y（面朝視圖、與視圖平行）→ 面內水平＝X → s＝1
            double? s = CutPatternMath.VerticalFaceSinToView(new[] { 0.0, -1.0, 0.0 }, new[] { 1.0, 0.0, 0.0 });
            Assert.AreEqual(1.0, s.Value, 1e-12);
        }

        [Test]
        public void VerticalFaceSinToView_FaceEdgeOn_IsZero()
        {
            // 牆面法向 +X、視圖 right＝+X → 面內水平＝Y，與 right 垂直 → s＝0（邊視，看不到圖樣）
            double? s = CutPatternMath.VerticalFaceSinToView(new[] { 1.0, 0.0, 0.0 }, new[] { 1.0, 0.0, 0.0 });
            Assert.AreEqual(0.0, s.Value, 1e-12);
        }

        [Test]
        public void VerticalFaceSinToView_WallSevenPointFiveDegreesOffViewDirection_IsSin7p5()
        {
            // A301 619623：牆軸與視線夾 7.5°。視線＝−Y（viewDir 0,−1,0 的反向不影響 sin），牆軸 w＝(sin7.5, cos7.5, 0) 側向偏 7.5°，牆面法向垂直牆軸：(cos7.5, −sin7.5, 0)
            double a = 7.5 * Math.PI / 180.0;
            double? s = CutPatternMath.VerticalFaceSinToView(new[] { Math.Cos(a), -Math.Sin(a), 0.0 }, new[] { 1.0, 0.0, 0.0 });
            Assert.AreEqual(Math.Sin(a), s.Value, 1e-9);
            Assert.AreEqual(0.1305, s.Value, 5e-4);
        }

        [Test]
        public void VerticalFaceSinToView_NullOrHorizontalFace_ReturnsNull()
        {
            Assert.IsNull(CutPatternMath.VerticalFaceSinToView(new[] { 0.0, 0.0, 1.0 }, new[] { 1.0, 0.0, 0.0 }));
            Assert.IsNull(CutPatternMath.VerticalFaceSinToView(new[] { 1.0, 0.0, 0.0 }, null));
        }

        // ---------------- 面內角度／間距 → 視圖 ----------------
        [Test]
        public void ObliqueAngleDeg_SandFamilies_MatchA301Measurements()
        {
            // 0.7.20 研究：s＝sin7.5°，Sand 0°／60°／120° → 0°／85.7°／94.3°（實測三群誤差 < 0.1°）
            double s = Math.Sin(7.5 * Math.PI / 180.0);
            Assert.AreEqual(0.0, CutPatternMath.ObliqueAngleDeg(0.0, s), 1e-9);
            Assert.AreEqual(85.7, CutPatternMath.ObliqueAngleDeg(60.0, s), 0.05);
            Assert.AreEqual(94.3, CutPatternMath.ObliqueAngleDeg(120.0, s), 0.05);
        }

        [Test]
        public void ObliqueAngleDeg_NoCompression_KeepsAngle()
        {
            Assert.AreEqual(60.0, CutPatternMath.ObliqueAngleDeg(60.0, 1.0), 1e-9);
            Assert.AreEqual(120.0, CutPatternMath.ObliqueAngleDeg(120.0, 1.0), 1e-9);
        }

        [Test]
        public void ObliqueAngleDeg_ZeroS_Is90()
        {
            Assert.AreEqual(90.0, CutPatternMath.ObliqueAngleDeg(60.0, 0.0), 1e-9);
        }

        [Test]
        public void ObliqueSpacing_HorizontalLinesUnchanged_SlantedLinesShrink()
        {
            double s = Math.Sin(7.5 * Math.PI / 180.0);
            Assert.AreEqual(0.64, CutPatternMath.ObliqueSpacing(0.64, 0.0, s), 1e-9);
            // 60°：d／sqrt(sin²θ／s²＋cos²θ)＝0.64／6.637≈0.0964
            Assert.AreEqual(0.0964, CutPatternMath.ObliqueSpacing(0.64, 60.0, s), 5e-4);
            Assert.AreEqual(0.64, CutPatternMath.ObliqueSpacing(0.64, 60.0, 1.0), 1e-9);
        }

        // ---------------- 植栽 Radius／Trunk Radius ----------------
        private static CanopyParam P(string name, string scope, double v, bool isLength = true)
        {
            return new CanopyParam { Name = name, Scope = scope, IsLength = isLength, Value = v };
        }

        [Test]
        public void PickLengthByName_ExactNameOnly_RadiusIsNotTrunkRadius()
        {
            var ps = new List<CanopyParam> { P("Trunk Radius", "type", 0.25), P("Radius", "type", 8.0) };
            Assert.AreEqual(8.0, CanopyMath.PickLengthByName(ps, "Radius").Value, 1e-12);
            Assert.AreEqual(0.25, CanopyMath.PickLengthByName(ps, "Trunk Radius").Value, 1e-12);
        }

        [Test]
        public void PickLengthByName_InstanceBeatsType_CaseInsensitive()
        {
            var ps = new List<CanopyParam> { P("radius", "type", 8.0), P("Radius", "instance", 9.5) };
            Assert.AreEqual(9.5, CanopyMath.PickLengthByName(ps, " RADIUS ").Value, 1e-12);
        }

        [Test]
        public void PickLengthByName_NotLengthOrMissing_ReturnsNull()
        {
            var ps = new List<CanopyParam> { P("Radius", "type", 3.0, false) };
            Assert.IsNull(CanopyMath.PickLengthByName(ps, "Radius"));
            Assert.IsNull(CanopyMath.PickLengthByName(ps, "Trunk Radius"));
            Assert.IsNull(CanopyMath.PickLengthByName(null, "Radius"));
            Assert.IsNull(CanopyMath.PickLengthByName(ps, ""));
        }

        [Test]
        public void CanopyRec_ToJObject_HasRadiusTrunkRadiusAndBboxCenter()
        {
            var c = new CanopyRec { Bbox3d = new[] { 10.0, 20.0, 0.0, 14.0, 26.0, 18.0 }, Family = "RPC Tree", Type = "Maple" };
            c.Params.Add(P("Radius", "type", 8.0));
            c.Params.Add(P("Trunk Radius", "type", 0.4));
            var o = c.ToJObject();
            Assert.AreEqual(8.0, (double)o["radiusFt"], 1e-9);
            Assert.AreEqual(0.4, (double)o["trunkRadiusFt"], 1e-9);
            Assert.AreEqual(12.0, (double)o["bboxCenterXy"][0], 1e-9);
            Assert.AreEqual(23.0, (double)o["bboxCenterXy"][1], 1e-9);
        }

        [Test]
        public void CanopyRec_ToJObject_NoRadiusParams_NullsNotMissing()
        {
            var c = new CanopyRec { Bbox3d = new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 } };
            var o = c.ToJObject();
            Assert.IsTrue(o["radiusFt"].Type == JTokenType.Null);
            Assert.IsTrue(o["trunkRadiusFt"].Type == JTokenType.Null);
        }
    }
}
