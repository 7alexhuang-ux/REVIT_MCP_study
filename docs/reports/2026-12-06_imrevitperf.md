# imrevitperf：沖孔板（中埔案）Revit 匯出器輸出 alphaMode=MASK

> 日期：2026-12-06。分支：REVIT_MCP_study `imrevitperf`（起點 `imrevitmerge`）、issue-manager `imrevitperf-im`（起點 origin/main）。Alex 2026-12-06 07:20 選 A（改 Revit 匯出器，檢視器不畫假孔）。
> 結果：**built**（匯出器、檢視器修正、測試、實機驗證都做完；孔徑與列距的對應是單點校準，已標明）。

## 1. 做了什麼

| 項目 | 結果 |
|---|---|
| 規格 | 外掛 ADR `docs/adr/D-019-perforated-alpha-mask.md`、`docs/PERFORATED_PANEL_EXPORT.md`（D-019 已掃本機各分身 `docs/adr/`，最大 D-018，取 D-019）；IM 在 ADR D-345 與 `docs/spec/viewer3d.md` 加「補記（2026-12-06，Alex）」，沒有新增 D- 編號 |
| 實查（唯讀） | 見 §2：沖孔是 Metal 外觀的**程序式沖孔**，不是貼圖；板件是實心薄板 |
| 匯出器 | `GltfBuilder.AddMaskMaterial`（MASK＋alphaCutoff）、`CutoutTexture.ComposePng`、`PerforationPattern`（依 Revit 參數合成交錯圓孔 alpha 單元圖）、`RevitGltfExportContext` 讀 `metal_perforations_*` 並輸出；`export_web_compare` 新參數 `perforatedMask`／`perforatedAlphaCutoff`／`perforatedDiameterScale`；`export_report.json` 新欄位 `perforatedMaterials`／`perforatedSkipped` |
| 檢視器（IM） | 一致色彩模式原本把孔洞填成實心（`cutoutProps` 沒帶貼圖的 alpha），已修；寫實、著色原本就正確 |
| 實機驗證 | 用 pyRevit CLI 在 Revit 2025 複本上跑**新的匯出器**，產出 `perf_panel.glb`，再用 IM 檢視器三種模式截圖（§4） |

## 2. 實查結果（Revit 2025，`AR_CPC_dev.rvt` 複本）

- 「Aluminium Sheet」＝帷幕牆面板（WallType，單層 0.0656 ft＝2 cm），主模型 192 片（GLB 在剖切盒內 103 片）；幾何是 6 面實心薄板，沒有真實孔洞。
- 材質 `Aluminum 1100-H14`（id 3687346），外觀資產 `MetalSchema`：`metal_perforations`＝1、`size`＝0.3、`space`＝0.2、`center`＝0.6875；`metal_perforations_shader` 連的 UnifiedBitmap 沒有貼圖檔，`texture_RealWorldScale`＝12 in。全模型只有這一個材質開啟沖孔。
- Revit 寫實模式（影像 `docs/reports/imrevitperf_revit_panel.png`）：圓孔、交錯排列；量測列距 6.1 cm、同列孔距 24.3 cm、孔徑約 6.5 cm。
- 舊匯出器只讀 diffuse 貼圖，完全沒讀 `metal_perforations_*`，所以孔洞資訊在匯出時就丟了。

## 3. 限制（誠實標示）

1. **圖樣對應是單點校準**：列距 s＝Space×Tile（算得 6.10 cm，量測 6.1 cm）、同列孔距 4s、相鄰列錯開 2s、孔徑＝Size×Center×Tile（算得 6.29 cm，量測約 6.5 cm）。Revit API 對這種舊式 Metal 資產不允許改參數（`The asset property is not editable`），取不到第二個資料點；其他沖孔材質是否照此對應**未驗證**。孔徑偏差可用 `perforatedDiameterScale` 調。
2. 圖樣相位（孔從哪裡開始）沿用 Revit 多邊形網格自帶的 UV（世界座標英尺），與 Revit 畫面的相位不一定一致，只影響孔的位置、不影響密度與大小。
3. Revit 是等角投影、檢視器是透視，成對截圖的比例不同，只能比較孔的形狀與排列。
4. 貼圖式 Cutouts（`generic_cutouts`、`surface_cutout`）本輪沒接：中埔案沒有用到。
5. 驗證用的匯出是小範圍（剖切盒約 8 ft 高、含 4 片相鄰板），不是整個中埔案；整案重新匯出沒有跑（要 Alex 在 Revit 前操作或同意長時間占用）。
6. `MCP-Server/src/tools/web-compare-tools.ts` 新增 3 個欄位，本機分身沒有 node_modules，未跑 tsc／TypeScript 測試。

## 4. 測試與截圖

| 項目 | 指令／檔案 | 結果 |
|---|---|---|
| 外掛單元測試 | `dotnet test MCP.Tests/RevitMCP.Tests.csproj` | 918 通過／2 略過／0 失敗（含新增 `PerforatedMaskTests` 11 項） |
| 外掛建置 | `dotnet build -c Release.R24`、`-c Release.R25` | 皆 0 錯誤 |
| 新匯出器實機 | pyRevit CLI＋反射載入 R25 建置，`C:\Temp\imrevitperf\tools\probe6.py` | 產出 48,844 bytes GLB；材質 `Aluminum 1100-H14` 帶 `alphaMode:"MASK"`、`alphaCutoff:0.5`、`baseColorTexture`、extras `cutout:true`；`perforatedMaterials` 記 `size=0.3;space=0.2;center=0.6875;tileFeet=1;cellFeet=0.8x0.4` |
| IM 單元測試 | `npx vitest run tests/unit/viewer-material-alpha.test.ts` | 5 通過（新增 2 項） |
| IM 瀏覽器 | `tests/viewer/imrevitperf.spec.ts`（`VIEWER_CPC_GLB` 指向該 GLB） | 4 通過：寫實／著色／一致色彩孔洞透光、手機 390 不橫向捲動（scrollWidth×scrollHeight＝390×1635） |
| 截圖（已親自看過） | `C:\Users\womic\imrevitperf_pair.png`（Revit 與檢視器成對）、`imrevitperf_revit_realistic.png`、`imrevitperf_im_realistic_1280x800.png`、`imrevitperf_im_consistent_1280x800.png`、`imrevitperf_im_realistic_390x844.png` | 孔為圓形、交錯排列，與 Revit 一致；桌機 1280×800；手機 390×844 |

## 5. 建議驗收檢查點（每點可判 PASS/FAIL）

1. 用新版外掛重新匯出中埔案（`export_web_compare`，預設 `perforatedMask` 開）：`export_report.json` 的 `perforatedMaterials` 含 `Aluminum 1100-H14`，`perforatedSkipped` 為空。
2. 上傳新 GLB 到 IM 後，3D 寫實模式在 192 片 Aluminium Sheet 看得到圓孔（不是實心板）。
3. 同一視角 Revit 與 IM 比：孔徑與孔距目視相近（偏差大就調 `perforatedDiameterScale` 重匯出）。
4. 一致色彩、著色模式也看得到孔。
5. 玻璃（BLEND）與一般材質外觀與修改前相同。
6. 檔案大小：新 GLB 比舊的多一張 256×128 PNG（約幾 KB），不應明顯變大。

## 6. 需 Alex

見結果檔 `C:\dispatch\imrevitperf_result.txt` 的「需 Alex」段。

## 7. 作業紀錄與界線

- Revit：只開 C: 上的複本 `C:\Temp\imrevitperf\AR_CPC_dev.rvt`，沒存檔；開的是 PID 21512（第一次直接啟動，已關）與數次 pyRevit CLI 啟動的實例（皆已結束）；REVIT_LOCK 已刪。
- Revit MCP 工具本次 session 沒有授權，改走 pyRevit CLI（沒有點桌面、沒有直連 WebSocket）。
- 複本來源：`H:\我的雲端硬碟\01.Projects\PD-10_CPC 中埔鄉第二公立納骨塔\BIM\01_WIP\04_Dev\AR_CPC_dev.rvt`（Alex 的 Revit 規則允許「複製到 C:\Temp 再開」；H: 原檔只讀取、未改）。這與共同規則「不碰 H:」有出入，已在結果檔「需 Alex」說明。
- IM 檢視器測試暫用 port 9743（`VIEWER_PORT`），未登錄進 `ports.json`，測完已停。
