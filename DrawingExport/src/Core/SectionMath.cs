using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    /// <summary>0.7.3：剖面覆寫算出的新剖面框（Transform 的基底、原點、局部 Min/Max；英呎）。</summary>
    public sealed class SectionPlan
    {
        public Vec3 Origin, Right, Up, ViewDir;
        public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public bool Reoriented;
        public List<string> Notes = new List<string>();
    }

    /// <summary>
    /// 0.7.3：剖面覆寫的純幾何（不依賴 Revit API，可單元測試）。
    /// 約定同 Revit：CropBox.Transform 的 BasisX＝畫面右、BasisY＝畫面上、BasisZ＝ViewDirection（朝向觀看者，右手系：X×Y＝Z）；
    /// 局部 Z 往觀看者為正，剖面看向 −Z，遠裁面在 MinZ（負值）、近面在 MaxZ（通常 0）。
    /// </summary>
    public static class SectionMath
    {
        /// <param name="newOrigin">要求的新原點（英呎，絕對座標）；null＝沿用。</param>
        /// <param name="newViewDir">要求的新 ViewDirection（不必單位長）；null＝沿用。</param>
        /// <param name="widthFt">要求的裁切寬（局部 X 方向，置中於目前中心）；null＝沿用。</param>
        /// <param name="heightFt">要求的裁切高（局部 Y）；null＝沿用。</param>
        /// <param name="farClipFt">要求的遠裁深度（從原點平面起算往遠處，正值英呎，MinZ＝−farClipFt）；null＝沿用。</param>
        public static SectionPlan Plan(Vec3 srcOrigin, Vec3 srcRight, Vec3 srcUp, Vec3 srcDir,
            double minX, double minY, double minZ, double maxX, double maxY, double maxZ,
            Vec3? newOrigin, Vec3? newViewDir, double? widthFt, double? heightFt, double? farClipFt)
        {
            var p = new SectionPlan
            {
                Origin = newOrigin ?? srcOrigin,
                Right = srcRight.Normalized(), Up = srcUp.Normalized(), ViewDir = srcDir.Normalized(),
                MinX = minX, MinY = minY, MinZ = minZ, MaxX = maxX, MaxY = maxY, MaxZ = maxZ,
            };
            if (newViewDir.HasValue)
            {
                var dir = newViewDir.Value;
                if (dir.Length < 1e-9) throw new ArgumentException("section.viewDir 長度為 0");
                dir = dir.Normalized();
                var up = srcUp.Normalized();
                var right = up.Cross(dir);               // 右手系：right × up = dir
                if (right.Length < 1e-9) throw new ArgumentException("section.viewDir 不可與向上方向平行");
                right = right.Normalized();
                up = dir.Cross(right).Normalized();
                p.Right = right; p.Up = up; p.ViewDir = dir;
                if (dir.Dot(srcDir.Normalized()) < 0.999999)
                {
                    // 方向有變：保持裁切框在世界中的橫向位置（原點平面內的中心點不動），改用新基底重算局部中心。
                    p.Reoriented = true;
                    double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
                    var cWorld = srcOrigin + srcRight.Normalized() * cx + srcUp.Normalized() * cy;
                    var d = cWorld - p.Origin;
                    double ncx = d.Dot(p.Right), ncy = d.Dot(p.Up);
                    double hw = (maxX - minX) / 2, hh = (maxY - minY) / 2;
                    p.MinX = ncx - hw; p.MaxX = ncx + hw; p.MinY = ncy - hh; p.MaxY = ncy + hh;
                    p.Notes.Add("viewDir 改變：裁切框橫向位置依世界座標保留（反向時左右鏡射）");
                }
            }
            if (widthFt.HasValue)
            {
                if (widthFt.Value <= 1e-6) throw new ArgumentException("section.widthMm 必須 > 0");
                double c = (p.MinX + p.MaxX) / 2; p.MinX = c - widthFt.Value / 2; p.MaxX = c + widthFt.Value / 2;
            }
            if (heightFt.HasValue)
            {
                if (heightFt.Value <= 1e-6) throw new ArgumentException("section.heightMm 必須 > 0");
                double c = (p.MinY + p.MaxY) / 2; p.MinY = c - heightFt.Value / 2; p.MaxY = c + heightFt.Value / 2;
            }
            if (farClipFt.HasValue)
            {
                if (farClipFt.Value <= 1e-3) throw new ArgumentException("section.farClipOffsetMm 必須 > 0");
                p.MinZ = -farClipFt.Value;
                if (p.MaxZ > p.MinZ - 1e-3) { p.Notes.Add("遠裁深度不足以越過近面（MaxZ=" + p.MaxZ.ToString("0.###") + "），近面改為 0"); p.MaxZ = 0; }
            }
            else if (p.MaxZ - p.MinZ < 1e-3)
            {
                p.Notes.Add("來源剖面框的深度為 0，遠裁面暫設為 1 ft");
                p.MinZ = p.MaxZ - 1.0;
            }
            return p;
        }
    }
}
