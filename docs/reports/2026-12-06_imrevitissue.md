# imrevitissue（外掛端）

本件外掛端**沒有任何程式改動**：功能區「在 IM 建立議題」、無選取提示（`RevitLinkStrings.NoSelection`）、視圖截圖 5 MB 上限與降解析度、草稿暫存都已存在（ADR D-015）。逐項對照與 IM 端補強見 IM repo 的報告：`docs/reports/2026-12-06_imrevitissue.md`、規格 `docs/spec/revit-link.md` §29（D-1137、D-1138）。

驗證：`dotnet test MCP.Tests` 907 通過／2 略過／0 失敗；`dotnet build -c Release.R24`、`Release.R25` 各 0 錯誤。實機 Revit 未做（`C:\dispatch\REVIT_LOCK.txt` 被占用，外掛未改，列入 IM 規格 §29.4 實機驗收）。外掛 ADR 未取新號（已用到 D-048）。
