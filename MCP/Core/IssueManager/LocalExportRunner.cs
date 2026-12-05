#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitMCP.Core.IssueManager
{
    /// <summary>對話框收集到的一次輸出設定。</summary>
    public sealed class LocalExportInput
    {
        public string ProjectCode { get; set; }
        public string Version { get; set; }
        public string Label { get; set; }
        public string Stage { get; set; }
        public string ExportedBy { get; set; }
        public bool IsTestData { get; set; }
        public string OutputFolder { get; set; }
        public bool IncludeModel { get; set; } = true;
        public bool IncludeDesignOptions { get; set; } = true;
        public bool IncludeParams { get; set; } = true;
    }

    public sealed class LocalExportOutcome
    {
        public string ZipPath { get; set; }
        public long ZipBytes { get; set; }
        public string Version { get; set; }
        public bool ModelIncluded { get; set; }
        public bool ParamsIncluded { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
        public JObject Manifest { get; set; }
    }

    /// <summary>
    /// 「匯出版本包（本機）」的流程（IM docs/spec/revit-exporter.md §2～§5）：
    /// 重用既有 <see cref="BundleExporter"/> 匯出 model.glb＋params.json 到暫存資料夾，再交給 <see cref="LocalBundleWriter"/> 打包成 im-export-bundle/1。
    /// 取消或失敗一律刪掉暫存資料夾與沒寫完的 zip，不留半成品。不引用 Revit API（步驟與執行緒由呼叫端注入）。
    /// </summary>
    public sealed class LocalExportRunner
    {
        private readonly Func<DateTimeOffset> _now;
        private readonly string _tempRoot;
        private readonly string _toolVersion;

        public LocalExportRunner(string tempRoot = null, Func<DateTimeOffset> now = null, string toolVersion = "0.1.0")
        {
            _tempRoot = tempRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitMCP", "issue-manager", "local-export");
            _now = now ?? (() => DateTimeOffset.Now);
            _toolVersion = toolVersion;
        }

        /// <summary>輸出前先檢查，回傳白話問題清單（空＝可輸出）；對話框用它即時停用按鈕。</summary>
        public static List<string> Validate(LocalExportInput input)
        {
            return LocalBundleWriter.Validate(ToRequest(input, null, null, null, DateTimeOffset.Now, "", ""));
        }

        private static LocalBundleRequest ToRequest(LocalExportInput input, string modelPath, string paramsPath, double[] origin, DateTimeOffset at, string revitFile, string revitVersion)
        {
            return new LocalBundleRequest
            {
                ProjectCode = input.ProjectCode,
                Version = input.Version,
                Label = input.Label,
                Stage = input.Stage,
                ExportedByName = input.ExportedBy,
                IsTestData = input.IsTestData,
                OutputFolder = input.OutputFolder,
                // 驗證階段還沒有檔案：用「要不要輸出」決定有沒有內容。
                ModelPath = modelPath ?? (input.IncludeModel ? "(pending)" : null),
                ParamsPath = paramsPath ?? (input.IncludeParams ? "(pending)" : null),
                OriginOffsetMeters = origin ?? new double[] { 0, 0, 0 },
                ExportedAt = at, RevitFile = revitFile, RevitVersion = revitVersion
            };
        }

        public async Task<LocalExportOutcome> RunAsync(LocalExportInput input, IBundleExportSteps steps, IApiThreadRunner runner,
            IExportProgress progress, CancellationToken ct)
        {
            if (input == null) throw new ArgumentNullException("input");
            var problems = Validate(input);
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("\n", problems));
            progress = progress ?? new NullExportProgress();

            var work = Path.Combine(_tempRoot, "local-" + Guid.NewGuid().ToString("N"));
            try
            {
                var request = new ExportRequest
                {
                    IncludeModel = input.IncludeModel,
                    IncludeDesignOptions = input.IncludeDesignOptions,
                    IncludeParams = input.IncludeParams,
                    SkipViewPositions = true,   // 版本包格式沒有視圖位置檔（revit-exporter.md §7）
                    IncludeSheetLayout = false,
                };
                var exported = await new BundleExporter(_now).ExportAsync(request, steps, runner, work, progress, ct).ConfigureAwait(false);

                var model = exported.Files.FirstOrDefault(f => f.Kind == BundleFile.Glb);
                var prm = exported.Files.FirstOrDefault(f => f.Kind == BundleFile.Params);
                var origin = ReadOrigin(exported.Manifest);
                var doc = exported.Manifest["revitDoc"] as JObject;

                ct.ThrowIfCancellationRequested();
                progress.Report("打包成版本包（.imbundle.zip）", 1, 1);
                var written = LocalBundleWriter.Write(ToRequest(input, model == null ? null : model.Path, prm == null ? null : prm.Path, origin, _now(),
                    doc == null ? "" : (string)doc["title"], doc == null ? "" : (string)doc["versionNumber"]));

                var outcome = new LocalExportOutcome
                {
                    ZipPath = written.ZipPath, ZipBytes = written.ZipBytes, Version = input.Version,
                    ModelIncluded = model != null, ParamsIncluded = prm != null, Manifest = written.Manifest
                };
                var warnings = exported.Manifest["warnings"] as JArray;
                if (warnings != null) outcome.Warnings.AddRange(warnings.Select(w => (string)w).Where(w => !string.IsNullOrWhiteSpace(w)));
                outcome.Warnings.AddRange(written.Warnings);
                if (prm != null && model == null)
                    outcome.Warnings.Add("只輸出了參數、沒有 3D 模型：網站匯入時會略過參數檔（要有模型才對得上構件）。請同時勾選 3D 模型。");
                return outcome;
            }
            finally
            {
                TryDeleteDirectory(work);
            }
        }

        private static double[] ReadOrigin(JObject manifest)
        {
            var array = manifest == null ? null : manifest["originOffsetMeters"] as JArray;
            if (array == null || array.Count != 3) return new double[] { 0, 0, 0 };
            return array.Select(v => (double)v).ToArray();
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
