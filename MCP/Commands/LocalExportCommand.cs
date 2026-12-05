#nullable disable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using RevitMCP.Core;
using RevitMCP.Core.IssueManager;

namespace RevitMCP.Commands
{
    /// <summary>
    /// 功能區「匯出版本包（本機）」：免登入、不連網，把目前模型輸出成 Issue Manager 的 .imbundle.zip（模型 GLB＋參數）。
    /// 規格：Issue Manager repo docs/spec/revit-exporter.md；ADR D-016。匯出沿用既有 BundleExporter（每個 Revit 步驟各自一次 ExternalEvent），
    /// 所以 MCP 服務關閉時也能用。這個指令不修改模型（設計選項匯出用的暫存視圖由既有指令以 TransactionGroup 還原）。
    /// Revit 實機尚未驗證。
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class LocalExportCommand : IExternalCommand
    {
        private static LocalExportWindow _window;
        private static string _windowDocumentKey;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var uiApp = commandData.Application;
                var doc = uiApp.ActiveUIDocument == null ? null : uiApp.ActiveUIDocument.Document;
                if (doc == null || doc.IsFamilyDocument)
                {
                    TaskDialog.Show(LocalExportStrings.WindowTitle, "請先開啟一個 Revit 專案文件（族群文件不能輸出）。");
                    return Result.Cancelled;
                }

                var key = doc.Title + "|" + doc.PathName;
                if (_window != null)
                {
                    if (string.Equals(_windowDocumentKey, key, StringComparison.Ordinal)) { _window.Activate(); return Result.Succeeded; }
                    if (_window.IsBusy)
                    {
                        TaskDialog.Show(LocalExportStrings.WindowTitle, "上一份文件還在輸出中，請等它完成或取消後再開啟。");
                        return Result.Cancelled;
                    }
                    _window.Close();
                }

                // 只需要文件標題與路徑（比對「輸出途中使用者切到別的文件」），不收集圖紙與視圖（那很貴，而且本版不輸出圖說）。
                var snapshot = new ProjectSnapshot { DocumentTitle = doc.Title, DocumentPath = doc.PathName };
                var settingsPath = LocalExportSettings.DefaultPath();
                var services = new LocalExportWindowServices
                {
                    Settings = LocalExportSettings.Load(settingsPath),
                    SettingsPath = settingsPath,
                    DocumentTitle = doc.Title,
                    Log = text => Logger.Info(text),
                    Run = (input, progress, ct) => new LocalExportRunner(toolVersion: Assembly.GetExecutingAssembly().GetName().Version.ToString())
                        .RunAsync(input, new RevitBundleExportSteps(uiApp, snapshot), new RevitApiThreadRunner(), progress, ct),
                    BrowseFolder = BrowseFolder,
                    RevealFile = RevealFile,
                    CopyText = text => { try { System.Windows.Clipboard.SetText(text ?? ""); } catch (Exception) { } },
                };
                var window = new LocalExportWindow(services);
                new WindowInteropHelper(window) { Owner = uiApp.MainWindowHandle };
                window.Closed += (s, e) => { _window = null; _windowDocumentKey = null; };
                _window = window;
                _windowDocumentKey = key;
                window.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Logger.Error("開啟匯出版本包（本機）視窗失敗：" + ex.GetType().Name);
                message = "開啟視窗失敗：" + ex.Message;
                TaskDialog.Show(LocalExportStrings.WindowTitle, message);
                return Result.Failed;
            }
        }

        private static void RevealFile(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false });
                else if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = false });
            }
            catch (Exception ex) { Logger.Error("開啟資料夾失敗：" + ex.GetType().Name); }
        }

        /// <summary>
        /// 資料夾選擇：專案沒有參考 WinForms（改 csproj 會牽動全專案），用反射呼叫 Revit 行程內已載入的 System.Windows.Forms
        /// （同 CameraManagerPanelControl 的色彩對話框做法）。失敗或取消回 null。
        /// </summary>
        private static string BrowseFolder(string initial)
        {
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "System.Windows.Forms");
                if (assembly == null) assembly = Assembly.Load("System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                var type = assembly.GetType("System.Windows.Forms.FolderBrowserDialog");
                using (var dialog = (IDisposable)Activator.CreateInstance(type))
                {
                    type.GetProperty("Description").SetValue(dialog, "選擇版本包要存放的資料夾", null);
                    if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial)) type.GetProperty("SelectedPath").SetValue(dialog, initial, null);
                    var result = type.GetMethod("ShowDialog", Type.EmptyTypes).Invoke(dialog, null);
                    return result != null && result.ToString() == "OK" ? (string)type.GetProperty("SelectedPath").GetValue(dialog, null) : null;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("開啟資料夾選擇視窗失敗：" + ex.GetType().Name);
                return null;
            }
        }
    }
}
