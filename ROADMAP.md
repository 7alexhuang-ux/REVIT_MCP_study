# Roadmap

> 建立於 2026-09-21。本檔記錄**接下來要做什麼、為什麼是這個順序、卡在誰身上**。
> 已完成的內容看 [CHANGELOG.md](CHANGELOG.md)，決策理由看 [docs/ADR.md](docs/ADR.md)，方法看 `domain/*.md`。
> 狀態標記：🔴 阻塞／🟡 進行中／⏳ 等外部／⚪ 未開始／✅ 完成

---

## 現況快照（2026-09-21）

| 項目 | 數值 | 來源 |
|---|---:|---|
| Runtime MCP tools | 103 | `registerRevitTools()` |
| Domain SOP files | 50 | `domain/*.md` ＋ `domain/references/*.md` |
| Claude skills | 23 | `.claude/skills/*/SKILL.md` |
| 支援 Revit 版本 | 2024–2026（2022/2023 已停止支援，可恢復，見 ADR D-048） | `Release.R24` ~ `Release.R26` |

**⚠️ 版本控制狀態異常，這是目前最高優先的風險：**

- 目前分支 `grading-workflow-v2` 停在 **2026-07-09**
- `main` 在 **2026-08-17**，領先本分支 **192 個 commit**
- 本分支領先 main **42 個 commit**
- 工作目錄 **100 個檔案未提交**（整地 Ribbon UI ＋ 走動展示 7 個工具全部在這裡）
- tag `v1.6.0`（2026-07-31）在 main 上

也就是說：**這兩個半月的成果只存在於一台機器的工作目錄裡，沒有任何備援。**

> **2026-10-02 更新**：未提交檔案增為 117 個；實際對外暴露的工具是 127 個而非上表的 103 個。細節與整地／坵塊的待檢討清單見 [R-07](#r-07--整地--坵塊待檢討清單2026-10-02-盤點)。

---

## R-01 🔴 收斂分支分歧與提交待處理成果

**為什麼最優先**：100 個未提交檔案代表兩個半月的工作沒有備援，硬碟故障或誤操作即全失。而且分支落後 192 個 commit，拖越久整併成本越高。

**卡在**：需要使用者決定整併策略——這牽涉取捨，不是技術對錯，AI 不該自行拍板。此外本機 `git_commit_guard.py` hook 會擋掉未指定路徑的 commit（防多 session 共用暫存區混入），批次提交需有意識地分組。

**建議做法**：
1. 先把未提交成果**分組提交**到現有分支（整地 UI 一組、走動展示一組、文件一組），不要一次 `git add -A`。
2. 再處理與 main 的分歧（rebase 或 merge，視 42 個 commit 的性質決定）。
3. 補打 tag，並把 [CHANGELOG.md](CHANGELOG.md) 的 `[Unreleased]` 段落轉為正式版本。

---

## R-02 🟡 走動展示：部署已修好的兩個缺陷

**狀態**：程式已改完並通過建置與測試，**尚未部署**。

| 修正 | 內容 | 驗證狀況 |
|---|---|---|
| 影格全白 | 裁剪框座標系修正（[ADR D-006](docs/ADR.md)） | Revit 2024 建置 0 error |
| 3D 只剩灰盒子 | glTF 依相機路徑自動裁切（[ADR D-005](docs/ADR.md)） | MCP server 測試 29/29 |
| 播放軸看不懂 | 縮圖列＋可點站點刻度＋hover 預覽 | viewer `pathmath` 測試通過；已直接覆蓋進現有交付包 |

**卡在**：部署需先關閉 Revit（DLL 被鎖）。使用者動作。

**部署後驗收**：`create_camera_stations`（`overwrite=true` 改寫四站裁剪框）→ package → frames → gltf → depth，然後**實際打開網頁確認畫面**才算完成。

---

## R-03 ⏳ 走動展示：接上 AI 風格化（SOP §7 最後一哩）

整條管線只差這一步。決策與限制見 [ADR D-008](docs/ADR.md)。

**卡在**：需要使用者辦 Higgsfield 帳號才能實測。

**步驟**：
1. 辦帳號（Starter $19/月起，價格須自行向官方核對）。
2. 接上 Higgsfield MCP（`https://mcp.higgsfield.ai/mcp`）。
3. 把既有 `frames/base/` 當來源影片、一張風格參考圖，跑通一次端到端。
4. 依結果決定 Q-02（是否需要顏色分類圖）與 Q-03（是否改走本機 Wan2.2 + VACE）。

**已知限制**：Genjutsu 參考影片 3–30 秒、Higgsfield MCP 單段輸出上限 15 秒。現有 73 格約 3 秒，在範圍內；未來若做長段落需分段。

---

## R-04 ⚪ 走動展示：剖面對位精度

目前剖面視窗的相機標記會偏移。根因是匯出對位圖時會關閉註解裁剪，導致圖面外框大於裁剪框（實測 `Longitudinal Section`：外框 70.2×37.7 m vs 裁剪框 56.6×28.8 m，出圖比例差 5.3%）。

剖面視窗目前是唯讀參考，影響有限，故排在功能性修正之後。

**可能做法**：改以裁剪框而非圖面外框推算像素對位；或在 SOP 指引選用註解較乾淨的剖面視圖。

---

## R-05 ✅ 償還 QA/QC 既有債（2026-09-21 完成）

`verify-qaqc.ps1 -SkipBuild -SkipDeploy` 先前 **FAILED**，60 餘項；現為 **PASSED，54 PASS / 0 FAIL**。

| 類別 | 真實原因 | 處置 |
|---|---|---|
| 過時路徑引用 ×40 餘 | 兩種誤判：①`hj-pr-proposal` 打包的 `references/qa-checklist.md` 是**刻意列舉禁用檔名的檢查清單**（正本 `domain/qa-checklist.md` 早已被排除，打包副本沒有）②`.worktrees/` 是**其他分支的 checkout** | 掃描器排除名單加入 `references/qa-checklist.md`；`$mdFiles` 過濾掉 worktree 目錄（理由同 `node_modules`） |
| 計數宣告不符 ×24 | **不是複本雜訊，是真的過時**：BIM_MCP 公開站 HTML 停在 45/46 個 Domain（實際 50）、22 個 Skill（實際 23） | 8 份公開頁逐處更正，含 og:title／hero 文案／分類標題／三層卡片 |
| 索引卡片缺漏 ×2 | `domain-flow-visualization`、`domain-diagram` 從未建卡 | 已補，並互相加上反查連結 |

> 🔴 **教訓**：我第一次看到這份 FAIL 清單時，憑「路徑裡有 worktree」就整批判定為「複本雜訊、與我無關」，**沒有實際查證**。實情是計數那 24 項全在主目錄、是對外公開網頁上的錯誤數字。**長期紅燈的 QA 會訓練人忽略它**——這次就差點讓真問題繼續躺著，也讓我自己新寫的文件觸發的兩個 FAIL 差點被淹沒。

**維持綠燈**：後續任何改動後都應跑一次；若再度長期紅燈，優先修掃描器的誤判而不是放著。

---

## R-06 ⚪ 走動展示：跨樓層與長路徑

目前 SOP 限制第一階段站點排在同一樓層（平面視窗只有一張平面圖）。跨層需拆成兩包。

待 R-02／R-03 穩定後再評估是否支援多平面切換。

---

## R-07 🟡 整地 × 坵塊：待檢討清單（2026-10-02 盤點）

> 這一節是給「有空時一次檢討」用的。每一項都寫了現況、證據在哪、要誰做什麼才能結案。
> 盤點方式：翻 `log/2026-07.md`、中央日誌 09-21／09-28、四份 domain 檔與對應程式常數，並實跑測試（C# 220 項、MCP Server 29 項，全部通過）。

### 已確認沒問題的部分

| 項目 | 結論 | 證據 |
|---|---|---|
| 六級坡屬性標註 | 2026-09-21 已更正：只有六級坡標「宜林地」，任何級別都不標「加強保育地」。有測試鎖住，改錯會亮紅燈 | `domain/grading-slope-classification.md` v1.1；`MCP.Tests/Grading/SlopeClassifierTests.cs` |
| 坵塊法公式（建技則 §261、§262） | 2026-09-21 回查一手條文後實作：L 是坵塊單邊長、π 用 3.14、法定空地規定在 §262 第 2 項 | `domain/parcel-slope-analysis.md` §2；中央日誌 2026-09-21 |
| domain 寫的門檻 vs 程式常數 | 逐條比對一致：5／15／30／40／55%、坵塊邊長上限 25 m、超過 30% 限建、超過 55% 不計入法定空地 | `SlopeClassifier.cs`、`ParcelSlopeMath.cs` |
| 土方平衡、方格法計算書 | 兩份都沒有引用法規，檔內自己註明是工程判斷值／呈現值 | `domain/earthwork-balance.md`、`domain/earthwork-gridsheet.md` |

### 還沒結案的問題

| 編號 | 問題 | 現況與證據 | 結案需要什麼 |
|---|---|---|---|
| G-1 | 出圖品質第十八輪沒有驗收 | `log/2026-07.md` 最後一筆（07-11）寫「十八輪 DLL 待 Revit 關閉部署後跑 v18 總確認」，之後沒有實測紀錄。十七輪留了三項小瑕疵，其中一項是站點兩排排距 4.5 m 改 6 m | 開 Revit 載入 TOPO_example，跑一次比較出圖（C-00c），截圖逐項核對 |
| G-2 | 坵塊法沒有在 Revit 裡實跑過 | 中央日誌 09-21、09-28 兩次都註明未實機測試。目前只有單元測試證明公式算得對 | 一個有 DWG 等高線的實際案子 |
| G-3 | 8 月的整地改動沒有紀錄 | 整地程式檔最後修改日是 08-17，但 repo 沒有 `log/2026-08.md`。只知道 `earthwork-balance.md` 的修訂紀錄提到 08-17 挖填公式經使用者確認後修正 | 檢討時對照 diff，補寫 log |
| G-4 | 法規修正只記在中央日誌，repo 自己沒記 | 09-21 的六級坡更正與坵塊法查證，`log/2026-09.md` 完全沒提；`domain/lessons.md` 也沒收 | 補一筆 log，並把「五級坡誤標宜林地」寫進 lessons |
| G-5 | 工具數量寫錯：文件寫 103，實際 127（2026-10-05 加入新工具後為 128） | 伺服器進入點 `MCP-Server/src/index.ts` 讀的是 `tools/revit-tools.ts`（實測 127 個，含整地與坵塊）；`CLAUDE.md`、README、QA/QC 腳本數的是 `tools/index.ts`（103 個） | 決定哪一份是正本，再同步改文件與 QA/QC 腳本 |
| G-6 | 法條時效 | 條文查證日是 2026-09-21。本次盤點只核對「domain 與程式一致」，沒有重新對原條文 | 送審前重新對一次現行條文 |
| G-7 ✅ | 兩份坡度 domain 連結不對稱（2026-10-05 已補） | `parcel-slope-analysis.md` 有連到 `grading-slope-classification.md`，反向沒有 | 補 `related`（小改動） |
| G-8 ✅ | 整地與坵塊都沒有 Skill（2026-10-05 已新增 `hillside-site-review`） | `.claude/skills/` 23 個裡沒有任何一個涵蓋這兩者，AI 只能靠 CLAUDE.md 的關鍵字表找 domain | 見下方整合提案 |
| G-9 | 成果沒有備份（同 R-01，數字更新） | 分支 `grading-workflow-v2` 從未推上遠端，42 個 commit 只在本機；另有 117 個檔案未 commit，07-09 之後的整地修正與坵塊法全在這裡 | 使用者決定提交與推送策略 |

### 2026-10-05 進度：整合三案都已做出來，新增四項待檢討

使用者拍板三案全做。現況：

| 方案 | 產出 | 驗證到哪裡 |
|---|---|---|
| A. Skill | `.claude/skills/hillside-site-review/SKILL.md` | 工具名逐一對過原始碼；還沒有實際帶一個案子走過 |
| B. 總覽 Domain | `domain/hillside-site-review.md`（六階段總流程＋流程圖），四份子 domain 已雙向連結 | QA/QC 通過；法規內容只指回子 domain，沒有新增條文 |
| C. 新工具 | `check_grading_parcel_limits`：用與坵塊圖相同的參數重算坵塊，回報每塊樓板壓到多少限建面積；`drawOverlay=true` 時在方案視圖畫出被壓到的坵塊外框 | C# 測試 246 項、MCP Server 測試 30 項全過；R24、R26 建置 0 error；獨立審查以 shapely 驗算 1,342 案，重疊面積全部相符。**還沒在 Revit 實機跑過** |

上表帶來的變動：G-7、G-8 已結案；G-5 的實際工具數變成 128；未提交檔案變成 124 項。

| 編號 | 問題 | 現況與證據 | 結案需要什麼 |
|---|---|---|---|
| G-10 | 新工具沒有實機驗收 | 所有 Revit 端行為都只經過建置，沒有實跑：3D 視圖放文字標籤、線型子分類的顯示與隱藏、失敗時的回滾、刪線後工作平面是否殘留、DWG 隱藏圖層是否被排除 | 與 G-2 同一個案子一起驗：先跑坵塊圖，再跑本工具（先 `drawOverlay=false` 對數字，再 `true` 看畫線），並確認疊圖線不會出現在別的方案視圖與比較圖紙 |
| G-11 | 樓板有開口時面積偏高 | 既有的樓板輪廓 helper 只取最大的外環，內孔沒有扣掉。目前做法是偵測到內孔就在回應的 `warnings` 提醒，數字本身沒修 | 決定要不要改 `RevitToposolidGradingAdapter` 把內環帶出來（會動到整地既有程式） |
| G-12 | 坵塊工具實際只支援 Revit 2024 以上 | 坵塊三工具與新工具的命令入口都包在 2024 以上的版本條件裡；但 `CommandExecutor.ParcelSlope.cs` 的註解宣稱支援 2022–2026。2022／2023 呼叫會得到「未實作的命令」 | 決定要真的支援舊版，還是改文件 |
| G-13 | 本輪發現、沒有順手修的文件落差 | ① `CLAUDE.md` 的 Skills 清單少列 `domain-diagram` ② `skills-index.html` 還有「22 Skill 一覽」「40 markdown」等舊數字，E 類標頭寫 4 個實際 5 張卡 ③ `domain-index.html` 的 og:title 還寫 50 ④ `docs/superpowers/specs/` 整個目錄不在文件受眾清單裡 | 檢討時一次決定哪些要修 |

### 整合提案：整地與坵塊怎麼結合（原提案，三案已於 2026-10-05 實作）

**不能合併的部分**：兩種坡度算法不可混用。坵塊法（等高線交點數）算的是**原地形**，決定哪裡可以蓋、哪裡不計入法定空地；坡度熱區（面法線）算的是**設計後地形**，用來檢討整地結果。`parcel-slope-analysis.md` 已明文禁止混用，這個界線要留著。

**建議結合的層次**（待使用者拍板，三案可以分階段做）：

| 方案 | 做什麼 | 成本 | 效益 |
|---|---|---|---|
| A. 新增一個 Skill（建議先做） | 例如 `/hillside-site-review`，把四份 domain 串成一條流程：① 原地形跑坵塊法，得出限建範圍 → ② 建整地方案 → ③ 設計後坡度熱區＋土方平衡 → ④ 方格法計算書與比較出圖 | 只寫一份 SKILL.md，不動程式。Skill 數會從 23 變 24，要同步改計數文件 | AI 知道順序與各步驟該讀哪份 domain，不會把兩種坡度混在一起講 |
| B. 新增一份總覽 Domain | 寫「山坡地基地檢討總流程」，說明兩種坡度各回答什麼法規問題、先後順序、送審要附哪些圖 | 一份 domain 檔＋流程圖 | 給人看的 SOP，同事也能照做 |
| C. 新增工具功能 | 把坵塊法算出的限建坵塊（超過 30%）疊到整地方案視圖上，自動檢查樓板有沒有落在限建範圍 | 要寫 C# 與 MCP 工具，而且要等 G-2 實機驗收過 | 這是兩者真正互相用到對方結果的地方，價值最高 |

**建議順序**：先結 G-1、G-2（兩邊各自實機驗過）→ 做 A → 視使用情況做 B → 最後評估 C。

---

## R-08 ⏳ 上傳到 Issue Manager：實機驗證與網站端對齊（2026-10-25 建置完成，未實機）

外掛端（任務書 V4 的 4B）已建置並通過離線測試（見 [CHANGELOG.md](CHANGELOG.md)、[docs/ISSUE_MANAGER_UPLOAD.md](docs/ISSUE_MANAGER_UPLOAD.md)、[docs/adr/D-011-issue-manager-upload-addin.md](docs/adr/D-011-issue-manager-upload-addin.md)）。接下來卡在：

| # | 事項 | 卡在誰 | 備註 |
|---|---|---|---|
| U-1 | 在 Revit 實機走完交班單 [docs/commit_handoff_v4b_2026-10-25.md](docs/commit_handoff_v4b_2026-10-25.md) 的測試清單（按鈕、勾選視窗、PDF 頁序、設計選項完整性、匯出期間的取消／畫面、MCP 服務關閉時可用） | Alex（Revit 環境） | X08～X10 都需要實機；先對假伺服器跑，再對真的 |
| U-2 | 網站端 4A 完成後，把 `docs/schemas/bundle-manifest.schema.json` 與網站端正式 schema 逐欄對齊，兩邊測試改載入同一份 fixture | Issue Manager repo | 列舉（`3d`／`plan`／`ceiling`／`section`／`elevation`／`detail`）與 `additionalProperties` 要確認 |
| U-3 | 合約缺口：建立 bundle 時尚不知各檔大小，簽名網址數量如何決定 | Issue Manager 規格 | 現行客戶端以回應的 `partBytes`／`urls` 為準，網址不足會明確失敗 |
| U-4 | 「含設計選項」未勾的解讀（只匯出主模型＋各集合主要選項）是否符合預期 | Alex | ADR D-011 決策 4 |
| U-5 | 視圖位置檔（`view_positions.json`）屬任務書 V5，manifest 目前省略該欄位 | V5 | |

---

## 已完成

- ✅ 走動展示 7 個 MCP 工具與離線四視窗 viewer（2026-09）
- ✅ Toposolid 整地工作流 V1 → V3 ＋ Ribbon UI（2026-07）
- ✅ DWG 圖層批次建柱三模式（2026-06）
- ✅ BIM_MCP 公開站與個人 vault 機制（2026-05 ~ 06）
- ✅ MEP vs CSA 碰撞偵測（2026-04）

詳見 [CHANGELOG.md](CHANGELOG.md)。
