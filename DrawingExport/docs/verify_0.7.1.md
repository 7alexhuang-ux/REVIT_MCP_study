# 0.7.1 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（Revit 的對話框子代理按不到）：照 kunyufixr `docs/plans/drawing2d_queue.md`「部署外掛步驟」。Revit 重開後專案要開著 Snowdon、view 1350581（A101 L1）。指令一律在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**（反斜線要寫成 `\\`，很容易漏）。本文件取代 `verify_0.7.md` 的第 2 節（探針）；第 0、1 節仍可用，版本改查 `0.7.1`。

## 0. 版本

```
curl.exe -s --data-binary "@C:\Temp\drawing2d\sym\body_ping.json" http://127.0.0.1:8973
```
`Data.version` 必須是 `0.7.1`（`run_probe.ps1` 內也會檢查，不是就丟錯停手）。

## 1. 探針（最優先；0.7.0 在這一步失敗）

```
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350581 -OutPath C:/Temp/drawing2d/probe_l1.json
```
（腳本把 JSON 參數寫成 `C:\Temp\drawing2d\body_probe.json` 再用 `curl.exe --data-binary` 送出，路徑已正斜線；`-DryRun` 只印指令。選項：`-ProbeKind auto|directshape|wall`、`-MaxSeconds`（預設 300）、`-MaxProbes`、`-BatchPerSite`、`-CoarseOnly`。）

預期：**不會再跳出錯誤對話框**；整個過程在 `maxSeconds` 內結束（DirectShape 每批約數秒；A101 L1 預估 1–3 分鐘，**預估值，未實測**）。若 Revit 仍卡住不動超過 6 分鐘，把 Revit 的對話框截圖貼回（`failures` 的機制只能攔「交易失敗處理」，攔不到別種對話框）。

### 1.1 驗收（腳本結尾會印這些，也看 `probe_l1.json`）

1. `modelElementCount.unchanged` 必須 `true`、`rolledBack` 必須 `true`。不是就停手、在 Revit 內 Ctrl+Z 檢查並回報。
2. `probeKind`：`placedByKind` 顯示實際用了哪種探針元件（預期 `{"directshape": N}`；若出現 `wall` 代表 DirectShape 放不出來或整批都不顯示，`log` 會寫原因）。`wallType` 只有用到牆才有意義。
3. `failures.byMessage`：**這裡就是「Can't make Wall」的真正說法**（若這次走牆探針或 DirectShape 也有失敗）；`probesLostToFailures` 應為 0。把整個 `failures` 貼回。
4. `controlMatch` 為 `true`（對照組 cut ≈ −1.916667 ft、`lowestShown` ≈ −5.916667 ft）。`false` 時看 `sites[0].probes`（對照組逐高度狀態）：若全部 `none`，Generic Models 在此視圖被隱藏或探針沒被匯出（`log` 會寫「已臨時打開」）；若全是 `shown`（分不出切／投），`LineClassifier` 對 Generic Models 沒有切／投線寬差，回報後改用 `-ProbeKind wall` 再跑一次對照。
5. `timedOut`／`probeLimitReached` 應為 `false`、`unmeasuredProbes` 為 0；不是的話結果是部分量測（`warnings` 有寫）。
6. `regions` 有 1350591／1350595／1606960／1607076 四筆；`differsFromControl=true` 的區域才是真的改了剖切面或下緣；`confidence=high` 才算解析到 1/32 英呎。**新欄位 `aboveCutShown`**：`true` 表示剖切面以上的探針有顯示，`highestShownTopFt` 即視圖頂（Top）的上界（A101 L1 預期約 1.583 ft）；`false` 表示剖切面以上不顯示、量不到 Top。
7. `apiTrial`：各種 API 取法的結果（0.5 資料已知 `get_Parameter(PLAN_REGION_VIEW_RANGE)` 為 null）。

### 1.2 對照：只用牆（需要時）

```
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350581 -OutPath C:/Temp/drawing2d/probe_l1_wall.json -ProbeKind wall
```
會看到 0.7.0 的失敗是否重現；這次失敗不會卡對話框，`failures.byMessage` 會寫出原因。兩種探針的 `regions` 結果應一致。

### 1.3 整合進匯出

```
curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@C:\Temp\drawing2d\body_export_probe.json"
```
`body_export_probe.json` 內容（路徑用正斜線；請用編輯器存成 UTF-8 無 BOM）：
```
{"CommandName":"export_view_2d","Parameters":{"viewId":1350581,"outPath":"C:/Temp/drawing2d/a101_l1_v7.json","probePlanRegions":true,"probeKind":"auto"},"RequestId":"p2"}
```
`a101_l1_v7.json` 的 `planRegions[].viewRangeProbed` 應與 `probe_l1.json` 的 `regions` 一致。

## 2. 符號

### 2.1 1a（預設）與植栽過濾

```
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/sym071 -Name l1 -TolMm 10 -ArcTolMm 25
```
對照 `sym07` 的表（門 recall 46.6%／extra 0.4%；衛浴 82.7/1.4；全部 63.0/7.3）。0.7.1 預期變化：**植栽 extra 96 ft → 約 0**（6 棵原點高於剖切面的樹被略過，`stats.skippedByReasonAndCategory.aboveCutModelLines.Planting` 應為 6；原本 13 棵植栽只剩 7 棵貼符號）；其他類別的數字不變。若要關掉過濾驗證：請求加 `"dropAboveCutCategories":[]`（需要改 `body_symbols.json` 手動送）。

### 2.2 1b（實體輪廓）——門的實體為何 0 輪廓

```
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/sym071s -Name l1 -SolidFootprints
```
看 `l1_direct.json`：
1. `stats.solidFootprints／solidsRejected／solidsFaceNull／solidFallbackFootprints`。
2. 門（`category=="Doors"`）實例的 `solidDiag[]`：每個實體一行 `vol= faces= edges= direct= accepted= err=`。`accepted=false`＝被拒（`err=` 寫原因）；`vol=0` 但 `accepted=true`＝0.7.0 因體積檢查丟掉、0.7.1 收下了。
3. 門的 `solidFallback`＞0＝ExtrusionAnalyzer 沒結果、改用平面面備案出了輪廓。
4. 比對表 Doors recall 是否 > 46.6%（目標 ≥ 90%），extra 是否仍 ≤ 10%。
5. 再跑逐線診斷：
```
python DrawingExport\tools\diag_symbols.py --revit C:\Temp\drawing2d\sym071s\l1_revit.json --direct C:\Temp\drawing2d\sym071s\l1_direct.json --outdir C:\Temp\drawing2d\sym071s\diag --only-v0 --plots 3
```
門的 `miss` 應大幅下降（0.7.0：253 ft／53%）；殘留的缺線＝Revit 的切面輪廓與投影輪廓的差異（見 schema.md §20.3 的限制）。

## 3. 回報時請附

`probe_l1.json` 的 `failures`、`probeKind`、`controlMatch`、`regions`；`sym071s\l1_direct.json` 門的 `solidDiag`（前 3 個門）與 `stats.solid*`；兩份 `l1_cmp.json`。
