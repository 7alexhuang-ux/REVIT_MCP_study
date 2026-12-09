using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RevitDrawingExport.Core
{
    /// <summary>
    /// 0.7.16：export_view_2d 的 <c>viewRangeOverride</c>（暫時改平面視圖 View Range、匯出後 RollBack）用到的純函式——
    /// 參數解析、合法性檢查（Top ≥ Cut ≥ Bottom ≥ ViewDepth）、「RollBack 後是否還原」與「改完是否等於要求值」的比對。不依賴 Revit API。
    /// 約定：偏移單位英呎，一律相對視圖的 GenLevel（要求的平面參照樓層＝GenLevel、offset＝要求值）；陣列順序固定 [top, cut, bottom, viewDepth]。
    /// </summary>
    public static class ViewRangeOverrideMath
    {
        public static readonly string[] PlaneNames = { "top", "cut", "bottom", "viewDepth" };
        /// <summary>要求物件的鍵（與 PlaneNames 一一對應）：{"topOffsetFt":…, "cutOffsetFt":4, "bottomOffsetFt":0, "depthOffsetFt":-4}。</summary>
        public static readonly string[] RequestKeys = { "topOffsetFt", "cutOffsetFt", "bottomOffsetFt", "depthOffsetFt" };
        public const double MaxAbsOffsetFt = 1000.0;
        /// <summary>改完讀回與要求值、RollBack 後讀回與原值的比對容差（英呎）。</summary>
        public const double Tol = 1e-6;

        /// <summary>解析要求物件。未知鍵、非數字、NaN／無限大、超過 ±1000 ft、一個鍵都沒有都丟 ArgumentException（直接報錯，不默默略過）。</summary>
        public static double?[] Parse(JObject o)
        {
            if (o == null) throw new ArgumentException("viewRangeOverride 必須是物件，例：{\"cutOffsetFt\":4,\"bottomOffsetFt\":0,\"depthOffsetFt\":-4}");
            var req = new double?[4];
            foreach (var kv in o)
            {
                int i = Array.IndexOf(RequestKeys, kv.Key);
                if (i < 0)
                    throw new ArgumentException("viewRangeOverride 不認得的鍵「" + kv.Key + "」（可用：" + string.Join("、", RequestKeys) + "）");
                var t = kv.Value;
                if (t.Type == JTokenType.Null) continue;     // null＝不改（與省略相同）
                if (t.Type != JTokenType.Integer && t.Type != JTokenType.Float)
                    throw new ArgumentException("viewRangeOverride." + kv.Key + " 必須是數字（英呎），收到 " + t.Type);
                double v = t.Value<double>();
                if (double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > MaxAbsOffsetFt)
                    throw new ArgumentException("viewRangeOverride." + kv.Key + "＝" + v.ToString(CultureInfo.InvariantCulture) + " 不合理（需為有限數字，絕對值 ≤ " + MaxAbsOffsetFt + " ft）");
                req[i] = v;
            }
            if (!req.Any(x => x.HasValue))
                throw new ArgumentException("viewRangeOverride 至少要有一個鍵（" + string.Join("、", RequestKeys) + "）");
            return req;
        }

        /// <summary>
        /// 視圖目前各平面相對 GenLevel 的高度（英呎）：有絕對高度者＝AbsFt − GenLevelElevFt；unlimited 或讀不到＝null（不參與檢查）。
        /// </summary>
        public static double?[] CurrentRelative(ViewRangeRec vr)
        {
            var cur = new double?[4];
            if (vr == null) return cur;
            for (int i = 0; i < 4; i++)
            {
                var p = vr.Planes.FirstOrDefault(x => x.Name == PlaneNames[i]);
                if (p != null && p.HasAbs) cur[i] = p.AbsFt - vr.GenLevelElevFt;
            }
            return cur;
        }

        /// <summary>
        /// 檢查「要求值蓋過現值」後的有效高度是否合法：依 top、cut、bottom、viewDepth 的順序，有值的平面高度必須不增（相等可以，例如 Bottom＝View Depth）。
        /// 回傳 null＝合法；否則回傳人話錯誤訊息（此時一律不要動文件）。eff 是有效高度（null＝unlimited 或讀不到，不參與比較）。
        /// </summary>
        public static string Validate(double?[] req, double?[] cur, out double?[] eff)
        {
            eff = new double?[4];
            for (int i = 0; i < 4; i++) eff[i] = req[i].HasValue ? req[i] : (cur != null ? cur[i] : null);
            for (int i = 0; i < 4; i++)
            {
                if (!eff[i].HasValue) continue;
                for (int j = i + 1; j < 4; j++)
                {
                    if (!eff[j].HasValue) continue;
                    if (eff[j].Value > eff[i].Value + Tol)
                        return "View Range 不合法：" + PlaneNames[j] + "（" + F(eff[j].Value) + " ft" + Src(req, j) + "）高於 " + PlaneNames[i] + "（" + F(eff[i].Value) + " ft" + Src(req, i)
                            + "）；必須 top ≥ cut ≥ bottom ≥ viewDepth（相對 GenLevel 的高度，相等可以）。未改文件。";
                    break;      // 只需比對相鄰的有值平面（不增是遞移的）
                }
            }
            return null;
        }

        private static string Src(double?[] req, int i) { return req[i].HasValue ? "，要求值" : "，現值"; }
        private static string F(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

        /// <summary>兩份 View Range 是否相同（GenLevel、四個平面的模式／參照樓層／偏移）；用來核對 RollBack 後是否還原。</summary>
        public static bool Same(ViewRangeRec a, ViewRangeRec b, out string diff)
        {
            diff = null;
            if (a == null || b == null) { if (a == b) return true; diff = a == null ? "原值讀不到" : "讀回值讀不到"; return false; }
            if (a.GenLevelId != b.GenLevelId) { diff = "GenLevel 不同（" + a.GenLevelId + " vs " + b.GenLevelId + "）"; return false; }
            for (int i = 0; i < 4; i++)
            {
                var pa = a.Planes.FirstOrDefault(x => x.Name == PlaneNames[i]);
                var pb = b.Planes.FirstOrDefault(x => x.Name == PlaneNames[i]);
                if (pa == null || pb == null) { if (pa == pb) continue; diff = PlaneNames[i] + " 一邊讀不到"; return false; }
                if (pa.Mode != pb.Mode) { diff = PlaneNames[i] + " 模式不同（" + pa.Mode + " vs " + pb.Mode + "）"; return false; }
                if (pa.LevelId != pb.LevelId) { diff = PlaneNames[i] + " 參照樓層不同（" + pa.LevelId + " vs " + pb.LevelId + "）"; return false; }
                if (Math.Abs(pa.OffsetFt - pb.OffsetFt) > Tol) { diff = PlaneNames[i] + " 偏移不同（" + F(pa.OffsetFt) + " vs " + F(pb.OffsetFt) + " ft）"; return false; }
            }
            return true;
        }

        /// <summary>改完讀回的 View Range 是否等於要求值：每個有要求的平面必須是「參照 GenLevel、偏移＝要求值」。回傳不符的描述（空＝全符合）。</summary>
        public static List<string> Mismatches(ViewRangeRec after, double?[] req)
        {
            var bad = new List<string>();
            if (after == null) { bad.Add("讀回 View Range 失敗"); return bad; }
            for (int i = 0; i < 4; i++)
            {
                if (!req[i].HasValue) continue;
                var p = after.Planes.FirstOrDefault(x => x.Name == PlaneNames[i]);
                if (p == null) { bad.Add(PlaneNames[i] + " 讀不到"); continue; }
                if (p.Mode != "level" || p.LevelId != after.GenLevelId)
                    bad.Add(PlaneNames[i] + " 參照不是 GenLevel（模式 " + p.Mode + "，樓層 " + p.LevelId + "）");
                else if (Math.Abs(p.OffsetFt - req[i].Value) > Tol)
                    bad.Add(PlaneNames[i] + " 偏移 " + F(p.OffsetFt) + " ft ≠ 要求 " + F(req[i].Value) + " ft");
            }
            return bad;
        }
    }
}
