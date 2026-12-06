# imrevitmerge2 報告（2026-12-06）

分支 `imrevitmerge2`（起點 `imrevitmerge`＝整合分支 + im3dlead2r）。分身 `C:\dispatch\wt\imrevitmerge2`。**未 push、未動 main。** 沒開 Revit，所有結果只含編譯、單元測試、QA/QC，不含實機驗證。

規格：決策 **D-048**（`docs/adr/D-048-merge-main-into-integration-and-drop-r22-r23.md`），spec commit `08ebb92`。取號依據：已掃全部本機／遠端分支的 `docs/adr/`，最大 D-019（imrevitperf）、D-016（imrevitexporter）、D-018（imrevitlinkwarn）已占用，D-013／D-017 雖空仍避開，取 D-048。

## commit

| commit | 內容 |
|---|---|
| `262136a` | `origin/main` 併入（26 衝突解畢＋R24.0 相容移植） |
| `08ebb92` | `spec:` D-048、SPEC.md 指向列、本報告占位 |
| `97b3a34` | 建置清單與文件移除 Revit 2022／2023；csproj 補回 `REVIT2022/2023_OR_GREATER`；CHANGELOG |
| （本報告 commit） | 報告定稿 |

`git merge-base --is-ancestor origin/main imrevitmerge2` ＝ 成立（main 可快轉）。`origin/main` 仍是 `fcc63f7`。

## 26 個衝突檔逐檔怎麼解

| 檔案 | 怎麼解 | 理由 |
|---|---|---|
| `MCP/Core/Grading/GradingModels.cs` | 整檔採整合分支 | main 的 `InnerLoops`／`AllLoops` 與整合分支的 `Holes`／`HoleLoops`／`OriginalOuterLoop` 是同一功能的兩種實作，整合分支經三輪審查退件 |
| `MCP/Core/Grading/Polygon2D.cs` | 採整合分支 | main 的 `ContainsWithHoles`／`LiesWithin` 整合分支已有等價的洞判斷；整合分支獨有函式更多 |
| `MCP/Core/Grading/RevitToposolidGradingAdapter.cs` | 採整合分支＋移植 R24.0 相容（見下節） | 20 個衝突區塊，兩邊各自重寫同一段 |
| `MCP/Core/Commands/CommandExecutor.ToposolidGrading.cs` | 採整合分支 | main 側為空；main 的 `adapter.Warnings` 介面整合分支不用（改傳 `warnings` 集合） |
| `MCP/Core/CommandExecutor.cs` | 3 區塊：加入 `get_site_coordinates`；加入 `get_toposolid_contour_settings`／`get_toposolid_points`；走動展示等 case 保留。梁穿孔與 `align_structural_framing` 整合分支已有，不重複 | 逐一核對 `case` 計數，無重複、無遺漏 |
| `MCP-Server/package.json` | 採整合分支（`test` 腳本多跑 `build/*.test.js` 與 `tools/*.test.mjs`） | main 的 `test` 是子集 |
| `MCP-Server/src/tools/grading-tools.ts` | 採整合分支 | main 的描述文字多寫了「折面／曲面」細節，未逐項對證，不照抄；坵塊法三個工具只在整合分支 |
| `MCP-Server/src/tools/index.ts` | 兩個 import 都留（`revitLinkTools`、`siteElevationTools`） | 註冊清單自動合併已含兩者 |
| `MCP-Server/src/tools/revit-tools.ts` | 採整合分支 | main 版在 `registerRevitTools` 重複加 `gradingTools`（index.ts 已在 profile 內）；`SLOW_COMMANDS` 加 `grade_toposolid_to_floors` 已自動併入 |
| `.gitignore` | 採整合分支（多出測試產物、agent 目錄） | main 側空 |
| `CLAUDE.md`／`README.md`／`README.zh-TW.md`／`docs/DOCUMENT_AUDIENCE_INVENTORY.md` | 計數表採整合分支後，改成實測值 287／100／62 | 計數照原始碼，不照抄任一邊 |
| `docs/BIM_MCP/index.html`／`reference/architecture-v2.html`／`domain-index.html`／`personal-llm-wiki.html`／`philosophy-22-propositions.html`／`shared.js` | 採整合分支後全部改成 287（domain-index 內遺留的舊「61 個 skill／239 個 tool」一併改 62／287） | 純計數衝突 |
| `docs/BIM_MCP/reference/tools-index.html`／`skills-index.html`／`scripts/gen-skills-index.py` | 採整合分支後由 `gen-tools-index.py`／`gen-skills-index.py` 重產；`--check` 兩者皆一致 | 生成頁禁止手改 |
| `log/2026-07.md`／`log/2026-10.md` | 兩邊都留 | 只加不改的流水帳 |
| `log/2026-11.md`（add/add） | 兩邊都留，main 的標題搬回檔首 | 同上 |

## main 那 4 組整地改動逐一（移植／不需要／理由）

| # | main 的改動 | 結論 | 理由 |
|---|---|---|---|
| 1 | `13dcb49` 整地：樓板開口不計入投影、多板重疊取最低板底、重疊列入 Warnings | **不需要** | 整合分支 `7f4643b`（洞不屬該板、多板重疊取最低、多朝下面）、`82e954e`（洞緣內推）已有對應；整合分支還多了洞緣內推、格網索引等修正 |
| 2 | `13dcb49` 整地：板底高程落差處加一排內縮控制點（階差帶）、多面／曲面板底三角化 | **不需要** | 整合分支 `38974b8`（階差環）、`e42c689`（彎曲板底內部加密與板緣補點，`SurfaceDensifier`）是另一套已審查的做法；兩套並存會重複加點 |
| 3 | `13dcb49` Revit 2024.0 相容：`SlabShapeEditor.AddPoints` 不存在→逐點 `DrawPoint`；`SlabShapeVertex.IsValidObject` 不存在 | **移植** | csproj 已把 R24 釘在 2024.0.0 基準（併入後生效），整合分支直呼 `AddPoints` 在 2024.0 會 `MissingMethodException`。已在 `AddPoints` 兩處加 `#if REVIT2025_OR_GREATER` 並新增 `IsUsableVertex` 取代 4 處 `IsValidObject` |
| 4 | `fcc63f7` 併入 fork/main（整地 Phase 3/4）＋ R24/R26 相容補丁 | **不需要** | Phase 1–4 整地（`0f9b00a` 等）已是整合分支祖先；R24/R26 相容補丁的實質內容就是第 3 項 |
| 附 | `13dcb49` `revit-tools.ts` `SLOW_COMMANDS` 加 `grade_toposolid_to_floors`（120 秒逾時） | 已自動併入 | 無衝突 |

## 工具數核對

| | 數量 | 來源 |
|---|---:|---|
| main（`origin/main`） | 255 | main 的 CLAUDE.md 計數表；main 的 `build` 資料夾過舊，沒用它實測 |
| 整合分支（`imrevitmerge`） | 279 | `registerRevitTools()` 實測（imrevitmerge 的 build） |
| main 獨有 | 8 | place_views_on_sheets、export_sheets、load_family、join_elements、get_join_status、get_site_coordinates、get_toposolid_contour_settings、get_toposolid_points |
| **併入後** | **287** | `registerRevitTools()` 實測，無重名、整合分支 279 個全在、8 支全在 |

`unjoin_wall_joins` 在兩邊都已從 registry 移除（相容 shim 只留 C# 命令），不是遺漏。domain 100、skills 62（檔案實數）。

## Revit 2022／2023（Q3）

- 建置清單（`Debug/Release.R22/R23`）、README／README.zh-TW、CLAUDE.md、`install-addon.ps1`／`setup.ps1`／`verify-installation.ps1`／`verify-qaqc.ps1`／`preflight-check.ps1`、`scripts/README.md`、`PROJECT_INTRO.md` 同步移除；README 註明「2022／2023 已停止支援，需要時可恢復」。沒加條件編譯。
- **一個坑（已處理）**：Nice3point SDK 依 `Configurations` 裡最舊的版本產生 `REVIT2022_OR_GREATER`／`REVIT2023_OR_GREATER`。R22／R23 移除後這兩個符號消失，原始碼 3 處 `#if REVIT2023_OR_GREATER`（Tags／ViewFilter／WallType）全走舊分支，R26 直接 8 個編譯錯誤、R24／R25 會悄悄用舊 API。解法：csproj 明確 `DefineConstants` 補回兩個符號（用 `-v:d` 看 csc 實際 `/define` 驗證）。日後若恢復 R22／R23，要拿掉這行。
- `tests/` 底下測試小程式（console exe）原本固定 R23＋2023 API 套件，改為 R24＋2024.0.0；`SocketOrigin` 編譯 0 錯誤，**未執行**（會開真的 HttpListener，怕占到別人的 8964 埠）。

## `feat/view-graphics-diagnostics`（66b0e1c）

**不併入。** 試併（已 abort）：16 個衝突，其中 `CommandExecutor.ViewGraphicsDiagnostics.cs` 是 add/add。`get_view_graphics_diagnostics` 這個工具與同名的 C# 方法，main 與整合分支都已經有（`f21ee13` 收編相機管理時帶進來，`13dcb49` 再擴充 Appearance／Layers 兩個檔），該分支是 9/9 的較早、較小版本；併入工具數 +0，只會製造重複定義。建議該分支標記已被取代。

## 編譯與測試

| 項目 | 結果 |
|---|---|
| `dotnet build -c Release.R24／R25／R26`（MCP） | 三組態 0 錯誤（併入後、移除 R22/R23 後各跑一次，最後一次在 csproj 補符號之後） |
| `dotnet test -c Release.R24`（MCP.Tests） | 通過 907／失敗 0／略過 2（總 909） |
| `dotnet test -c Release.R25` | 通過 907／失敗 0／略過 2（總 909） |
| `npm test`（MCP-Server） | 兩批：38／38 與 70／70 全過 |
| `verify-qaqc.ps1 -SkipBuild -SkipDeploy`（UTF-8） | PASS 73／**FAIL 0**／WARN 3／SKIP 3（PASS 比併入時少 1 是因為移除了「Release.R22 config」那一項檢查；WARN 3 與併入當下相同：兩個 readOnly 例外＋`check_sanitary_fixture_requirements` 隔離名單） |
| `gen-tools-index.py --check`／`gen-skills-index.py --check` | 一致 |

## 沒做、限制

- 沒開 Revit：整地的 2024.0 相容寫法（逐點 `DrawPoint`）、`farClipMeters` 偏移基準都**沒有實機驗證**。
- 沒跑 R22／R23 建置（已移除）。
- 沒 push；`main` 快轉由派工者在驗收通過後做（`git merge --ff-only imrevitmerge2` 即可，因為 origin/main 是祖先）。

## 建議驗收檢查點

1. `git merge-base --is-ancestor origin/main imrevitmerge2` 回 0。
2. `MCP/` 下 `dotnet build -c Release.R24`／`R25`／`R26` 皆 0 錯誤。
3. `MCP.Tests/` 下 `dotnet test -c Release.R24`／`R25`：失敗 0、通過 907。
4. `verify-qaqc.ps1 -SkipBuild -SkipDeploy`（UTF-8）FAIL 0。
5. `registerRevitTools()` 工具數 287；清單含 main 獨有 8 支，整合分支 279 支無缺。
6. `grep -rn "Release.R22\|Release.R23"` 在 csproj／README／scripts 無殘留；`REVIT2023_OR_GREATER` 在 R24／R26 編譯時為定義狀態。
7. `origin/main` 仍是 `fcc63f7`、沒被動過。
