# imrevitmergev 驗收報告（驗收 imrevitmerge，2026-12-06）

驗收者：8.ape sonnet medium（fresh，不改產品程式）。被驗分支 imrevitmerge（f7416db）。

| # | 檢查點 | 結果 | 證據 |
|---|---|---|---|
| 1 | origin/im3dlead2r 是 imrevitmerge 祖先 | PASS | merge-base --is-ancestor 回 0 |
| 2 | merge/upstream-2026-10-30、imrevitqafix／qafixv／qafixrv、imrevitaddin／addinjump／addinjumpv 皆為祖先 | PASS | 全部回 0 |
| 3 | R24／R25 編譯 0 錯誤 | PASS | dotnet build 兩個皆「0 個錯誤」 |
| 4 | R24／R25 測試 907／0 | PASS | 通過 907、失敗 0、略過 2、總計 909（兩個設定一樣） |
| 5 | verify-qaqc -SkipBuild -SkipDeploy FAIL 0 | PASS | PASS 74／FAIL 0／WARN 3／SKIP 3（先 npm ci＋build MCP-Server，UTF-8） |
| 6 | origin/main、integrate 沒被動 | PASS | main=fcc63f7、integrate=c37fd73 |
| 7 | 沒開 Revit | PASS | 與 integrate 的程式差異只有 farClip 4 檔（+117/-1）；驗收時無 Revit.exe 行程。報告亦自述無實機驗證 |

## 抽查
- farClipMeters：NamedViewsMathTests 10 項在 R24 全過；測試與實作檔都在合併後分支。
- R22／R23：在 origin/integrate-20261120 乾淨分身上建置，R22 同樣 4 錯誤、R23 同樣 2 錯誤（GetLinkOverrides、OST_Toposolid、CreationGUID）。與報告相符，非本次 merge 引入。
- 數字重算：`git merge-tree --write-tree origin/main imrevitmerge` 衝突 26 個；`rev-list imrevitmerge..origin/main` = 8 commit；8 支工具名在 main 的 MCP／domain／MCP-Server 有、在 imrevitmerge 全沒有。與報告相符。

## 備註
- main 不是整合分支的祖先（is-ancestor 回 1），報告「不能快轉」成立。
- 工具數 279（qaqc runtime 計數）與報告一致。
- 沒驗：farClipMeters 偏移基準實機、整地以誰為準（需 Alex）。
