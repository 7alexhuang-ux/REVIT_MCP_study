using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    /// <summary>線型段類型（對應 Revit LinePatternSegmentType，純邏輯版本，方便單元測試）。</summary>
    public enum SegType
    {
        Dash = 1,
        Space = 2,
        Dot = 3,
    }

    public struct PatternSegment
    {
        public SegType Type;
        public double Length;
        public PatternSegment(SegType type, double length) { Type = type; Length = length; }
    }

    /// <summary>
    /// 線型段長換算：把 Revit 的 Dash／Space／Dot 段落轉成「畫線／空白」交錯的 dash array
    /// （偶數索引＝畫線長，奇數索引＝空白長；單位與輸入相同）。
    /// Dot 的畫線長度記 0（渲染端應以線寬當點長，畫成圓點）。
    /// </summary>
    public static class LinePatternMath
    {
        /// <summary>空 pattern 或全空白（實線）回傳空陣列，表示實線。</summary>
        public static double[] ToDashArray(IList<PatternSegment> segments)
        {
            var arr = new List<double>();
            if (segments == null || segments.Count == 0) return new double[0];

            // 以「on／off」交錯重排：Dash→on(len)、Dot→on(0)、Space→off(len)。
            // 規則：連續同類 Dash／Space 合併；Dot 不合併；型別與期待（偶數索引＝on）不符時補 0 長填充。
            bool hasPrev = false;
            SegType prev = SegType.Dash;
            foreach (var s in segments)
            {
                bool on = s.Type != SegType.Space;
                double len = s.Type == SegType.Dot ? 0.0 : Math.Max(0.0, s.Length);
                if (hasPrev && s.Type == prev && s.Type != SegType.Dot)
                {
                    arr[arr.Count - 1] += len;
                    continue;
                }
                bool expectOn = arr.Count % 2 == 0;
                if (on != expectOn) arr.Add(0.0);
                arr.Add(len);
                prev = s.Type;
                hasPrev = true;
            }
            if (arr.Count % 2 == 1) arr.Add(0.0); // 結尾是畫線 → 補 0 長空白，讓重複時銜接
            double total = 0;
            foreach (var v in arr) total += v;
            if (total <= 1e-12) return new double[0];
            // 全部空白＝無可見線；全 on 無 off（off 都 0）→ 視為實線
            bool hasOff = false;
            for (int i = 1; i < arr.Count; i += 2) if (arr[i] > 1e-12) { hasOff = true; break; }
            if (!hasOff) return new double[0];
            return arr.ToArray();
        }

        /// <summary>一個週期的總長。</summary>
        public static double PeriodLength(double[] dash)
        {
            double t = 0;
            if (dash != null) foreach (var v in dash) t += v;
            return t;
        }

        /// <summary>乘上倍率（例如紙面長轉模型長：乘比例分母）。</summary>
        public static double[] Scale(double[] dash, double factor)
        {
            var r = new double[dash.Length];
            for (int i = 0; i < dash.Length; i++) r[i] = dash[i] * factor;
            return r;
        }

        /// <summary>沿路徑長度 distance 處，pattern 是「畫線」還是「空白」。dash 為空＝實線＝恆為 true。</summary>
        public static bool IsOnAt(double[] dash, double distance)
        {
            if (dash == null || dash.Length == 0) return true;
            double period = PeriodLength(dash);
            if (period <= 1e-12) return true;
            double d = distance % period;
            if (d < 0) d += period;
            double acc = 0;
            for (int i = 0; i < dash.Length; i++)
            {
                acc += dash[i];
                if (d < acc) return i % 2 == 0;
            }
            return true;
        }
    }
}
