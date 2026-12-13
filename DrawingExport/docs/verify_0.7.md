# 0.7.0 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`，SHA256 以部署時 `deploy.ps1` 驗證為準）。**部署由主線做**（Revit 的兩個對話框子代理按不到）：照 kunyufixr `docs/plans/drawing2d_queue.md`「部署外掛步驟」。Revit 重開後專案要開著 Snowdon、view 1350581（A101 L1）。以下指令一律在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`。需要 python 的 numpy、scipy、matplotlib。

## 0. 版本

```
curl.exe -s --data-binary "@C:\Temp\drawing2d\sym\body_ping.json" http://127.0.0.1:8973
```
`Data.version` 應為 `0.7.0`。不是就是沒部署成功，後面都不用跑。

## 1. 符號（A）

### 1a. 預設（曲線＋鏡像分群）

```
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:\Temp\drawing2d\sym07 -Name l1 -TolMm 10 -ArcTolMm 25
```
看三件事：
1. `export_family_symbols` 摘要行：`flipDerivedFailed` 應為 0；`flipDisagreesWithGeometry` 應為 0（不為 0＝自己的符號以總變換貼回時最吻合的不是「不翻」，鏡像分群的前提不成立，回頭查）。
2. 比對表（directFlip 欄）：預估（用 0.6 資料＋偷看最佳翻轉）門 extra ≈ 3%（目標 ≤ 10%）、設備 ≈ 11%、衛浴 ≈ 27%（再靠「真不同符號各成一群」降）；**門 recall 預估只有約 45–50%**（見 `docs\schema.md` §20.1 #3：門框／門扇來自實體，不在曲線裡），要 ≥ 90% 只能開 1b。
3. `l1_direct.json` 的 `stats.byCategory.*.fitGe90`／`instances`（貼回自己群主符號的吻合度）、`symbols[]` 的 `variant`>0 筆數、`stats.skippedByReasonAndCategory`。

### 1b. 實體輪廓（實驗）

```
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:\Temp\drawing2d\sym07s -Name l1 -SolidFootprints
```
比對 1a 的表：只對「recall 明顯上升且 extra 沒有超過 10%」的類別採用。看 `l1_direct.json` 的 `stats.solidFootprints`、各實例 `solidErrors／solidErrorSample`。若 Doors recall 仍 < 90%，記下是哪些線缺（用下面的 diag）。

### 1c. 逐線診斷與疊圖

```
python DrawingExport\tools\diag_symbols.py --revit C:\Temp\drawing2d\sym07\l1_revit.json --direct C:\Temp\drawing2d\sym07\l1_direct.json --outdir C:\Temp\drawing2d\sym07\diag --only-v0 --plots 3
```
植栽十字（Revit 不畫、API 有）：打開 `l1_direct.json`，看 `symbols[]` 中 `category=="Planting"` 的 `lines[]` 的 `z0／z1／vis／elem` 與其他類別（例如設備、衛浴）正常畫出的線有何差別；找到規則後再在 `SymbolExporter.ReadInstance` 加過濾。

## 2. Plan Region 探針（B）

先看「不改模型」的部分（API 讀值）：
```
curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" -d "{\"CommandName\":\"probe_plan_regions\",\"Parameters\":{\"viewId\":1350581,\"outPath\":\"C:\\Temp\\drawing2d\\probe_l1.json\"},\"RequestId\":\"p1\"}"
```
（會在 Revit 內臨時放約 130 道探針牆再 RollBack，整個過程約 1–3 分鐘，Revit 忙碌期間不要操作。）驗收：
1. 回傳 `Data.modelElementCount.unchanged` 必須是 `true`、`rolledBack` 必須是 `true`。不是就停手，在 Revit 內 Ctrl+Z 檢查，並回報。
2. `Data.controlMatch` 為 `true`（對照組 cut 應≈ −1.916667 ft、`lowestShown`≈ −5.916667 ft）。`false` 表示探針法不可靠，結果只供參考，把 `probe_l1.json` 的 `sites[0].probes`（對照組逐高度狀態）貼回來分析。
3. `Data.regions` 有 1350591／1350595／1606960／1607076 四筆；`differsFromControl=true` 的區域才是真的改了剖切面或下緣；`confidence` 為 `high` 才算解析到 1/32 英呎。
4. `Data.apiTrial`：記錄各種 API 取法的結果（0.5 資料已知 `get_Parameter(PLAN_REGION_VIEW_RANGE)` 為 null）。
5. 結果存成 `C:\Temp\drawing2d\probe_l1.json`（指令已寫）。

整合進匯出：
```
curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" -d "{\"CommandName\":\"export_view_2d\",\"Parameters\":{\"viewId\":1350581,\"outPath\":\"C:\\Temp\\drawing2d\\a101_l1_v7.json\",\"probePlanRegions\":true},\"RequestId\":\"p2\"}"
```
`a101_l1_v7.json` 的 `planRegions[].viewRangeProbed` 應與 `probe_l1.json` 的 `regions` 一致。

## 3. 已知風險（先讀）

- 探針牆的線／填充歸屬靠 `ElementRec.Id`；若 `controlMatch=false` 且對照組全部「不顯示」→ 先查 Walls 類別在視圖是否可見（`log` 有寫是否臨時打開）。
- 探針在地板底下（低於地板頂面）可能被 HLR 擋住 → `lowestShown` 偏高；對照組的 `lowestMatchesViewRange` 會顯示出來。
- 若區域內找不到足夠空地，該區 `note` 會寫「空地不足」，只量到部分高度。
- 工作共用（workshared）專案的牆可能被工作集擋住建立，`warnings` 會列「探針牆建立失敗」。
