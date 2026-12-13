using System;
using System.IO;

namespace RevitDrawingExport
{
    /// <summary>極簡檔案日誌：%APPDATA%\RevitDrawingExport\Logs\yyyyMMdd.log。任何失敗都吞掉，不影響 Revit。</summary>
    public static class Log
    {
        private static readonly object Lock = new object();
        private static string _path;

        private static string PathOf()
        {
            if (_path != null) return _path;
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RevitDrawingExport", "Logs");
                Directory.CreateDirectory(dir);
                _path = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd") + ".log");
            }
            catch { _path = Path.Combine(Path.GetTempPath(), "RevitDrawingExport.log"); }
            return _path;
        }

        public static void Info(string msg) { Write("INFO", msg); }
        public static void Error(string msg, Exception ex = null) { Write("ERROR", ex == null ? msg : msg + " | " + ex); }

        private static void Write(string level, string msg)
        {
            try
            {
                lock (Lock) File.AppendAllText(PathOf(), DateTime.Now.ToString("HH:mm:ss.fff") + " [" + level + "] " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}
