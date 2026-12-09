# 0.7.20 驗證步驟（主線部署後；只列需要實機確認的項目）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令；`run_*.ps1` 沒給 `-Port` 會直接拒絕）。
> 視圖：平面 P0＝**1350555**、L3＝**1350675**；剖面 A301＝**677684**；立面 A201＝**855058**；詳圖＝**1460399**（Parapet Detail at Solar Wall，Fine，1:16）、**2354138**（Rainscreen Detail，Fine，1:4）。0.7.19 實機輸出在 `C:/Temp/drawing2d/cp0719/`（對照基準）。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.20` 才往下。規格 `docs/schema.md` §39；分析 `docs/research_cut_patterns_sections.md`。
> 離線（單元測試 184 項、`check_cut_patterns.py --selftest` 34 項）已過，只證明純函式與檢查腳本邏輯。**這一版建置者沒有部署、沒有呼叫外掛（8973、8974 都沒碰）、沒有操作 Revit**；下列「實測」欄全部留空待主線填。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.20`。

## 1. 重跑 6 個視圖

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675;677684;855058;1460399;2354138" -OutDir C:/Temp/drawing2d/cp0720 -Port 8974 -GatePattern all
```
（閘門 `all`＝看整體命中率；`Concrete` 在詳圖 2354138 沒有出現會報錯，結束碼 2。）

## 2. 連結圖樣（0.7.20 外掛改動，**只能實機驗**）

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 連結元件的圖樣讀得到 | `v677684_cut.json` 的 `patterns` 有 `L2409046:748`、`L2409046:1121`（key 以實際連結實例 id 為準），`name＝Concrete`／`Steel`、`grids` 各 13／2 組、沒有 `error`；`patterns` **不再有**無 grids 的 `748`／`1121` | |
| B. `patternKey` | 連結元件（`host＝false`）的 `resolved.fg.patternKey＝L<實例id>:<圖樣id>`、`patternId` 仍是數字；主文件元件的 `resolved` **沒有** `patternKey`；`parts[].coarseScaleFill.patternKey` 同理 | |
| C. 主文件圖樣不變 | key 仍是 `21874`、`21875`、`25`、`21858`…；`name`／`grids` 與 0.7.19 逐位相同 | |
| D. 與離線補定義一致 | `L…:748` 的 13 組 FillGrid 與 `v677684_2d.json` 的 `fillPatterns["748"]` 相同；圖樣 id 若與主文件某個圖樣同號也不會混 | |

## 3. 命中率（`check_*.txt`）

0.7.20 的檢查算法（預設）與離線預期（用 0.7.19 實機資料重算；舊 `cut.json` 的連結圖樣由 `export_view_2d` 補，實機新輸出改用 `patternKey`，數字應相同或更好）：

| 視圖 | 0.7.19 實機 | 離線預期（0.7.20 預設） | 實測 |
|---|---|---|---|
| P0 1350555 | 5420／5433＝99.76% | 5420／5420＝100.00%（排除 13） | |
| L3 1350675 | 722／771＝93.64% | 722／746＝96.78%（排除 25；Concrete 709／709） | |
| A301 677684 | 725／2023＝35.84% | 926／937＝98.83%（排除 1,086；其中 1,072 條是 619623 的 Sand 表面圖樣） | |
| A201 855058 | 721／1203＝59.93% | 1124／1138＝98.77%（排除 65） | |
| 詳圖 1460399 | 268／517＝51.84% | 504／504＝100.00%（排除 13） | |
| 詳圖 2354138 | 197／198＝99.49% | 197／198＝99.49% | |

另跑 `--no-region-filter`（不排除、只算「圖樣補定義＋多組 FillGrid」）各一次記下嚴格值（離線：P0 99.76%、L3 93.64%、A301 45.77%、A201 93.43%、1460399 97.49%、2354138 99.49%）。**平面（P0、L3）嚴格值要與 0.7.18／0.7.19 實機逐位相同，不相同＝退步。**

## 4. 視覺核對（Revit 畫面，建議）

- A301 的 Foundation 24" Concrete 619623（x 約 61～72 ft、y −27.7～42.75 的長牆）側面：確認 Revit 畫面上它的可見牆面確實有 Sand 表面圖樣（不是混凝土切面圖樣），與 `research_cut_patterns_sections.md` §2 的推導一致。
- A201 的 Toposolid Grassland：確認切面有 Sand（草層，0.33 ft）與 Earth（土層）兩種填充。

## 5. 0.7.19 審查小修

| 項目 | 預期 | 實測 |
|---|---|---|
| `check_cut_patterns.py` groups 空時只有立面或 `cutElements＝0` 才回「不適用」 | 立面 855058 因 `cutElements＝32` 有可比對元件；若某視圖有被剖切元件卻沒有可比對的，`check` 回「未通過」（結束碼 1）而不是靜默通過 | |
| `resolved`：只設不可見時 `source` 為關掉圖樣的覆寫、`patternSource` 為圖樣 id 的來源 | 需要對一個被剖切的牆做**暫時**類別覆寫（切面圖樣設不可見），由主線決定、做完還原；沒做就寫「未驗證」 | |

## 6. 回報內容

§2、§3 實測欄、`check_v*.txt`（各圖樣表含「範圍外」欄）、`v*_cut.json` 的 `patterns` key 與 `stats`；更新 `docs/schema.md` §39.4 的未驗證項與 `CHANGELOG.md`。
