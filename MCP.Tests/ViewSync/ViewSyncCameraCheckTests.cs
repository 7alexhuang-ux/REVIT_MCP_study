using NUnit.Framework;
using RevitMCP.Core.ViewSync;
using RevitMCP.Core.Walkthrough;

namespace RevitMCP.Tests.ViewSync
{
    [TestFixture]
    public class ViewSyncCameraCheckTests
    {
        private static readonly Vec3 Zero = Vec3.Zero;

        // ---------------------------------------------------------------- 向量正交化（網頁 → Revit）

        [Test]
        public void ComputeCamera_ForwardAndUpAreUnitAndPerpendicular()
        {
            // 漫遊視角：眼高 1.6 m、往 −Z（glTF）水平看，up 是世界 +Y。
            var cam = ViewSyncMath.ComputeCamera(new Vec3(-22.277, 3.376, -5.978), new Vec3(-22.277, 3.376, -8.978), new Vec3(0, 1, 0), Zero);
            Assert.That(cam.Forward.Length, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(cam.Up.Length, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(cam.Forward.Dot(cam.Up), Is.EqualTo(0.0).Within(1e-12));
            Assert.That(ViewSyncCameraCheck.PitchDegrees(cam.Forward), Is.EqualTo(0.0).Within(1e-9), "水平視線仰角必須是 0");
            Assert.That(cam.Up.Z, Is.GreaterThan(0.99), "水平視線的上方向應是 Revit +Z");
        }

        [Test]
        public void ComputeCamera_TiltedUpInput_StaysPerpendicular()
        {
            // 網頁 up 與視線不垂直（斜著看、up 沒修正）：外掛要自己對 forward 正交化，不能把歪的 up 原樣交給 Revit。
            var cam = ViewSyncMath.ComputeCamera(new Vec3(0, 1.6, 0), new Vec3(3, 3.6, -3), new Vec3(0.3, 1, 0.1), Zero);
            Assert.That(cam.Forward.Dot(cam.Up), Is.EqualTo(0.0).Within(1e-12));
            Assert.That(cam.Up.Length, Is.EqualTo(1.0).Within(1e-12));
        }

        [Test]
        public void ComputeCamera_ForwardIsTargetMinusEye_SoWrongTargetMeansWrongPitch()
        {
            // 2026-12-07 根因的縮影：視線方向完全由 (target − position) 決定。
            // 網頁漫遊模式若送來沒更新的舊 target（在眼睛的前上方），Revit 就會往上看，外掛無從得知真實視線。
            var eye = new Vec3(-22.277, 3.376, -5.978);
            var facing = ViewSyncMath.ComputeCamera(eye, eye + new Vec3(0, 0, -3), new Vec3(0, 1, 0), Zero);
            var stale = ViewSyncMath.ComputeCamera(eye, new Vec3(-1.3, 20.0, 9.0), new Vec3(0, 1, 0), Zero);
            Assert.That(ViewSyncCameraCheck.PitchDegrees(facing.Forward), Is.EqualTo(0.0).Within(1e-9));
            Assert.That(ViewSyncCameraCheck.PitchDegrees(stale.Forward), Is.GreaterThan(30.0));
        }

        // ---------------------------------------------------------------- 仰角／方位

        [Test]
        public void PitchAndYaw_AreComputedInRevitFrame()
        {
            Assert.That(ViewSyncCameraCheck.PitchDegrees(new Vec3(0, 0, 1)), Is.EqualTo(90.0).Within(1e-9));
            Assert.That(ViewSyncCameraCheck.PitchDegrees(new Vec3(0, 0, -1)), Is.EqualTo(-90.0).Within(1e-9));
            Assert.That(ViewSyncCameraCheck.PitchDegrees(new Vec3(0.72, -0.4263, 0.5476)), Is.EqualTo(33.2).Within(0.1));
            Assert.That(ViewSyncCameraCheck.YawDegrees(new Vec3(0, 1, 0)), Is.EqualTo(90.0).Within(1e-9));
        }

        [Test]
        public void Describe_ContainsEyePitchAndTargetDistance()
        {
            var cam = ViewSyncMath.ComputeCamera(new Vec3(0, 1.6, 0), new Vec3(0, 1.6, -10), new Vec3(0, 1, 0), Zero);
            var text = ViewSyncCameraCheck.Describe(cam);
            StringAssert.Contains("眼睛 (0, 0, 1600) mm", text);
            StringAssert.Contains("仰角 0.0°", text);
            StringAssert.Contains("網頁目標距離 10.00 m", text);
        }

        // ---------------------------------------------------------------- 讀回比對（套用順序後的最終驗證）

        [Test]
        public void Compare_SameOrientation_ReturnsNull()
        {
            var cam = ViewSyncMath.ComputeCamera(new Vec3(1, 2, 3), new Vec3(4, 2, -3), new Vec3(0, 1, 0), new Vec3(5, 5, 0));
            Assert.IsNull(ViewSyncCameraCheck.Compare(cam, cam.EyeFeet, cam.Forward, cam.Up));
        }

        [Test]
        public void Compare_ForwardChangedByRevit_ReportsPitchAndYaw()
        {
            var cam = ViewSyncMath.ComputeCamera(new Vec3(0, 1.6, 0), new Vec3(0, 1.6, -10), new Vec3(0, 1, 0), Zero);
            var tilted = new Vec3(0.72, -0.4263, 0.5476).Normalized();
            var diff = ViewSyncCameraCheck.Compare(cam, cam.EyeFeet, tilted, cam.Up);
            Assert.IsNotNull(diff);
            StringAssert.Contains("視線仰角 0.0°→", diff);
        }

        [Test]
        public void Compare_EyeMoved_ReportsMillimetres()
        {
            var cam = ViewSyncMath.ComputeCamera(new Vec3(0, 1.6, 0), new Vec3(0, 1.6, -10), new Vec3(0, 1, 0), Zero);
            var moved = cam.EyeFeet + new Vec3(0.1, 0, 0); // 0.1 ft ≈ 30.5 mm
            var diff = ViewSyncCameraCheck.Compare(cam, moved, cam.Forward, cam.Up);
            StringAssert.Contains("眼睛差 30.5 mm", diff);
        }

        [Test]
        public void Compare_WithinTolerance_ReturnsNull()
        {
            var cam = ViewSyncMath.ComputeCamera(new Vec3(0, 1.6, 0), new Vec3(0, 1.6, -10), new Vec3(0, 1, 0), Zero);
            var noisy = cam.Forward + new Vec3(1e-5, -1e-5, 0);
            Assert.IsNull(ViewSyncCameraCheck.Compare(cam, cam.EyeFeet + new Vec3(1e-5, 0, 0), noisy, cam.Up));
        }

        [Test]
        public void Compare_NaN_IsReportedNotSwallowed()
        {
            var cam = ViewSyncMath.ComputeCamera(new Vec3(0, 1.6, 0), new Vec3(0, 1.6, -10), new Vec3(0, 1, 0), Zero);
            var diff = ViewSyncCameraCheck.Compare(cam, new Vec3(double.NaN, 0, 0), cam.Forward, cam.Up);
            Assert.IsNotNull(diff);
        }
    }
}
