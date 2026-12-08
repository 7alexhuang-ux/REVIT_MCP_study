using System.Collections.Generic;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>0.7.0：export_family_symbols 的鏡像等價分群（SymbolMath.ClusterMirror）與貼回／翻轉推導。</summary>
    [TestFixture]
    public class SymbolMathTests
    {
        private static List<P2> L(params double[] c)
        {
            var l = new List<P2>();
            for (int i = 0; i < c.Length; i += 2) l.Add(new P2(c[i], c[i + 1]));
            return l;
        }

        // 門：門扇線＋一段弧（折線），不對稱
        private static List<List<P2>> Door()
        {
            return new List<List<P2>> { L(0, 0, 0, 3), L(0, 3, 1, 2.5, 2, 1.5, 3, 0) };
        }

        [Test]
        public void ClusterMirror_MirroredInstances_AreOneCluster_WithRelativeFlip()
        {
            var a = Door();
            var sets = new List<List<List<P2>>>
            {
                a, a, SymbolMath.FlipLocal(a, "x"), SymbolMath.FlipLocal(a, "y"), SymbolMath.FlipLocal(a, "xy"), a, SymbolMath.FlipLocal(a, "x"),
            };
            int[] sizes; string[] rf;
            SymbolMath.ClusterMirror(sets, 0.001, out sizes, out rf);
            Assert.AreEqual(1, sizes.Length);
            Assert.AreEqual(7, sizes[0]);
            CollectionAssert.AreEqual(new string[] { null, null, "x", "y", "xy", null, "x" }, rf);
        }

        [Test]
        public void ClusterMirror_FlipPlacesPrimaryOntoOwnSymbol()
        {
            var a = Door();
            var sets = new List<List<List<P2>>> { a, SymbolMath.FlipLocal(a, "x"), SymbolMath.FlipLocal(a, "y"), SymbolMath.FlipLocal(a, "xy") };
            int[] sizes; string[] rf;
            SymbolMath.ClusterMirror(sets, 0.001, out sizes, out rf);
            var o = new Vec3(10, 20, 0); var bx = new Vec3(0, 1, 0); var by = new Vec3(-1, 0, 0);
            for (int i = 0; i < sets.Count; i++)
            {
                var own = SymbolMath.Place(sets[i], o, bx, by, null);
                var viaPrimary = SymbolMath.Place(sets[0], o, bx, by, rf[i]);
                Assert.IsTrue(SymbolMath.LineSetMatch(own, viaPrimary, 1e-9), "instance " + i);
            }
        }

        [Test]
        public void ClusterMirror_TrulyDifferentSymbols_AreSeparateClusters()
        {
            var a = Door();
            var b = Door(); b.Add(L(5, 5, 6, 6));
            var sets = new List<List<List<P2>>> { a, b, SymbolMath.FlipLocal(a, "x"), b, SymbolMath.FlipLocal(b, "y") };
            int[] sizes; string[] rf;
            var cl = SymbolMath.ClusterMirror(sets, 0.001, out sizes, out rf);
            Assert.AreEqual(2, sizes.Length);
            Assert.AreEqual(cl[1], cl[3]);
            Assert.AreEqual(cl[1], cl[4]);
            Assert.AreEqual(cl[0], cl[2]);
            Assert.AreNotEqual(cl[0], cl[1]);
        }

        [Test]
        public void ClusterMirror_SymmetricSymbol_PrefersNoFlip()
        {
            var s = new List<List<P2>> { L(-1, 0, 1, 0), L(0, -1, 0, 1) };
            int[] sizes; string[] rf;
            SymbolMath.ClusterMirror(new List<List<List<P2>>> { s, s, SymbolMath.FlipLocal(s, "xy") }, 0.001, out sizes, out rf);
            Assert.AreEqual(1, sizes.Length);
            CollectionAssert.AreEqual(new string[] { null, null, null }, rf);
        }

        [Test]
        public void ClusterMirror_LargestClusterIsZero()
        {
            var a = Door();
            var b = Door(); b.Add(L(5, 5, 6, 6));
            var sets = new List<List<List<P2>>> { a, b, b, b };
            int[] sizes; string[] rf;
            var cl = SymbolMath.ClusterMirror(sets, 0.001, out sizes, out rf);
            Assert.AreEqual(new[] { 3, 1 }, sizes);
            Assert.AreEqual(0, cl[1]);
            Assert.AreEqual(1, cl[0]);
        }

        [Test]
        public void DeriveFlip_MirroredGeometryInstanceTransform()
        {
            // 總變換：x→+Y、y→−X（行列式 +1）；GeometryInstance 變換把本地 x 取負 → 推導為 "x"
            bool ok;
            var f = SymbolMath.DeriveFlip(new Vec3(0, 1, 0), new Vec3(-1, 0, 0), new Vec3(0, -1, 0), new Vec3(-1, 0, 0), out ok);
            Assert.IsTrue(ok);
            Assert.AreEqual("x", f);
            f = SymbolMath.DeriveFlip(new Vec3(0, 1, 0), new Vec3(-1, 0, 0), new Vec3(0, 1, 0), new Vec3(-1, 0, 0), out ok);
            Assert.IsTrue(ok);
            Assert.IsNull(f);
        }
    }
}
