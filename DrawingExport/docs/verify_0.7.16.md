# 0.7.16 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：A102 L2＝**1350631**（平面，GenLevel L2）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.16` 才往下。規格 `docs/schema.md` §35。
> 離線（單元測試 151 項、`check_view_range.py --selftest`、`check_detail_lines.py --selftest`、`run_view_range.ps1 -DryRun`）已過，只證明純函式、參數處理與判斷邏輯；以下的 `viewRangeOverride` 要實機。
> **這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄已由 0.7.17 建置者照抄主線 2026-12-09 08:40 的實機 log（`scratchpad/v0716.log`，輸出 `C:/Temp/drawing2d/vr0716_l2/`），`check_view_range.py` 結果「全部通過」。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.16`。

## 1. `export_view_2d` 的 `viewRangeOverride`（約 2–4 分鐘；`export_view_2d` 4 次＋被拒的 1 次）

目的：產出 **Bottom ≠ View Depth** 的平面圖，供網頁驗證「4 呎帶從 Bottom 量起」；並證明暫改後文件確實還原。

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_view_range.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/vr0716_l2 -Port 8974 -BottomOffsetFt 0 -DepthOffsetFts "-4;-8"
```
腳本依序：`base`（不帶覆寫）→ `dm4`（bottomOffsetFt 0、depthOffsetFt −4）→ `dm8`（−8）→ `invalid`（depth 高於 bottom，必須被拒）→ `base_after`（不帶覆寫，必須等於 base），最後自動跑 `check_view_range.py`。輸出在 `OutDir`：`base.json`、`dm4.json`、`dm8.json`、`base_after.json`、各 `body_*`／`resp_*`。

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 匯出當下 `view.viewRange` 等於要求值 | `dm4`：`bottom` 與 `viewDepth` 的 `mode＝level`、`levelId＝genLevelId`、`offsetFt` 為 0 與 −4；`dm8` 為 0 與 −8（`check_view_range.py` A 項，容差 1e-4；要求值取自 `body_*.json`，並與外掛回報的 `viewRangeOverride.requestedOffsetFt` 核對） | ✅ 2026-12-09 08:40 實機（L2 1350631，8974）：dm4 bottom＝GenLevel+0、viewDepth＝−4.0000；dm8 −8.0000，check_view_range A 項 OK |
| B. 沒要求的平面不變 | `top`、`cut` 與 `view.viewRangeOriginal` 相同（B 項） | ✅ 兩個 case 皆 OK（top、cut 維持原值） |
| C. `viewRangeOriginal` 等於 baseline | 與 `base.json` 的 `view.viewRange` 相同（C 項）。**記下原值**（預期 L2：cut＝GenLevel+4、bottom＝GenLevel+0、View Depth 與 Bottom 相同；現值是否如此以實測為準，07:59 主線說 Snowdon 平面 Bottom＝View Depth） | ✅ OK。baseline：GenLevel L2（593177），top +7.5000、cut +4.0000、bottom +0.0000、viewDepth +0.0000（Bottom＝View Depth，與預期相同）；元件 1233、線 13184、文字 290、填色 13 |
| D. 回應與 RollBack | 兩個 case 的回應 `Success＝true`、`rolledBack＝true`、`viewRangeRestored＝true`；輸出 `view.viewRangeOverride.applied＝true`；`warnings` 無 RollBack 字樣；`templateDetached` 記下（L2 有視圖樣板且鎖住 View Range 時為 true，`notes` 有說明） | ✅ dm4、dm8：`rolledBack＝True`、`viewRangeRestored＝True`、`Applied＝True`、warnings 無 RollBack 字樣；`TemplateDetached＝false`（L2 暫改不需脫離樣板，`Notes` 空；樣板鎖定補救路徑沒走到） |
| E. **文件確實還原**（獨立證據） | `base_after.json` 的 `view.viewRange` 與元件數／線數／文字數／填色數＝`base.json`（E 項）。**這是證明 RollBack 沒留痕的主要證據**，外掛自己的 `viewRangeRestored` 只是自我核對 | ✅ `base_after` 的 view range 與元件／線／文字／填色數＝base（1233／13184／290／13），check_view_range E 項 OK |
| F. 不合法組合被拒 | `invalid`：`Success＝false`，`Error` 含「viewRangeOverride：View Range 不合法：viewDepth…高於 bottom…未改文件」；沒有輸出檔（F 項） | ✅ `invalid`（depth +2 高於 bottom 0）：Success＝false，Error＝`ArgumentException: viewRangeOverride：View Range 不合法：viewDepth（2 ft，要求值）高於 bottom（0 ft，要求值）；必須 top ≥ cut ≥ bottom ≥ viewDepth（相對 GenLevel 的高度，相等可以）。未改文件。` |
| G. 畫面差異（資訊） | `dm4`／`dm8` 相對 base 的元件、線數增減（`check_view_range.py` 的「資訊」行）。**預期**（未驗證）：depth 往下放寬後，Bottom 與 View Depth 之間多出可見元件的線，數量隨 depth 增加；若完全相同＝View Depth 沒有發揮作用，要記下並回報 | dm4：元件 1799（+566）、線 13679（+495）、文字 +0、填色 +0；dm8：元件 2107（+874）、線 14481（+1297）、文字 +0、填色 +0。depth 往下放寬後元件與線數增加、View Depth 有發揮作用 |
| H. 耗時 | 與 base 同級（暫改＋RollBack 各多一次 `Regenerate`，預期多數秒內）；`elapsedMs` 記下 | base 8121 ms、dm4 8026 ms、dm8 8214 ms、base_after 7721 ms（暫改與 RollBack 沒有明顯額外耗時） |

（實測：全部通過）`check_view_range.py` 輸出「結果： 全部通過」才算 `viewRangeOverride` 可用。**若 D 的 `viewRangeRestored＝false` 或 E 不符**：回應會是 `Success＝false`，**Revit 文件的 L2 View Range 可能留著暫改值**——不要存檔，在 L2 視圖的 View Range 對話框確認或直接關閉文件不存檔，並把 `warnings`／`viewRangeOverride.notes` 貼回。

手動目視（選做）：跑完後在 Revit 開 L2 的 View Range（屬性→View Range→Edit），確認 Bottom／View Depth 與 `viewRangeOriginal` 相同。

## 2. `check_detail_lines.py` 對 P0（離線；任何時候都能跑，不需要外掛）

```powershell
python -I DrawingExport\tools\check_detail_lines.py C:/Temp/drawing2d/p0/detail/detail_lines.json C:/Temp/drawing2d/p0/detail/export_plan.json
```

| 項目 | 預期 | 實測 |
|---|---|---|
| B. 位置 | 231 個頂點 231 個命中（100.0%），其中弧 18 條（217 個頂點全中）；B2 弧的 2D 折線頂點 72 個 0 個不在圓上；「結果： 全部通過」 | ✅ 2026-12-09（建置者離線實跑）：231／231、弧 18 條 217／217、B2 72 個 0 個離圓、全部通過 |
| 不退步 | L1（`detail0713_l1`）4／4、L2（`detail0713_l2`）16／16、L3（`l3/detail`）8／8，皆「全部通過」 | ✅ 同日離線實跑：4／4、16／16、8／8、皆全部通過 |

若之後在別的視圖（有弧的詳圖線）實機輸出仍有 B／B2 FAIL：B2 FAIL＝2D 折線頂點不在 `arc.center`／`arc.radiusM` 的圓上（外掛輸出的圓心或半徑可能有問題）；B FAIL 但 B2 OK＝弧的取樣頂點落在 2D 折線所涵蓋的圓弧範圍外（起迄角度不同）。

## 3. 回報內容

§1 各項「實測」欄、`check_view_range.py` 全文輸出、`dm4`／`dm8` 的 `view.viewRange`／`viewRangeOriginal`／`viewRangeOverride` 摘要、`templateDetached`、G 項元件／線數差異；更新 `docs/schema.md` §35.1 的「未實機驗證」項與 `CHANGELOG.md`。


## 4. 實機補充（0.7.17 建置者讀 `resp_*.json` 的觀察）

- 回應的 `viewRangeOverride` 在 `Data` 內是 PascalCase 且要求值是陣列：`{"RequestedOffsetFt": [null, null, 0.0, -4.0], "Applied": true, "Restored": true, "TemplateDetached": false, "Notes": []}`，與 schema §35.1 寫的 camelCase 物件（`requestedOffsetFt: {bottom, viewDepth}`）不同（`check_view_range.py` 讀的是輸出檔，不受影響）。原因未查證（推測是回應直接序列化 `ViewRangeOverrideRec` 欄位），**未改程式**，待決定要改程式還是改 schema。
- 樣板鎖定補救路徑（脫離樣板重套、第一次丟例外）L2 沒有走到，仍未實機驗證（0.7.17 補了程式，見 schema §36.4）。
