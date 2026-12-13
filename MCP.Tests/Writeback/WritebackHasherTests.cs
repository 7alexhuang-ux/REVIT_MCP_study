using System.Collections.Generic;
using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    // 黃金向量由 IM 端實際函式產生（不是自己算自己比）：
    //   cd <IM repo, 分支 imrevitnext1212>; npx tsx -e "import {writebackValueHash as h} from './src/lib/revit-writeback'; console.log(h('write', {...}))"
    // 產生日期 2026-12-13，IM 分支 imrevitnext1212（commit f8496dec）。
    [TestFixture]
    public class WritebackHasherTests
    {
        private static Dictionary<string, object> V1() => new Dictionary<string, object>
        {
            { "number", "GEP-CPC #219" }, { "status", "處理中" }, { "assignee", "王小明" }, { "due", "2026-12-20" },
            { "url", "https://x.example/issues/1?revitLink=abc" },
            { "title", "牆體\"開口\"\n第二行\\反斜線" },
            { "count", 2 },
            { "list", "#219 處理中｜王小明｜12-20\n#231 待辦｜—｜—" },
        };

        [Test]
        public void Golden_A_FullInternalValues() => Assert.That(WritebackHasher.Hash("write", V1()), Is.EqualTo("09fc93dd9dde2c4c"));

        [Test]
        public void Golden_B_IntegerZero() => Assert.That(WritebackHasher.Hash("write", new Dictionary<string, object> { { "count", 0 } }), Is.EqualTo("2e5201eead179c83"));

        [Test]
        public void Golden_C_ClearEmpty() => Assert.That(WritebackHasher.Hash("clear", new Dictionary<string, object>()), Is.EqualTo("48cfe38459a8f896"));

        [Test]
        public void Golden_D_FingerprintExcluded_KeyOrderIrrelevant()
        {
            var a = new Dictionary<string, object> { { "status", "已結案" }, { "number", "GEP-CPC #7" }, { "fingerprint", "zzz" } };
            Assert.That(WritebackHasher.Hash("write", a), Is.EqualTo("4c9035a8b31e54bb"));
        }

        [Test]
        public void Golden_E_ControlChars_LineSeparator_Emoji()
        {
            var e = new Dictionary<string, object> { { "title", "tab\there \u0001 ctl \u2028 sep 😀" } };
            Assert.That(WritebackHasher.Hash("write", e), Is.EqualTo("9af6e63d71e1d8fe"));
        }

        [Test]
        public void ActionMatters_AndNumberVsStringDiffer()
        {
            var v = new Dictionary<string, object> { { "count", 2 } };
            Assert.That(WritebackHasher.Hash("write", v), Is.Not.EqualTo(WritebackHasher.Hash("clear", v)));
            Assert.That(WritebackHasher.Hash("write", v), Is.Not.EqualTo(WritebackHasher.Hash("write", new Dictionary<string, object> { { "count", "2" } })));
            Assert.That(WritebackHasher.Hash("write", new Dictionary<string, object> { { "count", 2L } }), Is.EqualTo(WritebackHasher.Hash("write", v)), "int 與 long 同值同雜湊");
            Assert.That(WritebackHasher.Hash("write", new Dictionary<string, object> { { "count", 2.0 } }), Is.EqualTo(WritebackHasher.Hash("write", v)));
        }

        [Test]
        public void Output_Is16LowerHex()
        {
            Assert.That(WritebackHasher.Hash("write", V1()), Does.Match("^[0-9a-f]{16}$"));
        }

        [Test]
        public void ValueToString_Basics()
        {
            Assert.That(WritebackHasher.ValueToString("x"), Is.EqualTo("x"));
            Assert.That(WritebackHasher.ValueToString(12), Is.EqualTo("12"));
            Assert.That(WritebackHasher.ValueToString(3.0), Is.EqualTo("3"));
            Assert.That(WritebackHasher.ValueToString(null), Is.EqualTo(""));
        }
    }
}
