# 變更日誌 (Changelog)

所有重要的專案變更都會記錄在此檔案中。

格式基於 [Keep a Changelog](https://keepachangelog.com/zh-TW/1.0.0/)。

---

## [Unreleased]

### 變更 — main 併入 upstream/main（2026-12-13）；自家功能與上游新工具並存

- main 先併入 grading-workflow-v2，再併入 upstream/main（shuotao 上游 729b28a）。工具 321、Domain 129、Skill 71（依原始碼重算）。
- 功能區：Add-Ins「MCP Tools」面板保留上游原版（服務開關含狀態圖示、日誌、設定、切換/釋放連線、AI 助手），自家功能在「黃道資訊」頁籤（Issue Manager 連線與上傳、相機管理、整地圖說）。
- Revit 2022／2023 維持停止支援（ADR D-048）；新增上游的 Revit 2027（Release.R27）設定，R27 未建置驗證。
- list_cameras 同時保留自家的 BuildCameraList（相機變動推送共用）與上游的 summaryOnly／limit／offset 分頁。
- 修上游 tests/RevitMCP.Tests.Markdown 的測試字串（含家目錄路徑樣式，觸發 QA 3-4）。

### 新增 — 獨立外掛 RevitDrawingExport：2D 圖說匯出（標準答案）＋離線渲染與疊圖驗收（2026-12-08）

- **新增 `DrawingExport/`（獨立外掛，不動 RevitMCP.dll）**：用 `CustomExporter`＋`IExportContext2D` 把 Revit 視圖匯出成帶元件 ID 的 2D JSON（schema `revit-drawing2d` v1）。每條線帶元件索引（ElementId／UniqueId／類別／族群類型／連結實例）、線寬（`w`＋換算毫米 `wmm`、推定筆號 `pen`）、RGB 顏色、線型（PatternId→名稱＋dash 段長＋`dashMm`）、透明度、半色調旗標 `ht`；文字帶位置／方向／字高／字型／對齊；填充多邊形帶解析後的圖樣（前景／背景、顏色、來源）；頂層 `fillPatterns` 表記填充圖樣名稱與線族；視圖座標系、裁剪框、**實際套用的 View Range（各平面絕對高度＋參照樓層）／剖面框**。每條線另有線類別 `cut／projection／symbol／annotation／unknown`：註記由類別判定（信心高），切面／投影由「同類別線寬排序＋類別物件樣式筆號」推定（信心中），`symbol` 沒有可靠證據，一律 `unknown`。
- 本機服務 `127.0.0.1:8973`（WebSocket＋HTTP POST，協定同 RevitMCP；已登錄 ports.json；被占用時安靜略過）。指令：`ping`、`list_sheets`（含視埠位置）、`export_view_2d`（`export_sheet_2d` 預留，回錯誤說明）。`export_view_2d` 可選覆寫參數 `viewRange`（頂／切／底／視圖深度＝參照樓層＋偏移 mm）與 `section`（原點、方向、寬、高、far clip）：在 TransactionGroup 內複製來源視圖→脫離樣板→套用覆寫→匯出→RollBack，不留改動。格式、API 拿不到的項目與未驗證項目見 `DrawingExport/docs/schema.md`（§15、§16）。
- **新增 `DrawingExport/tools/`（Python）**：`render2d.py`（JSON→PNG／SVG、依線寬／顏色／虛線／填充／文字畫圖，可輸出像素→元件的 ID map 供抽測）；`compare.py`（對位＋逐類別召回率／多畫率／overlay／各類別裁切圖，支援 JSON 對 PDF 與 JSON 對 JSON，門檻不過 exit 2）；`attrs.py`（向量屬性比對：每條配對成功的線段檢查線寬 ±0.05 mm／線型／顏色／半色調，輸出線寬不符／線型不符／顏色不符／多畫／漏畫的比例與清單，填充比面積 IoU／圖樣／顏色）；`make_fixture.py`（離線假資料，含刻意不符的線寬、線型、顏色、填充圖樣）。
- `DrawingExport/deploy.ps1`：Revit 開著就拒絕、先備份、雜湊驗證（本次未執行）。
- 單元測試 `DrawingExport.Tests` 29 通過（線型段長換算、曲線細分、視圖座標投影、JSON 序列化、線類別與筆號推定、填充樣式解析、View Range／剖面框輸出）；R24 建置 0 錯誤。**未部署、未開 Revit 實測**：線寬／線型／文字單位、半色調推定、填充走哪條回呼與圖樣來源、臨時視圖覆寫流程、連結模型行為等皆待實機驗證。

### 新增／修正 — RevitDrawingExport 0.2～0.7.6：Plan Region、符號直取、探針、剖面覆寫、圖面屬性規則匯出、實機失敗修正（2026-12-08～09）

- **0.2～0.4**：`planRegions[]`（Plan Region 邊界與 View Range 原始值）、族群實例變換 `transform`（`tools/family_symbols.py` 反算符號）、連結模型視圖設定 `links[]`、元件 3D 外框與樓層、相依視圖改從主視圖讀 Plan Region 與 Underlay。
- **0.5.0**：新增唯讀指令 `inspect_elements`（逐元件參數／類型參數）；修正覆寫路徑在交易外 `Regenerate` 造成的實機失敗；主模型 Plan Region 改以全文件 `OwnerViewId` 收集（含被隱藏者，新增 `hiddenInView`）。
- **0.6.0**：新增唯讀指令 `export_family_symbols`（`Options{View}`＋`GetSymbolGeometry／GetInstanceGeometry`，翻轉由 `GetTotalTransform` 與 `GeometryInstance.Transform` 推導）、`Core/SymbolMath`、`tools/compare_symbols.py`、`tools/run_family_symbols.ps1`。
- **0.7.0**：①多出線診斷（弧線細分量測假象、同型鏡像實例、實體線不在曲線裡、植栽十字）；②`export_family_symbols` 改鏡像等價分群（`SymbolMath.ClusterMirror`，不偷看圖面），真不同符號各成一筆 `types[]`（`#vN`），符號線附 `z0／z1／vis／elem`，選項 `includeSolidFootprints`；③新指令 `probe_plan_regions` 與 `export_view_2d.probePlanRegions`（TransactionGroup 內臨時探針量 Plan Region 實際剖切面／最低有顯示高度，一定 RollBack）；④`tools/diag_symbols.py`。單元測試 35 通過。
- **0.7.0 實機結果（Revit 2024 Snowdon A101 L1，2026-12-09 01:03）**：符號 1a 門 recall 46.6%／extra 0.4%、衛浴 82.7／1.4、全部 63.0／7.3（0.6 為 48.1／32.2），`flipDerivedFailed=0`、`flipDisagreesWithGeometry=0`；1b（實體輪廓）門不變 46.6%、衛浴 85.6／1.6、新增柱／場地等類別使全部降為 17.8／18.5。**探針失敗**：放牆探針跳出模態錯誤框「Can't make Wall」（只有 Cancel），`Regenerate` 丟 `RegenerationFailedException`，整個指令 10 分鐘（＝對話框等人按）後失敗，無輸出。
- **0.7.1（修正）**：①探針每個交易掛 `IFailuresPreprocessor`（警告刪除；錯誤刪出錯元件，不行才回滾該批）＋`SetClearAfterRollback`／`SetForcedModalHandling(false)`，不再出現模態框，失敗訊息彙整在回傳 `failures`；②探針元件預設改 DirectShape（Generic Models 長方體，不經牆的複合層／接合運算；`probeKind=auto` 失敗才改牆，牆改選單層、厚度最接近 0.25 ft 的類型）；③分批放（每據點每批 12 個，量完刪）、`maxSeconds`（預設 300）與 `maxProbes`（預設 1000）上限，超時回傳已量到的部分；④判讀修正：剖切面以上有顯示也算單調，新增 `aboveCutShown`（0.7.0「剖切面以上不顯示」的假設不成立）；⑤門符號缺線診斷：缺的全是**實體的邊**（門框小矩形、門扇兩條長邊），不是牆開口邊或子類別可見性；0.7.0 的門 83 個實體 0 輪廓且無錯誤（原因未確認），0.7.1 放寬收下條件、加平面面備案並逐實體輸出 `solidDiag`；⑥植栽十字：原點高於剖切面的植栽，Revit 不畫其模型線十字，`dropAboveCutCategories`（預設 `OST_Planting`）略過這些實例（經驗規則，13 棵單一範例）。規格見 `DrawingExport/docs/schema.md` §20～21，驗證步驟 `DrawingExport/docs/verify_0.7.1.md`。R24 建置 0 錯誤、單元測試 35 通過。**未部署、未實機驗證**（DirectShape 探針是否被判成切／投、門實體為何 0 輪廓、`Can't make Wall` 的原因，都待實跑）。
- **0.7.2（修正）**：①實體輪廓改分類別（`solidFootprintCategories`，預設門＋衛浴；0.7.1 全類別使「全部」62.3/3.2 → 18.7/15.7）；②門缺的線＝實體薄片（`vol=0 faces=1`，切面輪廓片）被 z 篩掉：薄片 z 判斷改含邊界、直接取平面面，新參數 `planRegionRanges` 讓 Plan Region 內的門用區域的剖切面／下緣；③牆探針 176 支失敗但 `failures.byMessage` 空：失敗處理選項改在 `Start()` 前設、另訂閱 `FailuresProcessing` 事件記錄訊息；④`controlMatch` 判讀改為「剖切面∈最高有顯示探針區間」（DirectShape 沒有 `cut` 狀態）；⑤`regions` 直接輸出 `cutFt／bottomFt` 區間與 `bestGuess`。規格 `DrawingExport/docs/schema.md` §22，驗證 `DrawingExport/docs/verify_0.7.2.md`。R24 建置 0 錯誤、單元測試 35 通過。**未部署、未實機驗證**。
- **0.7.2 實機結果（Revit 2024 Snowdon A101 L1，2026-12-09 02:02）**：探針 `controlMatch=true`、四區 `confidence=high`、`probesLostToFailures=0`；符號全部 68.9／2.9、門 76.3／0.3（目標 ≥ 90）、衛浴 94.4／1.4；D2b 參數矩陣發現 `section.originMm`／`viewDir` 在 Section 視圖不生效（`View.CropBox` 的 Transform 永遠被忽略）。
- **0.7.3（修正）**：①剖面覆寫改用 `ViewSection.CreateSection` 建暫存剖面（TransactionGroup 內，匯出後 RollBack），位置（沿視向平移）、方向（反向）、`widthMm`／`heightMm`、`farClipOffsetMm` 可覆寫，並複製來源視圖的樣板、詳細程度、V/G 覆寫、相位、隱藏元件；回傳 `view.sectionOverride`（實際值與吻合旗標）；②門再補：剖切面以上的薄片（門框外框，25 片）若實例原點在剖切面以下就收下，離線估算門缺線 113 → 約 32 ft（約 93%，**未實測**）；③探針 `RollBack` 失敗重試一次，元件數有變或 RollBack 失敗時 `ok=false`；④抽出純函式 `ProbeMath`／`SectionMath` 並補單元測試（總計 65 通過）。規格 `DrawingExport/docs/schema.md` §23，驗證 `DrawingExport/docs/verify_0.7.3.md`。R24 建置 0 錯誤。**未部署、未實機驗證**。
- **0.7.4（修正）**：①剖面覆寫的 `CreateSection` 輸入約定修正——0.7.3 實機 id／shiftP／shiftM／flip／far 全部方向反向、近面落在遠裁面；原因是 CreateSection 把輸入的 BasisZ 當成「看向的方向」（讀回 (X,Y,Z)＝(−輸入X, 輸入Y, −輸入Z)、世界體積不變），0.7.3 把讀回約定當輸入而轉了 180°；新增 `SectionMath.ToCreateSectionInput`，並在建立後讀回自我檢查（不符就改用舊輸入重建）；②屬性複製：id 案的元件數與 plain 相同，線數差異判斷多數來自方向反向（推論），另新增逐類別／過濾器的 V/G 核對補洞（`overrideLog` 的 `section.vgCheck`）；③`export_view_2d`／`export_family_symbols` 對植栽（OST_Planting，含 RPC）輸出 `canopy`（`bbox3d`、型別名、名稱像樹冠／直徑的參數），供網頁合成樹冠圓；④單元測試 90 項。規格 `DrawingExport/docs/schema.md` §24，驗證 `DrawingExport/docs/verify_0.7.4.md`。R24 建置 0 錯誤。**實機（主線 02:50 部署）**：sec074 五案 `originOk／dirOk／farOk` 全 true，`id` 線數相對 plain +0.7%；門符號 98.4／0.2；V/G 逐類別核對實際沒執行（`categories=0`），見 0.7.5。
- **0.7.5（修正）**：①暫存視圖 `RollBack` 失敗重試一次，並比對匯出前後模型元件數；失敗或元件數不同＝`rolledBack=false`、`Success=false`（輸出 JSON 改在 RollBack 後才寫）；②V/G 核對不再以 `CanCategoryBeHidden` 當前置條件（0.7.4 實機因樣板控制而 `categories=0`＝沒比，推測），改讀兩邊有效值比對，並記 `section.vgTemplate`／`vgFilters`；過濾器缺 16 個判斷為正常（新建剖面本來沒有，已由補洞補上）；③匯出時排除暫存剖面線自身（`tempViewSelfSkipped`），恆等覆寫與 plain 仍非逐線相同（容差 ±2%）；④單元測試 90 項。規格 `DrawingExport/docs/schema.md` §25，驗證 `DrawingExport/docs/verify_0.7.5.md`。R24 建置 0 錯誤。**實機（主線 03:01）**：sec075 五案全對、`rolledBack=true`、`vgCheck categories=779`（`templateLocked` 48）；暫存剖面自身元素過濾未生效，見 0.7.6。
- **0.7.6（新增＋修正）**：①新增唯讀指令 `export_styles`，直接匯出 Revit 的圖面屬性規則：全部類別／子類別的物件樣式（切面／投影線寬筆號、線色、線型、材料）、線型定義（段長）、填充圖樣定義（Drafting／Model、線族角度／間距／偏移）、材料表面／切面填充、該視圖的類別／過濾器覆寫、視圖比例與詳細程度、元件層級覆寫（`View.GetElementOverrides`，含件數統計），網頁不必再從匯出線歸納；②線寬表（筆號→毫米）查證 RevitAPI 2024.3.60 **沒有公開 API**，新增 `probe_line_weights`（暫存視圖畫 1–16 號筆的線、讀 `LineWidth`、RollBack）校準出 `tableMm` 與「線寬表是否隨比例改變」，`tools/check_line_widths.py` 驗證匯出檔 `wmm` 是否就是該比例的線寬表值（離線推論：既有 8 份 1:96 匯出只有 7 個離散值，符合表值，但無法判斷隨比例）；③修正暫存剖面自身元素過濾：根因是剖面線是 Viewer 元素（不是視圖 id；以建視圖前後 OST_Viewers 差集取得），0.7.5 只排除視圖 id；④單元測試 99 項。規格 `DrawingExport/docs/schema.md` §26，驗證 `DrawingExport/docs/verify_0.7.6.md`。R24 建置 0 錯誤。**已部署並實機驗證（2026-12-09 03:16）**：`probe_line_weights` 64／64 量到、線寬表隨比例改變（1:96 與 1:100 相同）、`CustomExporter` 不能匯出 Drafting 視圖而自動改用 plan；`check_line_widths` 15111／15111 線命中（結論措辭：匯出線寬＝Revit 給該筆號在該比例的值，紙面毫米另待 PDF／UI 對照；`pen` 欄位為類別推定、不可信，以 `wmm` 為準）；sec076 五案全對、`tempViewSelfSkipped`＝1；A101 L1 元件層級覆寫 total＝0。
- **0.7.7（新增＋修正）**：①新增唯讀指令 `export_grids`，直接從模型匯出一張視圖的軸線定義（`Grid.GetCurvesInView` 視圖內範圍、`Grid.Curve` 模型範圍、`IsBubbleVisibleInView` 兩端軸號圓、`GetLeader` 折彎、2D／3D 範圍狀態、多段軸線、Grid 類型參數與軸號圓族群大小），輸出格式＝網頁端 `GridsFile`（`drawing2d-grids`、公尺、`source.kind: plugin-export_grids`），網頁不必再從答案線反推軸線；②修正註記族群符號（Grid Head 圓、Door／Room／Wall／Planting Tag 框、Generic Annotation）的線座標：根因是這類符號內的線端點在回呼當下已是最終座標，卻又被帶比例（×視圖比例）的實例變換套了一次（A101 L1 離線推算：軸號圓圓心＝真圓心×97、半徑＝真半徑×96），現在不再套用，輸出多 `view.annotationSymbolCoordFix`；③0.7.6 審查待修：`check_line_widths.py` 補筆號核對、`penNumbersUsed` 濾掉 <1、材料無圖樣不輸出 `surfaceFg` 等、文件措辭收斂；④新增 `tools/run_grids.ps1`、`tools/check_grids.py`。規格 `DrawingExport/docs/schema.md` §27，驗證 `DrawingExport/docs/verify_0.7.7.md`。單元測試 99 項（既有，全過）；R24 建置 0 錯誤。**未部署、未實機驗證**。
- **0.7.8（修正）**：`export_grids` 的軸號圓位置差 8 ft 與圓數 22 對 21：根因是 `viewPath` 取了 `GetCurvesInView(Model)`，但圖面實際畫的線是 ViewSpecific 曲線（A101 L1 的 16 條全相同，Model 曲線每端少 8 ft）；另 `Dimension Reference` 類型（NE Corner）沒有 Grid Head 符號卻回報軸號圓。現在 `viewPath` 一律取 ViewSpecific、`bubbleEnd0／1` 排除無符號類型（原始旗標放 `bubbleApiEnd0／1`）；`check_grids.py` 離線核對 A101 L1：推算 21 個圓心全落在圖面圓心 ≤ 0.5 ft、圓數 21＝21。`run_grids.ps1` 修正含中文回應的 JSON 解析失敗（改 UTF-8 讀檔）。規格 `DrawingExport/docs/schema.md` §27.5，驗證 `DrawingExport/docs/verify_0.7.8.md`。R24 建置 0 錯誤，**未部署、未實機驗證**。
- **0.7.9（新增）**：新增唯讀指令 `export_tags`（視圖內全部標籤：被標元件 uid、標籤頭位置、引線端點／折點、顯示文字、標籤族群類型）與 `export_dimensions`（視圖內全部尺寸：尺寸線、各段數值與文字位置、參照的元件 uid＋參照種類＋面法向、類型樣式），供網頁端用 `resolveDimension` 重算尺寸、重畫標籤；座標每點 `{xy（世界公尺）, uv（視圖公尺）}`，同 `export_grids`。API 查不到的欄位為 `null` 並列在 schema §28.4、§29.4。另補 0.7.7／0.7.8 審查待補（文件）。新增 `tools/run_annot.ps1`、`tools/check_annot.py`。規格 `DrawingExport/docs/schema.md` §28～§29，驗證 `DrawingExport/docs/verify_0.7.9.md`。單元測試 99 項（既有，全過）；R24 建置 0 錯誤，**未部署、未實機驗證**。
- **0.7.10（修正）**：0.7.9 主線實測三問題。①`export_tags` 漏 14 個 Room Tag：`RoomTag`／`AreaTag`／`SpaceTag` 不能用 `OfClass(具體類別)`（Revit 丟 `ArgumentException`，警告其實已在 `warnings`），改 `OfClass(IndependentTag)`＋`OfClass(SpatialElementTag)`＋三個類別（`OST_RoomTags`／`OST_AreaTags`／`OST_MEPSpaceTags`）補收、依 id 去重；②`export_dimensions` 的 `curve` 沒有 `points`（C 項 0／15）：根因是線性尺寸的 `Dimension.Curve` 為無限長直線（`IsBound＝false`），不是核對腳本錯；改以各段 `Origin` 沿線方向的位置 ± 該段長度／2 的範圍補兩端點（`pointsKind＝spanExtent`，離線驗證 15／15 距離 0.000 ft）；③新增 `valueStringDisplay`（`DimensionType.GetUnitsFormatOptions`＋`UnitFormatUtils.Format`，圖面是 `44' - 4 3/8"`、`Dimension.ValueString` 是 `4 13/32"`），原 `valueString` 保留；是否等於圖面**待實機**。`check_annot.py` 改優先比 `valueStringDisplay`、curve 缺 points 時明示。規格 `DrawingExport/docs/schema.md` §30，驗證 `DrawingExport/docs/verify_0.7.10.md`。單元測試 99 項（既有，全過）；R24 建置 0 錯誤，**未部署、未實機驗證**。
- **0.7.11（新增）**：新增唯讀指令 `export_view_markers`（Views 類別視圖標記：剖面線、立面標記、詳圖／放大平面框）。直接匯出標記元件（`OST_Viewers`、`ElevationMarker`）、其對應視圖與父視圖（callout）、編號文字（Detail Number／Sheet Number）、元件與類型參數（Section Tag、Broken Section Display Style…）、在本視圖的實際幾何（`get_Geometry(Options{View})`，每條曲線附類別／子類別、筆號、顏色、線型）與 `bbox`；立面標記含圓心與四個方向各自的視圖、朝向（`ViewDirection` 取反）、箭頭 Viewer。沒有幾何時附 `derived`（CropBox 推的剖面線兩端點、callout 框；非 Revit 實際畫的線）。座標每點 `{xy 世界公尺, uv 視圖公尺}`。**最大風險（未驗證）**：Viewer 元件 `get_Geometry` 是否回傳剖面線與標頭線；Viewer→視圖沒有直接 API（改用 `GetDependentElements` 反查）；`IsViewerVisible` 在 2024 API 文件查不到。純函式 `ViewMarkerMath`＋單元測試 6 項（共 105 項）；`tools/run_markers.ps1`、`tools/check_markers.py`（含離線 `--selftest`）。規格 `DrawingExport/docs/schema.md` §31，驗證 `DrawingExport/docs/verify_0.7.11.md`。R24 建置 0 錯誤。**未部署、未實機驗證**。
- **0.7.12（修正）**：0.7.11 主線實測（`export_view_markers`：A 通過 41／41、B 無法判定、D 27／41）。①`get_Geometry(View)` 對 Viewer／ElevationMarker 一條曲線都不回傳，改在 `export_view_markers` 內跑一次 2D 匯出（`ViewExporter.ExportData`，同 `export_view_2d`），依元件 id 把線與文字歸到各記錄的 `lines[]`／`texts[]`（輸出 version 3，移除 `geometry`；代價：整張視圖匯出一次）。②編號文字歸屬離線查明：立面標記的 sheetNumber 與外部立面的 detailNumber 畫在標記圓（`OST_Elev`），室內立面各方向的 detailNumber 才在各自 Viewer；新增 `labelTexts[]`，`check_markers.py` D 改依實際歸屬比對（離線 41／41）、B 改比 `lines[]`。③0.7.10 審查文件小修（schema §28～§30：單段 numberOfSegments＝0、hasLeader 不可靠、globalPoint 死欄位、Grid 參照無點、尺寸線兩端圖面再長 0.375 ft、ValueString 精度原因＝專案預設 1/32" vs 類型覆寫 1/16"），`check_annot.py` 備援與退回時印出。版本 0.7.12，單元測試 105 通過，R24 建置 0 錯誤，未部署、未實機驗證。
- **0.7.13（新增）**：網頁端 A102 L2 驗證的外掛缺口。①新增唯讀 `export_tag_symbols`（標籤族群符號線與填充，輸出 `symbols[typeId].lines`＝網頁 `TagSymbolPack`；改用 2D 匯出管線取 Revit 實際畫的線再換算標籤本地座標，引線以「無引線實例／共識線」排除，附每個標籤實例的位置、旋轉、比例）；②新增唯讀 `export_detail_lines`（視圖專屬詳圖線／詳圖組件／選用 Filled Region，含線樣式、覆寫與 2D 匯出逐線線寬，與 Lines 類別對帳）；③`export_family_symbols` 新增 `stats.coverage`（離線查明「267／1,235」是主模型＋連結的 FamilyInstance：noCurves 510、nonVertical 458、subComponent 76、viewSpecific 17）與選項 `footprintForNoCurves`（預設 false）；④`probe_plan_regions` 找不到空地時回 `reason`（各條件濾掉的點數、擋住的元件）；⑤`run_probe.ps1`／`run_family_symbols.ps1` 改 UTF-8 讀回應。純函式 `TagSymbolMath`＋單元測試 7 項（共 112 項）；`run_tag_symbols.ps1`、`run_detail_lines.ps1`、`check_tag_symbols.py`、`check_detail_lines.py`（皆含離線 `--selftest`）。規格 `DrawingExport/docs/schema.md` §32，驗證 `DrawingExport/docs/verify_0.7.13.md`。R24 建置 0 錯誤。**未部署、未實機驗證**。
- **0.7.14（修正）**：外掛 0.7.13 審查次要項（程式無必修）。①`export_family_symbols` 新增 `footprintCategories`：沒有曲線的實例只對指定類別取實體輪廓（例 `["Furniture","Specialty Equipment"]`），`"all"`＝全類別，舊布林 `footprintForNoCurves` 相容，預設仍關（審查實測全類別開啟 ALL recall 55.8→10.8、extra 3.1→24.7）；②`export_tag_symbols` 共識過濾改在分群之前（0.7.13 的 Wall Tag 26 實例碎成 11 群）；③`probe_plan_regions`：`topBlockers` 改名 `firstHitOwners`（舊欄位保留一版）、新增 `hideBlockers`（TransactionGroup 內暫時隱藏擋路元件再量、RollBack 還原，並核對 IsHidden）；④schema 補 `lineStyle.pen` 與 `drawn.pen` 差別、標籤旋轉／flip／垂直方向處理（未實測）。純函式 `FootprintCategoryMath`、`TagSymbolMath.ConsensusFilter`、`ProbeMath.BoxesHit`＋單元測試 17 項（共 129 項）；`check_footprint_categories.py`、`check_probe_hide.py`。規格 `DrawingExport/docs/schema.md` §33，驗證 `DrawingExport/docs/verify_0.7.14.md`。R24 建置 0 錯誤。**2026-12-09 07:23 已在 Snowdon（8974）實機驗證**（footprintCategories 全部通過、Wall Tag 共識 11 群→1 群、hideBlockers 還原核對 0；1350650 仍量不到；旋轉／flip／垂直標籤未實測），見 0.7.15。
- **0.7.15（修正）**：0.7.14 實機結果與審查（無必修）收尾。①`pwsh -File run_family_symbols.ps1 -FootprintCategories Furniture,"Specialty Equipment"` 被命令列拆壞（落進 `-FsSymbols`、外掛還把 `Specialty` 當類別靜默接受）→ 全部 `run_*.ps1` 改 `PositionalBinding=$false`、清單參數以 `;` 分隔且含引號就報錯、外掛 `footprintCategories` 未知類別名直接報錯；②探針 1350650 隱藏 33 個元件後 12 點×64 切片（6.08～22.08 ft）全不顯示（無 error）：新增 `reason.unmeasured`／`scanFtMeasured` 與選項 `widenScanFt`（預設 0＝關閉；全 none 的區域據點上下各擴 N 英呎再量），原因（View Range 在預設範圍外）**未證實**，待實機；③`reason.topBlockers`／`topBlockers_deprecated` 移除；④文件：consensus 會濾掉出現比例 < 0.6 的可見性差異線、`footprintForNoCurves:true`＋`footprintCategories:[]`＝關閉、先過濾再分群順序只有 `check_tag_symbols.py` E 項抓得到。單元測試共 132 項全過、R24 建置 0 錯誤。規格 `DrawingExport/docs/schema.md` §34，驗證 `DrawingExport/docs/verify_0.7.15.md`。**未部署、未實機驗證**。
- **0.7.16（新增＋修正）**：網頁端驗證「4 呎帶從 Bottom 量起」需要 Bottom≠View Depth 的平面，加 0.7.15 實機與審查小項。①`export_view_2d` 新增 `viewRangeOverride`（`topOffsetFt／cutOffsetFt／bottomOffsetFt／depthOffsetFt`，英呎、相對 GenLevel、省略＝不改；僅平面視圖）：`TransactionGroup` 內直接暫改來源視圖的 View Range、在改過的範圍下匯出、`finally` 一定 RollBack 並重新讀回核對（`view.viewRange`＝匯出當下、新增 `view.viewRangeOriginal`／`view.viewRangeOverride`；未還原則 `Success＝false`）；depth 高於 bottom、bottom 高於 cut 等不合法組合與未知鍵直接報錯、不動文件。②`check_detail_lines.py` B 項：P0 的 18 條 `<Hidden Lines>` 弧只有 30.7% 命中，根因是 2D 匯出把弧切成少數弦、點到折線距離不適用；改成「點到通過 2D 折線頂點的圓弧」距離＋B2 頂點在圓上，離線 P0 231／231、L1／L2／L3 不退步（外掛輸出沒改）。③新增 `run_view_range.ps1`＋`check_view_range.py`；0.7.15 審查小修（文件、`0.02||` 空白）。單元測試 151 項（新增 19），R24 建置 0 錯誤；**未部署、`viewRangeOverride` 未實機驗證**，步驟 `DrawingExport/docs/verify_0.7.16.md`。
- **0.7.17（新增＋修正）**：網頁第二十、二十一輪審查——停車層 P0 Walls 未命中線 96.8% 是 < 1 ft 的短 projection 線，離線證據顯示是材料切面填充圖樣（Concrete）的虛線段、網頁沒有圖樣定義所以畫不出來。①新指令 `export_cut_patterns`（唯讀）：被剖切元件逐層（複合結構、堆疊牆成員）的材料切面前景／背景圖樣、元件／過濾器／類別覆寫、解析後來源（優先序為推定）、FillPattern 線族定義（angle／origin／shift／offset／segments、Drafting／Model）與已換成模型英呎的間距、對齊基準；查不到寫 null。②離線推估（P0／L3，1:96）：Concrete 13 組 FillGrid 角度全部對上短線方向（99.7%）、垂直間距＝|offset|×96（實測／預期 1.000～1.004）、dash 長逐組相同、Drafting 圖樣原點＝視圖 uv 原點；重建逐線核對 P0 99.52%、L3 Concrete 97.79%。③新工具 `check_cut_patterns.py`（`--estimate`／`--check`／`--selftest`）、`run_cut_patterns.ps1`。④0.7.16 審查小修：暫改 View Range 的 `Commit` 檢查狀態、提交後讀回才算 applied、第一次套用丟例外也走脫離樣板重套（API 層，未實機驗證）。0.7.16 實機結果寫入 verify 文件。單元測試 151→158；R24 建置 0 錯誤。**09:58 已部署 Snowdon 8974 實機驗證**：P0 短線 5420／5446（99.52%）通過、L3 763／875（87.20%，Concrete 709／725＝97.79%）；L3 Walls 缺口（Solar Wall、Core 12"）未解釋（Solar Wall 短線只 6.5 ft，不是主因）。詳 `DrawingExport/CHANGELOG.md`、`docs/schema.md` §36。
- **0.7.20（修正）**：0.7.19 實機剖面／立面／詳圖命中率低（A301 35.84%、A201 59.93%、詳圖 1460399 51.84%）的離線調查，缺口不是圖樣定義或對齊錯。①`export_cut_patterns`：連結模型元件的圖樣（748 Concrete、1121 Steel）改從連結文件讀（`patterns` key＝`L<連結實例id>:<圖樣id>`，`resolved` 帶 `patternKey`），0.7.19 用主文件查不到、短線全判方向不符；②`check_cut_patterns.py`：同角度多組 FillGrid（Earth、Steel）逐一試、舊輸出的連結圖樣用 `export_view_2d` 補定義、沒命中又不在切面範圍或線寬異於圖樣線的短線單獨計數（A301 的 1,072 條是斜視牆面上的 Sand 表面圖樣，角度與幾何推導吻合）；③0.7.19 審查小修（`ResolveSlot` 只設不可見時 `source`／`patternSource`、groups 空時剖面未通過）。離線重跑：P0 100.00%、L3 96.78%、A301 98.83%、A201 98.77%、詳圖 1460399 100.00%、2354138 99.49%（平面加 `--no-region-filter` 與 0.7.19 逐位相同）。版本 0.7.20；單元測試 184 項、selftest 34 項；**外掛連結圖樣讀取未實機驗證**。分析見 `DrawingExport/docs/research_cut_patterns_sections.md`。
- **0.7.21（擴充）**：0.7.20 實機六視圖全過後的待辦與審查小修（12:05 已在 Snowdon 8974 實機驗證；Slab Edge 的描述在 0.7.22 改正）。①`export_cut_patterns`：Coarse 時只有 HostObject（牆、樓板、屋頂、天花板）用型別粗略填充，族群實例（柱、豎框…）退回材料切面圖樣；Slab Edge、Structural Foundations 型別是 HostObjAttributes，仍用型別粗略填充（0.7.22 改正）（L3 柱 Sand 離線 0→41／41）。②`export_view_2d` 的 `viewRangeOverride` 加 `planRegions`（`ignore`／`follow`）；Revit 2024 API 不能改 Plan Region 的 View Range，`follow`＝暫時移除視圖擁有的區域、RollBack 後核對全部回來。③新增 `export_levels`（剖面／立面的 Level 線、標頭、文字、樣式）；`export_view_markers` 補垂直 host 的 3D 幾何。④`check_cut_patterns.py` 同時列嚴格與預設兩個分母（閘門預設以嚴格為準，不再因範圍外移出分母）；`export_view_2d` 的 `fillPatterns` 改用 patternKey。細節見 `DrawingExport/CHANGELOG.md`、`DrawingExport/docs/schema.md` §40。
- **0.7.22（擴充）**：0.7.21 實機（L3 嚴格 92.04%、A301 45.77%、A201 93.43%）三個殘差與全模型符號清單（未部署、未實機驗證）。①A301 方向不符 1082 條＝斜視牆面上的材料「表面圖樣」（619623 的 Sand，牆與視線夾 7.5°，面內角度 θ→atan(tanθ／sin7.5°)，線長與角度與實測吻合）：`export_cut_patterns` 新增 `layers[].materialSurface` 與牆的 `surfaceFaces[]`（法向、`sinToView`、面的 Origin／XVector／YVector）；`check_cut_patterns.py` 對切面圖樣沒配上的線用「表面圖樣投影到斜面」配（每元件擬合一組 sgn／u0／v0，容差不放寬、不移出分母），離線 A301 嚴格 45.77%→99.01%。②A201 垂直距離超差 14 條＝Toposolid 切邊延伸碎線、③L3 殘差 66 條＝輪廓細線與幕牆豎框截面輪廓線，都不是圖樣，無法修，check 新增「沒命中的短線分類」只報告不排除。④`export_family_symbols` 新增 `scope:"model"`（主文件所有族群實例＋所有已載入連結實例，不限視圖可見；每個實例加世界座標 `bbox3d` 與 `linkInstanceId`；Planting canopy 加 `radiusFt`／`trunkRadiusFt`），讓網頁符號實例清單不再來自任何答案視圖。⑤0.7.21 文件改正（Slab Edge）。單元測試 205→220；R24 建置 0 錯誤。細節見 `DrawingExport/CHANGELOG.md`、`DrawingExport/docs/schema.md` §41。
- **0.7.19（擴充）**：要求平面、剖面、立面、詳圖的切面填充都與 Revit 圖紙一致。①`export_cut_patterns` 支援剖面／立面／詳圖視圖（被剖切元件以該視圖 `export_view_2d` 的 `cls＝cut` 為準；新增 `view.kind`、`view.modelOriginViewUvFt`＝專案原點投影到視圖 uv 的落點，Drafting 圖樣跟視圖、Model 圖樣相位基準為推定；立面 `cutElements＝0` 是正常結果）。②0.7.18 審查小修：`ResolveSlot` 改成依優先序取第一個明示來源決定圖樣與可見性，高優先序明示指定圖樣時低優先序的「不可見」不再誤標 `hidden`。③`check_cut_patterns.py`：`--gate-pattern`（閘門圖樣在視圖不存在改為報錯、結束碼 2，`all`＝整體）、剖面座標（Model 圖樣加專案原點落點）、修重建召回的 k 範圍漏算位移；離線重跑 cp0718 不退步（P0 Concrete 99.76%、L3 93.64%／Concrete 98.20%）。④0.7.18 實機（10:20，8974）寫入：兩視圖都是 Coarse，Coarse 推定成立。單元測試 167→177；R24 建置 0 錯誤；**未部署、未實機驗證**（剖面 677684、立面 855058、詳圖待主線）。詳 `DrawingExport/CHANGELOG.md`、`docs/schema.md` §38、`DrawingExport/docs/verify_0.7.19.md`。
- **0.7.18（修正）**：0.7.17 實機與審查的小修。①`export_cut_patterns` 覆寫：沒有 patternId 的「切面圖樣不可見」「只改顏色」也記錄，`resolved` 三欄位（圖樣、顏色、可見性）各取優先序最高來源（不可見→`hidden＝true`；只改色→沿用材料圖樣＋覆寫色）；0.7.17 的 `withOverride＝0` 因此不能證明沒有這兩類覆寫。②過濾器先查 `GetIsFilterEnabled`（與 export_styles 一致）、記 `GetFilterVisibility`，新增 `view.filters[]`。③輸出 `view.detailLevel`／元件有效詳細程度；Coarse 且型別有 Coarse Scale Fill Pattern／Color 時 `resolved` 改用該型別參數（推定，未在 Coarse 視圖驗證）。④`check_cut_patterns.py` 多層元件對所有層圖樣試配、報告按圖樣分組、結束碼看 `--gate-patterns`（預設 Concrete）；離線重跑 0.7.17 實機輸出：L3 整體仍 763／875（多層試配沒有多命中）、Concrete 97.79%。⑤11 支 `run_*.ps1` 的 `-Port` 不再預設 8973，沒給就拒絕。單元測試 158→167；R24 建置 0 錯誤；未部署、未實機驗證。詳 `DrawingExport/CHANGELOG.md`、`docs/schema.md` §37、`DrawingExport/docs/verify_0.7.18.md`。

### 改版 — 功能區分兩塊：江碩濤原版放 Add-Ins「MCP Tools」，黃任遠自己的功能留「黃道資訊」（2026-12-07）

- Add-Ins 頁籤 ›「MCP Tools」面板（江碩濤上游原版）：MCP 服務(開/關)、開啟日誌、MCP 設定；圖示改灰藍（slate），與黃道資訊三組不同色。本 fork 沒有上游的 SwitchConnectionCommand（切換/釋放連線），所以不放。
- 「黃道資訊」頁籤：Issue Manager 連線只留網頁配對、撤銷網頁配對；另有相機管理、整地圖說。
- Add-Ins 面板建立同樣防呆（同名面板已存在就沿用）。
- tools/icons/gen_ribbon_icons.py 加 MCP Tools 色與頁籤標示並重產圖示；刪除過期的 MCP/Resources/icons/PREVIEW.png，預覽圖改輸出到 C:\Dispatch\revit_icons_preview.png。

### 調查／補強 — viewsync 新視圖「貼牆往上看」：根因在網頁漫遊模式，外掛加相機 log 與讀回確認（2026-12-07）

- 現象：網頁（人視角漫遊、眼高 160 cm）按「建立並切換」，Revit 新視圖眼睛位置對、視線卻往上 33°。逐項查證結果：**外掛沒有回歸**。
  - 外掛從 7c5891e^ 到 b5da6d5 的相機流程（SetOrientation → 裁剪框）順序與向量正交化沒變；journal 的 `View orientation data was invalid and has been reset` 是 Revit 工作階段內**第一次**建透視視圖時的無害訊息（12-07 19:57 的第一次建立、12-06 18:17／23:22 同樣只出現在各工作階段第一次；之後同相機的 20:20、20:21 建立沒有訊息、視線方向與有訊息那次完全相同）。
  - 方向來自網頁：`engine.snapshot()` 的 `camera.target` 取 `controls.target`，但漫遊模式（`applyWalkCamera`）只改相機位置與旋轉、不更新 `controls.target`，送出的是進漫遊前的舊軌道目標；外掛用 (target − position) 當視線，所以眼睛對、方向歪。修法在網頁端（漫遊中以 `camera.getWorldDirection()` 重算 target），本次未改。此為由原始碼與 Revit 讀回推得的判斷，尚未用實際請求內容證實（之前外掛沒記請求）。
- 外掛補強（不改行為）：收到的相機（眼睛 mm、視線、仰角、方位、網頁目標距離）寫進 log（建立 3D 視圖與臨時對位）；3D 視圖建立流程最後（套樣板、複製顯示設定、隱藏類別之後）讀回 `GetOrientation()`，與請求不符就重套一次並回報警告。純邏輯在 `MCP/Core/ViewSync/ViewSyncCameraCheck.cs`，單元測試 +10（向量正交化、仰角方位、讀回比對、錯誤 target 造成錯誤仰角的案例）。
- 單元測試 NUnit 485 通過；R24 建置 0 錯誤。未部署、未開 Revit 實測。

### 修正／整理 — viewsync 參考視圖與樣板衝突；功能區全部集中到「黃道資訊」並加圖示（2026-12-07）

- 參考視圖挑選：作用中不是 3D 時依序找 `{3D - 使用者名稱}`、名稱以 `{3D` 開頭者（`{3D}` 優先）、其餘非透視 3D 只挑「有視圖樣板或其類型有預設樣板」的；都沒有就回 null，改用「新視圖套用樣板」已設定的 3D 類型，再不行才用舊邏輯（名稱排序第一個）。單元測試 +5。
- 樣板衝突：參考視圖沒樣板、新視圖卻帶類型預設樣板 → 先移除再複製設定並警告；平面／天花的視圖範圍與裁剪框被樣板鎖住 → 解除樣板（保留設定）後重設並警告（剖面建立時沒有後續可被鎖的設定，未加防護）。
- 可觀測性：複製顯示設定前用 `GetNonControlledTemplateParameterIds()` 判斷 V/G（模型／註解）、過濾器、階段過濾器是否被樣板控制，被控制就整段跳過；被鎖類別數與複製失敗類別數都回報到 warnings。範圍框／樓層／軸線隱藏被樣板鎖住時，解除樣板後再隱藏並警告。
- 功能區：不再建立 Add-Ins「MCP Tools」面板。全部按鈕放在「黃道資訊」頁籤，分三個面板：Issue Manager 連線（MCP 服務開關、網頁配對、撤銷網頁配對、開啟日誌、MCP 設定）、相機管理、整地圖說（Revit 2024+）。`CreateRibbonTab` 已存在時不丟例外；頁籤或面板建立失敗退回 Add-Ins 頁籤。
- 圖示：12 顆按鈕都有 32／16 PNG（嵌入資源），同面板同色（連線藍／相機紫灰／整地綠），整地圖說原本各按鈕各一色已統一。產生腳本 `tools/icons/gen_ribbon_icons.py`（取代 MCP/Resources/icons/gen_badge_icons.py）。
- 單元測試 NUnit 475 通過；R24 建置 0 錯誤。未部署、未開 Revit 實測（Ribbon 與樣板行為需在 Revit 內驗證）。

### 修正 — viewsync 建立 3D 視圖：沿用參考視圖顯示設定（2026-12-07）

- Snowdon Towers 實測：新建 3D 視圖範圍框、樓層線、軸線、模型線全顯示，且階段過濾器為 Show All（Existing 元件被套紅色階段覆寫）。根因：視圖類型照名稱排序取第一個（拿到沒有預設樣板的「3D Coordination」），且 ViewSyncApplyCamera 無條件清掉視圖樣板。
- viewsync_create_view：以作用中 3D 視圖（否則 {3D}、其他非透視 3D）為參考，用其視圖類型建立、套用並保留其視圖樣板，複製階段、階段過濾器、詳細程度、專業、零件可見性、視覺樣式、各類別隱藏與圖形取代、視圖過濾器；範圍框／樓層／軸線／參考線一律隱藏。只有相機或剖面框被樣板鎖住時才解除樣板並警告。warnings 加一行「新視圖沿用『參考視圖』的顯示設定（階段過濾器：…）」。
- 平面／天花／剖面建立同樣優先用作用中視圖的視圖類型。臨時對位（apply_temp）行為不變。
- 純邏輯 ViewSyncReferencePolicy 加 7 個單元測試（NUnit 471 通過）；R24 建置 0 錯誤。未部署（Revit 執行中 DLL 被鎖）。

### 變更 — 整合分支併入 main；Revit 2022／2023 停止支援（2026-12-06，ADR D-048）

- `origin/main` 併入整合分支（26 個衝突檔解完；整地程式以整合分支為準）；main 獨有的 8 支工具全部保留：`place_views_on_sheets`、`export_sheets`、`load_family`、`join_elements`、`get_join_status`、`get_site_coordinates`、`get_toposolid_contour_settings`、`get_toposolid_points`。工具總數以 `registerRevitTools()` 實測為 287（domain 100、skills 62）。
- 移植自 main：整地在 Revit 2024.0 的相容寫法（`SlabShapeEditor.AddPoints` 改逐點 `DrawPoint`、`SlabShapeVertex.IsValidObject` 以 `IsUsableVertex` 包裝；2025 以上維持原呼叫）。
- 建置清單移除 `Debug/Release.R22`、`R23`（程式用了 2024 以上 API，本來就編不過）；README、CLAUDE.md、安裝與 QA 腳本同步。Revit 2022／2023 已停止支援，需要時可恢復（要先處理約 6 個 2024+ API 的編譯錯誤）。`tests/` 底下的測試小程式改以 R24 組態與 2024 API 套件編譯。
- `feat/view-graphics-diagnostics` 不併入：`get_view_graphics_diagnostics` 在 main 與整合分支都已存在（較完整的版本），併入只會 add/add 衝突、工具數 +0。
- 返修（imrevitmerge2r）：ADR 由 D-020 改號 D-048（D-020 已被 `docs/camera-manager/adr.zh-TW.md` 的「樓層判定」占用，D-047 被 imrevitsign 占用）；tests／skills／domain／ROADMAP／Antigravity 指南裡殘留的 `Release.R22`／`R23` 可建置文字改為 R24～R26，`tests/Shared/RevitAssemblies.cs` 的提示指令改 `Release.R24`。
- 未在 Revit 實機驗證；只有編譯、單元測試與 QA/QC。

### 新增 — export_named_views 輸出 farClipMeters（2026-12-05，issue-manager D-1105）

- `named_views.json` 的透視 3D 視圖多一個選填頂層欄位 `farClipMeters`（公尺，三位小數）：遠裁剪啟用（`VIEWER_BOUND_ACTIVE_FAR` 不為 0；讀不到＝視為啟用）且偏移量換算後在 0.5～2000 m 才輸出，否則整個欄位省略（網站視為缺值，索引圖扇形用預設長度）。
- 判斷抽成純函式 `NamedViewsMath.FarClipMeters`（`MCP.Tests` 10 項單元測試通過）；`Release.R24` 建置 0 錯誤（`Release.R25` 有既有的 System.Drawing 錯誤，與本次無關）。
- ⚠️ **未在 Revit 實機驗證**：偏移量是「相對眼點」還是「相對目標點」沿用 `CameraKeyPlanService` 的既有假設（相對眼點），尚未實測。

### 🔧 修正 — 整地：三審四點（洞緣內推、邊坡率原始邊、格網索引、跨界格誤差）（2026-11-20）

- 洞緣內推：`BoundaryNudge.TryInwardDirection` 新增含洞版本；點在洞環上時「內向」＝遠離洞（進入板材），不再只看外框而退回朝形心內推（環形板形心常在洞中央，會推進洞裡、三次失敗丟例外中止）。`BuildBottomElevationFunction` 改傳洞環。
- 邊坡率政策綁原始邊：`RefineLoop` 補點只改 `OuterLoop`；`FloorFootprint` 新增 `OriginalOuterLoop`／`OutlineLoop`（細分前原始外框，`SplitRegions` 保留）。`BuildBoundaryRateFields`（`MatchEdgeRates`、`BoundaryRateField`）與 `NearestOutlineEdge`（`set_floor_edge_slope` 指紋）改用 `OutlineLoop`，政策不會綁到子邊或因長度不符被忽略。
- 效能：新增純函式 `PointGridIndex`（格寬＝容差，只查 3×3 格），取代 `HasNearbyXY` 對既有頂點與待加入點的 O(n²) 線性掃描（邊界、階差環、加密點、銜接帶外圈四處）。耗時階段：既有 Timing.Stages 現有獨立的「邊界射線取樣」「階差環取樣」「非平面板底內部加密」三筆（先前加密與階差環包在邊界射線取樣內）；板緣補點（`RefineLoop`）發生在樓板底面擷取階段。
- 跨邊界格誤差：`SurfaceDensifier.Build` 對有取樣點落洞內／板外的格子，改只用區域內的點（過最分散三點作平面，量其餘點偏離）估誤差；可用點 <4 才當 0。跨界格誤差超標而到深度／點數上限，納入「達上限」警告統計。
- 測試：NUnit 496 通過（新增 5 項：環形板洞緣內推、原始邊政策比對與取邊、格網索引對照線性掃描與速度、跨界格誤差與警告、全在區域外不警告）；R24 建置 0 錯誤。未連 Revit、未部署。

### 🔧 修正 — 整地：彎曲（非平面）板底內部加密與板緣補點，及複審三點（2026-11-20）

- 實機失敗：315196＋314871 成功（CUT 7588.2／FILL 2693.8 m³）；加入 317118（彎曲坡道，XY 約 37×92 m）後表面抽樣偏離板底 16.9 mm 回滾。原因：非平面底面只有邊界點，三角網以弦代弧。
- 新增 `SurfaceDensifier`（純函式，`MCP/Core/Grading/SurfaceDensifier.cs`）：`Build` 以 1.5 m 格鋪點，再對每格用中心對兩對角線、四邊中點對邊端點平均估計線性內插誤差，超過 0.5 mm 就四分細分（最深 4 層、單一區域 20000 點上限）；`RefineLoop` 把非平面底面的外框／洞環邊先切到 ≤1.5 m 再自適應二分（最深 6 層、邊長 ≥100 mm），使板緣頂點貼合曲面。`FloorFootprint.RequiresInteriorDensification` 標記非平面面；`ApplyGrading` 在邊界取樣階段加點（扣洞、距板緣 >50 mm、須在地形範圍內、取不到高程的點略過），目標由一般頂點分類取最低板底。表面驗收仍是 2 mm，未放寬。加密達深度／點數上限而誤差仍超標時寫警告（含最大中點誤差）。
- 複審三點：(a) 非平面求交板緣內推改沿頂點內向角平分線（邊上為內法線，`BoundaryNudge.TryInwardDirection`），不再朝形心（U／L 形會指到面外）；(b) 階差環比較遇非平面面求交失敗改捕捉，用偏移點本身高程比較，求不到的頂點略過、不中止整批；(c) 非控制樓板（壓蓋保護、自動納入）取不到板底改略過並加警告，不中止整批。
- 測試：NUnit 491 通過（新增 9 項，含獨立 Delaunay 暴力空圓內插驗證：拋物面、橢圓柱面加密後最差誤差 <2 mm；平面不細分；洞與求交失敗點略過；U 形／L 形內推方向）；R24 建置 0 錯誤。未連 Revit、未部署，317118 實機待驗。
- 已知限制：內部加密與板緣補點在多面板、很大的曲面板會增加點數（單區 20000 上限）與 Face.Intersect 呼叫量，耗時未實測；最細格 94 mm、板緣最細邊 100 mm，超出者以警告揭露。

### 🔧 修正 — 整地審查退件三點：階差環、多朝下面呼叫端、板底 NaN 不靜默（2026-11-20）

- 階差環：相鄰或重疊且板底不同高（地下室板外框＝一樓開口、同片板底階差、上下疊板）時，共邊取較低板底，地形會斜到較高板內下一個頂點、挖出楔形。新增 `FootprintCoverage.BuildStepRings`（純函式）：外框／洞緣每個頂點沿角平分線兩側偏移 30 mm，偏移點所屬區域的板底延伸到該頂點仍比頂點目標高出容差者，就在偏移點加控制點並刻相鄰點間摺線，階差接近垂直；單一斜板以「延伸到頂點的同一平面」比較，不誤判。`ApplyGrading` 在邊界取樣階段加點、`DrawBoundarySplitLines` 刻線；表面抽樣驗收改成任一塊板（含洞緣）邊界 300 mm 內都略過，階差區落在略過帶內。
- 多朝下面呼叫端不再只讀主面：限建檢查（`GradingParcelLimitCheck`）各面分別檢查後以 `ParcelLimitCheck.MergeFloorResults` 合併並加警告；範圍線（`GradingExtentLines`）包圍盒與主環判定用全部面；標高標註（`GradingView`）各面外框取樣、剔除其他面內部點；`set_floor_edge_slope`／板斜面低側邊改用 `FloorFootprint.NearestOutlineEdge`（略過面與面共用的內部邊），邊坡率政策選到非最大面的邊明確拒絕。
- 板底高程取不到不再靜默：板投影內 `TryLowestBottomZ` 遇 NaN 丟例外（寫明樓板 ID 與點位）；非平面底面改鉛直線求交（取消 Project 退回），邊界點落在面外時朝形心內推 1／5／20 mm 重試，仍失敗丟例外。
- NUnit 482 通過（新增 7 項）；R24 建置 0 錯誤。階差環的實際網格行為（Revit 三角網是否貼齊、摺線是否被接受）只能實機驗證。

### 🔧 修正 — 整地：樓板開口（洞）不屬該板、多板重疊取最低板底、多朝下面／斜面板底（2026-11-20）

- 實機失敗兩例：一樓板 315196 中間開口嵌入地下室板 314871（板底低約 2 m）被誤判「投影重疊且底面高程不同」中止；斜板、改過形狀的板（底面多個面）被拒「沒有可用的單一平面底面」。
- `ExtractBottomFootprint`：改為收集全部朝下面（法向量 Z < -0.1，含非平面面與 GeometryInstance 內實體），每面一個區域（外框＋內環為洞＋板底高程函式）；最大面為主區域、其餘放 `FloorFootprint.ExtraRegions`。`ExtractBottomFootprints` 仍一片板一個 footprint（與 floors 同序），外框／範圍線／限建檢查等呼叫端行為不變。
- `ApplyGrading`：移除 `EnsureNoConflictingOverlaps` 報錯，進入後先攤平成「一面一個 footprint」；頂點分類取該點所有覆蓋板底的最低者（洞內不受該板控制、洞緣仍屬板緣）；洞緣也取樣並刻摺線；表面抽樣驗收以同規則（最低板底、洞與任一覆蓋板邊界 margin 內略過）；銜接帶包絡驗收只檢查最近邊界所屬面。放坡外圈仍只沿外框外推，洞內未被填住的頂點以洞緣為起點（預設坡率）。
- 純函式 `FloorFootprint`（洞、覆蓋、最低板底、攤平、最近邊界）與 `FootprintCoverage`（多板最低板底、平面 Z、自動納入用的高程衝突判斷）放 `GradingModels.cs`；`FloorFootprintCoverageTests` 新增 10 項。自動納入鄰接非控制樓板仍沿用高程衝突判斷（衝突者退回壓蓋保護）。
- 規格 `docs/superpowers/specs/2026-07-02-toposolid-footprint-cut-fill-design.md` 規則 1／2／6、失敗條件與「樓板底面通用化」同步更新。NUnit 475 通過；R24 建置 0 錯誤。未連 Revit、未部署，實機（315196／314871、斜板、改形板）待驗。

### ✨ Revit 跳轉：網頁議題 ↔ Revit 元件／視圖／圖紙（imrevitaddinjump，ADR D-015（Revit 跳轉），2026-11-18）

- 瀏覽器（已配對）新增四個**唯讀**指令：`viewsync_open_link`（切視圖、選取元件；元素 UniqueId → ElementId 提示 → 視圖 → 圖紙退化、`hidden_in_view`、模型版本不同回 `modelRevisionDiffers` 仍跳轉、`revisionPolicy` continue／block／sheet_only）、`viewsync_get_selection`、`viewsync_capture_view`（≤5 MB 自動降解析度）、`viewsync_draft_take`（取一次就刪）。`viewsync_draft_put` 只供外掛內部、不在瀏覽器白名單。`viewsync_status` 的 `model` 多 `revision`（存檔次數:版本 GUID）。
- 功能區「Issue Manager」面板新增兩顆按鈕「在 IM 建立議題」「這個元素有哪些議題」（`TransactionMode.ReadOnly`）；Claude／MCP 新增 `open_issue_draft`、`open_element_issues`，兩個入口共用 `OpenIssueDraft`。MCP 工具數 276 → 279（含併入的 `export_family_previews`），文件計數與 tools-index／skills-index 依原始碼重算並重產。
- 外掛端設定檔 `%APPDATA%\RevitMCP\revit-link.json`（IM 網址、草稿分鐘、截圖長邊、是否截圖、用哪個瀏覽器開；沒有檔案就全用預設）。草稿只放記憶體、10 分鐘過期、代碼 ≥128 位元；Claude 回傳的網址不含代碼。
- 修正建置：Release.R25／R26（.NET 8）補 `System.Drawing.Common` 套件，之前 `RevitGltfExportContext.cs` 的縮圖程式碼在 R25 編不過。
- 測試：新增 `RevitLinkTests`（草稿暫存、白名單、設定與 IM 網址解析、唯讀原始碼掃描）；MCP.Tests 全部 837 通過（2 略過）。Revit 實機驗收見 docs/reports/2026-11-18_imrevitaddinjump.md。

### 新增 — export_family_previews：族群各類型的 Revit 平面／立面／3D 預覽圖（2026-11-03，併自 grading-workflow-v2）

- 新工具 `export_family_previews`：以獨立族群文件開啟 .rfa（不載入、不修改目前專案），逐類型匯出平面、前立面、3D 擬真 PNG 與 manifest.json，結束不存檔關閉；單筆失敗只記錄。
- 合併說明（imrevitaddinjump，2026-11-18）：此分支與 grading-workflow-v2 的計數基線不同（本分支 276、對方 148），工具數與文件計數留待本次最後一次依原始碼重算，不照抄對方的 148。

### ✨ 上傳到 Issue Manager：只傳圖面接到已上傳的模型、記下來源模型路徑（imsheetsonly，D-014，2026-11-01）

- 勾選視窗不勾「匯出 3D 模型」時，多一個下拉「接到已上傳的模型」（來自新端點 `GET /api/addin/projects/:id/models`，預設最新一個能用的，也可選「不接」）。選了就不匯出 GLB，但 PDF、平面／立面／剖面位置、3D 視角（透視）照常匯出並接到那個模型；**座標原點沿用該模型的**，manifest 帶 `attachToModelId`。伺服器比對原點，對不上整包拒絕，外掛用白話顯示（`attach_origin_mismatch`／`attach_origin_unknown`／`attach_model_not_found`，後者伺服器用 404，已在通用 404 句之前特別處理）。
- 🔴 補強（獨立審查）：外掛匯出模型的共用原點寫死是 0，單看原點分辨不出接錯 Revit 檔。下拉改為比對「模型登記的來源 Revit 檔」與目前開啟的檔案（`SourceIdentity`，檔案路徑或中央模型路徑任一相同＝同一檔）：不同檔不能選、來源未記錄要勾「我確認…」、預設只選來源相符的模型（沒有就「不接」）；伺服器另有 `attach_source_mismatch`。`ProjectSnapshot.DocumentCentralPath` 新增；下拉預設值在 WPF 換 ItemsSource 清掉選取後會重設；路徑截斷不再切斷代理對。
- manifest `revitDoc` 多送選填的 `path`、`centralPath`（工作共享時）、`savedAt`（來源檔最後存檔時間）；路徑超過 500 字截斷。manifest schema 副本與網站端同步（含 `.sha256`）。
- 修正（測試抓到）：模型清單的 `createdAt` 被 Newtonsoft 自動轉成日期型別，要同時接字串與日期兩種。
- 測試：新增 `SheetsOnlyAttachTests` 19 項（匯出、manifest、視窗下拉規則、API 與錯誤白話、假伺服器全流程）；IssueManager 全部 321 通過（2 略過）；`tools/bundle-manifest.schema.test.mjs` 44／44（以 `IM_WEB_SCHEMA` 指向 imsheetsonly 的網站端 schema）；Release.R24 建置 0 錯誤。**Revit 實機（點下拉、真的上傳 CPC 中埔）未測。**

### 🔧 上傳到 Issue Manager：驗收退回修正（imrevitaddinr，D-013，2026-11-01）

- 完成畫面的「伺服器提醒」不再貼警告碼（`params_invalid`、`named_views_skipped:3`…）：新增 `WarningText`，每個伺服器會產生的碼都轉成白話繁中，不認得的碼只顯示通用句、不顯示代碼（對應 Issue Manager D-813）。單元測試涵蓋每個碼與未知碼，並有完成畫面整合測試。
- 實機自測鉤子 `ImSelfTest` 以 `#if DEBUG` 關在開發建置：Release 建置的 DLL 不含它（已用 Release.R24 與 Debug.R24 建置比對確認）。
- `tools/bundle-manifest.schema.test.mjs` 的 ajv 註解改成實際版本說明，執行時印出實際 ajv 版本。

### ✨ 上傳到 Issue Manager：補上視圖位置、參數與面積表、版本號顯示（imrevitaddin，D-012，2026-11-01）

- 勾選含平面／天花／剖面／立面時，自動多匯出 `view_positions.json`（既有 `export_view_positions`；原點與 GLB 相同）。沒有模型時略過並提醒。
- 新增 `params.json`（`im-revit-params/1`）：樓層、構件參數（寬高長厚面積體積、樓層、材料、類型）與「房間面積表」；視窗多一個「匯出參數與面積表」勾選。讀不到的欄位不寫，不補 0。連結模型的構件未納入。超過 8 MiB 依房間→門窗→其他保留並提醒。
- 完成畫面顯示網站指派的版本號（「已上傳為 v14」）；舊網站（沒有 `viewPositions`／`params` 上傳網址）自動略過並提醒。
- 新增 opt-in 的實機自測鉤子 `ImSelfTest`（`%USERPROFILE%\.revit-mcp\im-selftest.json`）。不新增 MCP 工具，工具數不變。
- manifest schema 與網站端新版同步（`files.params`）。測試：MCP.Tests 全部 632 項（2 略過）、假伺服器 16 項。**ribbon 按鈕與 WPF 視窗點擊、真實瀏覽器登入流程未實機操作。**

### 🔀 合併 — 同步 upstream/main（93365e7，2026-10-31）

- 在分支 `merge/upstream-2026-10-30` 把 `upstream/main`（原作者 shuotao，領先 327 個 commit）合併進 `grading-workflow-v2`（領先 110 個 commit），解 42 個衝突檔；整地（Toposolid／坵塊法／限建核對）、ViewSync 前身、socket 強化、3D 網頁匯出（設計選項／命名視圖／視圖位置）功能全數保留。
- **整地**：`MCP/Core/Grading/*`、`CommandExecutor.ToposolidGrading.cs`、`grading-tools.ts` 全取我方（upstream 版是 07-03 初版 `0db7c6f`，我方為其後續演進的超集；upstream 僅有的 R26 `AddSplitLine` 修正我方已有等效 `#if` 護欄）。
- **文件／連結生命週期**：`open_document`／`list_open_documents`／`close_document`／`reload_links` 同名工具兩邊各有實作，保留我方 `CommandExecutor.DocumentLifecycle.cs`（`path`／`detach`／`discard` 參數、中央檔保護、`list_links`）；upstream 獨有的 `save_document` 保留在 `CommandExecutor.DocumentOps.cs`（該檔其餘方法已刪）。**upstream 版 `open_document` 的參數名 `filePath`／`detachFromCentral`、`close_document` 的 `documentTitle`／`discardChanges`、`reload_links` 的 `linkTypeIds`／`linkNames` 不再支援。**
- **通訊層**：`SocketService` 以 upstream 的獨占鎖機制（`ExclusiveLock`）、Origin 防護（403）、`SwitchConnection`、`_sendLock` 序列化送出為底，疊上我方的 `ConnectionId`（重連後舊連線的回應不送到新連線）、`StartAsync(showDialogs, repairPortConflicts)`；`ExternalEventManager` 取 upstream 的 `ConcurrentQueue` 版。**連線行為維持 fork 原樣：`ExclusiveLock` 預設改為 false（新連線接手舊連線，舊連線 Abort）；設 true 才是 upstream 的獨占拒絕 409（使用者 2026-11-01 拍板）。** `socket.ts` 以 upstream 的單例重連、`?client=` 為底，疊上我方的逾時分級（預設 5 分鐘、長任務 10 分鐘）、`responseRejecters`（斷線立即讓 pending 失敗）。
- `tools/index.ts` 採 upstream 結構（`DIAGNOSTIC_TOOLS` 讓 `documentTools` 進每個 profile、`gradingTools` 進 full／architect／structural），再加我方 `walkthroughTools`、`webCompareTools`；`revit-tools.ts` 的 `registerRevitTools` 改為單純轉呼叫（不再自行追加 `gradingTools`，避免重複註冊）。
- `install-addon.ps1` 採 upstream 重寫版（`-All`／`-NonInteractive`／`Install-ToVersion`），補回我方走動展示 viewer 與深度圖腳本的部署；`verify-qaqc.ps1` 取 upstream，補回對 `.worktrees`／`.claude/worktrees` 的掃描排除。
- `README.en.md` 已被 upstream 改名（英文 `README.md`、繁中 `README.zh-TW.md`），我方 `README.en.md` 的內容（僅計數）隨之放棄。upstream 刪除的 `MCP/bin/**`、`MCP/obj/**` 建置產物跟著刪除。
- 計數重算（`registerRevitTools()` full profile／`domain/*.md` 加 `references`／`.claude/skills/*/SKILL.md`）：**276／100／62**，已寫回 CLAUDE.md、README、README.zh-TW、DOCUMENT_AUDIENCE_INVENTORY 與 docs/BIM_MCP 各頁；`tools-index.html`、`skills-index.html` 由 `gen-tools-index.py`／`gen-skills-index.py` 重生（補 `skills-index-map.json` 的 `hillside-site-review`、`gen-tools-index.py` 的 `walkthrough-tools`／`web-compare-tools` 分類）。
- 兩支腳本內寫死的個人暫存路徑（`render-depth.mjs`、`make-sample-package.mjs`）改為環境變數或 `TEMP`，以通過 upstream 新增的「無硬編碼帳號名」檢查。
- 驗證：MCP-Server `npm run build`、`npm test`（38＋10）；`dotnet build -c Release.R24` 0 錯誤；`dotnet test` 334 通過；`verify-qaqc.ps1 -SkipBuild -SkipDeploy` 見 commit 訊息。未連 Revit、未部署，獨占鎖與合併後的命令分派待實機驗證。

### 新增 — 設計選項實體幾何、命名視圖與無人操作工具（2026-10-23）

- 新增 list_design_options／export_design_options／export_named_views；export_web_compare 以 designOptions:true 選用新流程，預設保留原匯出。穩定 UniqueId、逐元素 designOption extras、design_options.json 及共用原點相機資料。
- 主模型一次＋逐 host option 真實幾何，暫存視圖 TransactionGroup RollBack；API 可見性缺口、後備材質／裁切差異及不完整結果明示。tools/merge-option-glbs.mjs 合併實際 GLB，驗證分件與索引。
- opt-in marker 單次 Idling 自動啟動；新增 open/list/close documents、list/reload links。預設detach開檔，髒文件關閉需明示捨棄；auto不彈啟動對話框、不修port、不殺程序。連結reload會清Undo，整批先驗證。
- 可重跑 JSON 請求、正式 bridge 命令列工具與 GLB inspector；長任務 timeout、完成 timer 清理及錯誤紀錄。詳 docs/WEB_COMPARE_EXPORT.md、docs/adr/D-010-design-options-and-named-views.md。
- 2026-10-24 補強：list_design_options 加 `mainModelElementCount`；export_design_options 報告頂層加 `textureProblems`（找不到貼圖的檔名與原路徑）；新增一鍵驗收 `tools/verify-design-options.mjs`（含離線測試）。
- 2026-10-24 設計選項「無幾何」判定：新增已知非幾何白名單（空嵌板 Empty_Panel、帷幕格線、標註、參考平面、草圖線、開口切割、約束、Level／Sketch）不計失敗但逐筆列 `ignoredNoGeometry`；帷幕牆本體且面板豎框皆在選項內視為容器；其餘 0 面元素以實例幾何／Medium／Coarse 重試，取得者列 `recoveredGeometry`。Glazed／Wall／Aluminium 等實體類仍算失敗。新增 DesignOptionNoGeometryPolicy 與 26 個 NUnit 案例；未連 Revit，重試與容器規則待實機驗證。
- 2026-10-24 實機重跑後再補四類 noGeometry 放行規則：零尺寸帷幕嵌板（System Panel 寬高皆 0）、嵌入牆嵌板（`Panel.FindHostPanel()` 指向已匯出幾何的本選項 Wall）、無分類 SketchPlane（含 1F Level）、無分類且名稱以 Wall Profile 開頭的 Family／Element。`ignoredNoGeometry` 每筆新增 `basis`。判斷輸入改為純資料 `NoGeometryFacts`／`DesignOptionNoGeometryPolicy.Evaluate`，NUnit 288→314；有尺寸 Glazed、找不到宿主牆的 Wall 嵌板、其他無分類 Element 仍算失敗。未連 Revit，待實機重跑驗證。
- 僅建置與離線驗證；尚未部署、未改 Add-ins、未建立 marker、未取得 AR_CPC 實機結果。

### 🔧 修正 — 指令與工具註冊補齊、通訊層強化（2026-10-25 提交）

- **死碼接線**：先前 commit `742efaf` 的 `list_design_options`／`export_design_options`／`export_named_views`／`open_document`／`list_open_documents`／`close_document`／`list_links`／`reload_links` 只有實作、沒有註冊，現已在 `CommandExecutor.cs` 加入分派，並在 `tools/index.ts` 把 `documentTools` 加入 full／architect／mep／structural／fire-safety 五個 profile。整地（坵塊法、限建核對、`generate_grading_analysis`、`duplicate_floor_draft`）與走動展示指令的分派、`walkthroughTools` 註冊也在此批次一併落地。
- **MCP-Server `socket.ts`**：連線去重與逾時、不再無限自動重連、斷線時一併拒絕待處理請求、依指令分級逾時（預設 300 s，長指令 600 s，`REVIT_MCP_COMMAND_TIMEOUT_MS` 可覆寫；`export_design_options`／`open_document`／`reload_links` 列入長指令）、完成後清 timer、同步送出失敗也清理 pending；新增 `socket.test.ts`、`socket-design-options.test.ts`、`design-option-tools.test.ts`。`npm test` 納入 `tools/*.test.mjs`。
- **Revit 端**：`ExternalEventManager` 由單一 action 改為佇列（避免連續請求互相覆蓋）、`RevitCommandRequest.ConnectionId`（重連後舊請求不回送新連線）、`SocketService` 連線加鎖、新連線接手時關閉舊連線並以 connectionId 區分、WebSocket 分片訊息組裝完整再處理；`StartAsync(showDialogs, repairPortConflicts)` 供自動啟動模式不彈對話框、不修 port；`Application.cs` 加 opt-in marker（`~/.revit-mcp/autostart`）單次 Idling 自動啟動與 `REVIT_MCP_PORT` 覆寫。
- 僅建置與離線驗證（R24 建置 0 錯誤、dotnet test 314、npm test 38＋10）；未部署、未連 Revit，自動啟動與佇列行為待實機驗證。

### 🆕 新增 — 整地工作流後續批次（2026-07-08 ～ 2026-10-05，既有 staged 批次整批提交）

> 本段依既有 staged 批次的檔案內容與 `log/2026-07.md` 歸納；本批次原作者未留 CHANGELOG，提交者未逐項重跑實機，僅驗證建置與離線測試。

- **坵塊法與限建核對（4 個 MCP 工具）**：`get_parcel_contour_layers`、`preview_parcel_slope`、`create_parcel_slope_map`（建築技術規則施工編 §261／§262，`domain/parcel-slope-analysis.md`）、`check_grading_parcel_limits`（整地方案 × 坵塊限建疊圖檢查，設計檔 `docs/superpowers/specs/2026-10-05-grading-parcel-limit-check-design.md`）；程式 `CommandExecutor.ParcelSlope.cs`、`CommandExecutor.GradingParcelLimitCheck.cs`、`Core/Grading/ParcelSlopeMath.cs`、`ParcelLimitCheck.cs`。
- **整地分析與樓板設計副本**：`generate_grading_analysis`（`CommandExecutor.GradingAnalysis.cs`）、`duplicate_floor_draft`（`CommandExecutor.FloorDraft.cs`，樓板比照地形走設計副本模式，設計檔 `2026-07-10-grading-floor-per-scheme-design.md`）。
- **Ribbon 與出圖**：平衡高程試算對話框 `BalancedElevationDialog`、圖框挑選 `TitleBlockPickerDialog`／`TitleBlockChoice`（取代 `TerrainViewPickerDialog`）、標註排版 `AnnotationLayoutMath`、出圖契約與 C-00c 品質改版（設計檔 `2026-07-09-grading-ribbon-output-contract-design.md`、`2026-07-10-grading-c00c-output-quality-design.md`、`2026-07-10-grading-ribbon-consolidation-design.md`）；Ribbon 圖示重生（balance／duplicate 新增，compare／set／view 移除）。
- **domain 與 skill**：新增 `domain/hillside-site-review.md`（山坡地基地檢討總流程）、`earthwork-balance.md`、`earthwork-gridsheet.md`、`parcel-slope-analysis.md`，更新 `grading-slope-classification.md`；新增 `/hillside-site-review` skill。
- **測試**：`MCP.Tests/Grading/` 新增 ParcelSlopeMath、ParcelLimitCheck、AnnotationLayout、TitleBlockChoice 測試並擴充既有案例；MCP-Server 的 `grading-tools.test.ts` 同步。
- **開發日誌**：`log/2026-07.md` 補入 2026-07-08 ～ 07-11 的整地實機驗證與逐輪修正紀錄。
- 註冊與通訊層見同批次後續 commit（`CommandExecutor.cs` 指令分派、`tools/index.ts`）；單獨此 commit 不含分派註冊。

> ✅ **2026-10-25 更新**：上方各節與下方走動展示、整地 Ribbon 等節的檔案已分批 commit（見 `docs/commit_handoff_2026-10-25.md`）。分支 `grading-workflow-v2` 與 `main` 的分歧未處理：2026-10-25 實測 `git rev-list --left-right --count main...HEAD` 為落後 230、領先 51（原 2026-09-21 記載為 192／42），整併前請先處理，見 [ROADMAP.md](ROADMAP.md) R-01。已追蹤的 `MCP/bin/Release/*`、`MCP/obj/Release/*` 建置產物未納入這些 commit。

### 🆕 新增 — `export_web_compare`：網頁檢視器 × Revit 顯示模式比對包（2026-10-17）

一次呼叫為 issue-manager S1 驗證產出同視圖、同相機的檔案：六種顯示模式 PNG（`revit_wireframe`／`hiddenLine`／`shaded`／`shadedEdges`／`consistent`／`realistic`）與 `cpc_consistent.png`／`cpc_realistic.png`、`cpc.ifc`（IFC4 Reference View，失敗退 IFC2x3 CV2.0）、`cpc.glb`（每元素一節點，`extras` 帶 elementId／uniqueId／category／family）、`camera.txt` 與 `camera.json`（Revit 與 glTF 座標、原點偏移、FOV／正交尺寸、PNG 像素）。回傳每檔路徑、大小、耗時、warnings，超過 500 MB 提醒。

- 新增 `MCP/Core/Commands/CommandExecutor.WebCompare.cs`、`MCP-Server/src/tools/web-compare-tools.ts`（full／architect profile）、`docs/WEB_COMPARE_EXPORT.md`
- `GltfBuilder` 新增 `BeginElement`／`EndElement`（逐元素節點，未使用時行為不變）；`RevitGltfExportContext` 新增 `TrackElements`（預設 false，走動展示不受影響）
- 測試：NUnit +3（逐元素節點、空元素、合併與逐元素並存）、MCP Server +4
- 2026-10-18 實機驗收（CPC 案）並補強：新增 `sectionBox`（auto＝基地線外框＋10 m，Z 取建築與地形表面再加邊距）、`camera`（匯出前設相機）、`linkedTerrain`（CustomExporter 不匯出連結 Toposolid，改自行三角化並依 section box 裁切後補進 GLB）；不再另存與 `revit_*.png` 相同的 `cpc_consistent.png`／`cpc_realistic.png`；新增 `WebCompareMath`（裁切與範圍運算，NUnit +6）。圖片空白的兩個原因（遠裁剪、Revit 硬體加速異常）見 `docs/WEB_COMPARE_EXPORT.md`
- 部署需先關閉 Revit

### 🆕 新增 — 建築走動展示交付包（7 個 MCP 工具）

把 Revit 排好的透視相機站點，變成雙擊即開的離線四視窗（影格／平面／剖面／3D）簡報網頁，四窗以「相機路徑上的位置」連動。

- **`get_camera_stations`** — 列出 `WALK-NN` 透視站點，回傳眼點／方向／視角與排站 warnings
- **`export_walkthrough_package`** — 建立交付包（平面/剖面 PNG、manifest.json、data.js、離線 viewer），含像素對位
- **`export_walkthrough_frames`** — 沿路徑逐格匯出影格 PNG，自動分批、可中斷續跑
- **`export_model_gltf`** — 匯出 glTF binary（僅材質顏色，無貼圖），可嵌入 data.js
- **`apply_camera_stations`** — 把網頁「站點編輯模式」調過的站點整批寫回 Revit（`preview`／`apply` 兩段式）
- **`export_walkthrough_depth`** — 外部 Node.js + headless Chrome 離線渲染逐格深度圖（AI 風格化前置）
- **`create_camera_stations`** — 讓 AI 從零建立 `WALK-NN` 透視站點，不需使用者先手動放相機

配套：`domain/walkthrough-package.md` SOP、`viewer/walkthrough/` 離線四視窗 viewer 與 `CONTRACT.md` 資料契約、`bridge/node/walkthrough/render-depth.mjs` 深度渲染器、`MCP/Core/Walkthrough/CameraPathMath.cs`（含 NUnit round-trip 測試）。

- 2026-10-25 本批次檔案（`CommandExecutor.Walkthrough.cs`、viewer、深度渲染 bridge、`walkthrough-tools.ts`／`walkthrough-batch.ts` 自動分批與測試、`install-addon.ps1` 的 viewer／bridge 部署步驟、`domain/walkthrough-package.md`、設計檔）整批 commit；指令分派註冊在後續「通訊層強化與指令／工具註冊」commit。`log/2026-09.md` 一併入庫。viewer 離線測試 `viewer/walkthrough/pathmath.test.cjs` 20 通過（不在 `npm test` 內，需手動 `node --test`）。

### 🐛 Bug 修正 — 走動展示（2026-09-21 實機發現）

- **影格全白**：`create_camera_stations` 把相機座標系的裁剪框 Min/Max 寫進 `Transform.Identity` 的新 `BoundingBoxXYZ`，與讀取端經 `crop.Transform.Inverse` 反推眼點的約定不一致，導致匯出的 73 張影格全是空白。改為沿用 `view.CropBox` 既有 Transform（`SetOrientation` 後即相機框）就地替換 Min/Max。此修正同時解釋了先前被誤判為誤報的「裁剪區域未置中於視線」警告。
- **glTF 截斷導致 3D 視窗不可用**：大模型撞 200 萬三角面上限時匯出提前停止，產出不完整的 glb。`export_model_gltf` 新增 `bounds`（預設 `"path"`）／`marginMeters`／`belowMeters`／`aboveMeters`，依交付包相機路徑自動計算剖面框，**以空間裁切取代類別裁切**，保留門窗、帷幕牆、家具等全部類別。決策理由見 [docs/ADR.md](docs/ADR.md) D-005。

### 💄 改善 — 離線 viewer

- 播放軸由裸 `<input type="range">` 改為**影格縮圖列 ＋ 可點選的 `WALK-NN` 站點刻度 ＋ 播放頭 ＋ hover 預覽**；讀數加上所在段落（如「WALK-02 → WALK-03」）。

### 📄 文件與治理

- **新增 [docs/ADR.md](docs/ADR.md)**：專案首份架構決策紀錄，D-001 ~ D-004 回溯補記既有決策的理由，D-005 ~ D-008 記錄走動展示本輪的決策，另列 3 條待決議題。
- **新增 [ROADMAP.md](ROADMAP.md)**：現況快照、R-01 ~ R-06 待辦與阻塞點。
- **新增 `docs/superpowers/specs/2026-09-21-walkthrough-package-design.md`**：走動展示設計檔（先前 specs 目錄只有整地工作流）。
- **本檔補記 2026-04 ~ 07 的成果**（含已打 tag 但未記錄的 `v1.6.0`）。

### 🔧 QA/QC — 由 FAILED（60 餘項）修復為 PASSED（54 PASS / 0 FAIL）

- **修正掃描器兩處誤判**：`verify-qaqc.ps1` 的過時路徑掃描現在排除 `references/qa-checklist.md`（打包進 skill 的檢查清單副本，本就刻意列舉禁用檔名，正本早已排除）與 worktree 目錄（其他分支的 checkout，理由同 `node_modules`）。
- **更正 BIM_MCP 公開站的過時計數**：8 份頁面的 Domain 45/46 → 50、Skill 22 → 23，含 og:title、hero 文案、分類標題與三層架構卡片。這些**不是**複本雜訊，是對外公開頁面上的真實錯誤。
- **補上兩張缺漏索引卡**：`domain-flow-visualization`（domain-index）與 `domain-diagram`（skills-index），並互加反查連結。

### 🆕 新增 — 整地工作流 UI（Ribbon）

- `GradingRibbonCommands`、`SchemeOverviewWindow` 等 WPF UI 與圖示；三鈕任務流（新整地方案／方案總覽／比較出圖）。

---

## [1.6.0] - 2026-07-31

### 🆕 新增 — MCP 2026-07-28 升級（Path-A dual-era + WP-F Apps）

- **工具標註**：全 167 工具補上 `title` + `readOnlyHint`/`destructiveHint`（`MCP-Server/src/tools/annotations.ts` 於 `registerRevitTools()` 中央注入）；77 唯讀 / 90 寫入 / 2 破壞性（`delete_element`、`dedup_detail_elements_in_view`）。純 metadata，舊客戶端會忽略。
- **`tools/list` 決定性排序**：依工具名稱 codepoint 排序（locale-independent），每次啟動/呼叫順序一致。
- **MCP Apps 互動式 UI（extension `io.modelcontextprotocol/ui`）**：第一個互動工具 —— `detect_clashes` 的 clash viewer（碰撞摘要 + 清單、「在 Revit 上色」→ `colorize_clashes`、逐列「定位」→ `zoom_to_element`）。以低階 `Server` 手動接線（`resources` capability + `ListResources`/`ReadResource`，MIME `text/html;profile=mcp-app`）；UI 為單一自我包含 HTML（esbuild）。需宿主支援該 extension 才會 render，否則忽略 `_meta.ui`、工具照常回傳文字。
- **SDK 升級**：`@modelcontextprotocol/sdk` 1.22 → 1.30（協定 2025-11-25，仍保留 2025-06-18 → dual-era 相容）；新增相依 `@modelcontextprotocol/ext-apps`、`zod`，devDep `esbuild`。

### 🔧 CI / QAQC

- **`.github/workflows/check-pr.yml`**：knowledge-only 限制改為僅套用外部 fork PR（`head.repo.fork == true`）；維護者同倉庫 PR 可修改程式碼與設定。
- **`scripts/verify-qaqc.ps1`**：新增 **Phase 9**（9-1 工具 annotation 覆蓋 + destructive 白名單；9-2 Apps `ui://` 資源解析 / MIME / 自我包含），與既有 8 phase 併存。

### ⏳ 延後（等官方 SDK 釋出 2026-07-28 協定）

- Stateless 連線、`server/discover`、`resultType`、Tasks core、HTTP / OAuth 傳輸與授權 —— 由每日雲端 watcher 追蹤上游 SDK，條件成立即接手（需本機 build + live-Revit red→green）。

### 📌 版號說明

- 本版將 npm 套件版號對齊專案版號線：CHANGELOG 前一版為 1.5.2，npm 套件先前停在 1.0.2，本次一併追上至 **1.6.0**（`package.json` / `server.json` / npm 三處同步）。

### 🙏 遷移

- 詳見 `docs/MIGRATION_GUIDE.md`「MCP 2026-07-28 雙時代相容升級」章節。

---

## [1.5.2] - 2026-07-16

### 🐛 Bug 修正（PowerShell 部署腳本）

- **`scripts/setup.ps1`**：修正 PowerShell 5.1 下 `$ErrorActionPreference = "Stop"` 搭配 native 指令（dotnet/npm/winget/net）`2>&1` 重導向時，會把 stderr 上的一般進度/警告行升級成終止例外的問題，導致 `dotnet build` 實際 0 錯誤卻誤報「編譯例外」。新增 `Invoke-ExternalCommand` helper，在 8 處 native 呼叫點暫時將 EAP 切回 Continue，`$LASTEXITCODE` 判斷邏輯不變。由 @ray92chiu-png 於 issue #89 精準定位並提供修法（commit `1b5a71e`，保留原作者署名）。
- **`scripts/release-port.ps1`**：橫向掃描發現 `net stop`/`net start http` 同樣踩到這顆地雷，套用同款修法（commit `33f1a44`）。

### 🙏 致謝

- 感謝首次貢獻者 @ray92chiu-png（邱仁）回報 issue #89 並附完整重現步驟與 diff，詳見 `docs/BIM_MCP/reference/contributors.html`。

---

## [fork-1.6.0] - 2026-07-31（fork 自有版本線；與 upstream 同號 1.6.0 為不同內容）

> 涵蓋 2026-04 ~ 2026-07 的社群協作、工具擴充與整地工作流三階段。此版本已打 tag（`v1.6.0`，commit `fcb61a5`）但先前未寫入本檔，於 2026-09-21 補記。

### 🆕 新增 — Toposolid 整地工作流（V1 → V3）

- **基礎**：`grade_toposolid_to_floors` 三種銜接模式（投影直貼 Footprint／外延漸變 Offset／放坡銜接 Slope）。
- **Phase 1–4**：放坡銜接框架與警告自動消化、方案登記簿與 Excel 比較表、平衡高程反求與鬆實方三本帳、表現與送審層（方案視圖／坡度熱區／標註／還原／計算書）。
- **Phase 5 + V2**：業主整地圖說五工具、六級坡 domain、三鈕任務流、A0 單張總比較圖（C-00c）。
- **V3**：板高程／斜板工具、逐邊坡率（無障礙坡道）、邊界政策模型、非控制樓板覆蓋告警（`FloorBurialCheck`，TDD）。
- **範圍線重寫**：改為「量測差異場邊界的單一封閉曲線」（TDD），並支援貼地形。
- 對應 domain：`grading-slope-classification.md`、`earthwork-balance.md`、`earthwork-gridsheet.md`。

### 🆕 新增 — 工具與能力

- **DWG 圖層批次建柱**（`create_columns_from_dwg`、`preview_dwg_columns`、`get_dwg_column_layers`）＋ `create_level`；倒角 polyline 通用解析；收編 Roy-y111 的柱號對應（`textLayerName`）成為三模式之一。
- **`analyze_floor_slopes`** 樓板坡度分析（Issue #45）。
- **MEP vs CSA 碰撞偵測**完整整合。
- **族群盤點清整**（`family-inventory-cleanup` domain + skill）。
- **`domain-diagram` skill**：腳本驅動產出 Mermaid 流程圖並回嵌 domain。
- 收編社群 fork：`modify_element_parameter` 支援 `Element.Name` 重命名（taiwanbanana）、`move_element`／`flip_element`／門窗 `sourceElementId`／牆原生屬性（poisonsam）。

### 🆕 新增 — 文件與治理

- **BIM_MCP 公開站**上線（`docs/BIM_MCP/`），含個人 LLM Wiki 專題、domain／skills 索引頁。
- **個人 vault 機制**：`vault/`（gitignored）＋ `/ingest`、`/lint`、`/wiki` 三個轉接指令。
- **`docs/PROJECT_INTRO.md`** 社群介紹文件。
- **skill 可分享化**：`.claude-plugin/marketplace.json`，`hj-pr-proposal` 可經 `/plugin install` 安裝。
- **CLAUDE.md 憲法規則**：Tool Call Data Honesty、Domain Method Compliance、Active State Re-Anchoring。
- **CLAUDE.md 英文化重構** ＋ `docs/DOCUMENT_AUDIENCE_INVENTORY.md` 文件受眾盤點。

### 🔧 QA/QC

- `verify-qaqc.ps1` 擴充至 8 階段，新增：本地 markdown 連結腐化、文件受眾分類、亂碼風險、計數宣告一致性、client config 可攜性、快照橫幅檢查。

---

## [1.5.1] - 2026-03-09

### 🐛 Bug 修正（C# — 需重新編譯）

- **`CommandExecutor.cs`**：修正 4 個問題 — null reference 風險、port 8966→8964 統一、catch 範圍過寬、重複初始化
- **`ExteriorWallOpeningChecker.cs`**：修正外牆開口條件判斷邏輯
- **`RevitMCP.csproj`**：改用 Nice3point.Revit.Sdk 6.1.0，統一支援 Revit 2022–2026

### 🆕 新增

- **`RevitCompatibility.cs`**：跨版本相容性輔助層（新增檔案）
- **`CLAUDE.md`**：Claude Code 專用上下文指引
- **`docs/MIGRATION_GUIDE.md`**：fork 成員升級遷移指南
- **`教材/`**：完整公開 8 堂課教材、投影片、延伸閱讀資源
  - 新增 `05-Skill遷移實戰篇.md`（Agent Skill 架構實作教學）

###  文件整理

- **合併後刪除**：ANNOUNCEMENT.md → CHANGELOG.md、MCP_Server_Setup_Guide.md → README.md、ARCHITECTURE.md → README.md
- **搬移**：QUICK_TEST.md → docs/、4 個學習筆記 → 教材/
- **刪除**：mission.md、Domain_to_Skill_Migration_Guide.md
- **更新**：README.md 新增導覽表、README.en.md 支援 Revit 2025/2026、DOCS_STRUCTURE.md 重寫

###  成員需執行的動作

**C# 程式碼有更新，需重新編譯 DLL：**

```powershell
cd "專案路徑/MCP"
dotnet build -c Release.R22   # Revit 2022
dotnet build -c Release.R23   # Revit 2023
dotnet build -c Release.R24   # Revit 2024
dotnet build -c Release.R25   # Revit 2025
dotnet build -c Release.R26   # Revit 2026
```

複製 DLL → Revit Addins 資料夾 → 重啟 Revit。

**MCP Server 無變動**，不需要 `npm install` 或 `npm run build`。

---

## [1.5.0] - 2026-03-04

### ✨ 新功能

#### 整合 4 個全新 MCP 工具
- **`unjoin_wall_joins` & `rejoin_wall_joins`**：解決牆體上色時的幾何接合干擾，確保視覺化上色流程準確無誤
- **`get_room_daylight_info`**：居室採光分析功能（由 DAVIT 貢獻），AI 可直接讀取並分析房間採光比例
- **`get_view_templates`**：視圖樣版查詢工具（由 Alex Huang 貢獻），支援樣版設置、篩選器與隱藏品類的整併分析

### 🔧 改進

#### 通訊標準統一
- **Port 統一為 8964**：修正部分配置文件中 port 為 8966 的不一致問題。全專案（C#、TypeScript、config.json）均統一使用 8964

#### 功能映射優化
- **完整對比驗證**：TypeScript 端工具定義與 C# 端指令處理已完全對應（37 個工具）

###  重要提醒

本次更新涉及 C# 後端邏輯與 TypeScript 工具架構的大幅變動，需重新編譯部署（參考 README.md 的部署步驟）。

---

## [1.4.1] - 2024-12-18

### 🐛 Bug 修正

#### 目錄重構後的安裝腳本路徑錯誤
- **問題**：12/17 進行目錄重構（`MCP/MCP/` → `MCP/`），但安裝腳本 `install-addon-bom.ps1` 未同步更新，導致找不到 DLL
- **症狀**：
  - 執行安裝時出現「✗ 錯誤：找不到 RevitMCP.dll」
  - Revit 啟動時無法載入 MCP Plugin
- **修正**：更新所有路徑參照為單層 `MCP\` 結構
  - `MCP\bin\Release.2024\RevitMCP.dll`
  - `MCP\RevitMCP.2024.addin`
  - `MCP\bin\Release\Newtonsoft.Json.dll`
- **影響範圍**：所有透過 `install-addon-bom.ps1` 執行安裝的用戶

### 🔧 改進

- **新增 `verify-installation.ps1`**：安裝前驗證工具
  - 檢查目錄結構是否正確
  - 檢查 DLL 是否已建置
  - 檢查安裝腳本路徑是否正確
  - 提供下一步操作建議

- **更新 `GEMINI.md`**：AI 助手智能部署指南
  - 新增環境偵測協定（Revit 版本 + AI Client）
  - 提供版本特定的建置命令對照表
  - 說明 Revit 2024 的 56 個警告是正常的（API 相容性）
  - 加入常見問題處理邏輯
  - 協助 AI 助手為使用者生成客製化部署指令

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `scripts/install-addon-bom.ps1` | 修正 3 處路徑：DLL、.addin、Newtonsoft.Json |
| `scripts/verify-installation.ps1` | 新增安裝驗證工具 |

###  重要提醒

**目錄結構已統一為單層 `MCP\` 結構，所有路徑參照請確認正確：**
-  正確：`MCP\bin\Release.2024\RevitMCP.dll`
-  錯誤：`MCP\MCP\bin\Release.2024\RevitMCP.dll`

---

## [1.4.0] - 2025-12-14

### ✨ 新功能

#### 容積檢討工具
- **新增 `get_rooms_by_level`**：取得指定樓層的所有房間清單
  - 回傳：房間名稱、編號、面積
  - 回傳：中心點座標（公釐）
  - 回傳：資料完整度統計（有/無名稱的房間數量）
  - 可用於容積檢討作業

### 🐛 Bug 修正

#### 補齊 C# 實作
- **補齊 `create_floor`**：建立樓板（原本只有 TypeScript 定義，缺少 C# 實作）
- **補齊 `modify_element_parameter`**：修改元素參數
- **補齊 `create_door`**：建立門
- **補齊 `create_window`**：建立窗

### 📚 文件更新

- 更新 README.md 工具清單，補齊遺漏的工具說明
- 新增 `domain/` 資料夾，放置容積檢討開發文件

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `MCP-Server/src/tools/revit-tools.ts` | 新增 get_rooms_by_level 工具定義 |
| `MCP/MCP/Core/CommandExecutor.cs` | 新增 5 個命令實作 |
| `README.md` | 更新工具清單 |
| `domain/README.md` | 新增容積檢討開發計劃 |

---

## [1.3.0] - 2025-12-12

### ✨ 新功能

#### 家具工具擴展
- **新增 `get_furniture_types`**：取得專案中已載入的家具類型清單
  - 回傳：類型名稱、族群名稱、是否已啟用
  - 支援類別篩選（如：椅子、桌子、床）
- **新增 `place_furniture`**：在指定位置放置家具
  - 支援指定座標（公釐）
  - 支援指定樓層
  - 支援旋轉角度（度）
- **新增 `get_room_info`**：取得房間詳細資訊
  - 回傳：房間名稱、編號、面積
  - 回傳：中心點座標（公釐）
  - 回傳：邊界範圍 BoundingBox（MinX, MinY, MaxX, MaxY）
  - 可用於智慧放置家具

### 📚 文件更新

#### Git Pull 更新提醒
- **新增**：在 README.md 和 README.en.md 最前面加入警告區塊
- **內容**：提醒使用者 git pull 後如有 C# 程式碼變更，需重新編譯並部署 DLL
- **包含**：更新類型對照表（C#/TypeScript/設定檔各自的處理方式）

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `MCP-Server/src/tools/revit-tools.ts` | 新增 3 個工具定義（#14-#16） |
| `MCP/MCP/Core/CommandExecutor.cs` | 新增 3 個命令實作 + Architecture 命名空間 |
| `README.md` | 新增 Git Pull 更新提醒區塊 |
| `README.en.md` | 新增 Git Pull 更新提醒區塊（英文版） |

---

## [1.2.0] - 2025-12-11

### ✨ 新功能

#### Grid 與 Column 工具擴展
- **新增 `get_all_grids`**：取得專案中所有網格線（Grid）資訊
  - 回傳：Grid 名稱、方向（水平/垂直）、起點/終點座標（公釐）
  - 可用於計算網格交會點，配合 `create_column` 使用
- **新增 `get_column_types`**：取得專案中可用的柱類型
  - 回傳：類型名稱、族群名稱、尺寸資訊（寬x深）
  - 支援材質篩選（如：混凝土、鋼）
- **新增 `create_column`**：在指定位置建立柱子
  - 支援指定底部/頂部樓層
  - 支援指定柱類型名稱
  - 座標使用公釐，內部自動轉換為 Revit 英尺單位

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `MCP-Server/src/tools/revit-tools.ts` | 新增 3 個工具定義 |
| `MCP/MCP/Core/CommandExecutor.cs` | 新增 3 個命令實作 |

---

## [1.1.0] - 2025-12-11

### 🐛 Bug 修正

#### JSON 屬性名稱大小寫不匹配問題
- **問題**：MCP Server 發送的 JSON 使用 camelCase（`commandName`、`parameters`、`requestId`），但 Revit Add-in (C#) 期待 PascalCase（`CommandName`、`Parameters`、`RequestId`）
- **症狀**：透過 Gemini CLI 或其他 MCP 客戶端連線時出現「命令執行逾時」錯誤
- **修正**：修改 `MCP-Server/src/socket.ts`，將發送的 JSON 屬性名稱改為 PascalCase
- **影響範圍**：所有使用 MCP Server 的客戶端（Gemini CLI、Claude Desktop、VS Code Copilot、Antigravity）

### 📚 文件更新

#### Gemini CLI MCP 設定方式錯誤修正
- **問題**：原文件說明使用 `gemini --config gemini_mcp_config.json` 參數，但 Gemini CLI 實際上使用 `~/.gemini/settings.json` 設定 MCP
- **修正**：更新 README.md 和 README.en.md，說明正確的設定方式
- **新增內容**：
  - 設定檔位置：`%USERPROFILE%\.gemini\settings.json`
  - 如何加入 `mcpServers` 區塊
  - 使用 `/mcp list` 驗證連接

#### PowerShell 執行原則錯誤解決方法
- **問題**：Windows 預設停用 PowerShell 腳本執行，導致 `npm install` 失敗
- **新增**：在文件中加入 `Set-ExecutionPolicy` 解決方法

#### Git Clone 首次設定指南
- **問題**：透過 `git clone` 取得專案的使用者無法直接使用，因為以下檔案不包含在儲存庫中：
  - `MCP-Server/build/` - 需要執行 `npm run build` 產生
  - `MCP-Server/node_modules/` - 需要執行 `npm install` 產生
  - `MCP/MCP/bin/` - 需要編譯或下載 Release
- **新增**：在 README 中加入「 透過 Git Clone 的首次設定」區塊

#### 設定檔硬編碼路徑問題
- **問題**：`gemini_mcp_config.json` 和 `claude_desktop_config.json` 使用硬編碼的使用者路徑
- **修正**：改為佔位符路徑 `【請修改此路徑】`，提醒使用者自行修改
- **保留**：`.vscode/mcp.json` 使用 `${workspaceFolder}` 變數，無需修改

---

## [1.0.0] - 2025-12-10

### ✨ 新功能

- 初始版本發布
- Revit Add-in (C#) 實作
- MCP Server (Node.js/TypeScript) 實作
- 支援 10 種 Revit 操作工具
- 支援多種 AI 平台（Claude Desktop、Gemini CLI、VS Code Copilot、Antigravity）

---

## 提交歷史對照

| Commit | 說明 |
|--------|------|
| `0dcdc54` | 修正 JSON 屬性名稱為 PascalCase |
| `348775d` | 修正 Gemini CLI MCP 設定說明 |
| `2e75839` | 新增 Git Clone 首次設定指南 |
| `ed7ee1b` | 新增英文版文件支援 |
| `a223ede` | 更新 WebSocket 說明與技術補充附錄 |
| `d088f06` | 新增安裝指令稿 |
# 變更日誌 (Changelog)

所有重要的專案變更都會記錄在此檔案中。

格式基於 [Keep a Changelog](https://keepachangelog.com/zh-TW/1.0.0/)。

---

## [Unreleased]

### 🔧 修正 — 上傳到 Issue Manager 外掛端：獨立審查（opus）後的三項必修與建議項（2026-10-25，分支 v4b3，從 v4b2 開出）

- 起因：v4b2 的獨立審查指出三個 🟡 與數個建議；細節、測試對照與變異驗證見[交班單 §11](docs/commit_handoff_v4b_2026-10-25.md)。
- **未完成上傳不再占名額**（網站端每人最多 5 個未完成 bundle、24 小時才過期）：匯出失敗、500 `finalize_failed` 後重建、簽名網址失效重建、新上傳取代待重試的舊 bundle 時，對舊 bundle 盡力 `DELETE` 一次（失敗不阻擋、不顯示，日誌一行不含編號）；`DELETE` 回 409 已 finalize 時不重建、改取回同一個 setId；429 `too_many_open_bundles` 訊息說明 24 小時自動清除。網站端沒有列出自己未完成 bundle 的端點，所以沒做「清除我的未完成上傳」。
- **上傳分段被拒也能重建**：分段 PUT 回 410／409 `bundle_failed`／`bundle_closed`／404，或簽名網址主機回 4xx（Supabase 簽名 2 小時失效），同一次上傳內自動重建一次並整批重傳；分段本身的 400（雜湊不符）仍續傳同一個 bundle；過期以伺服器回應為準，移除本機時鐘判斷。
- **`bundle_closed` 先確認再作廢**：收到 409 `bundle_closed` 時先對同一個 bundle 再送一次 finalize（冪等回同一個 setId），成功就完成、不會多出第二個工作版本；仍失敗才重建。
- 建議項：未知伺服器錯誤代碼顯示前過濾並截斷（≤ 120 字元）；`ADDIN_PUBLIC_URL` 指到不同主機／埠時給明確訊息（不再被當成 426「請更新外掛」）；上傳網址主機比對改為嚴格（`localhost`／`127.0.0.1`／`[::1]` 互為不同主機）；每次按上傳清掉先前量到的視口大小，匯出時重量（視窗開著時改版面不再用舊快取）；測試：偶發失敗 `WhileTheServerIsProcessingTheWindowSaysSo`（根因＝`Progress<T>` 讓最後一段上傳進度晚於 Stage 文字送達而蓋掉它，已改為直接呼叫）與 `CancellingWhileWaitingForBrowserLogin…`（`Cancel()` 同步執行延續後才設「正在取消」文字，改為先設再取消）、`FinalizeErrorsAreExplicitlySplitIntoRetryableAndNot` 明確列出可重試／不可重試的錯誤、schema 測試新增 `.sha256` 把關與略過原因。
- 測試：`dotnet test MCP.Tests` 562 → 596（594 通過、2 略過同基線，連跑 3 次穩定；視窗流程測試另連跑 20 次無失敗）；MCP-Server `npm test` 38＋Node 70；R24 建置 0 錯誤、警告 1184 同基線。**僅離線驗證，未啟動 Revit、未連真實 Issue Manager。**

### 🔧 修正 — 上傳到 Issue Manager 外掛端：開視窗效能（2026-10-25，分支 v4b2）

- 起因：實機在 55 張圖紙的範例專案按功能區按鈕後 Revit 凍結 12～15 分鐘。讀碼確認 `Viewport.GetBoxOutline()` 在開視窗路徑的「圖紙 × 視口」迴圈內（推測的熱點，**耗時尚未實機量測**）。
- **開視窗只讀便宜欄位**：名稱、識別碼、種類、圖紙→視口→視圖對應；視口外框（`GetBoxOutline`）不再於開窗時讀取。新增 `IProjectSource`／`SnapshotBuilder`（純邏輯，可單元測試；介面上沒有任何量測成員）。
- **昂貴資料延後到匯出**：只對「勾選後同一張圖紙仍有兩個以上視口」的視口量外框（單一視口必然是主要視口），每 6 個一批、每批一次 ExternalEvent，顯示「讀取視口大小 n/m」並可取消；量過的不重量。
- **計時日誌**：開窗三階段與量測批次各記數量與毫秒（不含圖紙或專案名稱），供實機計時；步驟見[交班單 §10](docs/commit_handoff_v4b_2026-10-25.md)。
- 測試：`dotnet test MCP.Tests` 547 → 562（560 通過、2 略過同基線）；MCP-Server `npm test` 38＋Node 68 通過；R24 建置 0 錯誤、警告 1184 同基線。**僅離線驗證，未啟動 Revit。**

### 🔧 修正 — 上傳到 Issue Manager 外掛端：對齊網站端（imv4a）版本包 API 的實際合約（2026-10-25，分支 v4b2，commit `a31fd2b`、`37415a8`）

- 起因：網站端 4A（Issue Manager `imv4a`）實作後，交班單列出 16 項與客戶端副本的差異；本批逐項處理，細節與測試對照見 [交班單 §9](docs/commit_handoff_v4b_2026-10-25.md)。
- **finalize 驗證失敗即作廢**：400／413／409 `bundle_failed`／410／500 `finalize_failed`／404 時，重試改為「重新建立 bundle、整批重傳、再 finalize」（不重新匯出，先確認本機檔未被改動）；版本包過期同樣自動重建；`invalid_manifest`／`page_count_mismatch`／`invalid_pdf`／413（內容本身被拒）不提供重試並清掉本機暫存。
- **finalize 逾時與處理中**：finalize 專用 `HttpClient` 逾時 330 秒（其餘 60 秒）；逾時、502／504、409 `finalize_in_progress` 時顯示「伺服器處理中」，每 5 秒重送 finalize（冪等），上限 10 分鐘（網站端沒有 `GET /bundles/:id`）。
- **取消**：`DELETE` 回 409 `already_finalized`／`finalize_in_progress` 時如實顯示「已經上傳完成，無法取消；請到 Issue Manager 網站刪除該版本」，不假裝取消成功。
- **勾選條件**：只勾視圖（沒有圖紙也沒有模型）不能上傳（伺服器回 400 `invalid_manifest`）；圖紙 > 1,000 或視圖 > 5,000 時停用並說明。
- **manifest schema 與網站端權威檔逐欄一致**（`warnings` ≤ 200 等）；`ManifestBuilder` 截斷顯示用文字、警告超量收成一項、不能截斷的在匯出前失敗；不再輸出 `viewPositions`；新增 `docs/schemas/web-authoritative/` 原樣副本與兩邊（Node ajv、C#）差異清單測試。
- **API 細節**：建立成功 201／200 都接受並讀取 `limits`（超過上限上傳前中止）；`invalid_input`（`field:"stage"`）等 14 個錯誤碼補白話訊息；分段大小以回應 `partBytes` 為準；磁碟模式分段帶 `X-Part-Sha256`；伺服器回 `http://localhost` 上傳網址而 Issue Manager 不在本機時中止並提示設定 `ADDIN_PUBLIC_URL`。
- 假伺服器（Node）與 C# 假 API 改成網站端行為（201、`invalid_input`、三種 kind、作廢狀態機、409／410／429、finalize 延遲與失敗注入）。
- 測試：`dotnet test MCP.Tests` 479 → 547（545 通過、2 略過與基線相同）；MCP-Server `npm test` 38＋Node 68 通過；R24 建置 0 錯誤、警告 1184 同基線。**僅離線驗證（含對 Node 假伺服器的真實 HTTP 逾時／取消／作廢測試）；未連 Revit、未安裝外掛、未連真實 Issue Manager、未 push。**

### 🔧 修正 — 上傳到 Issue Manager 外掛端：獨立安全審查後修正（2026-10-25，分支 v4b，commit `fba7a60`）

- **登出／切換帳號真的撤銷伺服器端授權**：access 已過期或被 401 時改用 `refresh_token` 走撤銷端點（舊版拿過期 access 當 Bearer、伺服器端一族權杖沒被撤銷，審查探針 `revokedTokens` 0 → 2）；`LogoutAsync` 回傳 `LogoutOutcome`，失敗時視窗如實顯示「伺服器端撤銷未完成」並指引到網站帳號頁手動撤銷。
- **只執行絕對路徑的 node.exe**：不再用裸名 `node`（工作目錄／專案資料夾放假 `node.exe` 不會被執行）；往上找 `tools` 資料夾的開發路徑預設關閉（`REVITMCP_DEV_TOOLS=1` 才啟用）。
- **ExternalEvent 等待可取消、可逾時**：新增 `QueuedApiThreadRunner`（排隊取消、`Raise()` 回傳值檢查、開始前 120 秒逾時＋白話訊息、放棄的工作不會稍後被執行）；所有結束路徑釋放 `UploadFlow` 的 `_running`，不需重開 Revit。`ExternalEventManager` 新增 `TryExecuteCommand`。
- **關閉視窗（含 X）清理未完成的 bundle**（詢問「放棄這次上傳並清除？」，先刪本機檔再通知伺服器）；外掛啟動時背景清除超過 3 天的舊暫存（`BundleTempCleaner`）。
- **移除巢狀訊息迴圈**：匯出每個 Revit 步驟各自一次 ExternalEvent，步驟之間回到 UI 執行緒；移除 `IExportProgress.Pump`。取捨與「需實機觀察」項見 [ADR D-011 審查後修正](docs/adr/D-011-issue-manager-upload-addin.md) 與交班單。
- 加固：loopback `ExclusiveAddressUse` 與讀取逾時；續傳前重新計算磁碟 sha256；PDF 1 MB 串流掃描、頁數不符中止（含物件串流且頁數偏少時只警告）；登入中取消的文案；功能區面板建立包 `try/catch`。
- 測試：`dotnet test MCP.Tests` 429 → 479（+50）；MCP-Server `npm test` 38＋Node 34 通過；R24 建置 0 錯誤、警告 1184 同基線。**僅離線驗證；未連 Revit、未安裝外掛、未連真實 Issue Manager。**

### 新增 — 上傳到 Issue Manager：功能區按鈕、勾選視窗、版本包、瀏覽器授權登入（2026-10-25，分支 v4b，任務書 V4 的 4B）

- 功能區新面板「Issue Manager」＋按鈕「上傳到 Issue Manager」（`IExternalCommand`＋`ExternalEventManager` 佇列，**不經 MCP WebSocket**，MCP 服務關閉時可用）。勾選視窗：專案、設計階段（第一項「請選擇階段」、無預設值）、版本說明、圖紙集（Revit `ViewSheetSet` 為預設勾選來源）、圖紙／視口視圖樹、其他視圖分組、模型與設計選項、摘要與缺項提示。
- 一次匯出：PDF（`export_sheets_pdf` 合併單檔）、GLB（`export_design_options`，有選項分件時以 `merge-option-glbs.mjs` 合併）、3D 視角（`export_named_views`，與 GLB 同原點）→ `manifest.json`（圖號取自 Revit、UniqueId 對應、sha256）→ 背景分段上傳（可重試、已完成的檔案不重傳、可取消並 `DELETE` 伺服器暫存）→ finalize。視圖位置檔屬 V5，本案不匯出。
- 登入：瀏覽器授權碼＋PKCE（S256）＋loopback（`TcpListener` 127.0.0.1 隨機埠）；refresh token 以 Windows DPAPI 加密落檔、輪替且單鎖序列化；權杖／授權碼／verifier／state 不寫日誌。
- Revit 端接線：`RevitSelectionCollector`（圖紙、視口面積、可匯出視圖、`ViewSheetSet`）、`RevitBundleExportSteps`（經 `CommandExecutor.ExecuteCommand` 分派既有匯出指令；有設計選項分件時以 `merge-option-glbs.mjs` 合併；匯出報告 `complete:false` 即中止，不上傳缺漏的模型）、`IssueManagerSession`（共用登入狀態與 HttpClient，不自動轉址）；視窗在每個 `await` 之後切回 UI 執行緒，進度回呼帶執行代號（流程結束後的舊進度不蓋掉最後狀態）。網址設定：環境變數 `ISSUE_MANAGER_URL` 或 `%APPDATA%\RevitMCP\issue-manager.json`（無預設值、僅 https，http 限本機）。
- 新增 `docs/schemas/bundle-manifest.schema.json`（客戶端副本，待與網站端 4A 對齊）與共用 fixture、假 Issue Manager（`tools/fake-issue-manager/server.mjs`）、`scripts/install-addon.ps1` 部署 GLB 合併腳本。詳 [docs/ISSUE_MANAGER_UPLOAD.md](docs/ISSUE_MANAGER_UPLOAD.md)、[docs/adr/D-011-issue-manager-upload-addin.md](docs/adr/D-011-issue-manager-upload-addin.md)。
- 測試：`dotnet test MCP.Tests` 314 → 429（新增 115，含 Node 假伺服器整合測試、WPF 視窗綁定與整段流程測試）；`tools/*.test.mjs` 10 → 34。R24 建置 0 錯誤、警告數 1184 與基線相同。**僅離線驗證；未連 Revit、未安裝外掛、未連真實 Issue Manager。**
- 文件：新增 [docs/ISSUE_MANAGER_UPLOAD.md](docs/ISSUE_MANAGER_UPLOAD.md)（設定、流程、登入、檔案地圖、假伺服器、與網站端 schema 的對齊）、[ADR D-011](docs/adr/D-011-issue-manager-upload-addin.md)、LESSONS L-18～L-20、ROADMAP R-08、交班單 [docs/commit_handoff_v4b_2026-10-25.md](docs/commit_handoff_v4b_2026-10-25.md)（含給 Alex 的實機測試清單 T1～T12）；SPEC、文件清單、PROJECT_INTRO 同步。
### 🔧 修正 — viewsync 透視視野：IM 對位視圖畫面空白（2026-10-31）

- Revit 2024 實測：透視裁剪框 X／Y 是對稱矩形，位於眼睛前方固定 0.1 ft 的焦距平面（與近裁剪、目標距離無關）。舊 TargetPlane 換算以目標距離 63 m 算出 X ±152.7、Y ±85.8 ft，Revit 解讀為約 180° 視角，畫面空白。
- `ViewSyncMath`：新增 `FovCropModel.FocalPlane`（預設）與 `RevitPerspectiveFocalFeet`、`RescaleCropToFov`；TargetPlane／NearPlane 標為已證偽、只供 debug 對照。`ViewSyncSetPerspectiveCrop` 套用後 Regenerate、以裁剪形狀讀回實際視角，差超過 0.2° 依 tan 比例校正一次。`viewsync_debug_fov` 預設模型同步，讀回多 `revitFov` 與焦距平面隱含視角。
- NUnit 464 通過（新增實測重現案例）；R24 建置 0 錯誤。未部署，待主線重部署後送 p_temp.json 驗證畫面。

### 新增 — 設計選項實體幾何、命名視圖與無人操作工具（2026-10-23）

- 新增 list_design_options／export_design_options／export_named_views；export_web_compare 以 designOptions:true 選用新流程，預設保留原匯出。穩定 UniqueId、逐元素 designOption extras、design_options.json 及共用原點相機資料。
- 主模型一次＋逐 host option 真實幾何，暫存視圖 TransactionGroup RollBack；API 可見性缺口、後備材質／裁切差異及不完整結果明示。tools/merge-option-glbs.mjs 合併實際 GLB，驗證分件與索引。
- opt-in marker 單次 Idling 自動啟動；新增 open/list/close documents、list/reload links。預設detach開檔，髒文件關閉需明示捨棄；auto不彈啟動對話框、不修port、不殺程序。連結reload會清Undo，整批先驗證。
- 可重跑 JSON 請求、正式 bridge 命令列工具與 GLB inspector；長任務 timeout、完成 timer 清理及錯誤紀錄。詳 docs/WEB_COMPARE_EXPORT.md、docs/adr/D-010-design-options-and-named-views.md。
- 2026-10-24 補強：list_design_options 加 `mainModelElementCount`；export_design_options 報告頂層加 `textureProblems`（找不到貼圖的檔名與原路徑）；新增一鍵驗收 `tools/verify-design-options.mjs`（含離線測試）。
- 2026-10-24 設計選項「無幾何」判定：新增已知非幾何白名單（空嵌板 Empty_Panel、帷幕格線、標註、參考平面、草圖線、開口切割、約束、Level／Sketch）不計失敗但逐筆列 `ignoredNoGeometry`；帷幕牆本體且面板豎框皆在選項內視為容器；其餘 0 面元素以實例幾何／Medium／Coarse 重試，取得者列 `recoveredGeometry`。Glazed／Wall／Aluminium 等實體類仍算失敗。新增 DesignOptionNoGeometryPolicy 與 26 個 NUnit 案例；未連 Revit，重試與容器規則待實機驗證。
- 2026-10-24 實機重跑後再補四類 noGeometry 放行規則：零尺寸帷幕嵌板（System Panel 寬高皆 0）、嵌入牆嵌板（`Panel.FindHostPanel()` 指向已匯出幾何的本選項 Wall）、無分類 SketchPlane（含 1F Level）、無分類且名稱以 Wall Profile 開頭的 Family／Element。`ignoredNoGeometry` 每筆新增 `basis`。判斷輸入改為純資料 `NoGeometryFacts`／`DesignOptionNoGeometryPolicy.Evaluate`，NUnit 288→314；有尺寸 Glazed、找不到宿主牆的 Wall 嵌板、其他無分類 Element 仍算失敗。未連 Revit，待實機重跑驗證。
- 僅建置與離線驗證；尚未部署、未改 Add-ins、未建立 marker、未取得 AR_CPC 實機結果。

### 🔧 修正 — 指令與工具註冊補齊、通訊層強化（2026-10-25 提交）

- **死碼接線**：先前 commit `742efaf` 的 `list_design_options`／`export_design_options`／`export_named_views`／`open_document`／`list_open_documents`／`close_document`／`list_links`／`reload_links` 只有實作、沒有註冊，現已在 `CommandExecutor.cs` 加入分派，並在 `tools/index.ts` 把 `documentTools` 加入 full／architect／mep／structural／fire-safety 五個 profile。整地（坵塊法、限建核對、`generate_grading_analysis`、`duplicate_floor_draft`）與走動展示指令的分派、`walkthroughTools` 註冊也在此批次一併落地。
- **MCP-Server `socket.ts`**：連線去重與逾時、不再無限自動重連、斷線時一併拒絕待處理請求、依指令分級逾時（預設 300 s，長指令 600 s，`REVIT_MCP_COMMAND_TIMEOUT_MS` 可覆寫；`export_design_options`／`open_document`／`reload_links` 列入長指令）、完成後清 timer、同步送出失敗也清理 pending；新增 `socket.test.ts`、`socket-design-options.test.ts`、`design-option-tools.test.ts`。`npm test` 納入 `tools/*.test.mjs`。
- **Revit 端**：`ExternalEventManager` 由單一 action 改為佇列（避免連續請求互相覆蓋）、`RevitCommandRequest.ConnectionId`（重連後舊請求不回送新連線）、`SocketService` 連線加鎖、新連線接手時關閉舊連線並以 connectionId 區分、WebSocket 分片訊息組裝完整再處理；`StartAsync(showDialogs, repairPortConflicts)` 供自動啟動模式不彈對話框、不修 port；`Application.cs` 加 opt-in marker（`~/.revit-mcp/autostart`）單次 Idling 自動啟動與 `REVIT_MCP_PORT` 覆寫。
- 僅建置與離線驗證（R24 建置 0 錯誤、dotnet test 314、npm test 38＋10）；未部署、未連 Revit，自動啟動與佇列行為待實機驗證。

### 🆕 新增 — 整地工作流後續批次（2026-07-08 ～ 2026-10-05，既有 staged 批次整批提交）

> 本段依既有 staged 批次的檔案內容與 `log/2026-07.md` 歸納；本批次原作者未留 CHANGELOG，提交者未逐項重跑實機，僅驗證建置與離線測試。

- **坵塊法與限建核對（4 個 MCP 工具）**：`get_parcel_contour_layers`、`preview_parcel_slope`、`create_parcel_slope_map`（建築技術規則施工編 §261／§262，`domain/parcel-slope-analysis.md`）、`check_grading_parcel_limits`（整地方案 × 坵塊限建疊圖檢查，設計檔 `docs/superpowers/specs/2026-10-05-grading-parcel-limit-check-design.md`）；程式 `CommandExecutor.ParcelSlope.cs`、`CommandExecutor.GradingParcelLimitCheck.cs`、`Core/Grading/ParcelSlopeMath.cs`、`ParcelLimitCheck.cs`。
- **整地分析與樓板設計副本**：`generate_grading_analysis`（`CommandExecutor.GradingAnalysis.cs`）、`duplicate_floor_draft`（`CommandExecutor.FloorDraft.cs`，樓板比照地形走設計副本模式，設計檔 `2026-07-10-grading-floor-per-scheme-design.md`）。
- **Ribbon 與出圖**：平衡高程試算對話框 `BalancedElevationDialog`、圖框挑選 `TitleBlockPickerDialog`／`TitleBlockChoice`（取代 `TerrainViewPickerDialog`）、標註排版 `AnnotationLayoutMath`、出圖契約與 C-00c 品質改版（設計檔 `2026-07-09-grading-ribbon-output-contract-design.md`、`2026-07-10-grading-c00c-output-quality-design.md`、`2026-07-10-grading-ribbon-consolidation-design.md`）；Ribbon 圖示重生（balance／duplicate 新增，compare／set／view 移除）。
- **domain 與 skill**：新增 `domain/hillside-site-review.md`（山坡地基地檢討總流程）、`earthwork-balance.md`、`earthwork-gridsheet.md`、`parcel-slope-analysis.md`，更新 `grading-slope-classification.md`；新增 `/hillside-site-review` skill。
- **測試**：`MCP.Tests/Grading/` 新增 ParcelSlopeMath、ParcelLimitCheck、AnnotationLayout、TitleBlockChoice 測試並擴充既有案例；MCP-Server 的 `grading-tools.test.ts` 同步。
- **開發日誌**：`log/2026-07.md` 補入 2026-07-08 ～ 07-11 的整地實機驗證與逐輪修正紀錄。
- 註冊與通訊層見同批次後續 commit（`CommandExecutor.cs` 指令分派、`tools/index.ts`）；單獨此 commit 不含分派註冊。

> ✅ **2026-10-25 更新**：上方各節與下方走動展示、整地 Ribbon 等節的檔案已分批 commit（見 `docs/commit_handoff_2026-10-25.md`）。分支 `grading-workflow-v2` 與 `main` 的分歧未處理：2026-10-25 實測 `git rev-list --left-right --count main...HEAD` 為落後 230、領先 51（原 2026-09-21 記載為 192／42），整併前請先處理，見 [ROADMAP.md](ROADMAP.md) R-01。已追蹤的 `MCP/bin/Release/*`、`MCP/obj/Release/*` 建置產物未納入這些 commit。

### 🆕 新增 — `export_web_compare`：網頁檢視器 × Revit 顯示模式比對包（2026-10-17）

一次呼叫為 issue-manager S1 驗證產出同視圖、同相機的檔案：六種顯示模式 PNG（`revit_wireframe`／`hiddenLine`／`shaded`／`shadedEdges`／`consistent`／`realistic`）與 `cpc_consistent.png`／`cpc_realistic.png`、`cpc.ifc`（IFC4 Reference View，失敗退 IFC2x3 CV2.0）、`cpc.glb`（每元素一節點，`extras` 帶 elementId／uniqueId／category／family）、`camera.txt` 與 `camera.json`（Revit 與 glTF 座標、原點偏移、FOV／正交尺寸、PNG 像素）。回傳每檔路徑、大小、耗時、warnings，超過 500 MB 提醒。

- 新增 `MCP/Core/Commands/CommandExecutor.WebCompare.cs`、`MCP-Server/src/tools/web-compare-tools.ts`（full／architect profile）、`docs/WEB_COMPARE_EXPORT.md`
- `GltfBuilder` 新增 `BeginElement`／`EndElement`（逐元素節點，未使用時行為不變）；`RevitGltfExportContext` 新增 `TrackElements`（預設 false，走動展示不受影響）
- 測試：NUnit +3（逐元素節點、空元素、合併與逐元素並存）、MCP Server +4
- 2026-10-18 實機驗收（CPC 案）並補強：新增 `sectionBox`（auto＝基地線外框＋10 m，Z 取建築與地形表面再加邊距）、`camera`（匯出前設相機）、`linkedTerrain`（CustomExporter 不匯出連結 Toposolid，改自行三角化並依 section box 裁切後補進 GLB）；不再另存與 `revit_*.png` 相同的 `cpc_consistent.png`／`cpc_realistic.png`；新增 `WebCompareMath`（裁切與範圍運算，NUnit +6）。圖片空白的兩個原因（遠裁剪、Revit 硬體加速異常）見 `docs/WEB_COMPARE_EXPORT.md`
- 部署需先關閉 Revit

### 🆕 新增 — 建築走動展示交付包（7 個 MCP 工具）

把 Revit 排好的透視相機站點，變成雙擊即開的離線四視窗（影格／平面／剖面／3D）簡報網頁，四窗以「相機路徑上的位置」連動。

- **`get_camera_stations`** — 列出 `WALK-NN` 透視站點，回傳眼點／方向／視角與排站 warnings
- **`export_walkthrough_package`** — 建立交付包（平面/剖面 PNG、manifest.json、data.js、離線 viewer），含像素對位
- **`export_walkthrough_frames`** — 沿路徑逐格匯出影格 PNG，自動分批、可中斷續跑
- **`export_model_gltf`** — 匯出 glTF binary（僅材質顏色，無貼圖），可嵌入 data.js
- **`apply_camera_stations`** — 把網頁「站點編輯模式」調過的站點整批寫回 Revit（`preview`／`apply` 兩段式）
- **`export_walkthrough_depth`** — 外部 Node.js + headless Chrome 離線渲染逐格深度圖（AI 風格化前置）
- **`create_camera_stations`** — 讓 AI 從零建立 `WALK-NN` 透視站點，不需使用者先手動放相機

配套：`domain/walkthrough-package.md` SOP、`viewer/walkthrough/` 離線四視窗 viewer 與 `CONTRACT.md` 資料契約、`bridge/node/walkthrough/render-depth.mjs` 深度渲染器、`MCP/Core/Walkthrough/CameraPathMath.cs`（含 NUnit round-trip 測試）。

- 2026-10-25 本批次檔案（`CommandExecutor.Walkthrough.cs`、viewer、深度渲染 bridge、`walkthrough-tools.ts`／`walkthrough-batch.ts` 自動分批與測試、`install-addon.ps1` 的 viewer／bridge 部署步驟、`domain/walkthrough-package.md`、設計檔）整批 commit；指令分派註冊在後續「通訊層強化與指令／工具註冊」commit。`log/2026-09.md` 一併入庫。viewer 離線測試 `viewer/walkthrough/pathmath.test.cjs` 20 通過（不在 `npm test` 內，需手動 `node --test`）。

### 🐛 Bug 修正 — 走動展示（2026-09-21 實機發現）

- **影格全白**：`create_camera_stations` 把相機座標系的裁剪框 Min/Max 寫進 `Transform.Identity` 的新 `BoundingBoxXYZ`，與讀取端經 `crop.Transform.Inverse` 反推眼點的約定不一致，導致匯出的 73 張影格全是空白。改為沿用 `view.CropBox` 既有 Transform（`SetOrientation` 後即相機框）就地替換 Min/Max。此修正同時解釋了先前被誤判為誤報的「裁剪區域未置中於視線」警告。
- **glTF 截斷導致 3D 視窗不可用**：大模型撞 200 萬三角面上限時匯出提前停止，產出不完整的 glb。`export_model_gltf` 新增 `bounds`（預設 `"path"`）／`marginMeters`／`belowMeters`／`aboveMeters`，依交付包相機路徑自動計算剖面框，**以空間裁切取代類別裁切**，保留門窗、帷幕牆、家具等全部類別。決策理由見 [docs/ADR.md](docs/ADR.md) D-005。

### 💄 改善 — 離線 viewer

- 播放軸由裸 `<input type="range">` 改為**影格縮圖列 ＋ 可點選的 `WALK-NN` 站點刻度 ＋ 播放頭 ＋ hover 預覽**；讀數加上所在段落（如「WALK-02 → WALK-03」）。

### 📄 文件與治理

- **新增 [docs/ADR.md](docs/ADR.md)**：專案首份架構決策紀錄，D-001 ~ D-004 回溯補記既有決策的理由，D-005 ~ D-008 記錄走動展示本輪的決策，另列 3 條待決議題。
- **新增 [ROADMAP.md](ROADMAP.md)**：現況快照、R-01 ~ R-06 待辦與阻塞點。
- **新增 `docs/superpowers/specs/2026-09-21-walkthrough-package-design.md`**：走動展示設計檔（先前 specs 目錄只有整地工作流）。
- **本檔補記 2026-04 ~ 07 的成果**（含已打 tag 但未記錄的 `v1.6.0`）。

### 🔧 QA/QC — 由 FAILED（60 餘項）修復為 PASSED（54 PASS / 0 FAIL）

- **修正掃描器兩處誤判**：`verify-qaqc.ps1` 的過時路徑掃描現在排除 `references/qa-checklist.md`（打包進 skill 的檢查清單副本，本就刻意列舉禁用檔名，正本早已排除）與 worktree 目錄（其他分支的 checkout，理由同 `node_modules`）。
- **更正 BIM_MCP 公開站的過時計數**：8 份頁面的 Domain 45/46 → 50、Skill 22 → 23，含 og:title、hero 文案、分類標題與三層架構卡片。這些**不是**複本雜訊，是對外公開頁面上的真實錯誤。
- **補上兩張缺漏索引卡**：`domain-flow-visualization`（domain-index）與 `domain-diagram`（skills-index），並互加反查連結。

### 🆕 新增 — 整地工作流 UI（Ribbon）

- `GradingRibbonCommands`、`SchemeOverviewWindow` 等 WPF UI 與圖示；三鈕任務流（新整地方案／方案總覽／比較出圖）。

---

## [1.6.0] - 2026-07-31

> 涵蓋 2026-04 ~ 2026-07 的社群協作、工具擴充與整地工作流三階段。此版本已打 tag（`v1.6.0`，commit `fcb61a5`）但先前未寫入本檔，於 2026-09-21 補記。

### 🆕 新增 — Toposolid 整地工作流（V1 → V3）

- **基礎**：`grade_toposolid_to_floors` 三種銜接模式（投影直貼 Footprint／外延漸變 Offset／放坡銜接 Slope）。
- **Phase 1–4**：放坡銜接框架與警告自動消化、方案登記簿與 Excel 比較表、平衡高程反求與鬆實方三本帳、表現與送審層（方案視圖／坡度熱區／標註／還原／計算書）。
- **Phase 5 + V2**：業主整地圖說五工具、六級坡 domain、三鈕任務流、A0 單張總比較圖（C-00c）。
- **V3**：板高程／斜板工具、逐邊坡率（無障礙坡道）、邊界政策模型、非控制樓板覆蓋告警（`FloorBurialCheck`，TDD）。
- **範圍線重寫**：改為「量測差異場邊界的單一封閉曲線」（TDD），並支援貼地形。
- 對應 domain：`grading-slope-classification.md`、`earthwork-balance.md`、`earthwork-gridsheet.md`。

### 🆕 新增 — 工具與能力

- **DWG 圖層批次建柱**（`create_columns_from_dwg`、`preview_dwg_columns`、`get_dwg_column_layers`）＋ `create_level`；倒角 polyline 通用解析；收編 Roy-y111 的柱號對應（`textLayerName`）成為三模式之一。
- **`analyze_floor_slopes`** 樓板坡度分析（Issue #45）。
- **MEP vs CSA 碰撞偵測**完整整合。
- **族群盤點清整**（`family-inventory-cleanup` domain + skill）。
- **`domain-diagram` skill**：腳本驅動產出 Mermaid 流程圖並回嵌 domain。
- 收編社群 fork：`modify_element_parameter` 支援 `Element.Name` 重命名（taiwanbanana）、`move_element`／`flip_element`／門窗 `sourceElementId`／牆原生屬性（poisonsam）。

### 🆕 新增 — 文件與治理

- **BIM_MCP 公開站**上線（`docs/BIM_MCP/`），含個人 LLM Wiki 專題、domain／skills 索引頁。
- **個人 vault 機制**：`vault/`（gitignored）＋ `/ingest`、`/lint`、`/wiki` 三個轉接指令。
- **`docs/PROJECT_INTRO.md`** 社群介紹文件。
- **skill 可分享化**：`.claude-plugin/marketplace.json`，`hj-pr-proposal` 可經 `/plugin install` 安裝。
- **CLAUDE.md 憲法規則**：Tool Call Data Honesty、Domain Method Compliance、Active State Re-Anchoring。
- **CLAUDE.md 英文化重構** ＋ `docs/DOCUMENT_AUDIENCE_INVENTORY.md` 文件受眾盤點。

### 🔧 QA/QC

- `verify-qaqc.ps1` 擴充至 8 階段，新增：本地 markdown 連結腐化、文件受眾分類、亂碼風險、計數宣告一致性、client config 可攜性、快照橫幅檢查。

---

## [1.5.1] - 2026-03-09

### 🐛 Bug 修正（C# — 需重新編譯）

- **`CommandExecutor.cs`**：修正 4 個問題 — null reference 風險、port 8966→8964 統一、catch 範圍過寬、重複初始化
- **`ExteriorWallOpeningChecker.cs`**：修正外牆開口條件判斷邏輯
- **`RevitMCP.csproj`**：改用 Nice3point.Revit.Sdk 6.1.0，統一支援 Revit 2022–2026

### 🆕 新增

- **`RevitCompatibility.cs`**：跨版本相容性輔助層（新增檔案）
- **`CLAUDE.md`**：Claude Code 專用上下文指引
- **`docs/MIGRATION_GUIDE.md`**：fork 成員升級遷移指南
- **`教材/`**：完整公開 8 堂課教材、投影片、延伸閱讀資源
  - 新增 `05-Skill遷移實戰篇.md`（Agent Skill 架構實作教學）

###  文件整理

- **合併後刪除**：ANNOUNCEMENT.md → CHANGELOG.md、MCP_Server_Setup_Guide.md → README.md、ARCHITECTURE.md → README.md
- **搬移**：QUICK_TEST.md → docs/、4 個學習筆記 → 教材/
- **刪除**：mission.md、Domain_to_Skill_Migration_Guide.md
- **更新**：README.md 新增導覽表、README.en.md 支援 Revit 2025/2026、DOCS_STRUCTURE.md 重寫

###  成員需執行的動作

**C# 程式碼有更新，需重新編譯 DLL：**

```powershell
cd "專案路徑/MCP"
dotnet build -c Release.R22   # Revit 2022
dotnet build -c Release.R23   # Revit 2023
dotnet build -c Release.R24   # Revit 2024
dotnet build -c Release.R25   # Revit 2025
dotnet build -c Release.R26   # Revit 2026
```

複製 DLL → Revit Addins 資料夾 → 重啟 Revit。

**MCP Server 無變動**，不需要 `npm install` 或 `npm run build`。

---

## [1.5.0] - 2026-03-04

### ✨ 新功能

#### 整合 4 個全新 MCP 工具
- **`unjoin_wall_joins` & `rejoin_wall_joins`**：解決牆體上色時的幾何接合干擾，確保視覺化上色流程準確無誤
- **`get_room_daylight_info`**：居室採光分析功能（由 DAVIT 貢獻），AI 可直接讀取並分析房間採光比例
- **`get_view_templates`**：視圖樣版查詢工具（由 Alex Huang 貢獻），支援樣版設置、篩選器與隱藏品類的整併分析

### 🔧 改進

#### 通訊標準統一
- **Port 統一為 8964**：修正部分配置文件中 port 為 8966 的不一致問題。全專案（C#、TypeScript、config.json）均統一使用 8964

#### 功能映射優化
- **完整對比驗證**：TypeScript 端工具定義與 C# 端指令處理已完全對應（37 個工具）

###  重要提醒

本次更新涉及 C# 後端邏輯與 TypeScript 工具架構的大幅變動，需重新編譯部署（參考 README.md 的部署步驟）。

---

## [1.4.1] - 2024-12-18

### 🐛 Bug 修正

#### 目錄重構後的安裝腳本路徑錯誤
- **問題**：12/17 進行目錄重構（`MCP/MCP/` → `MCP/`），但安裝腳本 `install-addon-bom.ps1` 未同步更新，導致找不到 DLL
- **症狀**：
  - 執行安裝時出現「✗ 錯誤：找不到 RevitMCP.dll」
  - Revit 啟動時無法載入 MCP Plugin
- **修正**：更新所有路徑參照為單層 `MCP\` 結構
  - `MCP\bin\Release.2024\RevitMCP.dll`
  - `MCP\RevitMCP.2024.addin`
  - `MCP\bin\Release\Newtonsoft.Json.dll`
- **影響範圍**：所有透過 `install-addon-bom.ps1` 執行安裝的用戶

### 🔧 改進

- **新增 `verify-installation.ps1`**：安裝前驗證工具
  - 檢查目錄結構是否正確
  - 檢查 DLL 是否已建置
  - 檢查安裝腳本路徑是否正確
  - 提供下一步操作建議

- **更新 `GEMINI.md`**：AI 助手智能部署指南
  - 新增環境偵測協定（Revit 版本 + AI Client）
  - 提供版本特定的建置命令對照表
  - 說明 Revit 2024 的 56 個警告是正常的（API 相容性）
  - 加入常見問題處理邏輯
  - 協助 AI 助手為使用者生成客製化部署指令

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `scripts/install-addon-bom.ps1` | 修正 3 處路徑：DLL、.addin、Newtonsoft.Json |
| `scripts/verify-installation.ps1` | 新增安裝驗證工具 |

###  重要提醒

**目錄結構已統一為單層 `MCP\` 結構，所有路徑參照請確認正確：**
-  正確：`MCP\bin\Release.2024\RevitMCP.dll`
-  錯誤：`MCP\MCP\bin\Release.2024\RevitMCP.dll`

---

## [1.4.0] - 2025-12-14

### ✨ 新功能

#### 容積檢討工具
- **新增 `get_rooms_by_level`**：取得指定樓層的所有房間清單
  - 回傳：房間名稱、編號、面積
  - 回傳：中心點座標（公釐）
  - 回傳：資料完整度統計（有/無名稱的房間數量）
  - 可用於容積檢討作業

### 🐛 Bug 修正

#### 補齊 C# 實作
- **補齊 `create_floor`**：建立樓板（原本只有 TypeScript 定義，缺少 C# 實作）
- **補齊 `modify_element_parameter`**：修改元素參數
- **補齊 `create_door`**：建立門
- **補齊 `create_window`**：建立窗

### 📚 文件更新

- 更新 README.md 工具清單，補齊遺漏的工具說明
- 新增 `domain/` 資料夾，放置容積檢討開發文件

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `MCP-Server/src/tools/revit-tools.ts` | 新增 get_rooms_by_level 工具定義 |
| `MCP/MCP/Core/CommandExecutor.cs` | 新增 5 個命令實作 |
| `README.md` | 更新工具清單 |
| `domain/README.md` | 新增容積檢討開發計劃 |

---

## [1.3.0] - 2025-12-12

### ✨ 新功能

#### 家具工具擴展
- **新增 `get_furniture_types`**：取得專案中已載入的家具類型清單
  - 回傳：類型名稱、族群名稱、是否已啟用
  - 支援類別篩選（如：椅子、桌子、床）
- **新增 `place_furniture`**：在指定位置放置家具
  - 支援指定座標（公釐）
  - 支援指定樓層
  - 支援旋轉角度（度）
- **新增 `get_room_info`**：取得房間詳細資訊
  - 回傳：房間名稱、編號、面積
  - 回傳：中心點座標（公釐）
  - 回傳：邊界範圍 BoundingBox（MinX, MinY, MaxX, MaxY）
  - 可用於智慧放置家具

### 📚 文件更新

#### Git Pull 更新提醒
- **新增**：在 README.md 和 README.en.md 最前面加入警告區塊
- **內容**：提醒使用者 git pull 後如有 C# 程式碼變更，需重新編譯並部署 DLL
- **包含**：更新類型對照表（C#/TypeScript/設定檔各自的處理方式）

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `MCP-Server/src/tools/revit-tools.ts` | 新增 3 個工具定義（#14-#16） |
| `MCP/MCP/Core/CommandExecutor.cs` | 新增 3 個命令實作 + Architecture 命名空間 |
| `README.md` | 新增 Git Pull 更新提醒區塊 |
| `README.en.md` | 新增 Git Pull 更新提醒區塊（英文版） |

---

## [1.2.0] - 2025-12-11

### ✨ 新功能

#### Grid 與 Column 工具擴展
- **新增 `get_all_grids`**：取得專案中所有網格線（Grid）資訊
  - 回傳：Grid 名稱、方向（水平/垂直）、起點/終點座標（公釐）
  - 可用於計算網格交會點，配合 `create_column` 使用
- **新增 `get_column_types`**：取得專案中可用的柱類型
  - 回傳：類型名稱、族群名稱、尺寸資訊（寬x深）
  - 支援材質篩選（如：混凝土、鋼）
- **新增 `create_column`**：在指定位置建立柱子
  - 支援指定底部/頂部樓層
  - 支援指定柱類型名稱
  - 座標使用公釐，內部自動轉換為 Revit 英尺單位

###  修改檔案

| 檔案 | 變更 |
|------|------|
| `MCP-Server/src/tools/revit-tools.ts` | 新增 3 個工具定義 |
| `MCP/MCP/Core/CommandExecutor.cs` | 新增 3 個命令實作 |

---

## [1.1.0] - 2025-12-11

### 🐛 Bug 修正

#### JSON 屬性名稱大小寫不匹配問題
- **問題**：MCP Server 發送的 JSON 使用 camelCase（`commandName`、`parameters`、`requestId`），但 Revit Add-in (C#) 期待 PascalCase（`CommandName`、`Parameters`、`RequestId`）
- **症狀**：透過 Gemini CLI 或其他 MCP 客戶端連線時出現「命令執行逾時」錯誤
- **修正**：修改 `MCP-Server/src/socket.ts`，將發送的 JSON 屬性名稱改為 PascalCase
- **影響範圍**：所有使用 MCP Server 的客戶端（Gemini CLI、Claude Desktop、VS Code Copilot、Antigravity）

### 📚 文件更新

#### Gemini CLI MCP 設定方式錯誤修正
- **問題**：原文件說明使用 `gemini --config gemini_mcp_config.json` 參數，但 Gemini CLI 實際上使用 `~/.gemini/settings.json` 設定 MCP
- **修正**：更新 README.md 和 README.en.md，說明正確的設定方式
- **新增內容**：
  - 設定檔位置：`%USERPROFILE%\.gemini\settings.json`
  - 如何加入 `mcpServers` 區塊
  - 使用 `/mcp list` 驗證連接

#### PowerShell 執行原則錯誤解決方法
- **問題**：Windows 預設停用 PowerShell 腳本執行，導致 `npm install` 失敗
- **新增**：在文件中加入 `Set-ExecutionPolicy` 解決方法

#### Git Clone 首次設定指南
- **問題**：透過 `git clone` 取得專案的使用者無法直接使用，因為以下檔案不包含在儲存庫中：
  - `MCP-Server/build/` - 需要執行 `npm run build` 產生
  - `MCP-Server/node_modules/` - 需要執行 `npm install` 產生
  - `MCP/MCP/bin/` - 需要編譯或下載 Release
- **新增**：在 README 中加入「 透過 Git Clone 的首次設定」區塊

#### 設定檔硬編碼路徑問題
- **問題**：`gemini_mcp_config.json` 和 `claude_desktop_config.json` 使用硬編碼的使用者路徑
- **修正**：改為佔位符路徑 `【請修改此路徑】`，提醒使用者自行修改
- **保留**：`.vscode/mcp.json` 使用 `${workspaceFolder}` 變數，無需修改

---

## [1.0.0] - 2025-12-10

### ✨ 新功能

- 初始版本發布
- Revit Add-in (C#) 實作
- MCP Server (Node.js/TypeScript) 實作
- 支援 10 種 Revit 操作工具
- 支援多種 AI 平台（Claude Desktop、Gemini CLI、VS Code Copilot、Antigravity）

---

## 提交歷史對照

| Commit | 說明 |
|--------|------|
| `0dcdc54` | 修正 JSON 屬性名稱為 PascalCase |
| `348775d` | 修正 Gemini CLI MCP 設定說明 |
| `2e75839` | 新增 Git Clone 首次設定指南 |
| `ed7ee1b` | 新增英文版文件支援 |
| `a223ede` | 更新 WebSocket 說明與技術補充附錄 |
| `d088f06` | 新增安裝指令稿 |
