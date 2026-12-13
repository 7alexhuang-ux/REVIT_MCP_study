using System;
using System.Text;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：寫入白名單（G8）與參數名稱清理。規格：docs/IM_WRITEBACK.md §4。
    // 純計算。程式內不提供「寫任意參數」的路徑：所有寫入前都應先過 IsWriteAllowed／Check。

    public static class ParamPolicy
    {
        /// <summary>共用參數一律以此開頭（IM 規格 §3.1）。</summary>
        public const string SharedPrefix = "IM_";
        /// <summary>內建「註解」參數名；實機層應以 BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS 取得，這裡只供比對。</summary>
        public const string BuiltInCommentsParamName = "註解";
        /// <summary>IM 端 PARAM_NAME_MAX。</summary>
        public const int MaxNameLength = 60;

        // Revit 參數名禁用字元（未對 R24／R25／R26 逐版實機驗證，見 docs/IM_WRITEBACK.md §4）。
        private static readonly char[] Forbidden = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };

        public static bool IsWriteAllowed(string paramName, bool commentsMirrorEnabled)
        {
            return Check(paramName, commentsMirrorEnabled) == null;
        }

        /// <summary>通過回 null；不通過回錯誤碼 <see cref="WritebackErrorCodes.ParamNotAllowed"/>。</summary>
        public static string Check(string paramName, bool commentsMirrorEnabled)
        {
            if (paramName == null) return WritebackErrorCodes.ParamNotAllowed;
            if (commentsMirrorEnabled && string.Equals(paramName, BuiltInCommentsParamName, StringComparison.Ordinal)) return null;
            if (paramName.Length > SharedPrefix.Length
                && paramName.Length <= MaxNameLength
                && paramName.StartsWith(SharedPrefix, StringComparison.Ordinal)
                && string.Equals(SanitizeName(paramName, MaxNameLength), paramName, StringComparison.Ordinal))
                return null;
            return WritebackErrorCodes.ParamNotAllowed;
        }

        /// <summary>
        /// 把使用者設定的參數名清成 Revit 可接受的樣子：禁用字元與控制字元換成底線、頭尾空白去掉、連續空白壓成一個，
        /// 超過 maxLen 截斷（不拆代理對）。結果空字串回 null。
        /// </summary>
        public static string SanitizeName(string raw, int maxLen = MaxNameLength)
        {
            if (raw == null || maxLen <= 0) return null;
            var sb = new StringBuilder(raw.Length);
            bool lastSpace = false;
            foreach (var ch in raw)
            {
                char c = ch;
                if (char.IsControl(c) || Array.IndexOf(Forbidden, c) >= 0) c = '_';
                if (c == ' ' || c == '　' || c == ' ')
                {
                    if (lastSpace) continue;
                    lastSpace = true;
                    sb.Append(' ');
                    continue;
                }
                lastSpace = false;
                sb.Append(c);
            }
            var s = sb.ToString().Trim();
            if (s.Length > maxLen)
            {
                int cut = maxLen;
                if (char.IsHighSurrogate(s[cut - 1])) cut--;
                s = s.Substring(0, cut).TrimEnd();
            }
            return s.Length == 0 ? null : s;
        }
    }
}
