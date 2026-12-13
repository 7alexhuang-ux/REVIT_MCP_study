using System;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.9：export_tags／export_dimensions 用的純函式（不依賴 Revit API，有單元測試）。
    /// </summary>
    public static class AnnotationExportMath
    {
        /// <summary>
        /// 多段尺寸鏈的第 i 段對應的參照索引（from, to）。Revit 的鏈式線性尺寸 n 段有 n+1 個參照，第 i 段量第 i 與第 i+1 個參照之間；
        /// 參照數不是段數＋1（例如等分公式、角度、弧長、參照被合併）時回 null（呼叫端輸出 null，不猜）。
        /// 這個對應是「慣例推定」，未逐一用 Revit 驗證；網頁端應以 ValueString／Value 與兩參照距離交叉比對。
        /// </summary>
        public static int[] SegmentRefIndices(int segmentCount, int referenceCount, int segmentIndex)
        {
            if (segmentCount <= 0 || referenceCount != segmentCount + 1) return null;
            if (segmentIndex < 0 || segmentIndex >= segmentCount) return null;
            return new[] { segmentIndex, segmentIndex + 1 };
        }

        /// <summary>
        /// 0.7.10：未綁定直線（Dimension.Curve 對線性尺寸是無限長直線，IsBound＝false）的「實際畫出範圍」。
        /// spans＝每段 {ox,oy,oz,lenFt}：該段（或單段尺寸整體）的 Origin（在尺寸線上、位於該段中點）與長度（英呎）；
        /// 範圍＝所有 (Origin 沿 dir 的位置 ± 長度/2) 的最小與最大（相對 <paramref name="origin"/>，單位英呎）。
        /// 證據：A101 L1 的 15 條線性尺寸（9 條多段、6 條單段）用此範圍算出的兩端點，到匯出圖面同元件線的最短距離全為 0.000 ft。
        /// 沒有任何有效 span 或 dir 長度為 0 時回 false。
        /// </summary>
        public static bool SpanExtent(double[] origin, double[] dir, System.Collections.Generic.IList<double[]> spans, out double tMin, out double tMax)
        {
            tMin = 0; tMax = 0;
            if (origin == null || dir == null || spans == null || origin.Length < 3 || dir.Length < 3) return false;
            double len = Math.Sqrt(dir[0] * dir[0] + dir[1] * dir[1] + dir[2] * dir[2]);
            if (len < 1e-12) return false;
            double dx = dir[0] / len, dy = dir[1] / len, dz = dir[2] / len;
            bool any = false;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var s in spans)
            {
                if (s == null || s.Length < 4 || double.IsNaN(s[3]) || double.IsInfinity(s[3])) continue;
                double t = (s[0] - origin[0]) * dx + (s[1] - origin[1]) * dy + (s[2] - origin[2]) * dz;
                double h = Math.Abs(s[3]) / 2.0;
                if (t - h < lo) lo = t - h;
                if (t + h > hi) hi = t + h;
                any = true;
            }
            if (!any) return false;
            tMin = lo; tMax = hi;
            return true;
        }

        /// <summary>弧度轉角度，四捨五入到 n 位（標籤旋轉角用）。</summary>
        public static double RadToDeg(double rad, int digits = 4)
        {
            return Math.Round(rad * 180.0 / Math.PI, digits);
        }

        /// <summary>
        /// 由類型名稱（Revit 的 tag 元件 CLR 型別名）判定標籤種類；未知回 "Tag"。
        /// </summary>
        public static string TagKindFromTypeName(string clrTypeName)
        {
            switch (clrTypeName)
            {
                case "IndependentTag": return "IndependentTag";
                case "RoomTag": return "RoomTag";
                case "AreaTag": return "AreaTag";
                case "SpaceTag": return "SpaceTag";
                default: return string.IsNullOrEmpty(clrTypeName) ? "Tag" : clrTypeName;
            }
        }

        /// <summary>在參數名稱表中依多個候選名（不分大小寫、完全相等）找第一個命中者；找不到回 null。</summary>
        public static string FirstMatchingName(System.Collections.Generic.IEnumerable<string> names, params string[] candidates)
        {
            var set = new System.Collections.Generic.HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates) if (set.Contains(c)) return c;
            return null;
        }
    }
}
