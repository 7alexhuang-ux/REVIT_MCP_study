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
                StringAssert.Contains("沒有權限寫入", window.StatusText.Text);
                StringAssert.Contains("改選一個自己可以寫入的資料夾", window.StatusText.Text);
                StringAssert.DoesNotContain("Exception", window.StatusText.Text);
                StringAssert.DoesNotContain("存取被拒", window.StatusText.Text);   // 系統原因放在「詳細資料」，不在主訊息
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

        private static bool HasAsciiLetterWord(string text)
        {
            // 白話訊息不該夾著英文系統原因（資料夾路徑本身可以有英文，所以先把路徑拿掉再檢查）。
            return System.Text.RegularExpressions.Regex.IsMatch(text.Replace(@"D:\Revit 唯讀", ""), "[A-Za-z]{3,}");
        }

        [Test]
        public void FriendlyMessage_ReadOnlyFolder_IsAllChinese_AndEnglishReasonGoesToDetail()
        {
            var english = new UnauthorizedAccessException(@"Access to the path 'D:\Revit 唯讀\x.part' is denied.");
            var message = LocalExportWindow.FriendlyMessage(english, @"D:\Revit 唯讀");
            StringAssert.Contains(@"D:\Revit 唯讀", message);
            StringAssert.Contains("沒有權限寫入", message);
            StringAssert.Contains("瀏覽", message);
            Assert.That(HasAsciiLetterWord(message), Is.False, "訊息裡不能有英文系統原因：" + message);
            StringAssert.DoesNotContain("Access", message);
            StringAssert.DoesNotContain("UnauthorizedAccess", message);
            var detail = LocalExportWindow.DetailFor(english);
            StringAssert.Contains("Access to the path", detail);
            StringAssert.DoesNotContain("UnauthorizedAccessException", detail);   // 不放例外類別名
        }

        [Test]
        public void FriendlyMessage_OtherFileErrors_AreAllChinese()
        {
            foreach (var ex in new Exception[]
            {
                new DirectoryNotFoundException("Could not find a part of the path 'Z:\\x'."),
                new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)),
                new IOException("The process cannot access the file because it is being used by another process."),
            })
            {
                var message = LocalExportWindow.FriendlyMessage(ex, @"D:\Revit 唯讀");
                Assert.That(HasAsciiLetterWord(message), Is.False, ex.GetType().Name + " 的訊息有英文：" + message);
                StringAssert.Contains(@"D:\Revit 唯讀", message);
                StringAssert.Contains(ex.Message, LocalExportWindow.DetailFor(ex));
            }
            StringAssert.Contains("磁碟空間不足", LocalExportWindow.FriendlyMessage(new IOException("full", unchecked((int)0x80070070)), "D:\\X"));
            StringAssert.Contains("找不到資料夾", LocalExportWindow.FriendlyMessage(new DirectoryNotFoundException("x"), "D:\\X"));
            Assert.That(LocalExportWindow.DetailFor(new InvalidOperationException("模型匯出沒有產生有效的 GLB 檔。")), Is.Null);
        }

        [Test]
        public void Failure_ShowsDetailExpander_Collapsed_AndNextRunHidesIt()
        {
            RunSta(() =>
            {
                var fail = true;
                var window = new LocalExportWindow(Services(run: (input, progress, ct) =>
                {
                    if (fail) throw new UnauthorizedAccessException("Access to the path 'x' is denied.");
                    return Task.FromResult(new LocalExportOutcome { ZipPath = Path.Combine(_dir, "ok.imbundle.zip"), ZipBytes = 2048, Version = input.Version, ModelIncluded = true, ParamsIncluded = true });
                }));
                Assert.That(window.DetailExpander.Visibility, Is.EqualTo(System.Windows.Visibility.Collapsed));
                window.ProjectCodeBox.Text = "GEP-CPC";
                window.ExportButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => !window.IsBusy);
                StringAssert.Contains("沒有權限寫入", window.StatusText.Text);
                Assert.That(window.DetailExpander.Visibility, Is.EqualTo(System.Windows.Visibility.Visible));
                Assert.That(window.DetailExpander.IsExpanded, Is.False);
                StringAssert.Contains("Access to the path", window.DetailText.Text);
                fail = false;
                window.ExportButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => !window.IsBusy);
                Assert.That(window.DetailExpander.Visibility, Is.EqualTo(System.Windows.Visibility.Collapsed));
                StringAssert.Contains("2 KB", window.StatusText.Text);
            });
        }

        [TestCase(0L, "0 位元組")]
        [TestCase(300L, "300 位元組")]
        [TestCase(2048L, "2 KB")]
        [TestCase(1024L * 1024 - 1, "1023 KB")]
        [TestCase(1024L * 1024, "1 MB")]
        [TestCase(3L * 1024 * 1024 + 400 * 1024, "3.4 MB")]
        [TestCase(400L * 1024 * 1024, "400 MB")]
        public void SizeText_UsesReadableUnits_NeverZeroMb(long bytes, string expected)
        {
            Assert.That(LocalBundleWriter.SizeText(bytes), Is.EqualTo(expected));
        }

        [Test]
        public void DescribeSuccess_SmallFile_ShowsKb_NotZeroMb()
        {
            var text = LocalExportWindow.DescribeSuccess(new LocalExportOutcome { ZipPath = @"D:\x.imbundle.zip", ZipBytes = 5 * 1024, Version = "v1", ModelIncluded = true, ParamsIncluded = true });
            StringAssert.Contains("5 KB", text);
            StringAssert.DoesNotContain("0 MB", text);
        }

        [Test]
        public void BuildSizeWarnings_FakeSizes_CoverAllThreeLimits()
        {
            const long mb = 1024L * 1024;
            Func<long, long, long, System.Collections.Generic.List<string>> warn = (model, prm, zip) =>
                LocalBundleWriter.BuildSizeWarnings(new[]
                {
                    new LocalBundleWriter.PartInfo { Kind = "model", Bytes = model },
                    new LocalBundleWriter.PartInfo { Kind = "params", Bytes = prm },
                }, zip);
            Assert.That(warn(399 * mb, 49 * mb, 400 * mb), Is.Empty, "剛好 400 MB 不警告");
            var over = warn(399 * mb, 1 * mb, 400 * mb + 1);
            Assert.That(over, Has.Count.EqualTo(1));
            StringAssert.Contains("超過網站一次可匯入的 400 MB", over[0]);
            StringAssert.Contains("這個版本包 400 MB", over[0]);   // 顯示實際大小，不是「0 MB」
            var model = warn(501 * mb, 1 * mb, 100 * mb);
            Assert.That(model, Has.Count.EqualTo(1));
            StringAssert.Contains("500 MB 的上限", model[0]);
            var prm = warn(10 * mb, 51 * mb, 61 * mb);
            Assert.That(prm, Has.Count.EqualTo(1));
            StringAssert.Contains("50 MB 的上限", prm[0]);
            Assert.That(warn(501 * mb, 51 * mb, 450 * mb), Has.Count.EqualTo(3), "三項都超過就三條警告");
        }

        [Test]
        public void ForceSoftwareRendering_DoesNotThrowWithoutHandle_AndWindowStillBuilds()
        {
            RunSta(() =>
            {
                var window = new LocalExportWindow(Services());
                Assert.That(window.ExportButton, Is.Not.Null);
                Assert.DoesNotThrow(() => WpfRenderFix.ForceSoftwareRendering(null));
                // 實際開視窗後 SourceInitialized 會把這個視窗的繪圖改成軟體繪圖（不顯示時沒有 HWND，這裡驗證不會丟例外）。
                var helper = new System.Windows.Interop.WindowInteropHelper(window);
                Assert.DoesNotThrow(() => helper.EnsureHandle());
                var source = System.Windows.Interop.HwndSource.FromHwnd(helper.Handle);
                Assert.That(source, Is.Not.Null);
                Assert.That(WpfRenderFix.Apply(source), Is.True);
                Assert.That(source.CompositionTarget.RenderMode, Is.EqualTo(System.Windows.Interop.RenderMode.SoftwareOnly));
                Assert.That(WpfRenderFix.Apply(null), Is.False, "沒有來源時不丟例外、回 false");
            });
        }
    }
}
