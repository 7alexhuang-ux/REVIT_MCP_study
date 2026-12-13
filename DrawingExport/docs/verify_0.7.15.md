# 0.7.15 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：A102 L2＝**1350631**。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.15` 才往下。規格 `docs/schema.md` §34。
> 離線（單元測試 132 項、`check_*.py --selftest`、`run_family_symbols.ps1 -DryRun`）已過，只證明純函式、參數處理與判斷邏輯；以下兩項都要實機。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.15`。

## 2. `footprintCategories` 未知類別名報錯＋參數寫法（約 1 分鐘）

```powershell
# 正確寫法（兩種擇一）
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0715_l2 -Name fp2 -Port 8974 -FootprintCategories "Furniture;Specialty Equipment"
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0715_l2 -Name fp2b -Port 8974 -FootprintCategories OST_Furniture,OST_SpecialityEquipment -SkipRevitExport
# 故意拼錯（外掛應回錯誤，不再靜默）
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0715_l2 -Name bad -Port 8974 -FootprintCategories "Furniture;Specialty Equipmnt" -SkipRevitExport
```
（`fp2b` 的 `-SkipRevitExport` 需要 `fp2b_revit.json`，把 `fp2_revit.json` 複製成 `fp2b_revit.json`；或兩次都不加。）

| 項目 | 預期 | 實測 |
|---|---|---|
| A. `;` 寫法 | 不再被拆壞；`stats.coverage.footprintForNoCurvesInstances` 與 0.7.14 fp2b 相同＝**19**；`compare_symbols.py` 正常跑完 | |
| B. OST 寫法 | 同 A（19 個實例）；`footprintCategories＝OST_Furniture,OST_SpecialityEquipment` | |
| C. 拼錯 | 外掛回 `Success＝false`，錯誤訊息列出 `'Specialty Equipmnt'`（腳本在 `command export_family_symbols failed:` 停下，不呼叫 compare） | |
| D. 結果品質 | `python DrawingExport/tools/check_footprint_categories.py <base_cmp.json> <fp2_cmp.json> --categories Furniture "Specialty Equipment"` 輸出「結果： 全部通過」（與 0.7.14 同） | |

## 4. 1350650 量不到的原因（約 2–5 分鐘；`probe_plan_regions`）

先看不擴大時 `reason.unmeasured` 是否出現（只量 1350650，加對照組）：

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0715_l2_a.json -Port 8974 -HideBlockers -RegionIds "1350650"
```
再擴大掃描範圍（上下各 20 ft）：

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0715_l2_b.json -Port 8974 -HideBlockers -RegionIds "1350650" -WidenScanFt 20
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 文件未改 | 兩次都 `ok＝true`、`rolledBack＝true`、`modelElementCount.unchanged＝true`、`restoredAfterRollback＝true` | |
| B. 不擴大 | `regions.1350650.cutFt` 仍 null；`reason.unmeasured` 有文字（含「64 個高度切片（6.08～22.08 ft）」）、`reason.scanFtMeasured＝[6.0833,22.0833]`、`note` 含「有放探針但所有高度切片都不顯示」；**沒有** `topBlockers`／`topBlockers_deprecated`（驗收：解析 JSON，檢查 `regions.*.reason` 的鍵不含這兩個；**不要對整個輸出檔做字面 grep**——`note`／`warnings`／說明文字可能出現這個詞而誤判） | |
| C. 擴大（判定原因①） | 若 `regions.1350650` 量到值（`cutFt`／`bottomFt` 有數字、`confidence`）→ 原因是 View Range 在預設範圍外；記下 cut／bottom 絕對高程，並檢查是否貼近新掃描邊緣（−13.9／+42.1 附近＝仍被截斷，再加大 `-WidenScanFt`）。對照 `expectedViewRangeFt` 與其他區域（cut 7.58、15.08、16.07）判斷是否合理 | |
| D. 擴大後仍不顯示 | `reason.unmeasured` 末尾寫「已擴大到 … 仍全部不顯示」→ 原因①機率低，改查「被更高的實心元件遮住」「點不在區域顯示範圍」：可用 `-ZMinFt -30 -ZMaxFt 60` 再量一次，或在 Revit 開 L2 目視區域位置（x −48.75～−40.375、y 40.218～45.718 ft）有無樓板／屋頂／天花板蓋住（**主線操作，本步驟不由外掛處理**） | |
| E. 其他區域不變 | `check_probe_hide.py probe0714_l2_before.json probe0715_l2_b.json` 的 A、E 通過；（`-RegionIds` 只量 1350650，其他區域不在輸出，C 項不適用） | |
| F. 耗時 | 擴大多 ±80 個切片×12 點，預期仍在 `maxSeconds`（300）內；若 `timedOut＝true` 或 `unmeasuredProbes＞0` 記下，改 `-WidenScanFt 10` | |

## 5. 回報內容

各步驟的「實測」欄、`check_footprint_categories.py`／`check_probe_hide.py` 輸出、`regions.1350650` 的 `reason`（含 `unmeasured`）與 `cutFt／bottomFt` 貼回，並更新 `docs/schema.md` §34 的「尚未實機驗證」與 `CHANGELOG.md`。
