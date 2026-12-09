# 0.7.19 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令；`run_*.ps1` 沒給 `-Port` 會直接拒絕）。
> 視圖：剖面 **A301 縱剖 677684**（Longitudinal Section）、立面 **A201 855058**（South）、**一張詳圖視圖（由主線挑，見 §2）**；回歸用平面 P0＝**1350555**、L3＝**1350675**（0.7.18 實機輸出在 `C:/Temp/drawing2d/cp0718/`，對照基準）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.19` 才往下。規格 `docs/schema.md` §38。
> 離線（單元測試 177 項、`check_cut_patterns.py --selftest` 24 項、`run_cut_patterns.ps1 -DryRun`）已過，只證明純函式與判斷邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄已於 2026-12-09 10:44 由主線在 8974（PID 65544）實機填入（log `scratchpad/v0719.log`，輸出 `C:/Temp/drawing2d/cp0719/`）；§3 覆寫優先序實機未驗證。0.7.20 的離線分析解釋了本版「實測」欄的低命中率（見 `research_cut_patterns_sections.md`、`verify_0.7.20.md`）。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.19`。

## 1. 平面回歸（P0、L3）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675" -OutDir C:/Temp/drawing2d/cp0719 -Port 8974
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 數字不退步 | P0 Concrete 5420／5433（99.76%）、L3 Concrete 709／722（98.20%）、整體 722／771（93.64%）；`stats.cutElements`／`resolvedByCoarseFill` 與 0.7.18 相同（P0 41／41、L3 283／216） | 數字與預期一致：P0 Concrete 5420／5433（99.76%）、L3 Concrete 709／722（98.20%）、整體 722／771（93.64%）；P0 `cutElements` 41、`resolvedByCoarseFill` 41；L3 283、216，與 0.7.18 相同。 |
| B. 新欄位 | `view.kind＝plan`；`view.modelOriginViewUvFt＝[0,0]`（兩視圖 origin xy＝(0,0)）；`warnings` 沒有「剖面類視圖」那條 | `view.kind＝plan`、`modelOriginViewUvFt＝[0,0]`（兩視圖）；`warnings` 沒有「剖面類視圖」那條。 |

## 2. 剖面、立面、詳圖

詳圖視圖先挑：用 `list_sheets` 或視圖清單找一個 `viewType＝Detail`（`ViewSection`）的視圖 id，並記下它在 Revit 的詳細程度。找不到就在下表寫「沒有詳圖視圖」。

```powershell
# 剖面與詳圖：被剖切元件多，閘門圖樣先用 all 看整體，再看各圖樣表；立面通常 cutElements＝0
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "677684;855058;<詳圖 id>" -OutDir C:/Temp/drawing2d/cp0719 -Port 8974 -GatePattern all
```
立面 `check` 若回「不適用」（結束碼 0）是正常；腳本會把非 0 結束碼算失敗，**閘門圖樣不在視圖時會報錯（結束碼 2）**，改用實際出現的圖樣名稱再跑一次 `check_cut_patterns.py --check ... --gate-pattern <名稱>`。

| 視圖 | 項目 | 預期 | 實測 |
|---|---|---|---|
| 剖面 677684 | 指令成功、`view.kind＝section`、`viewType＝Section`；`stats.cutElements`＞0；`notFound＝0` | 與 `export_view_2d` 的 `cls＝cut` 元件數相同 | 通過：`kind＝section`、`viewType＝Section`、`cutElements＝134`、`notFound＝0`、`withOverride＝0`、`patterns＝9`、連結元件 50 個。 |
| 剖面 677684 | `view.detailLevel`、`frame.origin／right／up`、`modelOriginViewUvFt`（離線用 `matrix/plain_677684.json` 算得約 (26.4227, −22.7083)） | 記下；`modelOriginViewUvFt` 應與離線值一致 | `detailLevel＝Coarse`（`resolvedByCoarseFill＝101`）；`frame.origin＝(−26.4227, 5.75, 22.7083)`、`right＝(1,0,0)`、`up＝(0,0,1)`、`viewDir＝(0,−1,0)`；`modelOriginViewUvFt＝(26.4227, −22.7083)`，與離線值一致。 |
| 剖面 677684 | `check` 各圖樣命中率（Drafting 圖樣） | Concrete（若出現）≥ 95%；其他圖樣列觀察。**離線 `--from-export`（不含 Coarse）Concrete 只有 39.71%，若實機 `view.detailLevel＝Coarse`，resolved 會改用型別粗略填充，預期明顯上升**；貼出各圖樣表 | **未通過（整體 725／2023＝35.84%）**：Concrete 7 件 1817 條中 722（39.74%，方向不符 1095）；圖樣 748「None」203 條 0%（`patterns.748` 是 `error`＝找不到 FillPatternElement）。0.7.20 離線分析：748 是連結模型（Structural）的圖樣、Concrete 的方向不符有 1,072 條是 619623 斜視牆面上的 Sand 表面圖樣；修正後 98.83%（見 `verify_0.7.20.md`）。 |
| 剖面 677684 | Model 圖樣（若有被剖切元件用到） | 加 `modelOriginViewUvFt` 後命中率高；用 `--no-model-origin` 對照：差很多才證明推定成立；兩者都低＝推定錯，記下 `estimate` 的相位 | 剖面視圖用到的非實心圖樣全是 Drafting，**沒有 Model 圖樣可驗**；`modelOriginViewUvFt` 的推定仍未驗證。 |
| 立面 855058 | `view.kind＝elevation`；`stats.cutElements`（多半 0）；`warnings` 有「立面…cutElements＝0 是正常結果」 | 0 或很少；`check` 回「不適用」 | `kind＝elevation`；`cutElements＝32`（不是 0：立面剖到地形與基礎，`warnings` 的「立面通常…cutElements＝0」只是說明）；`detailLevel＝Medium`、`resolvedByCoarseFill＝0`。 |
| 立面 855058 | 若 `cutElements＞0`（例如立面剖到的牆） | 同剖面，貼各圖樣表 | **未通過（整體 721／1203＝59.93%）**：Concrete 447／447、Earth 65／65、Crosshatch 6／6；Sand 438 中 203（46.35%，Toposolid Grassland 多層）；圖樣 748「None」247 條 0%。0.7.20 離線：748 是連結圖樣；Sand／Earth 缺口是同角度多組 FillGrid 只試第一組、加上地形輪廓細線；修正後 98.77%。 |
| 詳圖 <id> | `view.kind＝detail`；`cutElements`、`detailLevel`、各圖樣命中率 | 同剖面；詳圖常是 Fine，用材料切面圖樣 | 詳圖 1460399（Parapet Detail at Solar Wall，Fine，比例 1:16）：**未通過 268／517＝51.84%**（Concrete 98.17%、Crosshatch 94.32%、Sand 92.50%、Wood 100%；748「None」220 條 0%、1121「None」16 條 0%，皆連結圖樣）；0.7.20 離線 504／504（100%）。詳圖 2354138（Rainscreen Detail，Fine，1:4）：通過 197／198＝99.49%。 |
| 三個視圖 | `elapsedMs` | 記下（平面：P0 0.6 s、L3 1.2 s） | P0 0.6 s、L3 1.2 s、A301 9.2 s、A201 38.6 s、詳圖 1460399 0.6 s、2354138 0.2 s。 |

## 3. 0.7.18 審查小修（`ResolveSlot` 優先序）

只有純函式測試（`Release0719Tests` 7 項）；兩個平面視圖沒有覆寫。要實機驗就得對一個被剖切的牆做**暫時**覆寫（會改文件，由主線決定、做完還原）：

| 項目 | 預期 | 實測 |
|---|---|---|
| 元件覆寫明示指定圖樣、類別覆寫把切面圖樣設為不可見 | 該元件 `resolved.fg.hidden` 不出現（顯示元件的圖樣）；類別對其他沒有元件覆寫的元件仍 `hidden＝true` | 未驗證（沒有做暫時覆寫）。 |
| 只有類別覆寫把切面圖樣設為不可見 | `resolved.fg.hidden＝true`，`patternId` 仍是材料圖樣 | 未驗證（沒有做暫時覆寫）。 |

沒做就寫「未驗證」，不要當作已驗。

## 4. 回報內容

§1、§2「實測」欄、`check_v*.txt`（含各圖樣表與「Model 圖樣專案原點落點」）、`v*_cut.json` 的 `view`（`kind`、`detailLevel`、`frame`、`modelOriginViewUvFt`）與 `stats`；更新 `docs/schema.md` §38.4 的未驗證項與 `CHANGELOG.md`。
