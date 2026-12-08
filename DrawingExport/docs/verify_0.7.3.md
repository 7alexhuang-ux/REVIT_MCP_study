# 0.7.3 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（Revit 對話框子代理按不到）：照 kunyufixr `docs/plans/drawing2d_queue.md`「部署外掛步驟」。Revit 重開後專案要開著 Snowdon。指令一律在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §23。本文件取代 `verify_0.7.2.md`（0.7.2 的探針與符號驗收步驟照舊可用，只是版本檢查改 0.7.3）。

## 0. 版本

```
curl.exe -s --data-binary "@C:\Temp\drawing2d\body_ping.json" http://127.0.0.1:8973
```
`Data.version` 必須是 `0.7.3`。

## 1. 剖面覆寫（0.7.3 的主要變更）

### 1.1 一鍵測試矩陣

```
pwsh -NoProfile -File DrawingExport\tools\run_section_override.ps1 -ViewId 677684 -OutDir C:/Temp/drawing2d/sec073
```
（677684＝Longitudinal Section；`-ShiftFt 10 -FarClipFt 15` 是預設。腳本先匯出不覆寫的基準 `plain`，用它的 `view.sectionBox` 算出各案參數，再依序跑 `id`／`shiftP`／`shiftM`／`flip`／`far`，最後印表。）

等價的手動指令（基準值取自 `plain.json` 的 `view.sectionBox`；已知 677684 為 origin(ft)＝[−26.422714, 5.75, 22.708333]、viewDir＝[0,−1,0]，origin(mm)＝[−8053.9, 1752.6, 6921.5]）：

```
# 位置 +10 ft（沿 viewDir；origin(mm) + 3048*viewDir ＝ [-8053.6, -1295.4, 6921.5]）
{"CommandName":"export_view_2d","Parameters":{"viewId":677684,"outPath":"C:/Temp/drawing2d/sec073/shiftP.json","section":{"originMm":[-8053.6,-1295.4,6921.5]}},"RequestId":"shiftP"}
# 位置 −10 ft
{"CommandName":"export_view_2d","Parameters":{"viewId":677684,"outPath":"C:/Temp/drawing2d/sec073/shiftM.json","section":{"originMm":[-8053.6,4800.6,6921.5]}},"RequestId":"shiftM"}
# 反向
{"CommandName":"export_view_2d","Parameters":{"viewId":677684,"outPath":"C:/Temp/drawing2d/sec073/flip.json","section":{"viewDir":[0,1,0]}},"RequestId":"flip"}
# far clip 15 ft（4572 mm）
{"CommandName":"export_view_2d","Parameters":{"viewId":677684,"outPath":"C:/Temp/drawing2d/sec073/far.json","section":{"farClipOffsetMm":4572}},"RequestId":"far"}
```
（把每行存成 json 檔，`curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@檔案" --max-time 900`。）

### 1.2 驗收

| 案 | 預期（`Data.sectionOverride`） |
|---|---|
| `plain` | 無 `sectionOverride`；`usedTempView=false`；`sectionBox` 為來源視圖。記下 `elements／polylines／segments` |
| `id`（`section:{}`，經 CreateSection 但不改任何值） | `originMatches／viewDirMatches／farClipMatches` 全 true、`shiftAlongSourceViewDirFt≈0`、`viewDirDot≈1`；**`elements`、`polylines`、`segments` 應與 `plain` 相同或極接近**（不同＝屬性複製不完整，把 `notes`、`templateApplied`、`hiddenElementsCopied` 貼回） |
| `shiftP`／`shiftM` | `originMatches=true`；`shiftAlongSourceViewDirFt` ≈ **+10.0／−10.0**（沿來源 viewDir）；`viewDirMatches=true`；**`sectionBox.origin` 與 `plain` 不同**（0.7.2 以前相同，是這次要修的問題）；`elements` 與 `plain` 不同（看的是不同的一片模型） |
| `flip` | `viewDirMatches=true`、`viewDirDot≈1`（對預期的反向）；`applied.viewDir` ＝ `−source.viewDir`；`applied.right` ＝ `−source.right`；`elements` 與 `plain` 不同 |
| `far` | `farClipMatches=true`、`farClipDepthFt≈15.0`；`applied.min[2]≈−15`；`elements` 少於或等於 `plain` |

所有案：`usedTempView=true`、`overrideLog` 有 `section.plan …` 與 `section.CreateSection 成功`；匯出後 Revit 模型沒有多出視圖（檢查專案瀏覽器的剖面清單沒有新視圖；`modelElementCount` 不在此指令回傳，用 `inspect_elements` 或看 Revit 的「撤銷」清單即可）。失敗時回應的 `Error` 原文貼回（`CreateSection` 的 `ArgumentException` 訊息會說明是 BoundingBox 哪裡不合）。

### 1.3 要回報的

`run_section_override.ps1` 最後印的表整張；`id` 案的 `sectionOverride.notes／templateApplied／hiddenElementsCopied／hiddenElementsScanned`；任何 `FAILED` 案的 `Error`；`plain.json` 與 `shiftP.json` 的 `view.sectionBox.origin`。

## 2. 門符號（薄片補回，沿用 0.7.2 的步驟）

探針輸出可沿用 0.7.2 的 `probe_l1_v072.json`（探針邏輯 0.7.3 未改）。

```
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/sym073 -Name l1 -ProbeJson C:/Temp/drawing2d/probe_l1_v072.json
python DrawingExport\tools\diag_symbols.py --revit C:/Temp/drawing2d/sym073/l1_revit.json --direct C:/Temp/drawing2d/sym073/l1_direct.json --outdir C:/Temp/drawing2d/sym073/diag --only-v0 --plots 3
```

預期（**離線估算，未實測**，schema §23.4）：

| 類別 | 0.7.2 實機 | 0.7.3 預期 |
|---|---|---|
| 門 | 76.3／0.3 | **約 93／≤ 1**（miss 113 → 約 32 ft；剩的全是 1506352 的 22／23／13 點折線，原因未確認） |
| 衛浴 | 94.4／1.4 | 不變（衛浴只有厚實體被篩，不受新規則影響） |
| 全部 | 68.9／2.9 | ≈ 71／≈ 3 |

驗收看 `l1_cmp.json` 的門列；`l1_direct.json` 的 Doors 實例 `solidDiag`：原本 `skip=aboveCut` 的薄片行應改為 `… spanCut=origin<z> via=planar loops=N`，`solidsSkippedByZ` 應 ≈ 0（衛浴的厚實體仍會有）。若門 recall 仍 < 90：貼回 `diag_symbols` 的門 `miss` 與前三個 miss 最大的門實例的 `solidDiag`（`C:\Temp\drawing2d\door_miss4.py <sym 目錄>/ 12 v` 可逐實例列出缺線形狀）。若 `extra` 上升超過 3%：規則誤收了不跨剖切面的片（例如抬高的氣窗），貼回該門的 z／cut／origin。

## 3. 探針收尾保護（回歸）

```
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350581 -OutPath C:/Temp/drawing2d/probe_l1_v073.json
```
與 0.7.2 相同的驗收（`controlMatch=true`、`modelElementCount.unchanged=true`、`rolledBack=true`、`failures.probesLostToFailures=0`），另外 `ok=true` 且無 `error`。正常情況看不到 RollBack 重試；`warnings` 若出現「RollBack 第 2 次才成功」就是重試救回的。

## 4. 單元測試

```
dotnet test DrawingExport.Tests\DrawingExport.Tests.csproj
```
65 項全過（0.7.3 新增 `ProbeMathTests` 30 項）。
