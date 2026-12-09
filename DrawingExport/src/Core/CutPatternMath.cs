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
        /// <summary>來源：elementOverride／filterOverride／categoryOverride／materialCut／typeCoarseScaleFill。</summary>
        public string Source;
        /// <summary>0.7.18：顏色的來源（可能與圖樣來源不同：覆寫只改色、圖樣沿用材料）。</summary>
        public string ColorSource;
        /// <summary>0.7.18：解析結果被覆寫設成「切面圖樣不可見」（Is*PatternVisible＝false）。</summary>
        public bool Hidden;

        public bool IsSet { get { return Pattern >= 0; } }
        /// <summary>0.7.18：這個來源有說任何事（指定圖樣、設不可見、或只改顏色）。</summary>
        public bool HasInfo { get { return Pattern >= 0 || Visible == false || Color != null; } }
    }

    public static class CutPatternMath
    {
        /// <summary>
        /// Revit 切面圖樣的優先序（推定，官方文件沒有逐層說明）：元件覆寫＞過濾器覆寫（依視圖過濾器順序，先出現者勝）＞類別覆寫＞材料（或 Coarse 時的型別粗略填充）。
        /// 0.7.18 起三個欄位各自取第一個有說話的來源：圖樣（IsSet）、顏色（Color≠null，沒有就退回材料顏色）、可見性（Visible＝false＝不顯示）。
        /// 因此「覆寫只改顏色」＝沿用材料圖樣＋覆寫顏色；「覆寫設不可見」＝回傳 Hidden＝true（圖樣 id 仍保留供參考）。
        /// 回傳 null＝沒有任何來源指定圖樣、也沒有被設成不可見。
        /// </summary>
        public static CutSlot ResolveSlot(CutSlot element, IList<CutSlot> filters, CutSlot category, CutSlot material)
        {
            var chain = new List<CutSlot>();
            if (element != null) chain.Add(element);
            if (filters != null) foreach (var f in filters) if (f != null) chain.Add(f);
            if (category != null) chain.Add(category);

            CutSlot patSrc = null;
            foreach (var s in chain) if (s.IsSet) { patSrc = s; break; }
            if (patSrc == null && material != null && material.IsSet) patSrc = material;

            CutSlot hidSrc = null;
            foreach (var s in chain) if (s.Visible == false) { hidSrc = s; break; }

            if (patSrc == null && hidSrc == null) return null;

            var r = new CutSlot();
            if (patSrc != null) { r.Pattern = patSrc.Pattern; r.Source = patSrc.Source; }
            else r.Source = hidSrc.Source;
            CutSlot colSrc = null;
            foreach (var s in chain) if (s.Color != null) { colSrc = s; break; }
            if (colSrc == null && material != null && material.Color != null) colSrc = material;
            if (colSrc != null) { r.Color = colSrc.Color; r.ColorSource = colSrc.Source; }
            if (hidSrc != null) { r.Hidden = true; r.Visible = false; }
            return r;
        }

        /// <summary>
        /// 0.7.18：有效詳細程度（推定）：元件覆寫＞過濾器覆寫（先出現者勝）＞類別覆寫＞視圖。各來源給 OverrideGraphicSettings.DetailLevel 的字串，
        /// "Undefined"／null／空字串＝沒指定。回傳 (level, source)。
        /// </summary>
        public static string EffectiveDetailLevel(string element, IList<string> filters, string category, string view, out string source)
        {
            if (Specified(element)) { source = "elementOverride"; return element; }
            if (filters != null)
                foreach (var f in filters) if (Specified(f)) { source = "filterOverride"; return f; }
            if (Specified(category)) { source = "categoryOverride"; return category; }
            source = "view";
            return view;
        }

        private static bool Specified(string s)
        {
            return !string.IsNullOrEmpty(s) && !string.Equals(s, "Undefined", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Coarse 時牆／樓板等型別用「Coarse Scale Fill Pattern」取代材料切面圖樣（推定）。</summary>
        public static bool IsCoarse(string level)
        {
            return string.Equals(level, "Coarse", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Revit 型別參數的顏色整數（R＋G×256＋B×65536）→ "#rrggbb"；負值或超出 24 位元回 null。</summary>
        public static string ColorFromRevitInt(int v)
        {
            if (v < 0 || v > 0xFFFFFF) return null;
            return "#" + (v & 0xFF).ToString("x2") + ((v >> 8) & 0xFF).ToString("x2") + ((v >> 16) & 0xFF).ToString("x2");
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
