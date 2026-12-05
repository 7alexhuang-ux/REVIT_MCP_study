# farClipMeters 實機驗證計畫（imrevitfarclip，2026-12-06）

目的：驗證 `export_named_views` 對透視 3D 視圖輸出的 `farClipMeters`（issue-manager D-1105，commit d363cbb）在真的 Revit 上是否正確。純函式與 10 項單元測試已過，但下面兩個假設從未實機驗證：

- A. 外掛讀的「遠裁剪偏移量」參數（`CameraMath.FindFarClipOffsetParameter`，英呎）換成公尺後，等於 Revit 視圖屬性「遠裁剪偏移」顯示的數值。
- B. 該偏移量是不是「從眼點起算的距離」。網站索引圖把它當視野扇形半徑（眼點起算）；若 Revit 實際是從目標點（相機看向的點）起算，扇形長度就會差一段眼點到目標點的距離。

## 環境

- Revit 2024（本機已安裝 2023／2024／2025；外掛 R24 build 可編，R25 有既有的 System.Drawing 轉送錯誤）。
- 外掛安裝位置：`%APPDATA%\Autodesk\Revit\Addins\2024\RevitMCP\`（測試前備份 `RevitMCP.dll`，測完還原）。
- 模型：只用複本，放 `C:\Temp\imrevitfarclip\`；不開 NAS／Drive 原檔。
- 連線埠：用環境變數 `REVIT_MCP_PORT` 指定沒人用的埠，不用預設 8964。
- 同時只能一個 Revit：開之前檢查沒有 Revit.exe、可用記憶體 ≥ 10 GB，並寫鎖檔 `C:\Temp\grokbot_sessions\REVIT_LOCK.txt`；測完關 Revit、刪鎖檔。

## 量測點（每點可判 PASS／FAIL）

| 編號 | 量什麼 | 怎麼量 | PASS 條件 |
|---|---|---|---|
| M1 | 數值＝屬性 | 對 2～3 個透視視圖設不同遠裁剪偏移（例如 12 m、30 m、80 m），讀 Revit 屬性面板「遠裁剪偏移」顯示值，再看匯出 JSON 的 `farClipMeters` | 兩者相差 ≤ 0.001 m（JSON 四捨五入到 0.001） |
| M2 | 單位換算 | 同 M1，換算＝英呎 × 0.3048；屬性面板以專案單位顯示，記錄專案長度單位 | 與 M1 同時成立；專案單位非公尺時也一致 |
| M3 | 起算點（假設 B） | 在相機正前方依序放標記牆（距眼點 5、10、15、20…公尺），設遠裁剪後匯出該視圖 PNG，看哪些牆被裁掉；比對「眼點起算」與「目標點起算」哪個吻合 | 記錄實測結果；若是目標點起算 → 屬於缺陷，需改外掛（輸出值加上眼點到目標點距離）並更新規格 |
| M4 | 遠裁剪關閉 | 同一視圖取消「遠裁剪啟用」 | JSON 該視圖**沒有** `farClipMeters` 欄位（不是 null） |
| M5 | 正交／平行投影視圖 | 對 3D 正交視圖匯出 | 沒有 `farClipMeters` 欄位 |
| M6 | 範圍外 | 偏移量設 < 0.5 m 或 > 2000 m | 欄位省略 |
| M7 | 端到端 | 把輸出 JSON 餵 IM 檢視器（issue-manager 分支 im3dlead2，本機 dev） | 有值的視圖索引圖扇形長度＝該值（實線）；省略者＝預設長度（虛線） |

## 截圖

Revit 視圖屬性（含遠裁剪欄位）與 IM 檢視器（桌機＋390 手機，記 scrollHeight），存 `docs/reports/imrevitfarclip/`。

## 失敗時

修外掛（`NamedViewsMath`／`ReadNamedViewFarClipMeters`）或 IM 端，補單元測試，重測一次。同一件最多 2 輪。

## 結果（2026-12-06）

M1～M7 全部 PASS，外掛不需修改；細節見 [reports/2026-12-06_imrevitfarclip.md](reports/2026-12-06_imrevitfarclip.md)。實際數量：Snowdon 範例 20 台透視相機中 15 台遠裁剪啟用（輸出）、5 台關閉（省略）；16 個正交 3D 視圖省略。起算點＝眼點（相機裁剪框遠面距離與偏移量 15/15 相等）。
