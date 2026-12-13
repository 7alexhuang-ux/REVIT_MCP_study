# RevitDrawingExport 變更日誌

版本字串：`src/Server/Commands.cs` 的 `CommandRouter.Version`（`ping` 回傳）。根目錄 `CHANGELOG.md` 另有彙整條目。規格見 `docs/schema.md`。

## 0.7.22（2026-12-09，未部署、未實機驗證）

0.7.21 實機（12:05，8974）：L3 嚴格 92.04%、A301 嚴格 45.77%、A201 嚴格 93.43% 不過閘門。0.7.22 查明三個殘差、補全模型符號清單、改正 0.7.21 文件。規格 `docs/schema.md` §41，步驟 `docs/verify_0.7.22.md`，離線研究 `docs/research_cut_patterns_sections.md` §7。

- **①A301 方向不符 1082 條＝斜視牆面上的「表面圖樣」，用正確的投影規則配上（`check_cut_patterns.py`、`export_cut_patterns`）**：1,079 條集中在 Walls/Foundation - 24" Concrete 619623（牆軸與視線夾 7.5°）；它們是材料 Concrete 的**表面**圖樣 21875 Sand（Drafting，0°／60°／120°，間距 0.64 ft）畫在斜視牆面上：面內座標 (fu,fv)＝(沿牆水平, 世界 Z)，視圖 u＝u0＋sgn·s·fu、v＝v0＋fv，s＝sin7.5°＝0.1305。面內 θ→視圖 atan(tanθ／s)（60°→85.7°、120°→94.3°、0° 不變）、虛線段長 0.1056 ft×sqrt(s²cos²θ＋sin²θ)（實測 0.0917／0.0138，預測 0.0923／0.0138）、垂直距離 d／sqrt(sin²θ／s²＋cos²θ)。外掛新增：`layers[].materialSurface{fg,bg}`（材料 Surface 前景／背景，patternKey）、牆的 `surfaceFaces[]`（外／內側面 `normal`、`dotViewDir`、`sinToView`、`origin／xVector／yVector`；`HostObjectUtils.GetSideFaces`）。`check_cut_patterns.py`：沒配上切面圖樣的線，若元件有表面圖樣與斜視係數 s（cut.json `surfaceFaces[].sinToView`；舊輸出由牆厚與切面寬推 `derive_oblique_s`），改用 `fit_surface` 配：每元件**一組** (sgn,u0,v0) 以資料擬合（v0 候選＝0 與水平族相位；u0 候選＝錨線法向條件的等差數列），用取樣線選出後套全部線，容差與一般圖樣相同（0.02 ft、0.75°、虛線段）。**沒有放寬容差、沒有移出分母**。離線（cp0721）：A301 619623 的 1,079 條中 1,077 條命中（取樣 80／80），A301 嚴格 45.77%→**99.01%**（926→2003／2023）、預設 46.12%→99.75%。**u0、v0 外掛尚未輸出（面的圖樣錨點 API 未查明）；v0＝0＝Drafting 圖樣跟視圖原點，是資料觀察（0° 族 v mod 0.64＝0），不是 API 查證。**
- **②A201 垂直距離超差 14 條（無法修，已說明）**：全是 Toposolid 1264746 的 90° 短線（x＝−93.821、−69.821 各 7 條，每條 0.115 ft，連續共線，與該元件切面垂直邊同 x，y 延伸到 −9.928），垂直距離離最近的 Earth 90° 線 0.0708 ft（容差 0.02）——不是圖樣線，是切邊的延伸碎線。另有 65 條 2.2°、線寬 0.0004167（圖樣線 0.00025）的線是 Grass／Substrate／Earth 三層交界（距地表 1/3、2/3 ft），也不是圖樣。這 79 條外掛無法分辨也不該輸出成圖樣；check 新增「沒命中的短線分類」只報告不排除。A201 嚴格仍 93.43%（預設 98.77%）。
- **③L3 Sand／Wood - Finish 殘差（無法修，已說明）**：L3 沒命中 66 條全部分類：30 條線寬 0.0004167（命中線 0.00025）＝輪廓／邊界細線（Concrete 牆 13 條、柱 Sand 17 條，已在預設分母排除）；36 條 Wood - Finish（圖樣 28915 只有 45° 一組）全是 Curtain Wall Mullions（12 個豎框 ×3 條）65.5°／155.5°、長 0.047／0.208 ft、線寬 0.00025（與圖樣線同）：與豎框旋轉截面的切面邊同角度、貼近 0.13 ft，是截面的輪廓線，不是圖樣。這 36 條在兩個分母都留著（線寬相同無法機械分離）。L3 嚴格 92.04%（預設 95.49%）不變。
- **④`export_family_symbols` 全模型模式 `scope:"model"`（`SymbolExporter`、`Commands`）**：`scope`＝`"view"`（預設，同 0.7.21）｜`"model"`＝主文件**整份文件**所有 FamilyInstance＋所有已載入連結實例（不限視圖可見；連結的帶 `linkInstanceId`），不套視圖剖切高度（植栽高於剖切面也輸出）。`viewId` 仍要給（當符號線的 `Options.View`：詳細程度與子類別可見性）；連結實例找不到連結視圖時 Options 不帶 View。每個實例（含被略過者）加世界座標 `bbox3d`（`[minX,minY,minZ,maxX,maxY,maxZ]`，完整檔英呎、網頁包公尺；連結實例已套連結轉換，`ElementExtent.ReadBox`）；網頁實例包另有 `linkInstanceId`、`canopyFt`。Planting 的 `canopy` 新增 `radiusFt`／`trunkRadiusFt`（參數名稱完全相符 `Radius`／`Trunk Radius`，實例優先於類型，`CanopyMath.PickLengthByName`）；bbox 中心 `bboxCenterXy` 原本就有。`stats.scope`、`instancesWithBbox3d`、`instancesLinked`。**Revit API 層未驗證**；`tools/run_family_symbols.ps1` 加 `-Scope view|model`。
- **⑤0.7.21 文件改正**：本檔 0.7.21 條目、`verify_0.7.21.md` §1、`docs/schema.md` §40 把 Slab Edge 寫成「族群實例退回材料」是錯的（`HostedSweepType` 屬 `HostObjAttributes`，仍用型別 Coarse）；`verify_0.7.21.md` 實測欄照抄 `v0721.log`（12:05 實機）。
- 版本 0.7.22；單元測試 205→220 項（新增 `Release0722Tests` 15 項）；`check_cut_patterns.py --selftest` 39→50 項；R24 建置 0 錯誤；`run_*.ps1` 版本清單補 0.7.22，`run_cut_patterns.ps1`／`run_levels.ps1` 只收 0.7.22，`run_cut_patterns.ps1` 預設輸出 `cp0722`；未部署、未呼叫外掛（8973、8974 都沒碰）、未操作 Revit。

## 0.7.21（2026-12-09，12:05 已在 Snowdon 8974 實機驗證，見 verify_0.7.21.md；**Slab Edge 的描述在 0.7.22 改正**，見下）

0.7.20 實機（11:40，8974）六視圖全過，審查可接受（184 測試）。0.7.21 做待辦①～⑥：柱的填充來源、視圖範圍覆寫連 Plan Region、剖面／立面的 Level 線與視圖標記、0.7.20 審查小修。規格 `docs/schema.md` §40，步驟 `docs/verify_0.7.21.md`。

- **①柱（族群實例）Coarse 時退回材料圖樣（`CutPatternExporter`）**：0.7.20 只看型別「有沒有 Coarse Scale Fill 參數」，L3 柱 1275855、1275998、1363785、1440827（Rectangular Column，型別有參數但沒設圖樣）因此 `resolved.fg＝null`，但答案 0.0762 短線與材料 Gypsum Wall Board 的 Sand 重合。改成只有 HostObject（牆、樓板、屋頂、天花板，型別是 `HostObjAttributes`）用型別粗略填充，族群實例（柱、結構柱、幕牆豎框…；**不含 Slab Edge、Structural Foundations——0.7.22 改正：它們的型別是 `HostObjAttributes`，Coarse 時仍用型別粗略填充**）一律用材料切面圖樣（`CutPatternMath.UseTypeCoarseFill`）；`parts[].coarseScaleFill` 新增 `hostObject`。離線用 cp0720（`tools/recompute_coarse_0721.py` 把非 `compoundStructure` 的 Coarse 元件改回材料圖樣）：L3 柱 4 個 25 條短線全命中、Sand 0→41／41；L3 命中 722→763（預設分母 95.38%、嚴格 91.93%）；A301 離線 +29（3 個元件：Slab Edge 1、Structural Foundations 2——這 3 個離線判錯，實機 A301 沒有這 +29，926／2023＝45.77%）。**0.7.22 改正：Slab Edge 的型別 `HostedSweepType` 屬 `HostObjAttributes`，實機（12:05）`hostObject＝true`、`usedForResolve＝true`、`resolvedFrom＝typeCoarseScaleFill`（型別沒設粗略填充時 `resolved.fg＝null`），不退回材料；離線預演把它也改回材料是 `compoundStructure` 代理的誤差。** 實機柱（`hostObject＝false`）退回材料成立：L3 柱 4 個全命中、Sand 41／41。
- **②`viewRangeOverride.planRegions`（`ViewExporter`）**：`"ignore"`（預設，維持現行）｜`"follow"`。**實作與規格不同**：Revit 2024 API 讀不到也寫不了 Plan Region 的 View Range（`PLAN_REGION_VIEW_RANGE` 參數 `StorageType＝None`；`RevitAPI.xml` 無 `PlanViewRegion`），所以 `follow`＝在同一個 TransactionGroup 內**暫時刪除視圖（及相依視圖的主視圖）擁有的 Plan Region**，整張視圖套視圖自己（已位移）的範圍，匯出後 RollBack；RollBack 後重新收集區域 id 與移除前比對（`viewRangeOverride.planRegions.restored`、回應 `planRegionsRestored`），納入 `rolledBack`／`viewRangeRestored` 判斷（區域沒回來＝`rolledBack:false`、指令失敗）。`follow` 可不給偏移鍵（只移除區域）；`ignore` 單獨給仍要有偏移鍵。輸出 `viewRangeOverride.planRegions{mode, removedIds, removedCount, restored}`。`check_view_range.py` 加 G 項、`run_view_range.ps1` 加 `-PlanRegions ignore|follow`。**Revit API 層（`Document.Delete` 區域與 RollBack 還原）未驗證，是這版風險最高的項目**。
- **③`export_levels`（新指令，`LevelExporter`）**：剖面／立面／詳圖視圖的 Level 線——`viewPath3dM`（世界 XYZ，公尺）、`viewPathUv`、`horizontalInView`／`expectedVFt`／`vFt`、延伸狀態、標頭符號（`head`，類別 OST_LevelHeads）與兩端是否顯示、引線、文字（名稱＋高度顯示字串）、樣式（`Line Weight`／`Color`／`Line Pattern` 類型參數）。與 `export_grids` 同寫法（共用 `GridExporter` 的參數與標頭讀取，`ReadHead` 加類別參數）。`tools/check_levels.py` 對 `export_view_2d` 的 Levels 元件核對（水平、v、標頭名稱）。`run_levels.ps1`（連 `export_view_markers` 一起跑）。
- **③`export_view_markers` 確認支援剖面／立面 host**：標記清單與 2D 線／文字本來就依 `view.Id` 收集；補 3D 幾何（`derived.sectionLine3d`／`cropPolygon3d`：世界 XYZ 與以真實 Z 投影的 uv；0.7.20 的 `derived.*.uv` 用 host 原點高度投影，host 是垂直視圖時不可信）、輸出 `view.kind`、垂直 host 的 notes。純函式 `ViewMarkerMath.Point3d／RectCorners3d／SectionLine3d`。垂直視圖看不到標記時 `markers＝[]` 是正常結果。
- **④0.7.20 審查小修**：`check_cut_patterns.py` 報告同時列**嚴格分母**（所有短 projection 線）與**預設分母**（排除沒命中且線寬異於該元件命中線眾數線寬的線），閘門 `--gate-basis strict（預設）｜default｜both`；**只因「在切面範圍外」不再移出分母**（0.7.20 會；`--exclude-outside` 還原）——因此 A301 預設從 98.83% 變 46.12%（1,086 條被排除的線 1,072 條是 619623 斜視牆面的 Sand 表面圖樣，線寬正常），L3 預設 96.78→95.25%。`export_view_2d` 的 `fillPatterns` key 改 patternKey（主文件＝圖樣 id，連結＝`L<連結實例id>:<圖樣id>`，有 `linkInstanceId`／`patternId`），連結元件的 `fills[]`／`elements[].fill*`／`materials[].cut` 另給 `fgPatternKey`／`bgPatternKey`（`fgPattern` 欄位不變）；`check_cut_patterns.py` 的 `--from-export` 用 key。`verify_0.7.20.md` 實測欄照抄 11:40 實機 log（`scratchpad/v0720.log`）；**L3 Wood - Finish 13／37（方向不符 24）仍未說明**。
- 版本 0.7.21；單元測試 184→205 項（新增 `Release0721Tests` 21 項；既有 `CoreTests` 一處 `FillPatterns` key 改字串）；`check_cut_patterns.py --selftest` 34→39 項；新增 `check_levels.py`（7 項）、`recompute_coarse_0721.py`（6 項）selftest；`check_view_range.py --selftest` 8→10 項；R24 建置 0 錯誤；`run_cut_patterns.ps1` 只收 0.7.21、預設輸出 `cp0721`，其他 `run_*.ps1` 版本清單補 0.7.20／0.7.21；未部署、未呼叫外掛（8973、8974 都沒碰）、未操作 Revit。

## 0.7.20（2026-12-09，未部署、未實機驗證）

0.7.19 實機（10:44，8974）剖面／立面／詳圖命中率低（A301 35.84%、A201 59.93%、詳圖 1460399 51.84%），圖樣 748／1121「None」全 0%。離線分析（`docs/research_cut_patterns_sections.md`）：**不是圖樣定義或對齊錯**，是外掛查不到連結圖樣、檢查腳本只試第一組同角度 FillGrid、以及短 projection 線裡有不是切面圖樣的線。規格 `docs/schema.md` §39，步驟 `docs/verify_0.7.20.md`。

- **連結文件的圖樣（`CutPatternExporter`）**：748（Concrete）、1121（Steel）是連結模型 `Snowdon Towers Sample Structural` 的圖樣 id，0.7.19 用主文件查 `FillPatternElement` 找不到（`name＝null`、無 `grids`），該圖樣的短線全判成方向不符。改成逐圖樣記錄來源文件、從連結文件讀；連結圖樣的 `patterns` key＝`L<連結實例id>:<圖樣id>`，`resolved`／`materialCut`／`coarseScaleFill` 帶 `patternKey`（`CutPatternMath.PatternKey`）。主文件元件輸出不變。**Revit API 層未驗證。**
- **`check_cut_patterns.py`**：①同角度多組 FillGrid（Earth 0°×3／90°×3、Steel 45°×2）逐一試，不再只試第一組；②舊 `cut.json` 的連結圖樣用 `export_view_2d` 的 `fillPatterns` 補定義、新輸出用 `patternKey`；③**沒命中、且（不在元件切面範圍內或線寬異於命中線）的短線單獨計數、不進命中率**（`--no-region-filter` 還原 0.7.19 算法；命中的線不論位置都算命中）；④groups 空時只有立面／`cutElements＝0` 才「不適用」，其他視圖未通過（0.7.19 審查建議）。
- **A301 Concrete 方向不符 1095 條（619623 一個元件佔 1,079）**：牆與視線夾 7.5°（切口寬 2.0172 ft／牆厚 2.0 ft），線角度 94.3°／85.7°／0° 與 Sand（材料表面圖樣）0°／60°／120° 經斜面壓縮（tanθ／sin7.5°）的預測完全吻合＝**斜視牆面上的表面圖樣，不是切面填充**。
- **A201 Sand／Earth**：Toposolid Grassland 的 Earth（0°×3、90°×3）同角度多組格；另 63 條 2.2°、線寬 0.0004167 ft（圖樣線 0.00025 ft）是地形層交界輪廓，14 條 90°×0.115 ft 是切邊延伸碎線（殘餘）。
- **離線重跑（`cp0719`）**：P0 5420／5420＝100.00%（0.7.19：99.76%）、L3 722／746＝96.78%（93.64%）、A301 926／937＝98.83%（35.84%）、A201 1124／1138＝98.77%（59.93%）、詳圖 1460399 504／504＝100.00%（51.84%）、詳圖 2354138 197／198＝99.49%（99.49%）。`--no-region-filter`（只修圖樣補定義＋多組 FillGrid）：A301 45.77%、A201 93.43%、1460399 97.49%；`cp0718` 平面加 `--no-region-filter` 與 0.7.18／0.7.19 逐位相同（P0 99.76%、L3 93.64%）。排除條數（A301 1,086、A201 65、L3 25、P0 13、1460399 13）一律列在報表。
- **0.7.19 審查小修**：`ResolveSlot` 在「只設不可見」時 `source`＝關掉圖樣的覆寫（0.7.19 給了圖樣的來源，與 `warnings` 說明相反），圖樣 id 的來源另放 `patternSource`；`verify_0.7.19.md` 實測欄照抄 10:44 實機 log。
- 版本 0.7.20；單元測試 177→184 項（新增 `Release0720Tests` 7 項；改 3 個既有斷言的 `Source`）；`check_cut_patterns.py --selftest` 24→34 項；R24 建置 0 錯誤；`run_cut_patterns.ps1` 只收 0.7.20、預設輸出 `cp0720`；未部署、未呼叫外掛、未操作 Revit。

## 0.7.19（2026-12-09，10:44 已在 Snowdon 8974 實機驗證，見 verify_0.7.19.md：平面不變 P0 99.76%／L3 93.64%；A301 35.84%、A201 59.93%、詳圖 1460399 51.84%／2354138 99.49%，缺口原因在 0.7.20 查明）

要求平面、剖面、立面、詳圖的切面填充都與 Revit 圖紙一致；0.7.18 只在平面（P0、L3）實機驗過。規格 `docs/schema.md` §38，步驟 `docs/verify_0.7.19.md`。

- **`export_cut_patterns` 支援剖面類視圖（Section／Elevation／Detail）**：被剖切元件仍以該視圖 `export_view_2d` 的 `cls＝cut` 為準；座標用視圖 uv（`view.frame` 的 right／up，與 `export_view_2d` 同座標系）。新增 `view.kind`（`plan｜section｜elevation｜detail｜other`）、`view.modelOriginViewUvFt` 與每個 Model 圖樣的 `alignment.modelOriginViewUvFt`＝專案原點 (0,0,0) 投影到視圖 uv 的落點（Drafting 圖樣跟視圖，不需位移；**Model 圖樣相位基準為推定、未驗證**）。立面通常 `cutElements＝0`，`warnings` 說明這是正常結果。純函式 `CutPatternMath.ViewKind／ModelOriginUv`。
- **`check_cut_patterns.py` 支援剖面座標**：用 `export_view_2d` 的 `view.origin／right／up` 算專案原點落點，預設加到 Model 圖樣位移（`--no-model-origin` 關閉；Drafting 不加；平面落點＝0，結果不變）。**修 `recon_dashes` 漏算圖樣原點位移的 k 範圍**（位移很大時重建召回為 0）。整個視圖沒有可比對元件（立面）回「不適用」、結束碼 0。
- **0.7.18 審查小修**：①`CutPatternMath.ResolveSlot` 改成依優先序取**第一個明示來源**（元件＞過濾器＞類別＞材料；明示＝指定圖樣或設為不可見）決定圖樣與可見性；`hidden＝true` 只在該明示來源自己設為不可見時才標，高優先序明示指定圖樣時低優先序的「不可見」不生效（0.7.18 是任何來源不可見就標 hidden）；顏色邏輯不變。②`check` 閘門圖樣改用 `--gate-pattern`（`--gate-patterns` 為別名，預設 Concrete）；閘門圖樣在視圖不存在時**明確報錯、結束碼 2**，不再默默退回整體命中率；`all`＝整體。`run_cut_patterns.ps1` 新增 `-GatePattern`（`-GatePatterns` 別名）、預設輸出 `cp0719`、輸出列加 `kind`、版本檢查只收 0.7.19；其他 `run_*.ps1` 版本檢查加 0.7.19。
- **離線結果**：用 `C:/Temp/drawing2d/cp0718/` 重跑 `check`：P0 Concrete 5420／5433（99.76%）、L3 722／771（93.64%）、Concrete 709／722（98.20%），與 0.7.18 實機逐位相同（不退步）。既有剖面 677684／立面 855058 只有 `export_view_2d` 輸出，用 `--from-export` 只能看材料圖樣（不含 Coarse、不是外掛輸出）：剖面整體 42.85%、立面 80.53%——**不能當作驗證**，要部署後跑 `export_cut_patterns`。
- **文件**：`verify_0.7.18.md` 實測欄照抄 10:20 實機 log（見下 0.7.18）；新增 `verify_0.7.19.md`（A301 677684、A201 855058、一張詳圖，`-Port 8974`；詳圖視圖離線找不到既有輸出，由主線實機時挑）。
- 版本 0.7.19；單元測試 167→177 項（新增 `Release0719Tests` 10 項）；`check_cut_patterns.py --selftest` 16→24 項；R24 建置 0 錯誤；未部署、未呼叫外掛、未操作 Revit。

## 0.7.18（2026-12-09，10:20 已在 Snowdon 8974 實機驗證，見 verify_0.7.18.md：P0 Coarse、resolvedByCoarseFill 41／41、Concrete 5420／5433＝99.76%；L3 Coarse、216／283、整體 722／771＝93.64%、Concrete 709／722＝98.20%；覆寫與樣板鎖未驗證；覆寫優先序小修在 0.7.19）

0.7.17 實機（09:58，8974：P0 99.52%、L3 Concrete 97.79%）與審查的小修。規格 `docs/schema.md` §37，步驟 `docs/verify_0.7.18.md`。

- **覆寫只改色／不可見（`CutPatternExporter.SlotOf`）**：0.7.17 只在覆寫有 `patternId` 時記錄，漏掉「切面圖樣設成不可見（`Is*PatternVisible＝false`）」與「只改顏色」。現在這兩種也記錄（`patternId＝null`），`resolved` 三個欄位（圖樣、顏色、可見性）各取優先序最高、有說話的來源：不可見→`resolved.hidden＝true`；只改色→沿用材料圖樣、顏色用覆寫（新欄位 `colorSource`）。純函式 `CutPatternMath.ResolveSlot` 改寫（`CutSlot.Hidden／ColorSource／HasInfo`）。0.7.17 兩視圖 `withOverride＝0` 因此不能證明沒有這兩類覆寫。
- **過濾器**：先查 `GetIsFilterEnabled`（停用的不算，與 `export_styles` 一致），再看 `GetFilterVisibility`；新增 `view.filters[]`（`id／name／enabled／visibility／overridesCounted`）與 `stats.viewFilters／disabledFiltersIgnored／hiddenFiltersIgnored`。
- **詳細程度與 Coarse Scale Fill**：輸出 `view.detailLevel`、`cutElements[].detailLevel／detailLevelSource`（元件覆寫＞過濾器＞類別＞視圖，推定）；有效詳細程度為 Coarse 且型別有 `Coarse Scale Fill Pattern／Color` 參數時，`resolved.fg` 改用該型別粗略填充（`resolvedFrom＝typeCoarseScaleFill`，無背景），不看材料圖樣；新增 `parts[].coarseScaleFill`、`stats.viewIsCoarse／resolvedByCoarseFill`。**推定；2026-12-09 10:20 實機：P0、L3 本身都是 Coarse，命中率上升（P0 99.52%→99.76%、L3 87.20%→93.64%），推定成立**。
- **`check_cut_patterns.py`**：多層元件的每條短線對所有層的前景圖樣試配、任一命中算命中（歸到命中的圖樣）；報告新增「各圖樣命中率」；結束碼看 `--gate-patterns`（預設 `Concrete`，≥ `--min-hit`），其他圖樣只觀察，`all`＝整體。`hidden` 的層不當候選。`--selftest` 7→16 項。**離線用 `C:/Temp/drawing2d/cp0717/` 實機輸出重跑：P0 Concrete 5420／5438（99.67%）通過；L3 Concrete 709／725（97.79%）通過、Sand 41／65（63.08%）、Wood - Finish 13／49（26.53%）、Crosshatch 0／36；L3 整體仍 763／875（87.20%）——多層試配沒有讓 Rainscreen、Solar Wall 多命中任何一條。**
- **`run_*.ps1`（11 支）`-Port` 不再預設 8973**：沒給就警告並以結束碼 2 離開（`-DryRun` 只警告）；版本檢查接受 0.7.18；`run_cut_patterns.ps1` 預設輸出 `cp0718`、新增 `-GatePatterns`，只收 0.7.18。
- **文件**：`verify_0.7.17.md` 實測欄照抄主線 log（P0 5420／5446＝99.52% 通過；L3 763／875＝87.20%，Concrete 97.8%／Sand 83.1%／Wood Finish 26.5%／Crosshatch 13.9% 為 `--estimate` 的「方向配得上」比例，`--check` 逐線命中率見上）；E 項改按圖樣分組判斷（Concrete 門檻 95%，其他觀察）；刪「L3 的 Solar Wall、Core 12" 同樣」的推論，改「未解釋（Solar Wall 短線只 6.5 ft，不是 L3 Walls 缺口主因）」。G 項未能判定：兩視圖 `view.frame.origin` xy 都是 (0,0)。
- 版本 0.7.18；單元測試 167 項（新增 `Release0718Tests` 9 項）；R24 建置 0 錯誤。

## 0.7.17（2026-12-09，09:58 已在 Snowdon 8974 實機驗證，見 verify_0.7.17.md；覆寫只改色／不可見、過濾器停用、Coarse 在 0.7.18 修）

網頁第二十、二十一輪審查：停車層 P0 的 Walls 少 17.1%，未命中線 96.8% 是 < 1 ft 的兩點 projection 線（Foundation 24" 86%、Core Concrete 約 10%）。L3 Walls 缺口（Solar Wall、Core 12"）**未解釋**（Solar Wall 短線只 6.5 ft，不是 L3 Walls 缺口主因；0.7.17 曾推論「同樣」，實機不支持）。P0 離線證據顯示這批短線就是**材料切面填充圖樣（Concrete，FillPatternElement 21874）的虛線段**，網頁沒有圖樣定義所以畫不出來。規格 `docs/schema.md` §36，步驟 `docs/verify_0.7.17.md`。

- **新指令 `export_cut_patterns`（唯讀）**：對指定視圖列出被剖切元件（`export_view_2d` 中有 `cls＝cut` 線的元件）逐層的材料與材料切面前景／背景圖樣、元件／過濾器／類別覆寫（含 `visible` 旗標）、解析後的圖樣來源（元件覆寫＞過濾器＞類別＞材料，推定）、堆疊牆成員；被引用的 FillPattern 線族定義（angle、origin、shift、offset、segments，`target＝Drafting|Model`）另附**已換成模型英呎**的 `spacingModelFt／shiftModelFt／segmentsModelFt` 與 `alignment`（Drafting 跟視圖、Model 跟模型座標）。查不到的值寫 `null`（Drafting 圖樣原點在視圖 uv 的位置、Move Pattern 位移）。可選 `elementIds`、`maxElements`、`outPath`。
- **離線推估（P0／L3 `export_plan.json`，1:96）**：Concrete 13 組 FillGrid 的角度全部對得上短線方向（P0 5420／5438＝99.7%）；實測垂直間距／預期（|offset|×96）＝1.000～1.004（例 50° 組 1.8896／1.8874 ft）；dash 長與 segments 第一段×96 逐組相同；相位集中度 R＝1.000、偏差 ≤ 0.002 ft（Drafting 圖樣原點＝視圖 uv 原點，所有元件共用）。重建後逐線核對：P0 5420／5446（99.52%）、L3 763／875（87.20%；Concrete 709／725＝97.79%，其餘圖樣的短線多半不是圖樣線）。
- **新工具**：`tools/check_cut_patterns.py`（`--estimate` 離線推估間距／相位／dash 長、`--check <cut.json> <2d.json>` 以圖樣定義＋切面多邊形重建並逐線比對、`--check - <2d.json> --from-export` 離線預演、`--selftest` 7 項）；`tools/run_cut_patterns.ps1`（`-Views "1350555;1350675" -Port 8974`，每視圖：export_view_2d → export_cut_patterns → check → estimate；`-DryRun`）。
- **0.7.16 審查小修**（`ViewExporter.ExportWithViewRangeOverride`）：`t.Commit()` 檢查 `TransactionStatus.Committed`、提交後讀回 View Range 與要求值核對通過才設 `Applied`；第一次 `ApplyViewRangeOffsets` 丟例外也走「脫離視圖樣板重套」。這兩處是 Revit API 層，單元測試蓋不到、L2 實機沒走到，**未實機驗證**。
- **0.7.16 實機結果寫入** `verify_0.7.16.md`（08:40 L2：dm4 元件 +566／線 +495、dm8 +874／+1297，A～F 全 OK，RollBack 後等於 baseline）；並記下回應的 `viewRangeOverride` 是 PascalCase＋陣列（與 schema §35.1 不同，未改）。
- 版本 0.7.17；`run_*.ps1` 版本檢查接受 0.7.17；單元測試 158 項（新增 `Release0717Tests` 7 項）；R24 建置 0 錯誤；`check_cut_patterns.py --selftest`、`run_cut_patterns.ps1 -DryRun` 通過。

## 0.7.16（2026-12-09，未部署、未實機驗證）

網頁端要驗證「4 呎帶從 Bottom 量起」需要 Bottom ≠ View Depth 的平面（Snowdon 候選平面 Bottom 全都＝View Depth，07:59），外加 0.7.15 實機（07:36 P0）與審查的小項。規格 `docs/schema.md` §35，步驟 `docs/verify_0.7.16.md`（只有 `viewRangeOverride` 要實機）。

- **`export_view_2d` 新增 `viewRangeOverride`**（平面類視圖）：`{topOffsetFt, cutOffsetFt, bottomOffsetFt, depthOffsetFt}`（英呎、相對視圖 GenLevel，省略＝不改）。在 `TransactionGroup` 內**直接暫改來源視圖的 `PlanViewRange`**（不複製視圖）、在改過的範圍下匯出、`finally` **一定 RollBack**（例外路徑也是），不存檔；RollBack 後**重新讀回** View Range（與視圖樣板 id）與原值核對。輸出：`view.viewRange`＝匯出當下（已套要求值）、新增 `view.viewRangeOriginal`（改之前）、`view.viewRangeOverride{requestedOffsetFt, applied, viewRangeRestored, templateDetached, notes}`；`rolledBack` 含「已還原」，不成立則 `Success＝false`。不合法組合（depth 高於 bottom、bottom 高於 cut、cut 高於 top…，相等可以）**直接報錯、不動文件**；不認得的鍵、非數字、超過 ±1000 ft、一個鍵都沒有、非平面視圖都報錯。視圖樣板鎖住時暫時脫離樣板重套（同 `viewRange` 覆寫）。與 `viewRange`／`section`／`probePlanRegions` 不可併用。純函式 `Core/ViewRangeOverrideMath`。**未實機驗證**：`SetViewRange` 直接改視圖的行為、RollBack 後是否真的還原（獨立證據＝`check_view_range.py` E 項）。
- **`check_detail_lines.py` B 項弧線修正**（07:36 P0）：25 條詳圖線的條數、線寬全對，但 18 條 `<Hidden Lines>` 弧只有 71／231（30.7%）頂點落在匯出線 0.02 ft 內。根因（離線重現）：外掛的弧頂點依弧取樣（在真弧上），2D 匯出把弧切成很少的弦（4～7 點）、弦距弧遠大於 0.02 ft，「點到折線距離」對弧不適用。改成「點到通過 2D 折線各頂點的圓弧」的距離（圓心／半徑取自 `arc.center`／`arc.radiusM`），並加 B2：2D 折線頂點也要在圓上。**離線結果：P0 231／231（弧 217／217、B2 0 個離圓），L1 4／4、L2 16／16、L3 8／8 不退步。** 外掛輸出沒有改。
- **新工具**：`tools/run_view_range.ps1`（base → `-DepthOffsetFts "-4;-8"` 各一次 → 不合法組合 → base_after → 自動跑檢查；`-DryRun`）、`tools/check_view_range.py`（A 輸出＝要求值、B 沒要求的平面不變、C `viewRangeOriginal`＝baseline、D 回應 `rolledBack`／`viewRangeRestored`、E 改完再匯出＝baseline、F 不合法被拒；`--selftest` 8 個案例）。所有 `run_*.ps1` 版本檢查接受 0.7.16。
- **0.7.15 審查小修（文件）**：`verify_0.7.14.md` E 項補實測（1350641、2408688 前後相同，容差 0.02）、補「先過濾再分群的順序在 API 層，單元測試只蓋純函式」；`verify_0.7.15.md` 「−11.9」改「−13.9」、B 項註明驗收別用字面 grep；`Commands.cs` `0.02||` 補空白。
- 版本 0.7.16；單元測試 151 項（新增 `Release0716Tests` 19 項）；R24 建置 0 錯誤；`check_view_range.py`／`check_detail_lines.py` `--selftest` 通過。

## 0.7.15（2026-12-09，未部署、未實機驗證）

0.7.14 實機（Snowdon 8974，07:21–07:23）結果與審查（`review_0714`，可接受、無必修）的收尾。規格 `docs/schema.md` §34，步驟 `docs/verify_0.7.15.md`（只列 2、4 兩項要實機）。

- **0.7.14 已實機驗證**（`verify_0.7.14.md` 實測欄為原始輸出）：①`footprintCategories`：預設 0 個實例；`OST_Furniture,OST_SpecialityEquipment`＝19 個實例，`check_footprint_categories.py` 全部通過（Furniture 實例 8→18、recall 100／extra 0；Specialty Equipment 17→21、recall 85.6→86.1、extra 1.0→3.5；其餘類別不變；ALL recall 55.8→58.7、extra 3.1→3.2）；全類別／舊布林值＝386 個實例、ALL recall 10.8／extra 24.7。②標籤共識過濾：L2 Wall Tag 1225328（26 實例）`variants` 11→**1**、L1 Wall Tag（38）＝1、Planting Boxed 2288901（4）＝1；符號線 4 條、貼回 L2 276／276、L1 356／356；`check_tag_symbols.py` E 項 OK。③探針 `hideBlockers`：文件未改（34509→34509、rolledBack）、還原核對 0、1350641／2408688 前後相同、**1607271 量到了**（cut [16.0521,16.0833]、bottom [15.8333,15.8646]、`confidence＝high`，隱藏 14 個）、對照組 `controlMatch＝true`；要求隱藏 47、實隱藏 36、無法隱藏 11；`check_probe_hide.py` 全部通過。④§1 F（Casework）與 §4（旋轉／flip／垂直標籤）**未實測**。
- **參數引號 bug（07:21 實機）**：`pwsh -File run_family_symbols.ps1 -FootprintCategories Furniture,"Specialty Equipment"` 被命令列拆成 `Furniture,Specialty` 與 `Equipment"`，後者落進位置參數 `-FsSymbols`（compare_symbols 報 OSError），且外掛當時把 `Specialty` 當類別名接受、靜默沒有類別符合。修正三層：①所有 `run_*.ps1` 改 `PositionalBinding=$false`（多出的字串直接報錯）；②`run_family_symbols.ps1` 的 `-Categories`／`-FootprintCategories`／`-SolidFootprintCategories` 以 `;`（或 `,`）分隔，項目含引號字元就報錯，`-FsSymbols` 檔案不存在就報錯，文件改用 `"Furniture;Specialty Equipment"` 或 `OST_Furniture,OST_SpecialityEquipment`；③外掛 `footprintCategories` 的未知類別名直接報錯（`FootprintCategoryMath.Unknown`，列出不認得的名稱）。其他 run 腳本沒有陣列參數。離線以 `-DryRun` 驗過：`;` 與 OST 寫法產出正確 body、拆壞的呼叫報錯。
- **探針 1350650 仍量不到**：隱藏 33 個元件後 12 點×64 個高度切片（6.08～22.08 ft）全部不顯示（lines＝0、fills＝0、無 error、failures 全空）。資料只能推論「放置與量測沒出錯，掃描範圍內任何高度都看不到探針」，最可能是該區域的 View Range 落在預設掃描範圍外（其他區域 cut 7.58／15.08／16.07，1607271 的範圍只有 0.25 ft 厚），但**未證實**。新增 `reason.unmeasured`＋`scanFtMeasured`（區域據點有放探針卻全 none 時寫入，`note` 一併說明）；新選項 **`widenScanFt`**（預設 0＝關閉、行為不變）：粗掃後全 none 的區域據點上下各補 N 英呎再量一輪；`run_probe.ps1` 新增 `-WidenScanFt`、`-ZMinFt`、`-ZMaxFt`、`-RegionIds`；`check_probe_hide.py` D 項對「全 none」據點印出量過範圍與重量指令。實機判定見 `verify_0.7.15.md` 步驟 4。
- **`reason.topBlockers`／`topBlockers_deprecated` 移除**（0.7.14 預告）；只剩 `firstHitOwners`。
- **0.7.14 審查小修（文件）**：①先過濾再分群的順序在 Revit API 層（`TagSymbolExporter`），單元測試只蓋純函式 `ConsensusFilter`，只有部署後 `check_tag_symbols.py` E 項抓得到（`verify_0.7.14.md`、schema §33.2 註明；實機 E 項 OK）；②schema §33.2：共識會濾掉出現比例 < `consensusFrac`（0.6）的可見性差異線，該類型 `variants` 一併消失（不同可見性被併成同一個符號）；③schema §33.1 補優先序：`footprintForNoCurves:true`＋`footprintCategories:[]`＝關閉；④`verify_0.7.14.md` §3 A 項「note 寫第一個命中最多」只在主因是被元件占住時出現，D 項補「量到的值合理性」量化門檻（區間寬 ≤ 0.04 ft、`confidence＝high`、cut＞bottom、不貼掃描邊緣）。
- 版本 0.7.15；`run_*` 腳本接受 0.7.15；單元測試 132 項全過（新增 `Release0715Tests` 3 項）；R24 建置 0 錯誤。

## 0.7.14（2026-12-09，07:23 已在 Snowdon 8974 實機驗證，見 verify_0.7.14.md；§4 旋轉／flip／垂直標籤未實測）

外掛 0.7.13 審查（`review_0713`）：程式可接受、無必修；本版處理次要項。規格 `docs/schema.md` §33，步驟 `docs/verify_0.7.14.md`。

- **`footprintCategories`（`export_family_symbols`）**：`footprintForNoCurves` 改成可指定類別，例 `["Furniture","Specialty Equipment"]`（BuiltInCategory 名或顯示名，不分大小寫，可省 `OST_`；`Speciality`＝`Specialty`；不做部分比對）；`"all"`＝全類別；舊布林值 `footprintForNoCurves:true`（沒給 `footprintCategories`）＝全類別、`false` 一律關閉；**預設仍關閉**。依據審查實測：整包開啟時 ALL recall 55.8→10.8、extra 3.1→24.7（豎框 27.2、結構柱 34.2、柱 20.3、Site 85.5）；Furniture 實例 8→18（recall 100／extra 0）、Specialty Equipment 17→21（recall 85.6→86.1、extra 1.0→3.5，增益有限）、Casework 24→28（recall 69.3→73.9、extra 13.2→12.1，也變好但不在建議兩類內，待實測）。輸出 `stats.coverage.footprintCategories／footprintCategoriesAll`、`options.footprintCategories`。
- **`export_tag_symbols` 共識過濾順序**：0.7.13 先分群、再只對第 0 群取共識線，全有引線的類型（Wall Tag 26 實例）因引線不同碎成 11 群（離線資料重現）。改為先對每個實例過濾到共識線（`TagSymbolMath.ConsensusFilter`，參考實例從前 30 個挑共識線最多者）再分群；新輸出 `consensusReferenceTagId`、`linesBeforeConsensus[]`。`check_tag_symbols.py` 增 E 項（對 0.7.13 離線資料 FAIL＝11 群>6，用來驗證 0.7.14 實機輸出）。
- **`probe_plan_regions`**：①`reason.topBlockers` 改名 **`firstHitOwners`**（語意＝依序比對時第一個命中的元件歸屬，不是「擋住最多格點的元件」）；舊欄位保留一版並標 `topBlockers_deprecated`，0.7.15 移除。②新選項 **`hideBlockers`**（預設 false）：空地不足的據點放寬占用判斷選點，在 TransactionGroup 內一個 Transaction 用 `View.HideElements` 暫時隱藏與探針重疊的全部元件（`ProbeMath.BoxesHit`）再量，結束 RollBack；輸出 `hideBlockers{sitesRelaxed, hiddenElements, cannotBeHidden, restoredAfterRollback（RollBack 後逐一核對 IsHidden）…}`、被放寬據點的 `reason.hideBlockers／reasonBeforeHide`。**實測（07:23）**：隱藏後 1607271 量到值（high）、`hideFailed＝0`；1350650 仍量不到（見 0.7.15）。
- **文件**：schema §33.4 `lineStyle.pen`（物件樣式的名目筆號，與視圖覆寫無關）與 `drawn[].pen`（2D 匯出推定的實際筆號；線寬以 `w／wmm` 為準）的差別；§33.5 標籤非 0 旋轉／flip（恆 null）／垂直方向目前的處理，三者皆**未實測**，實機步驟在 `verify_0.7.14.md` 步驟 4。§32 三處補指向 §33。
- 版本 0.7.14；`run_probe.ps1 -HideBlockers`、`run_family_symbols.ps1 -FootprintCategories`、新增 `tools/check_footprint_categories.py`、`tools/check_probe_hide.py`（皆含 `--selftest`）；其餘 run 腳本接受 0.7.14；單元測試 129 項全過（新增 `Release0714Tests` 17 項）；R24 建置 0 錯誤。

## 0.7.13（2026-12-09，06:29 已在 Snowdon 8974 實機驗證，見 verify_0.7.13.md）

網頁端 cmp_annot 第 11 節（A102 L2 驗證）找到的外掛缺口：窗／門標籤形狀（Window Tags 召回 68.2%、多畫 36.1%）、視圖專屬詳圖線（L2 8 條）、族群符號涵蓋率（267／1,235）、探針與 `run_probe.ps1`。

- **新增 `export_tag_symbols`（唯讀）**：視圖內標籤（`IndependentTag`／`RoomTag`／`AreaTag`／`SpaceTag`）所用標籤族群類型的符號線與填充，輸出頂層 `symbols[typeId].lines`＝網頁 `TagSymbolPack`（標籤本地座標、公尺、原點＝tagHead、轉回 0 度），另附每個標籤實例到符號的變換（`originXy／originUv／rotationDeg／scale`＝視圖比例）。**取法**：`get_Geometry` 對註記元件取不到曲線（§31.7 已實測 Viewer），改跑一次 2D 匯出（同 `export_view_markers`）依標籤 id 取 Revit 實際畫的線（可見性 Yes/No 參數、類型參數已由 Revit 套用），換算本地座標；引線處理＝同型有無引線實例就只用它們，全有引線取共識線（`consensusFrac` 0.6）；同型畫出不同符號時分群（`variants`），附代表實例的 Yes/No 參數。純函式 `Core/TagSymbolMath`（單元測試 7 項，共 112 項）。離線（`check_tag_symbols.py --selftest`，以匯出圖面＋`export_tags` 合成）：L2 69 標籤 4 類、符號線 276／276 貼回吻合，Window Tag＝4 條斜線（菱形）、Door Tag＝長圓角、Room Tag／Wall Tag＝矩形，引線 63 條被排除；L1 89 標籤 4 類 356／356。`TagExporter.CollectTags` 抽出共用。
- **新增 `export_detail_lines`（唯讀）**：視圖專屬 `DetailCurve`（線／弧／橢圓／曲線，類別 Lines；座標同 `export_grids`＝`xy` 世界、`uv` 視圖，公尺）＋線樣式（類別／子類別、筆號、顏色、線型）＋元件覆寫＋2D 匯出實際畫的線（`drawn[]`，含 `w／wmm`），選用詳圖組件（`OST_DetailComponents`）與 Filled Region 邊界。`stats.export2dLinesCategory` 與 2D 匯出 Lines 類別對帳（離線：L2 8 條、L1 2 條）。`check_detail_lines.py`（`--selftest` 通過）。
- **`export_family_symbols` 涵蓋率**：離線查明「267／1,235」的分母是主模型＋6 個連結的 `FamilyInstance`（不是視圖內元件），被濾掉的是 `noCurves` 510（只有實體的族群，家具／燈具／設備／柱／嵌板／豎框）與 `nonVertical` 458（基底非直立，貼不上），收集階段另有 `subComponent` 76、`viewSpecific` 17；牆／樓板／樓梯／欄杆不是 `FamilyInstance`。新增 `stats.coverage`（真分母 `familyInstancesTotal`、各原因×類別計數、主模型視圖內非 FamilyInstance 類別分布、`used/usedHost/usedLinked`）與選項 `footprintForNoCurves`（預設 false，行為不變）：沒有曲線的實體族群實例改取實體平面輪廓。`run_family_symbols.ps1 -FootprintForNoCurves`，並改 UTF-8 讀回應（`coverage.note` 是中文）。
- **探針 `probe_plan_regions`**：找不到空地時回 `regions.<id>.reason`（格點數、各條件濾掉的點數、擋住最多格點的前 5 個元件 `topBlockers`、`mainCause`），`note` 帶主因。離線推論 1350650／1607271 不是區域太小、也不在裁剪框外，疑為被既有元件外框占住（待實測證實）；找點規則未放寬。
- **`run_probe.ps1`**：改 `curl -o` 檔＋UTF-8 讀回（中文回應不再 `ConvertFrom-Json` 失敗），印每區 `note`／`reason`。
- 版本 0.7.13；`run_markers.ps1` 接受 0.7.12／0.7.13，其他 run 腳本接受 0.7.13，新增 `run_tag_symbols.ps1`、`run_detail_lines.ps1`；單元測試 112 項全過；R24 建置 0 錯誤。規格 `docs/schema.md` §32，步驟 `docs/verify_0.7.13.md`。

## 0.7.12（2026-12-09，未部署、未實機驗證）

0.7.11 主線實測（`verify_0.7.11.md` 最後一節，Snowdon A101 L1）：A 通過（41／41）；B 無法判定（`get_Geometry` 對 41 個標記元件一條曲線都沒回）；D 未通過 27／41。

- **標記線與文字改取自 2D 匯出管線（B 項）**：`export_view_markers` 內部跑一次 `ViewExporter.ExportData`（`CustomExporter`＋`IExportContext2D`，同 `export_view_2d`），依元件 id 把線與文字歸到各記錄的 `lines[]`（`uv`、`w／wmm／pen／c／linePattern／cls／src`）與 `texts[]`；立面標記各方向的 `slots[].viewer` 同樣有。移除 `geometry`／`get_Geometry` 路徑，輸出 `version`＝3，`stats` 改 `lineCount／textCount／recordsWithLines／recordsWithoutLines／export2dElements／export2dLines`。代價：整張視圖匯出一次（CustomExporter 不能只針對部分元件），耗時實測約 7.9 秒（A101 L1；同次 export_view_2d 約 1.8 秒，審查更正）。離線資料這 41 個元件共 675 條線、86 段文字。
- **編號文字歸屬（D 項）**：離線查出 D 失敗的 14 筆全是立面標記各方向的 Viewer；圖面文字不一定畫在 Viewer 上——立面標記的 `sheetNumber`（A201、A404…）一律畫在標記圓（`OST_Elev`），外部立面（單方向）的 `detailNumber` 也在標記圓、其 Viewer 文字為空，室內立面（四方向）各方向的 `detailNumber` 才在各自的 Viewer。立面標記記錄新增 `labelTexts[]`（標記圓＋各方向 Viewer 文字合併，附 `ownerId`）。`check_markers.py` D 改依實際歸屬比對（文字聯集＝本元件＋所屬標記圓＋各方向 Viewer），另核對外掛 `texts[]` 與匯出同元件文字一致；離線以 0.7.11 實測檔重算 D＝41／41。詳見 schema §31.7。
- **check_markers.py**：B 改為「匯出圖面有線的元件都帶 `lines[]` 且頂點命中率 ≥95%（`--min-ratio`）」；`--selftest` 合成 `lines[]／texts[]`（A、B 2096／2096、D 全過，只證明腳本邏輯）。
- **0.7.10 審查文件小修**：schema §28.2／§28.4（Room Tag 收集敘述；`OfClass(SpatialElementTag)` 失敗現在也記 `warnings`，`TagExporter` notes 同步）、§29.3／§29.4（單段 `numberOfSegments`＝0 實測 6／6、`hasLeader` 15／15 全 true 不可靠、`globalPoint` 63／63 null 死欄位、Grid 參照 17 筆無點、`SpotDimension` 未驗）、§30.2（`points` 是尺寸線本體，圖面線兩端各再長 0.375 ft，15／15 離線實證）、§30.3（`ValueString` 用專案預設 1/32"、類型覆寫 1/16"，已驗證）；0.7.10 CHANGELOG 同步。`check_annot.py`：curve 沒有 points 時用 `origin／direction／各段` 備援（標「備援」）；`valueStringDisplay` 缺或 null 退回 `valueString` 時逐筆印出（離線以去掉 points 與 valueStringDisplay 的 dims.json 驗過備援與退回清單）。
- 版本 0.7.12；`run_markers.ps1` 只認 0.7.12，其他 run 腳本接受 0.7.12；單元測試 105 項（無變動，新增程式依賴 Revit 執行環境）；R24 建置 0 錯誤。規格 `docs/schema.md` §31.7，步驟 `docs/verify_0.7.12.md`。

## 0.7.11（2026-12-09，未部署、未實機驗證）

網頁端 cmp_annot 第 9 節（Views 類別：剖面線、立面標記、詳圖框）的外掛待辦。A101 L1 的 Views 類別約 2750 ft 線，34% 剖面線本體、66% 標頭符號；網頁只能由視圖定義推 1 條剖面線，長度與斷開是猜的，立面標記圓心不是視圖 origin 的函數。

- **新增 `export_view_markers`（唯讀、不開交易）**：一張平面視圖內的視圖標記元件——`OST_Viewers`（剖面／詳圖／立面箭頭／callout 的 Viewer）與 `ElevationMarker`（立面標記圓，四個方向各自的視圖與箭頭 Viewer）。每筆：id／uniqueId／類別／類型、對應視圖（id／uid／名稱／ViewType／比例／origin／right／viewDir，callout 另有 `GetCalloutParentId` 父視圖）、編號文字（`VIEWER_DETAIL_NUMBER`／`VIEWER_SHEET_NUMBER`，退回 `VIEWPORT_*`）、元件參數與類型參數（Section Tag、Broken Section Display Style、Tail、Callout Tag…）、在本視圖的實際幾何（`Element.get_Geometry(Options{View})`，遞迴展開，每條曲線附 GraphicsStyle 類別／子類別、筆號、顏色、線型；Arc 附圓心與半徑）、`bbox`。座標每點／每線 `{xy 世界公尺, uv 視圖公尺}`，同 `export_grids`。Viewer→視圖沒有直接 API，用各視圖的 `GetDependentElements(OST_Viewers)` 反查，後備 viewer id＋1（標 inferred）。
- **後備幾何 `derived`（不是 Revit 實際畫的線）**：剖面／詳圖＝`CropBox` 範圍在原點線上的兩端點；callout＝`CropBox` 四角與裁剪形狀；立面＝`ViewDirection` 取反＝看的方向（`lookDirXY`／`lookAngleDeg`）。純函式 `Core/ViewMarkerMath`（單元測試 6 項）。
- **最大風險（未驗證）**：Viewer／ElevationMarker 的 `get_Geometry(View)` 是否真的回傳剖面線、標頭圓、箭頭、callout 框，API 文件沒有保證；取不到時 `geometry.count＝0`，看 `derived`＋`bbox`。RevitAPI 2024.3.60 XML 文件查不到網頁端期待的 `IsViewerVisible`；箭頭是否顯示以 Viewer 是否在本視圖可見清單近似。清單見 schema §31.5。
- **工具**：`tools/run_markers.ps1`（`-Port 8974`）、`tools/check_markers.py`（A 數量／B 幾何頂點到匯出同元件線 ≤0.5 ft／C derived／D 編號文字；`--selftest` 用 `export_plan.json` 合成輸入，離線 41 個元件 2096 個頂點 A、B、D 全過，只驗腳本邏輯）。`run_annot／run_grids` 版本檢查接受 0.7.10 與 0.7.11，`run_probe／run_styles／run_section_override` 接受 0.7.11。
- 版本 0.7.11；單元測試 105 項（99＋新增 6）全過；R24 建置 0 錯誤。規格 `docs/schema.md` §31，步驟 `docs/verify_0.7.11.md`。

## 0.7.10（2026-12-09，未部署、未實機驗證）

0.7.9 主線實測（`verify_0.7.9.md` 最後一節，Snowdon A101 L1）：A 未通過（標籤 75 對 89）、C 未通過（curve 0／15、valueString 14／15）。根因用 `annot079` 三份檔離線查出（schema §30）。

- **標籤漏 14 個＝全是 Room Tag**：`tags.json` 的 `warnings` 已有 `RoomTag／AreaTag／SpaceTag` 的 `ArgumentException`（`OfClass(具體類別)` 不被 Revit 接受，建議改 `SpatialElementTag`）。`TagExporter` 改：`OfClass(IndependentTag)`＋`OfClass(SpatialElementTag)`＋`OfCategory(OST_RoomTags／OST_AreaTags／OST_MEPSpaceTags)` 補收，依 id 去重，只留 `IndependentTag`／`SpatialElementTag`。
- **尺寸 curve 沒有 points＝輸出缺欄位（不是核對腳本錯）**：線性尺寸的 `Dimension.Curve` 是無限長直線（`IsBound＝false`），0.7.9 只在已綁定時輸出端點。`curve` 新增 `isBound／pointsKind／origin／direction`；未綁定直線以各段 `Origin` 沿線方向的位置 ± 該段長度／2 的最小最大值補 `points`（`pointsKind＝spanExtent`，純函式 `AnnotationExportMath.SpanExtent`）；`stats` 新增 `curveSpanExtent／curveNoPoints`。離線模擬同公式：15 條尺寸兩端點到匯出線距離全 0.000 ft。
- **尺寸顯示字串**：2249020 的 `Dimension.ValueString`＝`44' - 4 13/32"`，圖面＝`44' - 4 3/8"`（值 4.3921"：1/16" 取 3/8、1/32" 取 13/32；其餘 14 筆都是 1/16" 倍數且一致；**原因已於 0.7.12 查明**：`Dimension.ValueString` 用專案預設精度 1/32"，類型 `Linear - 3/32" Trebuchet MS` 覆寫為 1/16"（`dims.json` 的 `unitsFormat`），圖面走覆寫，見 schema §30.3）。新增 `valueStringDisplay`（尺寸與各段）：`DimensionType.GetUnitsFormatOptions`（`UseDefault` 用專案單位）＋`GetSpecTypeId`＋`UnitFormatUtils.Format`；`valueString` 保留；類型新增 `unitsFormat` 診斷。是否等於圖面：**0.7.10 主線實測已驗證 15／15 等於圖面**。
- **工具**：`check_annot.py` 優先比 `valueStringDisplay`、curve 缺 points 時印「無 points」；`run_annot／run_grids` 只認 0.7.10，其他 run 腳本接受 0.7.10。
- 版本 0.7.10；`AnnotationExportMath.SpanExtent` 以專案外暫存測試驗證 7 項；單元測試 99 項（既有，全過）；R24 建置 0 錯誤。步驟見 `docs/verify_0.7.10.md`。

## 0.7.9（2026-12-09，未部署、未實機驗證）

網頁端 cmp_annot 註記下一步的第 2、3 優先（`notes.md` 8.5）：尺寸、標籤；加 0.7.7＋0.7.8 審查待補（僅文件）。

- **新增 `export_tags`（唯讀、不開交易）**：視圖內全部標籤（`IndependentTag`、`RoomTag`、`AreaTag`、`SpaceTag`）：類別、標籤族群類型（`symbolId`，形狀由 `export_family_symbols` 資料包貼）、被標元件（`GetTaggedReferences`：uid、類別、類型；`RoomTag` 等取 `Room`／`Area`／`Space`）、`TagHeadPosition`、方向與旋轉、`HasLeader`、引線端點（僅 `Free`）與折點、顯示文字 `TagText`、`bbox`。座標每點 `{xy（世界公尺）, uv（視圖公尺）}`，同 `export_grids`。schema.md §28。
- **新增 `export_dimensions`（唯讀、不開交易）**：視圖內全部 `Dimension`（含 Spot）：`Curve`（尺寸線）、`Value`／`ValueString`、`Origin`／`TextPosition`／`LeaderEndPosition`、`IsLocked`、是否多段、`References`（元件 uid、類別、`ElementReferenceType`、`GetGeometryObjectFromReference` 的面法向／線方向）、各段（`Value`、`ValueString`、`TextPosition`、`Origin`、前後綴、覆寫文字、對應的參照索引）、`DimensionType` 與樣式（文字大小、字型、Tick Mark、延伸線長度／間隙／Witness Line Control、線寬、顏色；全部類型參數在 `typeParams`）。API 查不到的欄位為 `null` 並列在 schema.md §28.4、§29.4（`SpatialElementTag.SpatialElement` 編譯不到、`Attached` 引線端點、段端點、參照語意、`witnessLine*` 無內建參數列舉）。
- **工具**：`tools/run_annot.ps1`（預設 `-Port 8973`，Snowdon 驗證實例用 `-Port 8974`）、`tools/check_annot.py`（外掛輸出 vs 匯出圖面的數量／位置／文字互驗；離線用合成資料驗過邏輯）。`run_grids` 版本檢查改 0.7.9；`run_styles／run_probe／run_section_override` 接受 0.7.9。
- **審查待補（文件）**：schema §27.3 補「判別條件是基底長度≠1、視圖比例 1:1 不會被修、連結模型內註記未驗證」與「Views（剖面、立面標記）與 Elevations 約 600 條線也被 0.7.7 修正」；`verify_0.7.8.md` 的三項待補標註處理方式；「圖面線＝ViewSpecific」換視圖複測列入 `verify_0.7.9.md` 步驟 4。
- 版本 0.7.9；純函式 `Core/AnnotationExportMath`（專案外暫存測試 4 項）；單元測試 99 項（既有，全過）；R24 建置 0 錯誤。

## 0.7.8（2026-12-09，未部署、未實機驗證）

0.7.7 主線實測（`verify_0.7.7.md` 最後一節）：座標修正 A 項通過（軸號圓 21／21 在框內、圓心＝軸號文字、半徑中位數 2.000 ft）；`export_grids` B 項未通過（22 個推算圓心 vs 21 個圖面圓、全部差 8.0 ft）；`run_grids.ps1` 解析含中文的回應失敗。

- **根因一（差 8 ft）**：`viewPath` 取了 `GetCurvesInView(Model)`（兩端 `GetDatumExtentTypeInView` 全是 `Model` 時 0.7.7 取 Model 曲線），但圖面實際畫出的線＝`GetCurvesInView(ViewSpecific)`（A101 L1 的 16 條 Grid，`export_view_2d` 的 `seg` 與 `viewSpecificPath` 16／16 完全相同；Model 曲線每端少 8 ft＝2.4384 m）。軸號圓心＝ViewSpecific 端點外側 2.000 ft（1：74.796＝72.796＋2.0）。修法：`GridExporter` 的 `viewPath／viewPathUv` 一律取 ViewSpecific 曲線（`Model(fallback)` 僅在取不到時）。端點順序（起點＝`End0`、終點＝`End1`）同時驗證成立。
- **根因二（22 對 21）**：多出的是 `NE Corner`（類型 `Dimension Reference`，`Symbol＝<none>`）：`IsBubbleVisibleInView` 回 true 但沒有 Grid Head 符號，圖面沒有圓。修法：`bubbleEnd0／1`＝旗標且類型有符號，原始旗標放 `bubbleApiEnd0／1`；`stats.bubbleEnd0／1` 依此計（預期 6＋15＝21）。
- **`check_grids.py`**：0.7.8 檔直接用 `viewPathUv`；0.7.7 舊檔進「舊檔模式」（`viewSpecificPath` 平移到視圖座標、略過無符號的 Grid）。離線用 grid077 的兩個檔：A 通過、B 通過（推算 21 個、21 個 ≤ 0.5 ft 命中、圓數 21＝21）。
- **`run_grids.ps1`**：curl 輸出改寫檔（`-o`）再以 UTF-8 `ReadAllText` 後 `ConvertFrom-Json`（0.7.7 用 console 字碼頁解碼，含中文回應解析失敗）；版本檢查 0.7.8；說明補「Snowdon 驗證實例用 `-Port 8974`，8973 是另一個 Revit 實例」。
- 版本 0.7.8；`run_styles／run_probe／run_section_override` 版本檢查接受 0.7.8；`docs/schema.md` §27.5（根因、證據、網頁端算軸號圓位置的規則）、§27.6；`docs/verify_0.7.8.md`。單元測試 99 項（既有；本版沒有新增）；R24 建置 0 錯誤。

## 0.7.7（2026-12-09，未部署、未實機驗證）

網頁端 cmp_annot 的兩個外掛待辦（`notes.md` 第 6 節）加 0.7.6 審查待修。

- **新增 `export_grids`（唯讀、不開交易）**：直接從模型匯出一張視圖的軸線定義，格式＝網頁端 `GridsFile`（`drawing2d-grids`、公尺、`source.kind: plugin-export_grids`）。每個 Grid：`id／uniqueId／name`、類型名與全部類型參數（Center Segment、End Segment Pattern／Weight／Color、Symbol、Plan View Symbols End 1／2…）、視圖內範圍（`GetCurvesInView`：ViewSpecific／Model 兩種都輸出，`viewPath` 取實際顯示者，直線＝端點、弧形離散化）與視圖座標版 `viewPathUv`、模型範圍 `Grid.Curve`、兩端 `IsBubbleVisibleInView`／`HasBubbleInView`、`GetLeader` 折彎點、兩端 2D／3D 範圍狀態、多段軸線（`MultiSegmentGrid`）；Grid Head 族群：圓半徑（族群類型參數或類型名解析，標來源）與文字高度（API 沒有標籤字高，查不到為 `null` 並寫進 `notes`）。API 名稱已對照 RevitAPI 2024.3.60 XML 文件。純函式 `Core/GridHeadMath`。schema.md §27。
- **修正註記族群符號線座標（Grid Head 圓、Door／Room／Wall／Planting Tag 框、Generic Annotation）**：根因＝這類符號內的線端點在回呼當下已是最終座標，卻又被帶比例（×視圖比例）的實例變換套了一次（`DrawingExportContext.ProjectInto` → `ToVec`）；A101 L1 離線驗證：垂直軸線圓心＝真圓心 ×97、半徑 ×96，水平軸線圓心＝C＋96·R(−90°)·C，用同元件軸號文字位置當真圓心逐一吻合。修法：實例變換帶比例（基底向量長度≠1）時幾何點不再套變換（文字仍套）；輸出 `view.annotationSymbolCoordFix`＝1、`stats.annotationSymbolPoints`。純函式 `Core/AnnotationXformMath`。推論來自單一視圖、離線，**未在 Revit 實測**。schema.md §27.3。
- **0.7.6 審查待修**：`check_line_widths.py` 補筆號核對（`pen` 欄位 vs 由 `wmm` 反查，A101 L1 離線：不一致 2162、缺或 <1 共 2562）、結論措辭收斂為「匯出線寬＝Revit 給該筆號在該比例的值」；schema §7 註明 `pen` 是類別推定、以 `wmm` 為準；`StyleExporter` 的 `penNumbersUsed` 濾掉 <1；材料無 `patternId` 時不輸出 `surfaceFg／surfaceBg／cutFg／cutBg`；schema §26 與 0.7.6 條回填實測，「id＝視圖 id−1」改為「建視圖前後 OST_Viewers 差集」。
- **補記（0.7.9，0.7.7 審查）**：座標修正的實際影響範圍（A101 L1）除上述註記符號外，**Views（剖面、立面標記）與 Elevations 約 600 條線也被修正**；判別條件是實例基底長度 ≠ 1（不是視圖比例 ≠ 1，1:1 視圖不受影響）。
- 版本 0.7.7；新增 `tools/run_grids.ps1`、`tools/check_grids.py`；`run_styles／run_probe／run_section_override` 版本檢查接受 0.7.7；`docs/verify_0.7.7.md`。單元測試 99 項（既有，全過）；R24 建置 0 錯誤。

## 0.7.6（2026-12-09，已部署、實機驗證見下）

**0.7.6 實機（主線 03:16）**：`run_styles` 全成功（A101 L1 `elementOverrides` scanned 1467／total 0；categories 375、subCategories 459、linePatterns 53、fillPatterns 72、materials 40、filters 5）；`probe_line_weights` 64／64 量到（16 筆號 × 4 比例），`CustomExporter` **不能**匯出 Drafting 視圖（自動改用 plan），線寬表隨比例改變（筆號 2–16 相依；1:96 與 1:100 相同）、模型元件數前後同為 34509；`check_line_widths` 15111／15111 線命中；sec076 五案全對、`tempViewSelfSkipped`＝1、`id` 案元件數＝原視圖 5274。**措辭**：證明的是「匯出線寬＝Revit 給該筆號在該比例的線寬表值」，紙面毫米另待 PDF／UI 對照；匯出線的 `pen` 欄位是類別推定、不可信，以 `wmm` 為準（0.7.7 補筆號核對：15111 線中 `pen` 不一致 2162、缺或 <1 共 2562）。審查（全新 Claude sonnet high）0 阻擋，待修項已於 0.7.7 處理。

0.7.5 實機（主線 03:01）：sec075 五案全對、`rolledBack=true`、`vgCheck categories=779`（`templateLocked` 48）；但 `tempViewSelfSkipped` 欄位不存在、`id` 案仍多一個 `OST_Viewers` 元素（id 2492775）＝暫存剖面自身元素過濾未生效。

- **新增 `export_styles`（唯讀）**：直接匯出 Revit 的圖面屬性「規則」，網頁不必再從匯出線歸納。物件樣式（全部類別／子類別的切面與投影線寬筆號、線色、線型、材料）、線型定義（`LinePatternElement` 的 Dash／Space／Dot 段長）、填充圖樣定義（`FillPatternElement` 的 Drafting／Model、線族角度、原點、偏移、位移、段長）、材料的表面／切面填充、該視圖的類別覆寫（OverrideGraphicSettings：線寬、顏色、線型、半色調、透明度、詳細程度、填充）、視圖過濾器覆寫、視圖比例與詳細程度、**元件層級覆寫**（`View.GetElementOverrides`，含總數、各欄位件數、各類別件數、逐筆上限 3000）。選獨立指令而非併入 `export_view_2d`：規則表與單次匯出無關、不讓每個視圖的 JSON 膨脹、`export_view_2d` 格式不變。規格 schema.md §26.2。
- **新增 `probe_line_weights`（臨時修改、一定 RollBack）**：查證 RevitAPI 2024.3.60 後確認**沒有公開 API 可讀線寬表**（只有筆號與 DGN／DWG 匯出的 `ExportLineweightTable`，後者不是厚度）。改為校準：暫存視圖（先 Drafting，不行改 FloorPlan＋小裁剪框）畫 1–16 號筆的詳圖線（元件層級覆寫筆號），逐比例以既有 `CustomExporter` 路徑讀 `LineProperties.LineWidth`，輸出 `tableMm{筆號→{比例→毫米}}` 與 `analysis.scaleDependent`（線寬表是否隨比例改變）。純函式 `Core/LineWeightMath`。Annotation／Perspective 線寬表沒有探測方法（未查證）。schema.md §26.3。
- **線寬單位驗證法**：`tools/run_styles.ps1` 一次跑 `export_styles`（A101 L1 1350581、Longitudinal Section 677684）＋`export_view_2d`＋`probe_line_weights`，再由 `tools/check_line_widths.py` 檢查匯出檔每一種 `wmm` 是否都在 `tableMm` 的該比例欄。離線證據（推論）：既有 8 份 1:96 匯出的 `wmm` 只有 7 個離散值（0.003／0.005／0.008／0.012／0.018／0.025／0.035 英吋），符合「線寬表厚度」；但皆同一比例，無法判斷是否隨比例改變。schema.md §26.4。
- **修正：暫存剖面自身元素過濾**。根因：剖面線在視圖裡是 `Viewer` 元素（OST_Viewers），它不是視圖 id（這次是 2492775 對視圖 2492776，剛好小 1，但不是規則），0.7.5 只跳過視圖 id 所以沒命中。0.7.6 在建暫存視圖前後取 `OST_Viewers` 差集（不靠 id 運算），與視圖 id 一起排除（`DrawingExportContext.SkipSelfElementIds`），`overrideLog` 多 `tempView.selfSkipIds=…`。schema.md §26.5。
- 版本 0.7.6；`run_probe.ps1`／`run_section_override.ps1` 版本檢查更新；`docs/verify_0.7.6.md`；單元測試 99 項（+9：`LineWeightMathTests`）。

## 0.7.5（2026-12-09，已部署；實機驗證見下）

實機（主線 03:01）：sec075 五案全對、`rolledBack=true`、`vgCheck categories=779`（`templateLocked` 48）；暫存剖面自身元素過濾未生效，見 0.7.6。

0.7.4 實機（主線 02:50 部署，sec074 五案）：`originOk／dirOk／farOk` 全 true；`id` 線數相對 plain +0.7%；門符號 98.4／0.2。遺留：`section.vgCheck categories=0`、`filterMissing=16`、暫存視圖 RollBack 失敗只記 log（schema.md §25）。

- **暫存視圖 RollBack 保護**（`ViewExporter.Export`）：`TransactionGroup.RollBack` 失敗重試一次（200 ms），匯出前後數模型元件數；失敗或元件數不同＝`rolledBack=false`（回應 `rolledBack`、JSON `view.rolledBack`／`view.sectionOverride.rolledBack`）、`warnings` 說明、指令回 `Success=false`（Data 仍附結果）。輸出 JSON 改在 RollBack 之後才寫。
- **V/G 核對**：0.7.4 以 `CanCategoryBeHidden` 為前置條件，來源掛樣板時每個類別都被跳過（`categories=0`＝沒比，**推測**樣板控制 V/G 時該 API 回 false）。0.7.5 不再當閘門，直接讀兩邊有效值比對；新增 `section.vgTemplate`（兩邊樣板是否相同、樣板是否控制 V/G Model／Annotation／Filters）；暫存視圖掛同一樣板且樣板控制該區時只比對、不寫（`templateLocked`）。`vgCheck` 增 `notHideable／unreadable／templateLocked`。
- **過濾器缺 16 個**：判斷為正常現象——過濾器是視圖自己的設定、樣板不控制（`AddFilter` 全部成功），新建剖面本來就沒有，由補洞補上（確實有效）；新增 `section.vgFilters src／dstBefore／dstAfter` 供實機確認。
- **排除暫存剖面線**：`DrawingExportContext` 對臨時視圖自身的 element id 回 `Skip`，數量 `view.tempViewSelfSkipped`。恆等覆寫（`id`）與 `plain` **仍非逐線相同**（來源剖面線 5274／46956 對應 `id` 案的 5275／47271）；比對用 ±2% 容差。未實機驗證。
- 版本 0.7.5；`run_probe.ps1` 版本檢查改 0.7.5、`run_section_override.ps1` 接受 0.7.5；`docs/verify_0.7.5.md`；單元測試 90 項（改動都在 Revit 依賴層）。

## 0.7.4（2026-12-09，已部署；實機驗證見下）

實機驗證（主線 02:50 部署）：sec074 五案（id／shiftP／shiftM／flip／far）`originOk／dirOk／farOk` 全 true，`id` 線數相對 plain +0.7%；門符號 98.4／0.2。V/G 逐類別核對實際從未執行（`categories=0`），由 0.7.5 處理。以下為 0.7.4 當時的變更說明。


0.7.3 實機（Revit 2024 Snowdon，視圖 677684，主線 02:30）：門符號 98.4／0.2、全部 72.0／2.8；探針 `unchanged=true`、`controlMatch=true`；**剖面覆寫連 `id`（不覆寫）都反向（dirDot −1）、近面落在遠裁面（shiftFt −49.93）**，`id` 的 polylines 27899 vs plain 46956（schema.md §24）。

- **CreateSection 輸入約定修正**：四案實機數字（id／flip／far）一致顯示 `CreateSection` 把輸入的 BasisZ 當成「看向的方向」，讀回的 (BasisX, BasisY, BasisZ)＝(−輸入X, 輸入Y, −輸入Z)、世界體積不變、原點移到近面左下角。0.7.3 把讀回約定當輸入，整個框轉了 180°。新增純函式 `SectionMath.ToCreateSectionInput`（BasisX＝−右、BasisZ＝−ViewDirection、局部 X／Z 範圍取反），`CreateSectionTemp` 改用它；單元測試用實機數字建模型（舊輸入重現 0.7.3 讀回，新輸入在 id／shiftP／shiftM／flip／far／斜向下讀回＝期望）。
- **自我檢查與後備**：`CreateSection` 後立即讀回，視向或近面位置不符就刪掉重建（改用 0.7.3 未轉換輸入），兩種都不符保留轉換結果並寫 `notes`。約定只有單一視圖、單一版本的實機根據。
- **屬性複製**：離線比對 0.7.3 的 id 與 plain——元件數相同（5277／5274）、`view` 屬性相同，線數差異集中在切面線（548 → 36）與遠處的梁／屋頂（2160／112 → 0），符合「從遠裁面反向看」，**判斷多數是方向造成而非屬性沒複製**（推論）。仍新增 `RepairVisibilityGraphics`：逐類別（含子類別）與逐過濾器比對 Hide／圖形覆寫，不一致就補上，數量記進 `overrideLog` 的 `section.vgCheck …` 與 `sectionOverride.notes`。「Duplicate 後移動剖面記號」離線無法驗證，未實作。
- `sectionOverride.notes` 的「Far Clipping 參數唯讀」改為只在暫存值與預期不同時才寫。
- **植栽樹冠資訊**：`export_view_2d` 的 `elements[]`（OST_Planting，含 RPC）與 `export_family_symbols` 的 `instances[]`（含 `skipped=aboveCutModelLines` 者）多 `canopy`：`bbox3d`（世界座標英呎）、`bboxSizeFt`、`bboxCenterXy`、`family`、`type`、名稱像樹冠／直徑的實例與類型參數（`name／scope／dataType／isLength／valueFt／value／display`）。供網頁自己合成樹冠圓。Snowdon 的 RPC 有沒有這類參數、外框是否貼近樹冠**未驗證**。純函式 `Core/CanopyMath`。
- 單元測試 90 項（+25：`SectionInputCanopyTests`）；`tools/run_section_override.ps1` 修 PowerShell 逗號優先順序（`originMm` 陣列各元素加括號）；`tools/run_probe.ps1` 版本檢查改 0.7.4；`docs/verify_0.7.4.md`。

## 0.7.3（2026-12-09，未部署、未實機驗證）

0.7.2 實機（Revit 2024 Snowdon A101 L1，2026-12-09 02:02）：探針 `controlMatch=true`、四區 `confidence=high`、`probesLostToFailures=0`；符號全部 68.9／2.9、門 76.3／0.3（目標 ≥ 90）、衛浴 94.4／1.4。D2b 參數矩陣發現 `section.originMm`／`viewDir` 在 Section 視圖不生效（schema.md §23）。

- **剖面覆寫改用 `ViewSection.CreateSection`**：`View.CropBox` 的 Transform 永遠被忽略（官方說明），所以 0.4～0.7.2 的 `originMm`／`viewDir` 無效。0.7.3 在 `TransactionGroup` 內以指定的 `BoundingBoxXYZ`（Transform＋Min／Max）建暫存剖面，複製來源視圖的樣板、詳細程度、V/G 覆寫、相位、在視圖中隱藏的元件、遠裁模式，匯出後 RollBack。位置（沿視向平移）、方向（反向）、`widthMm`／`heightMm`、`farClipOffsetMm` 都可覆寫；來源不是 Section 家族（立面、詳圖）時改用第一個 Section 類型並標 `typeFallback`。幾何抽成純函式 `Core/SectionMath.Plan`。
- **回傳實際值**：`export_view_2d` 回應與輸出 JSON 的 `view.sectionOverride`（`originMatches／viewDirMatches／farClipMatches`、`shiftAlongSourceViewDirFt`、`viewDirDot`、`farClipDepthFt`、`source`／`applied` 剖面框、`notes`）；`view.sectionBox` 為暫存視圖讀回值。
- **門再補（薄片在剖切面以上）**：A101 L1 的 25 片 `skip=aboveCut` 薄片是門框／門扇外框（垂直柱體的頂面；片高於實例原點 7.17–8.33 ft、原點低於剖切面 3.75–4.0 ft），Revit 畫的是柱體在剖切面的切面輪廓。薄片在剖切面以上、實例原點 ≤ 剖切面、片比原點高 ≤ 12 ft 時改為收下（`ProbeMath.SheetSpansCut`，`solidDiag` 加 `spanCut=`）。離線估算門缺線 113 → 約 32 ft（約 93%，**未實測**）；剩下的是 1506352 的 22／23／13 點折線，原因未確認。
- **探針收尾保護**：`RollBack` 丟例外時重試一次；`modelElementCount` 有變或 RollBack 沒成功時 `ok=false`＋`error`，`probe_plan_regions` 指令回 `Success=false`。
- **純函式與單元測試**：`Core/ProbeMath.cs`（`Snap`、`ControlMatch`、`PointInLoops`／`FindRegionIndex`、`ClassifyZ`、`SheetSpansCut`）、`Core/SectionMath.cs`；`DrawingExport.Tests/ProbeMathTests.cs`（30 項），總計 65 通過。`PlanRegionProbe`／`SymbolExporter` 改呼叫純函式，行為不變。
- `tools/run_section_override.ps1`（剖面覆寫測試矩陣：plain／id／shiftP／shiftM／flip／far）、`docs/verify_0.7.3.md`；`run_probe.ps1` 版本檢查改 0.7.3。

## 0.7.2（2026-12-09，未部署、未實機驗證）

0.7.1 實機（Revit 2024 Snowdon A101 L1）的結果與修正（schema.md §22）：

- **實體輪廓改分類別**：新參數 `solidFootprintCategories`（預設 `OST_Doors`、`OST_PlumbingFixtures`），`includeSolidFootprints` 預設改 true 但只作用於這些類別；`includeSolidFootprints:true` 且沒給類別＝全部類別（0.7.1 舊行為）。0.7.1 全類別使「全部」62.3/3.2 → 18.7/15.7（混入柱、Site、Hardscape、豎框）。
- **門的缺線（薄片被 z 篩掉）**：門的實體全是 `vol=0 faces=1` 的薄片（切面輪廓片），每個門 1 片被 `zlo >= cutZ` 砍掉（推論：片正好落在剖切面；Plan Region 內的門另因用了主視圖範圍）。薄片 z 判斷改含邊界（容差 0.02 ft）、直接取平面面邊界；新參數 `planRegionRanges`（`[{id,cutFt,bottomFt}]`）讓區域內的實例用區域的剖切面／下緣；`solidDiag` 多 `z／cut／bot／region／skip／via／loops`。
- **探針失敗訊息收不到**：牆探針 176 支失敗但 `failures.byMessage` 空（preprocessor 沒被呼叫）。失敗處理選項改在 `Start()` 前設定（失敗再補設，例外記進 `failures.setupErrors`）、另訂閱 `Application.FailuresProcessing` 只記錄訊息；`failures.preprocessorCalls／eventCalls`；交易未提交時訊息附在探針 `error` 與 `warnings`。
- **controlMatch 判讀**：DirectShape 在剖切面那格沒有 `cut` 狀態，改用「剖切面∈最高有顯示探針的 (z0, z1]」（`cutFromShown`），`controlMatch`＝視圖剖切面落在該區間 ±0.02 ft 內。
- **regions 輸出**：直接給 `cutFt`／`bottomFt` 區間與 `bestGuess{cutFt,bottomFt,basis}`（區間內最整的值）。
- `tools/run_probe.ps1`、`tools/run_family_symbols.ps1`（`-NoSolidFootprints`、`-SolidFootprintCategories`、`-ProbeJson`）、`docs/verify_0.7.2.md`。

## 0.7.1（2026-12-09，未部署、未實機驗證）

0.7.0 實機（Revit 2024 Snowdon A101 L1）的結果與修正：

- **探針不再被錯誤框卡住**：0.7.0 的 `probe_plan_regions` 放牆探針時跳出模態錯誤框「Error – cannot be ignored: Can't make Wall」（只有 Cancel），`Document.Regenerate()` 丟 `RegenerationFailedException`，10 分鐘（＝等人按 Cancel）後失敗，無輸出。0.7.1：每個交易掛 `IFailuresPreprocessor`（警告刪除；錯誤刪出錯元件、不行才回滾該批）＋`SetClearAfterRollback(true)`＋`SetForcedModalHandling(false)`，不再另呼叫 `Regenerate`；失敗訊息彙整在回傳 `failures`（原因要下次實跑才看得到，**目前未確認**）。
- **探針元件預設 DirectShape**（Generic Models 長方體）；`probeKind=auto` 在放不出來或整批不顯示時改用牆；牆改選單層、厚度 0.1–1 ft 且最接近 0.25 ft 的基本牆類型（原為「最薄」）。
- **分批與上限**：每據點每批 `batchPerSite`（預設 12）；`maxSeconds`（預設 300）、`maxProbes`（預設 1000），超過回傳已量到的部分（`timedOut`、`unmeasuredProbes`）；流程例外不再讓整個指令失敗。
- **判讀修正**：剖切面以上若有顯示也算單調；新增 `aboveCutShown`；`highestShownTopFt` 在 `aboveCutShown=true` 時是 Top 的上界（0.7.0「剖切面以上不顯示」的假設不成立）。
- **門符號缺線診斷**（schema.md §21.2）：缺的線全是實體的邊（門框小矩形、門扇兩條長邊）；0.7.0 的實體輪廓對門 83 個實體 0 輪廓、0 錯誤（原因未確認）。`includeSolidFootprints` 改為：面數>0 就收（含體積 ≤ 0）、`GetBoundingBox` 失敗改由邊算 z、`ExtrusionAnalyzer` 失敗或回 null 時改取朝下水平平面面的邊界；新增 `solidDiag／solidRejected／solidFaceNull／solidFallback` 與 `stats.solidsRejected／solidsFaceNull／solidFallbackFootprints`。
- **植栽十字過濾**（schema.md §21.3）：原點高於剖切面的植栽，Revit 不畫其模型線十字 → `dropAboveCutCategories`（預設 `["OST_Planting"]`）略過這些實例（`skipped=aboveCutModelLines`）。
- 新增 `tools/run_probe.ps1`、`docs/verify_0.7.1.md`。

## 0.7.0（2026-12-09）

符號診斷（弧線細分量測假象、同型鏡像實例、實體線不在曲線裡、植栽十字）；`export_family_symbols` 鏡像等價分群（`SymbolMath.ClusterMirror`）、`types[]` 多群（`#vN`）、符號線診斷欄位 `z0／z1／vis／elem`、選項 `includeSolidFootprints`；新指令 `probe_plan_regions` 與 `export_view_2d.probePlanRegions`；`tools/diag_symbols.py`。實機：符號 1a 門 recall 46.6%／extra 0.4%、全部 63.0／7.3（0.6：48.1／32.2）；探針失敗（見 0.7.1）。

## 0.6.0（2026-12-09）

新增唯讀指令 `export_family_symbols`（`Options{View}`＋`GetSymbolGeometry／GetInstanceGeometry`、翻轉由變換推導）、`Core/SymbolMath`、`tools/compare_symbols.py`、`tools/run_family_symbols.ps1`。

## 0.5.0（2026-12-08）

新增唯讀指令 `inspect_elements`；修正覆寫路徑在交易外 `Regenerate` 的實機失敗；主模型 Plan Region 改以全文件 `OwnerViewId` 收集（含被隱藏者，`hiddenInView`）。

## 0.4.0（2026-12-08）

元件 3D 外框與樓層；相依視圖改從主視圖讀 Plan Region 與 Underlay。

## 0.3.0（2026-12-08）

連結模型視圖設定 `links[]`、Plan Region 連結收集、link 歸屬修正。

## 0.2.0（2026-12-08）

`planRegions[]`、族群實例變換 `transform`、`tools/family_symbols.py`。

## 0.1.0（2026-12-08）

初版：`CustomExporter`＋`IExportContext2D` 匯出視圖 2D JSON（schema `revit-drawing2d` v1），`ping`／`list_sheets`／`export_view_2d`，離線渲染與疊圖驗收工具。
