# 沖孔板匯出：Revit 材質開孔 → GLB alphaMode=MASK

> 文件性質：功能規格（人類與 AI 共用）。建立日期：2026-12-06。分支 `imrevitperf`。決策見 [ADR D-019](adr/D-019-perforated-alpha-mask.md)。
> 來源：Alex 2026-12-06 07:20 選 A（改匯出器）；issue-manager `docs/ADR.md` D-345；本機盤點 `docs/backlog/2026-12-06_revit_backlog_scan.md` #9（imrevitscan 分支）。
> 與同時進行的 imrevitexporter（匯出版本包）可能改到同一支匯出程式；本件只動 `GltfBuilder.cs` 的材質輸出段與 `RevitGltfExportContext.cs` 的材質外觀讀取段，整合時注意這兩處。

## 1. 要解的問題

CPC 中埔案的沖孔鋁板在 Revit 用貼圖加透明模擬，匯出的 GLB 沒有任何 `alphaMode=MASK` 材質，檢視器寫實模式只看到實心板。檢視器端（D-345）已能完整依 `alphaMode` 呈現，**缺的是匯出端**。

## 2. 輸出合約（GLB）

| 項目 | 內容 |
|---|---|
| 材質 | `alphaMode:"MASK"`、`alphaCutoff:<0..1，預設 0.5>`、`doubleSided:true` |
| 顏色 | `baseColorTexture` 指向 PNG RGBA（RGB＝板色或原 diffuse，A＝開孔：實＝255、孔＝0）；`baseColorFactor` 的 alpha 固定 1 |
| UV | 沿用現有貼圖 UV（以 `texture_RealWorldScaleX/Y` 換算每個重複的英尺數）；MASK 材質以 Cutouts 貼圖的尺度為準 |
| extras | 材質 extras 加 `"cutout":true`；`export_report.json` 加 `perforatedMaterials`（材質名、來源屬性名、貼圖路徑、使用該材質的元件數） |
| 不變 | BLEND（玻璃）、OPAQUE 材質輸出完全不變；沒有開孔資料的材質不輸出 MASK |

匯出參數（使用者可調，不寫死）：`perforatedMask`（預設 true）、`perforatedAlphaCutoff`（預設 0.5）。

## 3. 來源資料：先唯讀確認，沒有就停手

在 Revit **複本**上對「Aluminium Sheet」Curtain Panels（主模型 AR_CPC 內 103 個，Family＝Basic Wall）逐一查：

1. 面板材質是哪個（GLB 內為 `Aluminum 1100-H14`，**但不一定是 Revit 面板實際指定的材質**；先用 `GetMaterialIds` 對照）。
2. 該材質的 Appearance Asset 有沒有：`generic_cutouts`（Cutouts）連結的 UnifiedBitmap；`generic_transparency` 或其他透明貼圖。
3. 幾何本身有沒有真實孔：約 20 個板件有 664–897 個三角面（84 個只有 12 面），要確認那是孔還是曲面細分。
4. 完全沒有開孔資料 → **停下回報**（需 Revit 端修模型），不輸出假孔。

## 4. 實作切分

| 層 | 內容 | 驗證 |
|---|---|---|
| 純函式（不依賴 Revit） | `GltfBuilder` 支援 MASK＋alphaCutoff；`CutoutTexture.Compose`：把 Cutouts 灰階圖與底色合成 RGBA PNG | 單元測試（`MCP.Tests`） |
| Revit 端 | `RevitGltfExportContext` 讀 `generic_cutouts`，載入貼圖、合成、登記 MASK 材質 | 需 Revit 實機（受 REVIT_LOCK 與模型複本限制） |
| IM 端 | 檢視器已依 D-345 呈現；如需，補一個以合成 GLB 驗證 MASK 的測試 | IM 單元／瀏覽器測試 |

## 5. 驗收（可判 PASS/FAIL）

1. 單元測試：MASK 材質輸出含 `alphaMode`、`alphaCutoff`，且 baseColorFactor alpha＝1；非 MASK 材質輸出位元組與修改前相同。
2. 單元測試：Cutouts 合成後，黑像素 alpha＝0、白像素 alpha＝255。
3. 實機：中埔案同一視角 Revit 截圖與 IM 寫實模式截圖成對，孔洞位置與密度大致一致。
4. 檢視器程式碼沒有任何沖孔圖案、孔徑、間距的硬編碼。
