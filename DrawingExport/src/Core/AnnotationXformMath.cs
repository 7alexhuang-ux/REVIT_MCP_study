using System;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.7：註記族群符號（Grid Head、Door／Room／Wall／Planting Tag 的框、Generic Annotation）的線座標修正用純函式。
    ///
    /// 實機現象（A101 L1，1:96，export_view_2d 0.7.6 之前）：這類符號內的 polyline 座標不是模型座標——
    /// 一般軸線的軸號圓圓心 ＝ 真圓心 × 97、半徑 ＝ 真半徑 × 96（真半徑 2 ft）；水平／斜向軸線關係又不同。
    ///
    /// 離線推論（由 a101_l1_v5.json 的軸號圓與同元件文字位置反算）：
    ///   觀察座標 ＝ C ＋ S·R·C，其中 C＝真圓心（＝軸號文字位置，已核對 8 條垂直軸、2 條水平軸 4 個圓、1 條斜軸），
    ///   S＝視圖比例 96，R＝符號實例的旋轉。這正是「已經是世界座標的點，又被 OnInstanceBegin 的實例變換
    ///   T(p)＝O ＋ S·R·p（O＝C，註記符號的實例變換含 ×比例）再套一次」的結果。
    /// 所以註記符號的 PolylineSegments／LineSegment／Curve 端點在回呼當下**已是最終座標**，不可再乘實例變換；
    /// 文字（OnText）的 Position 則是符號局部座標，套實例變換後正確（實機：軸號文字位置正確）。
    ///
    /// 判別：註記符號的實例變換帶有比例（基底向量長度 ≠ 1，例如 96）；一般模型族群（門、家具）與連結變換是剛體（長度 1），
    /// 維持原行為（門符號 98.4% 吻合，不能動）。
    /// </summary>
    public static class AnnotationXformMath
    {
        /// <summary>基底向量長度與 1 的容差。</summary>
        public const double ScaleTolerance = 1e-4;

        /// <summary>變換的 X、Y 基底向量長度只要有一個偏離 1，就視為「帶比例的註記符號變換」。</summary>
        public static bool IsScaledBasis(double basisXLength, double basisYLength)
        {
            return Math.Abs(basisXLength - 1.0) > ScaleTolerance || Math.Abs(basisYLength - 1.0) > ScaleTolerance;
        }

        /// <summary>
        /// 實機現象的正向模型：已是世界座標的點 c，被帶比例變換 T(p)＝o ＋ s·R(theta)·p（o＝c）再套一次後的觀察座標（平面，theta 為弧度）。
        /// 單元測試用它還原實機數字：s＝96、theta＝0 → 97·c；theta＝−90° → (cx＋s·cy, cy−s·cx)。
        /// </summary>
        public static void ObservedWhenDoubleApplied(double cx, double cy, double scale, double theta, out double ox, out double oy)
        {
            double cos = Math.Cos(theta), sin = Math.Sin(theta);
            ox = cx + scale * (cos * cx - sin * cy);
            oy = cy + scale * (sin * cx + cos * cy);
        }
    }
}
