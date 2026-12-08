# 0.7.7 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（本版 commit 不含部署）。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §27（0.7.6 審查待修見 §7、§26）。門符號、探針、單元測試照 `verify_0.7.3.md` 第 2～4 節，版本檢查改 0.7.7，單元測試 99 項（本版沒有新增測試專案內的測試）。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.7`。

## 1. 一次跑完（export_grids＋export_view_2d 重匯＋核對）

```
pwsh -NoProfile -File DrawingExport\tools\run_grids.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/grid077
```

它依序送出（body 存在 OutDir，可單獨重送；`curl.exe -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@body_xxx.json"`）：

| 名稱 | 指令 | Parameters |
|---|---|---|
| grids | `export_grids` | `{"viewId":1350581,"outPath":"C:/Temp/drawing2d/grid077/grids.json"}`（A101 L1 平面） |
| export_plan | `export_view_2d` | `{"viewId":1350581,"outPath":"C:/Temp/drawing2d/grid077/export_plan.json"}` |

最後腳本自動跑 `python DrawingExport/tools/check_grids.py grids.json export_plan.json`。

### 驗收

1. **版本**：`ping` 為 0.7.7。
2. **export_grids 軸線數**：`stats.grids`＝**16**（A101 L1 view 1350581；cmp_annot 記 16 個 Grid 元件，其中 1 個是 Dimension Reference，名稱為 B.1 一類的額外軸）。回報 `stats` 全文、`head`、`notes`、`warnings`、檔案大小、`elapsedMs`。
3. **軸線端點**：`withViewPath` 應等於 `grids`；`viewPathKind` 的分布（`ViewSpecific`／`Model`／`Mixed`）；斜向軸線（9 號）的 `viewPath` 兩端點與 Revit 畫面相符。抽 3 條與 Revit UI 對照（端點座標用「測量」工具或 Grid 屬性）。
4. **軸號圓顯示**：`bubbleEnd0／bubbleEnd1` 的計數（A101 L1 的 21 個圓＝垂直 8 ＋ 水平 6×2 ＋ 斜向 1，所以 `bubbleEnd0＋bubbleEnd1` 應為 **21**）；`leaderEnd0／1`（有引線的軸線）；`extentEnd0／1` 與 `is2dEnd0／1`（2D／3D 範圍）、`multiSegment`（有的話）。
5. **head**：`head.radiusPaperMm`（預期 6.35＝`1/4" Bubble`）與 `radiusSource`（`symbolParam:…` 或 `nameParse:…`）；`head.text.fontHeightFt`（可能為 null，`notes` 會說明）；`headTypes[].head.symbolParams`（貼回族群類型的 Double 參數，看有沒有直徑／字高類參數）。`typeParams` 貼回 `Center Segment`／`End Segment Pattern／Weight／Color`／`Symbol`／`Plan View Symbols End 1／2` 的值。
6. **座標修正（check_grids.py 的 A 項）**：`export_plan.json` 的 `view.annotationSymbolCoordFix`＝1、`stats.annotationSymbolPoints`＞0；Grid Head 圓（`bic=OST_Grids`、`src=poly`、13 點）**共 21 個、全落在 `view.cropUv` 內**、圓心與同元件軸號文字位置距離 ≤ 0.5 ft、半徑中位數約 2.0 ft。
7. **export_grids 與圖面吻合（check_grids.py 的 B 項）**：由 `viewPathUv`＋`bubbleEnd0／1`＋`head.radiusPaperMm` 算出的圓心數應等於圖面圓數 21，且全部落在圖面某個圓心 ≤ 0.5 ft 內——同時驗證「`viewPath` 起點＝`DatumEnds.End0`」的假設。若有不吻合，貼回 `check_grids.py` 輸出的「未命中」列（名稱、端、距離）；若全部是同一端錯位，代表 End0／End1 與端點順序相反（改程式的依據）。
8. **其他註記類別**（人工抽查，`export_plan.json`）：`cat` 為 Door Tags／Room Tags／Generic Annotations／Wall Tags／Planting Tags 的 `lines[]`，座標範圍應落在 `view.cropUv` 內（0.7.6 之前這些全在框外）；回報各類別「在框內的線數／總線數」。
9. **回歸**：`export_plan.json` 的 `stats.polylines`／`segments` 與 0.7.6 的 `export_plan.json`（`C:/Temp/drawing2d/sty076/export_plan.json`，polylines 15111）相比，**只有註記符號的線座標變動、線數不變**（Δ polylines＝0）；門符號 recall 仍 ≈ 98.4%（`verify_0.7.3.md` 第 2 節）。
10. **唯讀**：Revit 畫面與 Undo 清單沒有新增項目（`export_grids` 不開交易）。

## 2. 0.7.6 審查待修的核對

1. `export_styles`（`run_styles.ps1`）：`lineWeightTable.penNumbersUsed` 不含 −1／0；`materials[]` 中沒有只剩 `color`、沒有 `patternId` 的 `surfaceFg／surfaceBg／cutFg／cutBg`（取樣檢查 3 個材料）。
2. `check_line_widths.py export_plan.json probe.json`：末尾多「筆號核對」段，A101 L1 預期（0.7.6 資料離線已算過）：可反查 15111 線、`pen` 缺或 <1 共 2562、`pen` 與反查筆號不一致 2162（例：`pen=2` 但 wmm 對應筆號 1，1173 線）。結論行應為「匯出線寬是 Revit 給該筆號在該比例的線寬表值（紙面毫米另待 PDF／UI 對照）」。

## 3. 其他

- RollBack 失敗路徑、門符號、探針、單元測試：同 `verify_0.7.5.md`／`verify_0.7.3.md`。
- 若 `export_grids` 的某個 Grid 出現 `warnings`（`GetCurvesInView`／延伸狀態讀取失敗），把整段 `warnings` 貼回；該 Grid 仍會輸出（沒有視圖內範圍）。
- 座標修正若實機沒有全部修好：貼回 `stats.annotationSymbolPoints`、`check_grids.py` 的 A 項輸出、以及仍在框外的圓的元素 `id` 與座標，據此判斷是否有「變換不帶比例」的註記符號（修法的判別條件是「實例變換的基底向量長度≠1」，見 `schema.md` §27.3 限制）。

## 主線實測（2026-12-09 04:23，Snowdon 實例改用 port 8974）
- 部署：備份 `%APPDATA%\RevitDrawingExport\backup\20261209_041242`；ping 0.7.7、doc Snowdon Towers Sample Architectural。
- 注意：另一個 Revit（snowdon_walk.rvt）啟動時就掛著未按的 Unsigned Add-In 提示框，主線誤按 Always Load，該實例因此載入 0.7.7 並佔用 8973。該實例不得送指令；Snowdon 實例以環境變數 REVIT_DRAWING_EXPORT_PORT=8974 啟動（ports.json 已登錄）。之後驗收一律用 -Port 8974。
- run_grids.ps1：export_grids 回應含中文，pwsh ConvertFrom-Json 解析失敗（回應編碼未以 UTF-8 讀取），grids.json 已寫出；export_view_2d 改用 curl 直呼。
- export_view_2d：elements 1429、polylines 15111、errors 0、annotationSymbolCoordFix=1、annotationSymbolPoints=3438。
- check_grids A（座標修正）通過：軸號圓 21/21 在裁切框內、21/21 圓心與軸號文字距離 <= 0.5 ft、半徑中位數 2.000 ft。
- check_grids B（export_grids）未通過：grids=16、withViewPath=16；由 viewPathUv＋bubbleEnd 推算的軸號圓心 22 個，0 個落在圖面圓心 0.5 ft 內，全部最近距離 8.0 ft（9 號斜軸 8.07）；圖面圓 21 vs 推算 22。
