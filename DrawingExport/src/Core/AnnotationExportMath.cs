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
