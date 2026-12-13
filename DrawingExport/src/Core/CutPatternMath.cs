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
        /// <summary>0.7.20：Hidden 時 Source 是「關掉它的覆寫」，圖樣 id 另有來源（材料／型別粗略填充／較低優先序覆寫）記在這裡；沒有 Hidden 或沒有圖樣時為 null。</summary>
        public string PatternSource;

        public bool IsSet { get { return Pattern >= 0; } }
        /// <summary>0.7.18：這個來源有說任何事（指定圖樣、設不可見、或只改顏色）。</summary>
        public bool HasInfo { get { return Pattern >= 0 || Visible == false || Color != null; } }
    }

    public static class CutPatternMath
    {
        /// <summary>
        /// Revit 切面圖樣的優先序（推定，官方文件沒有逐層說明）：元件覆寫＞過濾器覆寫（依視圖過濾器順序，先出現者勝）＞類別覆寫＞材料（或 Coarse 時的型別粗略填充）。
        /// 0.7.19：圖樣與可見性依優先序取「第一個明示的來源」（指定了圖樣，或設為不可見）——高優先序明示指定圖樣＝顯示，低優先序的不可見不生效
        /// （0.7.18 是任何來源不可見就標 hidden）；顏色仍取第一個有說話的來源（沒有就退回材料顏色）。
        /// 因此「覆寫只改顏色」＝沿用材料圖樣＋覆寫顏色；「最高優先序明示設不可見」＝回傳 Hidden＝true（圖樣 id 仍保留供參考）。
        /// 回傳 null＝沒有任何來源指定圖樣、也沒有被設成不可見。
        /// </summary>
        public static CutSlot ResolveSlot(CutSlot element, IList<CutSlot> filters, CutSlot category, CutSlot material)
        {
            var chain = new List<CutSlot>();
            if (element != null) chain.Add(element);
            if (filters != null) foreach (var f in filters) if (f != null) chain.Add(f);
            if (category != null) chain.Add(category);

            // 0.7.19：第一個「明示」來源＝指定了圖樣，或把切面圖樣設為不可見（只改色、Visible＝true 且沒圖樣＝沒說話，略過）。
            // 它決定可見性：明示指定圖樣且沒設不可見＝顯示，更低優先序的「不可見」不生效；明示設不可見＝hidden。
            CutSlot top = null;
            foreach (var s in chain) if (s.IsSet || s.Visible == false) { top = s; break; }
            bool hidden = top != null && top.Visible == false;

            CutSlot patSrc = null;
            if (top != null && top.IsSet) patSrc = top;
            else
            {
                // 最高優先序是「只設不可見」或沒有明示來源：圖樣 id 往更低優先序找（hidden 時僅供參考）
                foreach (var s in chain) if (s.IsSet) { patSrc = s; break; }
                if (patSrc == null && material != null && material.IsSet) patSrc = material;
            }

            if (patSrc == null && !hidden) return null;

            var r = new CutSlot();
            if (patSrc != null) { r.Pattern = patSrc.Pattern; r.Source = patSrc.Source; }
            else r.Source = top.Source;
            // 0.7.20（0.7.19 審查小修）：只設不可見（沒指定圖樣）的覆寫關掉圖樣時，Source 要是「關掉它的覆寫」（與輸出 warnings 的說明一致），
            // 被保留的圖樣 id 的來源另放 PatternSource；0.7.19 在這種情況下 Source 給了圖樣來源（材料），與說明相反。
            if (hidden && top != null)
            {
                r.PatternSource = patSrc != null ? patSrc.Source : null;
                r.Source = top.Source;
            }
            CutSlot colSrc = null;
            foreach (var s in chain) if (s.Color != null) { colSrc = s; break; }
            if (colSrc == null && material != null && material.Color != null) colSrc = material;
            if (colSrc != null) { r.Color = colSrc.Color; r.ColorSource = colSrc.Source; }
            if (hidden) { r.Hidden = true; r.Visible = false; }
            return r;
        }

        /// <summary>
        /// 0.7.20：patterns 字典的 key。主文件的圖樣＝圖樣 id；連結文件的圖樣 id 屬於連結文件、可能與主文件同號，
        /// 用「L&lt;連結實例id&gt;:&lt;圖樣id&gt;」區分。linkInstanceId ＜ 0 表示主文件。
        /// </summary>
        public static string PatternKey(long patternId, long linkInstanceId)
        {
            return linkInstanceId < 0
                ? patternId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "L" + linkInstanceId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + patternId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 0.7.19：視圖種類（輸出 view.kind）：plan（平面類）、section（剖面）、elevation（立面）、detail（詳圖）、other。輸入是 View.ViewType.ToString()。
        /// </summary>
        public static string ViewKind(string viewType)
        {
            switch (viewType ?? "")
            {
                case "FloorPlan": case "CeilingPlan": case "EngineeringPlan": case "AreaPlan": return "plan";
                case "Section": return "section";
                case "Elevation": return "elevation";
                case "Detail": return "detail";
                default: return "other";
            }
        }

        /// <summary>
        /// 0.7.19：模型座標原點 (0,0,0) 投影到視圖座標系的 (u,v)（英呎）：u＝(0−origin)·right、v＝(0−origin)·up。
        /// Model 圖樣的「專案內部原點」在視圖 uv 的落點。平面視圖 origin xy＝(0,0) 時為 (0,0)；剖面／立面／詳圖視圖才非零（推定，待實機核對）。
        /// </summary>
        public static double[] ModelOriginUv(double[] origin, double[] right, double[] up)
        {
            if (origin == null || right == null || up == null || origin.Length < 3 || right.Length < 3 || up.Length < 3) return new double[] { 0.0, 0.0 };
            double u = -(origin[0] * right[0] + origin[1] * right[1] + origin[2] * right[2]);
            double v = -(origin[0] * up[0] + origin[1] * up[1] + origin[2] * up[2]);
            return new double[] { u + 0.0, v + 0.0 };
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

        /// <summary>
        /// 0.7.21：Coarse 時是否改用型別的「Coarse Scale Fill Pattern」。只有 HostObject（牆、樓板、屋頂、天花板；型別是 HostObjAttributes）用它；
        /// 族群實例（柱、結構柱、家具…）即使型別碰巧有這組參數也退回材料切面圖樣。
        /// 0.7.20 只看「型別有沒有這個參數」（hasParameter），L3 柱 1275855／1275998／1363785／1440827 因此被判成「Coarse 型別沒設圖樣＝無圖樣」，
        /// 但答案線有與材料 Gypsum Wall Board（Sand）重合的短線。
        /// </summary>
        public static bool UseTypeCoarseFill(bool hasCoarseParameter, bool typeIsHostObjAttributes)
        {
            return hasCoarseParameter && typeIsHostObjAttributes;
        }

        /// <summary>
        /// 0.7.22：垂直平面（牆側面）的「面內水平方向」：法向 (nx,ny,nz) 的水平分量逆時針轉 90°＝(−ny, nx, 0)，正規化。法向幾乎垂直（水平分量 &lt; 1e-9）回 null。
        /// 這個方向是牆面表面圖樣的 u 軸（v 軸＝世界 Z）；正負號任意（check_cut_patterns.py 兩個符號都試）。
        /// </summary>
        public static double[] VerticalFaceHorizontalDir(double[] normal)
        {
            if (normal == null || normal.Length < 3) return null;
            double h = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1]);
            if (h < 1e-9) return null;
            return new[] { -normal[1] / h, normal[0] / h, 0.0 };
        }

        /// <summary>
        /// 0.7.22：垂直牆面上的表面圖樣被剖面／立面視圖「斜視」時的橫向壓縮係數 s＝|e1·right|（e1＝面內水平方向，right＝視圖右方向）。
        /// 面內水平 u 的圖樣長度投影到視圖 u 時乘 s，面內 v（世界 Z）不變：面內角度 θ 的線在視圖變成 atan(tanθ／s)；
        /// 間距（垂直距離）d 變成 d／sqrt(sin²θ／s²＋cos²θ)。s＝1＝正對視圖（圖樣不變形）。法向沒有水平分量（水平面）回 null。
        /// 0.7.20 離線研究：A301 的 619623 牆與視線夾 7.5°（s＝0.1305），Sand 的 60°／120°／0° 變成 85.7°／94.3°／0°，線長 0.1056 ft × 0.874／0.1305 與實測 0.0917／0.0138 吻合。
        /// </summary>
        public static double? VerticalFaceSinToView(double[] normal, double[] right)
        {
            var e1 = VerticalFaceHorizontalDir(normal);
            if (e1 == null || right == null || right.Length < 3) return null;
            double s = Math.Abs(e1[0] * right[0] + e1[1] * right[1] + e1[2] * right[2]);
            return s > 1.0 ? 1.0 : s;
        }

        /// <summary>0.7.22：面內角度 θ（度）經橫向壓縮 s 後在視圖的角度（度，[0,180)）；s≤0 回 90。</summary>
        public static double ObliqueAngleDeg(double thetaDeg, double s)
        {
            if (s <= 1e-12) return 90.0;
            double th = thetaDeg * Math.PI / 180.0;
            return LineAngleDeg(Math.Atan2(Math.Sin(th), s * Math.Cos(th)) * 180.0 / Math.PI);
        }

        /// <summary>0.7.22：面內間距 d（垂直距離）、面內角度 θ（度）經橫向壓縮 s 後在視圖的垂直距離。</summary>
        public static double ObliqueSpacing(double spacing, double thetaDeg, double s)
        {
            if (s <= 1e-12) return 0.0;
            double th = thetaDeg * Math.PI / 180.0;
            double sn = Math.Sin(th), cs = Math.Cos(th);
            return spacing / Math.Sqrt(sn * sn / (s * s) + cs * cs);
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
