# DrawingExport：Revit 圖說 2D 匯出外掛（RevitDrawingExport）

用 `CustomExporter`＋`IExportContext2D` 把 Revit 既有視圖匯出成帶元件 ID 的 2D JSON，當「標準答案」驗收網頁自 3D 切出的圖。路線圖：issue-manager `docs/plans/drawing2d.md`；格式見 [docs/schema.md](docs/schema.md)。

| 路徑 | 內容 |
|---|---|
| `src/` | 外掛（`Core/` 純邏輯不依賴 Revit，`Export/` 匯出內容，`Server/` 本機服務） |
| `RevitDrawingExport.addin` | Revit 載入清單 |
| `deploy.ps1` | 部署腳本（Revit 開著就拒絕、先備份、雜湊驗證；`-DryRun` 只印） |
| `tools/render2d.py` | JSON → PNG／SVG／ID map |
| `tools/compare.py` | 疊圖驗收（逐類別召回率、多畫率；JSON 對 PDF、JSON 對 JSON）；另比線寬／線型／顏色／半色調／填充（`tools/attrs.py`，清單輸出 `attr_mismatches.json`） |
| `tools/compare_symbols.py`、`tools/run_family_symbols.ps1` | 0.6.0 起 `export_family_symbols`（直接取族群平面符號與翻轉）的驗收（0.7 加弧線容差 `--arc-tol-mm`、`directPeek` 上限參考）：與 Revit 匯出圖面、`family_symbols.py` 反算並列（需 numpy、scipy）；規格見 schema.md §19 |
| `tools/diag_symbols.py`、`src/Export/PlanRegionProbe.cs`、`docs/verify_0.7.md` | 0.7.0：符號逐線診斷（多出／缺少依子類別與線樣式彙整＋疊圖）、鏡像等價分群、實體輪廓選項、Plan Region 探針法（`probe_plan_regions`）；規格 schema.md §20，部署後驗證步驟 verify_0.7.md |
| `tools/run_probe.ps1`、`docs/verify_0.7.1.md`、`CHANGELOG.md` | 0.7.1：探針不被錯誤框卡住（失敗處理＋DirectShape 探針＋分批＋時間上限）、門符號缺線診斷、植栽十字過濾；規格 schema.md §21，驗證步驟 verify_0.7.1.md（取代 verify_0.7.md 的探針節） |
| `tools/make_fixture.py` | 產生離線假資料（`tools/fixtures/`） |
| `../DrawingExport.Tests/` | 單元測試（NUnit，只連結 `src/Core`） |

建置：`dotnet build DrawingExport\RevitDrawingExport.csproj -c Release.R24`
測試：`dotnet test DrawingExport.Tests\DrawingExport.Tests.csproj`
離線驗證：`python DrawingExport\tools\make_fixture.py`，再 `compare.py`（用法見檔頭說明）。
服務 port：8973（已登錄於 Alex_Diary `ports.json`）。
