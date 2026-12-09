using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.17 export_cut_patterns 用到的純函式（不依賴 Revit API，可單元測試）：
    /// 切面圖樣單一欄位（前景或背景）的優先序解析、FillGrid 間距換算成模型英呎、圖樣對齊基準。
    /// </summary>
    public sealed class CutSlot
    {
        /// <summary>FillPatternElement 的 ElementId.Value；-1＝這一層沒有指定。</summary>
        public long Pattern = -1;
        /// <summary>"#rrggbb"；沒有為 null。</summary>
        public string Color;
        /// <summary>OverrideGraphicSettings.IsCutForeground／BackgroundPatternVisible；null＝來源沒有這個旗標（材料、型別）。</summary>
        public bool? Visible;
        /// <summary>來源：elementOverride／filterOverride／categoryOverride／materialCut。</summary>
        public string Source;

        public bool IsSet { get { return Pattern >= 0; } }
    }

    public static class CutPatternMath
    {
        /// <summary>Revit 切面圖樣的優先序（推定，官方文件沒有逐層說明）：元件覆寫＞過濾器覆寫（依視圖過濾器順序，先出現者勝）＞類別覆寫＞材料。回傳 null＝沒有任何來源指定圖樣。</summary>
        public static CutSlot ResolveSlot(CutSlot element, IList<CutSlot> filters, CutSlot category, CutSlot material)
        {
            if (element != null && element.IsSet) return element;
            if (filters != null)
                foreach (var f in filters) if (f != null && f.IsSet) return f;
            if (category != null && category.IsSet) return category;
            if (material != null && material.IsSet) return material;
            return null;
        }

        /// <summary>圖樣目標：Drafting 的長度單位是「紙面英呎」，換成模型英呎要乘視圖比例；Model 已是模型英呎。比例無效（≤0）當 1。</summary>
        public static double ToModelFt(double valueFt, string target, int viewScale)
        {
            if (string.Equals(target, "Drafting", StringComparison.OrdinalIgnoreCase)) return valueFt * (viewScale > 0 ? viewScale : 1);
            return valueFt;
        }

        /// <summary>FillGrid.Offset（相鄰兩條平行線的垂直距離，可為負）→ 模型英呎的垂直間距（取絕對值）。</summary>
        public static double SpacingModelFt(double offsetFt, string target, int viewScale)
        {
            return Math.Abs(ToModelFt(offsetFt, target, viewScale));
        }

        /// <summary>虛線段（交替：線段、空白，第一段是線段）換成模型英呎。</summary>
        public static double[] SegmentsModelFt(double[] segmentsFt, string target, int viewScale)
        {
            if (segmentsFt == null) return new double[0];
            var r = new double[segmentsFt.Length];
            for (int i = 0; i < r.Length; i++) r[i] = ToModelFt(Math.Abs(segmentsFt[i]), target, viewScale);
            return r;
        }

        /// <summary>圖樣基準：Drafting＝跟視圖（紙面）；Model＝跟模型座標（專案內部原點）。這是依 Revit 行為的推定，實機數據請用 check_cut_patterns.py 核對。</summary>
        public static string Basis(string target)
        {
            return string.Equals(target, "Model", StringComparison.OrdinalIgnoreCase) ? "model" : "view";
        }

        /// <summary>角度正規化到 [0,180)，供比對無方向的線。</summary>
        public static double LineAngleDeg(double angleDeg)
        {
            double a = angleDeg % 180.0;
            if (a < 0) a += 180.0;
            return a;
        }

        /// <summary>從 export_view_2d 的資料找「被剖切元件」：有任何 cls＝cut 線的元件索引（升冪）。</summary>
        public static List<int> CutElementIndexes(IEnumerable<LineRec> lines)
        {
            var set = new SortedSet<int>();
            if (lines != null)
                foreach (var l in lines)
                    if (l != null && l.Elem >= 0 && string.Equals(l.Cls, "cut", StringComparison.OrdinalIgnoreCase)) set.Add(l.Elem);
            return new List<int>(set);
        }
    }
}
