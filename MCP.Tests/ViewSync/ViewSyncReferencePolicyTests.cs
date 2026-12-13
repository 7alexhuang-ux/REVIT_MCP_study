using System.Linq;
using NUnit.Framework;
using RevitMCP.Core.ViewSync;

namespace RevitMCP.Tests.ViewSync
{
    [TestFixture]
    public class ViewSyncReferencePolicyTests
    {
        private static ViewSyncRefCandidate C(long id, string name, bool persp = false, bool marked = false, bool tpl = false, bool typeTpl = false) =>
            new ViewSyncRefCandidate { Id = id, Name = name, IsPerspective = persp, IsMarked = marked, HasTemplate = tpl, TypeHasDefaultTemplate = typeTpl };

        [Test]
        public void ActiveViewWins()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "{3D}"), C(2, "Aerial"), C(3, "Persp", true) }, 3);
            Assert.AreEqual(3, r.Id);
        }

        [Test]
        public void ActiveMarkedViewIsSkippedThen3DNamedWins()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "Zeta"), C(2, "{3D}"), C(9, "IM temp", false, true) }, 9);
            Assert.AreEqual(2, r.Id);
        }

        [Test]
        public void NoActive_FallsBackToFirstNonPerspectiveWithTemplateByName()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "B", tpl: true), C(2, "A", typeTpl: true), C(3, "0", true, tpl: true) }, null);
            Assert.AreEqual(2, r.Id);
        }

        [Test]
        public void NoActive_NoTemplateAnywhere_ReturnsNull()
        {
            Assert.IsNull(ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "B"), C(2, "A") }, null));
        }

        [Test]
        public void UsernameViewBeats3DNamedAndPrefix()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "{3D}"), C(2, "{3D - alex}"), C(3, "{3D - bob}") }, null, "alex");
            Assert.AreEqual(2, r.Id);
        }

        [Test]
        public void PrefixThen3DNamed_When_NoUsernameMatch()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "{3D - bob}"), C(2, "{3D}"), C(3, "Other", tpl: true) }, null, "alex");
            Assert.AreEqual(2, r.Id);
            var r2 = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "{3D - bob}"), C(3, "Other", tpl: true) }, null, "alex");
            Assert.AreEqual(1, r2.Id);
        }

        [Test]
        public void ActiveNon3DId_UsesUsernameFirst()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "{3D}"), C(2, "{3D - alex}") }, 77, "alex");
            Assert.AreEqual(2, r.Id);
        }

        [Test]
        public void OnlyPerspectiveOrNone_ReturnsNull()
        {
            Assert.IsNull(ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "P", true) }, null));
            Assert.IsNull(ViewSyncReferencePolicy.Pick3DReference(null, 5));
        }

        [Test]
        public void ActiveOutsideCandidates_IsIgnored()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "A", tpl: true) }, 99);
            Assert.AreEqual(1, r.Id);
        }

        [Test]
        public void AlwaysHiddenIncludesRangeBoxLevelsGrids()
        {
            CollectionAssert.IsSubsetOf(new[] { "OST_VolumeOfInterest", "OST_Levels", "OST_Grids", "OST_CLines" },
                ViewSyncReferencePolicy.Always3DHiddenCategories);
        }

        [Test]
        public void CategoriesToCopy_MergesDedupesAndKeepsRequiredOnes()
        {
            var l = ViewSyncReferencePolicy.CategoriesToCopy(new[] { "OST_Dimensions", "OST_Grids", "OST_Cameras", "" });
            foreach (var n in new[] { "OST_VolumeOfInterest", "OST_Levels", "OST_Grids", "OST_Lines", "OST_CLines", "OST_SectionBox", "OST_Cameras", "OST_Dimensions" })
                Assert.Contains(n, l.ToList());
            Assert.AreEqual(l.Count, l.Distinct().Count());
        }
    }
}
