using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.14：footprintCategories（沒有任何曲線的實例改取實體輪廓時，限定的類別）的比對邏輯（純函式，不依賴 Revit API，可單元測試）。
    /// 依據（0.7.13 審查實測，整包開啟 footprintForNoCurves 時）：ALL recall 55.8→10.8、extra 3.1→24.7；
    /// 豎框 27.2、結構柱 34.2、柱 20.3、Site 85.5 的多畫比例過高，只有 Furniture（recall 100／extra 0）與 Specialty Equipment 受益。
    /// 所以預設不開，要開就指定類別。
    /// </summary>
    public static class FootprintCategoryMath
    {
        /// <summary>
        /// 類別名正規化：不分大小寫、去掉 "OST_" 前綴、空白與底線；Revit 內建類別名的拼字 Speciality 與顯示名 Specialty 視為同一個
        /// （OST_SpecialityEquipment ↔ "Specialty Equipment"）。
        /// </summary>
        public static string Normalize(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var t = s.Trim().ToLowerInvariant();
            if (t.StartsWith("ost_")) t = t.Substring(4);
            t = t.Replace(" ", "").Replace("_", "").Replace("-", "");
            t = t.Replace("speciality", "specialty");
            return t;
        }

        /// <summary>
        /// 實例（內建類別名 bic、顯示類別名 categoryName，皆可為 null）是否在指定類別集合內。
        /// allowed 為 null＝全部類別（舊版布林值 footprintForNoCurves:true 的行為）；空集合＝都不符合。
        /// </summary>
        public static bool Matches(ICollection<string> allowed, string bic, string categoryName)
        {
            if (allowed == null) return true;
            string nb = Normalize(bic), nc = Normalize(categoryName);
            foreach (var a in allowed)
            {
                string na = Normalize(a);
                if (na.Length == 0) continue;
                if ((nb.Length > 0 && na == nb) || (nc.Length > 0 && na == nc)) return true;
            }
            return false;
        }

        /// <summary>輸出用：把類別集合正規化排序（null＝全部）。</summary>
        public static string[] Describe(ICollection<string> allowed)
        {
            if (allowed == null) return null;
            var l = new List<string>(allowed); l.Sort(StringComparer.OrdinalIgnoreCase);
            return l.ToArray();
        }
    }
}
