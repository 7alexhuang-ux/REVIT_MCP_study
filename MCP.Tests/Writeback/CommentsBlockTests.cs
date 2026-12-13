using System;
using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    [TestFixture]
    public class CommentsBlockTests
    {
        private const string O = "【IM】", C = "【/IM】";
        private static string B(string x) => O + x + C;

        [Test]
        public void Insert_AfterOriginal_WithOneNewline()
        {
            Assert.That(CommentsBlock.Apply("同事寫的註解", "A"), Is.EqualTo("同事寫的註解\n" + B("A")));
        }

        [Test]
        public void Insert_EmptyOrWhitespaceOrNull_OnlyBlock()
        {
            Assert.That(CommentsBlock.Apply("", "A"), Is.EqualTo(B("A")));
            Assert.That(CommentsBlock.Apply(null, "A"), Is.EqualTo(B("A")));
        }

        [Test]
        public void Replace_OnlyBlockContent_OutsideUntouched()
        {
            var orig = "前文\n" + B("舊") + "\n後文";
            Assert.That(CommentsBlock.Apply(orig, "新"), Is.EqualTo("前文\n" + B("新") + "\n後文"));
        }

        [Test]
        public void Multiline_Original_Preserved()
        {
            var orig = "第一行\r\n第二行\r\n";
            var r = CommentsBlock.Apply(orig, "A");
            Assert.That(r, Does.StartWith(orig));
            Assert.That(CommentsBlock.Remove(r), Is.EqualTo(orig));
        }

        [Test]
        public void Remove_RestoresOriginal()
        {
            foreach (var orig in new[] { "abc", "abc\n", "多行\n文字", "x" })
                Assert.That(CommentsBlock.Remove(CommentsBlock.Apply(orig, "內容")), Is.EqualTo(orig), orig);
        }

        [Test]
        public void Remove_NoBlock_Unchanged_And_NullSafe()
        {
            Assert.That(CommentsBlock.Remove("沒有標記"), Is.EqualTo("沒有標記"));
            Assert.That(CommentsBlock.Remove(null), Is.EqualTo(""));
            Assert.That(CommentsBlock.Remove(""), Is.EqualTo(""));
        }

        [Test]
        public void Remove_BlockOnly_AndBlockAtStart()
        {
            Assert.That(CommentsBlock.Remove(B("A")), Is.EqualTo(""));
            Assert.That(CommentsBlock.Remove(B("A") + "\n尾巴"), Is.EqualTo("尾巴"));
            Assert.That(CommentsBlock.Remove(B("A") + "\r\n尾巴"), Is.EqualTo("尾巴"));
        }

        [Test]
        public void Duplicates_KeepFirst_RemoveRest()
        {
            var orig = "頭\n" + B("1") + "\n中\n" + B("2");
            var r = CommentsBlock.Apply(orig, "新");
            Assert.That(r, Is.EqualTo("頭\n" + B("新") + "\n中"));
            Assert.That(CommentsBlock.Remove(orig), Is.EqualTo("頭\n中"));
        }

        [Test]
        public void Unpaired_Open_TreatedAsNoBlock()
        {
            var orig = "壞掉的" + O + "沒有結尾";
            Assert.That(CommentsBlock.Apply(orig, "A"), Is.EqualTo(orig + "\n" + B("A")));
            Assert.That(CommentsBlock.Remove(orig), Is.EqualTo(orig));
            Assert.That(CommentsBlock.Extract(orig), Is.Null);
        }

        [Test]
        public void Idempotent()
        {
            var once = CommentsBlock.Apply("原文", "A");
            Assert.That(CommentsBlock.Apply(once, "A"), Is.EqualTo(once));
            var rep = CommentsBlock.Apply(once, "B");
            Assert.That(CommentsBlock.Apply(rep, "B"), Is.EqualTo(rep));
        }

        [Test]
        public void ContentContainingMarkers_IsCleaned()
        {
            var r = CommentsBlock.Apply("x", "a" + C + "b" + O + "c");
            Assert.That(r, Is.EqualTo("x\n" + B("abc")));
            Assert.That(CommentsBlock.Extract(r), Is.EqualTo("abc"));
        }

        [Test]
        public void Extract_ReturnsFirstBlockContent()
        {
            Assert.That(CommentsBlock.Extract("a" + B("GEP-CPC #219｜處理中") + "b" + B("x")), Is.EqualTo("GEP-CPC #219｜處理中"));
            Assert.That(CommentsBlock.Extract("無"), Is.Null);
            Assert.That(CommentsBlock.Extract(null), Is.Null);
            Assert.That(CommentsBlock.Extract(B("")), Is.EqualTo(""));
        }

        [Test]
        public void CustomMarkers()
        {
            var r = CommentsBlock.Apply("原文", "A", "<<", ">>");
            Assert.That(r, Is.EqualTo("原文\n<<A>>"));
            Assert.That(CommentsBlock.Apply(r, "B", "<<", ">>"), Is.EqualTo("原文\n<<B>>"));
            Assert.That(CommentsBlock.Remove(r, "<<", ">>"), Is.EqualTo("原文"));
            Assert.That(CommentsBlock.Extract(r, "<<", ">>"), Is.EqualTo("A"));
        }

        [Test]
        public void InvalidMarkers_Throw()
        {
            Assert.Throws<ArgumentException>(() => CommentsBlock.Apply("x", "a", "", ">"));
            Assert.Throws<ArgumentException>(() => CommentsBlock.Apply("x", "a", "<", null));
            Assert.Throws<ArgumentException>(() => CommentsBlock.Remove("x", "##", "##"));
        }

        [Test]
        public void EmptyContent_StillWritesBlock()
        {
            Assert.That(CommentsBlock.Apply("x", ""), Is.EqualTo("x\n" + B("")));
            Assert.That(CommentsBlock.Apply("x", null), Is.EqualTo("x\n" + B("")));
        }
    
        [Test]
        public void WhitespaceOriginal_IsPreserved_AndRemoveRestoresIt()
        {
            foreach (var original in new[] { "  \n ", " ", "\n" })
            {
                var applied = CommentsBlock.Apply(original, "A");
                Assert.That(applied, Is.EqualTo(original + "\n" + B("A")));
                Assert.That(CommentsBlock.Remove(applied), Is.EqualTo(original));
            }
        }

        [Test]
        public void UnmatchedOpen_PreservedAndIdempotent()
        {
            var original = "壞掉的" + O + "沒有結尾";
            var once = CommentsBlock.Apply(original, "A");
            Assert.That(once, Is.EqualTo(original + "\n" + B("A")));
            Assert.That(CommentsBlock.Apply(once, "A"), Is.EqualTo(once));
            Assert.That(CommentsBlock.Apply(once, "B"), Is.EqualTo(original + "\n" + B("B")));
            Assert.That(CommentsBlock.Remove(once), Is.EqualTo(original));
            Assert.That(CommentsBlock.Extract(once), Is.EqualTo("A"));
        }

        [Test]
        public void UnmatchedOpen_RepeatedApply_ManyTimes_NeverEatsOriginal()
        {
            var original = O + "a" + O + "b";
            var cur = original;
            for (int i = 0; i < 4; i++) cur = CommentsBlock.Apply(cur, "X");
            Assert.That(cur, Is.EqualTo(original + "\n" + B("X")));
            Assert.That(CommentsBlock.Remove(cur), Is.EqualTo(original));
        }
}
}
