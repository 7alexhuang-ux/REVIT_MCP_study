# imrevitexporterv2：外掛返修驗收摘要（2026-12-06）

完整報告與截圖在 Issue Manager repo 分支 `imrevitexporterv2-im`：`docs/reports/2026-12-06_imrevitexporterv2.md`。

驗收對象：本 repo 分支 `imrevitexporter` 107597a。VERDICT：**PASS-with-issues**。

- Release.R25／R24／R26 建置 0 錯誤，R25 輸出有 System.Drawing.Common.dll。
- Revit 2025.4 實機：「匯出版本包（本機）」對話框完整畫出所有欄位與按鈕；完整輸出「v1，2.8 MB」、只勾參數「v1，19 KB」；唯讀資料夾主訊息全中文、詳細資料預設收合、展開才有英文原因。
- `dotnet test MCP.Tests`：862 通過／3 略過／0 失敗。
- 「上傳到 Issue Manager」視窗在同一台 Revit 仍是全白（交 imrevitupwin 修）。
- verify-qaqc：1 條由本分支帶來（`docs/reports/2026-12-06_imrevitexporterr.md` 含使用者名稱路徑）；其餘為既有或環境問題。
- 編號：外掛 D-016 唯一。
