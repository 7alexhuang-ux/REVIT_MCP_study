using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    [TestFixture]
    public class ParamPolicyTests
    {
        [TestCase("IM_議題編號", true)]
        [TestCase("IM_寫回指紋", true)]
        [TestCase("IM_a", true)]
        [TestCase("IM_", false)]
        [TestCase("IM", false)]
        [TestCase("im_議題編號", false)]
        [TestCase("Im_x", false)]
        [TestCase("議題編號", false)]
        [TestCase("Mark", false)]
        [TestCase("Comments", false)]
        [TestCase("Width", false)]
        [TestCase("Volume", false)]
        [TestCase("Base Constraint", false)]
        [TestCase("_IM_x", false)]
        [TestCase(" IM_x", false)]
        [TestCase("IM_x ", false)]
        [TestCase("IM_a:b", false)]
        [TestCase("IM_a{b", false)]
        [TestCase("IM_a  b", false)]
        [TestCase("IM_a\tb", false)]
        [TestCase("註解", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void Whitelist_MirrorOff(string name, bool expected)
        {
            Assert.That(ParamPolicy.IsWriteAllowed(name, false), Is.EqualTo(expected));
            Assert.That(ParamPolicy.Check(name, false), expected ? Is.Null : Is.EqualTo("param_not_allowed"));
        }

        [Test]
        public void Comments_OnlyWhenMirrorEnabled()
        {
            Assert.That(ParamPolicy.IsWriteAllowed("註解", true), Is.True);
            Assert.That(ParamPolicy.IsWriteAllowed("註解", false), Is.False);
            Assert.That(ParamPolicy.IsWriteAllowed("註解 ", true), Is.False);
            Assert.That(ParamPolicy.IsWriteAllowed("備註", true), Is.False);
            Assert.That(ParamPolicy.IsWriteAllowed("IM_x", true), Is.True);
        }

        [Test]
        public void Whitelist_RejectsTooLong()
        {
            var ok = "IM_" + new string('a', ParamPolicy.MaxNameLength - 3);
            Assert.That(ParamPolicy.IsWriteAllowed(ok, false), Is.True);
            Assert.That(ParamPolicy.IsWriteAllowed(ok + "a", false), Is.False);
        }

        [TestCase('\\')] [TestCase(':')] [TestCase('{')] [TestCase('}')] [TestCase('[')] [TestCase(']')]
        [TestCase('|')] [TestCase(';')] [TestCase('<')] [TestCase('>')] [TestCase('?')] [TestCase('`')] [TestCase('~')]
        public void Sanitize_ForbiddenChar_BecomesUnderscore(char c)
        {
            Assert.That(ParamPolicy.SanitizeName("IM_a" + c + "b"), Is.EqualTo("IM_a_b"));
        }

        [Test]
        public void Sanitize_Whitespace_Control_Empty()
        {
            Assert.That(ParamPolicy.SanitizeName("  IM_a   b  "), Is.EqualTo("IM_a b"));
            Assert.That(ParamPolicy.SanitizeName("IM_a\tb"), Is.EqualTo("IM_a_b"));
            Assert.That(ParamPolicy.SanitizeName("IM_a\u3000\u3000b"), Is.EqualTo("IM_a b"));
            Assert.That(ParamPolicy.SanitizeName("   "), Is.Null);
            Assert.That(ParamPolicy.SanitizeName(""), Is.Null);
            Assert.That(ParamPolicy.SanitizeName(null), Is.Null);
            Assert.That(ParamPolicy.SanitizeName("IM_議題編號"), Is.EqualTo("IM_議題編號"));
            Assert.That(ParamPolicy.SanitizeName(":::"), Is.EqualTo("___"));
        }

        [Test]
        public void Sanitize_Truncates_WithoutSplittingSurrogate()
        {
            Assert.That(ParamPolicy.SanitizeName(new string('a', 100)).Length, Is.EqualTo(60));
            var s = new string('a', 59) + "😀" + "zzz"; // 第 60 個碼元是高代理
            var r = ParamPolicy.SanitizeName(s, 60);
            Assert.That(r, Is.EqualTo(new string('a', 59)));
            var s2 = new string('a', 58) + "😀" + "zzz"; // 剛好容納代理對
            Assert.That(ParamPolicy.SanitizeName(s2, 60), Is.EqualTo(new string('a', 58) + "😀"));
            Assert.That(ParamPolicy.SanitizeName("abc", 0), Is.Null);
        }
    }
}
