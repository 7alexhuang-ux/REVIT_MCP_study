using System.Collections.Generic;

namespace RevitMCP.Core.Writeback
{
    // IM 回寫 Revit：外掛內部錯誤碼與白話文字。規格：docs/IM_WRITEBACK.md、IM docs/spec/revit-writeback.md §8.2、§12.2。
    // 純資料，不依賴 Revit API。

    public static class WritebackErrorCodes
    {
        public const string NotACopy = "not_a_copy";
        public const string CopyUnregistered = "copy_unregistered";
        public const string CopyRevoked = "copy_revoked";
        public const string CopyProjectMismatch = "copy_project_mismatch";
        public const string CopyOutsideFolder = "copy_outside_folder";
        public const string WorksharedAttached = "workshared_attached";
        public const string DocumentReadOnly = "document_read_only";
        public const string DocumentNone = "document_none";
        public const string ParamNotAllowed = "param_not_allowed";

        private static readonly Dictionary<string, string> Messages = new Dictionary<string, string>
        {
            { NotACopy, "這個檔案不是 IM 回寫複本。請先按『建立 IM 回寫複本』，再在複本上更新。" },
            { CopyUnregistered, "這個檔案的複本編號沒有在 IM 登記。請重新建立 IM 回寫複本。" },
            { CopyRevoked, "這個複本已被管理者撤銷，不能再更新。請重新建立 IM 回寫複本。" },
            { CopyProjectMismatch, "這個複本屬於別的專案。" },
            { CopyOutsideFolder, "複本必須放在指定的複本資料夾底下。" },
            { WorksharedAttached, "這是共用中央檔（或它的本機副檔），寫入會影響所有人。請改用分離後的複本。" },
            { DocumentReadOnly, "這個檔案是唯讀的。" },
            { DocumentNone, "目前沒有開啟的 Revit 文件。" },
            { ParamNotAllowed, "這個參數不在 IM 回寫的允許清單內，已拒絕寫入。" },
        };

        /// <summary>錯誤碼對應的白話文字；不認得的碼回碼本身。</summary>
        public static string MessageOf(string code)
        {
            if (code == null) return string.Empty;
            string m;
            return Messages.TryGetValue(code, out m) ? m : code;
        }
    }
}
