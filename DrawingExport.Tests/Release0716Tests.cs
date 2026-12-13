using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.16：export_view_2d viewRangeOverride 的純函式（參數解析、合法性檢查、改完讀回比對、RollBack 後還原比對）。
    /// Revit API 層（TransactionGroup 暫改＋RollBack、讀回）的行為單元測試蓋不到，要部署後跑 run_view_range.ps1＋check_view_range.py。
    /// </summary>
    [TestFixture]
    public class Release0716Tests
    {
        private static readonly string[] Names = { "top", "cut", "bottom", "viewDepth" };

        /// <summary>Snowdon 平面的典型值：GenLevel 標高 8.0833 ft；top +7.0、cut +4.0、bottom 0、viewDepth 0（Bottom＝Depth）。</summary>
        private static ViewRangeRec MakeRange(double top = 7, double cut = 4, double bottom = 0, double depth = 0, double genElev = 8.0833, long gen = 100)
        {
            var vr = new ViewRangeRec { GenLevelId = gen, GenLevelName = "L2", GenLevelElevFt = genElev };
            var offs = new[] { top, cut, bottom, depth };
            for (int i = 0; i < 4; i++)
                vr.Planes.Add(new PlaneRec { Name = Names[i], Mode = "level", LevelId = gen, LevelName = "L2", LevelElevFt = genElev, OffsetFt = offs[i], HasAbs = true, AbsFt = genElev + offs[i] });
            return vr;
        }

        // ---------------- Parse ----------------
        [Test]
        public void Parse_ValidKeys_MapToPlaneOrder_AndNullMeansNoChange()
        {
            var r = ViewRangeOverrideMath.Parse(JObject.Parse("{\"cutOffsetFt\":4,\"bottomOffsetFt\":0,\"depthOffsetFt\":-4,\"topOffsetFt\":null}"));
            Assert.IsNull(r[0], "null＝不改");
            Assert.AreEqual(4.0, r[1]);
            Assert.AreEqual(0.0, r[2]);
            Assert.AreEqual(-4.0, r[3]);
        }

        [Test]
        public void Parse_UnknownKey_Throws_NotSilent()
        {
            var ex = Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{\"cutOffset\":4}")));
            StringAssert.Contains("cutOffset", ex.Message);
            StringAssert.Contains("cutOffsetFt", ex.Message, "錯誤訊息要列出可用的鍵");
        }

        [Test]
        public void Parse_NonNumber_Empty_AndAbsurdValues_Throw()
        {
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{\"cutOffsetFt\":\"4\"}")), "字串不是數字");
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{}")), "一個鍵都沒有");
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{\"topOffsetFt\":null}")), "只有 null＝等於沒給");
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(JObject.Parse("{\"cutOffsetFt\":1e9}")), "超過 ±1000 ft");
            Assert.Throws<ArgumentException>(() => ViewRangeOverrideMath.Parse(null));
        }

        // ---------------- CurrentRelative ----------------
        [Test]
        public void CurrentRelative_IsAbsMinusGenElevation_AndUnlimitedIsNull()
        {
            var vr = MakeRange(7, 4, 0, -3);
            vr.Planes[0].HasAbs = false; vr.Planes[0].Mode = "unlimited";      // top unlimited
            var cur = ViewRangeOverrideMath.CurrentRelative(vr);
            Assert.IsNull(cur[0]);
            Assert.AreEqual(4.0, cur[1].Value, 1e-9);
            Assert.AreEqual(0.0, cur[2].Value, 1e-9);
            Assert.AreEqual(-3.0, cur[3].Value, 1e-9);
        }

        // ---------------- Validate ----------------
        [Test]
        public void Validate_Snowdon_Bottom0Depth_Minus4_IsLegal()
        {
            // verify_0.7.16 的案例：L2 view 1350631，bottomOffsetFt 0、depthOffsetFt −4（現值 bottom 0、depth 0）
            double?[] eff;
            var req = new double?[] { null, null, 0.0, -4.0 };
            Assert.IsNull(ViewRangeOverrideMath.Validate(req, ViewRangeOverrideMath.CurrentRelative(MakeRange()), out eff));
            Assert.AreEqual(7.0, eff[0].Value, 1e-9, "沒要求的平面沿用現值");
            Assert.AreEqual(-4.0, eff[3].Value, 1e-9);
        }

        [Test]
        public void Validate_EqualHeightsAreLegal_BottomEqualsDepth()
        {
            double?[] eff;
            Assert.IsNull(ViewRangeOverrideMath.Validate(new double?[] { null, 4.0, 0.0, 0.0 }, ViewRangeOverrideMath.CurrentRelative(MakeRange()), out eff));
        }

        [Test]
        public void Validate_DepthAboveBottom_Error_NamesBothPlanes()
        {
            double?[] eff;
            var msg = ViewRangeOverrideMath.Validate(new double?[] { null, null, 0.0, 2.0 }, ViewRangeOverrideMath.CurrentRelative(MakeRange()), out eff);
            Assert.IsNotNull(msg);
            StringAssert.Contains("viewDepth", msg);
            StringAssert.Contains("bottom", msg);
            StringAssert.Contains("未改文件", msg);
        }

        [Test]
        public void Validate_BottomAboveCut_Error()
        {
            double?[] eff;
            var msg = ViewRangeOverrideMath.Validate(new double?[] { null, 4.0, 5.0, null }, ViewRangeOverrideMath.CurrentRelative(MakeRange()), out eff);
            Assert.IsNotNull(msg);
            StringAssert.Contains("bottom", msg);
            StringAssert.Contains("cut", msg);
        }

        [Test]
        public void Validate_CutAboveTop_Error_FromCurrentValue()
        {
            double?[] eff;
            // 只要求 cut＝9，top 現值 7 → cut 高於（沒要求的）top 現值
            var msg = ViewRangeOverrideMath.Validate(new double?[] { null, 9.0, null, null }, ViewRangeOverrideMath.CurrentRelative(MakeRange()), out eff);
            Assert.IsNotNull(msg);
            StringAssert.Contains("現值", msg, "要說明比較對象是沒要求的平面的現值");
        }

        [Test]
        public void Validate_UnlimitedOrUnreadablePlanes_AreSkipped_NotBlocking()
        {
            var vr = MakeRange();
            vr.Planes[0].HasAbs = false; vr.Planes[0].Mode = "unlimited";      // top unlimited：不參與檢查
            double?[] eff;
            Assert.IsNull(ViewRangeOverrideMath.Validate(new double?[] { null, 100.0, null, null }, ViewRangeOverrideMath.CurrentRelative(vr), out eff), "top 是 unlimited，cut 抬多高都不違反");
            Assert.IsNull(eff[0]);
        }

        [Test]
        public void Validate_Chain_SkipsNullMiddle_ButStillChecksEnds()
        {
            // 中間的 cut、bottom 都沒值（unlimited），top 與 depth 仍要滿足 top ≥ depth
            var cur = new double?[] { null, null, null, null };
            double?[] eff;
            Assert.IsNull(ViewRangeOverrideMath.Validate(new double?[] { 3.0, null, null, -1.0 }, cur, out eff));
            Assert.IsNotNull(ViewRangeOverrideMath.Validate(new double?[] { -2.0, null, null, -1.0 }, cur, out eff), "top −2 低於 depth −1");
        }

        // ---------------- Mismatches ----------------
        [Test]
        public void Mismatches_Empty_WhenRequestedPlanesAreGenLevelPlusOffset()
        {
            var after = MakeRange(7, 4, 0, -4);
            Assert.AreEqual(0, ViewRangeOverrideMath.Mismatches(after, new double?[] { null, 4.0, 0.0, -4.0 }).Count);
        }

        [Test]
        public void Mismatches_ReportsWrongOffset_WrongLevelAndWrongMode()
        {
            var after = MakeRange(7, 4, 0, -3.5);
            after.Planes[1].LevelId = 999;                                  // cut 參照別的樓層
            after.Planes[2].Mode = "levelBelow";                            // bottom 不是 level 模式
            var bad = ViewRangeOverrideMath.Mismatches(after, new double?[] { null, 4.0, 0.0, -4.0 });
            Assert.AreEqual(3, bad.Count);
            Assert.IsTrue(bad.Any(x => x.StartsWith("cut")));
            Assert.IsTrue(bad.Any(x => x.StartsWith("bottom")));
            Assert.IsTrue(bad.Any(x => x.StartsWith("viewDepth") && x.Contains("-3.5")));
        }

        [Test]
        public void Mismatches_NullAfter_IsAFailure()
        {
            Assert.AreEqual(1, ViewRangeOverrideMath.Mismatches(null, new double?[] { null, 4.0, null, null }).Count);
        }

        // ---------------- Same（RollBack 後還原核對） ----------------
        [Test]
        public void Same_IdenticalRanges_True()
        {
            string diff;
            Assert.IsTrue(ViewRangeOverrideMath.Same(MakeRange(), MakeRange(), out diff));
            Assert.IsNull(diff);
        }

        [Test]
        public void Same_DetectsNotRestored_OffsetModeLevelAndGenLevel()
        {
            string diff;
            Assert.IsFalse(ViewRangeOverrideMath.Same(MakeRange(), MakeRange(depth: -4), out diff));
            StringAssert.Contains("viewDepth", diff);

            var m = MakeRange(); m.Planes[2].Mode = "levelBelow";
            Assert.IsFalse(ViewRangeOverrideMath.Same(MakeRange(), m, out diff));
            StringAssert.Contains("模式", diff);

            var l = MakeRange(); l.Planes[1].LevelId = 7;
            Assert.IsFalse(ViewRangeOverrideMath.Same(MakeRange(), l, out diff));
            StringAssert.Contains("參照樓層", diff);

            Assert.IsFalse(ViewRangeOverrideMath.Same(MakeRange(), MakeRange(gen: 101), out diff));
            StringAssert.Contains("GenLevel", diff);
        }

        [Test]
        public void Same_TinyFloatNoise_IsStillSame_ButTenthOfAMillimeterIsNot()
        {
            string diff;
            Assert.IsTrue(ViewRangeOverrideMath.Same(MakeRange(), MakeRange(cut: 4.0 + 1e-9), out diff));
            Assert.IsFalse(ViewRangeOverrideMath.Same(MakeRange(), MakeRange(cut: 4.0 + 1e-3), out diff));
        }

        [Test]
        public void Same_NullHandling()
        {
            string diff;
            Assert.IsTrue(ViewRangeOverrideMath.Same(null, null, out diff));
            Assert.IsFalse(ViewRangeOverrideMath.Same(MakeRange(), null, out diff));
            Assert.IsNotNull(diff);
        }

        // ---------------- 輸出（view.viewRange＝匯出當下、viewRangeOriginal＝改之前） ----------------
        [Test]
        public void JsonOutput_HasViewRangeOriginalAndOverrideBlock()
        {
            var d = new DrawingData();
            d.View = new ViewInfo { Id = 1, Name = "x", ViewType = "FloorPlan" };
            d.View.ViewRange = MakeRange(7, 4, 0, -4);                       // 匯出當下
            d.View.ViewRangeOriginal = MakeRange(7, 4, 0, 0);                // 改之前
            d.View.ViewRangeOverride = new ViewRangeOverrideRec { Applied = true, Restored = true, RequestedOffsetFt = new double?[] { null, null, 0.0, -4.0 } };
            d.View.RolledBack = true;
            string json;
            using (var sw = new System.IO.StringWriter()) { DrawingJsonWriter.Write(d, sw); json = sw.ToString(); }
            var v = JObject.Parse(json)["view"];
            Assert.AreEqual(-4.0, (double)v["viewRange"]["viewDepth"]["offsetFt"], 1e-9, "viewRange＝匯出當下的值");
            Assert.AreEqual(0.0, (double)v["viewRangeOriginal"]["viewDepth"]["offsetFt"], 1e-9, "viewRangeOriginal＝改之前");
            Assert.AreEqual(-4.0, (double)v["viewRangeOverride"]["requestedOffsetFt"]["viewDepth"], 1e-9);
            Assert.IsNull(v["viewRangeOverride"]["requestedOffsetFt"]["top"], "沒要求的平面不寫");
            Assert.IsTrue((bool)v["viewRangeOverride"]["viewRangeRestored"]);
            Assert.IsTrue((bool)v["rolledBack"]);
        }
    }
}
