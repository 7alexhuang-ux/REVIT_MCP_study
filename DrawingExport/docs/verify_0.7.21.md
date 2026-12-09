# 0.7.21 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令；`run_*.ps1` 沒給 `-Port` 會直接拒絕）。
> 視圖：平面 P0＝**1350555**、L3＝**1350675**；剖面 A301＝**677684**；立面 A201＝**855058**；詳圖＝**1460399**、**2354138**；L2 平面＝**1350631**（host Plan Region **1350641**、另有區域 1350650）。0.7.20 實機輸出在 `C:/Temp/drawing2d/cp0720/`（對照基準）；離線預演（柱改用材料圖樣）在 `C:/Temp/drawing2d/cp0721_offline/`。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.21` 才往下。規格 `docs/schema.md` §40。
> 離線（單元測試 205 項、`check_cut_patterns.py --selftest` 39 項、`check_view_range.py --selftest` 10 項、`check_levels.py --selftest` 7 項、`recompute_coarse_0721.py --selftest` 6 項）已過，只證明純函式與檢查腳本邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄全部留空待主線填。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.21`。

## 1. 柱（族群實例）Coarse 退回材料圖樣＋六視圖命中率

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675;677684;855058;1460399;2354138" -OutDir C:/Temp/drawing2d/cp0721 -Port 8974 -GatePattern all
```
`run_cut_patterns.ps1` 自動跑 `check_cut_patterns.py`（0.7.21：預設以**嚴格分母**為閘門，報告兩個命中率都印；要看 0.7.20 的「範圍外也排除」加 `--exclude-outside` 另跑）。

| 項目 | 預期（離線預演，cp0720 的 `cut.json` 把非 HostObject 改回材料圖樣，`tools/recompute_coarse_0721.py`） | 實測 |
|---|---|---|
| A. L3 柱 1275855、1275998、1363785、1440827 | `parts[0].coarseScaleFill.hostObject＝false`、`usedForResolve＝false`；`layers[0].resolvedFrom＝materialCut`、`resolved.fg.patternId＝21875`（Sand）；`check` 這 4 柱各 4、6、9、6 條短線全命中（100%） | |
| B. L3 其他非 HostObject（Slab Edges 6 個，離線代理判定） | 同樣改回材料圖樣；**注意**：這 6 個的答案是否用型別 Coarse 填充未查證，若 L3 Sand 命中掉下來要回頭看 | |
| C. L3 命中 | 預設分母 763／800＝95.38%（0.7.20 規則：722／758＝95.25%）；嚴格分母 763／830＝91.93%（0.7.20：722／771＝93.64%）；Sand 41／41（嚴格 70.69%，17 條是異線寬）；Concrete 709／710；Wood - Finish 13／49（方向不符 36，**仍未說明**） | |
| D. A301 | 非 HostObject 3 個改回材料圖樣；預設 955／2037＝46.88%、嚴格 955／2052＝46.54%（`--exclude-outside`：955／966＝98.86%） | |
| E. P0、A201、詳圖 1460399／2354138 | 不變：P0 5420／5420 與 99.76%；A201 1124／1138 與 93.43%；1460399 504／504 與 97.49%；2354138 197／198 | |
| F. 其他 `cutElements[].parts[].coarseScaleFill` | 有 `hostObject`（true／false）；牆／樓板／屋頂／天花板 `hostObject＝true`、`usedForResolve＝true`（Coarse 視圖）；`stats.resolvedByCoarseFill` 比 0.7.20 少（L3 216→185 離線、A301 101→98 離線） | |

> 離線判斷 HostObject 的代理是 `parts[].source＝compoundStructure`；外掛用 `type is HostObjAttributes`。差別只在「HostObjAttributes 但沒有複合結構」的型別（例：帷幕牆）——實機以外掛輸出為準，兩者不同要回報。

## 2. `viewRangeOverride.planRegions`（L2 1350631，帶 vs depth）

**這一項的實作與規格不同，先讀**：Revit 2024 API 讀不到、也寫不了 Plan Region 的 View Range（`PLAN_REGION_VIEW_RANGE` 參數 `StorageType＝None`，`RevitAPI.xml` 查證；`PlanViewRange` 只能取自 `ViewPlan.GetViewRange`）。所以 `"follow"` **不是**「讓區域範圍同樣位移」，而是「在 TransactionGroup 內**暫時刪除視圖擁有的 Plan Region**，整張視圖套視圖自己（已位移）的範圍，匯出後 RollBack」。目的（驗帶 vs depth）仍可達成：區域沒了，帶與 depth 就是視圖自己的值。**這是第一次在實機刪除再還原元件，務必先確認後面的還原項。**

```powershell
# 對照：ignore（預設，區域不動；結果應與 0.7.16b 的 vr0716b_l2/dm1～dm3 相同）
pwsh -NoProfile -File DrawingExport\tools\run_view_range.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/vr0721_ignore -DepthOffsetFts "-1;-2;-3" -Port 8974
# follow：暫時移除區域
pwsh -NoProfile -File DrawingExport\tools\run_view_range.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/vr0721_follow -DepthOffsetFts "-1;-2;-3" -PlanRegions follow -Port 8974
```
（`check_view_range.py` 對 follow 多一項 G。）

| 項目 | 預期 | 實測 |
|---|---|---|
| A. ignore 的結果與 0.7.16b 相同 | `vr0716b_l2/dm1／dm2／dm3` 元件數 1528／1636／1712；`viewRange`、`rolledBack`、`viewRangeRestored` 全 true；輸出 `viewRangeOverride.planRegions.mode＝ignore`、`removedCount＝0`、`restored＝null` | |
| B. follow：區域被移除 | 輸出 `viewRangeOverride.planRegions.mode＝follow`、`removedIds` 含 1350641（與 1350650，若是 L2 擁有）、`removedCount` 對得上；匯出內容 `planRegions` 為 0 個（因區域已暫時移除）；`overrideLog` 有「Document.Delete 回傳 N 個被刪元件」 | |
| C. **follow：還原** | 回應 `planRegionsRestored＝true`、`viewRangeRestored＝true`、`rolledBack＝true`；匯出完再跑一次不帶覆寫的 `export_view_2d` 的 `planRegions[]` 與 `base.json` 的相同（id、邊界）；Revit 畫面 L2 的兩個區域還在；`ping` 後文件沒變成「已修改」的狀態以外的差異（RollBack 不留痕） | |
| D. follow 的帶 vs depth | 區域外／內的元件：dm1／dm2／dm3 元件數與 ignore 版比較。若 follow 的元件數不隨 depth 單調增加或與 ignore 差很多＝區域範圍原本就在左右結果（0.7.16b 的「帶蓋過 depth」結論要重判）；對 931357、621720、1240635（原本落在 1350641 內）檢查 depth −1／−2／−3 是否改變它們的線數 | |
| E. 失敗路徑 | 若 `doc.Delete` 丟例外：指令 `Success＝false`、錯誤訊息帶「已 RollBack」與還原核對結果；區域仍在。想主動試可對沒有區域的視圖（P0）用 follow：`removedCount＝0`、不報錯 | |
| F. 只有 `planRegions:"follow"`、沒有偏移鍵 | 允許（只移除區域、不改範圍）；`planRegions:"ignore"` 單獨給＝錯誤（至少要有一個偏移鍵） | |

## 3. 剖面／立面的 Level 線（`export_levels`）與視圖標記（`export_view_markers`）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_levels.ps1 -Views "677684;855058" -OutDir C:/Temp/drawing2d/lv0721 -Port 8974
```
（每個視圖跑 `export_levels`、`export_view_2d`、`export_view_markers`，並自動跑 `check_levels.py`。）

| 項目 | 預期 | 實測 |
|---|---|---|
| A. `export_levels` 有輸出 | A301、A201 各有 Level（0.7.20 的 `export_view_2d` 在 A301 有 17 個類別 Levels 的元件，類型 `Arch_1/4" Head (Symbol Both Ends)`；名稱含 `L1 - Block 43`、`L3`…）；`stats.levels`、`withViewPath` ≥ 1、`warnings` 空 | |
| B. `check_levels.py` | A～D 全 OK：Level 線水平（`horizontalInView`）、`vFt＝expectedVFt`、`export_view_2d` 裡每個 Level 找得到水平線（容差 0.02 ft）、標頭文字名稱都在 | |
| C. 標頭與樣式 | `head.symbolId`（OST_LevelHeads 的族群類型）有值；`style` 有 `pen`／`c`／`patName`（類型參數 `Line Weight`／`Color`／`Line Pattern`）；`bubbleEnd0／1` 與 2D 匯出的標頭符號是否畫出一致（`export_view_2d` 的 Levels 線端符號） | |
| D. `export_view_markers` 對剖面／立面 host | 指令成功、`view.kind＝section／elevation`、`notes` 有「本視圖是垂直視圖」；`markers` 可為 0（正常，不判失敗）；若有標記（例：A301 看到的詳圖／callout），`derived.cropPolygon3d`／`sectionLine3d` 的 `uv` 與 `bbox`（`uv` 用真實 Z）一致 | |
| E. 0.7.20 的缺口對照 | 網頁缺口統計 Levels 65.0k、Views 26.7k 這兩類，用 `export_levels`／`export_view_markers` 的輸出能畫出來（交給網頁端核對；這裡只確認資料齊全） | |

## 4. 0.7.20 審查小修

| 項目 | 預期 | 實測 |
|---|---|---|
| A. check 同時列兩個分母 | `check_*.txt` 的「合計」「各圖樣」「結果」都有「預設／嚴格」；閘門預設以嚴格為準（`--gate-basis default／both` 可改）；L3 `all` 閘門嚴格 91.93% 未通過是**預期**（Concrete 閘門 98.20% 通過） | |
| B. 只因範圍外不移出分母 | L3 5 條帷幕框短線（範圍外、線寬正常）回到分母；報告「只因在切面範圍外、線寬正常而沒命中的 N 條」 | |
| C. `fillPatterns` 用 patternKey | `export_view_2d` 輸出的 `fillPatterns` key：主文件元件＝圖樣 id；連結元件＝`L<連結實例id>:<圖樣id>`（有 `linkInstanceId`、`patternId`）；連結元件的 `fills[]`／`elements[].fill*`／`materials[].cut` 另有 `fgPatternKey`／`bgPatternKey`（`fgPattern` 仍是連結文件內的數字 id）；A301 的 `fillPatterns` 應同時有 `748`（若主文件有同號圖樣）與 `L2409046:748`，不互蓋 | |
| D. L3 Wood - Finish | 13／49（0.7.20 log 是 13／37，差 12 條是範圍外、現在留在分母）；方向不符 36 條仍未說明（Curtain Wall Mullions 的 Wood - Finish 圖樣 28915 只有 1 組 FillGrid，短線多半不是圖樣線，待查型別表面圖樣） | |

## 5. 回報內容

§1～§4 實測欄、`check_*.txt`、`v*_cut.json` 的 `stats`／`parts[].coarseScaleFill`、`vr0721_*` 的 `viewRangeOverride.planRegions`、`lv0721/` 的 `levels`／`markers` stats；更新 `docs/schema.md` §40.5 的未驗證項與 `CHANGELOG.md`。
