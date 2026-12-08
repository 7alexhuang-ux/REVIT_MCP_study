# 0.7.14 驗證步驟（主線部署後）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：A101 L1＝**1350581**、A102 L2＝**1350631**。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.14` 才往下。所有工具都在 `DrawingExport/tools/`，輸出資料夾下方範例可自訂。
> **本文件建立時全部尚未實機驗證**；離線（`check_*.py --selftest`、單元測試 129 項）只證明判斷邏輯與純函式。規格 `docs/schema.md` §33。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.14`。

## 1. `footprintCategories`（`export_family_symbols`，約 1–2 分鐘／次；L2）

基準與開啟用同一份 `base_revit.json`（同視圖同狀態）：

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0714_l2 -Name base -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0714_l2 -Name fp2 -Port 8974 -FootprintCategories Furniture,"Specialty Equipment" -SkipRevitExport
```
（第二次沿用基準的 Revit 匯出：把 `base_revit.json` 複製成 `fp2_revit.json`，或不加 `-SkipRevitExport` 重匯出。）

選用對照（確認舊行為相容）：`-Name fpall -FootprintCategories all`（＝0.7.13 的全類別）與 `-Name fpold -FootprintForNoCurves`（舊布林值，應與 `fpall` 的 `coverage` 相同）。

| 項目 | 預期（離線審查數據推得；實機要比對） | 實測 |
|---|---|---|
| A. `stats.coverage.footprintCategories` | `["Furniture","Specialty Equipment"]`；`footprintCategoriesAll＝false`；`footprintForNoCurvesEnabled＝true` | |
| B. `footprintForNoCurvesInstances` | 只有 Furniture／Specialty Equipment 的 `noCurves` 實例：L2 離線＝Furniture 15＋Specialty Equipment 8＝約 23 以內（連結內實例視 `includeLinks`）；**遠小於 0.7.13 全類別的 386** | |
| C. `coverage.usedByCategory` | 只有 Furniture、Specialty Equipment 比基準多；Columns／Structural Columns／Curtain Wall Mullions／Curtain Panels／Site 與基準相同（0 或不出現） | |
| D. `check_footprint_categories.py <base_cmp.json> <fp2_cmp.json>` | 輸出「結果： 全部通過」：範圍外類別 recall／extra 不變、Furniture／Specialty Equipment 不下降、ALL extra 上升 ≤ 3 點。審查數據推估：Furniture 實例 8→18（recall 100／extra 0）、Specialty Equipment 17→21（86.1／3.5） | |
| E. 舊相容 | `fpall` 與 `fpold` 的 `footprintForNoCurvesInstances` 相同（審查 0.7.13 實測 386）；`-FootprintCategories all` 的 `footprintCategoriesAll＝true` | |
| F. Casework（選看） | 審查數據 Casework 開啟後 recall 69.3→73.9、extra 13.2→12.1（變好）。若實機同樣，可加進 `-FootprintCategories Furniture,"Specialty Equipment",Casework` 再跑一次比對，決定是否列入建議清單 | |

決策規則：D 通過才把「只開兩類」列為網頁端建議；全類別（`all`）維持不建議（審查實測 ALL recall 55.8→10.8）。

## 2. 標籤共識過濾（`export_tag_symbols`，約 10 秒／視圖）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_tag_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/tagsym0714_l2 -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_tag_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/tagsym0714_l1 -Port 8974
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A–D | 與 0.7.13 相同（`check_tag_symbols.py` A 類型數、B 貼回 ≥ 95%、C／D 形狀）；Wall Tag 符號仍是 4 條矩形（±0.305 m） | |
| E. Wall Tag（1225328，L2 26 實例，`leaderMode＝consensus`）`variants` | 0.7.13＝11 群（8、5、3、2、2、1×6；各群線數 4／6／8／11）；0.7.14 預期 **1～2 群**、各群線數相同（4）；`linesBeforeConsensus` 顯示過濾前各實例 4～11 條、`consensusReferenceTagId` 有值 | |
| F. L1 Wall Tag（38 實例）、Planting Boxed | 同 E：群數明顯少於實例數；Planting 若是 consensus 類型也一併記錄 | |
| G. 符號線不含引線 | `symbols[1225328].lineCount＝4`；`instances[].extraLines`（引線等）仍 > 0 | |

`check_tag_symbols.py` 的 E 項輸出「OK」；若 FAIL 列出群數與各群線數，貼回。

## 3. 探針 `firstHitOwners` 與 `hideBlockers`（`probe_plan_regions`，約 1–5 分鐘／次；L2）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0714_l2_before.json -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0714_l2_hide.json -Port 8974 -HideBlockers
python DrawingExport\tools\check_probe_hide.py C:/Temp/drawing2d/probe0714_l2_before.json C:/Temp/drawing2d/probe0714_l2_hide.json
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 改名 | before 的 `regions.1350650.reason` 有 `firstHitOwners`（內容同 0.7.13 的 `topBlockers`：Stairs#881948 12、Walls#1047581 6）與 `topBlockers`＋`topBlockers_deprecated`；`note` 寫「第一個命中最多」 | |
| B. 文件未改 | before 與 hide 兩次都 `ok＝true`、`rolledBack＝true`、`modelElementCount.unchanged＝true` | |
| C. 隱藏已還原 | hide 的 `hideBlockers.restoredAfterRollback＝true`、`stillHiddenAfterRollback＝0`；**手動目視**：跑完後 L2 平面視圖的樓梯（881948、746421）仍顯示（沒有留下暫時隱藏） | |
| D. 原本量不到的區域 | 1350650（28 格點）、1607271（128 格點）放寬後有候選點，`hideBlockers.sitesRelaxed` 列出這兩個據點與隱藏的元件（預期 Stairs#881948、Stairs#746421 等）；`cutFt／bottomFt／bestGuess` 有值。**量到的值是否合理**：與同視圖其他區域、`expectedViewRangeFt` 比對，記下 `confidence` | |
| E. 原本量得到的區域不變 | 1350641（cut 7.583／下緣 7.333）、2408688（cut 15.083／下緣 13.667）與 before 相同（`check_probe_hide.py` C 項，容差 0.02 ft）；這兩個據點空地夠，不會被放寬 | |
| F. 對照組 | `controlMatch＝true`；`hideBlockers.cannotBeHidden`、`hideFailed` 記下數字（非 0 要看 `warnings`） | |
| G. 若 D 仍量不到 | 看 `reason` 與 `reasonBeforeHide`；`View.HideElements` 若被視圖樣板擋會在 `warnings` 出現「HideElements 整批失敗」 | |

`check_probe_hide.py` 輸出「結果： 全部通過」才算 hideBlockers 可用；D 項「量到了」但值明顯不合理（例如剖切面落在視圖高度範圍外）要註明。

## 4. 標籤非 0 旋轉／flip／垂直方向（選做，目前**未實測**）

Snowdon 現有標籤旋轉皆 0。要驗證 §33.5 的換算：在 L2 或另一張測試視圖放一個旋轉 90 度、一個垂直方向（Tag 的 Orientation＝Vertical）、一個鏡射的標籤（使用者操作；本版不由外掛建立），再跑 `run_tag_symbols.ps1`：

| 項目 | 預期 | 實測 |
|---|---|---|
| 旋轉標籤 `rotationDeg` | ≈ 90（或 RotationAngle 實際值）；`check_tag_symbols.py` B 項貼回吻合 ≥ 95%（換算錯會直接掉到很低） | |
| 垂直標籤 `orientation` | `Vertical`；`rotationDeg` 是否已含 90 度（記下實際值）；貼回吻合 | |
| 鏡射標籤 | `flip` 恆 null；若貼回吻合度掉、`extraLines` 異常，記下是哪一型（可能需要鏡射等價分群） | |

## 5. 回報內容

各步驟的「實測」欄、`check_footprint_categories.py`／`check_tag_symbols.py`（含 E 項）／`check_probe_hide.py` 輸出、`stats.coverage`、`hideBlockers` 摘要貼回，並更新 `docs/schema.md` §33 的「未實測」項與 `CHANGELOG.md`。
