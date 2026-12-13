# 0.7.9 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（本版 commit 不含部署）。**Snowdon 驗證實例用 port 8974**（環境變數 `REVIT_DRAWING_EXPORT_PORT=8974` 啟動；8973 是另一個 Revit 實例，不得送指令）。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §28、§29。單元測試 99 項（照 `verify_0.7.3.md` 第 4 節）。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.9`。

## 1. 一次跑完（export_tags＋export_dimensions＋export_view_2d＋核對）

```
pwsh -NoProfile -File DrawingExport\tools\run_annot.ps1 -Port 8974 -ViewId 1350581 -OutDir C:/Temp/drawing2d/annot079
```

最後自動跑 `python DrawingExport/tools/check_annot.py tags.json dims.json export_plan.json`。

### 驗收

1. **腳本不報錯**：畫面印出 `tags stats`、`dims stats`、`export_plan: polylines=… errors=0`；`warnings` 若有，貼回。
2. **版本**：`tags.json`／`dims.json` 的 `source.exporter` ＝ `RevitDrawingExport 0.7.9`。
3. **標籤數**：`tags.json` 的 `stats.tags` ＝ export_view_2d 的 `*Tags` 元件數（A101 L1 預期 Wall 38＋Door 33＋Room 14＋Planting 4＝89；`check_annot.py` A 項）；`byCategory` 四個類別各自一致。
4. **尺寸數**：`dims.json` 的 `stats.dimensions` ＝ export_view_2d 的 `OST_Dimensions` 元件數（A101 L1 預期 15）。
5. **標籤位置與文字**（`check_annot.py` B 項）：`tagHead` 落在同元件匯出線／文字外框內（外擴 0.5 ft）；`text` 與匯出文字一致。**未通過不代表錯**（`tagHead` 不一定在框內）：貼回「未命中」清單（id、類別、`tagHead`、匯出外框）。
6. **尺寸位置與數值**（`check_annot.py` C 項）：`curve` 兩端點到匯出線的最短距離 ≤ 0.5 ft；`valueString`（含各段）出現在匯出文字。
7. **被標元件與引線抽查**（人工，抽 3 個標籤）：①各一個 Wall／Door／Room 標籤的 `targets[0].uniqueId` 與該元件在 `export_view_2d.elements[].uid` 或 `query_elements` 結果一致；②`hasLeader＝true` 的標籤，`leaderEndCondition`＝`Free` 者 `targets[].leaderEnd` 有值、`Attached` 者為 `null`；Room 標籤 `leaderEnd`／`leaderElbow` 有值。
8. **多段尺寸與參照索引抽查**（人工，抽 2 個尺寸）：①找一個 `isMultiSegment＝true`、`references.length == segments.length + 1` 者，第 i 段的 `fromRefIndex／toRefIndex`＝i／i+1，且兩參照在模型裡的距離（`references[].globalPoint` 或 `faceOrigin`/`start` 沿尺寸方向）≈ 該段 `valueM`；②單段尺寸 `segments` 為空、`valueM` 有值，`numberOfSegments` 記下是 0 還是 1（schema §29.4 待回填）。
9. **樣式欄位**：`dimensionTypes[].style` 的 `textSize`（A101 L1 預期約 3/32" ＝ 0.0078125 ft）、`tickMark`（有 `name`）、`witnessLineExtension／witnessLineGap／witnessLineControl`：列出哪些是 `null`（英文 UI 名稱找不到者，內容看 `typeParams` 對應名稱，回填 schema §29.3）。
10. **唯讀**：Revit 畫面與 Undo 清單沒有新增項目。

## 2. 回歸

- `run_grids.ps1 -Port 8974`（grids＋export_view_2d＋`check_grids.py`）：結果與 0.7.8 相同（`stats.grids`＝16、`bubbleEnd0＋bubbleEnd1`＝21、A、B 通過、`polylines` 15111）。
- 其他驗證（門符號、探針、單元測試）照 `verify_0.7.3.md` 第 2～4 節，版本檢查改 0.7.9。

## 3. 其他視圖（0.7.8 審查待補）

換一張視圖（例如 A101 L2 或另一張有軸線與標籤的平面，`get_all_views`／`list_sheets` 找 viewId）重跑 `run_grids.ps1`＋`run_annot.ps1`：
- `grids.json` 的 `viewPathKind` 是否仍全是 `ViewSpecific`、`check_grids.py` 是否通過（0.7.8 只在 A101 L1 驗證 16／16）；若有 `Model(fallback)` 或 B 項未通過，貼回該 Grid 的 `viewPath`、`viewSpecificPath`、`extentEnd0／1`。
- 標籤、尺寸同步驟 3～6。

## 失敗時

貼回：`resp_tags.json`／`resp_dims.json` 的 `Error` 與 `data.warnings`、`check_annot.py` 的未命中清單。若 `export_tags` 的 `stats.noText` 很多或 `noTarget` 很多，另貼對應標籤的 `kind`、`category`、`isOrphaned`。

## 主線實測（2026-12-09 05:16，Snowdon 實例 port 8974）
- 部署：備份 backup/20261209_051229（這次直接覆蓋成功）；ping 0.7.9。
- run_annot.ps1 -Port 8974（C:/Temp/drawing2d/annot079）：dims 15（Linear 15、multiSegment 9、references 63）；export_plan polylines 15111、errors 0。
- A 未通過：export_tags 75 個 vs export_view_2d 的 *Tags 元件 89 個，14 個只在圖面（id 1351457～1351466 等，可能是其他標籤類別或 API 沒涵蓋的標籤種類）。尺寸 15／15 對上。
- B 通過：標籤頭 75/75 落在匯出線／文字框內、文字 75/75 一致。
- C 未通過：尺寸 curve 端點到匯出線距離 0/15（最遠距離 None，疑似 check 腳本找不到同元件的線或座標單位不符）；valueString 14/15（2249020 預期 44 - 4 13/32 吋，圖面 44 - 4 3/8 吋：顯示進位設定不同）。

- **處理（0.7.10）**：A 未通過＝14 個全是 Room Tag（`OfClass(RoomTag)` 被 Revit 拒絕）；C curve 0／15＝`Dimension.Curve` 為無限長直線、0.7.9 沒輸出 points（不是核對腳本錯）；valueString 差異新增 `valueStringDisplay`。見 `schema.md` §30、`verify_0.7.10.md`。
