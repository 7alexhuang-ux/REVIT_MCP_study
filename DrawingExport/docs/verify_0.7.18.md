# 0.7.18 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令；0.7.18 起 `run_*.ps1` 沒給 `-Port` 會直接拒絕）。視圖：停車層 P0＝**1350555**、L3＝**1350675**；0.7.17 的實機輸出在 `C:/Temp/drawing2d/cp0717/`（對照基準）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.18` 才往下。規格 `docs/schema.md` §37。
> 離線（單元測試 167 項、`check_cut_patterns.py --selftest` 16 項、`run_*.ps1` 全部可解析、`run_cut_patterns.ps1 -DryRun`）已過，只證明純函式與判斷邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄已於 2026-12-09 10:20 由主線在 8974（PID 47160）實機填入（log `scratchpad/v0718.log`，輸出 `C:/Temp/drawing2d/cp0718/`）；§2 Coarse 視圖：P0、L3 本身就是 Coarse，已一併驗到；§3 覆寫與 §4 樣板鎖未驗證。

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
| A. 回歸 | 指令成功；`stats.cutElements`、`patterns` 與 0.7.17 相同（P0 41／3、L3 283／6）；`notFound＝0` | ✅ 指令成功；P0 被剖切 41、圖樣 3、L3 被剖切 283、圖樣 6（與 0.7.17 相同）；`notFound＝0`（主線 10:20，8974，log `scratchpad/v0718.log`） |
| B. P0 | `check` 的 Concrete 組 **5420／5438＝99.67%**（閘門通過）；整體 5420／5446＝99.52% | ✅ **Coarse 填充後**：Concrete **5420／5433＝99.76%**（閘門通過；0.7.17 離線預期 5420／5438）；各圖樣表只有 Concrete 一項（30 件元件、短線 5433；0.7.17 的整體是 5420／5446）。方向不符 13、perp 0、空白段 0 |
| C. L3 按圖樣 | Concrete **709／725＝97.79%**（閘門通過）；Sand 41／65、Wood - Finish 13／49、Crosshatch 0／36 為觀察（這是離線用 0.7.17 輸出重跑的結果；多層試配後 L3 整體仍 763／875＝87.20%）。**實機若與此不同，貼出各圖樣表** | ✅ L3 整體 **722／771＝93.64%**（0.7.17 為 763／875＝87.20%）；Concrete **709／722＝98.20%**（閘門通過）、Wood - Finish 13／49＝26.53%（觀察）。短線總數 875→771（推測是 Coarse 時 216 件元件改用型別粗略填充，圖樣候選變了；未逐件核對） |
| D. `view.detailLevel` | 記下 P0、L3 的值（`Coarse／Medium／Fine`）；`cutElements[].detailLevel／detailLevelSource` 在沒有覆寫時＝視圖值、`view` | ✅ P0、L3 都是 **Coarse**；`cutElements[].detailLevelSource＝view`（沒有元件／過濾器／類別覆寫） |
| E. `view.filters` | 記下兩視圖的過濾器清單：每筆 `enabled／visibility／overridesCounted`；`stats.disabledFiltersIgnored／hiddenFiltersIgnored` | ✅ 兩視圖各 5 個過濾器（WV_Sections、Elements to Hide - Grids、Walls - to Hide、Walls - Living Wall、Context Buildings - Across the Street），全部 `enabled＝true`、`visibility＝false`；`disabledFiltersIgnored＝0`、`hiddenFiltersIgnored＝5`（可見性取消勾選＝覆寫不算） |
| F. `stats.withOverride` | 記下（0 也記）。0.7.17 是 0；0.7.18 把「只設不可見／只改色」也算進來，**若不是 0，列出有覆寫的元件與 `overrides`** | ✅ 兩視圖都是 **0**（0.7.18 讀法含不可見／只改色，仍 0 ＝ 這兩個視圖確實沒有切面圖樣覆寫） |
| G. `parts[].coarseScaleFill` | 任一牆元件：`hasParameter` 是否為 `true`、`patternId／color` 值（Coarse 型別參數 `Coarse Scale Fill Pattern／Color` 實際讀到什麼）；不是 Coarse 視圖時 `usedForResolve＝false` | ✅ 牆 619621（Foundation - 24" Concrete）：`hasParameter＝true`、`patternId＝21874`（Concrete）、`color＝#000000`、`usedForResolve＝true`、各層 `resolvedFrom＝typeCoarseScaleFill`。L3 型別分佈：Walls 185、Columns 25、Slab Edges 6 用粗略填充；Curtain Wall Mullions／Panels、Casework、Site 沒有這組參數，仍用材料 |
| H. 耗時 | `elapsedMs`（0.7.17：P0 647、L3 928） | ✅ P0 0.6 s、L3 1.2 s（0.7.17：0.647／0.928 s） |

## 2. Coarse 視圖（核對 Coarse Scale Fill 推定；視圖要自己挑）

沒有 Coarse 的視圖就在此欄寫「未驗證」，**不要當作已驗**。做法：找一個詳細程度 `Coarse` 的剖切視圖（平面或剖面，要有牆被剖切），對它跑 `run_cut_patterns.ps1 -Views <id> -Port 8974`（輸出另放新資料夾），然後：

| 項目 | 預期 | 實測 |
|---|---|---|
| 牆元件 `detailLevel＝Coarse` | `parts[0].coarseScaleFill.hasParameter＝true`、`usedForResolve＝true`；各層 `resolvedFrom＝typeCoarseScaleFill`；`resolved.fg.patternId＝coarseScaleFill.patternId`（型別沒設圖樣＝`resolved.fg＝null`） | ✅ P0：`stats.resolvedByCoarseFill＝41`（41 件全部）；L3：216／283。命中率因此上升（P0 99.52%→99.76%、L3 87.20%→93.64%）——**Coarse 推定在這兩個視圖成立**（Revit 在粗略詳細程度用型別 Coarse Scale Fill Pattern，不是材料切面圖樣） |
| 對照 Revit 畫面／`export_view_2d` | 該視圖切面實際的填充圖樣與 `resolved.fg` 一致（`export_view_2d` 的 `fillPatterns`／填充多邊形） | 未逐件對照 Revit 畫面；以 `export_view_2d` 短 projection 線與 `resolved.fg`（typeCoarseScaleFill）重建的命中率代替（見 B、C） |
| `stats.viewIsCoarse／resolvedByCoarseFill` | `true`／> 0 | ✅ `viewIsCoarse＝true`、`resolvedByCoarseFill＝41`（P0）／216（L3） |

## 3. 覆寫（不可見／只改色；要有這種視圖才能驗）

在 Snowdon 的一個視圖上對一個被剖切的牆做**暫時的**覆寫（例如「元件的切面圖樣不可見」，或類別／過濾器的切面圖樣改色）會改動文件——**由主線決定要不要做、做完還原**；建置者沒有做。若不做，這一節寫「未驗證」。

| 項目 | 預期 | 實測 |
|---|---|---|
| 元件覆寫「切面前景圖樣不可見」 | `overrides.element.fg＝{patternId: null, visible: false, source: elementOverride}`；`resolved.fg.hidden＝true`（`patternId` 仍是材料圖樣）；`hasOverride＝true` | 未驗證（主線沒有做暫時覆寫；兩視圖本來就沒有覆寫）。判斷邏輯由單元測試 `Release0718Tests`／`Release0719Tests` 蓋純函式 |
| 只改切面前景顏色 | `overrides.element.fg.color＝覆寫色`；`resolved.fg.patternId＝材料圖樣`、`color＝覆寫色`、`colorSource＝elementOverride` | 未驗證（同上） |
| 停用過濾器 | `view.filters[].enabled＝false`、`overridesCounted＝false`；該過濾器的覆寫不出現在元件 `overrides.filters`、不影響 `resolved` | 部分：兩視圖的過濾器都是 `enabled＝true`、`visibility＝false`，`overridesCounted＝false`（走 `hiddenFiltersIgnored`）；`enabled＝false` 的情況沒有實例，未驗證 |

## 4. 0.7.16 審查小修（只在遇到樣板鎖 View Range 的平面才會走到）

同 `verify_0.7.17.md` §2：找有視圖樣板且樣板控制 View Range 的平面，跑 `run_view_range.ps1 -ViewId <id> -Port 8974`，預期 `templateDetached＝true`、`viewRangeRestored＝true`、`base_after` 等於 `base`。沒有就寫「未驗證」。

| 項目 | 預期 | 實測 |
|---|---|---|
| 樣板鎖 View Range 的平面 | `templateDetached＝true`、全部通過 | 未驗證（沒有找樣板鎖 View Range 的平面） |

## 5. 回報內容

§1～§4「實測」欄、`check_v*.txt`（含各圖樣表）、`v*_cut.json` 的 `stats`／`view.filters`／`view.detailLevel` 與一個牆元件的 `parts`（含 `coarseScaleFill`）；更新 `docs/schema.md` §37.6 的未驗證項與 `CHANGELOG.md`。**L3 Walls 缺口仍未解釋**：下一步需要逐條比對 L3 未命中的 Walls 線（非短線的部分）的來源。
