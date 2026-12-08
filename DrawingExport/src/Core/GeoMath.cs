using System;
using System.Collections.Generic;

namespace RevitDrawingExport.Core
{
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator *(Vec3 a, double s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;
        public Vec3 Cross(Vec3 o) => new Vec3(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vec3 Normalized()
        {
            double l = Length;
            return l < 1e-12 ? this : new Vec3(X / l, Y / l, Z / l);
        }
    }

    /// <summary>
    /// 視圖座標系：以 Origin 為原點、Right／Up 為 u／v 軸、ViewDir 為深度軸（Revit 的 ViewDirection，朝向觀看者）。
    /// u = (p - Origin)·Right，v = (p - Origin)·Up，w = (p - Origin)·ViewDir。單位同輸入（Revit 內部為英呎）。
    /// </summary>
    public sealed class ViewFrame
    {
        public Vec3 Origin, Right, Up, ViewDir;

        public ViewFrame(Vec3 origin, Vec3 right, Vec3 up, Vec3 viewDir)
        {
            Origin = origin;
            Right = right.Normalized();
            Up = up.Normalized();
            ViewDir = viewDir.Normalized();
        }

        public void Project(Vec3 p, out double u, out double v, out double w)
        {
            var d = p - Origin;
            u = d.Dot(Right);
            v = d.Dot(Up);
            w = d.Dot(ViewDir);
        }

        /// <summary>方向向量（不含原點平移）投影到 u／v。</summary>
        public void ProjectDir(Vec3 dir, out double du, out double dv)
        {
            du = dir.Dot(Right);
            dv = dir.Dot(Up);
        }
    }

    /// <summary>曲線細分（純邏輯，不依賴 Revit API）。</summary>
    public static class CurveTessellator
    {
        /// <summary>
        /// 圓弧細分：以弦高容差（sagitta）決定分段數。center/normal 定義圓所在平面，
        /// start/end 為弧起訖角（弧度，相對 xAxis、依 normal 右手方向遞增）。
        /// 回傳含兩端點的點列。tolerance 單位同半徑（英呎）。
        /// </summary>
        public static List<Vec3> SubdivideArc(Vec3 center, Vec3 xAxis, Vec3 normal, double radius,
            double startAngle, double endAngle, double tolerance, int maxSegments = 512)
        {
            var pts = new List<Vec3>();
            var xa = xAxis.Normalized();
            var ya = normal.Normalized().Cross(xa).Normalized();
            double sweep = endAngle - startAngle;
            double abs = Math.Abs(sweep);
            int n;
            if (radius <= 1e-12 || abs <= 1e-12) n = 1;
            else
            {
                double tol = Math.Min(Math.Max(tolerance, 1e-9), radius * 0.999999);
                double step = 2.0 * Math.Acos(1.0 - tol / radius); // 單段最大圓心角
                n = (int)Math.Ceiling(abs / Math.Max(step, 1e-6));
                n = Math.Max(2, Math.Min(maxSegments, n));
            }
            for (int i = 0; i <= n; i++)
            {
                double a = startAngle + sweep * i / n;
                pts.Add(center + xa * (radius * Math.Cos(a)) + ya * (radius * Math.Sin(a)));
            }
            return pts;
        }

        /// <summary>折線長度。</summary>
        public static double PolylineLength(IList<Vec3> pts)
        {
            double t = 0;
            for (int i = 1; i < pts.Count; i++) t += (pts[i] - pts[i - 1]).Length;
            return t;
        }

        /// <summary>Douglas-Peucker 簡化 2D 折線（u,v 交錯陣列），回傳保留點索引。供輸出瘦身用。</summary>
        public static List<int> SimplifyIndices(double[] uv, double tolerance)
        {
            int n = uv.Length / 2;
            var keep = new bool[n];
            if (n == 0) return new List<int>();
            keep[0] = true; keep[n - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, n - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                double maxD = -1; int idx = -1;
                for (int i = a + 1; i < b; i++)
                {
                    double d = PointSegDist(uv[2 * i], uv[2 * i + 1], uv[2 * a], uv[2 * a + 1], uv[2 * b], uv[2 * b + 1]);
                    if (d > maxD) { maxD = d; idx = i; }
                }
                if (idx >= 0 && maxD > tolerance)
                {
                    keep[idx] = true;
                    stack.Push((a, idx));
                    stack.Push((idx, b));
                }
            }
            var r = new List<int>();
            for (int i = 0; i < n; i++) if (keep[i]) r.Add(i);
            return r;
        }

        private static double PointSegDist(double px, double py, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay;
            double l2 = dx * dx + dy * dy;
            if (l2 < 1e-18) return Math.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
            double t = ((px - ax) * dx + (py - ay) * dy) / l2;
            t = Math.Max(0, Math.Min(1, t));
            double cx = ax + t * dx, cy = ay + t * dy;
            return Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
        }
    }
}
