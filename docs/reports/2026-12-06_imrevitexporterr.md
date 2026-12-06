# 2026-12-06 imrevitexporterr：Revit 外掛「匯出版本包（本機）」返修報告
> 這是外掛 repo 的副本；完整報告與規格回寫在 Issue Manager repo（分支 `imrevitexporter-im`）的同名檔與 `docs/spec/revit-exporter.md` §10。外掛端 commit：`0de915b`（R25 套件）、`2c44329`（對話框軟體繪圖、訊息、單位、測試）。

> 返修建造者：8.ape／sonnet／high。起點：外掛分支 `imrevitexporter`（ccc894b）、IM 分支 `imrevitexporter-im`（209517b6）。驗收者 imrevitexporterv 的結論是 PASS-with-issues，共三個問題＋一個沒驗到的點；本次逐一處理。
> Revit 實機環境：Revit 2025.4，模型複本＝內建範例 `Snowdon Towers Sample Structural.rvt` 複製到 `C:\Temp\imrevitexporterr\`（不碰 NAS／Drive 原檔、沒存原檔、沒輸入任何密碼）。

## 結論（一句話）

四項都處理完：R25 現在原樣建得起來；**對話框空白的原因查出來了（這台電腦上所有外掛開的 WPF 視窗都空白，不只這個對話框），已修好並用實機截圖證明控制項看得到**；唯讀資料夾訊息全中文、小檔顯示 KB；>400 MB 警告用假大小做了單元測試。

## 問題 1（中）：Release.R25 原樣建不起來

- **原因**：net8（Revit 2025／2026）的 `System.Drawing` 類型（`Image`／`Bitmap`／`Graphics`）已拆到 `System.Drawing.Common` 套件，`RevitGltfExportContext` 縮圖貼圖要用。
- **修法**：`MCP/RevitMCP.csproj` 對 `.NETCoreApp`（R25／R26）加 `System.Drawing.Common 8.0.34`；net48（R22–R24）內建不需要。外掛 commit `0de915b`。
- **證據**：`Release.R24`／`Release.R25`／`Release.R26`／`Debug.R25` 全部 0 錯誤；`bin/Release.R25/` 內有 `System.Drawing.Common.dll`；**這份 R25 DLL 在 Revit 2025.4 實機載入、開對話框並完成完整匯出（見下）**。

## 問題 2（中）：對話框本體在 Revit 2025 空白

### 原因（有證據，不是猜的）

1. 用 Revit 內的測試外掛（`C:\Temp\imrevitexporterr\harness`，不進 repo）在**同一個 Revit 行程**開一個只有一個文字、一個輸入框、一個按鈕的最簡單 WPF 視窗：**一樣空白**（`plain_wpf_window_blank.png`）。所以問題不在對話框的排版或樣式。
2. 同一個視窗的內容用 `RenderTargetBitmap` 轉成圖片是正常的（有字、有輸入框、有按鈕）。控制項、排版都存在，只是畫到視窗上那一步沒顯示。
3. 在 Revit 內同時開 8 種變體對照（`render_variants_montage.png`）：

| 變體 | 結果 |
|---|---|
| 預設繪圖 | 空白 |
| 指定 Owner＝Revit 主視窗 | 空白 |
| `WindowStyle=None` | 空白 |
| 延後（`ApplicationIdle`）才給內容 | 空白 |
| 獨立 STA 執行緒＋自己的 Dispatcher | 空白 |
| `NoResize＋SizeToContent`（原對話框的設定） | 空白 |
| 視窗自己的 `CompositionTarget.RenderMode = Default` | 空白 |
| **視窗自己的 `CompositionTarget.RenderMode = SoftwareOnly`** | **看得到** |
| 分層透明視窗（`AllowsTransparency=true`） | 看得到 |

4. 環境：Windows 11 build 26300、Revit 2025.4；`RenderCapability.Tier` 回報 2。系統沒有任何 `Avalon.Graphics` 登錄設定覆蓋。**為什麼這個組合的預設繪圖畫不出來，我沒有查到根本原因（可能是這個 Windows 預覽版與 WPF 繪圖路徑的相容問題），所以修法是繞過，不是修掉根因。**

### 修法

`WpfRenderFix.ForceSoftwareRendering(window)`：在視窗 `SourceInitialized`（HWND 剛建好、第一次繪圖前）把該視窗的 `CompositionTarget.RenderMode` 設成 `SoftwareOnly`。只影響這個視窗；失敗（例外）時維持預設，不會因此打不開。對話框很簡單，軟體繪圖沒有效能顧慮。外掛 commit `2c44329`。

### 實機證明（我自己截的，沒有丟給 Alex 肉眼看）

- 用真正的功能區指令（不是測試用視窗）開出的對話框：`C:\Users\womic\imrevitexporterr_dialog.png`（同檔在 `docs/reports/2026-12-06_imrevitexporterr_images/dialog_fixed_via_ribbon.png`）——所有欄位、核取方塊、按鈕、紅字提示都畫得出來。
- 修前對照：`before_fix_blank.png`（同一個對話框、同一台電腦，本體整片空白）。
- 截圖方式：Win32 `PrintWindow`（含被蓋住的部分）與螢幕截取兩種都做，內容一致。
- 在對話框內實際操作（UI 自動化填值＋按「輸出」）：模型＋參數完整匯出成功，`完成：版本 v1，2.8 MB`（`export_done_2_8MB.png`）。

### 沒做、要注意

- **其他由外掛開的 WPF 視窗（例如「上傳到 Issue Manager」）很可能有同樣問題，本次沒改**，需要 Alex 決定要不要一起套用（見「需 Alex」）。
- 這個空白問題我只在這一台電腦驗證；別台電腦未必會發生，但套用軟體繪圖對它們沒有壞處。

## 問題 3（低）：唯讀資料夾訊息、「0 MB」

- 主訊息全中文，依原因分開說：沒有權限（唯讀）、找不到資料夾（網路磁碟機沒連）、磁碟空間不足、檔案被占用。
- 英文系統原因只放在「**詳細資料**」可展開區塊（預設收合），且不含例外類別名或堆疊。
- 實機證明：用「拒絕寫入」權限的資料夾實測（`readonly_collapsed.png`、`readonly_detail_expanded.png`）：
  主訊息：「輸出失敗：沒有權限寫入「C:\Temp\imrevitexporterr\ro」。這個資料夾可能是唯讀的，或被其他程式、權限設定擋住。請按「瀏覽…」改選一個自己可以寫入的資料夾（例如「文件」底下）。（沒有留下半成品）」；展開「詳細資料」才看到英文的 `Access to the path '…' is denied.`
- 完成畫面大小：不到 1 MB 用 KB、1 MB 以上用 MB。實機只輸出參數時顯示「19 KB」（`export_done_19KB.png`）；完整模型「2.8 MB」。

## 第 8 點：>400 MB 警告

不可能在 Revit 內真的做出 400 MB 的版本包，所以把判斷抽成 `LocalBundleWriter.BuildSizeWarnings(各部分大小, 整包大小)`，單元測試餵假大小驗證：剛好 400 MB 不警告、400 MB＋1 位元組警告（訊息大小不是「0 MB」）、模型 501 MB／參數 51 MB 各一條、三項都超過三條。**實機大模型的警告畫面仍沒驗**（沒有夠大的模型複本）。

## 規格與編號

- 本件沒有新增 D 號：外掛沿用 D-016，IM 沿用 D-1131；規格回寫在 `docs/spec/revit-exporter.md` §5（兩列改寫）與新增 §10。
- 沒有改網站程式、沒有 migration、沒有資料庫變動（IM 只動規格、CHANGELOG 與報告）。
- ALEX RULE：每個欄位屬性都可由使用者編輯——沒有新增固定值；「詳細資料」是唯讀說明區塊，不是欄位。

## 測試

| 項目 | 結果 |
|---|---|
| 外掛 `dotnet test MCP.Tests`（net48） | **862 通過／3 略過／0 失敗**（原 850，新增 12 項：訊息分原因、詳細資料展開與下次執行收合、KB／MB 單位、假大小警告、軟體繪圖套用） |
| 外掛 Release.R24／R25／R26、Debug.R25 | 0 錯誤 |
| IM `npm run test:revitexporter` | 2 通過 |
| IM `vitest run`（全部） | 414 檔／**6224 通過**／253 略過／**0 失敗** |
| 截圖桌機 1280／390 | **不適用**：這次沒有改網站畫面（只改外掛與規格）；網站「版本包」頁的桌機／手機版截圖沿用 imrevitexporterv 的 `imrevitexporterv_desktop.png`（1280×800、scrollHeight=800）與 `imrevitexporterv_mobile390.png`（390×844、scrollHeight=844） |
| 對話框尺寸（實機） | 約 672×524（裝置獨立像素），資料夾訊息展開「詳細資料」後視窗會自動變高 |

## 遵循的畫面規則

只改對話框內的一個可展開區塊與文字：沿用既有的單欄表單、不加左側直色條或卡片；詳細資料用灰字、不蓋住主體；按鈕沿用原尺寸（桌面 Revit 視窗，不套用手機 44 px 觸控規則）。沒有用到 redesign／taste／soft 等行銷頁風格規則（這是 Revit 內的工具視窗，不是網頁），也不適用「手機版」。

## 驗收點（每點可判 PASS／FAIL）

1. `dotnet build MCP/RevitMCP.csproj -c Release.R25` 原樣 0 錯誤，輸出資料夾有 `System.Drawing.Common.dll`。
2. 在 Revit 2025 開「匯出版本包（本機）」：看得到標題說明、所有欄位與按鈕（不是空白）。
3. 填專案代碼、按「輸出」：完成畫面「完成：版本 v1，N MB」；只勾參數時顯示「N KB」，沒有「0 MB」。
4. 輸出資料夾選唯讀（拒絕寫入）的資料夾：主訊息全中文、沒有英文；「詳細資料」預設收合，展開才看到英文原因。
5. `dotnet test MCP.Tests`：0 失敗。
6. 在別台電腦（不是這台 Windows 11 build 26300）開對話框也正常（建議驗收者或 Alex 在另一台確認）。

## 需 Alex

1. 要不要把同樣的軟體繪圖修法套用到「上傳到 Issue Manager」視窗（很可能也是空白）？影響：套用後該視窗在這台電腦才看得到；不套用就維持原樣。我沒有動，因為不在這次交辦範圍。

## 暫存與清理

Revit 已關閉（只停我自己開的 PID）；`REVIT_LOCK` 已刪；測試用 `.addin` 已移除；我產生的 `%APPDATA%\RevitMCP\local-export.json` 已刪；唯讀測試資料夾的拒絕權限已移除。暫存在 `C:\Temp\imrevitexporterr\`（測試外掛、截圖原檔、匯出的 zip）。
