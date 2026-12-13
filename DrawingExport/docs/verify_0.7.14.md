# 0.7.14 驗證步驟（主線部署後）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：A101 L1＝**1350581**、A102 L2＝**1350631**。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.14` 才往下。所有工具都在 `DrawingExport/tools/`，輸出資料夾下方範例可自訂。
> **2026-12-09 07:23 主線已在 Snowdon 8974 實機跑完 §1–§3**（實測欄為原始輸出；log 見下方「實測紀錄」）；§4（旋轉／flip／垂直標籤）**未實測**。離線（`check_*.py --selftest`、單元測試）只證明判斷邏輯與純函式。規格 `docs/schema.md` §33。
> **0.7.15 更正**：下方 §1 的 `-FootprintCategories Furniture,"Specialty Equipment"` 寫法在 `pwsh -File` 下會被命令列拆壞（07:21 實機重現），已改成 `"Furniture;Specialty Equipment"`（見 `verify_0.7.15.md`、`run_family_symbols.ps1` 表頭）。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.14`。

## 1. `footprintCategories`（`export_family_symbols`，約 1–2 分鐘／次；L2）

基準與開啟用同一份 `base_revit.json`（同視圖同狀態）：

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0714_l2 -Name base -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0714_l2 -Name fp2b -Port 8974 -FootprintCategories "Furniture;Specialty Equipment" -SkipRevitExport
```
（第二次沿用基準的 Revit 匯出：把 `base_revit.json` 複製成 `fp2b_revit.json`，或不加 `-SkipRevitExport` 重匯出。**0.7.15 更正**：類別清單用 `;` 分隔的單一字串，或寫 `OST_Furniture,OST_SpecialityEquipment`（無空白）；原寫法 `Furniture,"Specialty Equipment"` 在 `pwsh -File` 下被拆成 `Furniture,Specialty` 與 `Equipment"`，實測 07:21 的第一次執行因此只有 Furniture 生效（`footprintForNoCurvesInstances＝15`、`categories="Specialty,Furniture`），多出的 `Equipment"` 落進 `-FsSymbols` 讓 compare_symbols 報 OSError。）

選用對照（確認舊行為相容）：`-Name fpall -FootprintCategories all`（＝0.7.13 的全類別）與 `-Name fpold -FootprintForNoCurves`（舊布林值，應與 `fpall` 的 `coverage` 相同）。

| 項目 | 預期（離線審查數據推得；實機要比對） | 實測 |
|---|---|---|
| A. `stats.coverage.footprintCategories` | `["Furniture","Specialty Equipment"]`；`footprintCategoriesAll＝false`；`footprintForNoCurvesEnabled＝true` | ✅ fp2b（`OST_Furniture,OST_SpecialityEquipment`）：`footprintCategories＝OST_Furniture,OST_SpecialityEquipment`、`all=False`、`enabled=True`（輸出為輸入字串原樣，未正規化） |
| B. `footprintForNoCurvesInstances` | 只有 Furniture／Specialty Equipment 的 `noCurves` 實例：L2 離線＝Furniture 15＋Specialty Equipment 8＝約 23 以內（連結內實例視 `includeLinks`）；**遠小於 0.7.13 全類別的 386** | ✅ 預設（不帶選項）`footprintForNoCurvesInstances＝0`；fp2b＝**19**（基準 used 267／68 types → fp2b used 281／74 types，read 1235）；被拆壞的 fp2＝15（只有 Furniture 生效）；全類別 386 |
| C. `coverage.usedByCategory` | 只有 Furniture、Specialty Equipment 比基準多；Columns／Structural Columns／Curtain Wall Mullions／Curtain Panels／Site 與基準相同（0 或不出現） | ✅ 以 `check_footprint_categories.py` 的逐類別比對確認：除 Furniture／Specialty Equipment 外的類別 recall／extra／n 全不變（Casework 24→24、Columns 等沒有新增） |
| D. `check_footprint_categories.py <base_cmp.json> <fp2_cmp.json>` | 輸出「結果： 全部通過」：範圍外類別 recall／extra 不變、Furniture／Specialty Equipment 不下降、ALL extra 上升 ≤ 3 點。審查數據推估：Furniture 實例 8→18（recall 100／extra 0）、Specialty Equipment 17→21（86.1／3.5） | ✅ **全部通過**：Furniture n 8→18、recall 100.0→100.0、extra 0.0→0.0；Specialty Equipment n 17→21、recall 85.6→86.1、extra 1.0→3.5；其他類別（Casework、Doors、Generic Models、Lighting、Planting、Plumbing、Vertical Circulation、Windows）全不變；ALL recall 55.8→58.7、extra 3.1→3.2（+0.1） |
| E. 舊相容 | `fpall` 與 `fpold` 的 `footprintForNoCurvesInstances` 相同（審查 0.7.13 實測 386）；`-FootprintCategories all` 的 `footprintCategoriesAll＝true` | ✅ `fpall` 與 `fpold` 的 `footprintForNoCurvesInstances` 都是 **386**（enabled=True、all=True）；ALL recall 10.8、extra 24.7（與審查數據相同） |
| F. Casework（選看） | 審查數據 Casework 開啟後 recall 69.3→73.9、extra 13.2→12.1（變好）。若實機同樣，可加進 `-FootprintCategories Furniture,"Specialty Equipment",Casework` 再跑一次比對，決定是否列入建議清單 | ⏸ **未跑** |

決策規則：D 通過才把「只開兩類」列為網頁端建議；全類別（`all`）維持不建議（審查實測 ALL recall 55.8→10.8）。

## 2. 標籤共識過濾（`export_tag_symbols`，約 10 秒／視圖）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_tag_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/tagsym0714_l2 -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_tag_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/tagsym0714_l1 -Port 8974
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A–D | 與 0.7.13 相同（`check_tag_symbols.py` A 類型數、B 貼回 ≥ 95%、C／D 形狀）；Wall Tag 符號仍是 4 條矩形（±0.305 m） | ✅ L2：69 標籤 4 類，B 符號線 276／276 貼回（100.0%）；L1：89 標籤 4 類，356／356；Wall Tag 外框 [-0.305 -0.305 0.305 0.305] m、4 條；兩張視圖 check 輸出「結果： 全部通過」 |
| E. Wall Tag（1225328，L2 26 實例，`leaderMode＝consensus`）`variants` | 0.7.13＝11 群（8、5、3、2、2、1×6；各群線數 4／6／8／11）；0.7.14 預期 **1～2 群**、各群線數相同（4）；`linesBeforeConsensus` 顯示過濾前各實例 4～11 條、`consensusReferenceTagId` 有值 | ✅ **L2：variants＝1**（參考實例 26、各群實例數 [26]、各群線數 [4]；共識過濾前參考實例線數 [6,6,6,6,6,8,8,6]→符號 4 條，參考實例 2246528）。0.7.13 是 11 群。`check_tag_symbols.py` E 項 OK |
| F. L1 Wall Tag（38 實例）、Planting Boxed | 同 E：群數明顯少於實例數；Planting 若是 consensus 類型也一併記錄 | ✅ L1 Wall Tag 1225328：variants＝1（38 實例、4 線，過濾前 [6,6,8,6,6,6,6,10]，參考實例 2227005）；Planting Boxed 2288901：variants＝1（4 實例、4 線，過濾前 [19,19,7,10]，參考實例 2289996） |
| G. 符號線不含引線 | `symbols[1225328].lineCount＝4`；`instances[].extraLines`（引線等）仍 > 0 | ✅ 符號線 4 條（各類型 `lineCount` 4）；引線等未計入符號（L2 63、L1 134 條「引線或未歸屬」線不在符號內，見 check B 行） |

`check_tag_symbols.py` 的 E 項輸出「OK」；若 FAIL 列出群數與各群線數，貼回。

**測試範圍的限制**：「先過濾共識線、再分群」的**順序**寫在 Revit API 層（`TagSymbolExporter`），單元測試只覆蓋純函式 `TagSymbolMath.ConsensusFilter`（`Release0714Tests`）；順序有沒有寫對，只有部署後的 `check_tag_symbols.py` E 項（共識類型 `variants` 數）抓得到，單元測試過不代表順序正確。

## 3. 探針 `firstHitOwners` 與 `hideBlockers`（`probe_plan_regions`，約 1–5 分鐘／次；L2）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0714_l2_before.json -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0714_l2_hide.json -Port 8974 -HideBlockers
python DrawingExport\tools\check_probe_hide.py C:/Temp/drawing2d/probe0714_l2_before.json C:/Temp/drawing2d/probe0714_l2_hide.json
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 改名 | before 的 `regions.1350650.reason` 有 `firstHitOwners`（內容同 0.7.13 的 `topBlockers`：Stairs#881948 12、Walls#1047581 6）與 `topBlockers`＋`topBlockers_deprecated`；`note` 寫「第一個命中最多」（**只在主因是被既有元件外框占住時才出現**；空地不足、區域太小等主因不會有這句） | ✅ before 的 1350650：`firstHitOwners＝{Stairs#881948:12, Walls#1047581:6}`、`topBlockers` 同、`topBlockers_deprecated` 在；note「找不到空地（候選 0；格點 28）。主因：被視圖內既有元件的外框占住（第一個命中最多：Stairs#881948），共 18 點」；1607271：Stairs#746421 104、Lines#1376288 17、Lines#1376287 3 |
| B. 文件未改 | before 與 hide 兩次都 `ok＝true`、`rolledBack＝true`、`modelElementCount.unchanged＝true` | ✅ 元件數 34509→34509、`rolledBack＝true`、`ok＝true`（check A：OK） |
| C. 隱藏已還原 | hide 的 `hideBlockers.restoredAfterRollback＝true`、`stillHiddenAfterRollback＝0`；**手動目視**：跑完後 L2 平面視圖的樓梯（881948、746421）仍顯示（沒有留下暫時隱藏） | ✅ `restoredAfterRollback＝true`、`stillHiddenAfterRollback＝0`（check B：OK）；目視樓梯仍顯示：**主線未目視記錄**（以 IsHidden 逐一核對代替） |
| D. 原本量不到的區域 | 1350650（28 格點）、1607271（128 格點）放寬後有候選點，`hideBlockers.sitesRelaxed` 列出這兩個據點與隱藏的元件（預期 Stairs#881948、Stairs#746421 等）；`cutFt／bottomFt／bestGuess` 有值。**量到的值是否合理**：與同視圖其他區域、`expectedViewRangeFt` 比對，記下 `confidence`。**量到的值合理性門檻（0.7.15 補）**：量到的 `cutFt` 與 `bottomFt` 區間寬度需 ≤ 0.04 ft（解析度 1/32 ft）且 `confidence＝high`；`cutFt`＞`bottomFt`；`cutFt` 與該據點對照組／同視圖其他區域的差距可以很大（區域可有自己的 View Range），但**不得落在掃描範圍邊緣**（zMin／zMax 各 0.25 ft 內＝被掃描範圍截斷的徵兆）；實隱藏元件數要與 `hiddenElements` 相符 | ✅/⚠ **1607271 量到了**：cut [16.0521,16.0833]、bottom [15.8333,15.8646]、`confidence＝high`、隱藏 14 個（Lines#1376288、Stairs#1556525、Runs#1556760、Supports#1557298、Railings#1607303、Top Rails#1607323、Stairs#746421…）；cut−bottom＝0.25 ft（視圖範圍很薄，與 L2 對照組 cut 12.0677 差 +4.0 ft、下緣差 +7.75 ft，數值自洽、不在掃描邊緣）。**1350650 仍量不到**：隱藏 33 個擋路元件後 12 點×64 個高度切片（絕對高程 6.08～22.08 ft）**全部 none（lines＝0、fills＝0、無 error）**，見 §3.1 |
| E. 原本量得到的區域不變 | 1350641（cut 7.583／下緣 7.333）、2408688（cut 15.083／下緣 13.667）與 before 相同（`check_probe_hide.py` C 項，容差 0.02 ft）；這兩個據點空地夠，不會被放寬 | ✅ 1350641、2408688 前後相同（`check_probe_hide.py` C 項，容差 0.02 ft：OK；2026-12-09 07:23 實機，記錄於 `schema.md` §33.3） |
| F. 對照組 | `controlMatch＝true`；`hideBlockers.cannotBeHidden`、`hideFailed` 記下數字（非 0 要看 `warnings`） | ✅ `controlMatch＝true`（before、after 都是）；`requestedElements＝47`、`hiddenElements＝36`、`alreadyHidden＝0`、**`cannotBeHidden＝11`**、`hideFailed＝0`、`warnings＝[]`；耗時 56.8 秒（before 95.7 秒）；對照組 cut 12.0521–12.0833、bottom 8.0833–8.1146，與視圖範圍（cut 12.0833、bottom 8.0833）吻合 |
| G. 若 D 仍量不到 | 看 `reason` 與 `reasonBeforeHide`；`View.HideElements` 若被視圖樣板擋會在 `warnings` 出現「HideElements 整批失敗」 | ✅ 沒有「HideElements 整批失敗」（`hideFailed＝0`、`warnings＝[]`）。1350650 的 `reason` 在 0.7.14 沒有「量不到」的說明（只有 `reasonBeforeHide`）——0.7.15 新增 `reason.unmeasured`／`scanFtMeasured` 與 `widenScanFt` 選項，見 §3.1 |

`check_probe_hide.py` 輸出「結果： 全部通過」才算 hideBlockers 可用；D 項「量到了」但值明顯不合理（例如剖切面落在視圖高度範圍外）要註明。**實測：check_probe_hide.py 輸出「結果： 全部通過」**（A–E 全 OK）。

### 3.1 1350650 隱藏 33 個元件後仍量不到（07:23 實機）

`probe0714_l2_hide.json` 的 `sites[]` 對 1350650：12 個點、64 個粗掃高度切片（絕對高程 6.0833～22.0833 ft，步距 0.25）**全部 `status＝none`、`lines＝0`、`fills＝0`、`error＝null`**；沒有精修切片（沒有轉折）。`failures` 全空（`probesLostToFailures＝0`、`transactionsRolledBack＝0`）、`unmeasuredProbes＝0`。對照：同批的 1607271 有 48 個 `proj`＋32 個 `none`（量得到）。放寬後 `rejectedByExistingElement＝0`、`candidates＝18`、選了 12 點，所以不是「沒點」也不是「放不出來」。

**可推得的**：探針有放、量測流程沒出錯，但整個掃描範圍（L2 標高 8.0833 的 −2～+14 ft）內，該區域任何高度都沒有顯示探針。比較合理的解釋（**未證實**，不是這份資料能證明的）：①該區域的剖切面／下緣整個落在 6.08～22.08 ft 之外（1607271 的視圖範圍只有 0.25 ft 厚、cut 在 16.07，可見這幾個區域的範圍設得很特別）；②探針被視圖內更高的實心元件遮住（隱藏線）；③選到的點落在區域顯示範圍之外。①可由擴大掃描範圍驗證：`run_probe.ps1 -RegionIds "1350650" -WidenScanFt 20 -HideBlockers`（0.7.15，見 `verify_0.7.15.md`）。

## 4. 標籤非 0 旋轉／flip／垂直方向（選做，目前**未實測**）

Snowdon 現有標籤旋轉皆 0。要驗證 §33.5 的換算：在 L2 或另一張測試視圖放一個旋轉 90 度、一個垂直方向（Tag 的 Orientation＝Vertical）、一個鏡射的標籤（使用者操作；本版不由外掛建立），再跑 `run_tag_symbols.ps1`：

| 項目 | 預期 | 實測 |
|---|---|---|
| 旋轉標籤 `rotationDeg` | ≈ 90（或 RotationAngle 實際值）；`check_tag_symbols.py` B 項貼回吻合 ≥ 95%（換算錯會直接掉到很低） | |
| 垂直標籤 `orientation` | `Vertical`；`rotationDeg` 是否已含 90 度（記下實際值）；貼回吻合 | |
| 鏡射標籤 | `flip` 恆 null；若貼回吻合度掉、`extraLines` 異常，記下是哪一型（可能需要鏡射等價分群） | |

## 實測紀錄（2026-12-09 07:21–07:23，Snowdon，Port 8974，外掛 0.7.14）

原始 log：`C:/Users/<YOUR_USERNAME>/AppData/Local/Temp/claude/s/916211553787/scratchpad/v0714_a.log`、`v0714_b.log`；資料 `C:/Temp/drawing2d/sym0714_l2/`、`tagsym0714_l1/`、`tagsym0714_l2/`、`probe0714_l2_before.json`、`probe0714_l2_hide.json`。§1 F（Casework）、§4（旋轉／flip／垂直標籤）未跑。**07:21 第一次 fp2 因參數拆壞作廢（見 §1 更正）**，以 fp2b 為準。

## 5. 回報內容

各步驟的「實測」欄、`check_footprint_categories.py`／`check_tag_symbols.py`（含 E 項）／`check_probe_hide.py` 輸出、`stats.coverage`、`hideBlockers` 摘要貼回，並更新 `docs/schema.md` §33 的「未實測」項與 `CHANGELOG.md`。
