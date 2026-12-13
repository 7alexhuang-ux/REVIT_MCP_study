using System;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.21：export_levels 用的純函式（不依賴 Revit API，可單元測試）。
    /// </summary>
    public static class LevelMath
    {
        /// <summary>
        /// Level 線在視圖 uv 中是否水平（|v1−v0| ≤ tol）。剖面／立面視圖裡 Level 線一定是水平線（高度＝Elevation）；
        /// 不水平代表 uv 投影或曲線取錯，輸出 horizontalInView＝false 供檢查。單位同輸入（呼叫端用英呎或公尺皆可，tol 同單位）。
        /// </summary>
        public static bool IsHorizontalInView(double v0, double v1, double tol)
        {
            return Math.Abs(v1 - v0) <= Math.Abs(tol);
        }

        /// <summary>
        /// Level 線的 v 座標應等於「Level 高度 − 視圖原點高度」（視圖 up＝+Z 時，剖面／立面視圖成立；up 不是 +Z 時回 null＝無法預期）。
        /// upZ 是視圖 Up 向量的 Z 分量，|upZ−1| 大於 1e-6 視為不是垂直視圖。回傳預期 v（英呎）。
        /// </summary>
        public static double? ExpectedV(double levelElevationFt, double viewOriginZFt, double upZ)
        {
            if (Math.Abs(upZ - 1.0) > 1e-6) return null;
            return levelElevationFt - viewOriginZFt;
        }
    }
}
