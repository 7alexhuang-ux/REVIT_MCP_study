# 0.7.12 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（本版 commit 不含部署）。Snowdon 驗證實例用 **port 8974**（`REVIT_DRAWING_EXPORT_PORT=8974`；8973 是另一個 Revit 實例，不得送指令）。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；JSON 參數裡的路徑用正斜線。規格見 `schema.md` §31（尤其 §31.7）。單元測試 105 項（照 `verify_0.7.3.md` 第 4 節）。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.12`。

## 1. 一次跑完

```
pwsh -NoProfile -File DrawingExport\tools\run_markers.ps1 -Port 8974 -ViewId 1350581 -OutDir C:/Temp/drawing2d/mark0712
```

最後自動跑 `python -I DrawingExport/tools/check_markers.py markers.json export_plan.json`。

## 2. 驗收

1. **版本與格式**：`markers.json` 的 `source.exporter`＝`RevitDrawingExport 0.7.12`、`schema`＝`drawing2d-view-markers`、`version`＝**3**；記錄裡沒有 `geometry` 欄位，有 `lines[]`、`texts[]`。
2. **A 數量**：同 0.7.11，標記元件 41／41（`stats`：`section` 14、`elevationMarker` 8、`callout` 5［0.7.11 實測值］；`viewerWithoutView`＝0、`viewLinkInferred`＝0）。
3. **B 線（本版主要修正）**：`check_markers.py` B 通過：匯出圖面有線的 41 個元件都帶 `lines[]`、頂點到匯出同元件線 ≤0.5 ft 的比例 ≥95%（預期 100%，因為與 `export_view_2d` 同一套匯出）。`stats.recordsWithLines`＝41、`recordsWithoutLines`＝0、`lineCount` 預期＝675、`textCount` 預期＝86（離線 `mark0711/export_plan.json` 這 41 個元件的線與文字數）、`export2dLines` 預期 15111（同檔 `stats.polylines`；整張視圖的 2D 匯出條數）。抽 1 條剖面（677683）：`lines[]` 38 條，含兩段本體線（沿線方向各約 64.41 ft）＋標頭符號線；`pen`／`cls` 與 `export_plan.json` 同元件線一致。
4. **D 編號文字歸屬**：`check_markers.py` D 通過（41／41 在聯集；外掛 `texts[]` 與匯出同元件文字一致 41／41）。立面標記 `labelTexts[]`：
   - 外部立面（854986／855056／2024037／2351694／2351705）：`labelTexts` 有標記圓的 `2\rA201\r`（或對應 `1`／`A202`／`A200`）；方向 Viewer 的 `texts` 為空。
   - 室內立面（1175905、2252438）：標記圓 `A404`／`A401`，四個方向 Viewer 各一位數（5／2／3／4 等）。
5. **C 參考**：`derived` 14／14 端點在匯出線上（同 0.7.11 實測）；外伸量同 0.7.11（約 4.7～4.9 ft）。
6. **立面標記／callout／唯讀**：同 `verify_0.7.11.md` 步驟 5、6、8（圓心 `center`、`lookAngleDeg` 與箭頭朝向、callout `parentIsHostView`、Revit 畫面與 Undo 清單沒有新增項目）。
7. **耗時**：`export_view_markers` 現在會整張視圖跑一次 2D 匯出；回報耗時（`elapsedMs`），預期與 `export_view_2d` 同量級（A101 L1 的 export_view_2d 實測 `elapsedMs` 約 1558 ms）。若遠超過，貼回。

## 3. 回歸

- `run_annot.ps1 -Port 8974`：tags 89、dims 15，`check_annot.py` A、B、C 全通過（同 verify_0.7.10 實測）。`tags.json` 的 `warnings` 看有無 `SpatialElementTag` 失敗訊息（0.7.12 起 `OfClass(SpatialElementTag)` 失敗會記警告；沒有警告＝該路徑可用，見 schema §28.4）。
- `run_grids.ps1 -Port 8974`：`stats.grids`＝16、`bubbleEnd0＋bubbleEnd1`＝21。
- 其他驗證（門符號、探針、單元測試）照 `verify_0.7.3.md` 第 2～4 節。

## 失敗時

貼回：`resp_markers.json` 的 `Error` 與 `data.warnings`（特別看「2D 匯出失敗」）、`check_markers.py` 輸出、`markers.json` 裡一條剖面 Viewer、一個立面標記（含 `labelTexts`）、一個 callout 的完整記錄。

## 離線自測（不需要 Revit）

```
python -I DrawingExport/tools/check_markers.py --selftest C:/Temp/drawing2d/mark0711/export_plan.json
python -I DrawingExport/tools/check_annot.py C:/Temp/drawing2d/annot0710/tags.json C:/Temp/drawing2d/annot0710/dims.json C:/Temp/drawing2d/annot0710/export_plan.json
```

第一行用 `export_plan.json` 合成含 `lines[]／texts[]` 的 markers（41 個元件、2096 個頂點），A、B、D 應全過——只證明腳本邏輯對，不證明外掛輸出正確。第二行 A、B、C 應全過。

## 主線實測（見下一節）

- 部署：
- run_markers.ps1 -Port 8974：
- A／B／D：

## 主線實測（2026-12-09 05:57，Snowdon 實例 port 8974）
- 部署：關 Snowdon、備份 backup/20261209_055325、直接覆蓋（雜湊一致）、重開按 Always Load 與 Rhino 8；ping 0.7.12。
- run_markers.ps1 -Port 8974（C:/Temp/drawing2d/mark0712）：markers 27（section 14、elevationMarker 8、callout 5），記錄 41 全帶線，線 675、文字 86。
- A 通過 41／41；B 通過（頂點 2096／2096、記錄 41／41）；C 參考 14／14；D 通過（編號 41／41、文字 41／41）。結論：全部通過。
- 注意：B 的 100% 是構造上必然（線就是取自同一套 2D 匯出依元件過濾），它驗的是歸屬與座標轉換，不是獨立推算。
- 回歸：run_annot.ps1（annot0712）A、B、C 仍全通過。
