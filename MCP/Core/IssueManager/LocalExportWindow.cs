#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
// Nice3point SDK 的全域 using 帶入 Autodesk.Revit.DB，下列名稱會與 WPF 同名，明確指向 WPF。
using Grid = System.Windows.Controls.Grid;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using ProgressBar = System.Windows.Controls.ProgressBar;
using Orientation = System.Windows.Controls.Orientation;
using WpfVisibility = System.Windows.Visibility;

namespace RevitMCP.Core.IssueManager
{
    /// <summary>「匯出版本包（本機）」視窗需要的外部服務（Revit、檔案總管、資料夾對話框都從這裡注入，測試時換成假的）。</summary>
    public sealed class LocalExportWindowServices
    {
        public LocalExportSettings Settings { get; set; } = new LocalExportSettings();
        /// <summary>設定檔路徑；null＝不存檔（測試用）。</summary>
        public string SettingsPath { get; set; }
        public string DocumentTitle { get; set; } = "";
        public Func<DateTime> Today { get; set; } = () => DateTime.Today;
        /// <summary>實際匯出（Revit 步驟＋打包）。</summary>
        public Func<LocalExportInput, IExportProgress, CancellationToken, Task<LocalExportOutcome>> Run { get; set; }
        /// <summary>「瀏覽」：回傳選到的資料夾；取消回 null。</summary>
        public Func<string, string> BrowseFolder { get; set; }
        /// <summary>在檔案總管顯示這個 zip。</summary>
        public Action<string> RevealFile { get; set; }
        public Action<string> CopyText { get; set; }
        public Action<string> Log { get; set; }
    }

    /// <summary>
    /// 「匯出版本包（本機）」對話框（IM docs/spec/revit-exporter.md §2）。每個欄位的預設值來自 <see cref="LocalExportSettings"/>，按「輸出」時寫回。
    /// 不引用 Revit API，所以能在單元測試中建構並檢查控制項狀態。
    /// </summary>
    public sealed class LocalExportWindow : Window
    {
        public const string StageNone = "（不指定，上傳時再選）";

        private readonly LocalExportWindowServices _services;
        private readonly LocalExportSettings _settings;
        private CancellationTokenSource _cts;
        private bool _running;
        private bool _versionEdited;
        private bool _loading = true;
        private string _lastZip;

        internal readonly TextBox ProjectCodeBox = new TextBox { MinWidth = 260 };
        internal readonly ComboBox FormatBox = new ComboBox { MinWidth = 200 };
        internal readonly TextBox VersionBox = new TextBox { MinWidth = 160 };
        internal readonly Button RegenerateButton = MakeButton("重新產生");
        internal readonly TextBox LabelBox = new TextBox { MinWidth = 360 };
        internal readonly ComboBox StageBox = new ComboBox { MinWidth = 220 };
        internal readonly TextBox ExportedByBox = new TextBox { MinWidth = 220 };
        internal readonly CheckBox TestDataBox = new CheckBox { Content = "這是測試資料（網站每頁會標「測試資料，不是真實專案」）" };
        internal readonly TextBox FolderBox = new TextBox { MinWidth = 360 };
        internal readonly Button BrowseButton = MakeButton("瀏覽…");
        internal readonly CheckBox ModelBox = new CheckBox { Content = "3D 模型（GLB）" };
        internal readonly CheckBox DesignOptionsBox = new CheckBox { Content = "含設計選項", Margin = new Thickness(24, 0, 0, 0) };
        internal readonly CheckBox ParamsBox = new CheckBox { Content = "參數與面積表（params.json）" };
        internal readonly CheckBox OpenFolderBox = new CheckBox { Content = "輸出完成後開啟資料夾" };
        internal readonly TextBlock ProblemsText = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
        internal readonly TextBlock StatusText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        /// <summary>失敗時才出現的「詳細資料」可展開區塊（系統原因，可能是英文）；預設收合。</summary>
        internal readonly TextBlock DetailText = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DimGray, MaxWidth = 620, Margin = new Thickness(0, 4, 0, 0) };
        internal readonly Expander DetailExpander = new Expander { Header = "詳細資料", IsExpanded = false, Visibility = WpfVisibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        internal readonly ProgressBar Progress = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Visibility = WpfVisibility.Collapsed };
        internal readonly Button ExportButton = MakeButton("輸出");
        internal readonly Button CancelButton = MakeButton("取消");
        internal readonly Button CloseButton = MakeButton("關閉");
        internal readonly Button RevealButton = MakeButton("開啟資料夾");
        internal readonly Button CopyVersionButton = MakeButton("複製版本號");

        public bool IsBusy { get { return _running; } }

        public LocalExportWindow(LocalExportWindowServices services)
        {
            _services = services ?? throw new ArgumentNullException("services");
            _settings = services.Settings ?? new LocalExportSettings();
            Title = "匯出版本包（本機）";
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxWidth = 760;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            WpfRenderFix.ForceSoftwareRendering(this);
            Content = BuildLayout();
            LoadFromSettings();
            WireEvents();
            _loading = false;
            Refresh();
        }

        private static Button MakeButton(string text) { return new Button { Content = text, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), MinWidth = 88 }; }

        private static FrameworkElement Row(string label, params UIElement[] content)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(caption, 0);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var item in content)
            {
                if (item is FrameworkElement element && !(item is CheckBox)) element.Margin = new Thickness(0, 0, 8, 0);
                panel.Children.Add(item);
            }
            Grid.SetColumn(panel, 1);
            row.Children.Add(caption);
            row.Children.Add(panel);
            return row;
        }

        private UIElement BuildLayout()
        {
            FormatBox.Items.Add("v{n}（接續上一號）");
            FormatBox.Items.Add("{YYYYMMDD}-{nn}（日期＋當天流水號）");
            StageBox.Items.Add(StageNone);
            StageBox.Items.Add("PD　規劃設計");
            StageBox.Items.Add("SD　基本設計");
            StageBox.Items.Add("DD　細部設計");
            ProjectCodeBox.ToolTip = "要和 Issue Manager 專案的「專案代碼」相同，否則網站匯入時會被擋下確認。不會從檔名猜。";

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock
            {
                Text = "把目前的 Revit 模型輸出成 Issue Manager「版本包」（.imbundle.zip）：免登入、不需要網路。完成後到網站「版本包」頁拖進去就能匯入。",
                TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Margin = new Thickness(0, 0, 0, 12)
            });
            root.Children.Add(Row("專案代碼", ProjectCodeBox));
            root.Children.Add(Row("版本號格式", FormatBox));
            root.Children.Add(Row("版本號", VersionBox, RegenerateButton));
            root.Children.Add(Row("備註（選填）", LabelBox));
            root.Children.Add(Row("階段", StageBox));
            root.Children.Add(Row("輸出人", ExportedByBox));
            root.Children.Add(Row("", TestDataBox));
            root.Children.Add(Row("輸出資料夾", FolderBox, BrowseButton));
            root.Children.Add(Row("要輸出的內容", ModelBox));
            root.Children.Add(Row("", DesignOptionsBox));
            root.Children.Add(Row("", ParamsBox));
            root.Children.Add(Row("", new TextBlock { Text = "圖說 PDF 本版不輸出；要圖說請用「上傳到 Issue Manager」。", Foreground = System.Windows.Media.Brushes.DimGray }));
            root.Children.Add(Row("", OpenFolderBox));
            root.Children.Add(ProblemsText);
            root.Children.Add(Progress);
            root.Children.Add(StatusText);
            DetailExpander.Content = DetailText;
            root.Children.Add(DetailExpander);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ExportButton);
            buttons.Children.Add(CancelButton);
            buttons.Children.Add(RevealButton);
            buttons.Children.Add(CopyVersionButton);
            buttons.Children.Add(CloseButton);
            root.Children.Add(buttons);
            return root;
        }

        private void LoadFromSettings()
        {
            ProjectCodeBox.Text = _settings.ProjectCode ?? "";
            FormatBox.SelectedIndex = _settings.VersionFormat == LocalExportSettings.FormatDate ? 1 : 0;
            VersionBox.Text = _settings.SuggestVersion(_settings.ProjectCode, _services.Today());
            StageBox.SelectedIndex = _settings.Stage == "PD" ? 1 : _settings.Stage == "SD" ? 2 : _settings.Stage == "DD" ? 3 : 0;
            ExportedByBox.Text = string.IsNullOrWhiteSpace(_settings.ExportedBy) ? Environment.UserName : _settings.ExportedBy;
            TestDataBox.IsChecked = _settings.IsTestData;
            FolderBox.Text = LocalExportSettings.ResolveOutputFolder(_settings.OutputFolder, _settings.ProjectCode);
            ModelBox.IsChecked = _settings.IncludeModel;
            DesignOptionsBox.IsChecked = _settings.IncludeDesignOptions;
            ParamsBox.IsChecked = _settings.IncludeParams;
            OpenFolderBox.IsChecked = _settings.OpenFolderAfter;
        }

        private void WireEvents()
        {
            ProjectCodeBox.TextChanged += (s, e) =>
            {
                if (_loading) return;
                if (!_versionEdited) VersionBox.Text = _settings.SuggestVersion(ProjectCodeBox.Text, _services.Today());
                // 輸出資料夾還是預設值（沒被使用者改過）就跟著專案代碼走。
                if (string.IsNullOrWhiteSpace(_settings.OutputFolder)) FolderBox.Text = LocalExportSettings.DefaultOutputFolder(ProjectCodeBox.Text);
                Refresh();
            };
            FormatBox.SelectionChanged += (s, e) =>
            {
                if (_loading) return;
                _settings.VersionFormat = FormatBox.SelectedIndex == 1 ? LocalExportSettings.FormatDate : LocalExportSettings.FormatCounter;
                _versionEdited = false;
                VersionBox.Text = _settings.SuggestVersion(ProjectCodeBox.Text, _services.Today());
                Refresh();
            };
            VersionBox.TextChanged += (s, e) => { if (_loading) return; _versionEdited = true; Refresh(); };
            RegenerateButton.Click += (s, e) => { _versionEdited = false; VersionBox.Text = _settings.SuggestVersion(ProjectCodeBox.Text, _services.Today()); Refresh(); };
            LabelBox.TextChanged += (s, e) => Refresh();
            StageBox.SelectionChanged += (s, e) => Refresh();
            ExportedByBox.TextChanged += (s, e) => Refresh();
            FolderBox.TextChanged += (s, e) => { if (!_loading && !_running) { _settings.OutputFolder = FolderBox.Text.Trim() == LocalExportSettings.DefaultOutputFolder(ProjectCodeBox.Text) ? "" : FolderBox.Text.Trim(); } Refresh(); };
            BrowseButton.Click += (s, e) =>
            {
                var picked = _services.BrowseFolder == null ? null : _services.BrowseFolder(FolderBox.Text);
                if (!string.IsNullOrWhiteSpace(picked)) FolderBox.Text = picked;
            };
            ModelBox.Click += (s, e) => Refresh();
            ParamsBox.Click += (s, e) => Refresh();
            DesignOptionsBox.Click += (s, e) => Refresh();
            ExportButton.Click += async (s, e) => await RunExportAsync();
            CancelButton.Click += (s, e) => { if (_cts != null) { StatusText.Text = "正在取消…（已開始的 3D 模型匯出無法中斷，會做完才停）"; _cts.Cancel(); } };
            CloseButton.Click += (s, e) => Close();
            RevealButton.Click += (s, e) => { if (_lastZip != null && _services.RevealFile != null) _services.RevealFile(_lastZip); };
            CopyVersionButton.Click += (s, e) => { if (_services.CopyText != null) _services.CopyText(VersionBox.Text); };
            Closing += (s, e) =>
            {
                if (_running) { e.Cancel = true; StatusText.Text = "匯出進行中，請先按「取消」或等它完成。"; }
            };
        }

        internal LocalExportInput CurrentInput()
        {
            var stages = new[] { "", "PD", "SD", "DD" };
            return new LocalExportInput
            {
                ProjectCode = ProjectCodeBox.Text.Trim(),
                Version = VersionBox.Text,
                Label = LabelBox.Text.Trim(),
                Stage = stages[Math.Max(0, StageBox.SelectedIndex)],
                ExportedBy = ExportedByBox.Text.Trim(),
                IsTestData = TestDataBox.IsChecked == true,
                OutputFolder = FolderBox.Text.Trim(),
                IncludeModel = ModelBox.IsChecked == true,
                IncludeDesignOptions = ModelBox.IsChecked == true && DesignOptionsBox.IsChecked == true,
                IncludeParams = ParamsBox.IsChecked == true,
            };
        }

        /// <summary>依目前欄位更新「輸出」按鈕與問題清單（白話）。</summary>
        internal void Refresh()
        {
            if (_loading) return;
            DesignOptionsBox.IsEnabled = !_running && ModelBox.IsChecked == true;
            var problems = LocalExportRunner.Validate(CurrentInput());
            ProblemsText.Text = string.Join("\n", problems);
            ProblemsText.Visibility = problems.Count == 0 ? WpfVisibility.Collapsed : WpfVisibility.Visible;
            var editable = !_running;
            foreach (var control in new UIElement[] { ProjectCodeBox, FormatBox, VersionBox, RegenerateButton, LabelBox, StageBox, ExportedByBox, TestDataBox, FolderBox, BrowseButton, ModelBox, ParamsBox, OpenFolderBox })
                control.IsEnabled = editable;
            ExportButton.IsEnabled = editable && problems.Count == 0;
            CancelButton.IsEnabled = _running;
            CloseButton.IsEnabled = !_running;
            RevealButton.IsEnabled = !_running && _lastZip != null;
            CopyVersionButton.IsEnabled = !_running && _lastZip != null;
        }

        private void ShowDetail(string text)
        {
            DetailText.Text = text ?? "";
            DetailExpander.IsExpanded = false;
            DetailExpander.Visibility = string.IsNullOrEmpty(text) ? WpfVisibility.Collapsed : WpfVisibility.Visible;
        }

        private void SaveSettings(LocalExportInput input)
        {
            _settings.ProjectCode = input.ProjectCode;
            _settings.ExportedBy = input.ExportedBy;
            _settings.Stage = input.Stage;
            _settings.IsTestData = input.IsTestData;
            _settings.IncludeModel = input.IncludeModel;
            _settings.IncludeDesignOptions = DesignOptionsBox.IsChecked == true;
            _settings.IncludeParams = input.IncludeParams;
            _settings.OpenFolderAfter = OpenFolderBox.IsChecked == true;
            _settings.OutputFolder = input.OutputFolder == LocalExportSettings.DefaultOutputFolder(input.ProjectCode) ? "" : input.OutputFolder;
            if (_services.SettingsPath != null && !_settings.TrySave(_services.SettingsPath) && _services.Log != null)
                _services.Log("[LocalExport] 設定檔寫不進去（不影響這次輸出）");
        }

        private async Task RunExportAsync()
        {
            if (_running || _services.Run == null) return;
            var input = CurrentInput();
            if (LocalExportRunner.Validate(input).Count > 0) { Refresh(); return; }
            SaveSettings(input);
            _running = true;
            _lastZip = null;
            _cts = new CancellationTokenSource();
            Progress.Visibility = WpfVisibility.Visible;
            Progress.Value = 0;
            StatusText.Text = "開始輸出…";
            ShowDetail(null);
            Refresh();
            try
            {
                var outcome = await _services.Run(input, new WindowProgress(this), _cts.Token);
                _lastZip = outcome.ZipPath;
                _settings.RememberVersion(input.ProjectCode, input.Version);
                if (_services.SettingsPath != null) _settings.TrySave(_services.SettingsPath);
                StatusText.Text = DescribeSuccess(outcome);
                if (OpenFolderBox.IsChecked == true && _services.RevealFile != null) _services.RevealFile(outcome.ZipPath);
                // 下一次的版本號預先算好；使用者沒改過版本號時，連同畫面一起更新。
                _versionEdited = false;
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "已取消，沒有留下任何檔案。";
            }
            catch (Exception ex)
            {
                if (_services.Log != null) _services.Log("[LocalExport] 輸出失敗：" + ex.GetType().Name);
                StatusText.Text = "輸出失敗：" + FriendlyMessage(ex, input.OutputFolder) + "\n（沒有留下半成品）";
                ShowDetail(DetailFor(ex));
            }
            finally
            {
                _running = false;
                if (_cts != null) _cts.Dispose();
                _cts = null;
                Progress.Visibility = WpfVisibility.Collapsed;
                Refresh();
            }
        }

        /// <summary>
        /// 只顯示白話原因，不顯示例外類別名或堆疊（revit-exporter.md §5）。
        /// 資料夾寫不進去的情況一律用全中文說明；Windows 回傳的英文系統原因不放在這裡，改放「詳細資料」（見 <see cref="DetailFor"/>）。
        /// </summary>
        public static string FriendlyMessage(Exception ex, string folder)
        {
            if (ex is UnauthorizedAccessException)
                return "沒有權限寫入「" + folder + "」。這個資料夾可能是唯讀的，或被其他程式、權限設定擋住。請按「瀏覽…」改選一個自己可以寫入的資料夾（例如「文件」底下）。";
            if (ex is DirectoryNotFoundException)
                return "找不到資料夾「" + folder + "」，可能是網路磁碟機沒有連上或資料夾已被移除。請按「瀏覽…」改選其他資料夾。";
            if (ex is IOException)
            {
                var win32 = ex.HResult & 0xFFFF;   // 39、112＝磁碟空間不足
                if (win32 == 39 || win32 == 112)
                    return "「" + folder + "」所在的磁碟空間不足，寫不下版本包。請清出空間，或按「瀏覽…」改選其他磁碟。";
                return "寫入「" + folder + "」時發生錯誤，檔案可能正被其他程式使用，或磁碟、網路連線有問題。請稍後重試，或按「瀏覽…」換一個資料夾。";
            }
            return string.IsNullOrWhiteSpace(ex.Message) ? "發生未預期的錯誤，詳情請看 MCP 日誌。" : ex.Message;
        }

        /// <summary>
        /// 「詳細資料」可展開區塊的內容：只有檔案／權限類錯誤才有（Windows 的系統原因，可能是英文），其他回 null。
        /// 不含例外類別名與堆疊。
        /// </summary>
        public static string DetailFor(Exception ex)
        {
            if ((ex is UnauthorizedAccessException || ex is IOException) && !string.IsNullOrWhiteSpace(ex.Message))
                return "系統回報的原因（給需要排查的人看）：\n" + ex.Message;
            return null;
        }

        public static string DescribeSuccess(LocalExportOutcome outcome)
        {
            var lines = new List<string>
            {
                "完成：版本 " + outcome.Version + "，" + LocalBundleWriter.SizeText(outcome.ZipBytes),
                outcome.ZipPath,
                "模型：" + (outcome.ModelIncluded ? "已輸出" : "未輸出") + "　參數與面積表：" + (outcome.ParamsIncluded ? "已輸出" : "未輸出") + "　圖說：未輸出",
            };
            if (outcome.Warnings.Count > 0) { lines.Add("提醒（" + outcome.Warnings.Count + "）："); lines.AddRange(outcome.Warnings.Take(8).Select(w => "．" + w)); }
            lines.Add("下一步：到 Issue Manager 網站「版本包」頁，把這個檔案拖進去。");
            return string.Join("\n", lines);
        }

        private sealed class WindowProgress : IExportProgress
        {
            private readonly LocalExportWindow _window;
            public WindowProgress(LocalExportWindow window) { _window = window; }
            public void Report(string text, int step, int totalSteps)
            {
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_window._running) return;   // 已結束：不要讓遲到的進度訊息蓋掉結果
                    _window.StatusText.Text = "（" + step + "／" + totalSteps + "）" + text;
                    _window.Progress.Value = totalSteps <= 0 ? 0 : Math.Min(100, step * 100.0 / totalSteps);
                }));
            }
        }
    }
}

namespace RevitMCP.Core.IssueManager
{
    /// <summary>「匯出版本包（本機）」的功能區文字（IM docs/spec/revit-exporter.md §2）。</summary>
    public static class LocalExportStrings
    {
        public const string WindowTitle = "匯出版本包（本機）";
        public const string ButtonText = "匯出版本包\n（本機）";
        public const string ButtonTooltip = "免登入、不需要網路：把目前模型輸出成 Issue Manager 版本包（.imbundle.zip，含 3D 模型 GLB 與參數），存在本機資料夾，再到網站「版本包」頁拖進去。不需要開啟 MCP 服務。";
    }
}
