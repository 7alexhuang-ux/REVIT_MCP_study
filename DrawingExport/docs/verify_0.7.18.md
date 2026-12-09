# 0.7.18 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令；0.7.18 起 `run_*.ps1` 沒給 `-Port` 會直接拒絕）。視圖：停車層 P0＝**1350555**、L3＝**1350675**；0.7.17 的實機輸出在 `C:/Temp/drawing2d/cp0717/`（對照基準）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.18` 才往下。規格 `docs/schema.md` §37。
> 離線（單元測試 167 項、`check_cut_patterns.py --selftest` 16 項、`run_*.ps1` 全部可解析、`run_cut_patterns.ps1 -DryRun`）已過，只證明純函式與判斷邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄全部留空待主線填。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.18`。

## 1. 重跑 P0、L3（回歸＋新欄位）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675" -OutDir C:/Temp/drawing2d/cp0718 -Port 8974
```
輸出每視圖的 `check_v<id>.txt`（`--check`，已含「各圖樣命中率」與多層試配）與 `estimate_v<id>.txt`。腳本結尾那行會印 `detailLevel`、`viewFilters`、`disabledFiltersIgnored`、`resolvedByCoarseFill`。

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 回歸 | 指令成功；`stats.cutElements`、`patterns` 與 0.7.17 相同（P0 41／3、L3 283／6）；`notFound＝0` | |
| B. P0 | `check` 的 Concrete 組 **5420／5438＝99.67%**（閘門通過）；整體 5420／5446＝99.52% | |
| C. L3 按圖樣 | Concrete **709／725＝97.79%**（閘門通過）；Sand 41／65、Wood - Finish 13／49、Crosshatch 0／36 為觀察（這是離線用 0.7.17 輸出重跑的結果；多層試配後 L3 整體仍 763／875＝87.20%）。**實機若與此不同，貼出各圖樣表** | |
| D. `view.detailLevel` | 記下 P0、L3 的值（`Coarse／Medium／Fine`）；`cutElements[].detailLevel／detailLevelSource` 在沒有覆寫時＝視圖值、`view` | |
| E. `view.filters` | 記下兩視圖的過濾器清單：每筆 `enabled／visibility／overridesCounted`；`stats.disabledFiltersIgnored／hiddenFiltersIgnored` | |
| F. `stats.withOverride` | 記下（0 也記）。0.7.17 是 0；0.7.18 把「只設不可見／只改色」也算進來，**若不是 0，列出有覆寫的元件與 `overrides`** | |
| G. `parts[].coarseScaleFill` | 任一牆元件：`hasParameter` 是否為 `true`、`patternId／color` 值（Coarse 型別參數 `Coarse Scale Fill Pattern／Color` 實際讀到什麼）；不是 Coarse 視圖時 `usedForResolve＝false` | |
| H. 耗時 | `elapsedMs`（0.7.17：P0 647、L3 928） | |

## 2. Coarse 視圖（核對 Coarse Scale Fill 推定；視圖要自己挑）

沒有 Coarse 的視圖就在此欄寫「未驗證」，**不要當作已驗**。做法：找一個詳細程度 `Coarse` 的剖切視圖（平面或剖面，要有牆被剖切），對它跑 `run_cut_patterns.ps1 -Views <id> -Port 8974`（輸出另放新資料夾），然後：

| 項目 | 預期 | 實測 |
|---|---|---|
| 牆元件 `detailLevel＝Coarse` | `parts[0].coarseScaleFill.hasParameter＝true`、`usedForResolve＝true`；各層 `resolvedFrom＝typeCoarseScaleFill`；`resolved.fg.patternId＝coarseScaleFill.patternId`（型別沒設圖樣＝`resolved.fg＝null`） | |
| 對照 Revit 畫面／`export_view_2d` | 該視圖切面實際的填充圖樣與 `resolved.fg` 一致（`export_view_2d` 的 `fillPatterns`／填充多邊形） | |
| `stats.viewIsCoarse／resolvedByCoarseFill` | `true`／> 0 | |

## 3. 覆寫（不可見／只改色；要有這種視圖才能驗）

在 Snowdon 的一個視圖上對一個被剖切的牆做**暫時的**覆寫（例如「元件的切面圖樣不可見」，或類別／過濾器的切面圖樣改色）會改動文件——**由主線決定要不要做、做完還原**；建置者沒有做。若不做，這一節寫「未驗證」。

| 項目 | 預期 | 實測 |
|---|---|---|
| 元件覆寫「切面前景圖樣不可見」 | `overrides.element.fg＝{patternId: null, visible: false, source: elementOverride}`；`resolved.fg.hidden＝true`（`patternId` 仍是材料圖樣）；`hasOverride＝true` | |
| 只改切面前景顏色 | `overrides.element.fg.color＝覆寫色`；`resolved.fg.patternId＝材料圖樣`、`color＝覆寫色`、`colorSource＝elementOverride` | |
| 停用過濾器 | `view.filters[].enabled＝false`、`overridesCounted＝false`；該過濾器的覆寫不出現在元件 `overrides.filters`、不影響 `resolved` | |

## 4. 0.7.16 審查小修（只在遇到樣板鎖 View Range 的平面才會走到）

同 `verify_0.7.17.md` §2：找有視圖樣板且樣板控制 View Range 的平面，跑 `run_view_range.ps1 -ViewId <id> -Port 8974`，預期 `templateDetached＝true`、`viewRangeRestored＝true`、`base_after` 等於 `base`。沒有就寫「未驗證」。

| 項目 | 預期 | 實測 |
|---|---|---|
| 樣板鎖 View Range 的平面 | `templateDetached＝true`、全部通過 | |

## 5. 回報內容

§1～§4「實測」欄、`check_v*.txt`（含各圖樣表）、`v*_cut.json` 的 `stats`／`view.filters`／`view.detailLevel` 與一個牆元件的 `parts`（含 `coarseScaleFill`）；更新 `docs/schema.md` §37.6 的未驗證項與 `CHANGELOG.md`。**L3 Walls 缺口仍未解釋**：下一步需要逐條比對 L3 未命中的 Walls 線（非短線的部分）的來源。
