# imrevitlink（外掛端）報告：反向入口按鈕「開啟 IM 議題」

> 日期：2026-12-06。分支 `imrevitlink`（起點 `origin/main` 0c320ba）。IM 端報告在 issue-manager 分支 `imrevitlink-im` 的 `docs/reports/2026-12-06_imrevitlink.md`（決策 D-1140、migration 0186）。
> ADR 編號 **D-049**（掃本 repo 全部本機／遠端分支與 `C:\dispatch\wt` 分身：最大 D-048、imrevitlinkwarn 用 D-055；D-049～D-054 無人使用）。

## 1. 盤點（已做／缺口）

外掛端早已有：`viewsync_open_link`（IM→Revit 跳轉、選取並縮放）、`viewsync_get_selection`／`capture_view`／`draft_take`、功能區「在 IM 建立議題」「這個元素有哪些議題」、MCP 工具 `open_issue_draft`／`open_element_issues`。缺口只有兩個：①反向按鈕名稱不是 Alex 說的「開啟 IM 議題」、也沒說明「一個直接開、多個列清單」；②按鈕文字寫死在程式，違反 ALEX 規則。議題數量的判斷放網頁端（外掛不知道議題資料也不該持有庫的憑證）。

## 2. 做了什麼

- 按鈕預設文字「這個元素有哪些議題」→「開啟 IM 議題」，提示寫明行為；MCP 工具 `open_element_issues` 名稱不變、描述補同樣說明（相容既有對話）。
- `revit-link.json` 新增 `createButtonText`、`lookupButtonText`（1–20 字、可用 `\n` 換行，壞值退回預設）；功能區啟動時讀取，改檔後重開 Revit 生效。
- 規格 [REVIT_LINK.md §9](../REVIT_LINK.md)、[ADR D-049](../adr/D-049-lookup-button-rename-editable.md)、CHANGELOG、`tools-index.html` 重產。

## 3. commit

| commit | 內容 |
|---|---|
| 3f836c1 | `spec:` §9＋ADR D-049（先於程式） |
| 280b403 | `feat:` 按鈕改名與設定、測試、CHANGELOG、tools-index |
| （本報告 commit） | 報告 |

## 4. 測試數字

| 項目 | 結果 |
|---|---|
| `dotnet test MCP.Tests -c Release.R24` | 通過 910／失敗 0／略過 2（總 912；新增 3 項 `ButtonText_*`） |
| `dotnet test MCP.Tests -c Release.R25` | 通過 910／失敗 0／略過 2（總 912） |
| `dotnet build MCP\RevitMCP.csproj -c Release.R24` | 0 錯誤（4378 警告，既有） |
| `dotnet build … -c Release.R25` | 0 錯誤（4491 警告，既有） |
| `MCP-Server` `npm run build` | 成功；`gen-tools-index.py --check` 與 registry 一致 |
| `verify-qaqc.ps1 -SkipBuild -SkipDeploy` | PASS 72／FAIL 1／WARN 4／SKIP 3。唯一 FAIL＝「tools-index descriptions: runtime descriptions readable」；**把我改的描述還原後同樣 FAIL**（已實測），判斷為本機環境既有問題（`Get-ToolDescriptions` 讀不到描述圖），非本件造成，原因未查 |

## 5. 驗收要點

1. 離線：`RevitLinkSettingsTests` 的 `ButtonText_DefaultsAndLookupSaysOpenImIssue`、`ButtonText_FileValuesApplied_IncludingNewline`、`ButtonText_BadValuesFallBackToDefaults` 通過。
2. 唯讀不變：本件沒碰 `Transaction`／`viewsync_create_view`／`viewsync_apply_temp`（原唯讀掃描測試仍通過）。
3. 外部夥伴與業主：外掛端不分身分、識別碼只經本機；IM 端查詢層與頁面權限見 IM 報告。
4. 反向流程的網頁端（單一議題直接開、清單、高亮）用假外掛 e2e 驗證，見 IM 報告第 4、5 節。

## 6. 沒做實機

**沒有 Revit 實機驗證。** 原因：`C:\dispatch\REVIT_LOCK.txt` 被 `imrevitexporterr`（2026-12-06 09:51）占用，Revit 正開著；功能區按鈕改名要部署新 DLL 並重開 Revit，不能動別人正在用的 Revit，也不改使用者已安裝的外掛。待實機項（Revit 2025，只開 C:\Temp 下的模型複本）：①功能區顯示「開啟 IM 議題」；②選一個有議題的元件按下去→瀏覽器倒數後開議題頁並框出連結；③選兩個各有議題的元件→顯示清單；④改 `revit-link.json` 的按鈕文字重開 Revit 後生效。

## 7. 需 Alex

見 IM 報告第 9 節（選到元件要不要自動帶出議題：A 維持按按鈕／B 面板徽章／C 自動開瀏覽器，建議 A）。
