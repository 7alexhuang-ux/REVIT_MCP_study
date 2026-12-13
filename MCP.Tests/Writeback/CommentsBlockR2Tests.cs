using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    // B3：原文尾端孤立 CR 必須原字元保留（docs/IM_WRITEBACK.md §7）。
    [TestFixture]
    public class CommentsBlockR2Tests
    {
        [TestCase("原註解\r")]
        [TestCase("\r")]
        [TestCase("a\r\r")]
        [TestCase("首行\r\n次行\r")]
        public void TrailingLoneCr_IsPreserved_AndIdempotent(string x)
        {
            var once = CommentsBlock.Apply(x, "A");
            Assert.That(CommentsBlock.Remove(once), Is.EqualTo(x));
            var cur = x;
            for (int i = 0; i < 4; i++) cur = CommentsBlock.Apply(cur, "A");
            Assert.That(cur, Is.EqualTo(once));
            Assert.That(CommentsBlock.Remove(cur), Is.EqualTo(x));
            Assert.That(CommentsBlock.Extract(once), Is.EqualTo("A"));
        }
    }
}
