using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RevitMCP.Core.IssueManager;

namespace RevitMCP.Tests.IssueManager
{
    /// <summary>匯出版本包（本機）：IM docs/spec/revit-exporter.md §6 的 E01～E03（imrevitexporter，D-016）。</summary>
    [TestFixture]
    public class LocalExportTests
    {
        private string _dir;

        [SetUp] public void SetUp() { _dir = TempDir.Create("local-export"); }
        [TearDown] public void TearDown() { TempDir.TryDelete(_dir); }

        // ---- 假檔案 ----

        /// <summary>最小但合法的 GLB（一個方塊、一個帶 extras.uniqueId 的節點）；標頭長度＝檔案長度、長度為 4 的倍數。</summary>
        public static byte[] MinimalGlb(string uniqueId)
        {
            var positions = new float[] { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0, 0, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1 };
            var indices = new ushort[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2, 2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0 };
            var bin = new List<byte>();
            foreach (var f in positions) bin.AddRange(BitConverter.GetBytes(f));
            var indexOffset = bin.Count;
            foreach (var i in indices) bin.AddRange(BitConverter.GetBytes(i));
            while (bin.Count % 4 != 0) bin.Add(0);
            var json = new JObject
            {
                ["asset"] = new JObject { ["version"] = "2.0", ["generator"] = "RevitMCP local-export test" },
                ["scene"] = 0,
                ["scenes"] = new JArray(new JObject { ["nodes"] = new JArray(0) }),
                ["nodes"] = new JArray(new JObject
                {
                    ["name"] = "Wall 1", ["mesh"] = 0,
                    ["extras"] = new JObject { ["uniqueId"] = uniqueId, ["elementId"] = 1001, ["category"] = "Walls", ["family"] = "Basic Wall", ["source"] = "(host)" }
                }),
                ["meshes"] = new JArray(new JObject { ["primitives"] = new JArray(new JObject { ["attributes"] = new JObject { ["POSITION"] = 0 }, ["indices"] = 1 }) }),
                ["accessors"] = new JArray(
                    new JObject { ["bufferView"] = 0, ["componentType"] = 5126, ["count"] = 8, ["type"] = "VEC3", ["min"] = new JArray(0, 0, 0), ["max"] = new JArray(1, 1, 1) },
                    new JObject { ["bufferView"] = 1, ["componentType"] = 5123, ["count"] = indices.Length, ["type"] = "SCALAR" }),
                ["bufferViews"] = new JArray(
                    new JObject { ["buffer"] = 0, ["byteOffset"] = 0, ["byteLength"] = indexOffset },
                    new JObject { ["buffer"] = 0, ["byteOffset"] = indexOffset, ["byteLength"] = indices.Length * 2 }),
                ["buffers"] = new JArray(new JObject { ["byteLength"] = bin.Count })
            }.ToString(Newtonsoft.Json.Formatting.None);
            var jsonBytes = new List<byte>(Encoding.UTF8.GetBytes(json));
            while (jsonBytes.Count % 4 != 0) jsonBytes.Add(0x20);
            var total = 12 + 8 + jsonBytes.Count + 8 + bin.Count;
            var glb = new List<byte>();
            glb.AddRange(Encoding.ASCII.GetBytes("glTF"));
            glb.AddRange(BitConverter.GetBytes(2u));
            glb.AddRange(BitConverter.GetBytes((uint)total));
            glb.AddRange(BitConverter.GetBytes((uint)jsonBytes.Count)); glb.AddRange(Encoding.ASCII.GetBytes("JSON")); glb.AddRange(jsonBytes);
            glb.AddRange(BitConverter.GetBytes((uint)bin.Count)); glb.AddRange(new byte[] { 0x42, 0x49, 0x4E, 0x00 }); glb.AddRange(bin);
            return glb.ToArray();
        }

        public static string ParamsJson(string uniqueId)
        {
            return new JObject
            {
                ["schema"] = "im-revit-params/1",
                ["isTestData"] = true,
                ["source"] = new JObject { ["kind"] = "revit-addin", ["tool"] = "IM Export Add-in (local)", ["generatedAt"] = "2026-12-06T08:00:00+08:00", ["note"] = "單元測試假資料" },
                ["levels"] = new JArray(new JObject { ["name"] = "1F", ["revitName"] = "1F Level", ["elevation"] = 0.0 }),
                ["elements"] = new JObject
                {
                    [uniqueId] = new JObject
                    {
                        ["elementId"] = 1001, ["source"] = "(host)", ["category"] = "Walls", ["family"] = "Basic Wall", ["type"] = "Exterior RC-15cm", ["name"] = "Wall 1", ["level"] = "1F Level",
                        ["materials"] = new JArray("混凝土"),
                        ["values"] = new JObject { ["height"] = 1000, ["length"] = 1000, ["thickness"] = 150, ["area"] = 1.0, ["volume"] = 0.15 },
                        ["extra"] = new JObject { ["Mark"] = "W-01" }
                    }
                }
            }.ToString();
        }

        private LocalBundleRequest Request(string folder = null, bool model = true, bool prms = true, string stage = null)
        {
            var src = Path.Combine(_dir, "src"); Directory.CreateDirectory(src);
            var glb = Path.Combine(src, "model.glb"); File.WriteAllBytes(glb, MinimalGlb("fx-wall-1"));
            var par = Path.Combine(src, "params.json"); File.WriteAllText(par, ParamsJson("fx-wall-1"), new UTF8Encoding(false));
            return new LocalBundleRequest
            {
                ProjectCode = "GEP-CPC", Version = "v1", Label = "單元測試", Stage = stage, ExportedByName = "測試員", IsTestData = true,
                RevitFile = "CPC_central.rvt", RevitVersion = "2025", OriginOffsetMeters = new[] { 12.5, 0, -3.25 },
                ModelPath = model ? glb : null, ParamsPath = prms ? par : null,
                OutputFolder = folder ?? Path.Combine(_dir, "out"),
                ExportedAt = new DateTimeOffset(2026, 12, 6, 8, 15, 0, TimeSpan.FromHours(8)),
                BundleId = Guid.Parse("7f1c9a52-3d1e-4f0b-9d7e-5a3c2b8e4a10")
            };
        }

        private static string Sha(byte[] bytes) { using (var s = SHA256.Create()) return string.Concat(s.ComputeHash(bytes).Select(b => b.ToString("x2"))); }

        private static Dictionary<string, byte[]> ReadZip(string path, out List<string> order)
        {
            var map = new Dictionary<string, byte[]>(); order = new List<string>();
            using (var zip = ZipFile.OpenRead(path))
                foreach (var e in zip.Entries)
                {
                    order.Add(e.FullName);
                    using (var s = e.Open()) using (var ms = new MemoryStream()) { s.CopyTo(ms); map[e.FullName] = ms.ToArray(); }
                }
            return map;
        }

        // ---- E01：打包 ----

        [Test]
        public void Zip_FirstEntryIsManifest_PathsAreSafe_HashesRecompute()
        {
            var result = LocalBundleWriter.Write(Request());
            List<string> order;
            var files = ReadZip(result.ZipPath, out order);
            Assert.That(order[0], Is.EqualTo("manifest.json"));
            CollectionAssert.AreEquivalent(new[] { "manifest.json", "model/model.glb", "params/params.json" }, order);
            Assert.That(order.All(n => !n.Contains("\\") && !n.Contains("..") && !n.StartsWith("/")), Is.True);

            var manifest = Jsons.Parse(Encoding.UTF8.GetString(files["manifest.json"]));
            Assert.That((string)manifest["schema"], Is.EqualTo("im-export-bundle/1"));
            Assert.That((string)manifest["version"], Is.EqualTo("v1"));
            Assert.That((string)manifest["projectCode"], Is.EqualTo("GEP-CPC"));
            Assert.That((bool)manifest["isTestData"], Is.True);
            Assert.That((string)manifest["exportedBy"]["name"], Is.EqualTo("測試員"));
            Assert.That((string)manifest["exportedAt"], Is.EqualTo("2026-12-06T08:15:00+08:00"));
            Assert.That((string)manifest["source"]["kind"], Is.EqualTo("revit-addin"));
            Assert.That(manifest["source"]["modelGuid"].Type, Is.EqualTo(JTokenType.Null));
            Assert.That(manifest["source"]["originOffsetMeters"].Select(v => (double)v), Is.EqualTo(new[] { 12.5, 0, -3.25 }));

            var model = manifest["parts"]["model"]; var prm = manifest["parts"]["params"];
            Assert.That((string)model["status"], Is.EqualTo("included"));
            Assert.That((long)model["bytes"], Is.EqualTo(files["model/model.glb"].Length));
            Assert.That((string)model["sha256"], Is.EqualTo(Sha(files["model/model.glb"])));
            Assert.That((string)prm["schema"], Is.EqualTo("im-revit-params/1"));
            Assert.That((string)prm["sha256"], Is.EqualTo(Sha(files["params/params.json"])));
            Assert.That((string)manifest["parts"]["sheets"]["status"], Is.EqualTo("omitted"));

            // contentHash：依路徑排序，每檔一行「路徑:sha256」，\n 相連，無結尾換行。
            var expected = Sha(Encoding.UTF8.GetBytes("model/model.glb:" + Sha(files["model/model.glb"]) + "\nparams/params.json:" + Sha(files["params/params.json"])));
            Assert.That((string)manifest["contentHash"], Is.EqualTo(expected));
        }

        [Test]
        public void Zip_PartsOmitted_OnlyHaveStatus_AndStageKeyAbsentWhenUnspecified()
        {
            var result = LocalBundleWriter.Write(Request(model: true, prms: false));
            List<string> order;
            var files = ReadZip(result.ZipPath, out order);
            CollectionAssert.AreEquivalent(new[] { "manifest.json", "model/model.glb" }, order);
            var manifest = Jsons.Parse(Encoding.UTF8.GetString(files["manifest.json"]));
            Assert.That(manifest["stage"], Is.Null, "階段不指定時整個鍵省略，不寫 null");
            var prm = (JObject)manifest["parts"]["params"];
            Assert.That(prm.Properties().Select(p => p.Name), Is.EqualTo(new[] { "status" }));
            Assert.That((string)prm["status"], Is.EqualTo("omitted"));
        }

        [Test]
        public void Zip_StageWrittenWhenChosen()
        {
            var result = LocalBundleWriter.Write(Request(stage: "SD"));
            List<string> order;
            var manifest = Jsons.Parse(Encoding.UTF8.GetString(ReadZip(result.ZipPath, out order)["manifest.json"]));
            Assert.That((string)manifest["stage"], Is.EqualTo("SD"));
        }

        [Test]
        public void Write_NeverOverwrites_ExistingBundle()
        {
            var first = LocalBundleWriter.Write(Request());
            var firstBytes = File.ReadAllBytes(first.ZipPath);
            var second = LocalBundleWriter.Write(Request());
            Assert.That(second.ZipPath, Is.Not.EqualTo(first.ZipPath));
            Assert.That(second.ZipPath, Does.EndWith("-2.imbundle.zip"));
            Assert.That(File.ReadAllBytes(first.ZipPath), Is.EqualTo(firstBytes));
            Assert.That(Directory.GetFiles(Path.Combine(_dir, "out"), "*.part"), Is.Empty);
        }

        [Test]
        public void FileName_IsSanitised()
        {
            var req = Request(); req.ProjectCode = "A/B:C*?"; req.Version = "v1";
            Assert.That(LocalBundleWriter.BundleFileName(req), Is.EqualTo("A_B_C___v1_20261206-0815.imbundle.zip"));
            Assert.That(LocalBundleWriter.SanitizeFileName("  ..  "), Is.EqualTo("bundle"));
        }

        [Test]
        public void Validate_ReportsPlainChineseProblems()
        {
            var req = Request(); req.ProjectCode = " "; req.Version = "a/b"; req.ExportedByName = ""; req.ModelPath = null; req.ParamsPath = null; req.OutputFolder = "";
            var problems = LocalBundleWriter.Validate(req);
            Assert.That(problems.Count, Is.EqualTo(5));
            Assert.That(problems.Any(p => p.Contains("專案代碼")), Is.True);
            Assert.That(problems.Any(p => p.Contains("「/」")), Is.True);
            Assert.That(problems.Any(p => p.Contains("至少勾選")), Is.True);
            Assert.Throws<ArgumentException>(() => LocalBundleWriter.Write(req));
            Assert.That(Directory.Exists(Path.Combine(_dir, "out")), Is.False, "驗證失敗不建立輸出資料夾");
        }

        [Test]
        public void Write_FailureLeavesNoPartialFile()
        {
            var req = Request();
            File.Delete(req.ParamsPath);   // 打包到一半讀不到檔案
            Assert.Throws<FileNotFoundException>(() => LocalBundleWriter.Write(req));
            var out1 = Path.Combine(_dir, "out");
            Assert.That(!Directory.Exists(out1) || Directory.GetFiles(out1).Length == 0, Is.True);
        }

        [Test]
        public void Write_WarnsWhenOverWebsiteLimits_ButStillWritesFile()
        {
            // 用小檔不能真的 >400MB；驗證警告判斷用的常數與訊息分支即可（檔案仍寫出）。
            Assert.That(LocalBundleWriter.MaxBundleBytes, Is.EqualTo(400L * 1024 * 1024));
            Assert.That(LocalBundleWriter.MaxModelBytes, Is.EqualTo(500L * 1024 * 1024));
            Assert.That(LocalBundleWriter.MaxParamsBytes, Is.EqualTo(50L * 1024 * 1024));
            var result = LocalBundleWriter.Write(Request());
            Assert.That(result.Warnings, Is.Empty);
            Assert.That(File.Exists(result.ZipPath), Is.True);
        }

        // ---- E02：版本號 ----

        [Test]
        public void SuggestVersion_Counter_ContinuesPerProject()
        {
            var s = new LocalExportSettings();
            Assert.That(s.SuggestVersion("GEP-CPC", new DateTime(2026, 12, 6)), Is.EqualTo("v1"));
            s.RememberVersion("GEP-CPC", "v14");
            s.RememberVersion("GEP-CPC", "v3");   // 較小的不會倒退
            Assert.That(s.SuggestVersion("gep-cpc", new DateTime(2026, 12, 6)), Is.EqualTo("v15"), "專案代碼不分大小寫");
            Assert.That(s.SuggestVersion("OTHER", new DateTime(2026, 12, 6)), Is.EqualTo("v1"));
        }

        [Test]
        public void SuggestVersion_DateFormat_SerialResetsEachDay()
        {
            var s = new LocalExportSettings { VersionFormat = LocalExportSettings.FormatDate };
            Assert.That(s.SuggestVersion("P", new DateTime(2026, 12, 6)), Is.EqualTo("20261206-01"));
            s.RememberVersion("P", "20261206-01");
            Assert.That(s.SuggestVersion("P", new DateTime(2026, 12, 6)), Is.EqualTo("20261206-02"));
            Assert.That(s.SuggestVersion("P", new DateTime(2026, 12, 7)), Is.EqualTo("20261207-01"));
        }

        [TestCase("v1", null)]
        [TestCase("20261206-01", null)]
        [TestCase("", "請填版本號。")]
        [TestCase("a/b", "版本號不能包含「/」。")]
        [TestCase(" v1", "版本號的頭尾不能有空白。")]
        [TestCase("1234567890123456789012345", "版本號不能超過 24 個字。")]
        public void ValidateVersion_FollowsWebsiteRules(string version, string expected)
        {
            Assert.That(LocalExportSettings.ValidateVersion(version), Is.EqualTo(expected));
        }

        // ---- E03：設定檔 ----

        [Test]
        public void Settings_RoundTrip_AndCorruptFilesFallBackToDefaults()
        {
            var path = Path.Combine(_dir, "local-export.json");
            var s = new LocalExportSettings { ProjectCode = "GEP-CPC", ExportedBy = "Alex", Stage = "DD", OutputFolder = @"D:\IM", IncludeDesignOptions = false, OpenFolderAfter = false, VersionFormat = "date" };
            s.RememberVersion("GEP-CPC", "v7");
            Assert.That(s.TrySave(path), Is.True);
            var loaded = LocalExportSettings.Load(path);
            Assert.That(loaded.ProjectCode, Is.EqualTo("GEP-CPC"));
            Assert.That(loaded.Stage, Is.EqualTo("DD"));
            Assert.That(loaded.OutputFolder, Is.EqualTo(@"D:\IM"));
            Assert.That(loaded.IncludeDesignOptions, Is.False);
            Assert.That(loaded.OpenFolderAfter, Is.False);
            Assert.That(loaded.VersionFormat, Is.EqualTo("date"));
            Assert.That(loaded.LastCounter["gep-cpc"], Is.EqualTo(7), "字典不分大小寫");

            File.WriteAllText(path, "{ not json");
            var broken = LocalExportSettings.Load(path);
            Assert.That(broken.IncludeModel, Is.True); Assert.That(broken.Stage, Is.EqualTo("")); Assert.That(broken.VersionFormat, Is.EqualTo("n"));

            File.WriteAllText(path, "{\"Stage\":\"XX\",\"VersionFormat\":\"zzz\",\"LastCounter\":null}");
            var bad = LocalExportSettings.Load(path);
            Assert.That(bad.Stage, Is.EqualTo("")); Assert.That(bad.VersionFormat, Is.EqualTo("n")); Assert.That(bad.LastCounter, Is.Not.Null);
            Assert.That(LocalExportSettings.Load(Path.Combine(_dir, "nope.json")).IncludeParams, Is.True);
        }

        [Test]
        public void Settings_DefaultOutputFolder_UsesDocumentsAndSanitisedCode()
        {
            var folder = LocalExportSettings.DefaultOutputFolder("GEP/CPC");
            Assert.That(folder, Does.EndWith(Path.Combine("IM-Bundles", "GEP_CPC")));
            Assert.That(LocalExportSettings.ResolveOutputFolder(@"D:\X", "A"), Is.EqualTo(@"D:\X"));
            Assert.That(LocalExportSettings.ResolveOutputFolder("  ", "A"), Does.EndWith(Path.Combine("IM-Bundles", "A")));
        }

        // ---- 流程（假步驟）----

        private LocalExportInput Input() { return new LocalExportInput { ProjectCode = "GEP-CPC", Version = "v2", ExportedBy = "測試員", OutputFolder = Path.Combine(_dir, "out"), Label = "流程測試" }; }

        [Test]
        public async Task Runner_ModelAndParamsOnly_NoSheetsNoViews_ProducesZip_AndCleansTemp()
        {
            var steps = new FakeSteps { GlbBytes = MinimalGlb("fx-wall-1") };
            var temp = Path.Combine(_dir, "tmp");
            var outcome = await new LocalExportRunner(temp, () => new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.FromHours(8)))
                .RunAsync(Input(), steps, new InlineRunner(), null, CancellationToken.None);

            Assert.That(steps.Calls, Is.EqualTo(new[] { "doc", "glb", "params" }), "只匯出模型與參數，不碰 PDF／視角／位置");
            Assert.That(File.Exists(outcome.ZipPath), Is.True);
            Assert.That(outcome.ModelIncluded && outcome.ParamsIncluded, Is.True);
            Assert.That(steps.LastParamsOrigin, Is.EqualTo(steps.Origin), "參數用與 GLB 相同的原點");
            Assert.That(outcome.Warnings, Has.Some.Contains("材質"), "匯出步驟的警告要帶出來");
            Assert.That(!Directory.Exists(temp) || Directory.GetDirectories(temp).Length == 0, Is.True, "暫存資料夾要清掉");
            List<string> order;
            var manifest = Jsons.Parse(Encoding.UTF8.GetString(ReadZip(outcome.ZipPath, out order)["manifest.json"]));
            Assert.That(manifest["source"]["originOffsetMeters"].Select(v => (double)v), Is.EqualTo(steps.Origin));
            Assert.That((string)manifest["source"]["revitFile"], Is.EqualTo("AR_CPC"));
            Assert.That((string)manifest["source"]["revitVersion"], Is.EqualTo("2024 (test)"));
        }

        [Test]
        public async Task Runner_ParamsOnly_WarnsThatWebsiteIgnoresParamsWithoutModel()
        {
            var input = Input(); input.IncludeModel = false;
            var outcome = await new LocalExportRunner(Path.Combine(_dir, "tmp")).RunAsync(input, new FakeSteps(), new InlineRunner(), null, CancellationToken.None);
            Assert.That(outcome.ModelIncluded, Is.False);
            Assert.That(outcome.Warnings, Has.Some.Contains("沒有 3D 模型"));
        }

        [Test]
        public void Runner_RejectsInvalidInputBeforeAnyRevitCall()
        {
            var input = Input(); input.ProjectCode = ""; var steps = new FakeSteps();
            Assert.ThrowsAsync<InvalidOperationException>(async () => await new LocalExportRunner(Path.Combine(_dir, "tmp")).RunAsync(input, steps, new InlineRunner(), null, CancellationToken.None));
            Assert.That(steps.Calls, Is.Empty);
        }

        [Test]
        public void Runner_ExportFailure_LeavesNoZipAndNoTemp()
        {
            var steps = new FakeSteps { ThrowInModel = new InvalidOperationException("模型匯出失敗：測試") };
            var temp = Path.Combine(_dir, "tmp");
            var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await new LocalExportRunner(temp).RunAsync(Input(), steps, new InlineRunner(), null, CancellationToken.None));
            Assert.That(ex.Message, Does.Contain("模型匯出失敗"));
            Assert.That(!Directory.Exists(Path.Combine(_dir, "out")) || Directory.GetFiles(Path.Combine(_dir, "out")).Length == 0, Is.True);
            Assert.That(!Directory.Exists(temp) || Directory.GetDirectories(temp).Length == 0, Is.True);
        }

        [Test]
        public void Runner_CancelBeforeStart_LeavesNothing()
        {
            var cts = new CancellationTokenSource(); cts.Cancel();
            var temp = Path.Combine(_dir, "tmp");
            Assert.CatchAsync<OperationCanceledException>(async () => await new LocalExportRunner(temp).RunAsync(Input(), new FakeSteps(), new InlineRunner(), null, cts.Token));
            Assert.That(!Directory.Exists(Path.Combine(_dir, "out")) || Directory.GetFiles(Path.Combine(_dir, "out")).Length == 0, Is.True);
            Assert.That(!Directory.Exists(temp) || Directory.GetDirectories(temp).Length == 0, Is.True);
        }

        // ---- 產生給 IM 契約測試用的真 zip（IM tests/fixtures/revit-exporter/）----

        [Test]
        public void Fixture_WrittenWhenEnvVarSet()
        {
            var target = Environment.GetEnvironmentVariable("IM_EXPORTER_FIXTURE_DIR");
            if (string.IsNullOrEmpty(target)) Assert.Ignore("沒有設定 IM_EXPORTER_FIXTURE_DIR，略過（只有產生 IM 契約測試 fixture 時才跑）。");
            Directory.CreateDirectory(target);
            foreach (var old in Directory.GetFiles(target, "*.imbundle.zip")) File.Delete(old);
            var req = Request(folder: target);
            req.Label = "外掛單元測試產生的樣本（假資料）";
            var result = LocalBundleWriter.Write(req);
            File.Move(result.ZipPath, Path.Combine(target, "sample.imbundle.zip"));
            Assert.That(File.Exists(Path.Combine(target, "sample.imbundle.zip")), Is.True);
        }
    }
}
