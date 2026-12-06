#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitMCP.Core.IssueManager
{
    /// <summary>打包 im-export-bundle/1 需要的資料（全部來自對話框與匯出結果，不含 Revit 物件）。</summary>
    public sealed class LocalBundleRequest
    {
        public string ProjectCode { get; set; }
        public string Version { get; set; }
        public string Label { get; set; }
        /// <summary>PD／SD／DD；空＝不指定（manifest 省略 stage 鍵）。</summary>
        public string Stage { get; set; }
        public string ExportedByName { get; set; }
        public bool IsTestData { get; set; }
        public string RevitFile { get; set; }
        public string RevitVersion { get; set; }
        public string ToolVersion { get; set; } = "0.1.0";
        public double[] OriginOffsetMeters { get; set; } = new double[] { 0, 0, 0 };
        /// <summary>已匯出的 model.glb 路徑；null＝本次沒輸出模型（manifest 標 omitted）。</summary>
        public string ModelPath { get; set; }
        /// <summary>已匯出的 params.json 路徑；null＝沒輸出。</summary>
        public string ParamsPath { get; set; }
        public string OutputFolder { get; set; }
        public DateTimeOffset ExportedAt { get; set; }
        public Guid BundleId { get; set; } = Guid.NewGuid();
    }

    public sealed class LocalBundleResult
    {
        public string ZipPath { get; set; }
        public long ZipBytes { get; set; }
        public JObject Manifest { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// 把 model.glb 與 params.json 打成 im-export-bundle/1 的 .imbundle.zip（IM docs/spec/export-bundle.md §2、docs/spec/revit-exporter.md §3）。
    /// 不引用 Revit API。zip 第一個項目一定是 manifest.json；路徑一律用 /；寫到暫存檔、成功才改名，所以失敗不留半成品；絕不覆蓋既有檔。
    /// </summary>
    public static class LocalBundleWriter
    {
        public const string Schema = "im-export-bundle/1";
        public const string ParamsSchema = "im-revit-params/1";
        public const string ModelEntry = "model/model.glb";
        public const string ParamsEntry = "params/params.json";
        public const string ManifestEntry = "manifest.json";

        // 網站端上限（IM src/lib/export-bundle.ts；export-bundle.md §2.1）。超過只警告、不丟內容。
        public const long MaxBundleBytes = 400L * 1024 * 1024;
        public const long MaxModelBytes = 500L * 1024 * 1024;
        public const long MaxParamsBytes = 50L * 1024 * 1024;

        public const int MaxLabelLength = 200;
        public const int MaxNameLength = 80;
        public const int MaxProjectCodeLength = 60;

        /// <summary>檢查輸入，回傳白話問題清單（空＝可輸出）。</summary>
        public static List<string> Validate(LocalBundleRequest request)
        {
            var problems = new List<string>();
            if (request == null) { problems.Add("沒有輸出設定。"); return problems; }
            if (string.IsNullOrWhiteSpace(request.ProjectCode)) problems.Add("請填專案代碼（要和 Issue Manager 的專案代碼相同）。");
            else if (request.ProjectCode.Trim().Length > MaxProjectCodeLength) problems.Add("專案代碼不能超過 " + MaxProjectCodeLength + " 個字。");
            var version = LocalExportSettings.ValidateVersion(request.Version);
            if (version != null) problems.Add(version);
            if (string.IsNullOrWhiteSpace(request.ExportedByName)) problems.Add("請填輸出人姓名。");
            else if (request.ExportedByName.Trim().Length > MaxNameLength) problems.Add("輸出人姓名不能超過 " + MaxNameLength + " 個字。");
            if (request.Label != null && request.Label.Length > MaxLabelLength) problems.Add("備註不能超過 " + MaxLabelLength + " 個字。");
            if (!string.IsNullOrEmpty(request.Stage) && request.Stage != "PD" && request.Stage != "SD" && request.Stage != "DD") problems.Add("階段只能是 PD、SD、DD 或不指定。");
            if (string.IsNullOrWhiteSpace(request.OutputFolder)) problems.Add("請選擇輸出資料夾。");
            if (request.ModelPath == null && request.ParamsPath == null) problems.Add("請至少勾選一項要輸出的內容（3D 模型或參數）。");
            return problems;
        }

        /// <summary>檔名中不能用的字元換成 _；結果不會是空字串。</summary>
        public static string SanitizeFileName(string name)
        {
            var bad = new HashSet<char>(Path.GetInvalidFileNameChars()) { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
            var chars = (name ?? "").Trim().Select(c => bad.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
            var cleaned = new string(chars).Trim(' ', '.');
            return cleaned.Length == 0 ? "bundle" : cleaned;
        }

        public static string BundleFileName(LocalBundleRequest request)
        {
            return SanitizeFileName(request.ProjectCode) + "_" + SanitizeFileName(request.Version) + "_" + request.ExportedAt.ToString("yyyyMMdd-HHmm") + ".imbundle.zip";
        }

        public static LocalBundleResult Write(LocalBundleRequest request)
        {
            var problems = Validate(request);
            if (problems.Count > 0) throw new ArgumentException(string.Join("\n", problems));
            if (request.OriginOffsetMeters == null || request.OriginOffsetMeters.Length != 3 || request.OriginOffsetMeters.Any(v => double.IsNaN(v) || double.IsInfinity(v)))
                throw new ArgumentException("共用原點必須是三個有限數字。");

            var parts = new List<PartInfo>();
            if (request.ModelPath != null) parts.Add(Describe("model", ModelEntry, request.ModelPath));
            if (request.ParamsPath != null) parts.Add(Describe("params", ParamsEntry, request.ParamsPath));

            var result = new LocalBundleResult();
            var manifest = BuildManifest(request, parts);
            result.Manifest = manifest;

            Directory.CreateDirectory(request.OutputFolder);
            var finalPath = UniquePath(Path.Combine(request.OutputFolder, BundleFileName(request)));
            var partial = finalPath + ".part";
            try
            {
                using (var stream = new FileStream(partial, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, false, new UTF8Encoding(false)))
                {
                    // manifest.json 必須是第一個項目（網站先讀它；export-bundle.md §2.1）。
                    WriteText(zip, ManifestEntry, manifest.ToString(Formatting.Indented));
                    foreach (var part in parts)
                        WriteFile(zip, part.Entry, part.Path, part.Kind == "model" ? CompressionLevel.Fastest : CompressionLevel.Optimal);
                }
                File.Move(partial, finalPath);
            }
            catch (Exception)
            {
                TryDelete(partial);
                TryDelete(finalPath);
                throw;
            }

            result.ZipPath = finalPath;
            result.ZipBytes = new FileInfo(finalPath).Length;
            result.Warnings.AddRange(BuildSizeWarnings(parts, result.ZipBytes));
            return result;
        }

        /// <summary>
        /// 依各部分與整包大小產生「超過網站上限」的白話警告（只警告、不丟內容）。
        /// 獨立成函式是為了能用假的大小直接測試 400／500／50 MB 的判斷，不必真的產生幾百 MB 的檔案。
        /// </summary>
        public static List<string> BuildSizeWarnings(IEnumerable<PartInfo> parts, long zipBytes)
        {
            var warnings = new List<string>();
            foreach (var part in parts ?? Enumerable.Empty<PartInfo>())
            {
                if (part.Kind == "model" && part.Bytes > MaxModelBytes)
                    warnings.Add("3D 模型 " + Megabytes(part.Bytes) + " MB，超過網站單一模型 500 MB 的上限，網站會拒收。可以取消勾選「含設計選項」，或先卸載不需要的連結模型後重新輸出。");
                if (part.Kind == "params" && part.Bytes > MaxParamsBytes)
                    warnings.Add("參數檔 " + Megabytes(part.Bytes) + " MB，超過網站 50 MB 的上限，網站會拒收。");
            }
            if (zipBytes > MaxBundleBytes)
                warnings.Add("這個版本包 " + Megabytes(zipBytes) + " MB，超過網站一次可匯入的 400 MB。可以取消勾選「含設計選項」，或先在 Revit 卸載不需要的連結模型後重新輸出。");
            return warnings;
        }

        /// <summary>
        /// 檔案大小的白話顯示：不到 1 MB 用 KB（例如「2 KB」），1 MB 以上用 MB（例如「3.4 MB」），不會出現「0 MB」。
        /// </summary>
        public static string SizeText(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes + " 位元組";
            if (bytes < 1024L * 1024) return Math.Min(1023L, Math.Max(1L, (long)Math.Round(bytes / 1024.0))).ToString() + " KB";
            return Megabytes(bytes) + " MB";
        }

        public static JObject BuildManifest(LocalBundleRequest request, IReadOnlyList<PartInfo> parts)
        {
            var model = parts.FirstOrDefault(p => p.Kind == "model");
            var prm = parts.FirstOrDefault(p => p.Kind == "params");
            var manifest = new JObject
            {
                ["schema"] = Schema,
                ["bundleId"] = request.BundleId.ToString(),
                ["version"] = request.Version,
                ["label"] = request.Label ?? "",
                ["exportedAt"] = request.ExportedAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz"),
                ["exportedBy"] = new JObject { ["name"] = request.ExportedByName.Trim() },
                ["projectCode"] = request.ProjectCode.Trim(),
                ["isTestData"] = request.IsTestData,
            };
            // 階段沒有預設：不指定就整個省略，不寫 null（revit-exporter.md §3.3）。
            if (!string.IsNullOrEmpty(request.Stage)) manifest["stage"] = request.Stage;
            manifest["source"] = new JObject
            {
                ["kind"] = "revit-addin",
                ["tool"] = "IM Export Add-in (local)",
                ["toolVersion"] = request.ToolVersion,
                ["revitVersion"] = request.RevitVersion,
                ["revitFile"] = request.RevitFile,
                ["modelGuid"] = null,
                ["apsUrn"] = null,
                ["originOffsetMeters"] = new JArray(request.OriginOffsetMeters[0], request.OriginOffsetMeters[1], request.OriginOffsetMeters[2]),
            };
            var partsObject = new JObject
            {
                ["model"] = model == null ? Omitted() : new JObject { ["status"] = "included", ["file"] = model.Entry, ["bytes"] = model.Bytes, ["sha256"] = model.Sha256 },
                ["sheets"] = Omitted(),
                ["params"] = prm == null ? Omitted() : new JObject { ["status"] = "included", ["file"] = prm.Entry, ["schema"] = ParamsSchema, ["bytes"] = prm.Bytes, ["sha256"] = prm.Sha256 },
            };
            manifest["parts"] = partsObject;
            manifest["contentHash"] = ContentHash(parts);
            return manifest;
        }

        private static JObject Omitted() { return new JObject { ["status"] = "omitted" }; }

        /// <summary>全包雜湊（export-bundle.md §2.2）：每檔一行「路徑:sha256」，依字串排序、用 \n 相連（無結尾換行），整段 UTF-8 取 SHA-256。</summary>
        public static string ContentHash(IEnumerable<PartInfo> parts)
        {
            var text = string.Join("\n", parts.Select(p => p.Entry + ":" + p.Sha256).OrderBy(line => line, StringComparer.Ordinal));
            return Hex(Sha256(Encoding.UTF8.GetBytes(text)));
        }

        public sealed class PartInfo
        {
            public string Kind { get; set; }
            public string Entry { get; set; }
            public string Path { get; set; }
            public long Bytes { get; set; }
            public string Sha256 { get; set; }
        }

        public static PartInfo Describe(string kind, string entry, string path)
        {
            using (var stream = File.OpenRead(path))
            {
                using (var sha = SHA256.Create())
                {
                    var hash = sha.ComputeHash(stream);
                    return new PartInfo { Kind = kind, Entry = entry, Path = path, Bytes = stream.Length, Sha256 = Hex(hash) };
                }
            }
        }

        private static void WriteText(ZipArchive zip, string entryName, string text)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            {
                var bytes = new UTF8Encoding(false).GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        private static void WriteFile(ZipArchive zip, string entryName, string path, CompressionLevel level)
        {
            var entry = zip.CreateEntry(entryName, level);
            using (var target = entry.Open())
            using (var source = File.OpenRead(path))
                source.CopyTo(target);
        }

        /// <summary>同名已存在就在 .imbundle.zip 前面加 -2、-3…，絕不覆蓋舊的包。</summary>
        public static string UniquePath(string desired)
        {
            if (!File.Exists(desired)) return desired;
            const string suffix = ".imbundle.zip";
            var stem = desired.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? desired.Substring(0, desired.Length - suffix.Length) : desired;
            for (var i = 2; i < 1000; i++)
            {
                var candidate = stem + "-" + i + suffix;
                if (!File.Exists(candidate)) return candidate;
            }
            throw new IOException("同一分鐘內已有太多同名版本包，請稍後再試或換一個資料夾。");
        }

        private static byte[] Sha256(byte[] data) { using (var sha = SHA256.Create()) return sha.ComputeHash(data); }
        private static string Hex(byte[] bytes) { return string.Concat(bytes.Select(b => b.ToString("x2"))); }
        private static string Megabytes(long bytes) { return (bytes / 1024.0 / 1024.0).ToString("0.#"); }
        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { } }
    }
}
