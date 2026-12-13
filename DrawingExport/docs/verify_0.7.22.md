# 0.7.22 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：平面 P0＝**1350555**、L3＝**1350675**；剖面 A301＝**677684**；立面 A201＝**855058**；詳圖＝**1460399**、**2354138**；L2 平面＝**1350631**。0.7.21 實機輸出在 `C:/Temp/drawing2d/cp0721/`（對照基準）；0.7.22 離線重跑在 `C:/Temp/drawing2d/cp0721_0722/`。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.22` 才往下。規格 `docs/schema.md` §41，研究 `docs/research_cut_patterns_sections.md` §7。
> 離線（單元測試 220 項、`check_cut_patterns.py --selftest` 50 項、`check_model_scope.py --selftest` 7 項）已過，只證明純函式與檢查腳本。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；「實測」欄全部留空待主線填。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.22`。

## 1. 表面圖樣（A301 619623）與六視圖命中率

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675;677684;855058;1460399;2354138" -OutDir C:/Temp/drawing2d/cp0722 -Port 8974 -GatePattern all
```

| 項目 | 預期（離線，用 0.7.21 實機輸出重跑） | 實測 |
|---|---|---|
| A. `v677684_cut.json` 619623 的 `surfaceFaces` | 2 個面（Exterior／Interior），`sinToView≈0.1305`（兩面相同）、`normal` 水平、`origin／xVector／yVector` 有值；`dotViewDir` 一正一負 | |
| B. 619623 `layers[0].materialSurface.fg.patternId` | 21875（Sand）；`patterns["21875"]` 有 grids | |
| C. A301 命中率 | 嚴格 2003／2023＝99.01%、預設 2003／2008＝99.75%；報告有「斜面表面圖樣」段，619623 擬合 sgn＝+1、v0＝0、命中約 1,077／1,079（**u0 可能不同**——實機輸出的 s 來自 `surfaceFaces`，不再由牆厚推；若擬合結果與離線差很多，回報） | |
| D. 有 `surfaceFaces` 時 `s_src` | 報告寫「surfaceFaces（外掛）」而不是「由牆厚…推得」；兩個 s 差 < 0.001 | |
| E. 其他五視圖不變 | P0 99.76%、L3 92.04%（預設 95.49%）、A201 93.43%（預設 98.77%）、1460399 97.49%、2354138 99.49%；各視圖的 `materialSurface` 不改變任何命中數（surfaceHits＝0，除 A301） | |
| F. 面的錨點 | 比較 619623 的 `surfaceFaces[].origin／xVector` 與擬合 u0／sgn：若 u0 ≡ face.origin 在視圖 u 的投影（mod 格點）→ 下一版可直接輸出 u0 | |
| G. 沒命中的短線分類 | A201：線寬異 65＋平行切邊 14；L3：線寬異 30＋平行切邊 36（幕牆豎框 Wood - Finish）；與離線相同 | |

## 2. `export_family_symbols scope:"model"`（L1 平面 1350581，A101 L1）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/sym0722 -Name model -Scope model -SkipRevitExport -Port 8974
python -I DrawingExport\tools\check_model_scope.py C:/Temp/drawing2d/sym0722/model_direct.json C:/Temp/drawing2d/sym0722/model_direct_instances.json
```
（`run_family_symbols.ps1` 末段會呼叫 `compare_symbols.py`，需要 `_revit.json`；只要看 model 範圍時可忽略該段錯誤，或另跑一次 `-Scope view` 做對照。）

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 指令成功、`stats.scope＝model` | `options.scope＝model`；`warnings` 有 0.7.22 說明 | |
| B. 實例數 | `instancesRead` ≥ 同視圖 `-Scope view` 的（view 只含視圖內可見者）；全模型含其他樓層與視圖隱藏的實例；`instancesLinked` > 0（Snowdon 有 Structural 連結） | |
| C. `check_model_scope.py` | A～C 全過：每個實例都有合法 `bbox3d`；連結實例 `linkInstanceId`＝`link.id`、主文件實例為 null | |
| D. 連結實例 `bbox3d` 世界座標 | 連結實例的 bbox 中心與其 `origin`（已套連結轉換）同一區域（`check_model_scope.py` F 項：bbox 含 origin ±1 m 的比例）；人工抽 3 個連結實例對照 `export_view_2d` 的 `bbox3d` | |
| E. Planting | 植栽 `skipped` 也有 `canopy`；`radiusFt`／`trunkRadiusFt` 有值的比例（RPC 是否有 `Radius`／`Trunk Radius` 參數**未驗證**，沒有則為 null，`params[]` 仍列名稱像樹冠的參數）；植栽原點高於剖切面者不再被略過（無 `aboveCutModelLines`） | |
| F. 與 view 範圍一致 | model 範圍中「視圖內可見」的實例，其符號線（`symbols`）與 view 範圍逐型別相同（同一 `typeUniqueId` 的線數一致）；連結實例沒有連結視圖時（`viewSource＝none`）線數差異記錄 | |
| G. 耗時與檔案大小 | 記 `stats.elapsedMs`、檔案 bytes（全模型可能數倍於 view） | |

## 3. 0.7.21 文件改正

| 項目 | 預期 | 實測 |
|---|---|---|
| A. `v677684_cut.json` Slab Edge 2059997 | `parts[0].coarseScaleFill.hostObject＝true`、`usedForResolve＝true`、`resolvedFrom＝typeCoarseScaleFill`（與 0.7.21 實機相同） | |
| B. `verify_0.7.21.md` | 實測欄已填（見該檔） | ✅ 文件 |

## 4. 回報內容

§1～§3 實測欄、`check_*.txt`、`v677684_cut.json` 的 `surfaceFaces`、`sym0722/` 的 `stats`；更新 `docs/schema.md` §41.1／§41.4 的未驗證項與 `CHANGELOG.md`。
