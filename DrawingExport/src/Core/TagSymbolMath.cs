using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.13：export_tag_symbols 的純邏輯（不依賴 Revit API，可單元測試）。單位同輸入（英呎）。
    /// 標籤實例在視圖座標 (u,v) 畫出的線，換算成「標籤本地座標」：原點＝標籤頭位置 tagHead、座標軸隨標籤旋轉（轉回 0 度）。
    /// 同型各實例換算後應該是同一組線（標籤框／菱形／長圓角），引線則每個實例不同。
    /// </summary>
    public static class TagSymbolMath
    {
        /// <summary>視圖座標 → 標籤本地座標：先減 tagHead，再轉 −rot（rot 為標籤旋轉，弧度，逆時針為正）。</summary>
        public static P2 ToLocal(double u, double v, double headU, double headV, double rotRad)
        {
            double dx = u - headU, dy = v - headV;
            double c = Math.Cos(-rotRad), s = Math.Sin(-rotRad);
            return new P2(c * dx - s * dy, s * dx + c * dy);
        }

        /// <summary>標籤本地座標 → 視圖座標（ToLocal 的反運算；網頁貼符號的公式）。</summary>
        public static P2 FromLocal(double x, double y, double headU, double headV, double rotRad)
        {
            double c = Math.Cos(rotRad), s = Math.Sin(rotRad);
            return new P2(headU + c * x - s * y, headV + s * x + c * y);
        }

        /// <summary>flat [u0,v0,u1,v1,…] 的視圖座標折線 → 本地折線。</summary>
        public static List<P2> PolyToLocal(double[] flat, double headU, double headV, double rotRad)
        {
            var res = new List<P2>(flat.Length / 2);
            for (int i = 0; i + 1 < flat.Length; i += 2) res.Add(ToLocal(flat[i], flat[i + 1], headU, headV, rotRad));
            return res;
        }

        /// <summary>
        /// 共識線：從 reference 實例的線中，只留下「在 minFrac 比例以上的實例中也找得到（PolyMatch）」的線。
        /// 用途：所有實例都有引線時（例：牆標籤），引線每個實例不同、框每個實例相同，共識濾掉引線。
        /// sets＝各實例的本地線集合；refIdx＝取線的實例；回傳 reference 內被保留的線索引。實例數 &lt; 3 不濾（沒有共識可言）。
        /// </summary>
        public static List<int> ConsensusLineIndexes(IList<List<List<P2>>> sets, int refIdx, double tol, double minFrac)
        {
            var keep = new List<int>();
            var reference = sets[refIdx];
            if (sets.Count < 3) { for (int i = 0; i < reference.Count; i++) keep.Add(i); return keep; }
            for (int i = 0; i < reference.Count; i++)
            {
                int hit = 0;
                for (int k = 0; k < sets.Count; k++)
                {
                    bool found = false;
                    foreach (var other in sets[k]) if (SymbolMath.PolyMatch(reference[i], other, tol)) { found = true; break; }
                    if (found) hit++;
                }
                if ((double)hit / sets.Count >= minFrac) keep.Add(i);
            }
            return keep;
        }

        /// <summary>
        /// 0.7.14：共識過濾（分群之前先做）。0.7.13 的順序是「先分群、再對第一群取共識線」：全部實例都有引線時，每個實例的引線不同，
        /// 分群前的線集合含引線，同型標籤（Wall Tag）被分成一堆只含單一實例的群，共識線只套在第 0 群。
        /// 這裡先在全部實例上選一個參考實例（最多試前 maxRefCandidates 個，取「被保留的共識線最多」者，同數取最前面），
        /// 用 ConsensusLineIndexes 得到共識線，再對每個實例回傳「它自己哪些線與共識線吻合（PolyMatch）」的索引。
        /// 之後用這些過濾後的線去分群，群的差異才只反映框／菱形／可見性差異，不含引線。
        /// 實例數 &lt; 3 不濾（回傳每個實例全部線的索引）。refUsed 回傳選中的參考實例索引。
        /// </summary>
        public static List<List<int>> ConsensusFilter(IList<List<List<P2>>> sets, double tol, double minFrac, out int refUsed, int maxRefCandidates = 30)
        {
            refUsed = 0;
            var res = new List<List<int>>();
            if (sets.Count < 3)
            {
                foreach (var set in sets) { var all = new List<int>(); for (int i = 0; i < set.Count; i++) all.Add(i); res.Add(all); }
                return res;
            }
            List<int> bestKeep = null;
            int cands = Math.Min(sets.Count, Math.Max(1, maxRefCandidates));
            for (int r = 0; r < cands; r++)
            {
                var keep = ConsensusLineIndexes(sets, r, tol, minFrac);
                if (bestKeep == null || keep.Count > bestKeep.Count) { bestKeep = keep; refUsed = r; }
            }
            var consensus = new List<List<P2>>();
            foreach (var i in bestKeep) consensus.Add(sets[refUsed][i]);
            foreach (var set in sets)
            {
                var idx = new List<int>();
                for (int i = 0; i < set.Count; i++)
                    foreach (var c in consensus) if (SymbolMath.PolyMatch(set[i], c, tol)) { idx.Add(i); break; }
                res.Add(idx);
            }
            return res;
        }

        /// <summary>符號線是否都在實例畫出的線裡（以 PolyMatch 或頂點都貼在某條線上）；回傳被涵蓋的符號線比例（0–1），符號沒有線回 -1。</summary>
        public static double Coverage(IList<List<P2>> symbol, IList<List<P2>> drawn, double tol)
        {
            if (symbol.Count == 0) return -1;
            return SymbolMath.Fit(symbol, drawn, tol);
        }

        /// <summary>多條折線的外框 [minX, minY, maxX, maxY]；沒有點回 null。</summary>
        public static double[] Bounds(IList<List<P2>> polys)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue; bool any = false;
            foreach (var l in polys) foreach (var p in l) { any = true; x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
            return any ? new[] { x0, y0, x1, y1 } : null;
        }
    }
}
