using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RevitMCP.Core.ViewSync;

namespace RevitMCP.Tests.ViewSync
{
    /// <summary>docs/REVIT_LINK.md §8（ADR D-055）：結構指紋、門檻、提醒判定、白話文字。純函式，不需要 Revit。</summary>
    [TestFixture]
    public class StructureFingerprintTests
    {
        private static readonly StructureWarnRules Defaults = StructureWarnRules.Resolve(null, null);

        private static JObject Wall(double[] center = null, double[] size = null, string type = "外牆-200", string level = "3F", string category = "牆")
        {
            return StructureFingerprint.BuildElement(category, type, level, center ?? new double[] { 1000, 2000, 3000 }, size ?? new double[] { 4200, 200, 3000 });
        }

        private static List<StructureChange> Compare(JObject stored, JObject current, StructureWarnRules rules = null)
        {
            return StructureFingerprint.CompareElement("uid-1", stored, current, rules ?? Defaults);
        }

        // ------------------------------------------------------------ 規則

        [Test]
        public void Rules_Defaults_MatchSpec()
        {
            Assert.That(Defaults.WarnMode, Is.EqualTo("structural"));
            Assert.That(Defaults.MoveToleranceMm, Is.EqualTo(100));
            Assert.That(Defaults.SizeToleranceMm, Is.EqualTo(50));
            Assert.That(Defaults.SizeTolerancePercent, Is.EqualTo(10));
            Assert.That(Defaults.WarnTypeChange && Defaults.WarnLevelChange && Defaults.WarnDeleted && Defaults.WarnViewChange, Is.True);
            Assert.That(Defaults.WarnViewRename, Is.False);
            Assert.That(Defaults.WarnModeSpecified, Is.False);
        }

        [Test]
        public void Rules_RequestOverridesFile_FileOverridesDefault()
        {
            var file = JObject.Parse("{\"moveToleranceMm\": 300, \"warnViewRename\": true, \"sizeToleranceMm\": 80}");
            var request = JObject.Parse("{\"moveToleranceMm\": 20, \"warnMode\": \"every_save\"}");
            var rules = StructureWarnRules.Resolve(file, request);
            Assert.That(rules.MoveToleranceMm, Is.EqualTo(20));
            Assert.That(rules.SizeToleranceMm, Is.EqualTo(80));
            Assert.That(rules.WarnViewRename, Is.True);
            Assert.That(rules.WarnMode, Is.EqualTo("every_save"));
            Assert.That(rules.WarnModeSpecified, Is.True);
        }

        [Test]
        public void Rules_BadValues_AreIgnored()
        {
            var request = JObject.Parse("{\"moveToleranceMm\": -5, \"sizeTolerancePercent\": 5000, \"warnMode\": \"always\", \"warnDeleted\": \"yes\", \"warnTypeChange\": 1}");
            var rules = StructureWarnRules.Resolve(null, request);
            Assert.That(rules.MoveToleranceMm, Is.EqualTo(100));
            Assert.That(rules.SizeTolerancePercent, Is.EqualTo(10));
            Assert.That(rules.WarnMode, Is.EqualTo("structural"));
            Assert.That(rules.WarnModeSpecified, Is.False, "未知模式不算有指定");
            Assert.That(rules.WarnDeleted, Is.True);
            Assert.That(rules.WarnTypeChange, Is.True);
        }

        [Test]
        public void Rules_FileModeIsNotCountedAsRequestSpecified()
        {
            var rules = StructureWarnRules.Resolve(JObject.Parse("{\"warnMode\":\"off\"}"), null);
            Assert.That(rules.WarnMode, Is.EqualTo("off"));
            Assert.That(rules.WarnModeSpecified, Is.False);
        }

        // ------------------------------------------------------------ 指紋

        [Test]
        public void BuildElement_RoundsToIntegerMm_AndOmitsMissing()
        {
            var fp = StructureFingerprint.BuildElement("牆", null, null, new[] { 1000.4, 2000.6, 3000.0 }, null);
            Assert.That((int)fp["v"], Is.EqualTo(1));
            Assert.That(fp["center"].Select(t => (long)t).ToArray(), Is.EqualTo(new long[] { 1000, 2001, 3000 }));
            Assert.That(fp["typeName"], Is.Null);
            Assert.That(fp["levelName"], Is.Null);
            Assert.That(fp["size"], Is.Null);
        }

        [Test]
        public void BuildElement_NaNCenter_IsOmitted()
        {
            var fp = StructureFingerprint.BuildElement("牆", "A", "1F", new[] { double.NaN, 0, 0 }, null);
            Assert.That(fp["center"], Is.Null);
        }

        [Test]
        public void BuildElement_LongNames_AreTrimmed_AndStaySmall()
        {
            var fp = StructureFingerprint.BuildElement(new string('a', 500), new string('b', 500), new string('c', 500), new double[] { 1, 2, 3 }, new double[] { 4, 5, 6 });
            Assert.That(StructureFingerprint.Accept(fp), Is.Not.Null);
            Assert.That(((string)fp["typeName"]).Length, Is.EqualTo(120));
        }

        [Test]
        public void Accept_RejectsNonObject_AndOversized()
        {
            Assert.That(StructureFingerprint.Accept(null), Is.Null);
            Assert.That(StructureFingerprint.Accept(new JArray(1, 2)), Is.Null);
            Assert.That(StructureFingerprint.Accept(new JValue("x")), Is.Null);
            var big = new JObject { ["x"] = new string('z', 3000) };
            Assert.That(StructureFingerprint.Accept(big), Is.Null);
            Assert.That(StructureFingerprint.Accept(Wall()), Is.Not.Null);
        }

        [Test]
        public void BuildView_OmitsCropWhenNotActive()
        {
            var fp = StructureFingerprint.BuildView("3F 平面圖", "FloorPlan", "3F", null, null);
            Assert.That(fp["cropCenter"], Is.Null);
            Assert.That((string)fp["name"], Is.EqualTo("3F 平面圖"));
        }

        // ------------------------------------------------------------ 元件比對：沒變

        [Test]
        public void Element_Identical_NoChanges()
        {
            Assert.That(Compare(Wall(), Wall()), Is.Empty);
        }

        // ------------------------------------------------------------ 位置門檻邊界

        [Test]
        public void Moved_ExactlyAtTolerance_NoWarn()
        {
            var moved = Wall(center: new double[] { 1100, 2000, 3000 }); // 剛好 100 mm
            Assert.That(Compare(Wall(), moved), Is.Empty);
        }

        [Test]
        public void Moved_JustOverTolerance_Warns()
        {
            var moved = Wall(center: new double[] { 1101, 2000, 3000 });
            var changes = Compare(Wall(), moved);
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "moved" }));
        }

        [Test]
        public void Moved_UsesThreeDimensionalDistance()
        {
            // 每軸 70 mm，直線距離 ≈ 121 mm > 100
            var moved = Wall(center: new double[] { 1070, 2070, 3070 });
            Assert.That(Compare(Wall(), moved).Select(c => c.Kind), Does.Contain("moved"));
        }

        [Test]
        public void Moved_RespectsCustomTolerance()
        {
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"moveToleranceMm\": 500}"));
            Assert.That(Compare(Wall(), Wall(center: new double[] { 1400, 2000, 3000 }), rules), Is.Empty);
            Assert.That(Compare(Wall(), Wall(center: new double[] { 1600, 2000, 3000 }), rules), Has.Count.EqualTo(1));
        }

        [Test]
        public void Moved_Text_IsPlainChinese_WithDirections()
        {
            var changes = Compare(Wall(), Wall(center: new double[] { 1300, 2180, 3000 }));
            Assert.That(changes[0].Text, Is.EqualTo("牆「外牆-200」位置移動了約 35 公分（往東約 30 公分、往北約 18 公分，依專案座標）。"));
        }

        [Test]
        public void Moved_Text_OverOneMeter_UsesMeters_AndWestSouthDown()
        {
            var changes = Compare(Wall(), Wall(center: new double[] { -200, 800, 2000 }));
            Assert.That(changes[0].Text, Does.Contain("公尺"));
            Assert.That(changes[0].Text, Does.Contain("往西約"));
            Assert.That(changes[0].Text, Does.Contain("往南約"));
            Assert.That(changes[0].Text, Does.Contain("往下約"));
        }

        [Test]
        public void Moved_NoCenterOnEitherSide_IsSkipped()
        {
            var noCenter = StructureFingerprint.BuildElement("牆", "外牆-200", "3F", null, null);
            Assert.That(Compare(noCenter, Wall()), Is.Empty);
            Assert.That(Compare(Wall(), noCenter), Is.Empty);
        }

        // ------------------------------------------------------------ 大小

        [Test]
        public void Resized_WithinAbsoluteAndPercentTolerance_NoWarn()
        {
            // 4200 → 4600：差 400 > 50，但 10% × 4200 = 420，400 ≤ 420 → 不提醒
            Assert.That(Compare(Wall(), Wall(size: new double[] { 4600, 200, 3000 })), Is.Empty);
        }

        [Test]
        public void Resized_OverPercentTolerance_Warns_WithAxisAndMeters()
        {
            var changes = Compare(Wall(), Wall(size: new double[] { 5000, 200, 3000 }));
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "resized" }));
            Assert.That(changes[0].Text, Is.EqualTo("牆「外牆-200」大小改變（東西向 4.20 公尺→5.00 公尺）。"));
        }

        [Test]
        public void Resized_SmallElement_UsesAbsoluteFloor()
        {
            // 200 → 240：差 40 ≤ 50（絕對門檻地板）→ 不提醒；200 → 260：差 60 > max(50, 20) → 提醒
            Assert.That(Compare(Wall(), Wall(size: new double[] { 4200, 240, 3000 })), Is.Empty);
            Assert.That(Compare(Wall(), Wall(size: new double[] { 4200, 260, 3000 })).Select(c => c.Kind), Is.EqualTo(new[] { "resized" }));
        }

        // ------------------------------------------------------------ 類型／樓層／刪除

        [Test]
        public void TypeChanged_Warns_WhenEnabled_AndNotWhenDisabled()
        {
            var changes = Compare(Wall(), Wall(type: "外牆-300"));
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "type_changed" }));
            Assert.That(changes[0].Text, Does.Contain("外牆-200").And.Contain("外牆-300"));
            var off = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnTypeChange\": false}"));
            Assert.That(Compare(Wall(), Wall(type: "外牆-300"), off), Is.Empty);
        }

        [Test]
        public void CategoryChanged_ReportedAsTypeChanged()
        {
            var changes = Compare(Wall(), Wall(category: "結構柱"));
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "type_changed" }));
            Assert.That(changes[0].Text, Does.Contain("類別"));
        }

        [Test]
        public void LevelChanged_Warns_AndHonorsSwitch()
        {
            var changes = Compare(Wall(), Wall(level: "4F"));
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "level_changed" }));
            Assert.That(changes[0].Text, Does.Contain("3F").And.Contain("4F"));
            var off = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnLevelChange\": false}"));
            Assert.That(Compare(Wall(), Wall(level: "4F"), off), Is.Empty);
        }

        [Test]
        public void Deleted_Warns_AndHonorsSwitch()
        {
            var changes = Compare(Wall(), null);
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "deleted" }));
            Assert.That(changes[0].Text, Is.EqualTo("牆「外牆-200」已經被刪除了。"));
            var off = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnDeleted\": false}"));
            Assert.That(Compare(Wall(), null, off), Is.Empty);
        }

        [Test]
        public void Compare_WithoutStoredFingerprint_ReturnsNothing()
        {
            Assert.That(Compare(null, Wall()), Is.Empty);
            Assert.That(Compare(null, null), Is.Empty);
        }

        [Test]
        public void SeveralChanges_AreAllListed()
        {
            var changes = Compare(Wall(), Wall(center: new double[] { 2000, 2000, 3000 }, type: "外牆-300", level: "4F"));
            Assert.That(changes.Select(c => c.Kind), Is.EquivalentTo(new[] { "type_changed", "level_changed", "moved" }));
        }

        // ------------------------------------------------------------ 視圖

        private static JObject View(string name = "3F 平面圖", string type = "FloorPlan", string level = "3F", double[] center = null, double[] size = null)
        {
            return StructureFingerprint.BuildView(name, type, level, center, size);
        }

        private static List<StructureChange> CompareView(JObject stored, JObject current, StructureWarnRules rules = null)
        {
            return StructureFingerprint.CompareView("view-1", stored, current, rules ?? Defaults);
        }

        [Test]
        public void View_Identical_NoChanges()
        {
            var crop = new double[] { 0, 0, 0 };
            var size = new double[] { 30000, 20000, 0 };
            Assert.That(CompareView(View(center: crop, size: size), View(center: crop, size: size)), Is.Empty);
        }

        [Test]
        public void View_Rename_NotWarnedByDefault_ButWarnedWhenEnabled()
        {
            Assert.That(CompareView(View(), View(name: "3F 平面圖 A")), Is.Empty);
            var on = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnViewRename\": true}"));
            var changes = CompareView(View(), View(name: "3F 平面圖 A"), on);
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "view_renamed" }));
        }

        [Test]
        public void View_TypeAndLevelChange_Warn()
        {
            var changes = CompareView(View(), View(type: "CeilingPlan", level: "4F"));
            Assert.That(changes.Select(c => c.Kind), Is.EquivalentTo(new[] { "view_type_changed", "view_level_changed" }));
        }

        [Test]
        public void View_Deleted_Warns()
        {
            var changes = CompareView(View(), null);
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "view_deleted" }));
            Assert.That(changes[0].Text, Is.EqualTo("視圖「3F 平面圖」已經被刪除了。"));
        }

        [Test]
        public void View_CropMoved_OverTolerance_Warns_UnderTolerance_NoWarn()
        {
            var size = new double[] { 30000, 20000, 0 };
            var stored = View(center: new double[] { 0, 0, 0 }, size: size);
            Assert.That(CompareView(stored, View(center: new double[] { 90, 0, 0 }, size: size)), Is.Empty);
            var changes = CompareView(stored, View(center: new double[] { 1200, 0, 0 }, size: size));
            Assert.That(changes.Select(c => c.Kind), Is.EqualTo(new[] { "view_cropped" }));
            Assert.That(changes[0].Text, Does.Contain("1.20 公尺"));
        }

        [Test]
        public void View_CropToggled_Warns()
        {
            var withCrop = View(center: new double[] { 0, 0, 0 }, size: new double[] { 30000, 20000, 0 });
            Assert.That(CompareView(View(), withCrop).Select(c => c.Kind), Is.EqualTo(new[] { "view_cropped" }));
            Assert.That(CompareView(withCrop, View()).Select(c => c.Kind), Is.EqualTo(new[] { "view_cropped" }));
        }

        [Test]
        public void View_ChangeSwitch_TurnsOffTypeLevelCrop_ButNotDeleted()
        {
            var off = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnViewChange\": false}"));
            Assert.That(CompareView(View(), View(type: "Section", level: "9F"), off), Is.Empty);
            Assert.That(CompareView(View(), null, off), Has.Count.EqualTo(1));
        }

        // ------------------------------------------------------------ 判定（warnMode）

        private static List<StructureChange> OneChange()
        {
            return new List<StructureChange> { new StructureChange { Target = "element", UniqueId = "u", Kind = "moved", Text = "x" } };
        }

        [Test]
        public void Decide_EverySave_FollowsRevision_NotStructure()
        {
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnMode\":\"every_save\"}"));
            Assert.That(StructureFingerprint.Decide(rules, true, true, new List<StructureChange>()).Differs, Is.True);
            Assert.That(StructureFingerprint.Decide(rules, true, false, OneChange()).Differs, Is.False);
            Assert.That(StructureFingerprint.Decide(rules, false, null, null).Differs, Is.Null);
            Assert.That(StructureFingerprint.Decide(rules, true, true, null).Compared, Is.False);
        }

        [Test]
        public void Decide_Structural_SavingTenTimes_DoesNotWarn()
        {
            // 使用者情境：存了十次檔（版次不同）但元件沒動 → 不提醒
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnMode\":\"structural\"}"));
            var decision = StructureFingerprint.Decide(rules, true, true, new List<StructureChange>());
            Assert.That(decision.Differs, Is.False);
            Assert.That(decision.Compared, Is.True);
        }

        [Test]
        public void Decide_Structural_WithChange_Warns()
        {
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnMode\":\"structural\"}"));
            var decision = StructureFingerprint.Decide(rules, true, false, OneChange());
            Assert.That(decision.Differs, Is.True);
            Assert.That(decision.Changes, Has.Count.EqualTo(1));
        }

        [Test]
        public void Decide_Structural_OldLinkWithoutFingerprint_ReturnsNull()
        {
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnMode\":\"structural\"}"));
            var decision = StructureFingerprint.Decide(rules, false, true, new List<StructureChange>());
            Assert.That(decision.Differs, Is.Null);
            Assert.That(decision.Compared, Is.False);
        }

        [Test]
        public void Decide_Off_AlwaysNull()
        {
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnMode\":\"off\"}"));
            Assert.That(StructureFingerprint.Decide(rules, true, true, OneChange()).Differs, Is.Null);
        }

        [Test]
        public void Decide_ModeNotSpecified_WithFingerprints_ActsStructural()
        {
            var decision = StructureFingerprint.Decide(Defaults, true, true, new List<StructureChange>());
            Assert.That(decision.Differs, Is.False);
            Assert.That(decision.Compared, Is.True);
        }

        [Test]
        public void Decide_ModeNotSpecified_NoFingerprints_KeepsLegacyBehavior()
        {
            Assert.That(StructureFingerprint.Decide(Defaults, false, true, null).Differs, Is.True);
            Assert.That(StructureFingerprint.Decide(Defaults, false, false, null).Differs, Is.False);
            Assert.That(StructureFingerprint.Decide(Defaults, false, null, null).Differs, Is.Null);
        }

        [Test]
        public void Decide_CapsChangesAtTwenty()
        {
            var many = Enumerable.Range(0, 35).Select(i => new StructureChange { Target = "element", UniqueId = "u" + i, Kind = "moved", Text = "t" }).ToList();
            var rules = StructureWarnRules.Resolve(null, JObject.Parse("{\"warnMode\":\"structural\"}"));
            var decision = StructureFingerprint.Decide(rules, true, false, many);
            Assert.That(decision.Changes, Has.Count.EqualTo(20));
            Assert.That(decision.Differs, Is.True);
        }

        // ------------------------------------------------------------ 白話格式

        [TestCase(0, "不到 1 公分")]
        [TestCase(9.9, "不到 1 公分")]
        [TestCase(10, "1 公分")]
        [TestCase(349, "35 公分")]
        [TestCase(999, "100 公分")]
        [TestCase(1000, "1.00 公尺")]
        [TestCase(1234, "1.23 公尺")]
        [TestCase(-1500, "1.50 公尺")]
        public void FormatDistance_PlainChinese(double mm, string expected)
        {
            Assert.That(StructureFingerprint.FormatDistance(mm), Is.EqualTo(expected));
        }

        [Test]
        public void DescribeDirection_OmitsAxesUnderTenMm_AndEmptyWhenNone()
        {
            Assert.That(StructureFingerprint.DescribeDirection(new double[] { 5, -5, 9 }), Is.EqualTo(""));
            Assert.That(StructureFingerprint.DescribeDirection(new double[] { 300, 5, 0 }), Is.EqualTo("（往東約 30 公分，依專案座標）"));
        }

        [Test]
        public void FeetToMillimeters_Rounds()
        {
            Assert.That(StructureFingerprint.FeetToMillimeters(1.0), Is.EqualTo(305));
            Assert.That(StructureFingerprint.FeetToMillimeters(0), Is.EqualTo(0));
        }
    }
}
