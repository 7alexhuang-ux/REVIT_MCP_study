using System.Linq;
using NUnit.Framework;
using RevitMCP.Core.ViewSync;

namespace RevitMCP.Tests.ViewSync
{
    [TestFixture]
    public class ViewSyncReferencePolicyTests
    {
        private static ViewSyncRefCandidate C(long id, string name, bool persp = false, bool marked = false) =>
            new ViewSyncRefCandidate { Id = id, Name = name, IsPerspective = persp, IsMarked = marked };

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
        public void NoActive_FallsBackToFirstNonPerspectiveByName()
        {
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "B"), C(2, "A"), C(3, "0", true) }, null);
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
            var r = ViewSyncReferencePolicy.Pick3DReference(new[] { C(1, "A") }, 99);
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
