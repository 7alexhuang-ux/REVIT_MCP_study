using System;
using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    [TestFixture]
    public class TagSymbolMathTests
    {
        private static List<P2> Diamond(double cx, double cy, double r)
        {
            return new List<P2> { new P2(cx + r, cy), new P2(cx, cy + r), new P2(cx - r, cy), new P2(cx, cy - r), new P2(cx + r, cy) };
        }

        [Test]
        public void ToLocal_FromLocal_RoundTrip()
        {
            double lu, lv; var p = TagSymbolMath.ToLocal(12.5, -3.25, 10, -4, 0.7);
            lu = p.X; lv = p.Y;
            var back = TagSymbolMath.FromLocal(lu, lv, 10, -4, 0.7);
            Assert.AreEqual(12.5, back.X, 1e-9);
            Assert.AreEqual(-3.25, back.Y, 1e-9);
        }

        [Test]
        public void ToLocal_NoRotation_IsTranslation()
        {
            var p = TagSymbolMath.ToLocal(5, 7, 2, 3, 0);
            Assert.AreEqual(3, p.X, 1e-12);
            Assert.AreEqual(4, p.Y, 1e-12);
        }

        [Test]
        public void RotatedTag_ProducesSameLocalLinesAsUnrotated()
        {
            // 菱形（半徑 1）在 tagHead (10,5)：不旋轉 vs 旋轉 90 度的標籤，畫在視圖座標的位置不同，換算成本地座標後應相同
            var local = Diamond(0, 0, 1);
            double rot = Math.PI / 2;
            var flat = new List<double>();
            foreach (var q in local) { var w = TagSymbolMath.FromLocal(q.X, q.Y, 10, 5, rot); flat.Add(w.X); flat.Add(w.Y); }
            var back = TagSymbolMath.PolyToLocal(flat.ToArray(), 10, 5, rot);
            Assert.AreEqual(local.Count, back.Count);
            for (int i = 0; i < local.Count; i++) { Assert.AreEqual(local[i].X, back[i].X, 1e-9); Assert.AreEqual(local[i].Y, back[i].Y, 1e-9); }
            Assert.IsTrue(SymbolMath.PolyMatch(local, back, 1e-6));
        }

        [Test]
        public void SameTypeInstances_AtDifferentPositions_ClusterTogether()
        {
            var sets = new List<List<List<P2>>>();
            double[][] heads = { new[] { 0.0, 0.0 }, new[] { 30.0, -12.0 }, new[] { -8.5, 44.25 } };
            foreach (var h in heads)
            {
                var flat = new List<double>();
                foreach (var q in Diamond(h[0], h[1], 1)) { flat.Add(q.X); flat.Add(q.Y); }
                sets.Add(new List<List<P2>> { TagSymbolMath.PolyToLocal(flat.ToArray(), h[0], h[1], 0) });
            }
            int[] sizes; var cl = SymbolMath.Cluster(sets, 0.005, out sizes);
            Assert.AreEqual(1, sizes.Length);
            Assert.AreEqual(3, sizes[0]);
            Assert.AreEqual(new[] { 0, 0, 0 }, cl);
        }

        [Test]
        public void Consensus_DropsLeadersThatDifferPerInstance()
        {
            // 每個實例：同一個框（共識線）＋一條方向不同的引線
            var frame = new List<P2> { new P2(-1, -1), new P2(1, -1), new P2(1, 1), new P2(-1, 1), new P2(-1, -1) };
            var sets = new List<List<List<P2>>>();
            for (int i = 0; i < 4; i++)
                sets.Add(new List<List<P2>> { frame, new List<P2> { new P2(1, 0), new P2(1 + 2 + i, 3 * i) } });
            var keep = TagSymbolMath.ConsensusLineIndexes(sets, 0, 0.005, 0.6);
            Assert.AreEqual(new List<int> { 0 }, keep);
        }

        [Test]
        public void Consensus_FewerThanThreeInstances_KeepsEverything()
        {
            var sets = new List<List<List<P2>>>
            {
                new List<List<P2>> { Diamond(0, 0, 1), new List<P2> { new P2(1, 0), new P2(4, 4) } },
                new List<List<P2>> { Diamond(0, 0, 1) },
            };
            Assert.AreEqual(2, TagSymbolMath.ConsensusLineIndexes(sets, 0, 0.005, 0.6).Count);
        }

        [Test]
        public void Coverage_And_Bounds()
        {
            var sym = new List<List<P2>> { Diamond(0, 0, 1) };
            var drawn = new List<List<P2>> { Diamond(0, 0, 1), new List<P2> { new P2(1, 0), new P2(5, 0) } };
            Assert.AreEqual(1.0, TagSymbolMath.Coverage(sym, drawn, 0.005), 1e-9);
            Assert.AreEqual(-1, TagSymbolMath.Coverage(new List<List<P2>>(), drawn, 0.005));
            var b = TagSymbolMath.Bounds(sym);
            Assert.AreEqual(new[] { -1.0, -1.0, 1.0, 1.0 }, b);
            Assert.IsNull(TagSymbolMath.Bounds(new List<List<P2>>()));
        }
    }
}
