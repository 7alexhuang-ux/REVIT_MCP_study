# ADR D-048（整合分支與 main 對齊）：先在整合分支併入 main 再讓 main 快轉；整地以整合分支為準；Revit 2022／2023 停止支援

> 文件性質：架構決策紀錄（人類與 AI 共用）。日期：2026-12-06。分支 `imrevitmerge2`（起點 `imrevitmerge`）。
> 依據：派工者 2026-12-06 07:33 對 `imrevitmerge` 報告「需 Alex」三題的決定（Q1=A、Q2=整合分支為準、Q3=不加條件編譯、移除 R22／R23）。報告：[2026-12-06_imrevitmerge.md](../reports/2026-12-06_imrevitmerge.md)、[2026-12-06_imrevitmerge2.md](../reports/2026-12-06_imrevitmerge2.md)。
> 編號 D-048：已掃本 repo 全部本機／遠端分支的 `docs/adr/`，最大為 D-019（`imrevitperf`）；D-016（`imrevitexporter`）、D-018（`imrevitlinkwarn`）也已被占用；D-013、D-017 雖無檔案，仍避開，取 D-048。（原暫用 D-020，與 `docs/camera-manager/adr.zh-TW.md` 的 D-020「樓層判定」重號，2026-12-06 返修改為 D-048；D-047 已被 imrevitsign 占用。）

## 背景

整合分支 `integrate-20261120` 一路併入多條功能線（整地 Phase 1–4、Issue Manager 上傳、Revit 跳轉、網頁比對……），但 `main` 已經前進 8 個 commit，帶來 8 支整合分支沒有的工具（`place_views_on_sheets`、`export_sheets`、`load_family`、`join_elements`、`get_join_status`、`get_site_coordinates`、`get_toposolid_contour_settings`、`get_toposolid_points`）。兩邊的整地程式也各自改過。`main` 因此不能直接快轉到整合分支。另外，R22／R23（Revit 2022／2023）因程式用了 2024 以上的 API，早就編不過，繼續掛在建置清單只會讓人以為它們受支援。

## 決策

1. **併入方式 A**：在整合分支（本分支）把 `origin/main` merge 進來、解完衝突並驗證後，`main` 再快轉到本分支（不用 force push）。快轉由派工者在驗收通過後做；本分支不動 `main`。
2. **整地程式以整合分支為準**（`RevitToposolidGradingAdapter`、`GradingModels`、`Polygon2D`、整地命令層）。`main` 的整地修正逐一檢視：整合分支已有對應實作的（樓板開口、板底高程落差、多板重疊取最低、多朝下面／曲面板底）不重複移植；`main` 獨有且有價值的（Revit 2024.0 沒有 `SlabShapeEditor.AddPoints`、`SlabShapeVertex.IsValidObject` 的相容寫法）移植進來。逐項理由寫在報告。
3. **不加條件編譯來撐 R22／R23；把它們從建置清單與文件移除**。README 註明「Revit 2022／2023 已停止支援，需要時可恢復」。程式裡既有的 `#if REVIT2024_OR_GREATER` 等條件保留，不為此重寫。
4. **工具／計數頁以原始碼重產**：`tools-index.html`、`skills-index.html` 用 `scripts/gen-*.py` 重產，計數（tools／domain／skills）以 `registerRevitTools()` 與檔案實數為準，不照抄任一邊。
5. `feat/view-graphics-diagnostics`（單一 commit，9 月）**不併入**：同名工具 `get_view_graphics_diagnostics` 與同一支 `CommandExecutor.ViewGraphicsDiagnostics.cs` 在 `main` 與整合分支都已存在（f21ee13 收編、13dcb49 擴充 Appearance／Layers），該分支的版本是較早的子集，併入只會 add/add 衝突且工具數 +0。

## 理由

- 先在整合分支併入 `main`，可以在不動 `main` 的前提下完整編譯、跑測試、跑 QA/QC，通過後 `main` 才快轉，沒有半成品落在 `main` 上，也不必 force push。
- 整合分支的整地經過多輪審查退件修正（階差環、洞緣內推、彎曲板底加密、邊坡率原始邊……），測試也較完整（MCP.Tests 907 項）；`main` 的整地是較早的獨立實作。
- 編不過卻掛在建置清單的版本，比明確寫「停止支援」更誤導。

## 後果

- 工具總數＝整合分支 279 ＋ `main` 獨有 8 ＝ 287（以 `registerRevitTools()` 實測為準）；domain 100；skills 62。
- `main` 之後可以直接快轉；`imrevitexporter` 等後續線以本分支為起點。
- R22／R23 使用者需要時，要先處理約 6 個 2024+ API 的編譯錯誤才能恢復；這件事不在本次範圍。
- 本次沒有開 Revit：所有結論只含編譯、單元測試與 QA/QC，不含實機驗證。
