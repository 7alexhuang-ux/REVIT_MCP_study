using System;
using System.Linq;
using NUnit.Framework;
using RevitMCP.Core.Writeback;

namespace RevitMCP.Tests.Writeback
{
    [TestFixture]
    public class WritebackBatcherTests
    {
        [TestCase(0, 0)] [TestCase(1, 1)] [TestCase(499, 1)] [TestCase(500, 1)] [TestCase(501, 2)] [TestCase(1000, 2)] [TestCase(1001, 3)] [TestCase(2000, 4)]
        public void Split_Counts(int n, int batches)
        {
            var r = WritebackBatcher.Split(Enumerable.Range(0, n));
            Assert.That(r.Count, Is.EqualTo(batches));
            Assert.That(r.SelectMany(x => x).ToList(), Is.EqualTo(Enumerable.Range(0, n).ToList()), "順序與總數不變");
            Assert.That(r.All(b => b.Count <= 500 && b.Count > 0), Is.True);
            if (batches > 1) Assert.That(r.Take(batches - 1).All(b => b.Count == 500), Is.True);
        }

        [Test]
        public void Split_CustomSize_NullAndInvalid()
        {
            Assert.That(WritebackBatcher.Split(new[] { 1, 2, 3, 4, 5 }, 2).Select(b => b.Count).ToArray(), Is.EqualTo(new[] { 2, 2, 1 }));
            Assert.That(WritebackBatcher.Split<int>(null), Is.Empty);
            Assert.Throws<ArgumentOutOfRangeException>(() => WritebackBatcher.Split(new[] { 1 }, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => WritebackBatcher.Split(new[] { 1 }, -5));
        }
    }
}
