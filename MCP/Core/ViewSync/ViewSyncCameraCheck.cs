using System;
using System.Globalization;
using RevitMCP.Core.Walkthrough;

namespace RevitMCP.Core.ViewSync
{
    /// <summary>
    /// 相機請求的描述與「套用後讀回」比對（純計算，不依賴 Revit API，方便單元測試）。
    /// 2026-12-07：網頁在漫遊（人視角）模式送來的 target 可能不在視線上，Revit 端原本完全沒記下收到的相機，
    /// 要事後靠視圖參數反推；這裡讓外掛 log 每次收到的眼睛、視線方向與仰角，並在建好視圖後讀回確認沒被中途改掉。
    /// </summary>
    public static class ViewSyncCameraCheck
    {
        /// <summary>方向向量分量容許誤差（單位向量）。</summary>
        public const double DirectionTolerance = 1e-3;
        /// <summary>眼睛位置容許誤差（呎）。</summary>
        public const double EyeToleranceFeet = 1e-3;

        /// <summary>視線仰角（度）：水平 0、向上為正。forward 需為單位向量。</summary>
        public static double PitchDegrees(Vec3 forward) =>
            Math.Asin(Math.Max(-1.0, Math.Min(1.0, forward.Z))) * 180.0 / Math.PI;

        /// <summary>視線水平方位角（度，Revit 平面：從 +X 逆時針）。</summary>
        public static double YawDegrees(Vec3 forward) => Math.Atan2(forward.Y, forward.X) * 180.0 / Math.PI;

        /// <summary>一行人看得懂的相機描述（給 log）：眼睛（毫米）、仰角、方位、目標距離。</summary>
        public static string Describe(CameraSolution cam)
        {
            var ci = CultureInfo.InvariantCulture;
            const double mmPerFoot = 304.8;
            return string.Format(ci,
                "眼睛 ({0:F0}, {1:F0}, {2:F0}) mm；視線 ({3:F3}, {4:F3}, {5:F3}) 仰角 {6:F1}° 方位 {7:F1}°；上方 ({8:F3}, {9:F3}, {10:F3})；網頁目標距離 {11:F2} m",
                cam.EyeFeet.X * mmPerFoot, cam.EyeFeet.Y * mmPerFoot, cam.EyeFeet.Z * mmPerFoot,
                cam.Forward.X, cam.Forward.Y, cam.Forward.Z, PitchDegrees(cam.Forward), YawDegrees(cam.Forward),
                cam.Up.X, cam.Up.Y, cam.Up.Z, cam.TargetDistanceFeet * ViewSyncMath.FeetToMeters);
        }

        /// <summary>
        /// 預期的相機（<paramref name="expected"/>）與視圖讀回的眼睛／視線／上方比對。一致回 null；
        /// 不一致回說明（哪一項差多少），給 warnings 與 log。
        /// </summary>
        public static string Compare(CameraSolution expected, Vec3 eyeFeet, Vec3 forward, Vec3 up)
        {
            var ci = CultureInfo.InvariantCulture;
            var parts = new System.Collections.Generic.List<string>();
            var eyeDiff = (eyeFeet - expected.EyeFeet).Length;
            if (!(eyeDiff <= EyeToleranceFeet))
                parts.Add(string.Format(ci, "眼睛差 {0:F1} mm", eyeDiff * 304.8));
            var fwdDiff = (forward - expected.Forward).Length;
            if (!(fwdDiff <= DirectionTolerance))
                parts.Add(string.Format(ci, "視線仰角 {0:F1}°→{1:F1}°、方位 {2:F1}°→{3:F1}°",
                    PitchDegrees(expected.Forward), PitchDegrees(forward), YawDegrees(expected.Forward), YawDegrees(forward)));
            var upDiff = (up - expected.Up).Length;
            if (!(upDiff <= DirectionTolerance))
                parts.Add(string.Format(ci, "上方向量差 {0:F3}", upDiff));
            return parts.Count == 0 ? null : string.Join("；", parts);
        }
    }
}
