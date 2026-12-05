using System;

namespace RevitMCP.Core.Walkthrough
{
    /// <summary>
    /// named_views.json 的純數學規則（不依賴 Revit API，可單元測試）。
    /// 契約對應網站端 issue-manager docs/spec/revit-views-oss.md §11.9（D-1105）。
    /// </summary>
    public static class NamedViewsMath
    {
        /// <summary>網站端接受的 farClipMeters 範圍（公尺）；超出＝網站忽略，所以外掛不輸出（src/lib/viewer-state.ts FAR_CLIP_RANGE）。</summary>
        public const double FarClipMinMeters = 0.5;
        public const double FarClipMaxMeters = 2000.0;

        /// <summary>
        /// 透視相機的遠裁剪距離（公尺，四捨五入到 0.001）；不該輸出時回 null（欄位整個省略，不寫 null）。
        /// 條件全部成立才輸出：①透視視圖；②遠裁剪啟用（farClipActive 為 null＝讀不到參數，視為啟用，與 CameraKeyPlanService 一致）；
        /// ③偏移量（英呎）是有限正數，換算成公尺後落在 0.5～2000 m。
        /// 偏移量相對眼點或目標點尚未在 Revit 實機驗證；此處與 CameraKeyPlanService 一致，直接當作從眼點起算的距離。
        /// </summary>
        public static double? FarClipMeters(bool isPerspective, bool? farClipActive, double? offsetFeet)
        {
            if (!isPerspective) return null;
            if (farClipActive == false) return null;
            if (!offsetFeet.HasValue) return null;
            var feet = offsetFeet.Value;
            if (double.IsNaN(feet) || double.IsInfinity(feet) || feet <= 0) return null;
            var meters = Math.Round(feet * CameraPathMath.FeetToMeters, 3, MidpointRounding.AwayFromZero);
            if (meters < FarClipMinMeters || meters > FarClipMaxMeters) return null;
            return meters;
        }
    }
}
