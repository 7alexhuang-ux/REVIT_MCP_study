using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitDrawingExport.Core
{
    /// <summary>一筆線寬校準取樣：在比例 <see cref="Scale"/> 的暫存視圖裡，筆號 <see cref="Pen"/> 的線被 CustomExporter 回報的 LineWidth（英呎）。</summary>
    public sealed class WeightSample
    {
        public int Pen;
        public int Scale;
        public double WidthFt;
        public WeightSample() { }
        public WeightSample(int pen, int scale, double widthFt) { Pen = pen; Scale = scale; WidthFt = widthFt; }
    }

    /// <summary>線寬校準結果的彙整（0.7.6）。</summary>
    public sealed class WeightAnalysis
    {
        /// <summary>任一筆號在不同比例下的線寬差超過容差＝線寬表隨視圖比例改變。</summary>
        public bool ScaleDependent;
        /// <summary>隨比例改變的筆號。</summary>
        public List<int> DependentPens = new List<int>();
        /// <summary>每個比例下，筆號越大線寬是否不遞減（Revit 線寬表預期如此）。</summary>
        public bool MonotonicInPen = true;
        /// <summary>有取到線寬的取樣數／全部取樣數。</summary>
        public int Measured;
        public int Total;
    }

    /// <summary>
    /// 0.7.6：線寬校準（probe_line_weights）的純函式。Revit 沒有公開 API 可讀「線寬表」（Manage → Additional Settings → Line Weights），
    /// 所以外掛在暫存視圖裡對每個筆號畫一條線、請 CustomExporter 回報 LineWidth，再由這裡彙整。
    /// </summary>
    public static class LineWeightMath
    {
        public const double MmPerFt = 304.8;
        public const int MaxScales = 8;

        public static double ToMm(double ft) { return ft * MmPerFt; }

        /// <summary>筆號清單正規化：只留 1–16、去重、由小到大；null／空＝1..16。</summary>
        public static List<int> NormalizePens(IEnumerable<int> pens)
        {
            var l = pens == null ? new List<int>() : pens.Where(p => p >= 1 && p <= 16).Distinct().OrderBy(p => p).ToList();
            if (l.Count == 0) l = Enumerable.Range(1, 16).ToList();
            return l;
        }

        /// <summary>比例清單正規化：只留 1–100000 的正整數、去重、保留輸入順序、最多 <see cref="MaxScales"/> 個。</summary>
        public static List<int> NormalizeScales(IEnumerable<int> scales)
        {
            var l = new List<int>();
            if (scales != null)
                foreach (var s in scales)
                    if (s >= 1 && s <= 100000 && !l.Contains(s)) { l.Add(s); if (l.Count >= MaxScales) break; }
            return l;
        }

        /// <summary>取樣 → 每個筆號、每個比例的線寬（毫米；同一格有多筆取最大者）。外層 key＝筆號，內層 key＝比例。</summary>
        public static SortedDictionary<int, SortedDictionary<int, double>> BuildTableMm(IEnumerable<WeightSample> samples)
        {
            var t = new SortedDictionary<int, SortedDictionary<int, double>>();
            foreach (var s in samples)
            {
                if (s.WidthFt < 0 || double.IsNaN(s.WidthFt)) continue;
                SortedDictionary<int, double> row;
                if (!t.TryGetValue(s.Pen, out row)) { row = new SortedDictionary<int, double>(); t[s.Pen] = row; }
                double mm = ToMm(s.WidthFt), old;
                if (!row.TryGetValue(s.Scale, out old) || mm > old) row[s.Scale] = mm;
            }
            return t;
        }

        /// <summary>彙整：線寬表是否隨比例改變、是否隨筆號單調。容差單位毫米（預設 0.002，約 1%×0.2 mm）。</summary>
        public static WeightAnalysis Analyze(IEnumerable<WeightSample> samples, double tolMm = 0.002)
        {
            var list = samples.ToList();
            var a = new WeightAnalysis { Total = list.Count, Measured = list.Count(s => s.WidthFt >= 0 && !double.IsNaN(s.WidthFt)) };
            var table = BuildTableMm(list);
            foreach (var kv in table)
            {
                if (kv.Value.Count < 2) continue;
                double mn = kv.Value.Values.Min(), mx = kv.Value.Values.Max();
                if (mx - mn > tolMm) { a.ScaleDependent = true; a.DependentPens.Add(kv.Key); }
            }
            var scales = list.Select(s => s.Scale).Distinct().ToList();
            foreach (var sc in scales)
            {
                double prev = double.MinValue;
                foreach (var pen in table.Keys)
                {
                    double v;
                    if (!table[pen].TryGetValue(sc, out v)) continue;
                    if (v + tolMm < prev) a.MonotonicInPen = false;
                    prev = Math.Max(prev, v);
                }
            }
            return a;
        }

        /// <summary>反查：在比例 scale 下，線寬 wmm（毫米）最接近哪個筆號；差超過 tolMm 回 null（表示這個線寬不在該比例的線寬表裡）。</summary>
        public static int? NearestPen(IDictionary<int, SortedDictionary<int, double>> tableMm, int scale, double wmm, double tolMm = 0.002)
        {
            int? best = null; double bestD = double.MaxValue;
            foreach (var kv in tableMm)
            {
                double v;
                if (!kv.Value.TryGetValue(scale, out v)) continue;
                double d = Math.Abs(v - wmm);
                if (d < bestD) { bestD = d; best = kv.Key; }
            }
            return best.HasValue && bestD <= tolMm ? best : null;
        }

        /// <summary>
        /// 驗證用：匯出檔裡某個比例下出現的線寬（毫米）是否都落在該比例的線寬表裡。
        /// 回傳不在表裡的線寬值（去重、四捨五入到 0.0001 mm）；空清單＝全部命中。
        /// </summary>
        public static List<double> WidthsNotInTable(IDictionary<int, SortedDictionary<int, double>> tableMm, int scale, IEnumerable<double> wmms, double tolMm = 0.002)
        {
            var miss = new SortedSet<double>();
            foreach (var w in wmms)
            {
                if (w <= 0 || double.IsNaN(w)) continue;   // 0＝沒有線寬（edge 等），不比
                if (!NearestPen(tableMm, scale, w, tolMm).HasValue) miss.Add(Math.Round(w, 4));
            }
            return miss.ToList();
        }
    }
}
