#nullable disable
using System;
using System.Windows;
using System.Windows.Interop;

namespace RevitMCP.Core.IssueManager
{
    /// <summary>
    /// 在 Revit 行程內由外掛自己開的 WPF 視窗，在部分電腦（實測：Windows 11 build 26300＋Revit 2025.4）上
    /// 標題列正常、但視窗本體整片空白（控制項其實存在、能用 UI 自動化操作，只是沒畫出來）。
    /// 2026-12-06 在該機器的 Revit 內逐一試過：預設／明確指定硬體繪圖、指定 Owner、WindowStyle=None、延後給內容、
    /// 獨立 STA 執行緒、NoResize＋SizeToContent 全部空白；只有「視窗自己的 CompositionTarget 明確指定軟體繪圖」
    /// （與 AllowsTransparency 的分層視窗）會畫出來。所以這裡在視窗的 HWND 建立後、第一次繪圖前改成軟體繪圖。
    /// 對話框很簡單，軟體繪圖沒有效能問題；失敗（例外）時維持預設，不影響視窗開啟。
    /// </summary>
    public static class WpfRenderFix
    {
        public static void ForceSoftwareRendering(Window window)
        {
            if (window == null) return;
            window.SourceInitialized += (s, e) => Apply(PresentationSource.FromVisual(window) as HwndSource);
        }

        /// <summary>把一個已建立的 HWND 來源改成軟體繪圖。回傳是否成功（例外時回 false、維持預設）。</summary>
        public static bool Apply(HwndSource source)
        {
            try
            {
                if (source == null || source.CompositionTarget == null) return false;
                source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                return true;
            }
            catch (Exception) { return false; /* 維持預設繪圖；不因此打不開視窗 */ }
        }
    }
}
