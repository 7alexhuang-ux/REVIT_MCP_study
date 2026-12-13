using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：寫入值雜湊（＝ IM_寫回指紋）。必須與 IM 端 src/lib/revit-writeback.ts 的
    // writebackValueHash 逐位元組一致：sha256(JSON.stringify([action, entries])) 取前 16 個十六進位字元，
    // entries 排除 fingerprint、依鍵 UTF-16 碼元序排序。規格：docs/IM_WRITEBACK.md §5。
    // 自己序列化成 JS JSON.stringify 相容文字（不用 Newtonsoft，避免轉義差異）。

    public static class WritebackHasher
    {
        public const string FingerprintKey = "fingerprint";

        public static string Hash(string action, IEnumerable<KeyValuePair<string, object>> values)
        {
            if (action == null) throw new ArgumentNullException("action");
            var entries = (values ?? Enumerable.Empty<KeyValuePair<string, object>>())
                .Where(kv => kv.Key != FingerprintKey)
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .ToList();
            var sb = new StringBuilder();
            sb.Append('[');
            AppendString(sb, action);
            sb.Append(",[");
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('[');
                AppendString(sb, entries[i].Key);
                sb.Append(',');
                AppendValue(sb, entries[i].Value);
                sb.Append(']');
            }
            sb.Append("]]");
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(new UTF8Encoding(false).GetBytes(sb.ToString()));
                var hex = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString(0, 16);
            }
        }

        public static string Hash(string action, IDictionary<string, object> values)
        {
            return Hash(action, (IEnumerable<KeyValuePair<string, object>>)values);
        }

        /// <summary>manifest 值轉成要寫進 Revit 參數的文字（字串原樣；整數十進位）。</summary>
        public static string ValueToString(object v)
        {
            if (v == null) return string.Empty;
            var s = v as string;
            if (s != null) return s;
            return FormatNumber(v);
        }

        internal static bool IsNumber(object v)
        {
            return v is int || v is long || v is short || v is byte || v is sbyte || v is uint || v is ulong || v is ushort
                || v is double || v is float || v is decimal;
        }

        private static string FormatNumber(object v)
        {
            if (v is double || v is float)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) return "null"; // JSON.stringify 對 NaN／Infinity 輸出 null
                if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
                return d.ToString("R", CultureInfo.InvariantCulture);
            }
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static void AppendValue(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            var s = v as string;
            if (s != null) { AppendString(sb, s); return; }
            if (IsNumber(v)) { sb.Append(FormatNumber(v)); return; }
            AppendString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        // JS JSON.stringify：只轉義 " \ 與控制字元（\b \f \n \r \t，其餘 \u00xx 小寫），其他字元（含 U+2028／2029、非 ASCII）原樣。
        private static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
