using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.7：export_grids 用的純函式（不依賴 Revit API）。軸號圓（Grid Head 族群）的大小只能從類型名或族群類型參數推得，
    /// Revit API 沒有「軸號圓半徑」屬性；推不出來時回 null，由呼叫端寫進 notes。
    /// </summary>
    public static class GridHeadMath
    {
        private static readonly Regex FracInch = new Regex(@"(?<![\d./])(\d+)\s*/\s*(\d+)\s*(?:""|”|in\b|inch)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex DecInch = new Regex(@"(?<![\d./])(\d+(?:\.\d+)?)\s*(?:""|”|in\b|inch)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Mm = new Regex(@"(?<![\d./])(\d+(?:\.\d+)?)\s*mm\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// 從類型名（例如 <c>1/4" Bubble</c>、<c>6.5mm Bubble</c>、<c>0.25" Circle</c>）解析開頭的尺寸，視為「紙面半徑」毫米。
        /// 依據：A101 L1 的 <c>1/4" Bubble</c> 解析為 6.35 mm，與匯出答案線的圓心離線端距離 6.32 mm 互驗；
        /// 其他命名慣例（直徑型、公制 mm）沒有驗證，所以只當後備，並在輸出標 <c>radiusSource</c>。解析不出回 null。
        /// </summary>
        public static double? ParseRadiusMmFromName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var m = FracInch.Match(name);
            if (m.Success)
            {
                double a = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                if (b > 0 && a > 0) return Math.Round(a / b * 25.4, 4);
            }
            m = DecInch.Match(name);
            if (m.Success)
            {
                double v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                if (v > 0) return Math.Round(v * 25.4, 4);
            }
            m = Mm.Match(name);
            if (m.Success)
            {
                double v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                if (v > 0) return Math.Round(v, 4);
            }
            return null;
        }

        /// <summary>族群類型參數名是否像「軸號圓大小」：回 "diameter"／"radius"／null（不分大小寫；含中文 直徑／半徑）。</summary>
        public static string BubbleSizeParamKind(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.ToLowerInvariant();
            bool bubbleish = n.Contains("bubble") || n.Contains("circle") || n.Contains("head") || n.Contains("軸號") || n.Contains("圓") || n.Contains("泡");
            if (n.Contains("radius") || n.Contains("半徑")) return bubbleish || n == "radius" || n == "半徑" ? "radius" : null;
            if (n.Contains("dia") || n.Contains("直徑")) return bubbleish || n == "diameter" || n == "dia" || n == "直徑" ? "diameter" : null;
            return null;
        }

        /// <summary>族群類型參數名是否像「軸號文字高度」（Text Size／Text Height／Font Size／字高／文字大小）。</summary>
        public static bool IsTextHeightParamName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            if (n.Contains("text") && (n.Contains("size") || n.Contains("height"))) return true;
            if (n.Contains("font") && (n.Contains("size") || n.Contains("height"))) return true;
            return n.Contains("字高") || n.Contains("文字大小") || n.Contains("文字高");
        }

        /// <summary>Revit 顏色參數（Integer，儲存為 R＋G×256＋B×65536）轉 #rrggbb。</summary>
        public static string ColorIntToHex(int v)
        {
            int r = v & 0xFF, g = (v >> 8) & 0xFF, b = (v >> 16) & 0xFF;
            return "#" + r.ToString("x2") + g.ToString("x2") + b.ToString("x2");
        }
    }
}
