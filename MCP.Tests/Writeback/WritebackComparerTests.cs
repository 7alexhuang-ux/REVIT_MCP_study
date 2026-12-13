using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    [TestFixture]
    public class WritebackComparerTests
    {
        private static ManifestItemInput Item(string status = "處理中", int count = 2)
        {
            var values = new Dictionary<string, object> { { "number", "GEP #1" }, { "status", status }, { "count", count } };
            var hash = WritebackHasher.Hash("write", values);
            values["fingerprint"] = hash;
            return new ManifestItemInput { Action = "write", Values = values, ValueHash = hash };
        }

        private static CurrentElementState Empty() => new CurrentElementState { Values = new Dictionary<string, string>(), Fingerprint = null };

        // 把「寫入結果」套成元件現值（模擬外掛寫入後的 Revit 狀態）
        private static CurrentElementState Applied(ManifestItemInput it)
        {
            var vals = new Dictionary<string, string>();
            foreach (var kv in it.Values) if (kv.Key != "fingerprint") vals[kv.Key] = WritebackHasher.ValueToString(kv.Value);
            return new CurrentElementState { Values = vals, Fingerprint = it.ValueHash };
        }

        [Test]
        public void FirstWrite_EmptyElement()
        {
            var r = WritebackComparer.Compare(Item(), Empty());
            Assert.That(r.Kind, Is.EqualTo(CompareKind.Write));
            Assert.That(r.Reason, Is.EqualTo("first_write"));
            Assert.That(r.Conflict, Is.False);
        }

        [Test]
        public void NullCurrent_TreatedAsEmpty()
        {
            Assert.That(WritebackComparer.Compare(Item(), null).Kind, Is.EqualTo(CompareKind.Write));
        }

        [Test]
        public void Idempotent_SecondRunIsUnchanged()
        {
            var it = Item();
            Assert.That(WritebackComparer.Compare(it, Applied(it)).Kind, Is.EqualTo(CompareKind.Unchanged));
        }

        [Test]
        public void ValuesEqual_ButFingerprintMissingOrDifferent_RefreshesFingerprintOnly()
        {
            var it = Item();
            var cur = Applied(it);
            cur.Fingerprint = null;
            var r = WritebackComparer.Compare(it, cur);
            Assert.That(r.Kind, Is.EqualTo(CompareKind.Write));
            Assert.That(r.Reason, Is.EqualTo("fingerprint_refresh"));
            cur.Fingerprint = "0000000000000000";
            Assert.That(WritebackComparer.Compare(it, cur).Reason, Is.EqualTo("fingerprint_refresh"));
        }

        [Test]
        public void Stale_IMWrittenOldValues_WriteWithoutConflict()
        {
            var old = Item("待辦", 1);
            var cur = Applied(old);
            var r = WritebackComparer.Compare(Item("處理中", 2), cur);
            Assert.That(r.Kind, Is.EqualTo(CompareKind.Write));
            Assert.That(r.Reason, Is.EqualTo("stale"));
            Assert.That(r.Conflict, Is.False);
        }

        [Test]
        public void HandEdited_Overwrite_ReportsOldValues()
        {
            var cur = Applied(Item("待辦", 1));
            cur.Values["status"] = "我自己改的";
            var r = WritebackComparer.Compare(Item(), cur, ConflictPolicy.Overwrite);
            Assert.That(r.Kind, Is.EqualTo(CompareKind.Write));
            Assert.That(r.Conflict, Is.True);
            Assert.That(r.OldValues["status"], Is.EqualTo("我自己改的"));
            Assert.That(r.OldValues.ContainsKey("count"), Is.True);
        }

        [Test]
        public void HandEdited_SkipAndAsk()
        {
            var cur = Applied(Item("待辦", 1));
            cur.Values["status"] = "手改";
            Assert.That(WritebackComparer.Compare(Item(), cur, ConflictPolicy.Skip).Kind, Is.EqualTo(CompareKind.SkipConflict));
            var ask = WritebackComparer.Compare(Item(), cur, ConflictPolicy.Ask);
            Assert.That(ask.Kind, Is.EqualTo(CompareKind.NeedsDecision));
            Assert.That(ask.Conflict, Is.True);
        }

        [Test]
        public void NoFingerprint_ButHasValues_IsConflict()
        {
            var cur = new CurrentElementState { Values = new Dictionary<string, string> { { "status", "人手填的" } }, Fingerprint = "" };
            var r = WritebackComparer.Compare(Item(), cur, ConflictPolicy.Skip);
            Assert.That(r.Kind, Is.EqualTo(CompareKind.SkipConflict));
        }

        [Test]
        public void IntegerField_RecomputeUsesNumberType()
        {
            // count 欄位現值 "1" 要以整數重算才會與 IM 寫入時的指紋相符
            var old = Item("待辦", 1);
            var cur = Applied(old);
            Assert.That(WritebackComparer.Compare(Item("待辦", 3), cur).Conflict, Is.False);
            cur.Values["count"] = "abc";
            Assert.That(WritebackComparer.Compare(Item("待辦", 3), cur).Conflict, Is.True);
        }

        [Test]
        public void DesiredEmptyString_EqualsMissingCurrent()
        {
            var v = new Dictionary<string, object> { { "assignee", "" } };
            var h = WritebackHasher.Hash("write", v);
            var it = new ManifestItemInput { Action = "write", Values = v, ValueHash = h };
            var cur = new CurrentElementState { Values = new Dictionary<string, string>(), Fingerprint = h };
            Assert.That(WritebackComparer.Compare(it, cur).Kind, Is.EqualTo(CompareKind.Unchanged));
        }

        [Test]
        public void StringComparison_IsExact_NoTrim()
        {
            var it = Item();
            var cur = Applied(it);
            cur.Values["status"] = cur.Values["status"] + " ";
            Assert.That(WritebackComparer.Compare(it, cur).Kind, Is.Not.EqualTo(CompareKind.Unchanged));
        }

        [Test]
        public void Clear_Rules()
        {
            var clear = new ManifestItemInput { Action = "clear", Values = new Dictionary<string, object>(), ValueHash = WritebackHasher.Hash("clear", new Dictionary<string, object>()) };
            Assert.That(WritebackComparer.Compare(clear, Empty()).Kind, Is.EqualTo(CompareKind.Unchanged));
            var notOurs = new CurrentElementState { Values = new Dictionary<string, string> { { "status", "同事填的" } } };
            Assert.That(WritebackComparer.Compare(clear, notOurs).Kind, Is.EqualTo(CompareKind.SkipNotOurs));
            var ours = Applied(Item());
            Assert.That(WritebackComparer.Compare(clear, ours).Kind, Is.EqualTo(CompareKind.Clear));
            Assert.That(WritebackComparer.Compare(clear, new CurrentElementState { Fingerprint = "abc" }).Kind, Is.EqualTo(CompareKind.Clear));
        }

        [Test]
        public void BadAction_Throws()
        {
            Assert.Throws<System.ArgumentException>(() => WritebackComparer.Compare(new ManifestItemInput { Action = "delete" }, Empty()));
            Assert.Throws<System.ArgumentNullException>(() => WritebackComparer.Compare(null, Empty()));
        }

        [Test]
        public void ExtraCurrentFields_NotInManifest_DoNotBreakEquality()
        {
            var it = Item();
            var cur = Applied(it);
            cur.Values["title"] = "之前寫過、現在關掉的欄位";
            Assert.That(WritebackComparer.Compare(it, cur).Kind, Is.EqualTo(CompareKind.Unchanged));
        }
    }
}
