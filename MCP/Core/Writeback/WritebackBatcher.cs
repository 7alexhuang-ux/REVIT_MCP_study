using System;
using System.Collections.Generic;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：每 500 個元件一個 Transaction 的切法（IM 規格 §5 步驟 5）。規格：docs/IM_WRITEBACK.md §8。
    public static class WritebackBatcher
    {
        public const int DefaultBatchSize = 500;

        public static List<List<T>> Split<T>(IEnumerable<T> items, int size = DefaultBatchSize)
        {
            if (size <= 0) throw new ArgumentOutOfRangeException("size", "批次大小必須大於 0");
            var result = new List<List<T>>();
            if (items == null) return result;
            List<T> cur = null;
            foreach (var it in items)
            {
                if (cur == null || cur.Count >= size)
                {
                    cur = new List<T>(size < 1024 ? size : 1024);
                    result.Add(cur);
                }
                cur.Add(it);
            }
            return result;
        }
    }
}
