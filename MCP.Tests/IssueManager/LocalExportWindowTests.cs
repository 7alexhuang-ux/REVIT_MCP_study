using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using NUnit.Framework;
using RevitMCP.Core.IssueManager;

namespace RevitMCP.Tests.IssueManager
{
    /// <summary>
    /// 「匯出版本包（本機）」對話框（WPF）：在 STA 執行緒建構但不顯示，直接操作控制項並讀回狀態（IM spec revit-exporter.md §2、E03）。
    /// 這驗證控制項與設定的綁定，不能取代 Revit 內的實機操作。
    /// </summary>
    [TestFixture]
    public class LocalExportWindowTests
    {
        private string _dir;
        [SetUp] public void SetUp() { _dir = TempDir.Create("local-export-window"); }
        [TearDown] public void TearDown() { TempDir.TryDelete(_dir); }

        private static void RunSta(Action action)
        {
            Exception error = null;
            var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) throw new AssertionException(error.ToString());
        }

        private LocalExportWindowServices Services(LocalExportSettings settings = null, Func<LocalExportInput, IExportProgress, CancellationToken, Task<LocalExportOutcome>> run = null)
        {
            return new LocalExportWindowServices
            {
                Settings = settings ?? new LocalExportSettings(),
                SettingsPath = Path.Combine(_dir, "local-export.json"),
                Today = () => new DateTime(2026, 12, 6),
                Run = run ?? ((input, progress, ct) => Task.FromResult(new LocalExportOutcome { ZipPath = Path.Combine(_dir, "x.imbundle.zip"), ZipBytes = 2048, Version = input.Version, ModelIncluded = input.IncludeModel, ParamsIncluded = input.IncludeParams })),
                Log = s => { }
            };
        }

        /// <summary>跑完非同步工作：在 STA 上抽乾 Dispatcher 直到工作完成。</summary>
        private static void Pump(Func<bool> done, int timeoutMs = 5000)
        {
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Normal, (s, e) =>
            {
                if (done() || DateTime.UtcNow > deadline) frame.Continue = false;
            }, Dispatcher.CurrentDispatcher);
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
        }

        [Test]
        public void Defaults_NothingPrefilledThatCouldMislead_AndExportDisabledUntilValid()
        {
            RunSta(() =>
            {
                var window = new LocalExportWindow(Services());
                Assert.That(window.ProjectCodeBox.Text, Is.EqualTo(""), "專案代碼不從檔名猜");
                Assert.That(window.StageBox.SelectedIndex, Is.EqualTo(0), "階段沒有預設");
                Assert.That(window.StageBox.SelectedItem, Is.EqualTo(LocalExportWindow.StageNone));
                Assert.That(window.VersionBox.Text, Is.EqualTo("v1"));
                Assert.That(window.ModelBox.IsChecked, Is.True);
                Assert.That(window.ParamsBox.IsChecked, Is.True);
                Assert.That(window.ExportButton.IsEnabled, Is.False);
                StringAssert.Contains("專案代碼", window.ProblemsText.Text);

                window.ProjectCodeBox.Text = "GEP-CPC";
                Assert.That(window.ExportButton.IsEnabled, Is.True);
                Assert.That(window.ProblemsText.Text, Is.EqualTo(""));
                StringAssert.EndsWith(Path.Combine("IM-Bundles", "GEP-CPC"), window.FolderBox.Text, "輸出資料夾預設跟著專案代碼");
            });
        }

        [Test]
        public void VersionBox_FollowsFormatAndProject_UntilUserEditsIt()
        {
            RunSta(() =>
            {
                var settings = new LocalExportSettings(); settings.RememberVersion("GEP-CPC", "v14");
                var window = new LocalExportWindow(Services(settings));
                window.ProjectCodeBox.Text = "GEP-CPC";
                Assert.That(window.VersionBox.Text, Is.EqualTo("v15"));
                window.FormatBox.SelectedIndex = 1;
                Assert.That(window.VersionBox.Text, Is.EqualTo("20261206-01"));
                window.VersionBox.Text = "送審版";
                window.ProjectCodeBox.Text = "OTHER";
                Assert.That(window.VersionBox.Text, Is.EqualTo("送審版"), "使用者手改過就不再自動覆蓋");
                window.RegenerateButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.That(window.VersionBox.Text, Is.EqualTo("20261206-01"));
                window.VersionBox.Text = "a/b";
                Assert.That(window.ExportButton.IsEnabled, Is.False);
                StringAssert.Contains("「/」", window.ProblemsText.Text);
            });
        }

        [Test]
        public void NothingToExport_DisablesExport_AndDesignOptionsFollowsModel()
        {
            RunSta(() =>
            {
                var window = new LocalExportWindow(Services(new LocalExportSettings { ProjectCode = "P", ExportedBy = "A" }));
                Assert.That(window.ExportButton.IsEnabled, Is.True);
                window.ModelBox.IsChecked = false; window.ModelBox.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.That(window.DesignOptionsBox.IsEnabled, Is.False, "沒勾模型時設計選項不能勾");
                window.ParamsBox.IsChecked = false; window.ParamsBox.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.That(window.ExportButton.IsEnabled, Is.False);
                StringAssert.Contains("至少勾選", window.ProblemsText.Text);
            });
        }

        [Test]
        public void Export_SavesSettings_RemembersVersion_AndShowsPlainSummary()
        {
            RunSta(() =>
            {
                LocalExportInput seen = null;
                var services = Services(new LocalExportSettings { ProjectCode = "GEP-CPC", ExportedBy = "Alex" }, (input, progress, ct) =>
                {
                    seen = input; progress.Report("匯出 3D 模型", 2, 4);
                    return Task.FromResult(new LocalExportOutcome { ZipPath = Path.Combine(_dir, "a.imbundle.zip"), ZipBytes = 3 * 1024 * 1024, Version = input.Version, ModelIncluded = true, ParamsIncluded = true, Warnings = { "測試警告" } });
                });
                var window = new LocalExportWindow(services);
                window.StageBox.SelectedIndex = 2;
                window.OpenFolderBox.IsChecked = false;
                window.ExportButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => !window.IsBusy && seen != null);

                Assert.That(seen.Stage, Is.EqualTo("SD"));
                Assert.That(seen.ProjectCode, Is.EqualTo("GEP-CPC"));
                StringAssert.Contains("完成", window.StatusText.Text);
                StringAssert.Contains("測試警告", window.StatusText.Text);
                StringAssert.Contains("拖進去", window.StatusText.Text);
                Assert.That(window.RevealButton.IsEnabled, Is.True);
                var saved = LocalExportSettings.Load(services.SettingsPath);
                Assert.That(saved.Stage, Is.EqualTo("SD"));
                Assert.That(saved.OpenFolderAfter, Is.False);
                Assert.That(saved.LastCounter["GEP-CPC"], Is.EqualTo(1), "輸出成功後記下版本號，下次接續");
            });
        }

        [Test]
        public void Export_Failure_ShowsPlainMessage_NoTypeNames()
        {
            RunSta(() =>
            {
                var window = new LocalExportWindow(Services(new LocalExportSettings { ProjectCode = "P", ExportedBy = "A" },
                    (input, progress, ct) => { throw new UnauthorizedAccessException("存取被拒"); }));
                window.ExportButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => window.StatusText.Text.StartsWith("輸出失敗"));
                StringAssert.Contains("請換一個資料夾", window.StatusText.Text);
                StringAssert.DoesNotContain("Exception", window.StatusText.Text);
                StringAssert.Contains("沒有留下半成品", window.StatusText.Text);
                Assert.That(window.ExportButton.IsEnabled, Is.True, "失敗後可以再試");
            });
        }

        [Test]
        public void Export_Cancelled_SaysNothingWasLeft()
        {
            RunSta(() =>
            {
                var started = false;
                var window = new LocalExportWindow(Services(new LocalExportSettings { ProjectCode = "P", ExportedBy = "A" }, async (input, progress, ct) =>
                {
                    started = true;
                    await Task.Delay(5000, ct);
                    return null;
                }));
                window.ExportButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => started, 2000);
                Assert.That(window.IsBusy, Is.True);
                Assert.That(window.CloseButton.IsEnabled, Is.False, "輸出中不能關視窗");
                Assert.That(window.CancelButton.IsEnabled, Is.True);
                window.CancelButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => !window.IsBusy);
                StringAssert.Contains("已取消", window.StatusText.Text);
                StringAssert.Contains("沒有留下", window.StatusText.Text);
            });
        }

        [Test]
        public void FriendlyMessage_HidesExceptionDetails()
        {
            StringAssert.Contains(@"D:\X", LocalExportWindow.FriendlyMessage(new IOException("磁碟已滿"), @"D:\X"));
            Assert.That(LocalExportWindow.FriendlyMessage(new InvalidOperationException("模型匯出沒有產生有效的 GLB 檔。"), "x"), Is.EqualTo("模型匯出沒有產生有效的 GLB 檔。"));
            StringAssert.Contains("MCP 日誌", LocalExportWindow.FriendlyMessage(new Exception(""), "x"));
        }
    }
}
