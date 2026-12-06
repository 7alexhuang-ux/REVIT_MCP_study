# imrevitperfv：獨立驗收「沖孔板 alpha MASK」（imrevitperf 的驗收件）

> 日期：2026-12-06。驗收者＝8.ape／sonnet high／fresh（沒有參與建造）。不改產品程式。
> 被驗收：外掛 `imrevitperf`（6fe838e）、issue-manager `imrevitperf-im`（df918afd）。依據：Alex 2026-12-06 07:20 選 A（匯出器輸出 GLB `alphaMode=MASK`，檢視器不得畫假孔）。
> 分身：外掛 `C:\dispatch\wt\imrevitperfv`（分支 imrevitperfv，起點 imrevitperf）；IM `C:\dispatch\wt\imrevitperfv-im`（分支 imrevitperfv-im，起點 imrevitperf-im，`npm ci` 實體安裝）。
> **結論：8 點全 PASS，沒有擋板問題；有 3 項小提醒（§3）。** 沒有開 Revit：`C:\dispatch\REVIT_LOCK.txt` 存在（別的工作占用），依規定不開，改用 `C:\Temp\imrevitperf\perf_panel.glb`（48,844 bytes）驗證。

## 1. 逐點結果

| # | 驗收點 | 結果 | 證據 |
|---|---|---|---|
| 1 | 外掛 `dotnet test MCP.Tests` 0 失敗；Release.R24／R25 建置 0 錯誤 | **PASS** | `dotnet test MCP.Tests/RevitMCP.Tests.csproj`：失敗 0、通過 918、略過 2、總計 920（1 m 10 s）。`dotnet build MCP/RevitMCP.csproj -c Release.R24`、`-c Release.R25`：皆 0 個錯誤（警告 4,276／4,381 個，皆為既有警告）。⚠️ 用 `.sln` 加 `-c Release.R24` 會報 MSB4126（方案沒有這組態），要直接建 csproj。 |
| 2 | GLB：沖孔材質 MASK、alphaCutoff 0.5、有貼圖；玻璃與一般材質未變 | **PASS（玻璃另以單元測試佐證）** | `imrevitperfv_scripts/parse_glb.py` 解析 `perf_panel.glb`：3 個材質。`Aluminum 1100-H14`：`alphaMode:"MASK"`、`alphaCutoff:0.5`、`baseColorTexture:{index:0}`、`baseColorFactor` alpha＝1、extras `textured:true, cutout:true`。貼圖 `perforation_Aluminum_1100_H14`：256×128 PNG RGBA，alpha 孔洞（0）20.2%、實心（255）78.5%、抗鋸齒邊緣 1.2%（408 像素）。另兩個材質（Concrete、Aluminium_ALUPROF）沒有 `alphaMode`、沒有貼圖。⚠️ 這個剖切小範圍 GLB 裡**沒有玻璃**，所以玻璃 BLEND 不變是用單元測試 `OrdinaryMaterials_OutputUnchanged_NoMaskKeywords`（透明度 0.3 的材質仍輸出 `BLEND`、不含 MASK）與程式差異（`bucket.A < 0.999 ? BLEND` 只是改成三元式的第二支，邏輯相同）驗證。 |
| 3 | 只有 `metal_perforations=1` 才輸出 MASK、其他材質 0 變化 | **PASS** | 程式：`ReadPerforation` 只在 `metal_perforations` 為 `AssetPropertyInteger` 且值≠0 時回傳參數，否則回 null；`spec.Perforation != null && PerforatedMask` 才走 MASK 分支；失敗（參數不合理、貼圖超預算）退回一般材質並記入 `perforatedSkipped`，不造孔。`AddMaskMaterial` 沒貼圖時退回不透明。GLB：3 個材質只有 1 個是 MASK。單元測試 11 項（`PerforatedMaskTests`）全過。限制：驗證對象是剖切小範圍 GLB 與程式閱讀，**沒有整案重新匯出**（需要 Revit；鎖被占用）。 |
| 4 | IM vitest 0 失敗、tsc 0、build 成功、eslint 變更檔 0、`imrevitperf.spec.ts` 通過 | **PASS** | `npx vitest run`：413 檔通過／25 略過，6,219 測試通過／253 略過／**0 失敗**。`npx tsc --noEmit`：exit 0。`npm run build`（Next 16.4.6）：exit 0。`npx eslint --max-warnings 0` 對 3 個變更檔（`material-alpha.ts`、`viewer-material-alpha.test.ts`、`imrevitperf.spec.ts`）：exit 0、0 訊息。`tests/viewer/imrevitperf.spec.ts`（`VIEWER_PORT=9751`、`VIEWER_CPC_GLB` 指向 GLB 副本）：4 通過。 |
| 5 | 寫實／著色／一致色彩三模式孔都透光；沒有任何畫假孔程式 | **PASS** | 三張截圖親看（`imrevitperfv_shots/probe_*_1280x800.png`）：圓孔交錯排列、孔裡露出後面板件的灰色；板面中央區域的孔洞占比＝0.206（三模式相同，與貼圖 alpha 20.2% 吻合）。**負向對照**：暫時把 `material-alpha.ts` 還原成修改前（811ccee6）→ 一致色彩測試**失敗**（占比 0、期望 >0.08），寫實與著色仍過；還原回來後 4 項全過。證明測試真的在檢測、IM 的修正真的是一致色彩孔洞的原因。假孔檢查：`grep` `src/components/viewer3d`、`src/lib` 找 perforat／沖孔／punch／孔洞圖案／程式產生的 alphaMap／CircleGeometry，**viewer3d 內 0 筆**（只有 `material-alpha.ts` 的註解與 `cutoutProps`）；孔洞只來自 GLB 貼圖 alpha。 |
| 6 | 1280×800 與 390×844 截圖親看、scrollHeight／橫向溢出；pair 圖的「找不到樓層」浮窗判斷 | **PASS（浮窗＝測試環境正常提示，見 §3-①）** | 我自己的探測（`imrevitperfv_scripts/probe_viewer.spec.ts`，三模式×兩尺寸）：1280×800 的 scrollWidth×scrollHeight＝1280×800（無溢出、無捲動）；390×844＝scrollWidth 390、scrollHeight 1635（clientWidth 390，**不橫向溢出**；高 1635＝整頁內容比螢幕長，是檢視器頁面本身的長度，不是溢出）。 |
| 7 | ADR D-019 編號不重號；IM 只補記、沒新增 D 號 | **PASS（有一處文字筆誤，§3-②）** | 掃外掛全部本機分支與 `C:\dispatch\wt\*\docs\adr`：D-016＝imrevitexporter、D-018＝imrevitlinkwarn、D-019＝只在 imrevitperf（及從它分出的本驗收分支）、D-020＝imrevitmerge2v，D-017 空號；無重號。IM：`git diff 811ccee6..HEAD -- docs/ADR.md` 只新增一則「補記」段落（插在 D-345 之後），沒有新增 `## D-xxx` 標題。 |
| 8 | 規格補記格式符合「補記（日期，來源）」 | **PASS** | IM `docs/ADR.md` D-345 後：`**補記（2026-12-06，Alex）**`；`docs/spec/viewer3d.md` 第 155 行：`**補記（2026-12-06，Alex）**`。與同檔既有慣例（`補記 N（日期，工作名，來源）`）相容。 |

## 2. 其他驗證

- 工作樹乾淨：IM 驗收時還原了暫時改動（`git status` 無異動）；外掛分身只新增本報告與 `imrevitperfv_*` 證據檔。
- 沒有 push、沒動 main、沒部署、沒上傳 GLB。測試埠 9751（未登錄 `ports.json`，測完已釋放）。

## 3. 小提醒（都不擋）

1. **「找不到樓層，請到模型樹分頁新增」浮窗＝測試環境的正常空狀態，不會誤導孔洞判讀，但有兩點要知道。**
   - 成因：它是既有的「平面索引圖（key plan）」面板（`src/components/viewer3d/key-plan.tsx:651`，`ready && levels.length === 0` 才顯示）。測試用的是剖切小範圍 GLB，沒有樓層資料，所以顯示空狀態；面板是否展開由使用者設定決定（`readKeyplanOpen`，預設展開）。
   - 影響：1280 寬時蓋住畫面左下約 190×230 px，剛好蓋住截圖左下的板面（不影響右側與中央的孔洞判讀）；手機 390 寬時蓋住左半約一半的畫面。正式中埔案 GLB 有樓層資料時不會出現這個空狀態。
   - 建議（給 Alex／後續）：如果之後成對截圖要給人看，**先把平面索引圖收起來**再截圖；空狀態在手機上占太大是既有的畫面問題，與沖孔板無關，不在本件範圍。
2. **ADR D-019 內文有一處筆誤**：`docs/adr/D-019-perforated-alpha-mask.md` 第 5 行寫「IM 端對應決策…與本輪補記 D-1135」，但 IM 沒有 D-1135（補記是在 D-345 後面，結果檔也說沒新增 D 號）。建議改成「D-345 後的補記（2026-12-06，Alex）」。不影響功能；我是驗收者，沒有改。
3. **一致色彩模式的 MASK 材質會把貼圖 RGB 一併乘進去**（`cutoutProps` 在沒有獨立 alphaMap 時帶 `map`）。中埔案這片板的貼圖 RGB＝板色（srgb 約 0.957，近白），色差可忽略；但如果日後有「貼圖本身有顏色圖樣」的 MASK 材質，一致色彩模式可能出現圖樣顏色而不是純平色。現況不用處理，列入 ADR 後果備忘即可。

## 4. 沒有做的事（誠實）

- 沒有整案重新匯出中埔案、沒有 Revit 實機（鎖被占用；規則限制）。因此孔徑／列距的校準準確度、192 片板的整案表現、`export_report.json` 的 `perforatedMaterials`／`perforatedSkipped` 真實輸出，本驗收**沒有重驗**；那些仍靠原報告的單點量測（孔徑 6.29 算 vs 6.5 量、列距吻合）。
- 沒有跑 MCP-Server（TypeScript）：分身沒有 node_modules，新增的 3 個欄位只做了程式閱讀（`perforatedMask`／`perforatedAlphaCutoff`／`perforatedDiameterScale`，型別與預設值與 C# 端一致）。

## 5. 證據檔

- 報告腳本：`docs/reports/imrevitperfv_scripts/parse_glb.py`（GLB 解析）、`probe_viewer.spec.ts`（IM 檢視器探測，複製到 IM `tests/viewer/` 才能跑）。
- 截圖：`docs/reports/imrevitperfv_shots/probe_{realistic,shaded,consistent}_{1280x800,390x844}.png`。
- 暫存：`C:\Temp\imrevitperfv\`（測試與建置 log、GLB 副本），Alex 看完可刪。
