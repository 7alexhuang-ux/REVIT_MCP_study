using System;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.21：柱（族群實例）Coarse 時退回材料圖樣、viewRangeOverride.planRegions、export_levels／export_view_markers 的 3D 幾何、
    /// export_view_2d fillPatterns 的 patternKey。純函式；Revit API 層（實際刪除／還原 Plan Region、Level 線）要部署後跑 verify_0.7.21.md。
    /// </summary>
    [TestFixture]
    public class Release0721Tests
    {
        // ---------------- ① Coarse：只有 HostObject 用型別粗略填充 ----------------
        [Test]
        public void UseTypeCoarseFill_HostObjectWithParameter_True()
        {
            Assert.IsTrue(CutPatternMath.UseTypeCoarseFill(true, true));
        }

        [Test]
        public void UseTypeCoarseFill_FamilyInstanceColumnWithParameter_FallsBackToMaterial()
        {
            // L3 柱 1275855 等：型別有 Coarse Scale Fill 參數、但不是 HostObjAttributes → 退回材料圖樣
            Assert.IsFalse(CutPatternMath.UseTypeCoarseFill(true, false));
        }

        [Test]
        public void UseTypeCoarseFill_NoParameter_False()
        {
            Assert.IsFalse(CutPatternMath.UseTypeCoarseFill(false, true));
            Assert.IsFalse(CutPatternMath.UseTypeCoarseFill(false, false));
        }

        [Test]
        public void Column_CoarseFallsBackToMaterialSand_ResolveSlotGivesMaterialPattern()
        {
            // 柱：Coarse 但退回材料（Gypsum Wall Board → Sand 圖樣 21875）；沒有覆寫
            var material = new CutSlot { Pattern = 21875, Color = "#000000", Source = "materialCut" };
            var r = CutPatternMath.ResolveSlot(null, null, null, material);
            Assert.AreEqual(21875, r.Pattern);
            Assert.AreEqual("materialCut", r.Source);
            // 對照 0.7.20（Coarse 型別沒設圖樣＝rFg null）：沒有圖樣
            Assert.IsNull(CutPatternMath.ResolveSlot(null, null, null, null));
        }

        // ---------------- ② viewRangeOverride.planRegions ----------------
        [Test]
        public void ParsePlanRegions_DefaultIsIgnore()
        {
            Assert.AreEqual("ignore", ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"depthOffsetFt\":-1}")));
            Assert.AreEqual("ignore", ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"depthOffsetFt\":-1,\"planRegions\":null}")));
        }

        [Test]
        public void ParsePlanRegions_FollowAndIgnore_CaseInsensitive()
        {
            Assert.AreEqual("follow", ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"planRegions\":\"follow\"}")));
            Assert.AreEqual("follow", ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"planRegions\":\" Follow \"}")));
            Assert.AreEqual("ignore", ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"planRegions\":\"IGNORE\"}")));
        }

        [Test]
        public void ParsePlanRegions_BadValue_Throws()
        {
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"planRegions\":\"remove\"}")));
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"planRegions\":true}")));
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.ParsePlanRegions(JObject.Parse("{\"planRegions\":1}")));
        }

        [Test]
        public void Parse_PlanRegionsKeyIsKnown_NotCountedAsOffset()
        {
            var r = ViewRangeOverrideMath.Parse(JObject.Parse("{\"depthOffsetFt\":-2,\"planRegions\":\"follow\"}"));
            Assert.AreEqual(-2.0, r[3].Value, 1e-9);
            Assert.IsFalse(r[0].HasValue); Assert.IsFalse(r[1].HasValue); Assert.IsFalse(r[2].HasValue);
        }

        [Test]
        public void Parse_PlanRegionsIgnoreAlone_StillRequiresAnOffset()
        {
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{\"planRegions\":\"ignore\"}")));
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{}")));
        }

        [Test]
        public void Parse_PlanRegionsFollowAlone_AllowedAsRegionsOnlyTest()
        {
            var r = ViewRangeOverrideMath.Parse(JObject.Parse("{\"planRegions\":\"follow\"}"));
            Assert.IsTrue(r.Length == 4 && !r[0].HasValue && !r[1].HasValue && !r[2].HasValue && !r[3].HasValue);
        }

        [Test]
        public void Parse_UnknownKeyStillThrows_MessageListsPlanRegions()
        {
            var ex = Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{\"cutOffset\":4,\"planRegions\":\"follow\"}")));
            StringAssert.Contains("planRegions", ex.Message);
        }

        [Test]
        public void SameIdSet_SameAndOrderIndependent()
        {
            string diff;
            Assert.IsTrue(ViewRangeOverrideMath.SameIdSet(new long[] { 3, 1, 2 }, new long[] { 1, 2, 3 }, out diff));
            Assert.IsNull(diff);
            Assert.IsTrue(ViewRangeOverrideMath.SameIdSet(null, new long[0], out diff));
        }

        [Test]
        public void SameIdSet_MissingRegionAfterRollback_ReportsDiff()
        {
            string diff;
            Assert.IsFalse(ViewRangeOverrideMath.SameIdSet(new long[] { 1350641, 1350650 }, new long[] { 1350650 }, out diff));
            StringAssert.Contains("缺少 1350641", diff);
            Assert.IsFalse(ViewRangeOverrideMath.SameIdSet(new long[] { 1 }, new long[] { 1, 9 }, out diff));
            StringAssert.Contains("多出 9", diff);
        }

        // ---------------- ③ export_levels：視圖 uv 的水平檢查 ----------------
        [Test]
        public void Level_IsHorizontalInView()
        {
            Assert.IsTrue(LevelMath.IsHorizontalInView(10.0, 10.0004, 1e-3));
            Assert.IsFalse(LevelMath.IsHorizontalInView(10.0, 10.5, 1e-3));
        }

        [Test]
        public void Level_ExpectedV_VerticalViewOnly()
        {
            // 剖面視圖：up＝+Z，v＝Level 高度−視圖原點高度
            Assert.AreEqual(12.5, LevelMath.ExpectedV(112.5, 100.0, 1.0).Value, 1e-9);
            // 平面視圖 up 在水平面：無法預期
            Assert.IsNull(LevelMath.ExpectedV(112.5, 100.0, 0.0));
        }

        // ---------------- ③ export_view_markers：垂直 host 的 3D 幾何 ----------------
        [Test]
        public void Point3d_VerticalSectionHost_KeepsZ()
        {
            // 垂直平面的 CropBox：local X＝世界 +X、local Y＝世界 +Z，origin 在 (10,20,5)
            var p = ViewMarkerMath.Point3d(new[] { 10.0, 20.0, 5.0 }, new[] { 1.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 1.0 }, 3.0, 2.0);
            Assert.AreEqual(13.0, p[0], 1e-9); Assert.AreEqual(20.0, p[1], 1e-9); Assert.AreEqual(7.0, p[2], 1e-9);
        }

        [Test]
        public void RectCorners3d_OrderAndZ()
        {
            var r = ViewMarkerMath.RectCorners3d(new[] { 0.0, 0.0, 0.0 }, new[] { 1.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 1.0 }, -1.0, -2.0, 4.0, 6.0);
            Assert.AreEqual(12, r.Length);
            // 左下、右下、右上、左上
            CollectionAssert.AreEqual(new[] { -1.0, 0.0, -2.0, 4.0, 0.0, -2.0, 4.0, 0.0, 6.0, -1.0, 0.0, 6.0 }, r);
        }

        [Test]
        public void RectCorners3d_PlanHostMatchesXyVersion()
        {
            // 平面 host（局部 Y＝世界 +Y）：3D 版的 XY 與 0.7.11 的 RectCorners 一致，Z＝origin.Z
            var o = new[] { 5.0, 6.0, 7.0 }; var bx = new[] { 0.0, 1.0, 0.0 }; var by = new[] { -1.0, 0.0, 0.0 };
            var xy = ViewMarkerMath.RectCorners(o[0], o[1], bx[0], bx[1], by[0], by[1], 0.0, 0.0, 2.0, 3.0);
            var xyz = ViewMarkerMath.RectCorners3d(o, bx, by, 0.0, 0.0, 2.0, 3.0);
            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(xy[2 * i], xyz[3 * i], 1e-9);
                Assert.AreEqual(xy[2 * i + 1], xyz[3 * i + 1], 1e-9);
                Assert.AreEqual(7.0, xyz[3 * i + 2], 1e-9);
            }
        }

        [Test]
        public void SectionLine3d_EndpointsAlongLocalX()
        {
            var l = ViewMarkerMath.SectionLine3d(new[] { 1.0, 2.0, 3.0 }, new[] { 0.0, 1.0, 0.0 }, new[] { 0.0, 0.0, 1.0 }, -5.0, 7.0);
            CollectionAssert.AreEqual(new[] { 1.0, -3.0, 3.0, 1.0, 9.0, 3.0 }, l);
        }

        // ---------------- ④ fillPatterns 用 patternKey 當 key ----------------
        [Test]
        public void FillPatterns_HostAndLinkWithSameId_DoNotOverwrite()
        {
            var d = new DrawingData();
            string kHost = CutPatternMath.PatternKey(748, -1), kLink = CutPatternMath.PatternKey(748, 2409046);
            d.FillPatterns[kHost] = new FillPatternRec { Id = 748, Name = "Host Sand" };
            d.FillPatterns[kLink] = new FillPatternRec { Id = 748, LinkInstanceId = 2409046, Name = "Linked Concrete" };
            Assert.AreEqual(2, d.FillPatterns.Count);
            Assert.AreEqual("Host Sand", d.FillPatterns["748"].Name);
            Assert.AreEqual("Linked Concrete", d.FillPatterns["L2409046:748"].Name);
        }

        [Test]
        public void FillResolver_CopiesPatternKeyToFills()
        {
            var d = new DrawingData();
            d.Elements.Add(new ElementRec { Index = 0, Id = 1 });
            d.Elements[0].Materials.Add(new MaterialFillRec { Id = 1, Name = "Linked", Cut = new FillStyleRec { FgPattern = 748, FgPatternKey = "L9:748", Source = "materialCut" } });
            d.Fills.Add(new FillRec { Elem = 0, Pts = new double[] { 0, 0, 1, 0, 1, 1 } });
            FillResolver.Apply(d);
            Assert.AreEqual(748, d.Fills[0].FgPattern);
            Assert.AreEqual("L9:748", d.Fills[0].FgPatternKey);
        }
    }
}
