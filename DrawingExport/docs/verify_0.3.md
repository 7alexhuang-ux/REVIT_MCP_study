# RevitDrawingExport 0.3.0 實機驗證（主線部署後執行）

> 前提：Revit 已關閉並部署新 dll（`bin/Release.R24/RevitDrawingExport.dll`，用 `scripts/install-addon.ps1` 的同一套流程或手動複製），重開 Revit、打開 Snowdon Towers Sample Architectural，切到 A101 L1（view 1350581）。
> 本外掛 port 8973，HTTP POST 與 WebSocket 同協定（見 schema.md §12）。

## 1. 確認版本

```bash
curl -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" \
  -d '{"CommandName":"ping","Parameters":{},"RequestId":"p1"}'
```
✅ 回傳 `Data.version` 為 `0.3.0`。

## 2. 匯出（同 0.2 的視圖，輸出到新檔）

```bash
curl -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" \
  -d '{"CommandName":"export_view_2d","Parameters":{"viewId":1350581,"outPath":"C:/Temp/drawing2d/a101_l1_v3.json"},"RequestId":"e1"}'
```
✅ `Success:true`；回傳的 `Data.links` ＝ 6、`Data.planRegions` ≥ 1、`Data.planRegionsFromLinks` ≥ 1、`Data.errors` 不比 0.2 版（a101_l1_v2.json）多。

## 3. 自動檢查

```bash
python -I DrawingExport/tools/check_links.py C:/Temp/drawing2d/a101_l1_v3.json --expect-links 6
```
輸出 `PASS`／`FAIL`／`INFO`，任一 FAIL 結束碼 1（輸出為 UTF-8，終端機亂碼時導向檔案再讀）。

## 4. 怎樣算對

| 檢查 | 對的樣子 | 錯了代表 |
|---|---|---|
| `planRegions` | ≥ 1。0.2 版 24 個連結 Plan Region 元件（6 個連結 × 各 4）應各有一筆 `source:"link"`，`via` 為 `linkedView` 或 `exportElement`，`loops` 有座標、`boundarySource` 為 `sketch`（`bbox` 代表 Sketch 讀不到，只有外框） | 0 筆＝連結文件 `GetElement` 失敗，看 `stats.warnings` 的「連結 … planRegion」訊息 |
| 連結 Plan Region 的來源 | 每筆有 `ownerViewName`（連結文件內的視圖名）與 `docTitle`（例如 `Snowdon Towers Sample Facades`）。**這回答 (a)：它們是連結文件自己的 Plan Region，屬於哪個連結視圖一目了然** | `docTitle` 等於主模型標題 `Snowdon Towers Sample Architectural` ＝連結歸屬有誤，才是 (b) |
| `links[]` | 6 筆（Facades／Structural／Electrical／Plumbing／HVAC／Site），各有 `transform`、`visibility`、`overridesFrom`、`elementCount`（Structural 57、Electrical 49、Plumbing 43、Facades 21、Site 14、HVAC 5，含 Plan Region 等元件，數字以實匯為準） | 少於 6 筆＝`FilteredElementCollector(RevitLinkInstance)` 不全或某連結讀取丟例外（看 warnings） |
| `visibility` | `byHostView`／`byLinkView`／`custom`／`none` 之一，不是 `error:…`。**哪個連結是哪一種是 Revit 檔裡的實際設定，沒有預期值，照實記錄即可**（寫回 schema §6.2「未驗證」項） | `unsupported`＝A101 L1 不支援連結覆寫，不符預期 |
| 連結視圖 View Range | `visibility` 為 `byLinkView`（或 `custom` 且有 `linkedViewId`）的連結：`viewRangeSource:"linkedView"`、`viewRange` 四平面都有 `hostAbsFt`；`byHostView`／`none`：`viewRangeSource:"host"`，`viewRange` 等於 `view.viewRange` | `linkedView` 但沒有 `hostAbsFt`＝連結視圖不是平面視圖或 `GetViewRange` 失敗 |
| 連結元件 `uid` | `elements[]` 沒有空 `uid`。`uidSynthetic:true` 的元件（預期是原本 uid 為空的那 30 個：24 個連結 Plan Region＋6 個無類別元件）uid 形如 `<連結uid>#<id>`；其餘連結元件的 uid 是連結文件內的 UniqueId | 仍有空 uid ＝ `ResolveElement` 的合成沒生效 |
| `docTitle` | 每個元件都有；主模型元件＝`Snowdon Towers Sample Architectural`，連結元件＝各連結文件標題 | 連結元件的 `docTitle` 等於主模型標題＝歸屬有誤 |
| Plan Region View Range | 看 `planRegions[].viewRangeRaw`（`storage`、`asValueString`、`hasValue`、`dataType`）與 `params`。**預期仍拿不到四平面**（`viewRange:null`）；若 `asValueString` 有可解析的文字，回報原文給主線決定是否補解析 | — |
| 其他不退步 | `lines`／`fills`／`texts` 數量與 0.2 版（38313 段、1429 元件）相同或差距可解釋；`stats.errors` 不增加；中文警告文字不再亂碼（`stats.warnings[0]` 讀得懂） | 線數大減＝ResolveElement 的新欄位例外（看 `errorSamples`） |

## 5. 回報主線的最小資料

跑完 §3 的輸出貼回（INFO 行即可），再補：
1. `links[]` 每筆的 `name`／`visibility`／`overridesFrom`／`linkedViewName`／`viewRangeSource`。
2. 前 2 個連結 Plan Region 的 `viewRangeRaw` 與 `params` 摘要。
3. `stats.warnings` 全文與 `errorSamples`。
