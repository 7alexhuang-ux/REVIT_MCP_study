using System;

namespace RevitMCP.Core.Walkthrough
{
    /// <summary>Revit Metal 外觀資產的沖孔參數（metal_perforations_*）加上圖樣貼圖的實際尺寸。</summary>
    public sealed class PerforationParams
    {
        public double Size;
        public double Space;
        public double Center;
        /// <summary>texture_RealWorldScaleX 換算成英尺（Revit 預設 12 英寸＝1 ft）。</summary>
        public double TileFeet = 1.0;
    }

    /// <summary>
    /// D-019：Revit Metal 材質「程序式沖孔」（metal_perforations＝1）沒有貼圖檔，這裡依參數合成一個可重複的 alpha 單元圖。
    /// 圖樣關係為**單點校準**（2026-12-06，中埔案 Aluminum 1100-H14，Revit 2025.4 寫實模式同視角量測）：
    /// 孔為圓形、交錯排列；列距 s＝Space×Tile（量測 6.1 cm，Space 0.2、Tile 30.48 cm 算得 6.10 cm）；
    /// 同一列孔距 4s、相鄰列錯開 2s；孔徑＝Size×Center×Tile（算得 6.29 cm，量測約 6.5 cm）。
    /// API 不允許改這種舊式 Metal 資產的參數，所以沒有第二個資料點；孔徑與列距的對應是假設，匯出參數可覆寫。
    /// </summary>
    public static class PerforationPattern
    {
        /// <summary>單元圖的實際尺寸（英尺）：寬 4s、高 2s。</summary>
        public static void CellSizeFeet(PerforationParams p, out double width, out double height)
        {
            var s = p.Space * p.TileFeet;
            width = 4.0 * s;
            height = 2.0 * s;
        }

        public static double HoleDiameterFeet(PerforationParams p, double diameterScale = 1.0)
            => p.Size * p.Center * p.TileFeet * diameterScale;

        /// <summary>參數可用：Size、Space、Center、Tile 皆為正，且孔不會互相重疊（孔徑小於最近兩孔距離 √5·s）。</summary>
        public static bool IsValid(PerforationParams p, double diameterScale = 1.0)
        {
            if (p == null || !(p.Size > 0) || !(p.Space > 0) || !(p.Center > 0) || !(p.TileFeet > 0))
            {
                return false;
            }

            var s = p.Space * p.TileFeet;
            return HoleDiameterFeet(p, diameterScale) > 0 && HoleDiameterFeet(p, diameterScale) < Math.Sqrt(5.0) * s;
        }

        /// <summary>
        /// 產生 width×height 的灰階單元圖（255＝實、0＝孔），邊緣以 supersample×supersample 取樣做反鋸齒。
        /// 孔心在單元內的 (0,0) 與 (2s,s)，其餘靠週期（寬 4s、高 2s）重複。
        /// </summary>
        public static byte[] RenderCell(int width, int height, PerforationParams p, int supersample = 4, double diameterScale = 1.0)
        {
            if (!IsValid(p, diameterScale))
            {
                throw new ArgumentException("invalid perforation parameters", nameof(p));
            }

            var s = p.Space * p.TileFeet;
            var cellW = 4.0 * s;
            var cellH = 2.0 * s;
            var r = HoleDiameterFeet(p, diameterScale) / 2.0;
            var r2 = r * r;
            var gray = new byte[width * height];
            var ss = Math.Max(1, supersample);
            for (var py = 0; py < height; py++)
            {
                for (var px = 0; px < width; px++)
                {
                    var solid = 0;
                    for (var sy = 0; sy < ss; sy++)
                    {
                        for (var sx = 0; sx < ss; sx++)
                        {
                            var x = (px + (sx + 0.5) / ss) / width * cellW;
                            var y = (py + (sy + 0.5) / ss) / height * cellH;
                            if (!InHole(x, y, cellW, cellH, s, r2))
                            {
                                solid++;
                            }
                        }
                    }

                    gray[py * width + px] = (byte)Math.Round(255.0 * solid / (ss * ss));
                }
            }

            return gray;
        }

        private static bool InHole(double x, double y, double cellW, double cellH, double s, double r2)
        {
            // 孔心 (0,0) 與 (2s,s)，週期 (4s, 2s)；取最近的週期複本。
            return Near(x, y, 0, 0, cellW, cellH, r2) || Near(x, y, 2.0 * s, s, cellW, cellH, r2);
        }

        private static bool Near(double x, double y, double hx, double hy, double cellW, double cellH, double r2)
        {
            var dx = Math.Abs(x - hx);
            dx = Math.Min(dx, Math.Abs(dx - cellW));
            var dy = Math.Abs(y - hy);
            dy = Math.Min(dy, Math.Abs(dy - cellH));
            return dx * dx + dy * dy <= r2;
        }
    }
}
