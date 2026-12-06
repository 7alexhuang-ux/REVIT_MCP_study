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

匯出參數（使用者可調，不寫死）：`perforatedMask`（預設 true）、`perforatedAlphaCutoff`（預設 0.5）、`perforatedDiameterScale`（預設 1）。

## 3. 來源資料（2026-12-06 已實查）

**結論：資料存在，是 Metal 外觀的程序式沖孔，不是貼圖。**

| 項目 | 實查值（Revit 2025，中埔案 `AR_CPC_dev.rvt` 複本，pyRevit 唯讀腳本） |
|---|---|
| 板件 | 帷幕牆面板，WallType「Aluminium Sheet」，單層 0.0656 ft（2 cm），主模型 192 片（GLB 在剖切盒內 103 片）；幾何是 6 面實心薄板，**沒有真實孔洞** |
| 材質 | `Aluminum 1100-H14`（id 3687346），全模型只有它的 `metal_perforations`＝1 |
| 外觀資產 | `MetalSchema`：`metal_perforations`＝1、`metal_perforations_size`＝0.3、`metal_perforations_space`＝0.2、`metal_perforations_center`＝0.6875；`metal_perforations_shader` 連到 UnifiedBitmap，但 `unifiedbitmap_Bitmap` 為空（沒有貼圖檔），`texture_RealWorldScale`＝12 in |
| Revit 寫實模式 | 圓孔、交錯排列，孔可透視（影像 `docs/reports/imrevitperf_revit_panel.png`）。量測：列距 6.1 cm、同列孔距 24.3 cm、孔徑約 6.5 cm |
| 現行匯出器 | 只讀 diffuse 貼圖，完全沒讀 `metal_perforations_*`，孔洞資訊在匯出時丟失 |
| 改參數 | 不行：`AppearanceAssetEditScope` 對這種舊式 Metal 資產回 `The asset property is not editable`，所以圖樣對應只有單點校準 |

### 3.1 圖樣對應（單點校準，假設）

列距 s＝Space×Tile；同列孔距 4s；相鄰列錯開 2s；孔徑＝Size×Center×Tile（Tile＝12 in＝1 ft）。實作在 `PerforationPattern`，單元圖寬 4s、高 2s。UV 沿用 Revit 多邊形網格自帶的 UV（英尺），除以單元圖尺寸。

### 3.2 原先的檢查程序（保留，供其他材質用）

在 Revit **複本**上對「Aluminium Sheet」Curtain Panels（主模型 AR_CPC 內 103 個，Family＝Basic Wall）逐一查：

1. 面板材質是哪個（GLB 內為 `Aluminum 1100-H14`，**但不一定是 Revit 面板實際指定的材質**；先用 `GetMaterialIds` 對照）。
2. 該材質的 Appearance Asset 有沒有：`generic_cutouts`（Cutouts）連結的 UnifiedBitmap；`generic_transparency` 或其他透明貼圖。
3. 幾何本身有沒有真實孔：約 20 個板件有 664–897 個三角面（84 個只有 12 面），要確認那是孔還是曲面細分。
4. 完全沒有開孔資料 → **停下回報**（需 Revit 端修模型），不輸出假孔。

## 4. 實作切分

| 層 | 內容 | 驗證 |
|---|---|---|
| 純函式（不依賴 Revit） | `GltfBuilder` 支援 MASK＋alphaCutoff；`CutoutTexture.Compose`：把 Cutouts 灰階圖與底色合成 RGBA PNG | 單元測試（`MCP.Tests`） |
| Revit 端 | `RevitGltfExportContext.ReadPerforation` 讀 `metal_perforations_*`，`BuildPerforationImage` 合成單元圖、`AddMaskMaterial` 登記 MASK 材質；`export_report.json` 加 `perforatedMaterials`／`perforatedSkipped` | 已用 Revit 2025 複本查證資料；匯出路徑見報告 |
| IM 端 | 檢視器已依 D-345 呈現；如需，補一個以合成 GLB 驗證 MASK 的測試 | IM 單元／瀏覽器測試 |

## 5. 驗收（可判 PASS/FAIL）

1. 單元測試：MASK 材質輸出含 `alphaMode`、`alphaCutoff`，且 baseColorFactor alpha＝1；非 MASK 材質輸出位元組與修改前相同。
2. 單元測試：Cutouts 合成後，黑像素 alpha＝0、白像素 alpha＝255。
3. 實機：中埔案同一視角 Revit 截圖與 IM 寫實模式截圖成對，孔洞位置與密度大致一致。
4. 檢視器程式碼沒有任何沖孔圖案、孔徑、間距的硬編碼。
