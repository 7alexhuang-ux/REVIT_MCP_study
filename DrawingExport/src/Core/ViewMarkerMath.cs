using System;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.11：export_view_markers 用的純函式（不依賴 Revit API，有單元測試）。
    /// 全部在「世界座標 XY 平面」計算（單位同輸入，呼叫端用英呎）。
    /// </summary>
    public static class ViewMarkerMath
    {
        /// <summary>
        /// 剖面視圖 CropBox 的左右範圍換成平面上的線段：CropBox.Transform 的原點與 X 軸（＝視圖 Right）在 XY 的分量，
        /// 線段端點＝原點 + X軸 × minX、原點 + X軸 × maxX。回傳 [x0,y0,x1,y1]。
        /// 這是「由視圖定義推出的線」（derived），不是 Revit 實際畫出的剖面線；實際線兩端另有外伸，見 schema §31。
        /// </summary>
        public static double[] SectionLineFromCrop(double ox, double oy, double bxx, double bxy, double minX, double maxX)
        {
            return new[] { ox + bxx * minX, oy + bxy * minX, ox + bxx * maxX, oy + bxy * maxX };
        }

        /// <summary>
        /// CropBox（局部座標 minX,minY～maxX,maxY）四個角轉成世界 XY，順序＝左下、右下、右上、左上（局部座標的逆時針）。
        /// 回傳 [x0,y0,x1,y1,x2,y2,x3,y3]。bx／by＝局部 X 軸、局部 Y 軸在世界 XY 的分量。
        /// </summary>
        public static double[] RectCorners(double ox, double oy, double bxx, double bxy, double byx, double byy,
            double minX, double minY, double maxX, double maxY)
        {
            double[,] c = { { minX, minY }, { maxX, minY }, { maxX, maxY }, { minX, maxY } };
            var r = new double[8];
            for (int i = 0; i < 4; i++)
            {
                r[2 * i] = ox + bxx * c[i, 0] + byx * c[i, 1];
                r[2 * i + 1] = oy + bxy * c[i, 0] + byy * c[i, 1];
            }
            return r;
        }

        /// <summary>
        /// 0.7.21：3D 版——CropBox 局部座標 (lx,ly,0) → 世界座標：origin＋bx×lx＋by×ly（origin、bx、by 各 3 個分量）。
        /// export_view_markers 的 host 視圖是剖面／立面時，標記的 CropBox 在垂直平面上，只算世界 XY 會把 Z 丟掉（0.7.20 以前的 derived 只有 XY）。
        /// </summary>
        public static double[] Point3d(double[] origin, double[] bx, double[] by, double lx, double ly)
        {
            return new[]
            {
                origin[0] + bx[0] * lx + by[0] * ly,
                origin[1] + bx[1] * lx + by[1] * ly,
                origin[2] + bx[2] * lx + by[2] * ly,
            };
        }

        /// <summary>0.7.21：CropBox 四角的世界 3D 座標（左下、右下、右上、左上），回傳 12 個數 [x0,y0,z0,…]。</summary>
        public static double[] RectCorners3d(double[] origin, double[] bx, double[] by, double minX, double minY, double maxX, double maxY)
        {
            double[,] c = { { minX, minY }, { maxX, minY }, { maxX, maxY }, { minX, maxY } };
            var r = new double[12];
            for (int i = 0; i < 4; i++)
            {
                var p = Point3d(origin, bx, by, c[i, 0], c[i, 1]);
                r[3 * i] = p[0]; r[3 * i + 1] = p[1]; r[3 * i + 2] = p[2];
            }
            return r;
        }

        /// <summary>0.7.21：剖面／詳圖「由 CropBox 左右範圍推出的線」的 3D 兩端點（局部 y＝0），回傳 [x0,y0,z0,x1,y1,z1]。</summary>
        public static double[] SectionLine3d(double[] origin, double[] bx, double[] by, double minX, double maxX)
        {
            var a = Point3d(origin, bx, by, minX, 0.0);
            var b = Point3d(origin, bx, by, maxX, 0.0);
            return new[] { a[0], a[1], a[2], b[0], b[1], b[2] };
        }

        /// <summary>
        /// 立面視圖「從標記往哪看」的平面方向：Revit 的 View.ViewDirection 指向「觀看者」（與看的方向相反），所以看的方向＝ −ViewDirection。
        /// 回傳單位向量 [dx,dy]（XY 投影後正規化）；XY 分量為 0（垂直視圖）回 null。
        /// </summary>
        public static double[] LookDirectionXY(double viewDirX, double viewDirY)
        {
            double len = Math.Sqrt(viewDirX * viewDirX + viewDirY * viewDirY);
            if (len < 1e-9) return null;
            return new[] { -viewDirX / len, -viewDirY / len };
        }

        /// <summary>方向角（度，0＝+X、逆時針為正，範圍 (−180,180]），四捨五入到 n 位。</summary>
        public static double AngleDeg(double dx, double dy, int digits = 4)
        {
            return Math.Round(Math.Atan2(dy, dx) * 180.0 / Math.PI, digits);
        }

        /// <summary>點列的外框 [minX,minY,maxX,maxY]（flat x,y 陣列）；空陣列回 null。</summary>
        public static double[] BoundsOf(double[] flatXY)
        {
            if (flatXY == null || flatXY.Length < 2) return null;
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for (int i = 0; i + 1 < flatXY.Length; i += 2)
            {
                x0 = Math.Min(x0, flatXY[i]); x1 = Math.Max(x1, flatXY[i]);
                y0 = Math.Min(y0, flatXY[i + 1]); y1 = Math.Max(y1, flatXY[i + 1]);
            }
            return new[] { x0, y0, x1, y1 };
        }

        /// <summary>
        /// 視圖類型 → 標記種類：<c>IsCallout</c> 優先（callout 本身的 ViewType 是平面／剖面，不能只看 ViewType）；
        /// 其餘依 ViewType 名稱（Section／Elevation／Detail），其他＝<c>unknown</c>。
        /// </summary>
        public static string MarkerKind(bool isCallout, string viewTypeName)
        {
            if (isCallout) return "callout";
            switch (viewTypeName)
            {
                case "Section": return "section";
                case "Elevation": return "elevation";
                case "Detail": return "detail";
                default: return "unknown";
            }
        }
    }
}
