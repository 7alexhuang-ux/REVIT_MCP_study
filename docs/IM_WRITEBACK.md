# IM 回寫 Revit（外掛端）：保護檢查與純函式 AC-P

> 文件性質：功能規格（人類與 AI 共用）。建立日期：2026-12-13。分支 `imrevitnext1213`。
> 來源：Issue Manager（IM）repo `docs/spec/revit-writeback.md`（§3.4 註解標記區塊、§5 資料流、§7.3 衝突、§8 保護 G1～G9、§12.2 錯誤碼、§14 AC-P）；IM 端純計算核心 `src/lib/revit-writeback.ts`（`writebackValueHash`，分支 `imrevitnext1212`）。
> 本檔只寫**外掛端、不需要 Revit 就能單元測試**的純函式。本件**不做**：功能區按鈕、預覽視窗、共用參數建立與綁定、Extensible Storage 讀寫、`TransactionGroup` 寫入、登入與 HTTP、建立複本流程（都要 Revit 實機，屬 AC-R，見 IM 規格 §14）。
> 與 IM 規格衝突時：欄位／錯誤碼／雜湊演算法以 IM 為準；本檔補的是 IM 規格沒寫死的細節（見「決定」）。

## 1. 為什麼先做這些

IM 規格 §8 說「保護比功能本身重要」：**不是判斷這像不像複本，而是這個檔必須被明確登記成複本才允許寫**。這些保護全是純邏輯（輸入是外掛從 Revit 讀出的幾個事實，輸出是「通過／不通過＋錯誤碼＋白話」），所以可以在沒有 Revit 的情況下用單元測試鎖死，之後實機層只負責「把事實讀出來餵進來」，讀錯與判錯分得開。

## 2. 範圍與檔案

| 純函式 | 檔案 | 對應 IM 規格 |
|---|---|---|
| 複本保護檢查 G1～G5 | `MCP/Core/Writeback/CopyGuard.cs` | §8.2 |
| 錯誤碼與白話文字 | `MCP/Core/Writeback/WritebackErrorCodes.cs` | §12.2 |
| 寫入白名單（G8）與參數名稱清理 | `MCP/Core/Writeback/ParamPolicy.cs` | §3.1、§8.2 G8、§6 |
| 寫入值雜湊（＝`IM_寫回指紋`） | `MCP/Core/Writeback/WritebackHasher.cs` | §3.1 `fingerprint`、§7.3 |
| 比對（現值 vs manifest → 寫入／不變／衝突…） | `MCP/Core/Writeback/WritebackComparer.cs` | §5 步驟 3、§7.1、§7.3 |
| 註解標記區塊 插入／替換／清除 | `MCP/Core/Writeback/CommentsBlock.cs` | §3.4 |
| 分批（500） | `MCP/Core/Writeback/WritebackBatcher.cs` | §5 步驟 5 |
| 測試 | `MCP.Tests/Writeback/*Tests.cs`（加進 `RevitMCP.Tests.csproj`） | §14 AC-P |

全部放 `RevitMCP.Core.Writeback` 命名空間；不依賴 Revit API、不做 I/O、不讀時鐘（需要時間的由呼叫端傳入），與既有 `ViewSyncSecurity` 同風格。

## 3. 保護檢查（G1～G5）合約

輸入 `CopyGuardInput`（呼叫端把 Revit／設定／登入狀態讀成純資料）：

| 欄位 | 意義 |
|---|---|
| `HasDocument` | 有作用中文件 |
| `IsReadOnly`、`IsWorkshared`、`IsDetached`、`FilePath` | 取自 `Document` |
| `Marker` | Extensible Storage 標記（`CopyId`、`OriginalModelGuid`）；沒有標記＝`null` |
| `RegisteredCopies` | 登入的 IM 專案內已登記的複本（`CopyId`、`Revoked`）；呼叫端取自伺服器 |
| `ProjectModelGuids` | 這個 IM 專案對應的模型 GUID 集合（含別名） |
| `ManifestProjectId`／`LoginProjectId` | manifest 回的專案與登入專案；manifest 還沒領時 `ManifestProjectId=null`＝先不比 |
| `CopyFolder` | 使用者設定的複本資料夾；空＝G5 不啟用 |

判定順序（**第一個不過就是 `Code`**，同時回報所有不過的項目 `FailedChecks` 供預覽視窗／稽核使用）：

0. `document_none`：沒有作用中文件。
1. **G1**：沒有標記 → `not_a_copy`；有標記但 `CopyId` 不在登記清單 → `copy_unregistered`；在清單但已撤銷 → `copy_revoked`。`CopyId` 比對不分大小寫（UUID 文字寫法不同不算不同）。
2. **G2**：`IsWorkshared && !IsDetached` → `workshared_attached`。（非工作共用檔一律過；`IsDetached` 在 R24／R25／R26 的語意是 IM 規格 §17 R3 的實機待驗，**不在本件判斷**，由呼叫端決定怎麼把它讀成布林。）
3. **G3**：`IsReadOnly` → `document_read_only`。
4. **G4**：標記的 `OriginalModelGuid` 不在 `ProjectModelGuids`（不分大小寫、去花括號）→ `copy_project_mismatch`；`ManifestProjectId` 有值且 ≠ `LoginProjectId` → `copy_project_mismatch`。
5. **G5**（只有 `CopyFolder` 非空才檢查）：`FilePath` 必須在 `CopyFolder` 底下（路徑分隔符邊界比對、不分大小寫、兩邊 `/` `\` 視為同一、`..` 與 `.` 先正規化）；`FilePath` 空或不是絕對路徑 → 不過；否則 `copy_outside_folder`。

不屬於本函式的（外掛實機層／伺服器）：G6 預覽確認、G7 伺服器驗證、G9 瀏覽器只能「請開始」。G8 見 §4。

**這些保護沒有「關閉」選項**：`CopyGuard.Evaluate` 沒有任何旁路參數；G5 的「啟用」只取決於使用者是否設了資料夾（IM 規格 §10 允許的設定）。

## 4. 寫入白名單與參數名稱

- `ParamPolicy.IsWriteAllowed(name, commentsMirrorEnabled)`：只有 ①名稱以 `IM_` 開頭、長度大於 3、且清理後不變（沒有禁用字元）的參數；②內建「註解」參數（`BuiltInCommentsParamName`＝`註解`；實機層應用 `BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS` 而不是名稱查找，這裡的名稱僅供比對與測試），**且** `commentsMirrorEnabled` 為真。其餘一律不通過，錯誤碼 `param_not_allowed`。`Check` 版本回傳碼＋白話。
- `ParamPolicy.SanitizeName(raw, maxLen=60)`：Revit 參數名禁用字元（`\ : { } [ ] | ; < > ? ` ~`，以及控制字元）換成底線，頭尾空白去掉、連續空白壓成一個；結果空字串回 `null`；超過 `maxLen` 截斷（以 UTF-16 單位，不拆代理對）。**禁用字元清單依 Revit 公開行為與參數名稱 UI 提示整理，未對 R24／R25／R26 逐版實機驗證**（併入 IM 規格 §17 R6 一起驗）。
- IM 端 `PARAM_NAME_MAX`＝60，與此一致。

## 5. 寫入值雜湊（`IM_寫回指紋`）

IM 端 `writebackValueHash(action, values)`＝`sha256(JSON.stringify([action, entries]))` 取前 16 個十六進位字元；`entries` 為排除 `fingerprint` 後依鍵（UTF-16 碼元序）排序的 `[key, value]` 陣列。外掛端要能**逐位元組重現**同一個字串，否則衝突偵測永遠誤判。

- `WritebackHasher.Hash(action, values)`：自己序列化成 JS `JSON.stringify` 相容文字——字串只轉義 `"`、`\`、`\b \f \n \r \t`、其餘 < 0x20 用 `\u00xx`（小寫十六進位），**非 ASCII 原樣輸出**（含 U+2028／U+2029，與 ES2019 `JSON.stringify` 一致），UTF-8 編碼後雜湊；數字：整數輸出十進位、非整數輸出 `R` 往返格式（不加指數記號時與 JS 一致，**IM 實際只送整數 `count`**）。
- 黃金測試：用 IM 端 `writebackValueHash` 實際算出的值做固定向量（見測試檔註解的產生方式），含中文、換行、引號、整數；不是自己算自己比。

## 6. 比對函式

`WritebackComparer.Compare(item, current, policy)` → `CompareResult { Kind, Reason, Conflict, OldValues }`

| 情況（`action=write`） | `Kind` |
|---|---|
| 目前所有欄位值都等於要寫的值，且指紋＝`valueHash` | `Unchanged` |
| 值都相等但指紋空／不同 | `Write`（只補指紋）`Reason=fingerprint_refresh` |
| 值不同，指紋空，且目前欄位都是空 | `Write`（第一次） |
| 值不同，指紋空，但目前欄位有值（沒登記過、人手填的） | 衝突 |
| 值不同，指紋有值，以目前欄位重算的雜湊＝指紋（IM 寫的、只是過時） | `Write` |
| 值不同，指紋有值，重算雜湊≠指紋（被人手改過） | 衝突 |

衝突依 `policy`（`overwrite`／`skip`／`ask`，IM §7.3，預設 `overwrite`）：`overwrite`→`Write`＋`Conflict=true`＋`OldValues`（報告列舊值）；`skip`→`SkipConflict`；`ask`→`NeedsDecision`。

`action=clear`（IM §7.1「只清我們寫過的」）：指紋空且欄位都空 → `Unchanged`；指紋空但欄位有值（不是我們寫的）→ `SkipNotOurs`（**不碰**）；指紋有值 → `Clear`。

字串比對一律**精確比對**（不 trim、不換正規化形式），因為 Revit 讀回與寫入的就是同一串；數字欄（`count`）以十進位字串比。

**決定與已知限制**：①重算雜湊用的是「這次 manifest 涉及的欄位集合」，若上次與這次啟用的欄位不同（例如中間把標題關了），會被判衝突；預設政策 `overwrite` 下結果是正確覆蓋並在報告多列一筆，無資料損失。②`clear` 不做手改偵測（沒有要寫的欄位集合可重算）。

## 7. 註解標記區塊（§3.4）

`CommentsBlock`（`open`、`close` 預設 `【IM】`／`【/IM】`，可由設定傳入；兩者不可為空、不可相等）：

- `Apply(original, content, open, close)`：區塊內容為 `open + content + close`。原文字（含多行）保留不動；已有區塊就只換區塊內容；沒有就接在原文字後面並在前面加一個 `\n`；原文字為 `null`／空字串 → 只有區塊本身；**原文字尾端若是孤立的 `\r`（`\r` 後面沒有 `\n`），分隔改用 `\r\n`**（否則加入的 `\n` 會與原文 `\r` 組成 CRLF，被 `Remove` 一併刪掉，原字元遺失；驗證者 B3，imrevitnext1213r2），所以 `Remove(Apply("原註解\r"))`＝`"原註解\r"`、`Remove(Apply("\r"))`＝`"\r"`；**只有空白字元的原文字照一般原文字處理（保留，再接 `\n` 與區塊）**，不得丟棄（驗證者 B2）。
- 重複標記：保留**第一個**並更新，其餘區塊刪除（連同其前面緊鄰的一個換行）；內容裡若含 `open`／`close` 字樣先移除，避免寫出破壞結構的標記。
- 未配對（只有 `open` 沒有 `close`）視為沒有區塊：照「沒有」處理（尾端接新區塊），不去猜；原文裡未配對的 `open` 文字一字不動。配對規則：取第一個 `close` 之前**最後一個** `open` 當區塊開頭（途中再次出現的 `open` 表示前面那個是未配對原文），所以連續 `Apply` 不會吞掉未配對原文，`Remove(Apply(x))` 還原 `x`（驗證者 B1，imrevitnext1213r1）。
- `Remove(original, open, close)`：刪除所有區塊與其前面緊鄰的一個換行（`\n` 或 `\r\n`）；若區塊在最前面，改刪其後的一個換行；區塊外的文字一字不動。`Apply` 後再 `Remove` 回到原文字（原文字不含標記時）。
- `Extract` 回第一個區塊的內容（供比對現值）；沒有回 `null`。
- 冪等：`Apply(Apply(x,c),c) == Apply(x,c)`。

## 8. 分批

`WritebackBatcher.Split(items, size=500)`：保持順序、最後一批可小於 `size`、空輸入回空清單、`size<=0` 丟 `ArgumentOutOfRangeException`。每批一個 `Transaction`（IM §5 步驟 5）由實機層做，這裡只管切法。

## 9. 驗收（AC-P，本件範圍）

1. G1～G5 全組合表（5 項二元條件 32 組＋G1 三種子狀態），每組斷言第一個失敗碼與 `FailedChecks` 集合。
2. 白名單：`IM_` 欄位通過；非 `IM_`、`IM_` 空尾、含禁用字元、大小寫不同（`im_`）、類型參數名、幾何參數名一律拒絕；「註解」只在鏡像開啟時通過。
3. 雜湊：與 IM 端黃金向量逐字相同；鍵順序不影響；排除 `fingerprint`；`write` 與 `clear` 不同。
4. 比對：§6 表每一列至少一個測試；冪等（把「寫入結果」當現值再比一次必為 `Unchanged`）。
5. 註解區塊：插入／替換／清除／原文字保留／多行／CRLF／重複／未配對／冪等／自訂標記符號。
6. 分批：0、1、499、500、501、1000、1001 筆。
7. 參數名稱清理：每個禁用字元、空白、全禁用字元、長度截斷、代理對不拆。
8. `dotnet test MCP.Tests` 新增測試全過；與起點（`origin/main` 0c320ba）對照，既有失敗數不增加。
9. 本件**未在 Revit 實機驗證**（AC-R 全部未做）。

## 10. 需 Alex 決定

無阻擋項。IM 規格 Q1～Q5（寫到哪、何時寫、結案、複本來源、外部版）影響的是**預設設定值**，不影響這些純函式的合約；註解鏡像（Q1）預設關，白名單對應「關時拒絕寫入『註解』」。

## 11. 實作進度補記（2026-12-13，imrevitnext1213）

- 已實作 §2 表內全部純函式（`MCP/Core/Writeback/*.cs`，7 個檔）與 `MCP.Tests/Writeback/*Tests.cs`（6 個檔，144 項）；全專案 `dotnet test MCP.Tests` 1051 通過／0 失敗／2 略過（起點 `origin/main` 0c320ba 為 907 通過／0 失敗／2 略過，差 144＝本件新增）；`dotnet build -c Release.R24 MCP/RevitMCP.csproj` 0 錯誤。Release.R25／R26 未建置。
- 雜湊與 IM 端黃金向量一致（5 組，含中文、換行、引號、反斜線、控制字元、U+2028、emoji、整數）。
- 與本檔 §3～§8 的小差異（實作時決定）：①無標記時 G4 也一併不過（沒有 `OriginalModelGuid` 可對），`FailedChecks` 因此會同時含 `not_a_copy` 與 `copy_project_mismatch`；第一個碼仍是 `not_a_copy`。②G5 的資料夾若不是絕對路徑（或含越過根目錄的 `..`）視為不過。③`ValueToString` 對整數與 `3.0` 都輸出 `3`。
- 未做（要 Revit 實機，屬 AC-R）：功能區按鈕、預覽視窗、共用參數建立與綁定、Extensible Storage 標記讀寫、`TransactionGroup` 寫入、登入與 HTTP、建立複本流程、`viewsync_writeback_open` 指令與錯誤碼接線。**未在 Revit 實機驗證。**
- 參數名禁用字元清單未對 R24／R25／R26 逐版驗證（§4）。
