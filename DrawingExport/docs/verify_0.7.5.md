# 0.7.5 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §25。第 2～4 節（門符號、探針、單元測試）照 `verify_0.7.3.md`，版本檢查改 0.7.5，單元測試仍 90 項。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.5`。

## 1. 剖面覆寫（重跑 sec074 矩陣）

```
pwsh -NoProfile -File DrawingExport\tools\run_section_override.ps1 -ViewId 677684 -OutDir C:/Temp/drawing2d/sec075
```

### 驗收

1. 五案 `originOk／dirOk／farOk` 全 True（與 0.7.4 相同）；`id` 與 `plain` 的 polylines 差 ≤ 2%（0.7.4：+0.7%）。
2. **`Data.rolledBack` 與輸出 JSON `view.rolledBack`、`view.sectionOverride.rolledBack` 全為 `true`**；`Success=true`。
3. `overrideLog` 的 `section.vgTemplate`：回報 `src／dst／sameTemplate／controlsModel／controlsAnnotation／controlsFilters`。
4. `overrideLog` 的 `section.vgCheck`：**`categories` 應 > 0**（0.7.4 為 0）。回報 `notHideable／unreadable／hiddenDiff／overrideDiff／templateLocked`。
   - `unreadable` 接近全部＝`GetCategoryHidden` 在這種視圖也讀不到，把整行貼回。
   - `templateLocked > 0` 且 `sameTemplate=true`＝差異由樣板決定，未寫入（預期）。
5. `section.vgFilters src=N dstBefore=… dstAfter=N`：`dstAfter` 應等於 `src`（0.7.4 的 filterMissing=16 就是補這個）。
6. `view.tempViewSelfSkipped`：若 > 0，代表暫存剖面線已被排除；`id` 案 `elements[]` 中不應再有 `cat=="Views"` 且 type 為 `Building Section` 的暫存視圖自身元素。`= 0`／欄位不存在也要回報（代表 Revit 沒有以暫存視圖 id 回呼該元素）。

## 2. RollBack 失敗路徑（不主動測）

`rolledBack=false` 的情況（RollBack 失敗或元件數變了）不容易人為觸發；若實機出現，指令會 `Success=false`，請貼回 `warnings`，並關閉文件不存檔。

## 3. 其他

門符號、探針、單元測試：見 `verify_0.7.3.md` 第 2～4 節。

- 0.7.5 實測（主線 03:01）：sec075 五案全對、rolledBack=true、vgCheck categories=779（templateLocked 48）；但 tempViewSelfSkipped 欄位不存在、id 仍 5275／47271——暫存剖面自身元素過濾未生效（低）。
