# 0.7.11 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（本版 commit 不含部署）。Snowdon 驗證實例用 **port 8974**（`REVIT_DRAWING_EXPORT_PORT=8974`；8973 是另一個 Revit 實例，不得送指令）。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；JSON 參數裡的路徑用正斜線。規格見 `schema.md` §31。單元測試 105 項（照 `verify_0.7.3.md` 第 4 節）。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.11`。

## 1. 一次跑完

```
pwsh -NoProfile -File DrawingExport\tools\run_markers.ps1 -Port 8974 -ViewId 1350581 -OutDir C:/Temp/drawing2d/markers0711
```

最後自動跑 `python -I DrawingExport/tools/check_markers.py markers.json export_plan.json`。腳本只做「外掛輸出 vs 匯出圖面」互驗；**步驟 3 的判讀由人看**。

## 2. 驗收

1. **版本**：`markers.json` 的 `source.exporter`＝`RevitDrawingExport 0.7.11`、`schema`＝`drawing2d-view-markers`、`version`＝2。
2. **A 數量**：`check_markers.py` A：外掛標記元件 id 集合＝`export_plan.json` 裡 `bic` 為 `OST_Viewers`／`OST_Elev` 的 41 個元件（離線預期：Views 33［Building Section 13、Wall Section 4、Building Elevation 5、Interior Elevation 9、Enlarged Plan 2］＋Elevations 8）。`stats` 預期：`section` 17（Building Section 13＋Wall Section 4，若 Wall Section 的 `ViewType` 是 Detail 則歸 `detail`）、`elevationMarker` 8、`callout` 2；`viewerWithoutView`＝0、`viewLinkInferred`＝0（若 >0＝`GetDependentElements` 對不到，貼回）。
3. **最大風險：Viewer 有沒有幾何**（schema §31.5 第 1 列）：看 `stats.recordsWithGeometry`／`recordsWithoutGeometry` 與 `geometryCurves`。
   - 有幾何：`check_markers.py` B 要通過（曲線頂點到匯出同元件線 ≤0.5 ft 100%）；抽 1 條剖面線，確認 `geometry.curves[]` 有兩段本體線（中間斷開）＋兩端標頭線（圓、箭頭），`style.category` 是 `Views`、`pen` 與 `export_plan` 同元件線的 `pen` 一致。
   - 沒有幾何（`recordsWithoutGeometry` 很多）：貼回 `markers.json` 裡一條剖面 Viewer 的 `geometry`（含 `error`／`ignored`）與 `warnings`；改看 `derived` 與 `bbox`（C 項 derived 對照），再決定是否改用別的取法（例如 `View.GetReferenceSections` 或讀 `ViewSection` 的標頭族群）。
4. **剖面編號**：`detailNumber`／`sheetNumber` 對照圖面（A101 L1 剖面標頭的編號，如 `1`、`A201`）；`check_markers.py` D 比例。立面圓的編號文字畫在 `Elevations` 元件（標記圓），D 項已把各方向 Viewer 的文字併入立面標記。
5. **立面標記**：每個 `elevationMarker` 的 `center` 對照 `export_plan.json` 該元件圓的圓心（南立面標記圓心預期 (−30, −47.83) ft，網頁端 `cmp_annot` 實測值，單位英呎；`center.uv`÷0.3048 比對）；`slots[].enabled`＝true 的方向數＝該標記的立面視圖數；`lookAngleDeg` 與圖面箭頭朝向一致（南立面箭頭朝北＝約 90°，若相反＝`ViewDirection` 取反假設不成立，貼回該立面的 `viewDir` 與圖面方向）。
6. **callout**：2 個 Enlarged Plan：`view.parentIsHostView`＝true；`derived.cropPolygon` 對照 `export_plan.json` 同元件的框線外框（≤0.5 ft）；`derived.cropShape` 有就對照。
7. **剖面線長度**（網頁端最想要的）：若步驟 3 有幾何，量 Longitudinal Section（元件 677683）兩段本體線的長度與位置，預期各 64.41 ft（x −115.78～−51.37、13.05～77.46，y＝5.75）；`derived.sectionLine` 預期 u −88.74～96.84（即比實際短，兩端外伸 2.6／9.0 ft）。
8. **唯讀**：Revit 畫面與 Undo 清單沒有新增項目。

## 3. 回歸

- `run_annot.ps1 -Port 8974`（版本檢查已接受 0.7.11）：tags 89、dims 15、`check_annot.py` A、B、C 全通過（同 verify_0.7.10 實測）。
- `run_grids.ps1 -Port 8974`：`stats.grids`＝16、`bubbleEnd0＋bubbleEnd1`＝21。
- 其他驗證（門符號、探針、單元測試）照 `verify_0.7.3.md` 第 2～4 節。

## 失敗時

貼回：`resp_markers.json` 的 `Error` 與 `data.warnings`、`check_markers.py` 輸出、`markers.json` 裡一條剖面 Viewer、一個立面標記、一個 callout 的完整記錄（`jq` 或 python 抽出）。

## 離線自測（不需要 Revit）

```
python -I DrawingExport/tools/check_markers.py --selftest C:/Temp/drawing2d/annot0710/export_plan.json
```

用 `export_plan.json` 合成一份 markers（41 個元件、2096 個頂點），A、B、D 應全過——只證明腳本邏輯對，不證明外掛輸出正確。

## 主線實測（2026-12-09 05:42，Snowdon 實例 port 8974）
- 部署：關 Snowdon、備份 backup/20261209_054043、直接覆蓋（雜湊一致）、重開按 Always Load 與 Rhino 8；ping 0.7.11。
- run_markers.ps1 -Port 8974（C:/Temp/drawing2d/mark0711）。
- A 通過：標記元件 41／41（Viewers＋Elevations），雙向無遺漏。
- B 無法判定：41 個記錄全部沒有曲線——Element.get_Geometry(Options{View}) 對 Viewer／ElevationMarker 不回傳線段。export_view_2d（2D 匯出）卻有這些元件的線，表示幾何要改從 2D 匯出管線（IExportContext2D 依元件 id 過濾）取。
- C 參考：derived（CropBox 推算）14／14 端點在匯出線上；實際線兩端外伸約 4.7～4.9 ft（677683 為 5.44／11.87、2035758 為 4.78／0.50）。
- D 未通過：編號文字 27／41；立面標記的 sheetNumber（A201、A404…）不在同元件匯出文字，部分立面圓匯出文字為空。
