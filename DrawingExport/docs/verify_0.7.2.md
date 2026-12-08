# 0.7.2 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**（Revit 對話框子代理按不到）：照 kunyufixr `docs/plans/drawing2d_queue.md`「部署外掛步驟」。Revit 重開後專案要開著 Snowdon、view 1350581（A101 L1）。指令一律在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**（反斜線要寫成 `\\`，很容易漏）。規格見 `schema.md` §22。本文件取代 `verify_0.7.1.md`。

## 0. 版本

```
curl.exe -s --data-binary "@C:\Temp\drawing2d\sym\body_ping.json" http://127.0.0.1:8973
```
`Data.version` 必須是 `0.7.2`（`run_probe.ps1` 內也會檢查）。

## 1. 探針（先跑，符號的 Plan Region 範圍要用它的輸出）

```
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350581 -OutPath C:/Temp/drawing2d/probe_l1_v072.json
```
（DirectShape 探針 0.7.1 實測 544 支、約 58 秒、模型不變、已回滾。）

### 1.1 驗收

1. `modelElementCount.unchanged=true`、`rolledBack=true`、`failures.probesLostToFailures=0`。
2. **`controlMatch=true`**（0.7.1 因判讀問題為 false）。`control.cutFt` 應含 −1.9167（約 [−1.948, −1.917]）、`control.cutFromShown=true`、`control.bottomFt` 應含 −5.9167。
3. `regions` 四筆各有 `cutFt`、`bottomFt`、`bestGuess`，預期（來自 0.7.1 離線重算，schema §22.4）：

| 區域 | cutFt | bottomFt | bestGuess（剖切／下緣） |
|---|---|---|---|
| 1350591 | [3.9896, 4.0208] | [−0.0104, 0.0208] | 4.0／0.0 |
| 1350595、1606960 | [0.5208, 0.5521] | [−3.4792, −3.4167] | 0.5417／−3.4583 |
| 1607076 | [5.5208, 5.5521] | [−2.4792, −2.4167] | 5.5417／−2.4583 |

   與 `C:\Temp\drawing2d\probe_l1_summary.json` 的 bestGuess 應一致（差 ≤ 0.02 ft 可接受）。
4. `failures`：這次 DirectShape 預期沒有失敗訊息；看 `preprocessorCalls`、`eventCalls`、`setupErrors`（見 1.2）。

### 1.2 牆探針的失敗訊息（0.7.1 這裡是空的）

```
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350581 -OutPath C:/Temp/drawing2d/probe_l1_wall_v072.json -ProbeKind wall
```
0.7.1：320 支牆探針 176 支失敗，`byMessage` 空。這次應看到：

- `failures.byMessage` 有文字（「Can't make Wall」的真正說法）→ 把整個 `failures` 貼回；
- `failures.setupErrors` 若有字，就是 0.7.1 失敗處理沒生效的原因（`SetFailureHandlingOptions` 例外）；
- `preprocessorCalls`／`eventCalls`：**兩者都是 0 但 `probesLostToFailures` > 0** ＝ 失敗不是經 Revit 的失敗處理系統產生的，看 `warnings` 與每個失敗探針的 `error`（`sites[].probes[].error`）。
- 注意：這支只用來取得失敗訊息，不必再用它的區域結果。

## 2. 符號

`probe_l1_v072.json` 的 `regions` 是 `-ProbeJson` 的輸入（沒有 0.7.2 輸出時，可暫用 `C:/Temp/drawing2d/probe_l1_summary.json`，內有 bestGuess）。

### 2.1 預設（門＋衛浴的實體輪廓，帶區域範圍）

```
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/sym072 -Name l1 -ProbeJson C:/Temp/drawing2d/probe_l1_v072.json
```
輸出會印 `planRegionRanges from …`（4 筆）。**這一步必須帶 `-ProbeJson`**：沒有區域範圍時，區域內的門（z＝−3.46、−2.46、0.00 的那些）的片仍被主視圖範圍篩掉。

預期（**全部未實測**）：

| 類別 | 0.7.1 預設 | 0.7.1 全類別實體 | 0.7.2 預期 |
|---|---|---|---|
| 門 | 46.6／0.4 | 71.5／0.3 | **≥ 90／≤ 5**（離線上限約 91.6，沒有餘裕；schema §22.3） |
| 衛浴 | 82.7／1.4 | 87.4／1.5 | ≈ 87／≈ 1.5（同 0.7.1 全類別，門與衛浴的實體輪廓沒動） |
| 植栽 | extra 0 | — | extra 0（不受影響） |
| 全部 | 62.3／3.2 | 18.7／15.7 | **≥ 62.3／≤ 5**（其他類別不加實體輪廓，回到預設版數字，加上門與衛浴的增量） |

驗收：`l1_cmp.json` 的 Doors、Plumbing Fixtures 與「全部」三列；`l1_direct.json` 的 `stats.solidFootprints／solidsRejected`、`stats.regionRangesApplied`（每區域應有套用實例數：1350591、1350595、1606960、1607076 的實例數 > 0）。

### 2.2 門的逐實體診斷

`l1_direct.json` 的 Doors 實例 `solidDiag[]`，每個實體多一行（schema §22.3）：

```
z=-1.917(sheet) cut=-1.917 bot=-5.917 via=planar loops=1
z=0.542(sheet) cut=0.542 bot=-3.458 region=1350595 via=planar loops=2
```
- `skip=aboveCut`／`skip=belowBottom`：仍被篩掉——把 z／cut／bot 貼回，看是容差不夠還是 `planRegionRanges` 沒套到（沒有 `region=`）。
- `via=none loops=0`：薄片不是水平平面面（法向不是 ±Z），貼回該行與同實例的 `solidDiag`。
- 門的 `solidFootprints` 應 ≥ 每個門 1 片；`solidsSkippedByZ` 應 ≈ 0。

再跑逐線診斷：
```
python DrawingExport\tools\diag_symbols.py --revit C:\Temp\drawing2d\sym072\l1_revit.json --direct C:\Temp\drawing2d\sym072\l1_direct.json --outdir C:\Temp\drawing2d\sym072\diag --only-v0 --plots 3
```
門的 `miss` 預期從 115.7 ft（0.7.1）大幅下降；殘留應是 1506352（z＝−2.46、4 個實體）的 22／23 點外框與弧線細分差。

### 2.3 對照（需要時）

- 基準（關閉實體輪廓，應與 `sym071` 相同）：`-NoSolidFootprints`，輸出到 `sym072b`。
- 0.7.1 全類別行為（全部類別）：`-SolidFootprints`，輸出到 `sym072a`；與 2.1 比，「全部」的差異就是分類別的效果。
- 其他類別組合：`-SolidFootprintCategories OST_Doors,OST_PlumbingFixtures,OST_SpecialityEquipment`（類別名要對；不確定時用 `l1_direct.json` 的 `instances[].category` 對照 `BuiltInCategory`）。

## 3. 回報時請附

`probe_l1_v072.json` 的 `controlMatch`、`control.cutFt／bottomFt`、`regions`；`probe_l1_wall_v072.json` 的 `failures`；`sym072\l1_cmp.json` 的門／衛浴／全部三列與 `l1_direct.json` 的 `stats.regionRangesApplied`、前 3 個門的 `solidDiag`。
