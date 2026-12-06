# imrevitlinkwarnv 獨立驗收（2026-12-06）

驗收對象：imrevitlinkwarn（外掛 799a5fc／IM 3e2356e2）。驗收者不改產品程式。

## VERDICT: PASS-with-issues（1 項 FAIL：外掛 ADR 編號重號）

| # | 檢查點 | 結果 | 證據 |
|---|---|---|---|
| 1 | 設定頁「版本提醒」卡，預設只在結構變動、門檻 100／50／10 | PASS | 截圖 settings-warn-desktop／mobile 親看；e2e 13 項過 |
| 2 | 舊連結首次跳轉後 structure_fingerprint 不為空 | PASS | e2e「舊連結補基準」；DB 欄位 jsonb 可空 |
| 3 | 只存檔不提醒 | PASS | e2e 議題頁流程；vitest revit-link.test.ts |
| 4 | 移動超過 10 公分提醒＋白話清單 | PASS | 截圖：「牆『外牆-200』位置移動了約 35 公分」 |
| 5 | 更新連結基準後不再提醒 | PASS | e2e 同流程 |
| 6 | 改成「只要存過檔就提醒」＝舊行為 | PASS | e2e＋vitest（every_save） |
| 7 | 外部夥伴／業主看不到指紋 | PASS | 路由 labels 模式只回 sheetNumber／viewName（listRevitLinkLabels）；DB 測試 J36 |
| 8 | migration 0185 乾淨庫與既有庫 | PASS | 拋棄式 postgres:6189：乾淨庫 133 筆全套；退回 132 再套，兩欄皆可空；check:journal 正常；db 測試 18 通過 |
| 9 | 外掛 dotnet test＋Release.R24／R25 | PASS | 958 通過、2 略過、0 失敗；R24、R25 各 0 錯誤 |

## A 編號
- IM D-1136：只在 imrevitlinkwarn(-im)；migration 0185：全 repo 只此一檔；journal idx 連續。PASS。
- **外掛 ADR D-018：FAIL（重號）**。`docs/camera-manager/adr.zh-TW.md` 已有「D-018 底圖挑選共用步驟 0–4」（main 上就有）。該檔另有 D-016／D-017／D-019 同樣與 docs/adr/ 衝突（D-016 exporter、D-019 imrevitperf 也是別人的重號，非本件責任）。D-047（imrevitsign）、D-048（imrevitmerge2）不撞。全部分支最大為 D-048，沒有任何分支用 D-049。**建議改為 D-049**（檔名、REVIT_LINK §8、報告、程式註解的 D-018 同步改）。

## B 截圖
三張親看：1280×800 與 390×844 無橫向溢出、輸入框高度足夠、無誤導文字。輕微：手機版勾選框本體小（約 16px），靠整列標籤可點；44px 命中區未實測。

## C 全套
IM vitest 6241 通過／254 略過／0 失敗；tsc 0；eslint --max-warnings 0 通過；check:journal 通過；next build 成功；e2e revit-link 13 項通過（需提供 AUTH_SECRET 與 storage 環境變數，用假值，未讀 .env）。

## Revit 實機
略過：REVIT_LOCK.txt 被 imrevitexporterv 占用（09:04）。未開 Revit。
