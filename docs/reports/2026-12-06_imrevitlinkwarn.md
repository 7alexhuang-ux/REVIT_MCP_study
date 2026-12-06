# 報告：Revit 跳轉版本提醒改成「只在結構變動才提醒」（imrevitlinkwarn，外掛端）

> 日期：2026-12-06。分支 `imrevitlinkwarn`（REVIT_MCP_study，起點 `imrevitmerge`）；IM 端同名工作在 issue-manager 分支 `imrevitlinkwarn-im`，報告見該 repo `docs/reports/2026-12-06_imrevitlinkwarn.md`。
> 規格：[REVIT_LINK.md §8](../REVIT_LINK.md)；決策：[ADR D-055](../adr/D-055-link-structure-warning.md)（IM 端 D-1136、migration 0185）。
> **這是派工排程 parent 於 2026-12-06 07:18 代 Alex 的選擇**（維持現狀 vs 只在結構變動才提醒）。Alex 可隨時改回：把 `warnMode` 設成 `every_save`（IM 專案設定「提醒方式」或外掛 `revit-link.json` 的 `warnRules`）。

## 1. 做了什麼（白話）

- 建連結時，外掛量被連結元件（類別、類型、樓層、邊界框中心與尺寸）與視圖（名稱、種類、樓層、裁剪範圍）當時的樣子，回給網頁存起來（`viewsync_get_selection` 多回 `fingerprint`）。
- 跳轉時（`viewsync_open_link`）網頁把存的指紋與規則送回來，外掛重新量、比對。**只有超過門檻的變動才算「該提醒」**（`modelRevisionDiffers`），並回白話說明（`structureChanges[].text`）；存檔次數仍回（`modelRevisionChanged`），但不再單獨觸發提醒。
- 規則全部可編輯：`warnMode`（`structural`／`every_save`／`off`）、位置門檻 100 mm、大小門檻 50 mm 且 10%、類型／樓層／刪除／視圖變動要不要提醒、視圖改名（預設不提醒）。外掛設定檔 `revit-link.json` 的 `warnRules` 是外掛端預設，網頁專案設定送來的鍵會蓋過它。
- 舊網頁（沒送指紋也沒送 `warnMode`）維持舊行為；舊連結（沒有指紋）在 `structural` 模式不提醒，並回目前指紋讓網頁補基準。
- 唯讀：量指紋只用 `get_BoundingBox`、`Location`、`GetElement`，不開 Transaction；`StructureFingerprint.cs` 已加進既有的唯讀掃描測試。

## 2. 編號

| 項 | 值 | 查證 |
|---|---|---|
| 外掛 ADR | **D-055** | 掃本 repo 全部分支與 `C:\dispatch\wt\*` 的 `docs/adr/`：最大 D-016（imrevitexporter）；D-017 可能被同時在跑的 imrevitperf／imrevitsign 取用，故取 D-055 |
| IM 決策／migration | D-1136／0185 | 見 IM 端報告 |

## 3. commit（分支 `imrevitlinkwarn`）

| commit | 內容 |
|---|---|
| `3645900` | 規格：`REVIT_LINK.md` §8、ADR D-055、CHANGELOG |
| `bc56772` | 實作：`MCP/Core/ViewSync/StructureFingerprint.cs`（純函式）、`CommandExecutor.RevitLink.cs`（量指紋、比對、判定）、`RevitLinkSettings.WarnRules`、51 項單元測試、規格文字對齊實作 |
| 之後 | 本報告與實機證據 |

## 4. 測試數字

| 項 | 結果 |
|---|---|
| `dotnet test MCP.Tests` | **958 通過、2 略過、0 失敗**（含新增 51 項；先前整合分支為 907） |
| `Release.R24` 建置 | 0 錯誤 |
| `Release.R25` 建置 | 0 錯誤（DLL SHA256 前 16 碼 `0e3a44a5015bcb48`，即實機驗證用的那份） |
| 新增單元測試涵蓋 | 門檻剛好等於（不提醒）／剛好超過（提醒）、三維距離、自訂門檻、白話文字、大小（絕對＋百分比雙門檻）、類型／類別／樓層／刪除各自可關、視圖（改名預設不提醒、種類／樓層／裁剪移動與開關）、三種 `warnMode`、舊連結無指紋、「存十次檔沒動元件不提醒」、20 筆上限、指紋大小上限、壞規則值忽略、唯讀掃描含新檔 |

## 5. Revit 2025 實機驗證（有做）

**環境**：Revit 2025（25.4.50.35），Autodesk 範例 `Snowdon Towers Sample Architectural.rvt` 的**複本** `C:\Temp\imrevitlinkwarn\Snowdon_test.rvt`（複製自 Program Files 的範例資料夾，沒有碰 NAS／Drive 原檔、沒有登入畫面）。依 Revit 規則：確認沒有 `Revit.exe`、可用記憶體 20.8 GB（≥10 GB）、`REVIT_LOCK.txt` 由 imrevitperf 持有到 08:38 才釋放，之後才寫入自己的鎖，測完關閉 Revit 並刪鎖。

**怎麼測**：`pyrevit run`（不點 UI）在 Revit 內用 `Assembly.LoadFrom` 載入**這次建置的 R25 DLL**（`C:\Temp\imrevitlinkwarn\addin\RevitMCP.dll`），建立真的 `CommandExecutor` 後呼叫 `ExecuteCommand`（與瀏覽器經 WebSocket 進來走同一段程式，只是少了 WebSocket 與配對）。**沒有改動使用者的 `Addins\2025` 資料夾**（那裡目前也沒有 `RevitMCP.addin`）。腳本與完整輸出：[`2026-12-06_imrevitlinkwarn_evidence/`](2026-12-06_imrevitlinkwarn_evidence/)（`linkwarn_test.py`、`revit_out.json`）。

| 步驟 | 做什麼 | 結果 |
|---|---|---|
| S0 | 選一面真的基本牆，`viewsync_get_selection` | ✅ 回元件指紋（類別、`基本牆:Exterior - 13 5/8" Rainscreen…`、樓層 `L1 - Block 35`、中心與尺寸公釐）與版次 |
| S1 | 沒動，`structural` 開啟連結 | ✅ `modelRevisionDiffers=false`、`structureCompared=true`、無變動 |
| **S2** | 改專案資訊並存檔 **5 次**（版次 125→130），元件沒動 | ✅ `modelRevisionChanged=true` 但 **`modelRevisionDiffers=false`、無變動說明（不提醒）** |
| **S3** | 牆往東移 500 mm | ✅ `modelRevisionDiffers=true`、`moved`，白話：「牆「基本牆:Exterior - 13 5/8"…」位置移動了約 50 公分（往東約 50 公分，依專案座標）。」 |
| S3b | 同上，`revisionPolicy=block` | ✅ 被擋，錯誤碼 `model_revision_differs` |
| S3c | 同上，`revisionPolicy=sheet_only` | ✅ 不選元素（`selectedCount=0`） |
| S4 | 移回，淨移動 30 mm（低於 100 mm 門檻） | ✅ 不提醒 |
| S4b | 門檻改成 10 mm | ✅ 同樣 30 mm 就提醒（門檻可編輯） |
| S5a／S5b | `every_save`／`off` | ✅ `every_save` 版次不同就提醒（舊行為）；`off` 不回 `modelRevisionDiffers` |
| S6a | 舊連結（沒有指紋）＋`structural` | ✅ 不回 `modelRevisionDiffers`，但回目前指紋（可補基準） |
| S6b | 舊網頁（沒送指紋也沒送 `warnRules`） | ✅ 維持舊行為（版次不同就提醒） |
| S7 | 視圖裁剪範圍放大約 40 公尺 | ✅ `view_cropped`：「視圖「Site Plan」的裁剪範圍改變了（大小改變）。」 |
| S7b／S7c | 視圖改名：`warnViewRename=true`／預設 | ✅ 回 `view_renamed`／預設不回 |
| S8 | 刪除這面牆 | ✅ `deleted`：「牆「基本牆:…」已經被刪除了。」，並退到視圖（`level=view`） |

共 18 項，**全部通過**（`errors` 為空）。

**實機測到、值得記下的事**
1. 測試腳本前三輪失敗都是**腳本問題**（IronPython 對 `JObject.ToString` 的動態綁定、`long` 無法序列化、範例檔沒有 PartAtom 所以 pyRevit 偵測不到版本、改裁剪框），外掛程式碼沒有改動；每次失敗後都重新複製範例檔再跑，最後一輪是乾淨複本。
2. **有範圍框（scope box）的視圖，裁剪框由範圍框控制**：腳本直接改裁剪框會在重新計算時被 Revit 還原，外掛量到的就一直是原樣。所以「裁剪範圍變了」要等範圍框本身或視圖的裁剪設定改變才會偵測到——這是 Revit 行為，不是外掛漏測；實機用的是沒有範圍框的 `Site Plan`。
3. 類型名稱用 `族群:類型`，Snowdon 的外牆類型名稱很長，白話句子會跟著變長（可接受，網頁清單會換行）。

## 6. 驗收檢查點（每點可判 PASS／FAIL）

1. `dotnet test MCP.Tests` 0 失敗，且含 `StructureFingerprintTests`（51 項）。
2. `Release.R24`、`Release.R25` 建置 0 錯誤。
3. 在 Revit 2025 模型複本：元件沒動、存檔多次後 `viewsync_open_link` 回 `modelRevisionDiffers=false`（可重跑 `linkwarn_test.py` 的 S2）。
4. 同一份模型移動元件超過 100 mm 後回 `modelRevisionDiffers=true`，且 `structureChanges[0].kind="moved"`、文字含「位置移動了約」。
5. `revit-link.json` 加 `{"warnRules":{"warnMode":"every_save"}}` 後，存過檔就提醒（舊行為）。
6. 使用者的 `Addins\2025`、`Addins\2024` 沒有被這次工作改動（本件沒有部署）。

## 7. 還沒做／限制

- **Revit 2024 沒有實機測**（Alex 規定先測 2025）；R24 只編譯、單元測試過。邊界框與裁剪框 API 在 2024／2025 相同，預期一樣，但**未驗證**。
- 沒有在瀏覽器經真 WebSocket＋配對＋IM 網頁走一次完整流程（這次實機是在 Revit 內直接呼叫 `ExecuteCommand`；IM 端與假外掛的完整流程已用 e2e 測過）。要做這一步需要使用者在場輸入配對碼，建議併入下一次 `imrevitrealverify`。
- 沒有部署外掛、沒有 push、沒有動 main。
- 工作共享（中央檔）、連結模型內的元件沒有測（盤點 #14）：連結模型內的元件在主文件 `GetElement` 找不到，**預期**會被當成 `deleted`（未實測）——這是已知風險，目前網頁端連結都指向主模型元件。
