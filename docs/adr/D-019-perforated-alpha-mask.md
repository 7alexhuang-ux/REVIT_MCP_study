# ADR D-019（沖孔板）：匯出器把沖孔／開孔輸出成 GLB 材質 alphaMode=MASK＋貼圖，檢視器不畫假孔

> 文件性質：架構決策紀錄。日期：2026-12-06。分支 `imrevitperf`。
> 編號：已掃本機 `C:\dispatch\wt\*\docs\adr\`，最大為 D-018（imrevitlinkwarn 分支）、D-016（imrevitexporter），D-017／D-019 空號，取 D-019。
> 規格：[PERFORATED_PANEL_EXPORT.md](../PERFORATED_PANEL_EXPORT.md)。IM 端對應決策：issue-manager `docs/ADR.md` D-345（檢視器忠實呈現 alphaMode）與本輪補記 D-1135。

## 背景

CPC 中埔案的沖孔鋁板在 Revit 裡是用「沖孔貼圖＋透明」模擬，不是真的幾何孔。issue-manager 3D 檢視器寫實模式看不到孔：D-345 實查正式 GLB（`cpc.glb`）60 個材質、13 張貼圖，沒有任何材質帶 `alphaMode=MASK`，只有 4 個玻璃是 BLEND。孔洞資訊在匯出時就丟了。

2026-12-06 07:20 Alex 選 **A：改 Revit 匯出器**，把沖孔／開孔輸出成 GLB 材質 `alphaMode: MASK` ＋貼圖；**檢視器不得畫假的孔**（沿用 D-345 ②）。

本輪實查（唯讀，GLB 與 `cpc.elements.json`，不開 Revit）：
- 疑似板件是 103 個 Curtain Panels，Family 為 `Basic Wall`、Name 為 `Aluminium Sheet`，全在主模型 `(host)`（AR_CPC.rvt）。
- 三角面數：84 個只有 12 面（實心方塊），其餘約 20 個 664–897 面（有細分或真實開孔幾何的可能，**未查證**）。
- 現行匯出器（`RevitGltfExportContext.cs`）只讀外觀資產的 diffuse／color 的 UnifiedBitmap；**沒有讀 `generic_cutouts`（Cutouts，沖孔常用）、也沒有讀透明度貼圖**；材質透明只來自 `node.Transparency`，輸出為整面 BLEND。

## 決策

1. **GLB 材質新增 MASK 模式**：材質帶 `alphaMode:"MASK"`、`alphaCutoff`（預設 0.5，可調），`baseColorFactor` alpha＝1，孔洞由 `baseColorTexture` 的 alpha 通道提供（PNG RGBA）。BLEND（玻璃）行為不變。
2. **來源資料（2026-12-06 已在 Revit 2025 複本實查，見規格 §3）**：中埔案的沖孔是 **Metal 外觀的程序式沖孔**（`metal_perforations`＝1，加 `size`／`space`／`center`），**沒有貼圖檔**，板件幾何是實心薄板。匯出器依這三個參數與圖樣貼圖尺寸（`texture_RealWorldScaleX`）合成可重複的 alpha 單元圖（圓孔、交錯排列）。另外保留貼圖式 Cutouts（`generic_cutouts`／`surface_cutout`）為後續擴充，本輪未接。沒有開孔參數或參數不合理時**不猜、不造孔**，維持現況輸出，並在 `export_report.json` 的 `perforatedSkipped` 記原因。
3. **貼圖尺度**：Cutouts 貼圖的 `texture_RealWorldScaleX/Y` 決定 UV 重複；與 diffuse 尺度不同時以 Cutouts 的為準，顏色改用材質平色（不拼接兩張不同尺度的貼圖）。
4. **檢視器不畫假孔**：IM 端已依 D-345 完整依 `alphaMode` 呈現；本決策不在檢視器加任何沖孔圖案、孔徑、間距的硬編碼。
5. **使用者可調（ALEX RULE）**：是否啟用 MASK 輸出、`alphaCutoff`、孔徑倍率為匯出參數（`export_web_compare` 的 `perforatedMask`、`perforatedAlphaCutoff`、`perforatedDiameterScale`），不寫死。孔徑、列距的來源是 Revit 材質自己的參數，不是匯出器自創的數字。
6. **圖樣關係是單點校準（誠實標示）**：Revit API 不允許改這種舊式 Metal 資產的參數（`The asset property is not editable`），沒辦法取第二個資料點。目前對應：列距 s＝Space×Tile（Tile＝圖樣貼圖尺寸，12 in＝1 ft）、同列孔距 4s、相鄰列錯開 2s、孔徑＝Size×Center×Tile。中埔案 Aluminum 1100-H14 同視角量測：列距 6.1 cm（算得 6.10）、孔徑約 6.5 cm（算得 6.29）。其他材質的孔徑／間距是否也照此對應，**未驗證**。

## 理由

- 孔洞真相在 Revit 材質；匯出端補齊資訊是 D-345 已定的唯一正解。
- MASK 比 BLEND 便宜（不排序、不增加每格運算），也符合 glTF 對「硬邊孔洞」的語意。
- 沒有開孔資料就硬畫孔會讓檢視器和 Revit 不一致，違背「同一視角成對比對」的驗證目的。

## 後果

- 已匯出的舊 GLB 在重新匯出前仍是實心板。
- 若 Revit 材質根本沒有開孔資料（孔是別的手法，例如貼在板上的 decal 或只在某視圖的填滿圖樣），本決策的實作無法生效，需 Revit 端修模型，回報 Alex。
- 2026-12-06 狀態：匯出器已能讀 Metal 程序式沖孔並輸出 MASK（`PerforationPattern`、`CutoutTexture`、`RevitGltfExportContext`）；`MCP.Tests` 918 項通過、`Release.R24` 建置 0 錯誤。實機（新匯出中埔案 GLB 與 IM 檢視器成對比對）見報告 `docs/reports/2026-12-06_imrevitperf.md`。
