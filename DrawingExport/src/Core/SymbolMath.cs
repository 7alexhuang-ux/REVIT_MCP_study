using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    public struct P2
    {
        public double X, Y;
        public P2(double x, double y) { X = x; Y = y; }
    }

    /// <summary>
    /// 0.6.0：export_family_symbols 的純邏輯（不依賴 Revit API，可單元測試）。
    /// 折線比對、同型實例符號分群、翻轉由兩個 2x2 線性變換推導、貼回後吻合度。單位同輸入（英呎）。
    /// </summary>
    public static class SymbolMath
    {
        // ---------------------------------------------------------------- 折線比對（對應 tools/family_symbols.py）
        public static double DistPtSeg(P2 p, P2 a, P2 b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double l2 = dx * dx + dy * dy;
            if (l2 < 1e-18) return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2;
            t = Math.Max(0, Math.Min(1, t));
            double cx = a.X + t * dx, cy = a.Y + t * dy;
            return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
        }

        public static double DistPtPoly(P2 p, IList<P2> poly)
        {
            if (poly.Count == 0) return double.PositiveInfinity;
            if (poly.Count == 1) return Math.Sqrt((p.X - poly[0].X) * (p.X - poly[0].X) + (p.Y - poly[0].Y) * (p.Y - poly[0].Y));
            double best = double.PositiveInfinity;
            for (int i = 0; i + 1 < poly.Count; i++)
            {
                double d = DistPtSeg(p, poly[i], poly[i + 1]);
                if (d < best) best = d;
            }
            return best;
        }

        private static bool Near(P2 a, P2 b, double tol)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) <= tol;
        }

        /// <summary>兩條折線是否同一條線：端點在容差內（任一方向），且互相的頂點都貼在對方折線上（2 倍容差，容許細分不同）。</summary>
        public static bool PolyMatch(IList<P2> a, IList<P2> b, double tol)
        {
            if (a.Count < 2 || b.Count < 2) return false;
            P2 a0 = a[0], a1 = a[a.Count - 1], b0 = b[0], b1 = b[b.Count - 1];
            bool fwd = Near(a0, b0, tol) && Near(a1, b1, tol);
            bool rev = Near(a0, b1, tol) && Near(a1, b0, tol);
            if (!(fwd || rev)) return false;
            double t2 = tol * 2;
            foreach (var p in a) if (DistPtPoly(p, b) > t2) return false;
            foreach (var p in b) if (DistPtPoly(p, a) > t2) return false;
            return true;
        }

        /// <summary>數量相同且一對一都配得到才算一致。</summary>
        public static bool LineSetMatch(IList<List<P2>> reference, IList<List<P2>> other, double tol)
        {
            if (reference.Count != other.Count) return false;
            var used = new bool[other.Count];
            foreach (var r in reference)
            {
                bool found = false;
                for (int j = 0; j < other.Count; j++)
                {
                    if (used[j]) continue;
                    if (PolyMatch(r, other[j], tol)) { used[j] = true; found = true; break; }
                }
                if (!found) return false;
            }
            return true;
        }

        /// <summary>
        /// 貼回後吻合度＝actual 線被 placed 涵蓋的比例（0–1）。actual 為空回傳 -1（無從比較）。
        /// 容差比 PolyMatch 寬鬆處理「線被視圖裁切／拆段不同」：端點不對但 actual 的所有頂點都貼在某條 placed 線上也算涵蓋。
        /// </summary>
        public static double Fit(IList<List<P2>> actual, IList<List<P2>> placed, double tol)
        {
            if (actual.Count == 0) return -1;
            int n = 0;
            foreach (var a in actual)
            {
                bool ok = false;
                foreach (var b in placed)
                {
                    if (PolyMatch(a, b, tol)) { ok = true; break; }
                }
                if (!ok)
                {
                    foreach (var b in placed)
                    {
                        bool all = true;
                        foreach (var p in a) if (DistPtPoly(p, b) > tol * 2) { all = false; break; }
                        if (all) { ok = true; break; }
                    }
                }
                if (ok) n++;
            }
            return (double)n / actual.Count;
        }

        // ---------------------------------------------------------------- 分群
        /// <summary>
        /// 同型各實例的本地線集合分群（貪婪：與第一個相符的群代表一致就歸入，否則另立新群）。
        /// 回傳每個實例的群編號，群 0＝實例數最多者（同數取先出現者）。
        /// </summary>
        public static int[] Cluster(IList<List<List<P2>>> sets, double tol, out int[] clusterSizes)
        {
            var reps = new List<int>();
            var sizes = new List<int>();
            var raw = new int[sets.Count];
            for (int i = 0; i < sets.Count; i++)
            {
                int g = -1;
                for (int k = 0; k < reps.Count; k++)
                    if (LineSetMatch(sets[reps[k]], sets[i], tol)) { g = k; break; }
                if (g < 0) { g = reps.Count; reps.Add(i); sizes.Add(0); }
                sizes[g]++;
                raw[i] = g;
            }
            // 依群大小重編號（大者為 0）
            var order = new List<int>();
            for (int k = 0; k < sizes.Count; k++) order.Add(k);
            order.Sort((x, y) => sizes[y] != sizes[x] ? sizes[y].CompareTo(sizes[x]) : x.CompareTo(y));
            var remap = new int[sizes.Count];
            clusterSizes = new int[sizes.Count];
            for (int newIdx = 0; newIdx < order.Count; newIdx++) { remap[order[newIdx]] = newIdx; clusterSizes[newIdx] = sizes[order[newIdx]]; }
            var res = new int[sets.Count];
            for (int i = 0; i < sets.Count; i++) res[i] = remap[raw[i]];
            return res;
        }

        /// <summary>本地座標翻轉：x／y／xy 對應 (−x,y)／(x,−y)／(−x,−y)，null＝不翻。</summary>
        public static List<List<P2>> FlipLocal(IList<List<P2>> local, string flip)
        {
            double sx = flip != null && flip.IndexOf('x') >= 0 ? -1 : 1;
            double sy = flip != null && flip.IndexOf('y') >= 0 ? -1 : 1;
            var res = new List<List<P2>>(local.Count);
            foreach (var l in local)
            {
                var pts = new List<P2>(l.Count);
                foreach (var p in l) pts.Add(new P2(sx * p.X, sy * p.Y));
                res.Add(pts);
            }
            return res;
        }

        private static readonly string[] FlipCandidates = { null, "x", "y", "xy" };

        /// <summary>
        /// 0.7.0：同型各實例的本地線集合分群，且「鏡像等價」算同一群。
        /// 起因（2026-12-09 實測）：門、衛浴等實例的 GetSymbolGeometry 會把左右／前後翻轉烤進本地座標（GetTotalTransform 的行列式仍為 +1），
        /// 同型實例的本地符號互為鏡像，0.6 以「完全相符」分群＋用 GeometryInstance.Transform 推導翻轉，結果同型 38/161 個實例貼回後 97% 多出線。
        /// 這裡改成：實例的符號等於群代表的 {不翻, x, y, xy} 任一翻轉就歸入該群，並回傳每個實例相對群代表的翻轉
        /// （貼回時對「群主符號」套這個翻轉：P = origin + sx·lx·bx + sy·ly·by，即得到該實例自己的符號）。
        /// 完全相符優先（不翻）。純看本地符號，不看 Revit 匯出圖面，也不看旗標。群 0＝實例數最多者。
        /// </summary>
        public static int[] ClusterMirror(IList<List<List<P2>>> sets, double tol, out int[] clusterSizes, out string[] relFlip)
        {
            var reps = new List<int>();
            var sizes = new List<int>();
            var raw = new int[sets.Count];
            var rf = new string[sets.Count];
            for (int i = 0; i < sets.Count; i++)
            {
                int g = -1; string fl = null;
                for (int k = 0; k < reps.Count && g < 0; k++)
                {
                    foreach (var f in FlipCandidates)
                    {
                        var cand = f == null ? sets[reps[k]] : FlipLocal(sets[reps[k]], f);
                        if (LineSetMatch(cand, sets[i], tol)) { g = k; fl = f; break; }
                    }
                }
                if (g < 0) { g = reps.Count; reps.Add(i); sizes.Add(0); fl = null; }
                sizes[g]++;
                raw[i] = g; rf[i] = fl;
            }
            var order = new List<int>();
            for (int k = 0; k < sizes.Count; k++) order.Add(k);
            order.Sort((x, y) => sizes[y] != sizes[x] ? sizes[y].CompareTo(sizes[x]) : x.CompareTo(y));
            var remap = new int[sizes.Count];
            clusterSizes = new int[sizes.Count];
            for (int newIdx = 0; newIdx < order.Count; newIdx++) { remap[order[newIdx]] = newIdx; clusterSizes[newIdx] = sizes[order[newIdx]]; }
            var res = new int[sets.Count];
            for (int i = 0; i < sets.Count; i++) res[i] = remap[raw[i]];
            relFlip = rf;
            return res;
        }

        // ---------------------------------------------------------------- 翻轉與行列式
        /// <summary>3x3 基底行列式 X·(Y×Z)；&lt;0＝鏡射。</summary>
        public static double Det3(Vec3 bx, Vec3 by, Vec3 bz) { return bx.Dot(by.Cross(bz)); }

        /// <summary>
        /// 由兩個變換的平面線性部分推導翻轉。M＝[[bx.X, by.X],[bx.Y, by.Y]]（欄＝本地 x、y 軸的像）。
        /// total＝FamilyInstance.GetTotalTransform（貼回時使用的基底），geom＝GeometryInstance.Transform（Revit 實際畫出時用的變換）。
        /// 要求 total·diag(sx,sy) ≈ geom：C = inv(Mtotal)·Mgeom 必須是 ±1 的對角陣；回傳 "x"／"y"／"xy"／null（不翻），
        /// 無法推導（奇異或非 ±1 對角）時 ok=false。
        /// </summary>
        public static string DeriveFlip(Vec3 totBx, Vec3 totBy, Vec3 geoBx, Vec3 geoBy, out bool ok, double eps = 1e-6)
        {
            ok = false;
            double a = totBx.X, b = totBy.X, c = totBx.Y, d = totBy.Y;
            double det = a * d - b * c;
            if (Math.Abs(det) < 1e-9) return null;
            // inv = 1/det * [[d, -b], [-c, a]]
            double i00 = d / det, i01 = -b / det, i10 = -c / det, i11 = a / det;
            double g00 = geoBx.X, g01 = geoBy.X, g10 = geoBx.Y, g11 = geoBy.Y;
            double c00 = i00 * g00 + i01 * g10, c01 = i00 * g01 + i01 * g11;
            double c10 = i10 * g00 + i11 * g10, c11 = i10 * g01 + i11 * g11;
            if (Math.Abs(c01) > eps || Math.Abs(c10) > eps) return null;
            if (Math.Abs(Math.Abs(c00) - 1) > eps || Math.Abs(Math.Abs(c11) - 1) > eps) return null;
            ok = true;
            bool fx = c00 < 0, fy = c11 < 0;
            return fx && fy ? "xy" : fx ? "x" : fy ? "y" : null;
        }

        /// <summary>貼回：P = origin.xy + sx·lx·basisX.xy + sy·ly·basisY.xy（與網頁 placeSymbols 相同）。</summary>
        public static List<List<P2>> Place(IList<List<P2>> local, Vec3 origin, Vec3 bx, Vec3 by, string flip)
        {
            double sx = flip != null && flip.IndexOf('x') >= 0 ? -1 : 1;
            double sy = flip != null && flip.IndexOf('y') >= 0 ? -1 : 1;
            var res = new List<List<P2>>(local.Count);
            foreach (var l in local)
            {
                var pts = new List<P2>(l.Count);
                foreach (var p in l)
                    pts.Add(new P2(origin.X + sx * p.X * bx.X + sy * p.Y * by.X, origin.Y + sx * p.X * bx.Y + sy * p.Y * by.Y));
                res.Add(pts);
            }
            return res;
        }

        /// <summary>兩組平面線的最大端點偏差（每個 a 端點到 b 最近折線的距離之最大值）；任一為空回傳 -1。</summary>
        public static double MaxDeviation(IList<List<P2>> a, IList<List<P2>> b)
        {
            if (a.Count == 0 || b.Count == 0) return -1;
            double worst = 0;
            foreach (var l in a)
            {
                foreach (var p in new[] { l[0], l[l.Count - 1] })
                {
                    double best = double.PositiveInfinity;
                    foreach (var m in b) { double d = DistPtPoly(p, m); if (d < best) best = d; }
                    if (best > worst) worst = best;
                }
            }
            return worst;
        }
    }
}
