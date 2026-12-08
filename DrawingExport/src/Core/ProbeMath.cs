using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.3：從 PlanRegionProbe／SymbolExporter 抽出的純函式（不依賴 Revit API，可單元測試）。
    /// Snap（bestGuess 取整）、controlMatch 判斷、Plan Region 命中（偶奇規則）、薄片 z 判斷。單位英呎。
    /// </summary>
    public static class ProbeMath
    {
        public static readonly double[] SnapGrids = { 1.0, 0.5, 0.25, 1.0 / 12, 1.0 / 24, 1.0 / 96 };
        public static readonly string[] SnapNames = { "1ft", "1/2ft", "1/4ft", "1in", "1/2in", "1/8in" };

        /// <summary>區間 [lo, hi] 內「最整」的值：依序試 1 ft、1/2 ft、1/4 ft、1 吋、1/2 吋、1/8 吋的倍數，第一個落在區間內者；都沒有取中點；NaN 輸入回 NaN。</summary>
        public static double Snap(double lo, double hi, out string grid)
        {
            grid = null;
            if (double.IsNaN(lo) || double.IsNaN(hi)) return double.NaN;
            for (int i = 0; i < SnapGrids.Length; i++)
            {
                double g = SnapGrids[i];
                double k = Math.Ceiling((lo - 1e-9) / g);
                double v = k * g;
                if (v <= hi + 1e-9) { grid = SnapNames[i]; return v; }
            }
            grid = "midpoint";
            return (lo + hi) / 2;
        }

        /// <summary>對照組判斷：視圖剖切面 expCut 落在對照組剖切面區間 [cutLo, cutHi] ±tol（預設 0.02 ft）內。任一值為 NaN 回 false。</summary>
        public static bool ControlMatch(double expCut, double cutLo, double cutHi, double tol = 0.02)
        {
            if (double.IsNaN(expCut) || double.IsNaN(cutLo) || double.IsNaN(cutHi)) return false;
            return expCut >= cutLo - tol && expCut <= cutHi + tol;
        }

        /// <summary>點 (x, y) 是否在多個迴圈的偶奇規則內部（loop 為 [x0,y0,x1,y1,…]；多個迴圈以異或累計，內圈＝洞）。</summary>
        public static bool PointInLoops(IList<double[]> loops, double x, double y)
        {
            if (loops == null) return false;
            bool c = false;
            foreach (var l in loops)
            {
                int n = l.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double xi = l[2 * i], yi = l[2 * i + 1], xj = l[2 * j], yj = l[2 * j + 1];
                    if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) c = !c;
                }
            }
            return c;
        }

        /// <summary>回傳第一個包含 (x, y) 的項目索引（取第一個命中者）；沒有回 -1。</summary>
        public static int FindRegionIndex(IList<IList<double[]>> regionLoops, double x, double y)
        {
            if (regionLoops == null) return -1;
            for (int i = 0; i < regionLoops.Count; i++)
                if (PointInLoops(regionLoops[i], x, y)) return i;
            return -1;
        }

        /// <summary>
        /// 0.7.14：探針（長 lenFt 的橫線，起點 x, y）加外擴 margin 後，是否與元件外框 box（[minx, miny, maxx, maxy]）重疊。
        /// 與 PlanRegionProbe.PickPoints 原本內嵌的判斷相同；抽出來讓 hideBlockers 能找出「全部」重疊的元件（不只第一個）。
        /// </summary>
        public static bool ProbeHitsBox(double x, double y, double lenFt, double margin, double[] box)
        {
            return x + lenFt + margin > box[0] && x - margin < box[2] && y + margin > box[1] && y - margin < box[3];
        }

        /// <summary>探針與哪些外框重疊：回傳索引（依 boxes 順序，全部）。</summary>
        public static List<int> BoxesHit(IList<double[]> boxes, double x, double y, double lenFt, double margin)
        {
            var res = new List<int>();
            for (int i = 0; i < boxes.Count; i++) if (ProbeHitsBox(x, y, lenFt, margin, boxes[i])) res.Add(i);
            return res;
        }

        public const double SheetThicknessFt = 0.01, SheetZTolFt = 0.02;

        /// <summary>
        /// 0.7.3：薄片在剖切面以上、但屬於「底在剖切面以下」的垂直柱體的頂面——Revit 把柱體在剖切面的切面輪廓畫出來（pen 2），輪廓＝頂面輪廓。
        /// 門的框（8 邊）與門扇片、1506352 這類 12／8／2 邊片都是這種（A101 L1：25 片，片高於實例原點 7.17–8.33 ft，原點低於剖切面 3.75–4.0 ft）。
        /// 條件：薄片、實例原點 ≤ 剖切面（容差 0.02 ft）、片比原點高不超過 maxRiseFt（預設 12 ft）。厚實體不適用（有真正的上下界，照原判斷）。
        /// </summary>
        public static bool SheetSpansCut(bool sheet, double sheetZlo, double instanceOriginZ, double cutZ, double maxRiseFt = 12.0)
        {
            if (!sheet || double.IsInfinity(cutZ) || double.IsNaN(instanceOriginZ)) return false;
            return instanceOriginZ <= cutZ + SheetZTolFt && (sheetZlo - instanceOriginZ) <= maxRiseFt && sheetZlo > cutZ;
        }

        /// <summary>
        /// 實體 z 判斷。薄片（z 厚度 ≤ 0.01 ft）含邊界（容差 0.02 ft）：aboveCut = zlo &gt; cutZ + 0.02、belowBottom = zhi &lt; botZ − 0.02；
        /// 厚實體嚴格：aboveCut = zlo ≥ cutZ − 1e-6、belowBottom = zhi ≤ botZ + 1e-6。
        /// </summary>
        public static void ClassifyZ(double zlo, double zhi, double cutZ, double botZ, out bool sheet, out bool aboveCut, out bool belowBottom)
        {
            sheet = (zhi - zlo) <= SheetThicknessFt;
            aboveCut = sheet ? zlo > cutZ + SheetZTolFt : zlo >= cutZ - 1e-6;
            belowBottom = sheet ? zhi < botZ - SheetZTolFt : zhi <= botZ + 1e-6;
        }
    }
}
