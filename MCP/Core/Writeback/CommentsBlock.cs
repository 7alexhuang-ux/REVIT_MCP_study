using System;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：內建「註解」欄的標記區塊（【IM】…【/IM】）插入／替換／清除（IM 規格 §3.4）。規格：docs/IM_WRITEBACK.md §7。
    // 區塊外的原文字一字不動。純字串運算。

    public static class CommentsBlock
    {
        public const string DefaultOpen = "【IM】";
        public const string DefaultClose = "【/IM】";

        public static string Apply(string original, string content, string open = DefaultOpen, string close = DefaultClose)
        {
            Validate(open, close);
            original = original ?? string.Empty;
            var block = open + Clean(content, open, close) + close;

            int s, e;
            if (!Find(original, 0, open, close, out s, out e))
            {
                if (original.Length == 0) return block;
                // 原文尾端孤立 CR：用 CRLF 當分隔，Remove 只會刪這個 CRLF，原 CR 保留。
                var sep = original[original.Length - 1] == '\r' ? "\r\n" : "\n";
                return original + sep + block;
            }

            // 第一個區塊換內容；其餘重複區塊刪除。
            var head = original.Substring(0, s);
            var tail = original.Substring(e);
            tail = RemoveAll(tail, open, close);
            return head + block + tail;
        }

        public static string Remove(string original, string open = DefaultOpen, string close = DefaultClose)
        {
            Validate(open, close);
            return RemoveAll(original ?? string.Empty, open, close);
        }

        /// <summary>第一個區塊的內容（不含標記符號）；沒有回 null。</summary>
        public static string Extract(string original, string open = DefaultOpen, string close = DefaultClose)
        {
            Validate(open, close);
            int s, e;
            if (original == null || !Find(original, 0, open, close, out s, out e)) return null;
            return original.Substring(s + open.Length, e - s - open.Length - close.Length);
        }

        private static void Validate(string open, string close)
        {
            if (string.IsNullOrEmpty(open) || string.IsNullOrEmpty(close)) throw new ArgumentException("標記符號不可為空");
            if (string.Equals(open, close, StringComparison.Ordinal)) throw new ArgumentException("開頭與結尾標記符號不可相同");
        }

        private static string Clean(string content, string open, string close)
        {
            var c = content ?? string.Empty;
            return c.Replace(open, string.Empty).Replace(close, string.Empty);
        }

        // 找 from 之後第一個完整區塊 [s, e)（e 為結尾標記之後）。只有開頭沒有結尾視為沒有。
        private static bool Find(string text, int from, string open, string close, out int s, out int e)
        {
            e = -1;
            s = text.IndexOf(open, from, StringComparison.Ordinal);
            while (s >= 0)
            {
                int c = text.IndexOf(close, s + open.Length, StringComparison.Ordinal);
                if (c < 0) return false;
                // 途中又出現 open：前一個是未配對的原文，改以後一個當開頭。
                int n = text.IndexOf(open, s + open.Length, StringComparison.Ordinal);
                if (n >= 0 && n < c) { s = n; continue; }
                e = c + close.Length;
                return true;
            }
            return false;
        }

        // 刪所有區塊與其前面緊鄰的一個換行；區塊在最前面則刪其後的一個換行。
        private static string RemoveAll(string text, string open, string close)
        {
            int s, e;
            string cur = text;
            while (Find(cur, 0, open, close, out s, out e))
            {
                int start = s, end = e;
                if (start >= 2 && cur[start - 2] == '\r' && cur[start - 1] == '\n') start -= 2;
                else if (start >= 1 && cur[start - 1] == '\n') start -= 1;
                else if (start == 0)
                {
                    if (end + 1 < cur.Length && cur[end] == '\r' && cur[end + 1] == '\n') end += 2;
                    else if (end < cur.Length && cur[end] == '\n') end += 1;
                }
                cur = cur.Substring(0, start) + cur.Substring(end);
            }
            return cur;
        }
    }
}
