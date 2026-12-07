using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMCP.Core.ViewSync
{
    /// <summary>挑參考視圖用的精簡描述（不依賴 Revit API，方便單元測試）。</summary>
    public sealed class ViewSyncRefCandidate
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public bool IsPerspective { get; set; }
        /// <summary>IM 臨時對位視圖等外掛自己建的視圖，不當參考。</summary>
        public bool IsMarked { get; set; }
    }

    /// <summary>
    /// 新建 3D 視圖時「沿用哪個視圖的顯示設定」（避免拿到 3D Coordination 這類沒有預設樣板的類型）與預設隱藏的類別。
    /// </summary>
    public static class ViewSyncReferencePolicy
    {
        /// <summary>
        /// 順序：作用中的 3D 視圖 → 名稱為 {3D} 的非透視視圖 → 其他非透視視圖（依名稱排序）→ null（退回現行邏輯）。
        /// candidates 只放非樣板的 3D 視圖；IsMarked 的視圖一律略過。
        /// </summary>
        public static ViewSyncRefCandidate Pick3DReference(IEnumerable<ViewSyncRefCandidate> candidates, long? activeViewId)
        {
            var list = (candidates ?? Enumerable.Empty<ViewSyncRefCandidate>()).Where(c => c != null && !c.IsMarked).ToList();
            if (activeViewId.HasValue)
            {
                var active = list.FirstOrDefault(c => c.Id == activeViewId.Value);
                if (active != null) return active;
            }

            var named = list.Where(c => !c.IsPerspective && string.Equals((c.Name ?? "").Trim(), "{3D}", StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Id).FirstOrDefault();
            if (named != null) return named;

            return list.Where(c => !c.IsPerspective).OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Id).FirstOrDefault();
        }

        /// <summary>不論參考視圖如何，新 3D 視圖一律隱藏的類別（BuiltInCategory 名稱）。</summary>
        public static readonly string[] Always3DHiddenCategories =
        {
            "OST_VolumeOfInterest", // 範圍框
            "OST_Levels",           // 樓層線
            "OST_Grids",            // 軸線
            "OST_CLines",           // 參考平面線／中心線
        };

        /// <summary>從參考視圖複製隱藏狀態時一定檢查的類別（另外會加上所有註解類）。</summary>
        public static readonly string[] CopiedHiddenCategories =
        {
            "OST_VolumeOfInterest", "OST_Levels", "OST_Grids", "OST_Lines",
            "OST_CLines", "OST_SectionBox", "OST_Cameras",
        };

        /// <summary>要複製隱藏狀態的類別名稱＝固定清單 ∪ 呼叫端傳入的註解類（去重、保序）。</summary>
        public static IList<string> CategoriesToCopy(IEnumerable<string> annotationCategoryNames)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in CopiedHiddenCategories.Concat(annotationCategoryNames ?? Enumerable.Empty<string>()))
                if (!string.IsNullOrEmpty(n) && seen.Add(n)) result.Add(n);
            return result;
        }
    }
}
