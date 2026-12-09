# 0.7.17 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：停車層 P0＝**1350555**、L3＝**1350675**（`C:/Temp/drawing2d/p0`、`l3` 是舊的 export_view_2d 輸出，只供離線預期）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.17` 才往下。規格 `docs/schema.md` §36。
> 離線（單元測試 158 項、`check_cut_patterns.py --selftest`、`run_cut_patterns.ps1 -DryRun`）已過，只證明純函式與判斷邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**。
> **實測（2026-12-09 09:58，主線部署 8974、PID 3244、`ping` 回 0.7.17）已由 0.7.18 建置者照抄 `scratchpad/v0717.log` 與 `C:/Temp/drawing2d/cp0717/` 的輸出填入下表**（B、D、G 項另讀 `cp0717/v*_cut.json` 原檔；沒有新呼叫外掛）。E 項的判斷改為「按圖樣分組」（見該列）。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.17`。

## 1. `export_cut_patterns`＋`check_cut_patterns.py`（P0、L3；約每視圖 15 秒）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675" -OutDir C:/Temp/drawing2d/cp0717 -Port 8974
```
腳本每個視圖依序：`export_view_2d`（`v<id>_2d.json`）→ `export_cut_patterns`（`v<id>_cut.json`）→ `check_cut_patterns.py --check`（`check_v<id>.txt`）→ `--estimate`（`estimate_v<id>.txt`）。

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 指令成功 | 兩個視圖 `Success＝true`；`stats.cutElements`＝export_view_2d 輸出中有 `cls＝cut` 線的元件數（P0 離線舊檔為 41、L3 為 283；實機數字以當下為準）；`stats.notFound＝0` | ✅ P0（1350555）cutElements 41、patterns 3、notFound 0；L3（1350675）cutElements 283、patterns 6、notFound 0（連結元件 P0 3、L3 2） |
| B. 逐層資料 | Foundation 24" 牆（P0，例 id 679356）`parts[0].source＝compoundStructure`、層材料 `Concrete, Cast-in-Place gray`（材料 id 18939）、`resolved.fg.patternId＝21874`、`source＝materialCut`；`patterns["21874"]` 為 Drafting、13 組 grids、`spacingModelFt` 50° 組 ≈1.887、37.5° 組 ≈0.822 | ✅ 679356：`parts[0].source＝compoundStructure`、1 層 Structure 609.6 mm、`Concrete, Cast-in-Place gray`（18939）、`resolved.fg＝{21874, #000000, materialCut}`；`patterns["21874"]` Drafting、非實心、13 組 grids；`spacingModelFt` 1.887（50°）、0.821（37.5°） |
| C. 覆寫欄位 | 有被元件／類別／過濾器覆寫切面圖樣的元件 `hasOverride＝true` 且 `resolved.source` 為覆寫來源；沒有者 `overrides` 為 `{}`。**記下 `stats.withOverride`**（0 也要記，代表此兩視圖沒有切面圖樣覆寫） | ✅ `stats.withOverride＝0`（P0、L3 都是）＝兩視圖沒有切面圖樣覆寫（有 patternId 的覆寫）；679356 `overrides＝{}`、`hasOverride＝false`。**0.7.17 讀不到「只設不可見／只改色」的覆寫（SlotOf 要求 patternId）——這個 0 不能證明沒有這兩類覆寫，0.7.18 修，見 `verify_0.7.18.md`** |
| D. 複合牆多層 | 找一道多層複合牆（L3 外牆 Exterior - 12 5/8" Rainscreen…）：`layers` 各層 `materialName／widthMm／resolved` 皆有值；記下各層 `resolved.fg`（哪些層有圖樣、哪些沒有） | ✅ 697710（Exterior - 12 5/8" Rainscreen）6 層皆有 `materialName／widthMm／resolved`：Finish1 Metal Panels 50"x60" - White 44.45 mm 無圖樣；Insulation Air 41.28 mm 無；Insulation Rigid insulation 50.8 mm＝25（Crosshatch）；Substrate Gypsum Sheathing 15.88 mm＝21875（Sand）；Structure Metal Stud Layer 152.4 mm 無；Finish2 Gypsum Wall Board 15.88 mm＝21875（Sand）。L3 其他多層元件（Alley、14 5/8"、Solar Wall）候選圖樣同為 Crosshatch＋Sand |
| E. 重建命中率 | **按圖樣分組判斷（0.7.18 改）**：Concrete 組 ≥ 95% 為通過；其他圖樣（Sand、Wood - Finish、Crosshatch…）只列觀察，不是圖樣線的短線會拉低整體。離線預期（用 export_view_2d 內的材料切面合成，非 export_cut_patterns）：P0 99.52%（5420／5446）、L3 整體 87.20%（其中 Concrete 組 709／725＝97.79%）。**實機若與預期差很多**：先看 `--estimate` 的相位 R 與間距比，再用 `--shift du,dv` 試位移 | ✅ **與離線完全一致**。P0：5420／5446＝**99.52%**（方向不符 24、垂直超差 2、空白段 0）通過。L3：763／875＝**87.20%**（整體門檻 95% 未通過；方向不符 94、垂直超差 18）；按圖樣：**Concrete 97.8%（709／725）通過**、Sand 柱 83.1%、Wood Finish 26.5%、Crosshatch（Solar Wall）13.9%（這四個百分比是 `--estimate` 的「方向配得上 FillGrid」比例，主線 log 抄錄；`--check` 逐線命中率另見 `verify_0.7.18.md` §3：Concrete 709／725、Sand 41／65＝63.08%、Wood 13／49＝26.53%、Crosshatch 0／36）。Sand 的 0° 格間距比 8.07（R 0.471，25 條線）異常，其餘 Sand 格 1.001 |
| F. 間距／角度對照 | `estimate_v*.txt` 的實測間距／預期 `spacingModelFt` 比值 0.99～1.01（離線 P0：1.000～1.004）；dash 長 p95＝`segmentsModelFt[0]`；相位 R≈1.000（Drafting 圖樣所有元件共用同一原點） | ✅ P0 Concrete 13 組：間距比 1.000～1.004、R 皆 1.000、相位偏差 ≤ 0.001 ft、dash p95＝預期（0.240、0.192、0.204、0.360、0.306、0.288、0.106）。L3 Concrete：間距比 1.000～1.006（351.184° 組 1.027，只有 17 條線）、R 1.000、dash 同預期。Sand 0° 格 8.074（R 0.471）異常，其餘 Sand 格 1.001；Wood Finish 45° 格 1.001 但 dash p95 0.384 對預期 0（連續線）；Crosshatch 樣本太少（1、4 條）無法估間距 |
| G. 視圖原點（資訊） | 記下兩視圖的 `view.frame.origin`。若原點不是 (0,0)，E 項命中率仍高＝Drafting 圖樣原點跟視圖 uv 原點；若掉到很低而 `--shift` 補上 frame.origin 的 xy 後回升＝跟模型座標 | ⚠ **兩視圖 `view.frame.origin` xy 都是 (0,0)**（P0＝[0, 0, −15.25]、L3＝[0, 0, 18.5]），所以分不出「跟視圖」或「跟模型座標」——本項**未能判定**，需要 xy 原點不是 (0,0) 的視圖 |
| H. 耗時 | 與 export_view_2d 同級（內部多跑一次 CustomExporter）；`elapsedMs` 記下 | ✅ P0 `elapsedMs` 647（log 印 0.6 s）、L3 928（0.9 s） |

若 `warnings` 出現「讀取失敗」逐條貼回；`check_cut_patterns.py` 結束碼 1＝命中率不足（不是外掛錯誤）。

## 2. 0.7.16 審查小修（只在遇到樣板鎖 View Range 的平面才會走到；有就驗）

`ViewExporter.cs` 的 `TransactionStatus` 檢查與「第一次套用丟例外也脫離樣板重套」是 Revit API 層，單元測試蓋不到。實機驗證做法：找一個**有視圖樣板且樣板控制 View Range** 的平面，跑 `run_view_range.ps1 -ViewId <該視圖> -Port 8974`，預期 `view.viewRangeOverride.templateDetached＝true`、`viewRangeRestored＝true`、`base_after` 等於 `base`（E 項）。**沒有這種視圖就在此欄寫「未驗證」**，不要當作已驗。

| 項目 | 預期 | 實測 |
|---|---|---|
| 樣板鎖 View Range 的平面 | `templateDetached＝true`、全部通過 | **未驗證**（本輪沒有找這種視圖） |

## 3. 回報內容

§1 各項「實測」欄、`check_v*.txt`／`estimate_v*.txt` 全文、`v*_cut.json` 的 `stats`、`patterns` 與一個複合牆元件的 `parts`、G 項的原點判斷；更新 `docs/schema.md` §36.3 的未驗證項與 `CHANGELOG.md`。
