using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：比對函式（現值 vs manifest → 寫入／不變／衝突…）。IM 規格 §5 步驟 3、§7.1、§7.3。
    // 規格：docs/IM_WRITEBACK.md §6。純計算，不開交易、不改模型。

    public enum ConflictPolicy { Overwrite, Skip, Ask }

    public enum CompareKind
    {
        Unchanged,
        Write,
        Clear,
        SkipConflict,
        NeedsDecision,
        SkipNotOurs
    }

    public sealed class ManifestItemInput
    {
        /// <summary>"write" 或 "clear"。</summary>
        public string Action { get; set; }
        /// <summary>欄位 key → 文字或整數（可含 fingerprint，比對時略過）。commentsBlock 的值是區塊內容（不含標記符號）。</summary>
        public IDictionary<string, object> Values { get; set; }
        public string ValueHash { get; set; }
    }

    public sealed class CurrentElementState
    {
        /// <summary>欄位 key → 目前讀到的文字（空或沒有＝null／空字串）。commentsBlock 請傳 CommentsBlock.Extract 的結果。</summary>
        public IDictionary<string, string> Values { get; set; }
        /// <summary>IM_寫回指紋 目前的值。</summary>
        public string Fingerprint { get; set; }
    }

    public sealed class CompareResult
    {
        public CompareKind Kind { get; set; }
        public string Reason { get; set; }
        /// <summary>目前欄位被人手改過（含沒有指紋卻有值）。</summary>
        public bool Conflict { get; set; }
        /// <summary>發生衝突時，要寫入欄位的舊值（供報告列出）。</summary>
        public IDictionary<string, string> OldValues { get; set; }
    }

    public static class WritebackComparer
    {
        public static CompareResult Compare(ManifestItemInput item, CurrentElementState current, ConflictPolicy policy = ConflictPolicy.Overwrite)
        {
            if (item == null) throw new ArgumentNullException("item");
            current = current ?? new CurrentElementState();
            var cur = current.Values ?? new Dictionary<string, string>();
            bool hasFp = !string.IsNullOrEmpty(current.Fingerprint);
            bool anyCurrent = cur.Any(kv => !string.IsNullOrEmpty(kv.Value));

            if (item.Action == "clear")
            {
                if (!hasFp && !anyCurrent) return R(CompareKind.Unchanged, "already_empty");
                if (!hasFp) return R(CompareKind.SkipNotOurs, "not_written_by_im");
                return R(CompareKind.Clear, "clear");
            }
            if (item.Action != "write") throw new ArgumentException("action 必須是 write 或 clear", "item");

            var desired = (item.Values ?? new Dictionary<string, object>())
                .Where(kv => kv.Key != WritebackHasher.FingerprintKey).ToList();

            bool allEqual = desired.All(kv => (Get(cur, kv.Key) ?? string.Empty) == WritebackHasher.ValueToString(kv.Value));
            if (allEqual)
            {
                if (hasFp && string.Equals(current.Fingerprint, item.ValueHash, StringComparison.Ordinal))
                    return R(CompareKind.Unchanged, "same");
                return R(CompareKind.Write, "fingerprint_refresh");
            }

            bool conflict;
            if (!hasFp) conflict = anyCurrent;               // 沒登記過卻有人手填的值
            else conflict = !string.Equals(RecomputeCurrentHash(desired, cur), current.Fingerprint, StringComparison.Ordinal);

            if (!conflict) return R(CompareKind.Write, hasFp ? "stale" : "first_write");

            var old = new Dictionary<string, string>();
            foreach (var kv in desired)
            {
                var c = Get(cur, kv.Key) ?? string.Empty;
                if (c != WritebackHasher.ValueToString(kv.Value)) old[kv.Key] = c;
            }
            switch (policy)
            {
                case ConflictPolicy.Skip:
                    return new CompareResult { Kind = CompareKind.SkipConflict, Reason = "hand_edited", Conflict = true, OldValues = old };
                case ConflictPolicy.Ask:
                    return new CompareResult { Kind = CompareKind.NeedsDecision, Reason = "hand_edited", Conflict = true, OldValues = old };
                default:
                    return new CompareResult { Kind = CompareKind.Write, Reason = "hand_edited_overwrite", Conflict = true, OldValues = old };
            }
        }

        // 以目前欄位重算雜湊：欄位集合取這次 manifest 涉及的欄位；型別依 manifest 值（整數欄用整數解析）。
        private static string RecomputeCurrentHash(List<KeyValuePair<string, object>> desired, IDictionary<string, string> cur)
        {
            var typed = new List<KeyValuePair<string, object>>();
            foreach (var kv in desired)
            {
                var c = Get(cur, kv.Key) ?? string.Empty;
                object v = c;
                if (WritebackHasher.IsNumber(kv.Value))
                {
                    long n;
                    if (long.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) v = n;
                }
                typed.Add(new KeyValuePair<string, object>(kv.Key, v));
            }
            return WritebackHasher.Hash("write", typed);
        }

        private static string Get(IDictionary<string, string> d, string k)
        {
            string v;
            return d.TryGetValue(k, out v) ? v : null;
        }

        private static CompareResult R(CompareKind kind, string reason)
        {
            return new CompareResult { Kind = kind, Reason = reason };
        }
    }
}
