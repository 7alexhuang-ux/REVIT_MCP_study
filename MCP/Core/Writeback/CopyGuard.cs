using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：只在「已登記的模型複本」上寫入的保護檢查 G1～G5（IM docs/spec/revit-writeback.md §8.2）。
    // 純計算：呼叫端把 Revit／設定／登入狀態讀成純資料餵進來。沒有任何旁路／關閉參數。規格：docs/IM_WRITEBACK.md §3。

    /// <summary>複本內 Extensible Storage 標記（權威）。</summary>
    public sealed class CopyMarker
    {
        public string CopyId { get; set; }
        public string OriginalModelGuid { get; set; }
    }

    /// <summary>登入的 IM 專案內已登記的複本（取自伺服器）。</summary>
    public sealed class RegisteredCopy
    {
        public string CopyId { get; set; }
        public bool Revoked { get; set; }
    }

    public sealed class CopyGuardInput
    {
        public bool HasDocument { get; set; }
        public bool IsReadOnly { get; set; }
        public bool IsWorkshared { get; set; }
        public bool IsDetached { get; set; }
        public string FilePath { get; set; }
        /// <summary>沒有標記＝null。</summary>
        public CopyMarker Marker { get; set; }
        public IEnumerable<RegisteredCopy> RegisteredCopies { get; set; }
        /// <summary>登入專案對應的模型 GUID（含別名）。</summary>
        public IEnumerable<string> ProjectModelGuids { get; set; }
        /// <summary>manifest 回的專案；尚未領 manifest＝null（先不比）。</summary>
        public string ManifestProjectId { get; set; }
        public string LoginProjectId { get; set; }
        /// <summary>使用者設定的複本資料夾；空＝G5 不啟用。</summary>
        public string CopyFolder { get; set; }
    }

    public sealed class CopyGuardResult
    {
        public bool Ok { get { return Code == null; } }
        /// <summary>第一個不過的錯誤碼；通過為 null。</summary>
        public string Code { get; set; }
        public string Message { get { return Code == null ? string.Empty : WritebackErrorCodes.MessageOf(Code); } }
        /// <summary>所有不過的錯誤碼（依判定順序，供預覽視窗與稽核）；通過為空。</summary>
        public IReadOnlyList<string> FailedChecks { get; set; }
    }

    public static class CopyGuard
    {
        public static CopyGuardResult Evaluate(CopyGuardInput input)
        {
            if (input == null) throw new ArgumentNullException("input");
            var failed = new List<string>();

            if (!input.HasDocument)
            {
                // 沒有文件就沒有其他事實可判。
                failed.Add(WritebackErrorCodes.DocumentNone);
                return Build(failed);
            }

            // G1：標記存在且 copyId 在登記清單內、未撤銷。
            string g1 = CheckG1(input);
            if (g1 != null) failed.Add(g1);

            // G2：工作共用檔必須已與中央檔分離。
            if (input.IsWorkshared && !input.IsDetached) failed.Add(WritebackErrorCodes.WorksharedAttached);

            // G3：不能唯讀。
            if (input.IsReadOnly) failed.Add(WritebackErrorCodes.DocumentReadOnly);

            // G4：標記的原始模型對得到登入專案，且 manifest 專案與登入專案相同。
            if (!CheckG4(input)) failed.Add(WritebackErrorCodes.CopyProjectMismatch);

            // G5：（設定了資料夾才檢查）檔案路徑在資料夾底下。
            if (!string.IsNullOrWhiteSpace(input.CopyFolder) && !IsUnderFolder(input.FilePath, input.CopyFolder))
                failed.Add(WritebackErrorCodes.CopyOutsideFolder);

            return Build(failed);
        }

        private static CopyGuardResult Build(List<string> failed)
        {
            return new CopyGuardResult { Code = failed.Count == 0 ? null : failed[0], FailedChecks = failed };
        }

        private static string CheckG1(CopyGuardInput input)
        {
            var marker = input.Marker;
            if (marker == null || string.IsNullOrWhiteSpace(marker.CopyId)) return WritebackErrorCodes.NotACopy;
            var id = NormalizeId(marker.CopyId);
            var hits = (input.RegisteredCopies ?? Enumerable.Empty<RegisteredCopy>())
                .Where(c => c != null && NormalizeId(c.CopyId) == id).ToList();
            if (hits.Count == 0) return WritebackErrorCodes.CopyUnregistered;
            // 同一個 copyId 若出現多筆（不應發生），只要有一筆未撤銷就算有效。
            if (hits.All(c => c.Revoked)) return WritebackErrorCodes.CopyRevoked;
            return null;
        }

        private static bool CheckG4(CopyGuardInput input)
        {
            if (input.Marker == null || string.IsNullOrWhiteSpace(input.Marker.OriginalModelGuid)) return false;
            var guid = NormalizeId(input.Marker.OriginalModelGuid);
            var known = (input.ProjectModelGuids ?? Enumerable.Empty<string>()).Where(g => !string.IsNullOrWhiteSpace(g)).Select(NormalizeId);
            if (!known.Contains(guid)) return false;
            if (!string.IsNullOrEmpty(input.ManifestProjectId) &&
                !string.Equals(input.ManifestProjectId, input.LoginProjectId, StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>UUID／GUID 文字寫法不同不算不同：去花括號與空白、轉小寫。</summary>
        internal static string NormalizeId(string s)
        {
            return (s ?? string.Empty).Trim().Trim('{', '}').Trim().ToLowerInvariant();
        }

        /// <summary>filePath 是否在 folder 底下（含 folder 自己以外的子路徑；不分大小寫、/ 與 \ 同義、先消 . 與 ..）。</summary>
        public static bool IsUnderFolder(string filePath, string folder)
        {
            var f = NormalizePath(filePath);
            var d = NormalizePath(folder);
            if (f == null || d == null) return false;
            if (d.Length == 0) return false;
            // 以段落比對，避免 C:\a\b 被誤判為 C:\a\bc 的上層。
            if (f.Length <= d.Length) return false;
            if (!f.StartsWith(d, StringComparison.OrdinalIgnoreCase)) return false;
            return f[d.Length] == '\\';
        }

        /// <summary>正規化成「反斜線、無結尾分隔符、已消 . 與 ..」；非絕對路徑回 null。</summary>
        internal static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var p = path.Trim().Replace('/', '\\');
            string prefix;
            string rest;
            if (p.StartsWith("\\\\"))
            {
                // UNC：\\server\share\...
                prefix = "\\\\";
                rest = p.Substring(2);
            }
            else if (p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':' && p[2] == '\\')
            {
                prefix = p.Substring(0, 2) + "\\";
                rest = p.Substring(3);
            }
            else return null;

            var stack = new List<string>();
            foreach (var seg in rest.Split('\\'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                {
                    if (stack.Count == 0) return null; // 往根目錄之上：不合法，視為不過
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }
                stack.Add(seg);
            }
            var joined = string.Join("\\", stack);
            if (prefix == "\\\\") return stack.Count == 0 ? null : "\\\\" + joined;
            return stack.Count == 0 ? prefix.TrimEnd('\\') : prefix + joined;
        }
    }
}
