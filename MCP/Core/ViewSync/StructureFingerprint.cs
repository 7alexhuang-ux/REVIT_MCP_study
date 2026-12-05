// Revit 跳轉的「結構指紋」與提醒判定（docs/REVIT_LINK.md §8、ADR D-018，imrevitlinkwarn）。
// 純函式、不依賴 Revit API（由 CommandExecutor.RevitLink.cs 把量到的值餵進來），所以能在 MCP.Tests 完整測試。
// 唯讀：這個檔案不碰模型、不開 Transaction。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RevitMCP.Core.ViewSync
{
    /// <summary>提醒規則（全部可由使用者編輯；網頁專案設定經 warnRules 送進來，沒送的鍵用外掛設定檔，再沒有就用預設）。</summary>
    public sealed class StructureWarnRules
    {
        public const string ModeStructural = "structural";
        public const string ModeEverySave = "every_save";
        public const string ModeOff = "off";

        public string WarnMode { get; set; } = ModeStructural;
        public double MoveToleranceMm { get; set; } = 100;
        public double SizeToleranceMm { get; set; } = 50;
        public double SizeTolerancePercent { get; set; } = 10;
        public bool WarnTypeChange { get; set; } = true;
        public bool WarnLevelChange { get; set; } = true;
        public bool WarnDeleted { get; set; } = true;
        public bool WarnViewChange { get; set; } = true;
        public bool WarnViewRename { get; set; } = false;

        /// <summary>要求（網頁）送來的 warnMode 是否有明確指定（沒指定時依有沒有指紋決定舊／新行為）。</summary>
        public bool WarnModeSpecified { get; private set; }

        /// <summary>依序套用：預設 → 外掛設定檔 → 請求。壞值（型別不對、越界、未知模式）略過、保留前一層的值。</summary>
        public static StructureWarnRules Resolve(JObject fileRules, JObject requestRules)
        {
            var rules = new StructureWarnRules();
            Apply(rules, fileRules, false);
            Apply(rules, requestRules, true);
            return rules;
        }

        private static void Apply(StructureWarnRules rules, JObject source, bool fromRequest)
        {
            if (source == null) return;
            var mode = source["warnMode"];
            if (mode != null && mode.Type == JTokenType.String)
            {
                var text = (string)mode;
                if (text == ModeStructural || text == ModeEverySave || text == ModeOff)
                {
                    rules.WarnMode = text;
                    if (fromRequest) rules.WarnModeSpecified = true;
                }
            }
            rules.MoveToleranceMm = Number(source, "moveToleranceMm", 0, 100000, rules.MoveToleranceMm);
            rules.SizeToleranceMm = Number(source, "sizeToleranceMm", 0, 100000, rules.SizeToleranceMm);
            rules.SizeTolerancePercent = Number(source, "sizeTolerancePercent", 0, 1000, rules.SizeTolerancePercent);
            rules.WarnTypeChange = Flag(source, "warnTypeChange", rules.WarnTypeChange);
            rules.WarnLevelChange = Flag(source, "warnLevelChange", rules.WarnLevelChange);
            rules.WarnDeleted = Flag(source, "warnDeleted", rules.WarnDeleted);
            rules.WarnViewChange = Flag(source, "warnViewChange", rules.WarnViewChange);
            rules.WarnViewRename = Flag(source, "warnViewRename", rules.WarnViewRename);
        }

        private static double Number(JObject source, string key, double min, double max, double fallback)
        {
            var token = source[key];
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)) return fallback;
            var value = (double)token;
            return double.IsNaN(value) || value < min || value > max ? fallback : value;
        }

        private static bool Flag(JObject source, string key, bool fallback)
        {
            var token = source[key];
            return token != null && token.Type == JTokenType.Boolean ? (bool)token : fallback;
        }
    }

    public sealed class StructureChange
    {
        public string Target { get; set; }   // "element"｜"view"
        public string UniqueId { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }

        public JObject ToJson()
        {
            return new JObject { ["target"] = Target, ["uniqueId"] = UniqueId, ["kind"] = Kind, ["text"] = Text };
        }
    }

    /// <summary>提醒判定結果（open_link 用）。</summary>
    public sealed class WarnDecision
    {
        /// <summary>要不要提醒；null＝無法判斷（網頁不顯示提醒）。</summary>
        public bool? Differs { get; set; }
        /// <summary>這次有沒有真的比對結構。</summary>
        public bool Compared { get; set; }
        public List<StructureChange> Changes { get; set; } = new List<StructureChange>();
    }

    public static class StructureFingerprint
    {
        public const int Version = 1;
        public const int MaxJsonChars = 2048;
        public const int MaxChanges = 20;
        private const double FeetToMm = 304.8;

        public static double FeetToMillimeters(double feet) { return Math.Round(feet * FeetToMm); }

        // ---------------------------------------------------------------- 建指紋

        /// <summary>元件指紋。center／size 是公釐 [x,y,z]；沒有就傳 null（欄位省略）。</summary>
        public static JObject BuildElement(string category, string typeName, string levelName, double[] centerMm, double[] sizeMm)
        {
            var fp = new JObject { ["v"] = Version };
            if (!string.IsNullOrWhiteSpace(category)) fp["category"] = category;
            if (!string.IsNullOrWhiteSpace(typeName)) fp["typeName"] = typeName;
            if (!string.IsNullOrWhiteSpace(levelName)) fp["levelName"] = levelName;
            if (Valid3(centerMm)) fp["center"] = Triple(centerMm);
            if (Valid3(sizeMm)) fp["size"] = Triple(sizeMm);
            return Trim(fp);
        }

        /// <summary>視圖指紋。cropCenter／cropSize 沒啟用裁剪框就傳 null。</summary>
        public static JObject BuildView(string name, string type, string levelName, double[] cropCenterMm, double[] cropSizeMm)
        {
            var fp = new JObject { ["v"] = Version };
            if (!string.IsNullOrWhiteSpace(name)) fp["name"] = name;
            if (!string.IsNullOrWhiteSpace(type)) fp["type"] = type;
            if (!string.IsNullOrWhiteSpace(levelName)) fp["levelName"] = levelName;
            if (Valid3(cropCenterMm)) fp["cropCenter"] = Triple(cropCenterMm);
            if (Valid3(cropSizeMm)) fp["cropSize"] = Triple(cropSizeMm);
            return Trim(fp);
        }

        private static bool Valid3(double[] values)
        {
            return values != null && values.Length == 3 && values.All(v => !double.IsNaN(v) && !double.IsInfinity(v));
        }

        private static JArray Triple(double[] values)
        {
            return new JArray(values.Select(v => new JValue((long)Math.Round(v))));
        }

        /// <summary>字串欄位截長（名稱可能很長），整份指紋超過上限時丟掉最不重要的欄位直到收斂。</summary>
        private static JObject Trim(JObject fp)
        {
            foreach (var key in new[] { "category", "typeName", "levelName", "name", "type" })
            {
                var token = fp[key];
                if (token != null && token.Type == JTokenType.String && ((string)token).Length > 120) fp[key] = ((string)token).Substring(0, 120);
            }
            return fp;
        }

        /// <summary>網頁送來的指紋是否可用：是物件、序列化後 ≤ 2048 字元。不可用就當沒有。</summary>
        public static JObject Accept(JToken token)
        {
            var obj = token as JObject;
            if (obj == null) return null;
            return obj.ToString(Newtonsoft.Json.Formatting.None).Length <= MaxJsonChars ? obj : null;
        }

        // ---------------------------------------------------------------- 比對

        /// <summary>元件比對。current 為 null＝元件已找不到（刪除）。</summary>
        public static List<StructureChange> CompareElement(string uniqueId, JObject stored, JObject current, StructureWarnRules rules)
        {
            var changes = new List<StructureChange>();
            if (stored == null) return changes;
            if (current == null)
            {
                if (rules.WarnDeleted) changes.Add(Make("element", uniqueId, "deleted", Label(stored) + "已經被刪除了。"));
                return changes;
            }
            var label = Label(stored);

            var oldCat = Str(stored, "category");
            var newCat = Str(current, "category");
            var oldType = Str(stored, "typeName");
            var newType = Str(current, "typeName");
            if (rules.WarnTypeChange)
            {
                if (oldCat != null && newCat != null && oldCat != newCat)
                    changes.Add(Make("element", uniqueId, "type_changed", $"{label}的類別從「{oldCat}」換成「{newCat}」。"));
                else if (oldType != null && newType != null && oldType != newType)
                    changes.Add(Make("element", uniqueId, "type_changed", $"{label}的類型從「{oldType}」換成「{newType}」。"));
            }

            var oldLevel = Str(stored, "levelName");
            var newLevel = Str(current, "levelName");
            if (rules.WarnLevelChange && oldLevel != newLevel && (oldLevel != null || newLevel != null))
                changes.Add(Make("element", uniqueId, "level_changed", $"{label}的樓層從「{oldLevel ?? "（無）"}」換成「{newLevel ?? "（無）"}」。"));

            var oldCenter = Vec3(stored, "center");
            var newCenter = Vec3(current, "center");
            if (oldCenter != null && newCenter != null)
            {
                var d = new[] { newCenter[0] - oldCenter[0], newCenter[1] - oldCenter[1], newCenter[2] - oldCenter[2] };
                var dist = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
                if (dist > rules.MoveToleranceMm)
                    changes.Add(Make("element", uniqueId, "moved", $"{label}位置移動了約 {FormatDistance(dist)}{DescribeDirection(d)}。"));
            }

            var oldSize = Vec3(stored, "size");
            var newSize = Vec3(current, "size");
            if (oldSize != null && newSize != null)
            {
                var parts = new List<string>();
                var axes = new[] { "東西向", "南北向", "高度" };
                for (var i = 0; i < 3; i++)
                {
                    var diff = Math.Abs(newSize[i] - oldSize[i]);
                    var limit = Math.Max(rules.SizeToleranceMm, Math.Abs(oldSize[i]) * rules.SizeTolerancePercent / 100.0);
                    if (diff > limit) parts.Add($"{axes[i]} {FormatDistance(oldSize[i])}→{FormatDistance(newSize[i])}");
                }
                if (parts.Count > 0)
                    changes.Add(Make("element", uniqueId, "resized", $"{label}大小改變（{string.Join("、", parts)}）。"));
            }
            return changes;
        }

        /// <summary>視圖比對。current 為 null＝視圖已找不到。</summary>
        public static List<StructureChange> CompareView(string viewUniqueId, JObject stored, JObject current, StructureWarnRules rules)
        {
            var changes = new List<StructureChange>();
            if (stored == null) return changes;
            var name = Str(stored, "name");
            var label = name != null ? $"視圖「{name}」" : "這張視圖";
            if (current == null)
            {
                if (rules.WarnDeleted) changes.Add(Make("view", viewUniqueId, "view_deleted", label + "已經被刪除了。"));
                return changes;
            }
            if (rules.WarnViewRename)
            {
                var newName = Str(current, "name");
                if (name != null && newName != null && name != newName)
                    changes.Add(Make("view", viewUniqueId, "view_renamed", $"{label}改名為「{newName}」。"));
            }
            if (!rules.WarnViewChange) return changes;

            var oldType = Str(stored, "type");
            var newType = Str(current, "type");
            if (oldType != null && newType != null && oldType != newType)
                changes.Add(Make("view", viewUniqueId, "view_type_changed", $"{label}的種類從「{oldType}」換成「{newType}」。"));

            var oldLevel = Str(stored, "levelName");
            var newLevel = Str(current, "levelName");
            if (oldLevel != newLevel && (oldLevel != null || newLevel != null))
                changes.Add(Make("view", viewUniqueId, "view_level_changed", $"{label}的樓層從「{oldLevel ?? "（無）"}」換成「{newLevel ?? "（無）"}」。"));

            var oldCenter = Vec3(stored, "cropCenter");
            var newCenter = Vec3(current, "cropCenter");
            var oldSize = Vec3(stored, "cropSize");
            var newSize = Vec3(current, "cropSize");
            if ((oldCenter == null) != (newCenter == null) && (oldSize != null || newSize != null || oldCenter != null || newCenter != null))
            {
                changes.Add(Make("view", viewUniqueId, "view_cropped", oldCenter == null ? $"{label}新開了裁剪範圍。" : $"{label}的裁剪範圍被關掉了。"));
            }
            else if (oldCenter != null && newCenter != null)
            {
                var moved = Math.Sqrt(Math.Pow(newCenter[0] - oldCenter[0], 2) + Math.Pow(newCenter[1] - oldCenter[1], 2) + Math.Pow(newCenter[2] - oldCenter[2], 2));
                var resized = false;
                if (oldSize != null && newSize != null)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        var limit = Math.Max(rules.SizeToleranceMm, Math.Abs(oldSize[i]) * rules.SizeTolerancePercent / 100.0);
                        if (Math.Abs(newSize[i] - oldSize[i]) > limit) resized = true;
                    }
                }
                if (moved > rules.MoveToleranceMm || resized)
                {
                    var detail = new List<string>();
                    if (moved > rules.MoveToleranceMm) detail.Add("位置移動約 " + FormatDistance(moved));
                    if (resized) detail.Add("大小改變");
                    changes.Add(Make("view", viewUniqueId, "view_cropped", $"{label}的裁剪範圍改變了（{string.Join("、", detail)}）。"));
                }
            }
            return changes;
        }

        // ---------------------------------------------------------------- 判定

        /// <summary>
        /// 依有效模式決定要不要提醒。
        /// 有效模式：請求有明確指定 warnMode 就用它；沒指定時，有送任何指紋就當 structural，沒送指紋就維持舊行為（every_save，舊網頁不受影響）。
        /// revisionChanged：存檔版次與連結不同（null＝無法比對）。
        /// </summary>
        public static WarnDecision Decide(StructureWarnRules rules, bool anyFingerprintSent, bool? revisionChanged, List<StructureChange> changes)
        {
            var mode = rules.WarnModeSpecified ? rules.WarnMode : (anyFingerprintSent ? StructureWarnRules.ModeStructural : StructureWarnRules.ModeEverySave);
            var decision = new WarnDecision();
            switch (mode)
            {
                case StructureWarnRules.ModeOff:
                    return decision;
                case StructureWarnRules.ModeEverySave:
                    decision.Differs = revisionChanged;
                    return decision;
                default:
                    if (!anyFingerprintSent) return decision; // 舊連結：沒有基準，無法判斷
                    decision.Compared = true;
                    decision.Changes = (changes ?? new List<StructureChange>()).Take(MaxChanges).ToList();
                    decision.Differs = (changes ?? new List<StructureChange>()).Count > 0;
                    return decision;
            }
        }

        // ---------------------------------------------------------------- 白話文字

        /// <summary>距離白話：&lt;10 mm「不到 1 公分」、&lt;1000 mm 用公分（四捨五入）、其餘用公尺（兩位小數）。</summary>
        public static string FormatDistance(double mm)
        {
            mm = Math.Abs(mm);
            if (mm < 10) return "不到 1 公分";
            if (mm < 1000) return Math.Round(mm / 10.0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " 公分";
            return (mm / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " 公尺";
        }

        /// <summary>方向白話（專案座標：X＋東、Y＋北、Z＋上）；只列超過 10 mm 的軸。沒有任何軸超過就不加說明。</summary>
        public static string DescribeDirection(double[] d)
        {
            var parts = new List<string>();
            if (Math.Abs(d[0]) >= 10) parts.Add((d[0] > 0 ? "往東約 " : "往西約 ") + FormatDistance(d[0]));
            if (Math.Abs(d[1]) >= 10) parts.Add((d[1] > 0 ? "往北約 " : "往南約 ") + FormatDistance(d[1]));
            if (Math.Abs(d[2]) >= 10) parts.Add((d[2] > 0 ? "往上約 " : "往下約 ") + FormatDistance(d[2]));
            return parts.Count == 0 ? "" : "（" + string.Join("、", parts) + "，依專案座標）";
        }

        private static string Label(JObject fp)
        {
            var category = Str(fp, "category");
            var type = Str(fp, "typeName");
            if (category != null && type != null) return $"{category}「{type}」";
            if (category != null) return category;
            if (type != null) return $"元件「{type}」";
            return "這個元件";
        }

        private static StructureChange Make(string target, string uniqueId, string kind, string text)
        {
            return new StructureChange { Target = target, UniqueId = uniqueId, Kind = kind, Text = text };
        }

        private static string Str(JObject o, string key)
        {
            var token = o[key];
            if (token == null || token.Type != JTokenType.String) return null;
            var s = (string)token;
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        private static double[] Vec3(JObject o, string key)
        {
            var arr = o[key] as JArray;
            if (arr == null || arr.Count != 3) return null;
            var result = new double[3];
            for (var i = 0; i < 3; i++)
            {
                var t = arr[i];
                if (t.Type != JTokenType.Integer && t.Type != JTokenType.Float) return null;
                result[i] = (double)t;
            }
            return result;
        }
    }
}
