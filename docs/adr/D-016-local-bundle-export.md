# D-016：功能區新增「匯出版本包（本機）」——免登入輸出 GLB＋參數成 `.imbundle.zip`

> 文件性質：架構決策紀錄（人類與 AI 共用）。日期：2026-12-06。分支 `imrevitexporter`（起點 `imsheetmarks` c1b54a5；派工指定的 `im3dlead2r` 沒有參數匯出程式，所以改用這條線）。
> 對應 Issue Manager：ADR D-1131、規格 `docs/spec/revit-exporter.md`（合約在那邊，本檔只記外掛端的取捨）。編號注意：`docs/camera-manager/adr.zh-TW.md` 有自己的 D-0xx 系列（互不相干）；本檔屬主系列 `docs/adr/D-0NN`，D-015 之後的第一個空號。

**背景**

Alex 2026-12-06 07:07／07:08：Revit 裡按一個鈕，把目前模型匯出成 GLB＋元件參數（imrevitparams 格式）供 Issue Manager 3D 檢視器載入。查證：外掛已有「上傳到 Issue Manager」（D-011／D-012／D-014），其 `BundleExporter` 已能匯出 `model.glb` 與 `params.json`（`im-revit-params/1`，D-012 實機驗證過），但流程綁登入、選專案、階段。網站端另有 `im-export-bundle/1`（`.imbundle.zip`）的匯入與參數面板，沒有任何 Revit 程式會產生這個 zip。

**決策**

1. 新增 `LocalExportCommand`（功能區「Issue Manager」面板第二顆按鈕）＋小對話框 `LocalExportWindow`；不經 MCP、不登入、不連網。
2. 匯出**完全重用** `BundleExporter`（只開 `IncludeModel`、`IncludeDesignOptions`、`IncludeParams`，不帶圖紙與視圖），不複製匯出邏輯；產出的 `model.glb`＋`params.json` 交給新的純邏輯 `LocalBundleWriter` 打包成 `im-export-bundle/1`（manifest 第一個、sha256、contentHash、`source.originOffsetMeters`），不依賴 Revit API，所以能在 `MCP.Tests` 離線測。
3. 設定存 `%APPDATA%\RevitMCP\local-export.json`（`LocalExportSettings`）：專案代碼、版本號格式、最後版本號（依專案代碼分開記）、輸出人、階段、輸出資料夾、勾選項、完成後開資料夾；壞檔回預設。依 Alex 規則「每個欄位屬性可由使用者改」，不寫死。
4. 階段沒有預設（IM D-587）；專案代碼不從檔名猜；`stage` 不指定時 manifest 省略該鍵。
5. 超過網站 400 MB 上限只警告、仍寫檔；取消／失敗不留半成品（暫存資料夾與寫到一半的 zip 都刪）。
6. 圖說 PDF 本版不做（`parts.sheets` 固定 omitted）；`source.modelGuid` 填 null。

**後果／限制**

- Revit 實機**未驗證**：按鈕、對話框、真實 GLB／參數匯出、zip 拖進網站。離線單元測試與「外掛產生的 zip 通過網站自己的驗證程式」（IM 契約測試）已做。
- 對話框是 WPF 程式碼建立（沿用 `UploadWindow` 作法），可在 `MCP.Tests` 建構並檢查控制項狀態，但畫面外觀未在 Revit 內看過。
- `v{n}` 版本號只靠本機記的最後一號，兩台電腦輸出同一專案可能撞號；網站匯入有撞號處理（IM export-bundle.md §4）。

**否決方案**：①直接叫既有 MCP 工具 `export_web_compare`（要開 MCP 服務、參數匯出未實作）；②另寫一套 GLB／參數匯出（重複、要重新實機驗證）；③輸出散檔 GLB＋JSON（網站沒有入口）；④把圖說一起做（延後，IM D-1131）。

## 補記（2026-12-06，返修 imrevitexporterr）

驗收（imrevitexporterv）在 Revit 2025 實機發現三件事，結論如下，決策本身（D-016 的 1～N 條）不變：

1. **R25 建不起來**：net8 的 `System.Drawing` 類型在 `System.Drawing.Common` 套件。決定：csproj 對 `.NETCoreApp` 加 `System.Drawing.Common 8.0.34`（R25／R26）；net48 內建不用加。
2. **對話框本體空白**：本機（Windows 11 build 26300＋Revit 2025.4）外掛開的 WPF 視窗預設繪圖整片空白。實機對照 8 種變體後，決定：外掛自己開的對話框在 `SourceInitialized` 改成該視窗的軟體繪圖（`WpfRenderFix.ForceSoftwareRendering`）。理由：只影響單一視窗、對話框很簡單沒有效能顧慮、失敗時維持預設。**根本原因（預設繪圖為何畫不出來）未查證**，所以這是繞過不是根治；之後若 Windows／Revit 更新修好，這個呼叫可以拿掉。
3. **錯誤訊息與單位**：唯讀資料夾等檔案錯誤的主訊息改全中文並依原因分開，英文系統原因放「詳細資料」可展開區塊；完成畫面大小小於 1 MB 用 KB。

後續（待 Alex 決定）：同樣的軟體繪圖修法是否套用到「上傳到 Issue Manager」視窗（D-011）。
