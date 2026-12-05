#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace RevitMCP.Core.IssueManager
{
    /// <summary>
    /// 「匯出版本包（本機）」對話框的預設值與記憶（IM spec docs/spec/revit-exporter.md §2、§8；ALEX RULE：每個欄位的預設值都可由使用者改，不寫死）。
    /// 存在 %APPDATA%\RevitMCP\local-export.json；檔案壞掉、欄位缺漏都回預設，不丟例外。
    /// 不引用 Revit API，可離線測試。
    /// </summary>
    public sealed class LocalExportSettings
    {
        public const string FileName = "local-export.json";
        public const string FormatCounter = "n";      // v{n}
        public const string FormatDate = "date";      // {YYYYMMDD}-{nn}

        public string ProjectCode { get; set; } = "";
        public string VersionFormat { get; set; } = FormatCounter;
        /// <summary>依專案代碼（不分大小寫）記的最後一個流水號，給 v{n} 用。</summary>
        public Dictionary<string, int> LastCounter { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>依專案代碼記的最後一個日期版本號（例 20261206-02），給 {YYYYMMDD}-{nn} 用。</summary>
        public Dictionary<string, string> LastDateVersion { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string ExportedBy { get; set; } = "";
        /// <summary>空字串＝不指定（上傳時再選）。只接受 PD／SD／DD。</summary>
        public string Stage { get; set; } = "";
        /// <summary>空字串＝用預設 文件\IM-Bundles\&lt;專案代碼&gt;\。</summary>
        public string OutputFolder { get; set; } = "";
        public bool IncludeModel { get; set; } = true;
        public bool IncludeDesignOptions { get; set; } = true;
        public bool IncludeParams { get; set; } = true;
        public bool IsTestData { get; set; } = false;
        public bool OpenFolderAfter { get; set; } = true;

        public static string DefaultPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RevitMCP", FileName);
        }

        /// <summary>預設輸出資料夾：文件\IM-Bundles\&lt;專案代碼&gt;\（專案代碼已清成合法資料夾名）。</summary>
        public static string DefaultOutputFolder(string projectCode)
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var code = string.IsNullOrWhiteSpace(projectCode) ? "未命名專案" : LocalBundleWriter.SanitizeFileName(projectCode);
            return Path.Combine(documents, "IM-Bundles", code);
        }

        /// <summary>實際要寫入的資料夾：使用者填的優先，沒填用預設。</summary>
        public static string ResolveOutputFolder(string configured, string projectCode)
        {
            return string.IsNullOrWhiteSpace(configured) ? DefaultOutputFolder(projectCode) : configured.Trim();
        }

        public static LocalExportSettings Load(string path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return new LocalExportSettings();
                var loaded = JsonConvert.DeserializeObject<LocalExportSettings>(File.ReadAllText(path, Encoding.UTF8));
                return Normalize(loaded);
            }
            catch (Exception)
            {
                return new LocalExportSettings();
            }
        }

        /// <summary>寫不進去（權限、唯讀）時回 false，不影響這次匯出。</summary>
        public bool TrySave(string path)
        {
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, JsonConvert.SerializeObject(this, Formatting.Indented), new UTF8Encoding(false));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static LocalExportSettings Normalize(LocalExportSettings s)
        {
            if (s == null) return new LocalExportSettings();
            s.ProjectCode = (s.ProjectCode ?? "").Trim();
            s.ExportedBy = (s.ExportedBy ?? "").Trim();
            s.OutputFolder = (s.OutputFolder ?? "").Trim();
            if (s.VersionFormat != FormatCounter && s.VersionFormat != FormatDate) s.VersionFormat = FormatCounter;
            if (s.Stage != "PD" && s.Stage != "SD" && s.Stage != "DD") s.Stage = "";
            s.LastCounter = s.LastCounter == null
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(s.LastCounter, StringComparer.OrdinalIgnoreCase);
            s.LastDateVersion = s.LastDateVersion == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(s.LastDateVersion, StringComparer.OrdinalIgnoreCase);
            return s;
        }

        /// <summary>依目前格式與本機記的最後一號算下一個版本號（只是建議值，使用者可改；網站匯入時還有撞號處理）。</summary>
        public string SuggestVersion(string projectCode, DateTime today)
        {
            var key = (projectCode ?? "").Trim();
            if (VersionFormat == FormatDate)
            {
                var stamp = today.ToString("yyyyMMdd");
                string last;
                var serial = 1;
                if (LastDateVersion.TryGetValue(key, out last))
                {
                    var match = Regex.Match(last ?? "", @"^(\d{8})-(\d+)$");
                    if (match.Success && match.Groups[1].Value == stamp) serial = int.Parse(match.Groups[2].Value) + 1;
                }
                return stamp + "-" + serial.ToString("00");
            }
            int counter;
            return "v" + ((LastCounter.TryGetValue(key, out counter) ? counter : 0) + 1);
        }

        /// <summary>輸出成功後記下這次用的版本號，下次依它接續（使用者手改的號碼只要符合格式也會被接續）。</summary>
        public void RememberVersion(string projectCode, string version)
        {
            var key = (projectCode ?? "").Trim();
            if (key.Length == 0 || string.IsNullOrEmpty(version)) return;
            var counter = Regex.Match(version, @"^v(\d+)$");
            if (counter.Success)
            {
                int number;
                if (int.TryParse(counter.Groups[1].Value, out number))
                {
                    int previous;
                    if (!LastCounter.TryGetValue(key, out previous) || number > previous) LastCounter[key] = number;
                }
                return;
            }
            if (Regex.IsMatch(version, @"^\d{8}-\d+$")) LastDateVersion[key] = version;
        }

        /// <summary>與網站 validateManifest 相同的版本號規則：1–24 字、不含「/」、頭尾沒有空白。合法回 null。</summary>
        public static string ValidateVersion(string version)
        {
            if (string.IsNullOrEmpty(version)) return "請填版本號。";
            if (version.Length > 24) return "版本號不能超過 24 個字。";
            if (version.Contains("/")) return "版本號不能包含「/」。";
            if (version != version.Trim()) return "版本號的頭尾不能有空白。";
            return null;
        }
    }
}
