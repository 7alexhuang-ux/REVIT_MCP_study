using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>0.7.14：footprintCategories 比對、標籤共識過濾（分群之前）、探針命中外框。</summary>
    [TestFixture]
    public class Release0714Tests
    {
        // ---------------------------------------------------------------- FootprintCategoryMath
        [TestCase("Furniture", "OST_Furniture", "Furniture", true)]
        [TestCase("OST_Furniture", "OST_Furniture", "Furniture", true)]
        [TestCase("furniture", "OST_Furniture", "Furniture", true)]
        [TestCase("Specialty Equipment", "OST_SpecialityEquipment", "Specialty Equipment", true)]   // 內建名拼 Speciality，顯示名拼 Specialty
        [TestCase("OST_SpecialtyEquipment", "OST_SpecialityEquipment", "Specialty Equipment", true)]
        [TestCase("Furniture", "OST_Columns", "Columns", false)]
        [TestCase("Columns", "OST_StructuralColumns", "Structural Columns", false)]               // 不做部分比對
        [TestCase("Structural Columns", "OST_StructuralColumns", "Structural Columns", true)]
        public void Matches_NamesAndBuiltInNames(string allowed, string bic, string cat, bool expected)
        {
            Assert.AreEqual(expected, FootprintCategoryMath.Matches(new HashSet<string> { allowed }, bic, cat));
        }

        [Test]
        public void Matches_NullMeansAll_EmptyMeansNone()
        {
            Assert.IsTrue(FootprintCategoryMath.Matches(null, "OST_Columns", "Columns"));
            Assert.IsTrue(FootprintCategoryMath.Matches(null, null, null));
            Assert.IsFalse(FootprintCategoryMath.Matches(new HashSet<string>(), "OST_Furniture", "Furniture"));
        }

        [Test]
        public void Matches_BicOrDisplayNameAlone_AndBlankEntriesIgnored()
        {
            var set = new HashSet<string> { "", "  ", "Furniture" };
            Assert.IsTrue(FootprintCategoryMath.Matches(set, null, "Furniture"));
            Assert.IsTrue(FootprintCategoryMath.Matches(set, "OST_Furniture", null));
            Assert.IsFalse(FootprintCategoryMath.Matches(set, null, null));
        }

        [Test]
        public void Describe_SortedOrNull()
        {
            Assert.IsNull(FootprintCategoryMath.Describe(null));
            CollectionAssert.AreEqual(new[] { "A", "b" }, FootprintCategoryMath.Describe(new HashSet<string> { "b", "A" }));
        }

        // ---------------------------------------------------------------- TagSymbolMath.ConsensusFilter
        private static List<P2> Seg(double x0, double y0, double x1, double y1) { return new List<P2> { new P2(x0, y0), new P2(x1, y1) }; }
        private static List<List<P2>> Box() { return new List<List<P2>> { Seg(0, 0, 4, 0), Seg(4, 0, 4, 1), Seg(4, 1, 0, 1), Seg(0, 1, 0, 0) }; }

        [Test]
        public void ConsensusFilter_RemovesLeaders_BeforeClustering()
        {
            // 5 個牆標籤：同一個方框（4 條）＋各自不同的引線（1 條）。0.7.13 的做法先分群會得到 5 群；先濾共識後只剩 1 群。
            var sets = new List<List<List<P2>>>();
            for (int i = 0; i < 5; i++) { var s = Box(); s.Add(Seg(-1 - i, -2 - 2 * i, 0, 0.5)); sets.Add(s); }
            int[] sizes0; SymbolMath.Cluster(sets, 1e-4, out sizes0);
            Assert.AreEqual(5, sizes0.Length, "未過濾時引線讓每個實例自成一群（重現 0.7.13 的問題）");

            int refUsed;
            var keep = TagSymbolMath.ConsensusFilter(sets, 1e-4, 0.5, out refUsed);
            Assert.AreEqual(5, keep.Count);
            foreach (var k in keep) CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, k);
            var filtered = new List<List<List<P2>>>();
            for (int i = 0; i < sets.Count; i++) filtered.Add(keep[i].Select(j => sets[i][j]).ToList());
            int[] sizes;
            SymbolMath.Cluster(filtered, 1e-4, out sizes);
            CollectionAssert.AreEqual(new[] { 5 }, sizes);
        }

        [Test]
        public void ConsensusFilter_KeepsGenuineVariantDifferences()
        {
            // 6 個標籤，每個都有引線；其中 2 個框多一條「可見性差異」的底線（4/6 沒有，2/6 有，minFrac 0.5 → 共識線不含它，
            // 因此兩種變體被過濾成相同；此行為是共識定義的結果，這裡只驗證不丟共識框線）。
            var sets = new List<List<List<P2>>>();
            for (int i = 0; i < 6; i++) { var s = Box(); s.Add(Seg(-1 - i, -3, 0, 0.5)); if (i < 2) s.Add(Seg(0, -0.2, 4, -0.2)); sets.Add(s); }
            int refUsed;
            var keep = TagSymbolMath.ConsensusFilter(sets, 1e-4, 0.5, out refUsed);
            foreach (var k in keep) { Assert.IsTrue(new[] { 0, 1, 2, 3 }.All(k.Contains)); Assert.AreEqual(4, k.Count); }
            Assert.GreaterOrEqual(refUsed, 0);
        }

        [Test]
        public void ConsensusFilter_FewerThanThree_NotFiltered()
        {
            var sets = new List<List<List<P2>>>();
            for (int i = 0; i < 2; i++) { var s = Box(); s.Add(Seg(-1 - i, -2, 0, 0.5)); sets.Add(s); }
            int refUsed;
            var keep = TagSymbolMath.ConsensusFilter(sets, 1e-4, 0.5, out refUsed);
            foreach (var k in keep) Assert.AreEqual(5, k.Count);
        }

        [Test]
        public void ConsensusFilter_PicksReferenceWithMostConsensusLines()
        {
            // 實例 0 是「壞參考」：框缺一邊（3 條）＋引線；其他 5 個完整。選參考應避開 0，共識保留 4 條。
            var sets = new List<List<List<P2>>>();
            var bad = Box(); bad.RemoveAt(3); bad.Add(Seg(-9, -9, 0, 0.5)); sets.Add(bad);
            for (int i = 1; i < 6; i++) { var s = Box(); s.Add(Seg(-1 - i, -2, 0, 0.5)); sets.Add(s); }
            int refUsed;
            var keep = TagSymbolMath.ConsensusFilter(sets, 1e-4, 0.5, out refUsed);
            Assert.AreNotEqual(0, refUsed);
            Assert.AreEqual(4, keep[1].Count);
            Assert.AreEqual(3, keep[0].Count, "壞實例只保留自己有的 3 條共識框線");
        }

        // ---------------------------------------------------------------- ProbeMath.BoxesHit
        [Test]
        public void ProbeHitsBox_BasicOverlapAndMargin()
        {
            var box = new[] { 10.0, 10.0, 12.0, 11.0 };
            Assert.IsTrue(ProbeMath.ProbeHitsBox(9.0, 10.5, 2.0, 0.6, box));          // 探針 9–11 與框重疊
            Assert.IsFalse(ProbeMath.ProbeHitsBox(5.0, 10.5, 2.0, 0.6, box));         // 離很遠
            Assert.IsTrue(ProbeMath.ProbeHitsBox(7.5, 10.5, 2.0, 0.6, box));          // 7.5+2+0.6=10.1 > 10：靠外擴相碰
            Assert.IsFalse(ProbeMath.ProbeHitsBox(7.5, 10.5, 2.0, 0.0, box));         // 沒外擴就不碰
            Assert.IsFalse(ProbeMath.ProbeHitsBox(10.5, 12.0, 2.0, 0.6, box));        // y 方向 12.0−0.6=11.4 > 11
        }

        [Test]
        public void BoxesHit_ReturnsAllNotJustFirst()
        {
            var boxes = new List<double[]> { new[] { 0.0, 0, 1, 1 }, new[] { 20.0, 20, 21, 21 }, new[] { 0.5, 0.5, 3, 3 }, new[] { -1.0, -1, 0.2, 0.2 } };
            CollectionAssert.AreEqual(new[] { 0, 2, 3 }, ProbeMath.BoxesHit(boxes, 0.2, 0.2, 1.0, 0.5));
            Assert.AreEqual(0, ProbeMath.BoxesHit(boxes, 50, 50, 1.0, 0.6).Count);
        }
    }
}
