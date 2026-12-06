# imrevitlinkv 獨立驗收報告（2026-12-06，驗收者 8.ape sonnet medium；不改產品程式）

對象：imrevitlink（IM 分支 imrevitlink-im a4e136d3／外掛分支 imrevitlink a90fe43）。

| # | 檢查點 | 結果 | 證據 |
|---|---|---|---|
| 1 | IM e2e 14 項 | PASS | `playwright test -c playwright.revitlink.config.ts` 14 passed（驗收者重跑 2 次，各約 2.8 分） |
| 2 | 單一議題倒數→議題頁高亮、網址不含 UniqueId／模型 GUID | PASS | 自寫探針：落地網址 `/issues/<id>?revitLink=<IM 連結 id>&project=<id>`，不含 UniqueId、GUID；`data-from-revit` 1 個 |
| 3 | 兩個議題／never／0 個議題不自動導向 | PASS | 既有 e2e 第 9 項＋探針（never、0 個議題等 2.5～3.5 秒後仍停在清單） |
| 4 | 業主 | PASS | 探針：業主 `/api/revit/lookup` 回 `{"issues":[]}`；議題頁帶 revitLink：連結區塊 0、高亮 0；業主 PUT 設定 404；匿名 lookup 401 |
| 5 | 設定頁新卡片 | PASS | 探針走真實 UI：預設 single／2；秒數改 6 存檔後倒數 6 秒；改 never 存檔後不導向（秒數欄隱藏）；0 秒＝立刻導向；壞值（bogus、11、-1、1.5、"3"）5/5 回 400 |
| 6 | 外掛測試與建置 | PASS | `dotnet test` R24／R25 各 910 過／0 失敗／2 略過；Release.R24／R25 建置 0 錯誤 |
| 7 | 整合順序 | PASS（建議） | 本分支已含 linkwarn（0185），0186 接在後；兩者的 ADR／CHANGELOG 追加衝突需併入時手動解 |
| 8 | Revit 實機 | 跳過 | `C:\dispatch\REVIT_LOCK.txt` 由 imrevitexporterr（09:51）占用；按鈕改名需部署新 DLL 並重開 Revit，未做 |
| A | 編號 | PASS | IM D-1140、migration 0186 僅出現在 imrevitlink-im（git log --all 全部 refs 查）；D-1136 在 linkwarn、D-1137／1138 在 imrevitissue-im，不重；0185 只有 linkwarn。外掛 D-049 只在 imrevitlink*；D-048 為最近一號、D-055 為 linkwarn；D-016／D-019／D-047 在別的分支，不撞 |
| B | 安全 | PASS | 見 2、4；`lookupIssuesByElement` 只回內部成員且看得到的議題（本次未改）。觀察（既有、非本次）：業主打開議題頁，HTML 內含「議題舊三欄」的 Revit UniqueId（與有無 revitLink 參數無關） |
| C | 截圖／版面 | PASS | 見下 |
| D | IM 全套 | PASS | vitest 6317 過／254 略過；全套跑時 DB 測試檔 hook 逾時 1 次（同時跑 tsc 搶資源），單獨重跑 18 過；tsc 0；eslint 0 警告；next build 成功；migration 0186 在乾淨庫與先停在 0185 的既有庫都成功，欄位預設 single／2 |

## 截圖（驗收者自拍，存 `docs/reports/2026-12-06_imrevitlinkv-evidence/` 與 `C:\Users\womic\imrevitlinkv_*.png`）
- countdown-desktop 1280×800、countdown-mobile 390×844、highlight-desktop／mobile、settings-desktop。
- 無橫向溢出（scrollWidth＝視窗寬）；「立刻開啟」「留在清單」按鈕高 44px；設定控制項高 44px。
- 觀察（非 FAIL）：倒數卡只寫「只有一個議題，6 秒後自動開啟 #1…」，議題標題在下方清單完整顯示（長標題正常換行、未截斷）。建議（可選）：卡片內加標題，讓使用者在 6 秒內不用往下看就知道要開哪件。
- 議題頁高亮是 2px 外框＋「從 Revit 帶來的連結」字樣，沒有左側色條。

## 備註
- 探針原始碼：`docs/reports/2026-12-06_imrevitlinkv-evidence/probe.spec.ts.txt`（驗收用、未納入測試套件）。
- 拋棄式 postgres `imrevitlinkv_pg`（:6310）、`imrevitlinkv_pg_old`（:6311）已於結束時刪除。

VERDICT: PASS-with-issues（僅 1 項待實機＋1 項既有觀察＋1 項 UX 建議，無阻擋項）
