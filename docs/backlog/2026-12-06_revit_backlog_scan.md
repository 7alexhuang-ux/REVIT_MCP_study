# Revit MCP 未完成項目盤點（imrevitscan，2026-12-06）

> 只讀盤點，沒改程式、沒開 Revit。掃過：本 repo（`origin/main` 與 `origin/integrate-20261120`、`origin/im3dlead2r` 等未併分支、`.claude/worktrees`、`.worktrees`）的 docs／roadmap／camera-manager 未驗證清單／grading 計畫；issue-manager（IM）`docs/spec/revit-*.md`（addin-export、link、params、views-oss、viewsync）與 BACKLOG。
> 「已排」＝派工排程已開或 Alex 已指名：imrevitfarclip、imrevitexporter、imrevitlink、imrevitissue、imrevitsync。下表不重複，但在「已排項補充出處」補上依據。
> 沒查證的寫「未查證」。大小是粗估，不是報價。

## 0. 先看這個（最大發現）

**`origin/main`（2026-11-20）幾乎沒有 IM 要用的外掛功能。** 實查（`git grep`）：`export_web_compare`、`export_named_views`、`export_view_positions`、`viewsync_pair`、`viewsync_draft_put`、`export_family_previews` 在 `origin/main` 都是 0 個檔案；在 `origin/integrate-20261120` 有。相機管理的 `list_cameras` main 有 8 檔、整合分支 12 檔。IM 這條線（跳轉、匯出、聯動、相機）全部活在未併分支，`im3dlead2r` 再多一個 `farClipMeters`（commit「export_named_views 輸出透視相機 farClipMeters」，2026-12-05）。所以 imrevitmerge（併進 main）是其他項目的前置。

## 1. 清單

| # | 建議名稱 | 白話說明 | 出處 | 大小 | 要開 Revit 實機 | 前置依賴 | 要 Alex 決定 |
|---|---|---|---|---|---|---|---|
| 1 | imrevitmerge | 把整合分支（IM 匯出／跳轉／聯動／相機／整地，領先 main 約 110 個 commit）併回 `main`，並把 `im3dlead2r`（farClipMeters）接上；順便處理上游 `merge/upstream-2026-10-30`（連線維持改 ExclusiveLock 預設 false）與 `feat/view-graphics-diagnostics`（未併的唯讀診斷工具）。 | `git rev-list origin/main..origin/integrate-20261120`；`origin/im3dlead2r` 最後 commit；`origin/merge/upstream-2026-10-30`；`origin/feat/view-graphics-diagnostics` | 大 | 否（合併＋編譯＋跑測試；R24／R25 各 838 測試過是 11-18 數字，併完要重跑） | 無；imrevitfarclip、imrevitexporter 實機結果建議先回來 | **要**：併進 main 是對外動作，且 main 與 fork／upstream 的關係（誰的 main）要確認 |
| 2 | imrevitrealverify | 補「在真 Revit 實機走過」的驗收：跳轉（imrevitaddinjump）只在 Revit 2025 實測，Revit 2024 只編譯；中央檔（工作共享）沒測；Chrome 從正式站 https 呼叫 localhost 沒測；Revit 正忙（對話框開著）與截圖 >5 MB 降解析度沒測。 | IM 分支 `imrevitaddinjump` 報告 `docs/reports/2026-11-18_imrevitaddinjump.md` §5 第 1～5 點、§7 第 1 題 | 中 | **是**（2024 與 2025 各一次，另需一份中央檔） | #1 之後做較省事（同一個版本驗） | **要**：要不要在 2024 也實測（報告 §7-1）；辦公室電腦平常用哪個年份 |
| 3 | imrevitviewsync2 | 網頁→Revit 聯動的第 2～5 段：有方向的剖面框（D-711 斜剖面）、Revit→網頁（各視圖隱藏清單、連結可見性、顯示模式、FOV 校正）、視圖樣板選擇、標註雙向（網頁畫記→Revit 詳圖線與文字；Revit 標註→網頁 2D 疊圖）。 | IM `docs/spec/revit-viewsync.md` §9（5 段，只做了第 1 段）、§10「沒做／未驗證」；§7 限制 | 大（5 段，每段中～大） | 是（每段都要 Snowdon 之類實測） | #1；第 1 段在實機的 Origin 白名單／本機網路權限也沒驗 | **要**：5 段先後順序與哪段先做；FOV 標「待 Revit 實測校正」 |
| 4 | imrevitlinkwarn | 版本警告太吵：模型版次＝「存檔次數」，存過檔後舊連結每次跳轉都出提醒。改成「只在模型結構變動才提醒」，或維持現狀。 | `imrevitaddinjump` 報告 §5 第 6 點、§7 第 3 題；IM `revit-link.md` §27 Q3（警告後仍跳轉） | 中（要重新定義版次算法，另需評估） | 是（驗證版次變化） | #1 | **要**：照現在這樣，還是改只在結構變動才提醒（例：3F 平面圖連結是上週建的，之後模型存了十次，每次按都多一行提醒） |
| 5 | imrevitsign | 外掛沒有簽章，每次啟動 Revit 2025 都問「載入一次／永遠載入」。評估是否做簽章或寫安裝說明。 | `imrevitaddinjump` 報告 §7 第 2 題 | 小（說明）～中（簽章，要憑證，可能有費用，**未查證**） | 是（驗載入提示） | 無 | **要**：選「永遠載入」嗎？要不要買／申請簽章憑證（有費用時要附台幣成本，**未查證**） |
| 6 | imrevitcamverify | 相機管理的「未驗證清單」逐項實機確認：透視圖滑鼠導覽是否觸發 DocumentChanged、`ExportImage` 在 TransactionGroup 內可否用、底圖對位偏移、並排在索引標籤模式、拖 A 型標記反向同步、Enscape 是否排除 A 型標記（使用者實測疑慮）、開檔後無操作崩潰是否根治、剖面標記近牆處理與「側視扇形抑制」重測等。清單約 20 項。 | `docs/camera-manager/roadmap.zh-TW.md`「未驗證清單」（約 L373～）；`adr.zh-TW.md` L337、L344；`changelog.zh-TW.md` L111（`AMarkerLog` 診斷字串、圖框 margin fallback 未重新截圖、刪除重建剖面路徑未被觸發）；`spec.zh-TW.md` L5 | 大（逐項） | **是** | #1（相機工具 main 缺最新修正）；部分項目已被 2026-09-26 MCP 複測移出，要先對照 roadmap「MCP 自測已驗證」段 | 否（可先自行排序）；Enscape 那條可能要 Alex 看渲染結果 |
| 7 | imrevitcamdeploy | 第五輪（樓層／房間判定）與之後修正「已編譯、未部署、待 MCP 複測」：R22–R26 皆 0 錯誤，但 Revit 執行中沒部署；adr L337／L344 也註明「沒再部署、沒再跑 MCP」。部署新 DLL 並以公開範例 Snowdon Towers 複測 `list_cameras` 預期值。 | `roadmap.zh-TW.md` 第五輪段（17:30，build R24 SHA256 F77FC34B…）；`adr.zh-TW.md` L337、L344 | 中 | **是**（需關 Revit 再部署） | #1（確認部署的是整合後版本）；與 #6 可同一趟做 | 否 |
| 8 | imrevitgradingverify | 整地（toposolid grading）Phase 1～4 的計畫書：四份計畫（slope-transition／scheme-ledger／balance-solver／presentation）的 checkbox 全為未勾（Phase 4 檢查：未勾 1、已勾 0，其他三份**未查證**），但 `integrate-20261120` 已含三審修正（洞緣內推、邊坡率、板底加密、階差環、NaN 不靜默）。要查：計畫實際做到哪、Phase 4（方案視圖、AVF 熱區圖、標註、還原、計算書）工具是否都在、是否在實機驗證過。 | `docs/superpowers/plans/2026-07-0{2,3,4}-*.md`；`origin/integrate-20261120` 的 `fix(grading)` 系列（2026-11-20）；分支 `toposolid-grading`、`codex/toposolid-footprint-grading` | 中（先盤點）→大（若有缺口） | 是（AVF、ImageExport、ClosedXML 嵌圖需實測） | #1 | 要：整地要不要併進 main、哪些 Phase 還要做 |
| 9 | imrevitperforated | 沖孔板（中埔案）：Revit 用「沖孔板貼圖＋半透明」模擬沖孔，3D 檢視器寫實模式沒表現。選項 a：改 RevitMCP 匯出器輸出 Cutouts→MASK；b：另一條在 IM 端處理。Alex 當時要指出匯出器原始碼位置；是否已做**未查證**（只看到「wait-alex」記錄）。 | `docs/decisions/alex-decisions-log.md`（分支 `specaudit-20261031`）：`[PARENT 09:31]` 與 `imperforatedq` 兩行 | 中 | 是（要用中埔案模型驗） | #1、imrevitexporter（同一個匯出器） | **要**：選 a 或 b；匯出器原始碼位置是否＝ `export_web_compare` 一帶 |
| 10 | imrevitmaterial | 材質轉換改善（玻璃透明、法線貼圖），參考 RevitTrueGltf（MIT）；Alex 12-05 決定「等有需求再做」。列出以免遺忘，目前**不排**。 | IM `revit-views-oss.md` §6 順序 4、§7 第 3 題、§11.1 Q3 | 中 | 是 | imrevitexporter | 已決：等有需求（Alex 2026-12-05） |
| 11 | imrevitviewimg | 每個視角附 Revit 截圖（第六種上傳檔 `viewImages`），讓網頁並排對照。Alex 12-05 決定「這次不做」。已決，列為「不做」備查；若重開，AC-8 需 Revit 實機。 | IM `revit-views-oss.md` §4.3-2、§7 第 2 題、§8 AC-8、§11.1 Q2 | 中 | 是 | 無 | 已決：不做（可重開） |
| 12 | imrevitsheetpin | 圖說畫記圖釘（圖紙 PDF 上的標準化座標）換算回 Revit 視口內 3D 座標：技術上可由 `get_viewport_map` 推算，但 PDF 縮放換算未驗證，目前只做到「開到該圖紙」。IM 規格寫「不做」。 | IM `revit-link.md` §11 第 2 條、§23 | 大 | 是（要驗視口換算） | imrevitlink 已有基礎；#1 | 要：值不值得做（目前是範圍外） |
| 13 | imrevitlinkbatch | 批次為既有議題補連結（需 Revit 端比對工具，例如以圖號／視圖名自動比對，回填 `revit_unique_id`）。IM 規格寫「另案」。 | IM `revit-link.md` §11 第 4 條、§23 | 中 | 是 | imrevitlink、imrevitissue | 要：既有議題有多少、誤配風險可否接受（例：同名視圖「1F 平面」兩份模型，會不會配錯） |
| 14 | imrevitwork | 工作共享（中央檔）與連結模型邊界：跳轉的 `model_guid` 只在本機檔驗過；viewsync 連結模型內單一元件隱藏不支援（只隱藏主模型元件，連結內回警告）；設計選項逐視圖可見性在 Revit 2024 沒有 API（網頁→Revit 標做不到）。 | `imrevitaddinjump` 報告 §5-4；IM `revit-viewsync.md` §10「能力差異」 | 中 | 是（需中央檔＋連結範例） | #2 | 否（先查技術可行性；做不到就在介面上標清楚） |
| 15 | imrevitqaqc | QA/QC 兩個舊失敗：`3-4` `MCP.Tests/IssueManager/SheetsOnlyAttachTests.cs` 寫死帳號名（`alex`、`other`）；`7-17` `docs/BIM_MCP/shared.js` 聚會報名連結日期 2026-10-24 已過期。另 `verify-qaqc.ps1` 的 `tools-index descriptions` 在 cp950 主控台誤報（用 UTF-8 就過）。**注意**：`imrevitqafix` 系列分支（QA/QC FAIL 0）可能已修，未查證是否已併；先確認再做。 | `imrevitaddinjump` 報告 §6；分支 `imrevitqafix`／`imrevitqafixrv`（11-18 PASS-with-issues，非阻擋 N1：decisions log §D 來源應另列 imrevitaddinjump 報告 §7.2） | 小 | 否 | #1（確認 qafix 是否已在整合分支） | 否 |
| 16 | imrevitdocs | 文件現況對照：`ai/context/architecture-map.md`、`code-search-guide.md`、`design-system.md` 是 Monstrare 範本佔位符，沒依本專案填寫（只有 `project-map.md` 填了）；`docs/mep-design-playbook-ch3` 有「待補」（系統型式決定、EX-1 拆分理由尚未寫進模型）與「log 尚未寫回」；`domain-diagram` skill 的 state／sequence／class／mindmap 尚未程式化。 | `ai/context/*.md` 頁首警示；`docs/mep-design-playbook-ch3.zh-TW.md`（L38、L298、L347）；`.claude/skills/domain-diagram/SKILL.md` L20 | 小～中 | 否（MEP 那條要在模型寫回，是） | 無 | 否（MEP 演練屬另一條線，是否繼續要 Alex 說） |
| 17 | imrevitarchicad | Archicad 轉譯：三份 pilot 規格都只有空白 `Live-Test Evidence` 模板，沒有任何實測；Wave 2 轉譯範圍文件「尚未授權或完成」。 | `docs/integrations/archicad-skill-portability.md` 頁首；`docs/integrations/archicad-skill-translation-wave2.md` 頁首、L122 | 大 | 否（要有 Archicad，不是 Revit） | 無 | **要**：還要不要做（目前看與 IM 無關，建議暫放） |
| 18 | imrevitbranchclean | 分支與工作樹整理：remote 約 20 個未併分支（`feat/smoke-exhaust-review`、`feat/curtain-wall-tools`、`fix/building-code-typo`、`working-backup`、v4b 系列…）、本機 3 個 `.claude/worktrees/agent-*`、10 多個 `.worktrees/*`。哪些已被整合分支包含、哪些是死分支，需逐一核對；**不刪除**，只出清單給 Alex 決定。 | `git branch -a --no-merged origin/main`；`git worktree list`；`docs/branch-index.md`（只記 3 條老分支） | 小 | 否 | #1 | 要：刪哪些（刪分支是不可逆動作） |

## 2. 已排項補充出處（不重複列為新項）

| 已排名稱 | 補充出處 |
|---|---|
| imrevitfarclip（實機驗證 `farClipMeters`） | IM `revit-views-oss.md` §4.3-1、§6 順序 1、§11.6–11.7；外掛端 commit 在 `origin/im3dlead2r`（「export_named_views 輸出透視相機 farClipMeters（issue-manager D-1105；純函式＋10 …）」，2026-12-05）；IM 端網頁已在 `imrevitviews1`（PASS-with-issues，3ec57b54，D-1086→D-1090 改號）。實機驗證缺口＝扇形長度是否與 Revit 遠裁剪一致（目前網頁用預設 6 m 虛線標「預設長度」）。 |
| imrevitexporter（一鍵匯出 GLB＋參數） | IM `revit-params.md` §1 第 3 點與 §9；`revit-addin-export.md` §8（D-801～D-805：共用版本號、參數與面積表、平立剖位置的一鍵匯出補完）；decisions log `[PARENT 22:09]`「Revit 端參數匯出工具要等 imrevitparamsv 驗證通過、參數格式定案後才開工」（imrevitparamsv 已 PASS，00:51）；`revit-addin-export.md` 頁首寫「外掛端尚未實作」（11-01 時點；整合分支已有 `export_web_compare`，是否＝完整一鍵按鈕**未查證**）。 |
| imrevitlink（IM 議題跳 Revit＋反向） | IM `revit-link.md` §1、§15–§19、§27（D-957～D-959）；已實作於 `imrevitaddinjump`（外掛端）＋`imrevitjump`（網頁端），驗收 PASS-with-issues；未解項見本表 #2、#4、#14。 |
| imrevitissue（從 Revit 選取建議題，附截圖與元件 id） | IM `revit-link.md` §6、§18；外掛 `viewsync_draft_put`（只在 `integrate-20261120`，`im3dlead2r` 沒有）；`imrevitaddinjump` 報告 §5 第 5 點：功能區按鈕「在 IM 建立議題」按完後的預填頁沒再用網頁領取驗證一次（Claude 指令那條已走通）；截圖 >5 MB 降解析度沒測。 |
| imrevitsync（IM 議題狀態回寫 Revit 元件註解／參數，只在模型複本） | **IM 規格裡沒找到這件**：`docs/spec/revit-*.md` 的「imrevitsync」是 D-710「網頁 3D 視角／剖面→Revit 聯動」（`revit-viewsync.md`），不是「議題狀態回寫」。議題狀態回寫在 `revit-link.md` §11、§23 僅出現「即時雙向同步（Revit 改了、議題自動更新）＝本案不做」，沒有獨立規格；建議先寫規格（SPEC FIRST），注意名稱撞到既有 imrevitsync（viewsync），建議改名 imrevitwriteback。 |

## 3. 建議先後順序

1. **#1 imrevitmerge**：其他項目都站在它上面，而且 main 現在缺最多功能。要 Alex 確認併入對象。
2. **#18 imrevitbranchclean＋#15 imrevitqaqc**（都小、不開 Revit，可與 #1 同時準備）：先把分支清單與 QA/QC 殘項弄乾淨，#1 衝突才少。
3. **#7 imrevitcamdeploy＋#2 imrevitrealverify**（同一趟開 Revit：部署、實機走跳轉與相機）；等 imrevitfarclip、imrevitexporter 的實機結果回來一起做最省開 Revit 的次數。
4. **#4 imrevitlinkwarn、#5 imrevitsign**：一次問 Alex 三個小題（永遠載入？警告頻率？簽章要不要花錢），答完才有後續。
5. **#6 imrevitcamverify、#8 imrevitgradingverify、#9 imrevitperforated**：各自獨立，看 Alex 當週在用哪條線。
6. **#3 imrevitviewsync2**：最大但價值明確，建議拆五段逐段開，先第 2 段（斜剖面）。
7. 暫放／已決不排：#10、#11（Alex 已決）、#12、#13、#14、#16、#17。

## 4. 沒查到／不確定

- 本 repo 沒有頂層 `ROADMAP.md`（`ROADMAP.md` 在 working tree 不存在；只有 `docs/camera-manager/roadmap.zh-TW.md`）。
- grading 三份其他計畫的 checkbox 狀態、整地 Phase 4 工具是否都已實作：未查證。
- `imperforated` 的 Alex 回覆與實作狀態：未查證（只看到 decisions log 的「wait-alex」行）。
- `export_web_compare` 是否已等於 imrevitexporter 要的「一鍵按鈕」：未查證。
- 外掛實際支援的 Revit 年份（csproj `$(RevitVersion)`）：IM 規格也寫未查證；本報告只知 R22–R26 皆編譯、實機測過 2024（相機）與 2025（跳轉）。
