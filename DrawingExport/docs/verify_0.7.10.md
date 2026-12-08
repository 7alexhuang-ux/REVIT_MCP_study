# 0.7.10 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（本版 commit 不含部署）。Snowdon 驗證實例用 **port 8974**（`REVIT_DRAWING_EXPORT_PORT=8974`；8973 是另一個 Revit 實例，不得送指令）。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；JSON 參數裡的路徑用正斜線。規格見 `schema.md` §30。單元測試 99 項（照 `verify_0.7.3.md` 第 4 節）。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.10`。

## 1. 一次跑完

```
pwsh -NoProfile -File DrawingExport\tools\run_annot.ps1 -Port 8974 -ViewId 1350581 -OutDir C:/Temp/drawing2d/annot0710
```

最後自動跑 `python DrawingExport/tools/check_annot.py tags.json dims.json export_plan.json`。**A、B、C 三項都要通過**。

### 驗收

1. **版本**：`tags.json`／`dims.json` 的 `source.exporter` ＝ `RevitDrawingExport 0.7.10`。
2. **A 標籤數**（修正 Room Tag 漏收，§30.1）：`tags.json` 的 `stats.byCategory` 要有 `Room Tags: 14`、`stats.tags`＝89；`warnings` 不再有 `RoomTag／AreaTag／SpaceTag` 的 `ArgumentException`；`check_annot.py` A：標籤兩邊 89＝89、只在匯出圖面 0。若 Room Tag 仍少，貼回 `warnings` 全文（`OfClass(SpatialElementTag)` 與 `OfCategory` 哪條失敗）。
3. **B 標籤位置與文字**：新增的 14 個 Room Tag 納入後仍要 `tagHead` 落在匯出框內、`text` 一致（89／89）。未命中請貼 id、類別、`tagHead`、匯出外框。
4. **C 尺寸 curve**（§30.2）：`dims.json` 每條尺寸的 `curve.pointsKind`＝`spanExtent`、有 2 個 `points`；`stats.curveSpanExtent`＝15、`curveNoPoints`＝0；`check_annot.py` C：curve 15／15 ≤ 0.5 ft。未通過請貼 `curve`（`origin／direction／points`）與該尺寸 `segments[].origin`、最遠距離。
5. **C 尺寸顯示字串**（§30.3）：`2249020` 的 `valueStringDisplay` 是否＝圖面 `44' - 4 3/8"`；`check_annot.py` C：數值字串 15／15。
   - 若仍是 `44' - 4 13/32"`：貼回該尺寸的 `valueStringDisplay`、`valueString`，以及 `dimensionTypes[0].unitsFormat`（`useDefault`、`override`、`projectDefault` 的 `unitTypeId／accuracy`）。
   - 若 `valueStringDisplay` 是 `null`：貼回 `warnings`（`Document.GetUnits` 失敗？）。
6. **其他尺寸沒退步**：其餘 14 條的 `valueStringDisplay` 與先前 `valueString` 相同或與圖面一致（`check_annot.py` 以 `valueStringDisplay` 比對，有差異會列出）。
7. **唯讀**：Revit 畫面與 Undo 清單沒有新增項目。

## 2. 回歸

- `run_grids.ps1 -Port 8974`：結果與 0.7.8 相同（`stats.grids`＝16、`bubbleEnd0＋bubbleEnd1`＝21、A、B 通過、`polylines` 15111）。
- 其他驗證（門符號、探針、單元測試）照 `verify_0.7.3.md` 第 2～4 節，版本檢查改 0.7.10。

## 3. 其他視圖（0.7.8 審查待補，沿用 verify_0.7.9 步驟 3）

換一張視圖（A101 L2 或另一張有軸線、標籤、尺寸的平面）重跑 `run_grids.ps1`＋`run_annot.ps1`，看 `viewPathKind`、標籤（尤其房間標籤、面積標籤）、尺寸 `pointsKind`。

## 失敗時

貼回：`resp_tags.json`／`resp_dims.json` 的 `Error` 與 `data.warnings`、`check_annot.py` 未命中清單。

## 主線實測（2026-12-09 05:31，Snowdon 實例 port 8974）
- 部署：關 Snowdon 實例、備份 backup/20261209_052520、直接覆蓋成功（雜湊一致）、重開並按 Always Load、Rhino 8；ping 0.7.10。
- run_annot.ps1 -Port 8974（C:/Temp/drawing2d/annot0710）：tags 89（Door 33、Planting 4、Room 14、Wall 38）、dims 15（curveSpanExtent 15、curveNoPoints 0）；export_plan polylines 15111、errors 0。
- A 通過（標籤 89／89、尺寸 15／15）；B 通過（tagHead 89／89、文字 89／89）；C 通過（curve 15／15、valueStringDisplay 15／15，2249020 已等於圖面）。結論：全部通過。
