# 0.7.17 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：停車層 P0＝**1350555**、L3＝**1350675**（`C:/Temp/drawing2d/p0`、`l3` 是舊的 export_view_2d 輸出，只供離線預期）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.17` 才往下。規格 `docs/schema.md` §36。
> 離線（單元測試 158 項、`check_cut_patterns.py --selftest`、`run_cut_patterns.ps1 -DryRun`）已過，只證明純函式與判斷邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄全部留空待主線填。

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
| A. 指令成功 | 兩個視圖 `Success＝true`；`stats.cutElements`＝export_view_2d 輸出中有 `cls＝cut` 線的元件數（P0 離線舊檔為 41、L3 為 283；實機數字以當下為準）；`stats.notFound＝0` | |
| B. 逐層資料 | Foundation 24" 牆（P0，例 id 679356）`parts[0].source＝compoundStructure`、層材料 `Concrete, Cast-in-Place gray`（材料 id 18939）、`resolved.fg.patternId＝21874`、`source＝materialCut`；`patterns["21874"]` 為 Drafting、13 組 grids、`spacingModelFt` 50° 組 ≈1.887、37.5° 組 ≈0.822 | |
| C. 覆寫欄位 | 有被元件／類別／過濾器覆寫切面圖樣的元件 `hasOverride＝true` 且 `resolved.source` 為覆寫來源；沒有者 `overrides` 為 `{}`。**記下 `stats.withOverride`**（0 也要記，代表此兩視圖沒有切面圖樣覆寫） | |
| D. 複合牆多層 | 找一道多層複合牆（L3 外牆 Exterior - 12 5/8" Rainscreen…）：`layers` 各層 `materialName／widthMm／resolved` 皆有值；記下各層 `resolved.fg`（哪些層有圖樣、哪些沒有） | |
| E. 重建命中率 | `check_cut_patterns.py --check` 結果「通過」（≥ 95%）。離線預期（用 export_view_2d 內的材料切面合成，非 export_cut_patterns）：P0 99.52%（5420／5446）、L3 87.20%（其中 Concrete 組 709／725＝97.79%，Wood - Finish、Crosshatch、Sand 的短線多半不是圖樣線，拉低整體）。**實機若與預期差很多**：先看 `--estimate` 的相位 R 與間距比，再用 `--shift du,dv` 試位移 | |
| F. 間距／角度對照 | `estimate_v*.txt` 的實測間距／預期 `spacingModelFt` 比值 0.99～1.01（離線 P0：1.000～1.004）；dash 長 p95＝`segmentsModelFt[0]`；相位 R≈1.000（Drafting 圖樣所有元件共用同一原點） | |
| G. 視圖原點（資訊） | 記下兩視圖的 `view.frame.origin`。若原點不是 (0,0)，E 項命中率仍高＝Drafting 圖樣原點跟視圖 uv 原點；若掉到很低而 `--shift` 補上 frame.origin 的 xy 後回升＝跟模型座標 | |
| H. 耗時 | 與 export_view_2d 同級（內部多跑一次 CustomExporter）；`elapsedMs` 記下 | |

若 `warnings` 出現「讀取失敗」逐條貼回；`check_cut_patterns.py` 結束碼 1＝命中率不足（不是外掛錯誤）。

## 2. 0.7.16 審查小修（只在遇到樣板鎖 View Range 的平面才會走到；有就驗）

`ViewExporter.cs` 的 `TransactionStatus` 檢查與「第一次套用丟例外也脫離樣板重套」是 Revit API 層，單元測試蓋不到。實機驗證做法：找一個**有視圖樣板且樣板控制 View Range** 的平面，跑 `run_view_range.ps1 -ViewId <該視圖> -Port 8974`，預期 `view.viewRangeOverride.templateDetached＝true`、`viewRangeRestored＝true`、`base_after` 等於 `base`（E 項）。**沒有這種視圖就在此欄寫「未驗證」**，不要當作已驗。

| 項目 | 預期 | 實測 |
|---|---|---|
| 樣板鎖 View Range 的平面 | `templateDetached＝true`、全部通過 | |

## 3. 回報內容

§1 各項「實測」欄、`check_v*.txt`／`estimate_v*.txt` 全文、`v*_cut.json` 的 `stats`、`patterns` 與一個複合牆元件的 `parts`、G 項的原點判斷；更新 `docs/schema.md` §36.3 的未驗證項與 `CHANGELOG.md`。
