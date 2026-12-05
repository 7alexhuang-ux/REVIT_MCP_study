# 報告：功能區「匯出版本包（本機）」（imrevitexporter，D-016，2026-12-06）

> 完整報告（含查證過程、測試結果、截圖、實機驗收點）在 Issue Manager repo：`docs/reports/2026-12-06_imrevitexporter.md`（分支 `imrevitexporter-im`，IM D-1131）。本檔只記外掛端。規格正本：IM `docs/spec/revit-exporter.md`。

## 做了什麼

- 功能區「Issue Manager」面板新增第二顆按鈕「匯出版本包（本機）」：免登入、不連網，把目前模型輸出成 Issue Manager 的 `.imbundle.zip`（`im-export-bundle/1`：`model/model.glb`＋`params/params.json`；圖說 omitted）。
- 程式（都在 `MCP/`）：`Commands/LocalExportCommand.cs`（Revit 指令）、`Core/IssueManager/LocalExportWindow.cs`（WPF 對話框）、`LocalExportRunner.cs`（重用既有 `BundleExporter` 只匯出模型與參數）、`LocalBundleWriter.cs`（打包：manifest 第一個、sha256、contentHash、不覆蓋、不留半成品）、`LocalExportSettings.cs`（`%APPDATA%\RevitMCP\local-export.json`，每個欄位預設值都可改）、`Application.cs`（按鈕）、兩個 csproj（net48 補 `System.IO.Compression` 參考）。
- 測試：`MCP.Tests/IssueManager/LocalExportTests.cs`（24 項，1 項是產生 IM 契約樣本的、要環境變數）＋`LocalExportWindowTests.cs`（7 項）。

## commit

| commit | 內容 |
|---|---|
| `ea7bca7` | `spec:` ADR D-016（單獨先 commit） |
| `aadf1f3` | 實作＋測試＋CHANGELOG／CLAUDE.md／`docs/ISSUE_MANAGER_UPLOAD.md` §10 |
| 本報告所在 commit | 報告（含 CHANGELOG 測試數字更正） |

## 基底與偏離

- 起點是 `imsheetmarks`（c1b54a5），**不是**派工單的 `im3dlead2r`：參數匯出程式只在 `imrevitaddin`→`imsheetmarks` 這條線。`im3dlead2r` 上的 d363cbb（相機 farClip）因此**不在**本分支，合併時要處理。
- `Debug.R25` 建置有既有錯誤（`RevitGltfExportContext.cs` 的 `System.Drawing`），非本案造成；本案程式在 R25 沒有錯誤。`Debug.R24` 建置成功。

## 測試

- `dotnet test MCP.Tests/RevitMCP.Tests.csproj`：**850 通過、2 略過、0 失敗**（含本案 30 通過、1 略過）。
- 產生 IM 契約樣本：`IM_EXPORTER_FIXTURE_DIR=<資料夾>` 後跑 `--filter FullyQualifiedName~Fixture_WrittenWhenEnvVarSet`，IM 的 `tests/fixtures/revit-exporter/sample.imbundle.zip` 就是這樣產生的，並已通過 IM 的 `readZip`／`validateManifest`／`verifyBundle`。

## 未驗證（Revit 實機）

按鈕、對話框外觀、真實 GLB／參數匯出、zip 拖進網站。驗收點 10 條見 IM 報告 §7。
