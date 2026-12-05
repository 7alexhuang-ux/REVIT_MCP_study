# imrevitmerge：Revit MCP 整合準備報告（2026-12-06）

> 分支 `imrevitmerge`（起點 `origin/integrate-20261120` = c37fd73，只在本地分身，**沒 push、沒動 main**）。
> 規格先行：本件沒有新增功能或行為，只有一次既有分支的 merge＋實測，所以沒有新增 ADR／spec；merge commit 加 `guard:no-changelog`（CHANGELOG 只補了 im3dlead2r 原本那一段）。

## 1. 一句話結論

**不能把 main 直接快轉到整合分支**：main 有 8 個 commit（含 8 支工具）整合分支沒有，快轉等於把它們丟掉。
兩邊要真的合併，試併有 **26 個衝突檔**（約 8 個是程式、其餘是文件／計數頁）。這件沒有硬解，留給下一件（需 Alex 先決定方向，見 §6）。

## 2. 本件做了什麼（T1）

| 分支 | 狀態 | 處理 |
|---|---|---|
| `im3dlead2r`（farClipMeters，d363cbb） | 未包含、1 commit | **已併入**，merge commit `71d3e43`。唯一衝突是 `CHANGELOG.md`（整檔 LF／CRLF 差異），改取我方並手補該段 6 行 |
| `merge/upstream-2026-10-30` | 已被包含 | 不用併。其中「連線維持 ExclusiveLock 預設改 false」（75365f9）已在整合分支，**預設行為已是 false** |
| `imrevitqafix`／`imrevitqafixv`／`imrevitqafixrv` | 已被包含 | 不用併 |
| `imrevitaddin`／`imrevitaddinjump`／`imrevitaddinjumpv` | 已被包含 | 不用併 |
| `feat/view-graphics-diagnostics`（66b0e1c，9/9 唯讀診斷） | 未包含 | **不併**：試併有 4 檔衝突（`tools-index.html`、`shared.js`、`DOCUMENT_AUDIENCE_INVENTORY.md`、`log/2026-09.md`）且會動工具計數；另外 main 已有自己的 `ViewGraphicsDiagnostics.Appearance/Layers.cs`（整合分支沒有），等 main 與整合合併時一起解較合理 |

若 `imrevitexporter` session 之後要接這條線：請以 `imrevitmerge`（含 farClipMeters、與 `integrate-20261120` 同源）為起點，不要用 main。

## 3. 編譯與測試（T2）

| 項目 | 結果 |
|---|---|
| `Release.R24` | 0 錯誤（4274 警告，皆既有 nullable／API 警告） |
| `Release.R25` | 0 錯誤（4379 警告） |
| `Release.R26` | 0 錯誤（4321 警告） |
| `Release.R22`／`Release.R23` | **有錯誤**：R22 4 個、R23 2 個。`View3D.GetLinkOverrides`、`BuiltInCategory.OST_Toposolid`（Revit 2024 以上才有）、`Document.CreationGUID`，在 `CommandExecutor.WebCompareSection.cs`、`ViewSync/ViewSyncRevitHelpers.cs`。這兩個檔來自整合分支，不在本次 merge 範圍；CLAUDE.md 寫 R22–R26 都要建置，需 Alex 決定 R22／R23 還要不要（§6-3） |
| 單元測試 R24 | 通過 907、失敗 0、略過 2（總計 909），1 分 19 秒 |
| 單元測試 R25 | 通過 907、失敗 0、略過 2（總計 909），1 分 9 秒 |
| 對照 11-18 的 838 | 多 69 項（整地三審修正、farClipMeters 10 項等） |
| `verify-qaqc.ps1 -SkipBuild -SkipDeploy`（UTF-8 主控台，先 `npm ci`＋`npm run build` MCP-Server） | PASS 74／FAIL 0／WARN 3／SKIP 3；WARN 為既有的 3 條隔離清單 |

沒開 Revit，所有結果都是編譯＋單元測試＋文件閘門，**沒有任何實機驗證**（farClipMeters 偏移量相對眼點還是目標點仍未實測）。

## 4. QA/QC 殘項（T3，盤點 #15）

- `SheetsOnlyAttachTests` 寫死帳號：**已不存在**（`216f268` 經 imrevitqafix 已修，且已在整合分支）。
- `shared.js` 聚會報名日期過期：現在 `MEETUP_SIGNUP = { url: "", eventDate: "" }`（已清空，7-17 不再 FAIL）。
- `tools-index descriptions` cp950 誤報：用 UTF-8 主控台跑已無此誤報。
- 結論：**不需要修，沒有新 commit**。盤點 #15 可結案。

## 5. main 與整合分支的差異（T4）

### 5.1 與 fork／upstream 的關係

| 名稱 | 指向 | 最新 |
|---|---|---|
| `origin` | `github.com/7alexhuang-ux/REVIT_MCP_study`（Alex 的 fork） | `origin/main` = fcc63f7（2026-11-20） |
| `upstream` | `github.com/shuotao/REVIT_MCP_study`（原作者） | `upstream/main` = 93365e7（2026-10-23） |

- `upstream/main` **同時被 origin/main 與整合分支包含**（兩邊都 0 個落後），所以不論選哪條，上游都是同步的。
- main 上次同步上游：`d8efd63`（2026-11-01 merge upstream）與 `548a279`（11-20 再同步上游 90 commits）。
- 整合分支與 main 的分叉點：`93365e7`（＝upstream/main 最新）與 `44b3861`（2026-07-04 整地 Phase 4 merge）兩個（criss-cross，所以 git 會警告 multiple merge bases）。

### 5.2 數量

| | main | 整合分支（含 farClipMeters） |
|---|---|---|
| 獨有 commit | 8 | 約 111 |
| 執行時工具數（CLAUDE.md 記載） | 255 | 279 |
| domain SOP | 94 | 100 |
| skills | 61 | 62 |

### 5.3 main 有、整合分支沒有（合併時不能丟）

- 工具：`place_views_on_sheets`、`export_sheets`（圖紙配置與批次匯出，10-12）、`load_family`、`join_elements`、`get_join_status`、`get_site_coordinates`、`get_toposolid_contour_settings`、`get_toposolid_points`（site-elevation 診斷、11-20）。
- 檔案（只在 main）：`site-elevation-tools.ts`、`CommandExecutor.{FamilyLoad,JoinStatus,SheetOutput,SiteElevation}.cs`、`CommandExecutor.ViewGraphicsDiagnostics.{Appearance,Layers}.cs`。
- 另有 smoke-exhaust 與整地的修正（`13dcb49`，內容未逐行比對）。

### 5.4 整合分支有、main 沒有（IM 要用）功能清單

- **Issue Manager 串接**：「上傳到 Issue Manager」外掛端（授權碼＋PKCE 登入、版本包上傳、只傳圖面接既有模型、圖紙版面 sheetLayout）、Revit 跳轉外掛端（4 個唯讀指令、2 顆功能區按鈕、2 個 Claude 指令、`browserPath`）。
- **匯出**：`export_web_compare`（含 sectionBox／camera／連結地形／高面數處理）、`export_named_views`（含 farClipMeters）、`export_view_positions`、`export_family_previews`、設計選項匯出、連結模型分檔 splitLinks、基地範圍線。
- **聯動**：viewsync 第 1 段（網頁直連、配對、4 個指令）、相機管理面板（Camera Manager）＋Key Plan＋8 支相機工具＋網頁版相機管理。
- **整地**：V3（板高程／斜板、逐邊坡率）、方案總覽／檢視器、比較圖紙 C-00c、範圍線貼地、AVF 熱區修正、三審四點修正等（約 45 個 grading commit）。
- **連線**：ExclusiveLock 預設 false（新連線接手）。
- **QA/QC**：qafix 系列修正。
- 其他：走動展示交付包、文件治理與 domain／skill 擴充（計數 100／62）。

### 5.5 試併 main 的衝突（`git merge-tree`，沒真的併）

26 個衝突檔：

- 程式（高風險，需逐段看）：`MCP-Server/src/tools/{grading-tools,index,revit-tools}.ts`、`MCP-Server/package.json`、`MCP/Core/CommandExecutor.cs`、`MCP/Core/Commands/CommandExecutor.ToposolidGrading.cs`、`MCP/Core/Grading/{GradingModels,Polygon2D,RevitToposolidGradingAdapter}.cs`、`scripts/gen-skills-index.py`。
- 機械性（兩邊都留、重算計數即可）：`CLAUDE.md`、`README.md`、`README.zh-TW.md`、`.gitignore`、`docs/BIM_MCP/**`（index、architecture-v2、domain-index、skills-index、tools-index、shared.js、philosophy、personal-llm-wiki）、`DOCUMENT_AUDIENCE_INVENTORY.md`、`log/2026-07／10／11.md`。
- 整地是主要風險：以 `44b3861` 為基準，main 側 4 個 grading commit、整合側 20 個；兩邊對同幾支檔案都改過，要決定哪個行為為準（建議以整合側為準，再逐一確認 main 的 4 個 commit 是否有整合沒有的修正）。

## 6. 建議的併入方式與要 Alex 決定的題

### 建議（我的推薦）

**選項 A：另開一件（imrevitmerge2），在 `imrevitmerge` 分支上把 main 併進來（解那 26 個衝突、補工具計數），驗過編譯／測試／QA/QC 後，main 再「快轉」到這條分支。**
理由：整合分支是較大的那邊，而且 IM 要用的功能全在上面；從它出發把 main 的 8 支工具接進來，最後 main 只是往前走，不需要 force push，也不會有人的歷史被改寫。

### 題目

1. **併入方式**（要 Alex 決定，因為「改 main」是對外動作）：
   - **A（推薦）**：先在整合分支併入 main、解衝突、驗證，再讓 main 快轉。影響：多一件工（約一個 session），但 main 歷史乾淨、沒人被改寫。
   - **B**：在 main 上直接 merge 整合分支。影響：衝突一樣多，但解衝突的結果直接進 main，沒有「先驗後上」的緩衝。
   - **C**：先不動 main，IM 與實機驗證都用整合分支（`imrevitmerge`）。影響：最快、零風險，但 main 繼續落後（缺 IM 全部外掛功能），之後衝突只會更多。
2. **整地以誰為準**：兩邊都改過整地程式。例：main 的 `13dcb49` 與整合分支都改了 `RevitToposolidGradingAdapter.cs`。建議以整合分支為準（它含三審修正與 V3），但 main 那 4 個 commit 要有人逐一確認有沒有整合沒有的修正；也可以請 Alex 指定整地的正本。
3. **Revit 2022／2023（R22／R23）還要不要支援**：目前整合分支在這兩個版本編譯失敗（用了 Revit 2024 以上才有的 API：Toposolid 等）。例：辦公室若還有人用 2023，那要加條件編譯；若都是 2024 以上，就把 R22／R23 從建置清單與 CLAUDE.md 移除。
4. **工具計數**：合併後預期約 279＋8＝287，**這是推測，未查證**；實際以合併後 `registerRevitTools()` 為準，並同步 CLAUDE.md、README、audience inventory 等計數頁。

## 7. 建議驗收檢查點（PASS／FAIL 可判）

1. `git -C C:\dispatch\wt\imrevitmerge log -1 --format=%h` ＝ 本報告 commit，且 `git merge-base --is-ancestor origin/im3dlead2r HEAD` 回 0。
2. `git merge-base --is-ancestor origin/merge/upstream-2026-10-30 HEAD` 與 `…origin/imrevitqafixrv HEAD` 皆回 0。
3. `dotnet build -c Release.R24` 與 `Release.R25` 在 `MCP/` 下 0 錯誤。
4. `dotnet test -c Release.R24` 與 `Release.R25` 在 `MCP.Tests/` 下：失敗 0、通過 907。
5. `scripts\verify-qaqc.ps1 -SkipBuild -SkipDeploy`（UTF-8，MCP-Server 已 build）：FAIL 0。
6. `origin/main` 與 `origin/integrate-20261120` 本件沒被改動（`git rev-parse` 仍是 fcc63f7／c37fd73）。
