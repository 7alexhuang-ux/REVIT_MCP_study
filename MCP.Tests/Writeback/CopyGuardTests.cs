using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    [TestFixture]
    public class CopyGuardTests
    {
        private const string Guid1 = "11111111-2222-3333-4444-555555555555";
        private const string CopyId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

        private static CopyGuardInput Good() => new CopyGuardInput
        {
            HasDocument = true,
            IsReadOnly = false,
            IsWorkshared = false,
            IsDetached = false,
            FilePath = @"C:\IM複本\案A_IM回寫_20261213.rvt",
            Marker = new CopyMarker { CopyId = CopyId, OriginalModelGuid = Guid1 },
            RegisteredCopies = new[] { new RegisteredCopy { CopyId = CopyId, Revoked = false } },
            ProjectModelGuids = new[] { Guid1 },
            ManifestProjectId = "p1",
            LoginProjectId = "p1",
            CopyFolder = @"C:\IM複本",
        };

        [Test]
        public void AllGood_Passes()
        {
            var r = CopyGuard.Evaluate(Good());
            Assert.That(r.Ok, Is.True);
            Assert.That(r.Code, Is.Null);
            Assert.That(r.FailedChecks, Is.Empty);
        }

        // G1(無標記) G2 G3 G4 G5 五項二元條件共 32 組：bit 0..4 = 該項「壞」。無標記時 G4 也必不過（沒有原始模型 GUID 可對）。
        [Test]
        public void FullCombinationTable_FirstFailureAndFailedSet([Range(0, 31)] int mask)
        {
            var i = Good();
            bool g1 = (mask & 1) != 0, g2 = (mask & 2) != 0, g3 = (mask & 4) != 0, g4 = (mask & 8) != 0, g5 = (mask & 16) != 0;
            if (g1) i.Marker = null;
            if (g2) { i.IsWorkshared = true; i.IsDetached = false; }
            if (g3) i.IsReadOnly = true;
            if (g4) i.ProjectModelGuids = new[] { "99999999-0000-0000-0000-000000000000" };
            if (g5) i.FilePath = @"D:\其他\x.rvt";

            var expected = new List<string>();
            if (g1) expected.Add("not_a_copy");
            if (g2) expected.Add("workshared_attached");
            if (g3) expected.Add("document_read_only");
            if (g1 || g4) expected.Add("copy_project_mismatch");
            if (g5) expected.Add("copy_outside_folder");

            var r = CopyGuard.Evaluate(i);
            Assert.That(r.FailedChecks.ToList(), Is.EqualTo(expected), "mask=" + mask);
            Assert.That(r.Code, Is.EqualTo(expected.Count == 0 ? null : expected[0]));
            Assert.That(r.Ok, Is.EqualTo(expected.Count == 0));
        }

        [Test]
        public void G1_Unregistered_And_Revoked()
        {
            var i = Good();
            i.RegisteredCopies = new[] { new RegisteredCopy { CopyId = "other", Revoked = false } };
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("copy_unregistered"));
            i.RegisteredCopies = new[] { new RegisteredCopy { CopyId = CopyId, Revoked = true } };
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("copy_revoked"));
            i.RegisteredCopies = null;
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("copy_unregistered"));
        }

        [Test]
        public void G1_CopyId_CaseAndBraces_Insensitive()
        {
            var i = Good();
            i.Marker.CopyId = "{" + CopyId.ToUpperInvariant() + "}";
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
        }

        [Test]
        public void G1_DuplicateRegistration_OneActiveIsEnough()
        {
            var i = Good();
            i.RegisteredCopies = new[] { new RegisteredCopy { CopyId = CopyId, Revoked = true }, new RegisteredCopy { CopyId = CopyId, Revoked = false } };
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
        }

        [Test]
        public void G1_EmptyMarkerCopyId_IsNotACopy()
        {
            var i = Good();
            i.Marker.CopyId = "  ";
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("not_a_copy"));
        }

        [Test]
        public void G2_Workshared_Detached_Passes_NotWorkshared_Passes()
        {
            var i = Good();
            i.IsWorkshared = true; i.IsDetached = true;
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
            i.IsWorkshared = false; i.IsDetached = false;
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
        }

        [Test]
        public void G4_GuidAlias_And_ManifestProject()
        {
            var i = Good();
            i.ProjectModelGuids = new[] { "x", "{" + Guid1.ToUpperInvariant() + "}" };
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True, "別名清單中任一個相符即可");
            i.ManifestProjectId = "p2";
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("copy_project_mismatch"));
            i.ManifestProjectId = null; // 尚未領 manifest：先不比專案
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
            i.ProjectModelGuids = null;
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("copy_project_mismatch"));
        }

        [Test]
        public void NoDocument_StopsEarly()
        {
            var i = Good();
            i.HasDocument = false;
            var r = CopyGuard.Evaluate(i);
            Assert.That(r.Code, Is.EqualTo("document_none"));
            Assert.That(r.FailedChecks, Is.EqualTo(new[] { "document_none" }));
        }

        [Test]
        public void G5_Disabled_WhenFolderEmpty()
        {
            var i = Good();
            i.CopyFolder = "";
            i.FilePath = @"Z:\anywhere\x.rvt";
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
            i.CopyFolder = null;
            Assert.That(CopyGuard.Evaluate(i).Ok, Is.True);
        }

        [TestCase(@"C:\IM複本\a.rvt", @"C:\IM複本", true)]
        [TestCase(@"c:\im複本\sub\a.rvt", @"C:\IM複本\", true)]
        [TestCase(@"C:/IM複本/sub/a.rvt", @"C:\IM複本", true)]
        [TestCase(@"C:\IM複本2\a.rvt", @"C:\IM複本", false)]
        [TestCase(@"C:\IM複本", @"C:\IM複本", false)]
        [TestCase(@"C:\IM複本\..\其他\a.rvt", @"C:\IM複本", false)]
        [TestCase(@"C:\x\..\IM複本\a.rvt", @"C:\IM複本", true)]
        [TestCase(@"C:\IM複本\.\a.rvt", @"C:\IM複本", true)]
        [TestCase(@"\\nas\share\copies\a.rvt", @"\\nas\share\copies", true)]
        [TestCase(@"\\nas\share\other\a.rvt", @"\\nas\share\copies", false)]
        [TestCase(@"a.rvt", @"C:\IM複本", false)]
        [TestCase(@"", @"C:\IM複本", false)]
        [TestCase(null, @"C:\IM複本", false)]
        [TestCase(@"C:\a\b.rvt", @"C:\", true)]
        [TestCase(@"C:\..\a.rvt", @"C:\", false)]
        public void G5_IsUnderFolder(string file, string folder, bool expected)
        {
            Assert.That(CopyGuard.IsUnderFolder(file, folder), Is.EqualTo(expected));
        }

        [Test]
        public void G5_RelativeFolder_Fails()
        {
            var i = Good();
            i.CopyFolder = @"IM複本";
            Assert.That(CopyGuard.Evaluate(i).Code, Is.EqualTo("copy_outside_folder"));
        }

        [Test]
        public void Messages_AreWhiteLanguage_AndAllCodesHaveOne()
        {
            foreach (var c in new[] { "not_a_copy", "copy_unregistered", "copy_revoked", "copy_project_mismatch", "copy_outside_folder", "workshared_attached", "document_read_only", "document_none", "param_not_allowed" })
                Assert.That(WritebackErrorCodes.MessageOf(c), Is.Not.EqualTo(c), c);
            Assert.That(WritebackErrorCodes.MessageOf("not_a_copy"), Does.Contain("建立 IM 回寫複本"));
            Assert.That(WritebackErrorCodes.MessageOf("zzz"), Is.EqualTo("zzz"));
        }
    }
}
