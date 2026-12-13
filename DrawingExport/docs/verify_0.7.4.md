# 0.7.4 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（Revit 對話框子代理按不到）：照 kunyufixr `docs/plans/drawing2d_queue.md`「部署外掛步驟」。Revit 重開後專案要開著 Snowdon。指令一律在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §24。本文件取代 `verify_0.7.3.md` 的第 1 節（剖面覆寫）；第 2～4 節（門符號、探針、單元測試）照舊，版本檢查改 0.7.4，單元測試改 90 項。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.4`。

## 1. 剖面覆寫（0.7.4 的主要變更：CreateSection 輸入轉 180°）

```
pwsh -NoProfile -File DrawingExport\tools\run_section_override.ps1 -ViewId 677684 -OutDir C:/Temp/drawing2d/sec074
```
（腳本先匯出不覆寫的 `plain`，再依序跑 `id`／`shiftP`／`shiftM`／`flip`／`far`，最後印表；第 66–67 行的 PowerShell 逗號優先順序已修。）

### 驗收（`Data.sectionOverride`，與 0.7.3 的對照見 schema §24.1）

| 案 | 0.7.3 實機 | 0.7.4 預期 |
|---|---|---|
| `id` | originOk／dirOk 全 False、shiftFt −49.93、dirDot −1 | **originOk、dirOk、farOk 全 True、shiftFt ≈ 0、dirDot = 1**；`applied.viewDir`＝(0,−1,0)、`applied.right`＝(1,0,0)；元件數與 polylines 與 `plain` 差 ≤ 2% |
| `shiftP`／`shiftM` | shiftFt −39.93／−59.93、dirDot −1 | **shiftFt ≈ +10.0／−10.0**、dirOk、originOk；`sectionBox.origin`（讀回，近面左下角）與 plain 不同；元件數與 plain 不同 |
| `flip` | dirDot −1（＝與期望反向，即與來源同向） | **dirDot = 1（對期望）、`viewDirOut`＝(0,+1,0)＝−來源、`applied.right`＝(−1,0,0)**；元件數與 plain 不同 |
| `far` | shiftFt −15 | **farDepthFt ≈ 15、shiftFt ≈ 0**、farOk |

注意 `applied.origin` 是 Revit 讀回的「近面左下角」，不是請求的原點（schema §24.1 第 3 點）；比位置看 `shiftAlongSourceViewDirFt`。

`overrideLog` 應有：`section.plan … | createInput basisZ(look)=[0,1,0] z=[0,49.9336]`（id 案；注意 basisZ(look) 與 viewDir 相反）、`section.CreateSection 成功`、`section.vgCheck categories=… hiddenDiff=… overrideDiff=… filterMissing=… filterDiff=… repaired=… failed=…`。`notes` 若出現「CreateSection 以 180° 轉換輸入建出的剖面方向不符，改用未轉換輸入…」＝自我檢查觸發了後備路徑，把整份 `notes` 與 `overrideLog` 貼回（代表 0.7.4 的方向約定在這個環境不成立）。

### 屬性複製判讀

1. 先看 `id` 與 `plain` 的 elements／polylines 是否差 ≤ 2%。
2. 若不符：貼回 `vgCheck` 那行與 `notes`。`hiddenDiff／overrideDiff／filterMissing／filterDiff` 非 0＝ApplyViewTemplateParameters 沒帶過去、已由 0.7.4 補（`repaired`）；全 0 但線數仍差＝缺口在別處（連結模型顯示、視圖專屬剖面線、Underlay…）。
3. 逐類別差異：`plain.json` 與 `id.json` 的 `stats.linesByCategory`／`linesByClass` 對照（0.7.3 的 id 差異見 schema §24.3，多半是方向造成）。

## 2. 植栽樹冠資訊（`canopy`，次要）

```
{"CommandName":"export_view_2d","Parameters":{"viewId":<含植栽的平面或立面視圖>,"outPath":"C:/Temp/drawing2d/canopy074/view.json"},"RequestId":"canopy"}
```
開 `view.json`，`elements[]` 中 `cat=="Planting"` 者應有 `canopy`（`bbox3d`、`bboxSizeFt`、`family`、`type`、`params`）。要回報：①`params` 是否為空（Snowdon 的 RPC 植栽有沒有樹冠／直徑參數、名稱是什麼）；②抽 3～5 棵，`bboxSizeFt` 與 Revit 圖面樹冠圓直徑比對（RPC 外框是否貼近樹冠）；③`export_family_symbols` 的 `instances[]` 中 `category=="Planting"` 者（含 `skipped=aboveCutModelLines`）也應有 `canopy`。

## 3. 其他

門符號、探針收尾保護、單元測試：照 `verify_0.7.3.md` 第 2～4 節，版本檢查與期望改 0.7.4（單元測試 `dotnet test DrawingExport.Tests\DrawingExport.Tests.csproj` 90 項全過）。
