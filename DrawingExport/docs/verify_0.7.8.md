# 0.7.8 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（本版 commit 不含部署）。**Snowdon 驗證實例用 port 8974**（環境變數 `REVIT_DRAWING_EXPORT_PORT=8974` 啟動；8973 是另一個 Revit 實例，不得送指令）。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §27.5。其他驗證（門符號、探針、單元測試）照 `verify_0.7.3.md` 第 2～4 節，版本檢查改 0.7.8，單元測試 99 項。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.8`。

## 1. 一次跑完（export_grids＋export_view_2d 重匯＋核對）

```
pwsh -NoProfile -File DrawingExport\tools\run_grids.ps1 -Port 8974 -ViewId 1350581 -OutDir C:/Temp/drawing2d/grid078
```

腳本現在以 UTF-8 讀回應，含中文的 `export_grids` 回應可以解析；最後自動跑 `python DrawingExport/tools/check_grids.py grids.json export_plan.json`。

### 驗收

1. **腳本不再報 JSON 解析錯**：畫面印出 `grids stats`、`grids head`、`export_plan: polylines=… elements=… errors=0`。
2. **版本**：`grids.json` 的 `source.exporter` ＝ `RevitDrawingExport 0.7.8`（`check_grids.py` 因此走新檔模式，輸出沒有「舊檔模式」那一行）。
3. **viewPath ＝ 圖面線**：`viewPathKind` 全是 `ViewSpecific`；`grids[].viewPath` 與 `viewSpecificPath` 相同。抽 3 條（1 號、A、9 號）與 `export_plan.json` 同 Grid 元件的 `seg` 端點比對（英呎，÷0.3048）：預期 1 號 y −43.561→72.796、A x −123.26→85.77。
4. **軸號圓數**：`stats.bubbleEnd0＋bubbleEnd1`＝**21**（預期 6＋15）；`NE Corner`（Dimension Reference）的 `bubbleApiEnd1`＝true、`bubbleEnd1`＝false。
5. **check_grids.py 全過**：A 項 21／21（框內、圓心＝文字 ≤ 0.5 ft、半徑中位數 ≈ 2.000 ft）；B 項推算 21 個、21 個落在圖面圓心 ≤ 0.5 ft、圓數 21＝21；結論「全部通過」，結束碼 0。
6. **回歸**：`export_plan.json` 的 `stats.polylines` 與 0.7.7 相同（15111、Δ＝0）；`export_grids` 的 `stats.grids`＝16、`withViewPath`＝16。
7. **唯讀**：Revit 畫面與 Undo 清單沒有新增項目。

若 B 項仍有未命中：貼回 `check_grids.py` 輸出的「未命中」列（名稱、端、距離），並貼該 Grid 的 `viewPath`、`viewSpecificPath`、`extentEnd0／1`。

## 2. 回歸

0.7.7 的其他驗證（座標修正 A 項、`export_styles` 的 `penNumbersUsed`、`check_line_widths.py` 筆號核對）內容沒有變動，不必重做；若時間允許，抽跑 `run_styles.ps1` 確認版本檢查接受 0.7.8。

## 主線實測（2026-12-09 04:31，Snowdon 實例 port 8974）
- 部署：備份 backup/20261209_042759；另一 Revit 實例鎖住舊 dll，舊檔改名 RevitDrawingExport.dll.old_20261209_042759 後放新檔；ping 0.7.8。
- run_grids.ps1 -Port 8974（C:/Temp/drawing2d/grid078）：無解析錯誤；grids=16、withViewPath=16、bubbleEnd0=6、bubbleEnd1=15；export_plan polylines 15111、errors 0。
- check_grids：A 通過（21/21 框內、21/21 圓心＝文字、半徑 2.000 ft）；B 通過（推算 21 個、21 個 <= 0.5 ft、數量一致）。結論：全部通過。

## 0.7.7＋0.7.8 獨立審查（04:33，全新 Claude sonnet high）：可接受，0 阻擋
- 確認：export_grids 唯讀；座標修正只影響基底帶比例的實例（A101 L1 僅 Generic Annotations 13 個，長度 96），253 個鏡像／翻轉模型實例不受影響；逐線對照 0.5.0 舊匯出，非註記類別線座標 0 變動；兩個根因手算 3 條軸線成立；405a9eb 全做；提交範圍乾淨。
- 下一版待補（低）：
  - schema §27 或 AnnotationXformMath 註解補：以「基底長度≠1」判斷，視圖比例 1:1 時雙重套用不會被修；連結模型內註記未驗證。
  - CHANGELOG／schema 0.7.7 條補：Views（剖面、立面標記）與 Elevations 約 600 條線也被修正。
  - 「圖面線＝ViewSpecific」只在 A101 L1 驗證（16/16），之後換一張視圖複測。

## 待補三項的處理（0.7.9）
- schema §27.3 補「基底長度≠1 判斷、視圖比例 1:1 不會被修、連結模型內註記未驗證」：**已補**（schema.md §27.3「0.7.9 補」段）。
- CHANGELOG 與 schema 0.7.7 條補「Views（剖面、立面標記）與 Elevations 約 600 條線也被修正」：**已補**（DrawingExport/CHANGELOG.md 0.7.7 補記、schema §27.3）。
- 「圖面線＝ViewSpecific」只在 A101 L1 驗證：**列入 `verify_0.7.9.md` 步驟 4**（換一張視圖複測 `run_grids.ps1`），尚未做。
