using System;
using Autodesk.Revit.UI;
using RevitDrawingExport.Server;

namespace RevitDrawingExport
{
    /// <summary>
    /// 獨立外掛進入點：啟動時在 127.0.0.1 開服務（預設 port 8973，可用環境變數 REVIT_DRAWING_EXPORT_PORT 覆寫）。
    /// 任何失敗（含 port 被占）都靜默略過，不跳視窗、不影響 Revit 啟動。沒有 UI（無功能區按鈕）。
    /// </summary>
    public class Application : IExternalApplication
    {
        public const int DefaultPort = 8973;
        private DrawingServer _server;

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                int port = DefaultPort;
                int envPort;
                if (int.TryParse(Environment.GetEnvironmentVariable("REVIT_DRAWING_EXPORT_PORT"), out envPort) && envPort > 1024 && envPort < 65536)
                    port = envPort;

                var handler = new RevitCommandHandler();
                var ev = ExternalEvent.Create(handler);
                handler.Attach(ev);
                _server = new DrawingServer(port, handler);
                _server.TryStart();
            }
            catch (Exception ex)
            {
                Log.Error("OnStartup 失敗（已略過）", ex);
            }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try { if (_server != null) _server.Stop(); } catch { }
            return Result.Succeeded;
        }
    }
}
