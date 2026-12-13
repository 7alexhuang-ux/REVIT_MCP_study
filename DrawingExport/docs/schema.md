# RevitDrawingExport：JSON schema v1（`revit-drawing2d`）

> 對應程式：`DrawingExport/src/Core/DrawingModel.cs`（寫出）、`DrawingExport/tools/render2d.py`（讀取、渲染）。
> 狀態：D1／D2 完成建置與離線測試；**尚未在 Revit 實機匯出過**。標「未驗證」者要等主線部署後以實際輸出確認。
> 版本：`schema="revit-drawing2d"`、`version=1`。格式變更時遞增 `version` 並更新本文。
> 外掛版本 **0.2.0**（2026-12-08）：新增 §6 元件 `transform`、頂層 `planRegions[]`（§6.1）、`tools/family_symbols.py`（§17）。只新增欄位、不刪舊欄位，所以 `version` 仍為 1。
> 外掛版本 **0.3.0**（2026-12-08）：新增頂層 `links[]`（§6.2：每個連結模型的實例變換、此視圖的顯示設定、連結視圖的 View Range）；`planRegions[]` 新增連結模型來源（§6.1）；`elements[]` 新增 `docTitle`、`uidSynthetic`、`ownerView`（§6）；`tools/check_links.py` 驗收腳本。同樣只新增欄位，`version` 仍為 1。
> 外掛版本 **0.4.0**（2026-12-08）：`elements[]` 新增 `bbox3d`、`levelId`／`levelName`／`levelElevFt`、`baseOffset`、牆的頂部約束欄位（§6）。用來查「剖切面以上的元件為何被 Revit 畫出切面線」（GLB 高度是否與 Revit 一致）。另新增 `view.primaryViewId／primaryViewName`（來源視圖是相依視圖時的主視圖，並從主視圖補收 Plan Region，`planRegions[].via=primaryView`）與 `view.underlayBaseLevelId／Name`、`underlayTopLevelId／Name`。只新增欄位，`version` 仍為 1。**尚未部署實匯，欄位內容皆未驗證。**

> 外掛版本 **0.5.0**（2026-12-08，已建置、**尚未部署**）：①修正 §16 覆寫路徑——0.4 在交易外呼叫 `doc.Regenerate()`，實機丟 `InvalidOperationException: Modification of the document is forbidden`，所有 `viewRange`／`section` 覆寫匯出都失敗（TransactionGroup 有撤銷，模型未改）；②主模型 `planRegions[]` 改為全文件收集、以 `OwnerViewId` 篩（0.4 以前用 `FilteredElementCollector(doc, viewId)`，只回傳視圖中**可見**的元件，Plan Region 類別被隱藏時收不到），新增 `planRegions[].hiddenInView`；③新增唯讀指令 `inspect_elements`（§18）。`version` 仍為 1。

> 外掛版本 **0.6.0**（2026-12-09，已建置、**尚未部署**）：新增唯讀指令 `export_family_symbols`（§19）——由 Revit 直接取每個 FamilyInstance 在平面視圖的符號曲線與翻轉，不再從匯出圖面反算；新增 `tools/compare_symbols.py`、`tools/run_family_symbols.ps1`。`export_view_2d` 的 JSON 沒有變動，`version` 仍為 1。

## 1. 用途與兩種來源

同一個 JSON 格式有兩個產生者，`compare.py` 可以把兩份互相比：

1. 本外掛 `export_view_2d`：Revit 既有視圖，**標準答案**（驗收用）。
2. 網頁自 3D 切出的圖（之後輸出同一格式）：**測試對象**。

## 2. 座標系統與單位

- 單位：**英呎**（Revit 內部單位），`"units":"feet"`。
- `view.origin／right／up／viewDir` 為模型空間（Revit 內部座標）向量。
- 每個圖元點座標已投影成視圖平面座標：`u = (p − origin)·right`、`v = (p − origin)·up`；**+v 向上**（與螢幕 y 相反，渲染時要翻轉）。深度 `w = (p − origin)·viewDir` 不輸出，只在 `stats.depthSpanFeet` 回報全部點的深度範圍（用來確認輸出確實落在視圖平面上；平面視圖預期接近 0，若是數十英呎代表 IExportContext2D 給的是模型座標且各元件高度不同，不影響 u／v）。
- HLR（隱藏線）模式下 Revit 在 `OnInstanceBegin` 括號外輸出幾何；wireframe 模式在括號內輸出，外掛會堆疊 `GetTransform()` 還原到模型座標（**wireframe 路徑未驗證**）。
- 比例：`view.scale` 為分母（1:96 → 96）。紙面長度＝模型長度／scale。

## 3. 頂層結構

```jsonc
{
  "schema": "revit-drawing2d", "version": 1,
  "exporter": "RevitDrawingExport 0.4.0", "revitVersion": "2024", "exportedAtUtc": "...",
  "units": "feet", "coordinateSystem": "...說明字串...",
  "view": { ... },            // §4
  "linePatterns": { "<patternId>": { ... } },   // §5
  "elements": [ { ... } ],    // §6  元件表（行內以索引引用）
  "planRegions": [ { ... } ], // §6.1 Plan Region（0.2.0；0.3.0 含連結模型來源）
  "links":   [ { ... } ],    // §6.2 連結模型實例與顯示設定（0.3.0）
  "lines":    [ { ... } ],    // §7  折線
  "fills":    [ { ... } ],    // §8  填充多邊形
  "texts":    [ { ... } ],    // §9  文字
  "stats":    { ... }         // §10
}
```

## 4. `view`

| 欄位 | 說明 |
|---|---|
| `id`、`uniqueId`、`name`、`viewType`（`FloorPlan` 等，Revit `ViewType` 名）、`scale`、`displayStyle`、`doc`（文件標題） | 基本識別 |
| `primaryViewId`、`primaryViewName` | **0.4.0**：來源視圖是**相依視圖**（`View.GetPrimaryViewId()` 有效）才有。相依視圖的 Plan Region 屬於主視圖（`OwnerViewId`＝主視圖），用來源視圖 id 篩的收集器讀不到，外掛 0.4 另從主視圖補收（`planRegions[].via="primaryView"`）。0.3 以前的匯出沒有這欄，無法判斷 A101 L1 是否為相依視圖 |
| `underlayBaseLevelId／Name`、`underlayTopLevelId／Name` | **0.4.0**：平面視圖 Underlay 的底部／頂部樓層（`ViewPlan.GetUnderlayBaseLevel／GetUnderlayTopLevel`），無則不輸出 |
| `origin`、`right`、`up`、`viewDir` | 視圖座標系（見 §2） |
| `cropActive` | 裁剪框是否啟用 |
| `cropUv` | `[minU, minV, maxU, maxV]`，由 `View.CropBox`（含其 Transform）四角投影而得；沒有為 `null` |
| `viewRange` | 平面視圖才有，**實際套用**的 View Range（有沒有覆寫都記）：`{genLevelId, genLevelName, genLevelElevFt, top/cut/bottom/viewDepth: {mode, levelId, levelName, levelElevFt, offsetFt, offsetMm, absFt, absMm}}`。`mode`＝`level`／`unlimited`／`levelAbove`／`levelBelow`；`abs*`＝參照樓層標高＋偏移的**絕對高度**（Revit 內部座標，英呎／毫米），網頁端用同一組數字切圖。`levelAbove／levelBelow` 的樓層由「相對 GenLevel 的上／下一層」推算（沿用 Revit 規則，未實測）；`unlimited` 無絕對高度 |
| `sectionBox` | 剖面／立面才有：`{origin,right,up,viewDir}`＝剖面框 Transform、`min/max`＝局部座標（英呎）、`farClipMode`（`param=N`，`VIEWER_BOUND_FAR_CLIPPING` 原整數值，N 代表什麼**未驗證**）、`farClipOffsetFt` |
| `usedTempView`、`sourceViewId`、`overrideLog` | 有給覆寫參數時為 `true`：實際匯出的是臨時複製視圖（匯出後 RollBack），`id/uniqueId/name` 仍是來源視圖；`overrideLog` 記錄實際套用的覆寫項與脫離視圖樣板等動作 |

## 5. `linePatterns`

key＝`PatternId`（`LinePatternElement` 的 ElementId.Value）。

- `name`：線型名稱；`raw`：Revit 原始段落（`Dash:0.012`、`Space:0.006`、`Dot:0`）。
- `dashMm`：同 `dash` 但換成紙面毫米（`dash × 304.8`，建立在「`Length` 是紙面英呎」的假設上，未驗證）。`compare.py` 用它比線型。
- `dash`：on／off 交錯長度（偶數索引畫線、奇數索引空白），**單位與 Revit `LinePatternSegment.Length` 相同**；空陣列＝實線。Dot 的畫線長記 0（渲染端以線寬當點長）。轉換邏輯在 `LinePatternMath.ToDashArray`（有單元測試）。
- **未驗證**：段長的空間是「紙面英呎」還是「模型英呎」。`render2d.py` 預設 `--dash-space paper`（紙面），實測不符就改 `model`。
- `LineProperties.PatternId` 無效或查不到 `LinePatternElement` 的線，`pat` 欄不輸出（當實線）。

## 6. `elements[]`

由 `OnElementBegin2D` 建立，同一元件只記一筆（以文件＋ElementId＋連結實例去重）；線／文字以 `e` 欄引用 `i`。

| 欄位 | 說明 |
|---|---|
| `i` | 索引（＝陣列位置） |
| `id` | `ElementId.Value`（long，Revit 2024 為 64-bit） |
| `uid` | `Element.UniqueId`（**3D 與 2D 的共同鍵**；連結模型元件為連結文件內的 UniqueId）。**0.3.0**：讀不到（空字串）或取不到元件時改填合成值 `<連結實例uid｜host>#<id>`，並加 `uidSynthetic:true`（合成值無法與 3D 對應，只保證非空且唯一）。0.2.0 實匯：連結模型的 Plan Region 與少數無類別元件 UniqueId 為空 |
| `docTitle` | **0.3.0**：元件所在文件的標題（主模型或連結文件；來自 `ElementNode.Document.Title`）。判斷元件屬於主模型還是連結看 `link`（來自 `ElementNode.LinkInstanceId`）與這欄 |
| `ownerView` | **0.3.0**：視圖專屬元件（`OwnerViewId` 有效）才有：`{id, name, viewType}`；連結元件指**連結文件內**的視圖（例：連結 Plan Region 屬於哪個連結視圖） |
| `cat`、`bic` | 類別名、`BuiltInCategory` 名 |
| `fam`、`type` | 族群、類型名 |
| `anno` | `true`＝註記（類別為 Annotation，或元素有 `OwnerViewId`＝視圖專屬） |
| `cutPen`、`projPen` | 類別物件樣式的切面／投影線寬筆號（1–16），讀不到不輸出 |
| `link` | 連結模型元件才有：`{id, uid, name}`＝RevitLinkInstance |
| `halftone` | `true`＝此元件在本視圖是半色調（元件覆寫、類別覆寫、套用且可見的過濾器覆寫任一為真；只對本檔元件有效） |
| `fill` | `FilledRegion` 才有：型別的 `{fgPattern, fgColor, bgPattern, bgColor, masking, source:"filledRegionType"}` |
| `fillOverride`、`categoryFillOverride` | 視圖對此元件／其類別的**切面**前景／背景圖樣與顏色覆寫（`source:"elementOverride"`／`"categoryOverride"`） |
| `materials[]` | 元件使用的材料（最多 6 個）：`{id, name, cut:{…}, surface:{…}}`，圖樣欄同上，`source:"materialCut"`／`"materialSurface"` |

| `bbox3d` | **0.4.0**：`[minX,minY,minZ,maxX,maxY,maxZ]`，`Element.get_BoundingBox(null)` 八個角（含 `BoundingBoxXYZ.Transform`）的外框，**主模型座標、英呎**；連結元件已用 `RevitLinkInstance.GetTotalTransform()` 轉回主模型座標。註記（`anno`）元件不輸出；讀不到（無幾何）不輸出。與網頁 GLB 對照：GLB 高度＝glTF y＝Revit Z×0.3048 |
| `levelId`、`levelName`、`levelElevFt` | **0.4.0**：元件所屬樓層（`Element.LevelId`，無效時退回 `FAMILY_LEVEL_PARAM`／`SCHEDULE_LEVEL_PARAM`／`WALL_BASE_CONSTRAINT`）及其標高（英呎；連結元件已轉到主模型 Z）。讀不到不輸出 |
| `baseOffset` | **0.4.0**：相對樓層的偏移（英呎）。牆＝`WALL_BASE_OFFSET`；族群＝`INSTANCE_ELEVATION_PARAM`（離樓層高程）或 `FAMILY_BASE_LEVEL_OFFSET_PARAM` |
| `wallTopLevelName`、`wallTopLevelElevFt`、`wallTopOffset`、`wallHeight` | **0.4.0**，只有牆：頂部約束樓層名與標高（該文件座標；未連接時不輸出）、`WALL_TOP_OFFSET`、`WALL_USER_HEIGHT_PARAM`（未連接高度），英呎 |
| `transform` | **0.2.0**，只有 `FamilyInstance` 才有：`{origin, basisX, basisY, basisZ, facingFlipped, handFlipped, mirrored, typeId, typeUniqueId, familyName, typeName, hostId}`。`origin／basis*`＝`FamilyInstance.GetTotalTransform()`（模型座標，英呎；連結模型內的實例是連結文件座標，需搭配 `link`）；三個旗標＝`FacingFlipped／HandFlipped／Mirrored`；`typeId／typeUniqueId`＝`FamilyInstance.Symbol`；`hostId`＝`Host.Id`，無宿主為 -1。**`GetTotalTransform` 是否已含鏡射（基底行列式 −1）：未驗證**——`family_symbols.py` 兩種都處理（見 §17） |

圖樣 ID（`fgPattern`／`bgPattern`）指向頂層 `fillPatterns` 表（`FillPatternElement` 的 ElementId.Value）。

沒有歸屬元件的圖元（回呼順序導致的孤兒線）`e = -1`。

### 6.1 `planRegions[]`（0.2.0）

只有平面視圖（`ViewPlan`）才輸出主模型的 Plan Region，從**來源視圖**（非臨時複製視圖）收集 `OST_PlanRegion` 元件。**0.3.0** 另收集連結模型的 Plan Region（見下表 `source`／`via`）：邊界用 `RevitLinkInstance.GetTotalTransform()` 轉回**主模型座標**，所以 `loops`／`loopsUv` 可與主模型的線直接對位；連結元件的 `id` 是連結文件內的 id，要與 `linkInstanceId` 一起才唯一。

| 欄位 | 說明 |
|---|---|
| `id`、`uid`、`name` | 元件識別（`uid` 讀不到時合成並加 `uidSynthetic:true`） |
| `source` | **0.3.0**：`host`＝主模型；`link`＝連結模型 |
| `via` | **0.3.0**（`source=link` 才有）：`linkedView`＝由 `GetLinkOverrides` 的連結視圖收集；`exportElement`＝由本次匯出回呼實際出現的連結 Plan Region 元件反查（連結視圖路徑沒抓到時的保底，兩者會去重） |
| `docTitle`、`linkInstanceId`、`linkInstanceUid`、`linkName` | **0.3.0**：所屬文件；連結來源另有連結實例 id／uid／名稱（對應 `links[]`） |
| `ownerViewId`、`ownerViewName` | **0.3.0**：Plan Region 所屬視圖（連結來源指連結文件內的視圖） |
| `loops` | 邊界迴圈陣列，每個為 `[x0,y0,x1,y1,…]`（**模型座標 XY、英呎**，曲線已 `Tessellate`；首尾點不重複） |
| `loopsUv` | 同一組邊界換成本視圖座標 `[u0,v0,…]`（英呎，+v 向上），網頁直接與 `lines` 對位用 |
| `boundarySource`、`boundaryApprox` | `sketch`＝讀到 Sketch 輪廓（`Element.GetDependentElements(ElementClassFilter(Sketch))` → `Sketch.Profile`）；`bbox`＝退回外框矩形且 `boundaryApprox:true`；`none`＝都讀不到。`sketchZFt`＝草圖平面高度（讀得到才有） |
| `viewRangeRaw` | `PLAN_REGION_VIEW_RANGE`（"View Range"）參數原值：`{storage, asString, asValueString, asElementId?, asInteger?, hasValue, readOnly, dataType}`（0.3.0 加後三項） |
| `viewRange` | 與 `view.viewRange` 同格式的四平面＋絕對高度；**目前一律 `null`** |
| `viewRangeNote` | 為何 `viewRange` 為 null 的說明 |
| `params` | 該元件全部參數 `[[名稱 [StorageType], 值字串], …]`，實機探查用 |

**Plan Region View Range 的 API 查證結果（Revit 2024，來源：`Nice3point.Revit.Api.RevitAPI 2024.0.0` 的 `RevitAPI.xml`）**：
- 沒有 `PlanViewRegion`（或同義）類別；`RevitAPI.xml` 中 plan region 只出現在 `BuiltInFailures.PlanRegionFailures`、`BuiltInParameter.PLAN_REGION_VIEW_RANGE`／`ParameterTypeId.PlanRegionViewRange`（皆為 "View Range"），以及 `PlanViewRange` 類別說明「the view range of a plan view or a plan region」。
- `PlanViewRange` 只能由 `ViewPlan.GetViewRange()` 取得（視圖本身），**沒有任何方法能由 Plan Region 元件取得它**，所以四平面（樓層 id＋偏移）**查不到可靠作法**；只能讀 `PLAN_REGION_VIEW_RANGE` 參數的 `AsString／AsValueString` 等原值，格式要等實機輸出才知道能不能解析。
- 因此 `viewRange` 為 null，原值在 `viewRangeRaw`。**實機驗證（主線）**：看 `planRegions[0].viewRangeRaw` 與 `params`；若 `asValueString` 有可解析的文字（例如含 Top／Cut／Bottom／View Depth 與樓層名＋偏移），再補解析；否則備案＝以 Computer Use 開各 Plan Region 的「View Range」對話框逐個抄值，或以 `export_view_2d` 的 `viewRange` 覆寫做「臨時視圖」以外的對照。
- **0.3.0 再查**：除原本的 `AsString／AsValueString／AsElementId／AsInteger`，另輸出 `HasValue`、`IsReadOnly`、`Definition.GetDataType().TypeId`（`viewRangeRaw.hasValue／readOnly／dataType`），供判斷這個參數是不是只是「Edit…」按鈕型參數；`params` 仍輸出全部參數。RevitAPI.xml 沒有任何方法能把它轉成 `PlanViewRange`，所以 `viewRange` 仍為 `null`。`PlanViewRange` 只有 `ViewPlan.GetViewRange()`（視圖本身）。
- **網頁端替代方案（Plan Region 的剖切高度拿不到時）**：①一次性手動：用 Revit 開該 Plan Region 的 View Range 對話框，抄四個平面（樓層＋偏移）存成對照表（以 `<linkInstanceId|host>#<id>` 為鍵）；②由匯出結果反推：Plan Region 內的元件已經依該區域的 View Range 被 Revit 剖切——取區域內有「切面線（`cls=cut`）」的垂直構件（牆、柱）與門弧、窗台、樓梯踏階等對剖切高度靈敏的元件，比對網頁 3D 在不同切高下的切出結果，找到與 Revit 輸出一致的高度區間；③連結模型的 Plan Region 若該連結是 `byLinkView`，區域外依連結視圖的 View Range（`links[].viewRange`），區域內才有各自的 View Range。
- 邊界（Sketch 路徑）的可行性：未驗證。`Sketch.Profile` 對 Plan Region 是否有值要實機看 `boundarySource`。

### 6.2 `links[]`（0.3.0）

主模型內**每一個** `RevitLinkInstance`（不論有沒有元件出現在此視圖），在**來源視圖**的顯示設定。網頁要以「連結視圖的視圖範圍」切連結元件時用。

| 欄位 | 說明 |
|---|---|
| `id`、`uid`、`name`、`typeName`、`docTitle`、`loaded` | 實例識別；`loaded=false`＝連結未載入（`GetLinkDocument()` 為 null）；`docTitle`＝連結文件標題 |
| `transform` | `{origin, basisX, basisY, basisZ}`＝`RevitLinkInstance.GetTotalTransform()`（連結文件座標→主模型座標；英呎）。連結元件的 `transform`／幾何若是連結座標要套這個 |
| `visibility` | `byHostView`（連結元件依**主視圖**的 View Range）／`byLinkView`（依**連結視圖**）／`custom`（API 讀不到分項）／`none`（此視圖沒有此連結的覆寫，Revit 預設依主視圖）／`unsupported`（視圖不支援連結覆寫）／`error:…` |
| `overridesFrom` | `instance`／`type`／`none`：`View.GetLinkOverrides` 用實例 id 還是連結類型 id 取到設定（實例沒覆寫時再試類型） |
| `linkedViewId`、`linkedViewName`、`linkedViewType` | 連結視圖（連結文件內的視圖）；無則省略 |
| `viewRangeSource` | `host`＝連結元件依主視圖範圍，`viewRange` 就是 `view.viewRange`；`linkedView`＝依連結視圖，`viewRange` 為其 View Range；`unknown`＝`custom` 且無有效連結視圖 |
| `viewRange` | 同 `view.viewRange` 格式；`linkedView` 時每個平面多 `hostAbsFt`／`hostAbsMm`＝連結視圖的絕對高度（`absFt`，連結座標）經 transform 轉回**主模型高度**；網頁以 `hostAbs*` 切連結元件。`levelElevFt／absFt` 仍是連結文件座標 |
| `elementCount` | 此視圖匯出的元件中屬於此連結者（`elements[].link.id` 相同）的數量 |
| `note` | 例外情況說明（Custom、連結視圖非平面、GetTotalTransform 失敗…） |

API 查證（Revit 2024，`Nice3point.Revit.Api.RevitAPI 2024.0.0` 的 `RevitAPI.xml`）：`View.GetLinkOverrides(ElementId linkId)`（linkId 可為 `RevitLinkInstance` 或 `RevitLinkType`；實例無覆寫回 null；視圖不支援丟 `InvalidOperationException`）、`RevitLinkGraphicsSettings.LinkVisibilityType`（`LinkVisibility`：`ByHostView`／`ByLinkView`，文件另提到 `Custom`「不支援經 API 設定」）、`RevitLinkGraphicsSettings.LinkedViewId`、`RevitLinkInstance.GetLinkDocument()`、`Instance.GetTotalTransform()`。**實機行為（`custom` 讀回、實例與類型哪個有設定）：未驗證**，以匯出的 `overridesFrom`／`visibility` 為準。

**0.2.0 實匯的 24 個連結 Plan Region 判讀**：每個元件的 `link` 都來自 `ElementNode.LinkInstanceId`（RevitAPI.xml：「The Id of the link instance for the element」），`OnLinkBegin／OnLinkEnd` 只維護座標堆疊、不影響元件的 link 歸屬，所以不是「link 狀態沒清乾淨」；6 個連結各剛好 4 個 Plan Region（另各 1 個無類別、uid 也為空的元件），分布與連結一致。結論：它們是連結文件自己的 Plan Region 元件在 `OnElementBegin2D` 被回報（沒有線條），0.3.0 以 `planRegions[].source="link"` 輸出並用 `docTitle`／`ownerView` 標示所屬連結視圖。為什麼它們的 `UniqueId` 是空字串：未查證。

## 7. `lines[]`（折線）

| 欄位 | 說明 |
|---|---|
| `e` | 元件索引，-1＝無 |
| `p` | `[u0,v0,u1,v1,...]`，至少 2 點，英呎，四捨五入到 1e-5 |
| `w` | `LineProperties.LineWidth` **原值**；沒有（-1）則省略。**單位未驗證**（官方文件未標），`render2d.py --lw-unit auto` 依數值大小猜（≤0.01 紙面英呎、≤0.2 英吋、否則 mm） |
| `c` | `#rrggbb`，無效則省略（渲染端當黑） |
| `pat` | 線型 ID（見 §5），實線省略 |
| `wmm` | `w` 換成紙面毫米（`w × 304.8`，假設 `LineWidth` 是紙面英呎；已含視圖比例，不再乘比例）。**假設未驗證**，`compare.py` 在 JSON 對 PDF 時可直接用 PDF 向量線寬驗證 |
| `pen` | 推定的 Revit 線寬筆號（1–16）：`cut`→類別切面筆號、`projection`／`annotation`→類別投影筆號；切投影筆號相同時 `unknown` 也可確定；其餘省略。**API 沒有逐線筆號**，筆號→毫米也沒有 API（隨專案線寬表與視圖比例而定），所以線寬以 `w`／`wmm` 為準。**`pen` 欄位是類別推定、不可信，以 `wmm` 為準**（0.7.7 以 A101 L1 實測：15111 線中，`pen` 缺或 <1 的 2562 條、`pen` 與「由 `wmm` 在該比例線寬表反查的筆號」不一致的 2162 條，例如 `pen=2` 但 `wmm=0.0762`（＝筆號 1）有 1173 條；元件層級線寬覆寫、類別推定都會造成這種不一致）。`tools/check_line_widths.py` 會印出不一致數 |
| `ht` | 半色調：該元件有半色調覆寫時為 `true`（`LineProperties` 本身沒有半色調旗標，見 §15）；否則省略 |
| `t` | `LineProperties.Transparency`，0 省略 |
| `src` | 來源回呼：`seg`＝`OnLineSegment`、`poly`＝`OnPolylineSegments`、`curve`＝自行細分的 `OnCurve`（`selfTessellate=true` 時） |
| `cls` | 線類別，見 §11 |

## 8. `fills[]`

`OnPolylineSegments` 且 `IsFilled=true` 的多邊形（`e`、`p`、`c`、`t`、`src`）。另帶解析後的填充樣式（`FillResolver`，優先序：元件覆寫＞FilledRegion 型別＞類別覆寫＞第一個有圖樣的材料切面）：`fgPattern`、`fgColor`、`bgPattern`、`bgColor`、`styleSource`（`elementOverride`／`filledRegionType`／`categoryOverride`／`materialCut`／`none`）。**材料多層牆的逐層對應拿不到**，所以 `materialCut` 只代表「元件第一個有圖樣的材料」，完整清單看元件的 `materials[]`。

頂層 `fillPatterns`：`{<id>: {name, target(Drafting|Model), solid, grids:[{angleDeg, origin:[u,v], shift, offset, segments:[…]}]}}`＝`FillPattern` 的名稱與線族（`FillGrid` 原始定義，不展開成線）。實驗選項 `includeFaces=true` 會再把朝向視圖的平面 `OnFaceBegin` 外輪廓記成填充。**FilledRegion／切面 poché／材質填充是否經這兩條路輸出：未驗證**（研究報告列為首要待實測項）。

## 9. `texts[]`

| 欄位 | 說明 |
|---|---|
| `e`、`s` | 元件索引、文字字串 |
| `p` | 位置 `[u,v]` |
| `dir`、`up` | `BaseDirection`、`UpDirection` 投影到 `[du,dv]`（單位向量級） |
| `h`、`fh`、`wd`、`ws` | `TextNode.Height`、`FontHeight`、`Width`、`WidthScale`（**單位未驗證**，推測為模型英呎；`render2d.py --text-space model\|paper`） |
| `font`、`c`、`ha`、`va`、`b`、`i`、`u` | 字型、顏色、對齊（`Left/Center/Right`、`Top/Middle/Bottom`）、粗斜底線 |
| `cls` | 恆為 `annotation` |

`OnText` 不受 `OnElementBegin2D` 的 Skip 控制且回呼順序不保證，**tag／族群內文字的 `e` 歸屬可能錯位**（研究報告已知風險；ID 抽測時要特別抽 tag 文字）。

## 10. `stats`

`elements`、`polylines`、`segments`、`texts`、`fills`、`faceEdges`（`OnFaceEdge2D` 呼叫數）、`faceSilhouettesSkipped`（只計數，不輸出幾何）、`errors`＋`errorSamples`（回呼內例外，不中斷匯出）、`elapsedMs`、`depthSpanFeet`、`linesByCategory`、`linesByClass`、`callbacks`（每種回呼呼叫次數，用來確認各路是否真的有被呼叫）、`warnings`。

## 11. 線類別 `cls`（2026-12-08 22:21 協調者追加需求）

值：`cut`（切面線）／`projection`（投影線）／`symbol`（族群平面符號）／`annotation`（註記）／`unknown`。

`IExportContext2D` 的回呼**沒有**直接提供 cut／projection 旗標，所以由 `LineClassifier`（`Core/DrawingModel.cs`）用間接證據推定，並在記憶體內記 `ClsBasis`（不輸出）：

| 類別 | 判定 | 信心 |
|---|---|---|
| `annotation` | 元件為註記類別（`CategoryType.Annotation`）或視圖專屬元素（`OwnerViewId` 有效）；所有 `OnText` | 高 |
| `cut` | 同一類別在本視圖出現 ≥ 2 種線寬、類別切面筆號 > 投影筆號，且該線線寬為此類別最大者（`widthRank`） | 中（啟發式） |
| `projection` | 同上條件，非最大線寬者 | 中（啟發式） |
| `symbol` | **目前無可靠證據，一律不判**。`OnCurve` 回呼沒有帶來源樣式，無法分辨「族群內的符號線」與一般投影線 | — |
| `unknown` | 其餘：該類別只有單一線寬、讀不到筆號、切面不比投影粗、`OnFaceEdge2D` 無線寬等 | — |

要把 `symbol` 做出來，實測後可考慮：比對 `FamilyInstance` 在平面視圖的符號類別（門窗、家具、衛浴、機電設備）且線寬非切面者；或由 D3 的 `export_model_package`（族群平面符號資料）直接標記。每個回呼的呼叫次數在 `stats.callbacks`，可看 `OnFaceEdge2D`／`OnFaceSilhouette2D` 是否真的有出現並被拿來區分。

## 12. 指令協定（port 預設 8973）

與 RevitMCP 同協定：請求 `{"CommandName":"…","Parameters":{…},"RequestId":"…"}`，回應 `{"Success":bool,"Data":…,"Error":…,"RequestId":"…"}`。同一個 port 支援 WebSocket 與 HTTP POST（body 同上）；`GET /` 回服務資訊（不經 Revit 執行緒）。只聽 `127.0.0.1`；帶 `Origin` 標頭（瀏覽器）一律 403。指令在 Revit 主執行緒（ExternalEvent）執行，10 分鐘沒被處理回逾時。環境變數 `REVIT_DRAWING_EXPORT_PORT` 可改 port；port 被占（例如第二個 Revit）時安靜略過，不跳視窗。

| 指令 | Parameters | 回傳 |
|---|---|---|
| `ping` | — | `{pong, exporter, version, schemaVersion, revit, revitBuild, document, time}` |
| `list_sheets` | — | `{document, count, sheets:[{sheetNumber, name, uniqueId, id, isPlaceholder, viewports:[{viewportId, viewId, viewUniqueId, viewName, viewType, scale, sheetBox:{center,min,max}}]}]}` |
| `export_view_2d` | `viewId`（long）或 `viewUniqueId`；`outPath`（絕對路徑，.json）；選用 `selfTessellate`、`arcTolerance`、`includeGeometricObjects`、`includeAnnotations`、`includePatternLines`、`includeFaces`、`forceDisplayStyle`（`Wireframe`／`HLR`…）；選用覆寫 `viewRange`、`section`（見 §16）；0.7.16 選用 `viewRangeOverride`（英呎、相對 GenLevel、暫改後 RollBack，見 §35.1）；0.7 選用 `probePlanRegions`（見 §20.4） | `{outPath, bytes, schemaVersion, view, elements, polylines, segments, texts, fills, faceEdges, errors, depthSpanFeet, linesByCategory, linesByClass, callbacks, errorSamples, warnings, usedTempView, overrideLog, viewRange, sectionBox, fillPatterns, planRegions, planRegionsFromLinks, links, familyInstances, elapsedMs}`（`planRegions`＝輸出的 Plan Region 數；`planRegionsFromLinks`＝其中來自連結模型者；`links`＝`links[]` 筆數；`familyInstances`＝帶 `transform` 的元件數） |
| `inspect_elements` | **0.5.0** 唯讀：`viewId` 或 `viewUniqueId`；`elementIds`（long 陣列）或 `elementUniqueIds`；選用 `includeParams`（預設 true）、`includeTypeParams`（預設 false）、`outPath`（.json，有給就寫檔、只回摘要） | 見 §18 |
| `export_family_symbols` | **0.6.0** 唯讀：`viewId` 或 `viewUniqueId`（平面視圖）；`outPath`（絕對路徑 .json）；選用 `includeSolidFootprints`（0.7，預設 false，見 §20.3、§21.2）、`diagCurves`（0.7，預設 true）、`dropAboveCutCategories`（0.7.1，BuiltInCategory 名陣列，預設 `["OST_Planting"]`，空陣列＝不過濾，見 §21.3）、`categories`（字串或字串陣列，類別名或 BuiltInCategory 名，預設＝視圖內所有模型類別的 FamilyInstance）、`includeLinks`（預設 true）、`includeHiddenSubcategories`（預設 false）、`tolMm`（預設 1） | 見 §19：`{outPath, symbolsPath, instancesPath, bytes, view, stats, warnings}` |
| `probe_plan_regions` | **0.7.0** 臨時修改後一定 RollBack：`viewId`（平面視圖）；選用 `outPath`（.json）、`stepFt`、`fineStepFt`、`zMinFt`、`zMaxFt`、`coarseOnly`、`regionIds`；**0.7.1** 選用 `probeKind`（`auto`｜`directshape`｜`wall`，預設 auto）、`maxSeconds`（預設 300）、`maxProbes`（預設 1000）、`batchPerSite`（預設 12），見 §21 | 見 §20.4、§21：`{controlMatch, control, regions{regionId→viewRangeProbed}, apiTrial, modelElementCount{before,after,unchanged}, rolledBack, probesCreated, probeKind, batches, timedOut, unmeasuredProbes, failures, log, warnings, …}` |
| `export_styles` | **0.7.6** 唯讀：選用 `viewId`／`viewUniqueId`、`outPath`、`includeElementOverrides`、`maxElementOverrides`、`includeAllMaterials` | 見 §26.2：物件樣式、線型、填充圖樣、材料、視圖類別／過濾器／元件層級覆寫；有 `outPath` 時回 `{outPath, bytes, stats, view, elementOverrides摘要, lineWeightTable, warnings}` |
| `export_grids` | **0.7.7** 唯讀：`viewId` 或 `viewUniqueId`；選用 `outPath`（絕對路徑 .json）、`includeHidden`（預設 false）、`includeTypeParams`（預設 true） | 見 §27：網頁端 `GridsFile`（`schema=drawing2d-grids`、公尺）；有 `outPath` 時回 `{outPath, bytes, stats, head, view, notes, warnings, elapsedMs}` |
| `export_levels` | **0.7.21** 唯讀：`viewId` 或 `viewUniqueId`；選用 `outPath`（絕對路徑 .json）、`includeHidden`（預設 false）、`includeTypeParams`（預設 true）。剖面／立面／詳圖視圖的 Level 線、標頭符號、文字、樣式（見 §40.3） | 沒給 `outPath` 回完整 JSON（schema `drawing2d-levels`）；有給就寫檔並回摘要 `{outPath, bytes, stats, head, view, notes, warnings, elapsedMs}` |
| `probe_line_weights` | **0.7.6** 臨時修改後一定 RollBack：選用 `viewId`、`scales`、`pens`、`kind`（auto｜drafting｜plan）、`outPath` | 見 §26.3：`{ok, rolledBack, modelElementCount, kind, tableMm{筆號→{比例→毫米}}, analysis, samples, log, warnings}` |
| `export_sheet_2d` | （D4 預留） | 目前回錯誤，要求改用 `list_sheets` ＋ 逐視埠 `export_view_2d` |

`sheetBox`（`Viewport.GetBoxCenter／GetBoxOutline`，圖紙座標英呎）是 D4 網頁依視埠組合圖紙所需。

### CustomExporter 能否直接對 ViewSheet 執行（D4 前置資訊）

- 官方文件：2D 匯出僅支援平面、剖面、立面（Revit 2020 What's New）；`Export(View)` 對不可匯出的視圖丟 `ArgumentException`。
- 研究報告只找到一個論壇串的**標題**「Exporting ViewSheet element through ExportContext2D」（內容 403 取不到）；因此**是否可行、輸出什麼，結論是「未查證」**。
- `export_view_2d` 沒有擋 ViewSheet：傳圖紙的 `viewId` 會直接嘗試 `CustomExporter.Export(sheet)`，成功與否與例外訊息會原樣回報（`Success:false, Error:…`），主線部署後可順手實測一次，結果寫回本節。

## 13. 輸出大小與瘦身

目前每條折線以 `p` 平坦陣列、座標 1e-5 英呎精度輸出，不做簡化。若實測太大，`CurveTessellator.SimplifyIndices`（Douglas-Peucker）已在 Core、有測試，可在寫出前套用。大小與載入秒數**未實測**。

## 14. 未驗證項目彙整（等實機）

1. `LineWidth` 單位；`LinePatternSegment.Length` 空間（紙面或模型）；`TextNode.Height／FontHeight` 單位。
2. 填充（FilledRegion／poché／材質）走哪條回呼、是否 `IsFilled`。
3. 剖面符號、參照面、scope box、plan region 不會自動輸出（SDK 範例註明）。
4. 連結模型元件：`node.Document`／`LinkInstanceId` 行為、`OnLinkBegin` 在 2D 的呼叫與座標。
5. `OnCurve` 回傳 `Proceed` 後是否在 HLR 下 `OnLineSegment`／`OnPolylineSegments` 都有座標且在模型空間。
6. wireframe 路徑的 `OnInstanceBegin` 變換堆疊。
7. 大視圖效能與記憶體。
8. 回呼內元件歸屬（tag 文字錯位）。
9. §15、§16 的所有項目（線寬單位、半色調推定、填充圖樣來源、臨時視圖覆寫流程）。
11. **0.3.0**：`GetLinkOverrides` 對實例／類型的實際行為與 `Custom` 讀回；連結視圖 View Range 轉主模型高度（只對平移＋繞 Z 旋轉的 transform 正確）；連結 Plan Region 的 Sketch 邊界；`uidSynthetic` 實際筆數；Plan Region 各自 View Range 仍拿不到（§6.1 替代方案）。
10. **0.2.0**：`Plan Region` 的邊界（Sketch 是否有值）與 View Range（API 無法取得，見 §6.1）；`GetTotalTransform` 是否已含鏡射；族群符號實際一致率（§17）。

## 15. 線寬／線型／顏色／半色調／填充：API 拿得到與拿不到（2026-12-08 22:34 加嚴需求）

| 項目 | 狀態 | 說明 |
|---|---|---|
| 線寬（毫米） | **有，但單位為假設** | `LineProperties.LineWidth` 是 Revit 已依視圖比例換算後的值；`wmm`＝`w×304.8` 假設它是紙面英呎。未實測（0.7.6 的驗證法見 §26.4：`probe_line_weights`＋`check_line_widths.py`）；JSON 對 PDF 時 `compare.py` 以 PDF 向量線寬（pt→mm）直接驗證，不符再調整換算 |
| 線寬筆號 | **拿不到逐線筆號** | `LineProperties` 只有寬度。`pen` 由 `cls`＋類別物件樣式筆號推定；元件層級的線寬覆寫不反映在 `pen`（但 `w` 是真值）。筆號→毫米 **沒有 API**（專案的 Line Weights 表只在 UI／DWG 匯出表可見，隨比例而定），所以 `export_view_2d` 不輸出「筆號對應毫米」。**0.7.6**：改用 `probe_line_weights` 校準出 `tableMm`（§26.3），`export_styles` 輸出物件樣式筆號與覆寫（§26.2） |
| 線型（名稱＋段長） | 有 | `PatternId`→`LinePatternElement`→名稱＋`GetSegments()`；段長單位同樣假設為紙面英呎（`dashMm`） |
| RGB 顏色、透明度 | 有 | `LineProperties.Color`、`Transparency` |
| 半色調 | **拿不到逐線旗標** | `LineProperties` 沒有 Halftone。`ht`／`halftone` 由視圖覆寫推定（元件、類別、過濾器）；視圖樣板／連結模型／underlay 造成者可能漏掉。**半色調的實際色彩混合結果會反映在 `c`（顏色）還是只在旗標：未實測** |
| 填充邊界、顏色 | 有條件 | `OnPolylineSegments(IsFilled)` 的邊界與顏色；是否所有 poché／FilledRegion 都走這條：未驗證，`includeFaces` 為備援 |
| 填充圖樣名稱＋線族、前景／背景 | 有（間接） | 來自 FilledRegionType、元件／類別覆寫、材料切面圖樣（`fillPatterns` 表含 `FillGrid`）；**不是由回呼直接給**，多層牆的逐層對應拿不到（只能列材料清單） |
| 填充圖樣的「模型空間／繪圖空間」方位 | 有 | `fillPatterns.*.target`（Drafting／Model）；不展開成線 |

## 16. export_view_2d 的覆寫參數（2026-12-08 22:36 加項）

用途：網頁改了剖切高度／視圖深度／剖面位置後，標準答案必須能在「同樣設定」下重新產生。

```
平面：  "viewRange": { "top": {"level":"Level 2"|<id>|"unlimited"|"above"|"below", "offsetMm": 0},
                       "cutPlane": {"level":"Level 1","offsetMm":1200}, "bottom": {...}, "viewDepth": {...} }
剖面／立面： "section": { "originMm":[x,y,z], "viewDir":[x,y,z], "widthMm":9000, "heightMm":4000,
                          "farClipOffsetMm":3000, "farClipMode":1 }
```
每項可省略（省略＝沿用來源視圖）。`viewRange.<plane>.level` 可給樓層名稱、ElementId、`unlimited`／`above`／`below`。

流程（`ViewExporter.Export`，**未實機驗證**）：`TransactionGroup` 內 → 複製來源視圖（`View.Duplicate(Duplicate)`）→ 若有視圖樣板，先把複製視圖的樣板設為「無」（視圖保留樣板當下的設定，視覺不變；否則樣板會鎖住 View Range）→ 套用覆寫並提交 → `CustomExporter.Export(複製視圖)` → `TransactionGroup.RollBack()`（複製視圖與一切改動都撤銷，檔案不留痕跡；文件不存檔）。回傳與 JSON 的 `view.viewRange`／`view.sectionBox` 是**複製視圖實際套用後讀回**的值，`view.id/name` 仍是來源視圖，`usedTempView=true`、`overrideLog` 逐項列出。
限制：
- View Range 違反 Top ≥ Cut ≥ Bottom ≥ ViewDepth 時 Revit 丟例外，指令回 `Success:false` 並原樣回報訊息，RollBack 仍會執行。
- 剖面前裁切（near clip）沒有獨立 API，只能靠 `originMm` 沿 `viewDir` 平移；`farClipMode` 的整數意義（0／1／2）官方文件未列，原值寫入，請對照匯出回傳的 `sectionBox.farClipMode`。
- `viewDir` 改向對 Elevation 視圖是否允許：未驗證。
- `CustomExporter.Export` 能否在開啟的 `TransactionGroup`（內部 Transaction 已提交）之內執行：未驗證。若 Revit 拒絕，錯誤訊息會直接回傳，且 `finally` 仍 RollBack。
- 整段在同一個 ExternalEvent 內完成，使用者畫面不會看到複製視圖；匯出期間 Revit 主執行緒忙碌。

## 17. 族群符號反算 `tools/family_symbols.py`（0.2.0）

目的：門弧、設備、衛浴等族群的平面符號不在 3D 網格裡。外掛把每個 `FamilyInstance` 的實例變換（§6 `transform`）與它的 2D 線一起輸出，`family_symbols.py` 反算成「族群類型在自身座標下的符號」，網頁之後可在任何剖切設定下依實例變換貼回。

```
python tools/family_symbols.py <export.json> [-o symbols.json] [--tol-mm 1.0] [--include-annotation]
python tools/family_symbols.py --selftest
```

- 只支援平面視圖（`FloorPlan／CeilingPlan／EngineeringPlan／AreaPlan`）。`(u,v)→模型 xy`：`P = view.origin + u·right + v·up`；本地 `lx=(P−origin)·basisX`、`ly=(P−origin)·basisY`。`basisX／basisY` 的 z 分量須 ≈ 0（否則該實例略過，計入 `stats.skippedNonVertical`），因為深度已在 (u,v) 丟掉。
- 依 `typeUniqueId` 分組。同型多個實例：以每個候選實例當參考，數有幾個實例的線集合一一對得上（端點 ≤ 容差、頂點貼在對方折線 ≤ 2 倍容差，容許細分不同），取最多者為該型符號；`consistency`＝一致實例數／可用實例數。實例的 transform 若沒帶鏡射但線是鏡射的，會再試「本地 x 取負」變體，計入 `variants.flipX`。
- 輸出 `symbols.json`（`schema="revit-family-symbols"`）：`symbols[]`＝`{typeUniqueId, typeId, familyName, typeName, category, instances, consistentInstances, consistency, variants:{asIs,flipX}, referenceElementId, lines:[{p:[lx0,ly0,…], cls, w, wmm, c, pat, patName, t, ht, pen, src}]}`，座標＝本地英呎，線屬性為匯出原值。
- 自測 `--selftest`：手造 5 個同型實例（0°、90°＋一條線反向、鏡射基底行列式 −1、transform 沒帶鏡射且整體偏 0.03 mm、缺一條線）＋ 1 個別型，確認反算回同一組本地符號、一致率 4/5、flipX 變體 1 個、非平面視圖拒絕。
- 限制：符號含「剖切高度相關」的線（例如門在不同 cut plane 下顯示不同）時，同型實例會不一致，`consistency` 會反映；同一視圖內剖切高度是固定的，要得到完整符號需用不同 View Range 重匯出再合併（本工具未做合併）。

## 18. inspect_elements（0.5.0，唯讀，**未實機驗證**）

用途：查「某些元件在某視圖為何這樣顯示」（例：剖切面以上的元件為何以切面筆寬畫出）。不開交易、不改模型。回傳（或寫進 `outPath`）：

- `view`：`id／name／viewType`、`templateId／templateName`、`templateControlled`（樣板控制中的參數名，例如 View Range、V/G Overrides Filters）、`primaryViewId`、`viewRange`（同 §4）、`phase`、`parameters`（視圖全部參數：Display Model、Phase Filter、Discipline、Depth Clipping…，`[名稱, 值]`，Double 值為「顯示字串 | 內部值」）。
- `filters`／`templateFilters`：`{id, name, kind, enabled, visible, overridesNonDefault, overrides, categories}`（`View.GetFilters／GetIsFilterEnabled／GetFilterVisibility／GetFilterOverrides`）。
- `planRegions`：本視圖與（相依視圖時）主視圖擁有的 Plan Region，**全文件以 `OwnerViewId` 收集，含被隱藏者**：`{id, uid, owner(view|primaryView), hiddenInView, boundarySource, sketchZFt, loops, loopsUv, viewRangeRaw, requestedElementsInside, parameters}`。
- `elements[]`：`{id, uid, category, bic, family, type, level, visibleInView, isHidden, categoryHidden, elementOverrides, categoryOverrides, filtersHit[], phaseCreated, phaseDemolished, phaseStatus, designOption, group, host{hostId,hostCategory,hostLevel,superComponentId}, wall{kind,isStackedMember,stackedOwnerId}, workset, bbox3d, bboxInView, inPlanRegions[], parameters, typeParameters}`。`inPlanRegions`＝3D 外框中心點 XY 落在該區域邊界內（偶奇規則）。`filtersHit` 只列命中（或判斷出錯）的過濾器：Selection filter 看元件清單；Parameter filter 先看類別、再 `GetElementFilter().PassesFilter(e)`。
- 覆寫物件：`{nonDefault, projLineWeight, cutLineWeight（-1＝未覆寫）, projLineColor, cutLineColor, projLinePattern, cutLinePattern, halftone, transparency, detailLevel, cutFgPattern, surfaceFgPattern}`。

## 19. export_family_symbols（0.6.0 起，0.7.0 有變更見 §20，唯讀）

目的：取代 §17 的「從匯出圖面反算」。反算的三個問題：①符號帶著參考實例的隱藏線結果（Snowdon 貼回 249 個實例中 38% 吻合 < 0.9，衛浴多畫 8.5%）；②只有一個實例的型反算不到；③翻轉要偷看標準答案（`Mirrored`／`HandFlipped`／`FacingFlipped` 與實際翻轉不一一對應）。本指令直接問 Revit。

### 取得方式（API 查證：Nice3point.Revit.Api.RevitAPI 2024 的 RevitAPI.xml，以及 Revit API 文件）

- 每個視圖內的 `FamilyInstance`（`FilteredElementCollector(doc, viewId).OfClass(typeof(FamilyInstance))`；略過視圖專屬元件〔詳圖項目等〕、註記類別、`SuperComponent != null` 的巢狀子元件〔它們的幾何已在父元件內〕）。
- `fi.get_Geometry(new Options{ View = view, ComputeReferences = false, IncludeNonVisibleObjects = false })`：給了 `View` 才會回傳該視圖專屬的符號線（平面符號、門擺動弧…），細部層級取自視圖。
- 遞迴展開 `GeometryInstance`，**兩條路都跑**並記錄差異：`GetSymbolGeometry()`（族群**本地座標**，主要輸出）與 `GetInstanceGeometry()`（**模型座標**，實際畫在圖上的線，用來驗證）。巢狀 `GeometryInstance` 以其 `GetInstanceGeometry()` 展開（座標落在父層座標系）。只收 `Curve`（`Tessellate()` 離散化；Line／Arc／NurbSpline 都走這條）與 `PolyLine`；`Solid`／`Mesh`／`Point` 只計數（`nestedInstances`）。頂層直接出現的曲線（非 GeometryInstance 內）視為模型座標，以 `GetTotalTransform().Inverse` 反推本地（`src:"direct"`）。
- 線樣式：`Curve.GraphicsStyleId` → `GraphicsStyle`：`GraphicsStyleCategory`（有 `Parent` 則 `Parent.Name`＝類別 `cat`、自身名稱＝子類別 `sub`）、`GraphicsStyleType`（`gsType`）、`Category.GetLineWeight(type)`＝**筆號 `pen`（1–16）**、`Category.LineColor`＝`c`、`Category.GetLinePatternId(type)`＋`LinePatternElement`＝`pat`／`patName`／頂層 `linePatterns`（同 §5 格式）。子類別在視圖 V/G 被隱藏（`View.GetCategoryHidden`）的線預設丟棄並計入 `droppedHiddenLines`（`includeHiddenSubcategories:true` 才保留）；**只對主模型判斷**。
- **拿不到**：逐線的紙面線寬 `w`／`wmm`（`GraphicsStyle` 只有筆號，筆號→毫米沒有 API，見 §15）。符號線沒有 `w`／`wmm`，網頁要靠 `pen` 對照專案線寬表。半色調同 §15。

### 變換、行列式與翻轉

- `origin／basisX／basisY／basisZ`＝`FamilyInstance.GetTotalTransform()`（連結實例已乘 `RevitLinkInstance.GetTotalTransform()`，主模型座標，英呎；資料包輸出換成公尺）。`det`＝`basisX·(basisY×basisZ)`，**&lt; 0 即鏡射**。`giOrigin／giBasis*／giDet`＝`GeometryInstance.Transform`（Revit 實際用來放符號的變換）。
- 平面基底 z 分量不近 0（非直立）的實例略過（`skipped:"nonVertical"`）。
- **`flip` 由兩個 2x2 平面線性部分直接推導**（`SymbolMath.DeriveFlip`）：`C = inv(M_total)·M_gi`，`M = [[bx.x, by.x],[bx.y, by.y]]`；`C` 必須是 ±1 的對角陣：`C₀₀<0`→x、`C₁₁<0`→y、兩者→`xy`，都 &gt;0＝省略。`C` 不是 ±1 對角（含縮放、旋轉差）時 `flipDerived=false`、`flip` 省略，計入 `stats.flipDerivedFailed`。不使用 `Mirrored`／`HandFlipped`／`FacingFlipped`（旗標只當資訊輸出）。貼法與網頁相同：`P = origin.xy + sx·lx·basisX.xy + sy·ly·basisY.xy`。
- **獨立驗證（不用來決定 flip）**：每個實例把自己的符號用 `asIs／x／y／xy` 四種翻轉貼回、與 `GetInstanceGeometry` 的線比對，`flipFits` 逐項吻合度、`flipFitByGeometry`＝最高者；`stats.flipDisagreesWithGeometry`＝推導 flip 與幾何最佳不同的實例數。**兩者不一致代表推導假設不成立，要回頭查。**

### 同型彙整

依 `typeUniqueId` 分組；各實例的本地線集合以 `SymbolMath.Cluster`（端點與頂點 ≤ `tolMm`、容許細分不同）分群，實例最多的群＝該型主符號，`consistency`＝主群實例數／型的實例數（因取的是族群本身幾何而非各實例被遮擋的畫面，預期遠高於 §17 的反算一致率；**未驗證**）。其他群在 `symbols[].variants` 列出（`index／instances／lineCount`），實例的 `variant` 標群編號。只有一個實例的型也有符號。

### 輸出三個檔（`outPath`＝`<dir>/<stem>.json`）

1. `<stem>.json`：完整診斷檔（`schema:"revit-family-symbols-direct"`，英呎）。`symbols[]` 含主符號線；`instances[]` 逐實例：變換、`det`、`flip`／`flipDerived`／`flipFits`、`symbolVsInstance{symbolCurves, instanceCurves, ownFit, maxDevFt, typeFit}`（兩條幾何路的差異與貼回吻合度，`ownFit`＝用自己的符號、`typeFit`＝用該型主符號）、`droppedHiddenLines`、`link`。`stats`：`byCategory`（實例數、`fitGe90`、線數與實例幾何不同者、翻轉者）、`skippedReasons`、`links[]`（連結模型的連結視圖來源與實例數）。
2. `<stem>_symbols.json`：網頁資料包，`schema:"drawing2d-symbols"`、`units:"m"`，`types[]`＝`{typeUniqueId, familyName, typeName, category, instances, consistentInstances, consistency, source:"geometry", lines:[{p, cls:"symbol", kind, cat, sub, gsType, pen, c, pat, patName, src}]}`。與 kunyufixr `SCHEMA.md`「symbols」段相比：沒有 `w／wmm`（拿不到），`cls` 固定 `symbol`。
3. `<stem>_instances.json`：`schema:"drawing2d-symbol-instances"`、`units:"m"`，`instances[]`＝`{uid, id, category, type, origin, basisX／Y／Z, mirrored, facingFlipped, handFlipped, flip, fit, det, variant, source:"geometry", linkUid}`；`fit`＝該型主符號貼回後對實際畫出的線的涵蓋比例（診斷用）。

### 連結模型（**未驗證，啟發式**）

`includeLinks` 預設開。每個視圖內可見的 `RevitLinkInstance`：連結視圖取 `GetLinkOverrides` 的 `LinkedViewId`（`how:"linkOverride"`），沒有就在連結文件找標高（轉到主模型 Z）最接近主視圖 `GenLevel` 的非相依 `FloorPlan`（`how:"heuristic:nearestLevel(...)"`），以該連結視圖當 `Options.View`、並用它收集元件。`Options.View` 給連結文件的視圖是否被接受、連結 `byHostView` 時符號是否與主視圖一致，都要實測；失敗會記在 `stats.links[].error` 而不中斷。連結元件的 `uid` 是連結文件內的 UniqueId，資料包以 `linkUid` 標示來源連結實例。

### 驗收（主線部署後）

`tools/run_family_symbols.ps1 -ViewId <L1 id> -OutDir C:\Temp\drawing2d\sym -Name l1 -FsSymbols C:\Temp\drawing2d\symbols_v2.json`：同一狀態下匯出 `export_view_2d` 與 `export_family_symbols`，跑 `tools/compare_symbols.py`（`--tol-mm 10`）。比較同 uid 的 Revit 匯出線，報各類別（門、衛浴、燈具、設備、家具…）的 **recall／extra／extraAny／lineRecall**，並列 `directFlip`（正式流程）、`directNoFlip`、`fsPeek`（family_symbols.py 反算＋偷看圖面選翻轉）、`fsNoFlip`。成功判準見交付回報。**所有數字未實測。**

## 20. 0.7.0：符號診斷結果、鏡像分群、實體輪廓、Plan Region 探針（2026-12-09）

### 20.1 0.6 實測的多出線診斷（Snowdon A101 L1，view 1350581，tol 10 mm）

方法：`tools/diag_symbols.py`（逐實例貼回「型主符號」，逐線算多出／缺少，依 `cat｜sub｜gsType｜kind` 彙整；疊圖在 `C:\Temp\drawing2d\sym\diag\`，綠＝Revit 匯出、紅＝直接取）。0.6 的數字（門 recall 20%／extra 57%）**不是可見性問題**，由四件互相疊加的事造成：

| # | 原因 | 證據 | 處置 |
|---|---|---|---|
| 1 | **弧線細分不同（量測假象）**：Revit 匯出把弧切成粗折線，直接取的是 `Tessellate()` 較細的弧，兩者差 15–20 mm | 門的弧線 99% 在 20 mm 內，10 mm 內僅 38%；`Plan Swing\|Projection\|Arc` 118 ft 中 73% 被算多出，改 25 mm 後 0.7% | `compare_symbols.py`／`diag_symbols.py` 加 `--arc-tol-mm`（預設 25）；網頁貼弧線時用精確弧即可 |
| 2 | **同型實例的符號互為鏡像**（左右／前後翻轉被烤進 `GetSymbolGeometry` 的本地座標，`GetTotalTransform` 行列式仍 +1，`GeometryInstance.Transform` 與總變換只差 0，翻轉推導得 `none`）：161 個實例中 38 個（23.6%）與型主符號不同群，這些實例貼回 82–97% 都是多出線 | 同群（v0）門 extra 0.6%、衛浴 3.0%、設備 5.8%；不同群（v>0）門 97.5%、衛浴 82.2%；「偷看」最佳翻轉可把 v>0 的平均涵蓋 22.5%→65.6%（38 個中 13 個由翻轉解決、5 個本來就對、7 個是真的不同符號、13 個翻轉後仍 <90%） | 0.7：`SymbolMath.ClusterMirror`（鏡像等價算同一群，輸出 `flip`＝相對群主符號的翻轉，**不看 Revit 圖面、不看旗標**）；真不同的符號各成一群、各一筆 `types[]`（見 20.2）。NUnit 測試 `DrawingExport.Tests/SymbolMathTests.cs`（6 項，連同既有共 35 項全過）；以偷看最佳翻轉估計修後：門 extra 21.8%→2.7%、設備 12.2%→10.9%（衛浴 42.2%→26.7%，其餘是真不同符號，靠分群消除） |
| 3 | **只有曲線、沒有實體**：Revit 匯出的門框／門扇／設備本體的線來自實體的切面與投影，不是曲線。同群門的 Revit 線 378 ft 中 52% 沒有對應的直接線；植栽 91% | 例：門 678093 的門框與門扇矩形只在 Revit 匯出圖面，不在 API 曲線裡 | 0.7 新增選項 `includeSolidFootprints`（20.3，實驗、預設關）。不開時 **recall 的上限就是曲線佔比**：門約 48%、衛浴約 81%、設備約 96%、植栽約 9%（這是「只能由匯出圖面得到」的部分） |
| 4 | **Revit 不畫、API 回傳的線**：植栽（RPC 樹）的原點小十字（0.21 ft，`Planting\|None\|Projection\|Line`）13 個實例 94 ft 中 55% 多出；Revit 匯出裡植栽只有 3D 外框的灰色多邊形 | 疊圖 `Planting_1233135.png` | **原因未能由現有資料判定**：`Options{View}` 只處理「詳細程度」與視圖專屬元件，文件明載不處理視圖範圍；這些十字可能是族群內「平面不顯示」或只在選取時畫。0.7 在診斷檔每條符號線附 `z0／z1／vis／elem`（20.2），下次實跑用它找規則；規則找到前不過濾 |

沒有發現「詳細程度過濾」造成的差異：視圖詳細程度由 `Options{View}` 直接處理，且被 V/G 隱藏的子類別 0 條（`droppedHiddenLines=0`）。`<Hidden Lines>` 子類別的線 Revit 也有畫（extra 0%），不可全丟。

**只用了 887 中 173 個實例的原因**（0.6 stats）：`noCurves` 629（沒有任何曲線，全是實體族群：支撐 230、帷幕牆豎框 87、結構基礎 64、帷幕嵌板 53、結構柱 44、柱 36、結構構架 35…；它們的平面線全來自實體，靠 20.3）；`nonVertical` 85（帷幕牆豎框 49、燈具 12、管件 11、電氣 9…；基底 z 分量非 0，2D 符號貼不出來，屬 3D 投影，不處理）。0.7 把兩者的類別分布輸出在 `stats.skippedByReasonAndCategory`。

### 20.2 export_family_symbols 0.7.0 的輸出變更

- `flip`：現在是「該實例的符號相對**其群主符號**的翻轉」（`x`／`y`／`xy`／省略＝不翻），貼法不變：`P = origin.xy + sx·lx·basisX.xy + sy·ly·basisY.xy`。`GeometryInstance.Transform` 推導的翻轉先吃進本地座標（輸出 `flipGeo` 供診斷，不再用於貼回）。
- `types[]`：每個真正不同的符號群各一筆。群 0 的 `typeUniqueId` 不變；其他群為 `<typeUniqueId>#v<N>`，另有 `baseTypeUniqueId`、`variant`、`instances`（群內實例數）、`typeInstances`（型的總實例數）。實例的 `type` 指向自己群的鍵（診斷檔 `typeKey`），`variant` 為群編號。只認 `typeUniqueId` 的舊讀取端：群 0 照舊，其他群的實例會查到獨立的鍵。`consistency`＝群 0 實例數／型實例數（鏡像算一致，預期比 0.6 高很多；未實測）。
- 診斷檔每條符號線（`symbols[].lines[]`）多 `z0／z1`（曲線在其幾何座標系的 z 範圍）、`vis`（`GeometryObject.Visibility`）、`elem`（`IsElementGeometry`）；選項 `diagCurves:false` 可關。`stats` 多 `mirrorEquivalentInstances`、`skippedByReasonAndCategory`、`viewDetailLevel`、`cutZFt`、`bottomZFt`；`flipDisagreesWithGeometry` 改為「自己的符號以總變換貼回時，最吻合的不是『不翻』」的實例數（0 才正常）。
- 實例診斷多 `solids`（實體數）；開 `includeSolidFootprints` 時另有 `solidFootprints／solidsSkippedByZ／solidErrors`。

### 20.3 includeSolidFootprints（實驗，預設關，**未實機驗證**；0.7.2 起預設只對門＋衛浴開啟，見 §22）

用 `ExtrusionAnalyzer.Create(solid, Plane(z=zmin−1), +Z).GetExtrusionBase()` 取每個實體沿 z 投影的外輪廓（含孔），當成符號線（`kind:"SolidFootprint"`、`src:"solidFootprint"`、`cat` 取實體的 `GraphicsStyle` 類別）。只收 z 範圍與 [視圖下緣, 剖切面] 有交集的實體（被剖或在剖切面以下）。限制：非柱狀實體（越往上越寬）的輪廓與 Revit 的「切面輪廓＋下緣以上投影外緣」不同；實體被遮擋、族群「平面不顯示」（`FamilyElementVisibility.IsShownInTopBottom=false`，只在族群文件讀得到）的實體 API 讀不到，會多出線。所以預設關，驗收時用 `run_family_symbols.ps1 -SolidFootprints` 對照關閉時的 recall／extra 按類別決定要不要開。

### 20.4 probe_plan_regions 與 export_view_2d 的 `probePlanRegions`（0.7.0，**未實機驗證**）

API 直接讀的結果（每次探針回傳 `apiTrial`；2024.3 RevitAPI.xml 查證）：`BuiltInParameter.PLAN_REGION_VIEW_RANGE` 在 A101 L1 的 4 個區域 `get_Parameter` 回 null（0.5 資料 `viewRangeRaw.storage="(no parameter)"`）；`Element.Parameters` 列舉出 `View Range [None]`，值 null；`ParameterTypeId.PlanRegionViewRange` 取法同樣記錄在 `apiTrial`；API 沒有 PlanViewRegion 類別，`PlanViewRange` 只由 `ViewPlan.GetViewRange` 取得（視圖本身）。→ 讀不到，改探針法。

`probe_plan_regions` 參數：`viewId`（平面視圖）、選用 `outPath`（.json，有給就寫完整結果、回傳摘要）、`stepFt`（粗掃間距，預設 0.25）、`fineStepFt`（精修，預設 1/32）、`zMinFt／zMaxFt`（絕對高程，預設視圖標高 −2／+14）、`coarseOnly`、`regionIds`（只探這些區域）。

流程（`PlanRegionProbe.Run`）：
1. 唯讀：收集區域（含被隱藏者）邊界；以視圖內可見模型元件的外框建立占用表，在每個區域「內」找空地（離邊界 ≥ 0.8 ft、探針牆外框不碰既有元件、在裁剪框內），另在**所有區域外**找對照組空地（離區域中心最近者）。
2. `TransactionGroup` 內：牆類別被隱藏就臨時打開；用最薄的基本牆類型，在每個點位放一道 0.4 ft 長、高度＝間距的牆，高度連續堆疊（每個高度一個點位，彼此不重疊）；`Regenerate` 後以 `CustomExporter` 匯出整個視圖一次，依元件 id 取回每道探針牆的線／填充。
3. 判讀：探針牆的線若被 `LineClassifier` 判為 `cut`（或探針中最粗的線寬／有切面填充）＝**被剖**；有線但不是切面＝**投影**；沒有任何線＝**不顯示**。
4. 精修：對粗掃序列中狀態不同的相鄰兩個高度，在其範圍內以 `fineStepFt` 重放探針（先刪粗掃探針騰出點位）。
5. `RollBack` 後再數文件元件總數，`modelElementCount.unchanged` 必須為 true。

判讀規則與能量到的值：探針牆跨過剖切面→切面線，所以 **cut＝被剖探針的 [z0, z1] 中點**；整個在視圖下緣（或視圖深度，兩者對牆表現相同，取較高者）以下→不顯示，所以 **lowestShown＝最低有顯示探針的 [z0, z1]**；剖切面以上的牆不顯示，因此 **量不到 Top**，也**分不出下緣與視圖深度**（結果的 `cannotMeasure` 欄會寫）。對照組（區域外）理論上應得到視圖本身的值（A101 L1：cut −1.916667 ft、下緣＝視圖深度＝−5.916667 ft）；`control.cutMatchesViewRange／lowestMatchesViewRange` 與 `controlMatch`（|Δ|≤0.03 ft）為 false 時，整個探針法不可靠，區域結果僅供參考。已知干擾：被地板擋住的探針（Revit 平面圖對遮擋有隱藏線處理，地板與樓板被排除在占用表外）→ 低於地板頂面的高度可能被誤判為「不顯示」，此時 `lowestShown` 偏高；`confidence` 為 `low` 表示由下往上的狀態序列不是 不顯示→(投影)→剖→不顯示。

`export_view_2d` 加參數 `probePlanRegions:true`（不可與 `viewRange／section` 覆寫併用，會警告略過）：匯出後對該視圖擁有的每個 Plan Region 跑一次探針，把結果寫進 `planRegions[].viewRangeProbed`：`{cutAbsFt, cutIntervalFt[2], lowestShownAbsFt, lowestShownIntervalFt[2], highestShownTopFt, aboveCutShown（0.7.1）, confidence, resolutionFt, cutDeltaFromControlFt, lowestDeltaFromControlFt, differsFromControl, controlMatch, note, method, cannotMeasure}`（英呎絕對高程）。結果同時摘要在 `stats.warnings`（controlMatch、元件數是否不變）。

> **0.7.1 更正**：上面 2.～4. 的「牆探針」「Regenerate」「剖切面以上的牆不顯示、量不到 Top」是 0.7.0 的設計，0.7.0 實機失敗（見 §21.1），已改。現行流程見 §21.1。

## 21. 0.7.1：探針不被錯誤框卡住、門符號缺線診斷、植栽十字過濾（2026-12-09）

### 21.1 probe_plan_regions 的實機失敗與 0.7.1 的修正

**0.7.0 實機結果**（主線 2024-12-09 01:03，Revit 2024 Snowdon，view 1350581）：指令跑了約 10 分鐘後失敗。畫面跳出模態錯誤框「Error – cannot be ignored：Can't make Wall.」（只有 Cancel 可按），按 Cancel 後 log 為 `RegenerationFailedException: Failed to regenerate`（在 `PlaceAndMeasure` 的 `doc.Regenerate()`），`finally` 的 `tg.RollBack()` 有執行，沒有輸出 `probe_l1.json`。Log 時間顯示 01:03:46 → 01:13:45，剛好 10 分鐘，**不是運算了 10 分鐘，而是對話框等人按 Cancel**。

**「Can't make Wall」的原因：未確認。** 手上只有這一則訊息，無法在不開 Revit 的情況下判定。可能性（由大到小，**皆為推測**）：①0.7.0 選的牆類型是「最薄」的基本牆，可能是厚度極小或多層（複合層／掃掠／凹槽）的類型，高度 0.25 ft、長 0.4 ft 的牆算不出幾何；②探針高度太小（精修 1/32 ft）；③探針與既有元件／彼此重疊造成接合失敗。0.7.1 的對策是讓原因可觀察，並且不依賴牆：

| 項目 | 0.7.0 | 0.7.1 |
|---|---|---|
| 錯誤對話框 | 放牆交易沒設失敗處理 → 模態框卡住執行緒 | 每個交易都 `SetFailuresPreprocessor`（警告 `DeleteWarning`；錯誤＝刪掉出錯的元件，刪不掉再試預設解法，最後才回滾該批）＋ `SetClearAfterRollback(true)`＋`SetForcedModalHandling(false)`；不再另呼叫 `Regenerate`（交易 `Commit` 時重生並走失敗處理）。失敗訊息彙整在回傳 `failures.byMessage`（`嚴重度｜訊息文字` → 次數），`failures.probesLostToFailures`＝因失敗而作廢的探針數。**下次實跑看這裡就知道「Can't make Wall」的真正說法** |
| 探針元件 | 牆（最薄的基本牆類型） | **預設 DirectShape**（類別 Generic Models，一個長 0.4 ft、深 0.2 ft、高＝間距的長方體，底面在探針高度）：不經牆型別的複合層／接合運算，也不依附樓層，不會有「Can't make Wall」。`probeKind=auto`：整批放不出來或整批都不顯示就改用牆；`directshape`／`wall` 只用該種。牆探針改選**單層、厚度 0.1–1 ft 中最接近 0.25 ft** 的基本牆類型（`probeKind.wallType` 回傳名稱／厚度／層數） |
| 放置方式 | 一次放全部（每據點 66 個高度同時存在，需要 66 個空地點位） | 分批：每據點每批 `batchPerSite`（預設 12）個高度，量完刪掉再放下一批；點位需求降到 12 個；一批耗時 > 40 秒就自動減半 |
| 時間／數量上限 | 無 | `maxSeconds`（預設 300，10–3600）、`maxProbes`（預設 1000）；每批前檢查，超過就停止放新探針，已量到的部分照樣判讀回傳，`timedOut`／`probeLimitReached`／`unmeasuredProbes` 標明，`warnings` 有說明 |
| 例外 | 任何例外讓整個指令失敗 | 流程例外記進 `warnings`，已量到的部分照樣回傳（RollBack 仍在 `finally`） |
| 單調性判讀 | 序列必須 none→(投影)→剖→none，剖切面以上有顯示就判 `confidence=low` | 允許 none→(投影)→剖→(投影)→none；新增 `aboveCutShown`（剖切面以上有探針被顯示）。**這點修正的是推理錯誤**：Revit 平面圖在剖切面與視圖頂之間的元件是會顯示的（主要範圍＝頂到下緣），0.7.0 假設「牆在剖切面以上不顯示」並不成立；`aboveCutShown=true` 時 `highestShownTopFt` 就是視圖頂（Top）的上界，不再是「量不到 Top」 |

驗證步驟與指令：`docs/verify_0.7.1.md`。**以上全部尚未實機驗證**：DirectShape 在 Generic Models 類別的探針是否被 `export_view_2d` 判成 cut／projection（`LineClassifier` 對該類別的線寬排名、有無切面填充）也未驗證；回傳的 `probeKind.placedByKind`、每個探針的 `element` 與 `status` 可以看出實際情形。

### 21.2 門符號缺線診斷（`tools/diag_symbols.py --only-v0 --plots 3`，sym07＝1a 預設，Snowdon A101 L1）

分類方法：對 variant 0 的 31 個門實例，逐線貼回型主符號，列出 Revit 匯出圖面中「離任何直接線 > 10 mm」的線（`C:\Temp\drawing2d\door_miss.py`，內容＝`diag_symbols` 的貼回邏輯＋依 Revit 線屬性彙整；官方診斷輸出 `diag_symbols.py --only-v0` 的門缺少＝253 ft／53.0%，其中 237.5 ft 為 `unknown|pen2`、15.6 ft 為 `unknown|pen2|線型 36884`）。

| 缺的線（Revit 有、API 曲線沒有） | 量 | 說明 |
|---|---|---|
| 兩點直線段，線寬 0.2032 mm（pen 2，全部是同一種較粗的線寬） | 長度分布：3.00 ft×42、0.41 ft×47、0.10 ft×60、0.17 ft×32、0.48 ft×24、0.15 ft×23、0.85 ft×8、2.74 ft×6… | **門框**（0.10／0.15／0.17／0.41／0.48 ft 的短邊：每個門兩側各一組約 0.48 × 0.17 ft（146 × 51 mm）的小矩形）與**門扇**（3.00／2.74 ft＝門寬的長邊，成對＝門扇厚度的兩條邊）。形狀見 `sym07\diag\Doors_678093.png`（綠＝Revit 有、紅＝API 有：矩形只有綠） |
| 5 點折線，線寬 0.0762 mm（可能是投影線寬）、有／無線型 36884 | 129＋20 ft／51 條 | 開啟弧在 Revit 是只有 5 點的粗折線，與 API 精確弧差 > 10 mm 的部分；官方診斷用 `--arc-tol-mm 25` 豁免弧，所以這組不計入官方的缺少量 |

結論：**門缺的線全部是實體的邊**（門框、門扇——Revit 取實體的剖切輪廓與下方投影輪廓畫出來），**不是**牆開口邊、**不是**子類別可見性問題（`droppedHiddenLines=0`；`Plan Swing`／`Panel`／`<Hidden Lines>` 的 `Line` 與 `Arc` 都已畫出且吻合，門 v0 extra 0.5%）。曲線能涵蓋的上限＝門約 47%。線寬較粗（0.2032 mm）推測是切面線，**未以 `cls` 證實**（Revit 匯出裡這些線 `cls=unknown`）。

**但是 1b（`-SolidFootprints`）的門 recall 沒有上升（46.6% → 46.6%）**，原因在 0.7.0 的實體輪廓程式：A101 L1 的 34 個門，`solids` 共 83 個，但 `solidFootprints=0`、`solidsSkippedByZ=0`、`solidErrors=0`——83 個實體**既沒出輪廓、也沒被 z 過濾、也沒丟例外**。程式路徑上能讓實體「靜默消失」的只有兩處：①`Walk2` 的 `sol.Volume > 1e-9 && sol.Faces.Size > 0` 檢查或 `GetBoundingBox()` 例外被空的 `catch { }` 吞掉（實體根本沒進清單）；②`ExtrusionAnalyzer.GetExtrusionBase()` 回 null 時 `continue`（沒計數）。同一段程式對衛浴（111／199）、設備、柱都有出輪廓，所以不是方法本身的問題，是門的實體有特例（**具體原因未確認**）。0.7.1 的處置（見 §21.2.1）：不再靜默，逐實體記診斷；放寬收下條件；加平面面備案。

#### 21.2.1 0.7.1 的實體輪廓變更（`includeSolidFootprints:true` 時）

- `Walk2`：只要面數 > 0 就收下（體積 ≤ 0 的開殼實體也收）；`GetBoundingBox()` 失敗改由 `Edges` 端點算 z 範圍；不能算 z 範圍才拒絕（`solidRejected`）。每個實體在實例診斷的 `solidDiag[]` 留一行（最多 8 行）：`vol= faces= edges= direct= accepted= err=`。
- `AddSolidFootprints`：`ExtrusionAnalyzer` 丟例外或回 null（`solidFaceNull`）→ 改取實體**朝下（沒有則朝上）的水平平面面**的邊界迴圈當輪廓（`solidFallback` 計數）；兩者都沒有才放棄。
- 新增 `stats.solidsRejected／solidsFaceNull／solidFallbackFootprints`；實例診斷新增 `solidRejected／solidFaceNull／solidFallback／solidDiag`。
- **下次實跑 1b 後**：看 `l1_direct.json` 中 Doors 的 `solidDiag`（例如 `vol=0 faces=6` 表示體積為 0 的開殼實體）與 `solidFallback`，再看門 recall 是否上升；若 `accepted=false` 或 `err=` 有字就是原因。門框／門扇是 pen 2 的切面線（0.2 mm），輪廓若來自 `Solid` 的 `GraphicsStyleId` 可能解析不到門的子類別（顯示 `(none)`），這只影響 `cat／sub`，不影響位置。

### 21.3 植栽十字的規則與過濾

資料（`C:\Temp\drawing2d\sym07\l1_direct.json`，13 個植栽實例）：

| 實例原點 z（ft，絕對） | 與剖切面（−1.917）關係 | 十字線本地 z | 十字 Revit 有沒有畫 |
|---|---|---|---|
| −0.79（6 棵） | **高於**剖切面 | 1.83、3.75 | **沒有**（171 條線共 163.6 ft，其中 94.3 ft 離任何 Revit 線 > 10 mm＝多出；其餘與 Revit 畫的 3D 外框多邊形碰巧重合） |
| −5.25、−4.42（7 棵，在地面層） | **低於**剖切面 | 18.0 | **有**（16 條，extra 0.0 ft） |

所有植栽線 `vis=Visible`、`elem=true`、`z0==z1`（水平線）、`src=symbolGeometry`——這些欄位**無法區分**畫與不畫（其他類別的同條件線 Revit 有畫：衛浴本地 z 3.66、abs 0.2，高於剖切面 2.1 ft，Revit 有畫，extra 0%）。所以不是「線高於剖切面就不畫」這種逐線規則，而是**整個元件**的規則：原點高於剖切面的植栽，Revit 只畫它的 3D 外框多邊形（實體／網格），不畫族群內的模型線十字；原點在剖切面以下的，連高到 abs 12.75 ft（遠高於視圖頂 1.58 ft）的十字都畫（元件被剖切時，它的模型線全部算平面表示）。

0.7.1：`SymbolExportOptions.DropAboveCutCategories`（參數 `dropAboveCutCategories`，BuiltInCategory 名陣列）預設 `["OST_Planting"]`：實例原點 z > 剖切面 z 的植栽，**整個略過**（`skipped="aboveCutModelLines"`，列入 `stats.skippedByReasonAndCategory`），讓網頁沿用 Revit 匯出的 3D 外框。套用後預期：植栽 extra 96 ft → 約 0 ft（6 棵的十字全部拿掉）。**限制**：①單一範例（13 棵）驗證的經驗規則；②門的平面開啟弧原點 z 也常高於剖切面（z 0.0），Revit 有畫，所以**不能對所有類別套用**，預設只含植栽；③其他類別若發現同樣現象，把 BuiltInCategory 名加進參數即可，不必改程式。

### 21.4 其他

- 版本 0.7.1：`ping.version`、`export_view_2d` 的 `exporter`。
- `export_family_symbols`：新增 `dropAboveCutCategories`；`options` 回傳該值。

## 22. 0.7.2：分類別實體輪廓、門的剖切面薄片、Plan Region 範圍、探針失敗訊息與判讀（2026-12-09）

### 22.1 0.7.1 實機結果（Revit 2024 Snowdon A101 L1，view 1350581，2026-12-09 01:40，tol 10 mm／arc 25 mm）

| 版本 | 門 recall／extra | 衛浴 | 全部 |
|---|---|---|---|
| 0.7.1 預設（無實體輪廓） | 46.6／0.4 | 82.7／1.4 | 62.3／3.2 |
| 0.7.1 `-SolidFootprints`（全類別） | 71.5／0.3 | 87.4／1.5 | 18.7／15.7（混入柱、Structural Columns、Site、Hardscape、Mullions 的實體輪廓） |

→ 實體輪廓對門與衛浴有效，對其他類別有害：0.7.2 改成**分類別**（22.2）。

### 22.2 參數

- `solidFootprintCategories`：BuiltInCategory 名陣列，**預設 `["OST_Doors","OST_PlumbingFixtures"]`**，只對這些類別的實例加實體輪廓。也接受字串 `"all"`（全部類別）、`"default"`（門＋衛浴）；空陣列＝全關。
- `includeSolidFootprints`：0.7.2 起**預設 true**（但被上一項限制到門＋衛浴）。`false`＝全關（=0.7.1 的預設行為，基準對照用）；`true` 且沒給 `solidFootprintCategories`＝全部類別（=0.7.1 `-SolidFootprints` 的舊行為）。
- `planRegionRanges`：`[{id, cutFt, bottomFt}]`（絕對高程，英呎；也接受欄名 `cut`／`bottom`），通常取自 `probe_plan_regions` 的 `regions[].bestGuess`。實例原點落在該 Plan Region 邊界內（偶奇規則，取第一個命中者）時，實體輪廓的 z 篩選用該區域的剖切面與下緣，而不是主視圖的。API 讀不到區域的 View Range（§20.4），所以由呼叫端提供。**只影響實體輪廓的 z 篩選**，不改曲線線條與植栽過濾（`dropAboveCutCategories` 仍用主視圖剖切面）。
- 輸出：實例多 `region`（套用了哪個區域範圍）；`stats.regionRangesApplied`（每區域的套用實例數）、`stats.regionRangeNotes`；`options` 回傳 `solidFootprintCategories`、`planRegionRanges`。

### 22.3 門還缺的 28%：診斷與修正（`tools/diag_symbols.py --only-v0` ＋ sym071s 的 `l1_direct.json`）

資料（34 個門；`solidDiag` 與 `solidsSkippedByZ`）：

| 實體組合 | 門數 | 說明 |
|---|---|---|
| 3 個實體：[面 1／邊 8 的片][面 1／邊 4 的片][空殼，面 0] | 21 | `solidFootprints=1`（取自備案的平面面）、`solidsSkippedByZ=1`：**每個門都剛好有 1 片被 z 篩掉** |
| 2 個實體：[面 1／邊 4 的片][空殼] | 5 | `solidFootprints=0`、`solidsSkippedByZ=1`：唯一的片被篩掉 |
| 1 個實體：空殼（面 0） | 6 | 沒有可取的實體（剩下缺的是弧線） |
| 4 個實體：邊 12／8／2 的三片＋空殼 | 1 | 三片全被篩掉（門 1506352） |

所有實體都是**薄片**（`vol=0 faces=1`，z 厚度 0），不是體積；0.7.1 的「面數＞0 就收」讓它們進了清單，卻在 `AddSolidFootprints` 的 z 判斷被砍：`if (zlo >= cutZ - 1e-6 || zhi <= botZ + 1e-6) continue;`。兩個原因（**推論，未以 Revit 內部資料證實**）：

1. **薄片正好落在剖切面上。** 門的切面輪廓片（門框兩側 0.48×0.17 ft 的小矩形、門扇）是 Revit 在剖切面高度切出的輪廓，本地 z＝剖切高度（標準 4 ft）。主視圖的門在 −5.9167、剖切面 −1.9167，片的絕對 z＝−1.9167，與 `cutZ` 完全相等，被 `zlo >= cutZ − 1e-6` 砍掉（含邊界的判斷才對：Revit 把剖切面上的東西畫成切面線）。證據：每個門都剛好 1 片被 z 篩掉、被篩掉的是 8 邊／4 邊的片（＝缺的門框小矩形／門扇矩形）；缺的線全是 pen 2（0.2032 mm＝切面線寬，§21.2）。
2. **門在 Plan Region 內，用錯了視圖範圍。** 多數門的原點 z（−5.92、−3.46、−2.46、0.00）對上探針量到的區域下緣（A101 L1：1350591 下緣 0.0／剖切 4.0；1350595、1606960 下緣 −3.4583／剖切 0.5417；1607076 下緣 −2.4583／剖切 5.5417）。這些門的片在主視圖範圍（−5.9167～−1.9167）以外（例如 z＝−3.46 的門，片若在本地 z＝4 就是 +0.5417），整批被篩掉。逐線缺口最多的就是這些門（以 10 mm 容差算，含弧線細分差：z＝−3.46 的 11 個門缺 56 ft、z＝−2.46 的 1506352 缺 55 ft）。

0.7.2 修正：

- 薄片（z 厚度 ≤ 0.01 ft）的 z 判斷改為**含邊界**（容差 0.02 ft）：`aboveCut = zlo > cutZ + 0.02`、`belowBottom = zhi < botZ − 0.02`；厚實體維持原本的嚴格判斷。
- `planRegionRanges`（22.2）：門在區域內就用區域的剖切面與下緣。**沒給 `planRegionRanges` 時，區域內的門仍被主視圖範圍篩掉**（見驗收 2.1 的必要輸入）。
- 薄片直接取水平平面面的邊界（`via=planar`），不再先讓 `ExtrusionAnalyzer` 丟例外；每個實體在 `solidDiag` 多一行 `z=… cut=… bot=… region=… skip=aboveCut|belowBottom｜via=planar|analyzer|none loops=N`。

預期（**未實測**）：離線估算（`C:\Temp\drawing2d\door_potential.py`，把 sym071s 的 Revit 門線逐線對照直接線）——若所有「直線」缺口都補回，門 recall 上限約 **91.6%**（現況 68.6%，用逐線長度算，與 compare 的 71.5% 口徑略有差）；剩下約 42.7 ft 是 5 點以上的折線（22／23 點的外框，全在 1506352；其餘是弧線細分差異），1506352 的外框很可能也是它的 12／8 邊片，但不確定。所以門 90% 的目標**只有在每個片都被收下時才剛好達到**，沒有餘裕；extra 預期仍 ≈ 0.3%（輪廓與 Revit 線重合，0.7.1 已驗證 0.3%）。

### 22.4 探針：失敗訊息、controlMatch、區間輸出

**牆探針的失敗訊息為何是空的。** 0.7.1 的牆探針 320 支有 176 支失敗，`failures.byMessage` 空、`transactionsRolledBack=0`：放置交易 `Commit` 回傳 `RolledBack`，但 `IFailuresPreprocessor` 一次都沒被呼叫（計數器都是 0）。**原因未確認**；最可能是 `SetFailureHandlingOptions` 在 `Transaction.Start()` **之後**才呼叫沒生效（或丟了例外而被 `Log.Error` 吞掉，沒回報）。0.7.2：

- 先設失敗處理選項、**再** `Start()`（官方範例的順序）；先設失敗才在 Start 後補設一次；例外記進 `failures.setupErrors`。
- 另外訂閱 `Application.FailuresProcessing` 事件（只記錄，不改處理結果；探針流程前後訂閱／取消），訊息記進另一組計數；`failures.byMessage` 取兩條路徑各 key 較大者；`failures.preprocessorCalls`／`failures.eventCalls` 分別是兩條路徑被呼叫的次數（兩者皆 0 而交易仍 RolledBack ＝ 失敗不是經失敗處理系統產生的，看 `warnings`）。
- 交易未提交時，探針的 `error` 與 `warnings` 直接附上最近收到的失敗訊息文字（`放置交易未提交（RolledBack）：Error｜…`）。

**controlMatch 判讀。** 0.7.1 實機的對照組（DirectShape）逐探針狀態只有 `none`／`shown`，沒有 `cut`：探針全落在剖切面的一側（粗掃格 −2.1667～−1.9167 顯示、−1.9167～−1.6667 不顯示，剖切面剛好在格線上；精修只在狀態改變處加細），單一線寬時 `LineClassifier` 分不出切／投，所以 `cutAbsFt=null`、`controlMatch=false`。這是判讀問題，不是模型問題：對照組在 −5.9167（下緣）起顯示、到 −1.9167（＝視圖剖切面）止，與 View Range 吻合。0.7.2：沒有 `cut` 探針時，**剖切面∈（最高有顯示探針的 z0，z1]**（探針有一部分在剖切面以下就顯示、完全在剖切面以上就不顯示），取最高的、最細的有顯示探針（`cutFromShown=true`）；`controlMatch`＝視圖剖切面落在對照組剖切面區間 ±0.02 ft 內。有 `cut` 探針的據點（各區域）判讀不變。

**輸出（`regions[<id>]` 與 `control`）新增：** `cutFt`＝`[lo, hi]`、`bottomFt`＝`[lo, hi]`（絕對高程，英呎；下緣∈（最後一個不顯示探針的頂，最低顯示探針的頂]；探針只要有一部分落在 [下緣, 剖切面] 內就顯示）、`bestGuess{cutFt, bottomFt, basis}`＝區間內最「整」的值（依序試 1 ft、1/2 ft、1/4 ft、1 吋、1/2 吋、1/8 吋的倍數，第一個落在區間內者）、`cutFromShown`。以 0.7.1 的 `probe_l1.json` 離線重算（`C:\Temp\drawing2d\sim_derive.py`）：

| 區域 | cutFt | bottomFt | bestGuess（剖切／下緣） |
|---|---|---|---|
| 對照組 | [−1.9479, −1.9167] | [−5.9167, −5.8542] | −1.9167（區間含視圖剖切面 −1.9167，controlMatch＝true）／−5.9167 |
| 1350591 | [3.9896, 4.0208] | [−0.0104, 0.0208] | 4.0／0.0 |
| 1350595、1606960 | [0.5208, 0.5521] | [−3.4792, −3.4167] | 0.5417／−3.4583 |
| 1607076 | [5.5208, 5.5521] | [−2.4792, −2.4167] | 5.5417／−2.4583 |

與主線 0.7.1 整理的 `probe_l1_summary.json` 的 bestGuess 一致。`bestGuess` 是「區間內最整的值」，**不是量測值**（區間寬 1/32 ft，已是探針解析度）；`planRegionRanges` 只要在 ±0.02 ft 內就夠用。

### 22.5 版本與工具

- 版本 0.7.2：`ping.version`、`exporter`。`tools/run_probe.ps1` 檢查 0.7.2、印出 `failures` 兩條路徑計數與各區域 `cutFt／bottomFt／bestGuess`；`tools/run_family_symbols.ps1` 新增 `-NoSolidFootprints`、`-SolidFootprintCategories`、`-ProbeJson`（讀探針輸出→ `planRegionRanges`），`-SolidFootprints` 維持「全類別」。
- **以上全部尚未實機驗證**（薄片落在剖切面的推論、區域範圍的套用、失敗事件是否收得到訊息、`bestGuess` 取整）。

## 23. 0.7.3：剖面覆寫改用 CreateSection、門框薄片補回、探針收尾保護（2026-12-09）

### 23.1 0.7.2 實機結果（Revit 2024 Snowdon A101 L1，2026-12-09 02:02）

- 探針（`probe_l1_v072.json`）：`controlMatch=true`，四個區域 `confidence=high`，`failures.preprocessorCalls=21`、`byMessage` 空、`probesLostToFailures=0`。
- 符號（`sym072`，帶 `-ProbeJson`）：全部 68.9／2.9、門 76.3／0.3（目標 ≥ 90）、衛浴 94.4／1.4。
- 網頁端 D2b 參數矩陣：`export_view_2d` 的 `section.originMm`／`section.viewDir` 在 Section 視圖（Longitudinal Section，view 677684）**不生效**——回傳的 `sectionBox.origin／viewDir` 與元件數都與原視圖相同（`farClipOffsetMm` 則生效，因為它走 `VIEWER_BOUND_OFFSET_FAR` 參數）。

### 23.2 剖面覆寫無效的原因與 0.7.3 作法

`ApplySection`（0.4～0.7.2）複製視圖後改 `View.CropBox.Transform`。官方說明（`View.CropBox` 備註）：「the Transform of the input BoundingBoxXYZ is ignored. Only Max and Min members of the input BoundingBoxXYZ are used」——Revit 只吃 Min／Max（改的是裁切範圍與遠裁面），**Transform（原點、方向）永遠忽略**。這是 API 設計，不是 bug。

0.7.3 改用 `ViewSection.CreateSection(doc, viewFamilyTypeId, BoundingBoxXYZ)`：新建一個暫存剖面，`BoundingBoxXYZ.Transform`（原點與 BasisX/Y/Z）與 Min／Max 都由我們指定；整個流程仍在 `TransactionGroup` 內，匯出後 `RollBack`（暫存視圖與剖面記號都不留）。

流程（`ViewExporter.Export` → `ViewOverrides.CreateSectionTemp`）：

1. 讀來源視圖的 `CropBox`（Transform＋Min／Max）。約定（與 `ReadSection` 相同，實機 677684 驗證：`right=(1,0,0)`、`up=(0,0,1)`、`viewDir=(0,−1,0)`，right × up = viewDir）：BasisX＝畫面右、BasisY＝畫面上、BasisZ＝`ViewDirection`（朝向觀看者）；局部 Z 往觀看者為正，遠裁面在 `Min.Z`（負值）、近面在 `Max.Z`（通常 0）。
2. `SectionMath.Plan`（純函式，有單元測試）依 `section` 參數算新的 Transform 與 Min／Max：
   - `originMm`：新的 `Transform.Origin`（絕對座標，公釐）。沿視向平移＝原 origin ± k·viewDir。**局部 Min／Max 不變**，所以裁切框與遠裁深度跟著原點一起移動。
   - `viewDir`：新的 BasisZ（不必單位長）。`up` 沿用原值，`right = up × dir`（右手系），`up = dir × right`。方向有變時，裁切框的**世界橫向位置保留**（原本框中心在世界的位置不動，重算局部中心；反向時左右鏡射），`Reoriented=true`。
   - `widthMm`／`heightMm`：裁切框寬高（置中於目前中心）。
   - `farClipOffsetMm`：遠裁深度（從原點平面往遠處，`Min.Z = −深度`）。
3. 建 `BoundingBoxXYZ`（`MinEnabled／MaxEnabled` 全 true），類型用來源視圖的 `ViewFamilyType`；來源不是 Section 家族（立面、詳圖）時改用第一個 Section 類型（`sectionOverride.typeFallback=true`，不是同一種視圖，結果僅供參考）。`CreateSection` 結果：裁切啟用、遠裁啟用。
4. 複製來源視圖屬性（各步驟獨立 try，失敗記進 `sectionOverride.notes`）：視圖樣板（掛同一個樣板）→ `ApplyViewTemplateParameters(來源視圖)`（一次套用 V/G 覆寫、詳細程度、可見性設定等不受樣板控制的參數）→ `DetailLevel／DisplayStyle／Scale` → `VIEW_PHASE／VIEW_PHASE_FILTER` → 「在視圖中隱藏」的元件（掃描全文件 `Element.IsHidden(來源視圖)`，時間上限 30 秒，類別整個隱藏者略過，`HideElements`）。
5. 遠裁模式：沿用來源的 `VIEWER_BOUND_FAR_CLIPPING`（0＝No clip、1＝Clip with line、2＝Clip without line；`BackClippingParam` 列舉）；來源是 No clip 而要求了 `farClipOffsetMm` 時改為 Clip with line（記在 `notes`）；`farClipMode` 參數可明確指定。
6. `Regenerate` 後讀回暫存視圖的 `CropBox`，與要求值比對（`FinishSectionReport`）。

**不會複製**：屬於來源視圖的註解（尺寸、文字、標記、詳圖線——與 0.7.2 的 `Duplicate` 路徑相同，`Duplicate` 預設也不含）、暫時隱藏／隔離狀態、視圖專屬的剖面線顯示。**未驗證**：`ApplyViewTemplateParameters` 對「非樣板」的來源視圖是否真的套用 V/G 覆寫（官方說明寫「It does not have to be a valid template」）；所以驗收以**元件數／線數與原視圖在「不覆寫」時比對**為準（verify_0.7.3.md 第 2 節的基準測試）。

### 23.3 回傳（`export_view_2d` 回應與輸出 JSON 的 `view.sectionOverride`）

```
sectionOverride: {
  mode: "createSection", viewFamilyTypeUsed, typeFallback,
  requested: "<section 參數原文>",
  originMatches, viewDirMatches, farClipMatches,            // 與要求值吻合（容差：近面位置 0.5 mm、viewDir 內積 ≥ 0.99999、遠裁 0.5 mm）
  originDeltaMm,                 // 實際近面與「預期近面」沿預期視向的距離（預期＝要求的 originMm 或來源 origin，加上來源 Max.Z）
  viewDirDot,                    // 實際 viewDir 與預期 viewDir 的內積（1＝同向、−1＝反向）
  shiftAlongSourceViewDirFt,     // 實際近面中心相對來源近面中心，沿來源 viewDir 的位移（英呎）；要求平移 ±10 ft 時應為 ±10
  farClipDepthFt, farClipDepthRequestedFt,
  templateApplied, hiddenElementsCopied, hiddenElementsScanned, hiddenScanTimedOut,
  source: {sectionBox}, applied: {sectionBox},  // 來源與暫存視圖讀回的 CropBox（origin/right/up/viewDir/min/max/farClip）
  notes: [...]
}
```
`view.sectionBox`（既有欄位）＝暫存視圖讀回的剖面框。`overrideLog` 多 `section.plan …`（算出的原點／視向／Min.Z／Max.Z，英呎）、`section.CreateSection 成功 id=…`、`section.viewTemplate=…`、`section.hiddenElements=複製數/總數`。

### 23.4 門符號再補：剖切面以上的薄片是「跨剖切面柱體」的頂面（門框）

0.7.2 實機門 recall 76.3%。逐實例重算（`sym072`，`diag_symbols.py --only-v0` 同口徑；34 個門）：

| 項目 | 數量 | 說明 |
|---|---|---|
| 缺線總長 | 113.0 ft／478.0 ft（23.6%） | 其中**兩點直線 ≈ 80 ft**、5 點以上折線 31.8 ft（全在 1506352：22／23／13 點的折線，各 2 條） |
| `skip=aboveCut` 的薄片 | 25 片（Doors），全是門 | 片高於實例原點 7.17–8.33 ft、實例原點低於剖切面 3.75–4.0 ft（Plan Region 內的門以區域的剖切面計，同樣成立）。8 邊片＝門框兩側的小矩形；12／8／2 邊片（1506352）；1337960 的 4 邊片＝8.0 × 0.25 ft 長條 |
| 缺線的形狀 | 全是這些薄片外框的邊 | 例如 742829：Revit 的門框 0.17 × 0.48 ft 兩個小矩形（局部座標 x=±1.75…±1.92、y=−0.02…0.46）正是 z＝2.417 的 8 邊片；門扇矩形（x=1.6…1.75）是已收下的 z＝−5.833 的 4 邊片；開啟弧在 Revit 是 5 點折線，已在 `--arc-tol-mm 25` 豁免內 |

**原因（推論，離線資料佐證，未用 Revit 內部資料證實）**：薄片是垂直柱體（門框、門扇）的頂面或底面。底在剖切面以下、頂面在剖切面以上的柱體，Revit 畫的是**柱體在剖切面的切面輪廓**，等於頂面輪廓；0.7.2 的 z 判斷把「片在剖切面以上」整片丟掉，所以門框消失。門扇片剛好在剖切面以下（片＝底面），才有收下。

**0.7.3 規則**（`ProbeMath.SheetSpansCut`）：薄片（z 厚度 ≤ 0.01 ft）在剖切面以上時，若**實例原點 ≤ 剖切面（+0.02 ft）且片比原點高不超過 12 ft**，視為跨剖切面柱體的頂面，**收下**（`solidDiag` 該行多 `spanCut=origin<z>`）；厚實體不適用。A101 L1 的衛浴只有厚實體被 `aboveCut`／`belowBottom` 篩掉（5＋4 個），不受影響。

**預期（離線估算，未實測）**：若所有兩點直線缺口補回，門缺線 113.0 → 約 31.8 ft（全是 1506352 的 22／23／13 點折線），門 recall 約 **93%**。**上限與不確定處**：①1506352 的 7.2／7.8 ft 22／23 點折線與 0.9 ft 13 點折線（各 2 條，其中 2 條有線型 36884）不在符號曲線也不在薄片裡，原因未確認——該門型沒有弧線符號，可能是 Revit 把弧／樣條展成多點折線，也可能是別的幾何；②薄片外框是否與 Revit 線在 10 mm 內一致，要實跑才知道；③若有「頂在剖切面以上但底也在剖切面以上」的門（例如門檻抬高或上方的氣窗），規則會誤收——A101 L1 沒有這種實例，其他專案請看 `extra`。

### 23.5 探針收尾保護（0.7.2 審查建議）

- `tg.RollBack()` 丟例外時**重試一次**（間隔 200 ms）；仍失敗＝探針元件可能留在文件裡。
- 回傳 `ok`＝「模型元件數沒變（`modelElementCount.unchanged`）且 `rolledBack`」，否則 `ok=false`、`error` 說明；`probe_plan_regions` 指令此時回 `Success=false`（`Error` 帶原因，`Data` 仍附完整結果供診斷）；`export_view_2d` 的 `probePlanRegions` 則在 `warnings` 加一行。

### 23.6 純函式與單元測試

抽到 `src/Core/ProbeMath.cs`（`Snap`、`ControlMatch`、`PointInLoops`／`FindRegionIndex`、`ClassifyZ`、`SheetSpansCut`）與 `src/Core/SectionMath.cs`（`Plan`），`PlanRegionProbe`／`SymbolExporter` 改呼叫它們（行為不變，`FindRegion`／`Snap`／controlMatch／薄片 z 判斷的邏輯逐字搬移）。`DrawingExport.Tests/ProbeMathTests.cs` 30 項（含 0.7.2 實機的區間與 bestGuess、反向與平移的右手系檢查）；全部 65 項通過。

### 23.7 版本與工具

版本 0.7.3：`ping.version`、`exporter`；`tools/run_probe.ps1` 檢查 0.7.3。**以上全部尚未實機驗證**（`CreateSection` 在 Longitudinal Section 的行為、屬性複製是否讓元件數與原視圖一致、門框薄片的線是否與 Revit 吻合）。

## 24. 0.7.4：CreateSection 輸入約定修正、V/G 核對、植栽樹冠資訊（2026-12-09）

### 24.1 0.7.3 實機結果與原因（Revit 2024 Snowdon，視圖 677684 Longitudinal Section，主線 02:30）

來源剖面框：origin(ft) (−26.422714, 5.75, 22.708333)、right (1,0,0)、up (0,0,1)、viewDir (0,−1,0)、min (−88.743953, −42.791667, −49.933562)、max (96.839381, 51.625, 0)；世界體積＝x∈[−115.17, 70.42]、y∈[5.75, 55.68]、z∈[−20.08, 74.33]，近面（切面）在 y＝5.75。

| 案 | 0.7.3 輸入 | 0.7.3 讀回（`applied`） |
|---|---|---|
| id | right (1,0,0)、BasisZ (0,−1,0)、z∈[−49.93, 0]、原點＝來源 | origin (70.4167, 55.6836, −20.0833)、**right (−1,0,0)、viewDir (0,+1,0)**、min (0,0,−49.93)、max (185.58, 94.42, 0) |
| flip | right (−1,0,0)、BasisZ (0,+1,0) | origin (−115.17, −44.18, −20.08)、right (+1,0,0)、viewDir (0,−1,0) |
| far | 同 id、z∈[−15, 0] | origin y＝20.75、right (−1,0,0)、viewDir (0,+1,0)、min.z＝−15 |

**歸納（四案數字全部吻合，離線推得）**：
1. 世界體積保留：id 讀回的 x∈[70.42−185.58, 70.42]、y∈[55.68−49.93, 55.68]、z∈[−20.08, 74.33] 與來源相同；flip、far 也相同（y 範圍 [−44.18, 5.75]、[5.75, 20.75]）。
2. 方向反向：讀回的 (BasisX, BasisY, BasisZ) ＝ (−輸入 BasisX, 輸入 BasisY, −輸入 BasisZ)。也就是 **CreateSection 把輸入的 BasisZ 當成「看向的方向」（遠離觀看者）**，而 `View.CropBox`（讀回）的 BasisZ 是 `ViewDirection`（朝向觀看者）。0.7.3 把「讀回約定」直接當輸入，所以整個框繞向上軸轉了 180°：看向相反、近面變成原本的遠裁面（原點落在 y＝55.68 ＝遠裁深度 49.93 之外）、切面線也跑到另一端。
3. 讀回原點是近面左下角（局部 Min＝(0,0,−深度)、Max＝(寬,高,0)），不是輸入的原點——讀回的原點只能用來比「沿視向的近面位置」，不能比橫向位置（0.7.3 的 `originMatches／shiftAlongSourceViewDirFt` 只比沿視向，所以不受影響）。
4. 與官方範例一致：常見的 CreateSection 範例是 `BasisZ＝BasisX × BasisY`、`Min.Z＝0`、`Max.Z＝深度`（體積在 +BasisZ 側＝看向的方向）。

### 24.2 修正：`SectionMath.ToCreateSectionInput`

期望讀回 (右, 上, ViewDir)、局部 Min／Max 為 `Plan` 的結果，輸入改給：
- BasisX＝−右、BasisY＝上、BasisZ＝−ViewDir（右手系：(−右)×上＝−ViewDir）；原點不變；
- 局部範圍：X∈[−MaxX, −MinX]、Y 不變、Z∈[−MaxZ, −MinZ]（遠裁深度 d 時 Z∈[0, d]）。
世界體積與原本要求的相同，只是把「看向」寫對。純函式、`SectionInputCanopyTests` 用上表實機數字建模型（輸入 (X,Y,Z)→讀回 (−X,Y,−Z)、原點在近面左下角）驗證：舊輸入重現 0.7.3 的讀回（origin (70.4167, 55.6836, −20.0833)、right (−1,0,0)、viewDir (0,1,0)）；新輸入在 id／shiftP／shiftM／flip／far／斜向下讀回都等於 `Plan`（視向內積 1、沿視向近面位移 0／±10、flip 時 viewDir＝−來源、遠裁深度 15）。

**自我檢查（`CreateSectionTemp`）**：`CreateSection` 後立即讀回 CropBox，視向內積 < 0.99999 或近面（沿視向）與預期差 > 0.01 ft 時，刪掉暫存剖面、改用 0.7.3 的未轉換輸入重建一次；兩種輸入都不吻合就保留轉換後的結果並在 `sectionOverride.notes` 說明。**這個約定只有一個視圖（677684）、一個 Revit 版本（2024）的實機根據**；其他視圖類型（立面、詳圖）、其他版本未驗證。

`sectionOverride.notes` 的「Far Clipping 參數唯讀」說明改為只在暫存值與預期不同時才寫（0.7.3 的 id 案兩邊都是 2，那行是多餘的）。

### 24.3 屬性複製：id 案少畫的是什麼

0.7.3 id（反向）vs plain：元件 5277／5274（Planting、Toposolid、Site、Views 各多 1、Levels 少 2）、`view` 內的 scale／displayStyle（HLR）等欄位相同（只有 `usedTempView` 不同），`links[].elementCount` 的差異（例如 4→2）來自視向不同；線數 27899／46956。逐類別（線數 plain → id）：Planting 20594 → 8460、Furniture 4969 → 1751、Lighting Fixtures 3870 → 922、**Structural Framing 2160 → 0**、Floors 994 → 85、Generic Models 1333 → 432、Toposolid 706 → 37、Walls 7408 → 6836、Roofs 112 → 0、Parking 100 → 0；`linesByClass.cut` 548 → 36（切面線幾乎消失）。

**判讀（推論，未用實機驗證）**：這個形態（切面線消失、遠處的梁／屋頂／停車全部無線、元件數不變、`view` 屬性相同）符合「從遠裁面那側往回看」：切面平面換到 y＝55.68 的另一端，原本被切到的梁／屋頂不再被切，從背面看過去又被前面的牆遮掉（HLR），所以**多數差異是方向反向造成，不是屬性沒複製**。能不能把屬性複製的缺口與方向分開，要等 0.7.4 實機 id 案（方向已正確）：元件數與線數與 plain 差 ≤ 2% 才算複製完整。

為了在實機出現缺口時能直接看到原因並補上，0.7.4 在 `CopyViewProperties` 新增 **V/G 核對與補洞**（`RepairVisibilityGraphics`）：逐類別（含子類別，模型＋註解）比對來源與暫存視圖的 Hide 狀態與 `OverrideGraphicSettings`（線寬、半色調、透明度、線型、顏色、前景圖樣、詳細程度），逐過濾器比對存在、可見性與覆寫；不一致者把來源值寫進暫存視圖，數量記進 `overrideLog`（`section.vgCheck categories=… hiddenDiff=… overrideDiff=… filterMissing=… filterDiff=… repaired=… failed=…`），有不一致時也寫進 `sectionOverride.notes`。實機若 `vgCheck` 全為 0 而 id 案仍與 plain 差 > 2%，缺口在別處（連結模型顯示設定、視圖專屬的剖面線顯示、Underlay 等），再用 `notes` 查。

**「Duplicate 原視圖後移動剖面記號」的作法沒有測**：離線無法驗證 `ElementTransformUtils.MoveElement`／`RotateElement` 對 ViewSection 的行為，也不能動 Revit，所以 0.7.4 維持 CreateSection＋屬性複製，不把未驗證的路徑放進程式。若 0.7.4 的 id 案仍有缺口，下一步才實驗 Duplicate＋移動（只有「位置平移」可行，方向反轉要旋轉記號，風險更高）。

### 24.4 植栽樹冠資訊（`canopy`）

目的：網頁自己合成樹冠圓，不再取自 Revit 答案圖面。`export_view_2d` 的 `elements[]`（類別 `OST_Planting`，含 RPC）與 `export_family_symbols` 的 `instances[]`（含被 `skipped=aboveCutModelLines` 略過者，此時多 `family／typeName／origin`）各多一個 `canopy` 物件：

```
canopy: {
  bbox3d: [minX,minY,minZ,maxX,maxY,maxZ],   // 主模型座標英呎（Element.get_BoundingBox(null)；連結元件已轉回主模型座標）
  bboxSizeFt: [dx,dy,dz], bboxCenterXy: [cx,cy],
  family, type,                               // 族群名、類型名
  params: [ { name, scope: "instance"|"type", dataType, isLength, valueFt, value, display } ],
  note?                                       // 讀不到外框／沒有樹冠類參數時的說明
}
```
`params` 只含名稱像樹冠／直徑的有值參數（不分大小寫子字串：canopy、crown、spread、diameter、radius；中文：樹冠、冠、徑、直徑、半徑、幅；`CanopyMath.IsCanopyParamName`），實例與類型（Symbol）參數都找。`isLength=true` 時 `valueFt` 為英呎（內部單位），`display` 是 Revit 依專案單位的顯示字串；非長度的數值（整數、角度、比例）只有 `value`（原始值），`valueFt` 為 null。

**未驗證**：①Snowdon 的 RPC 植栽有沒有這類參數、參數名稱是什麼（沒有時 `params` 為空、`note` 說明，網頁只能用 bbox）；②RPC 的 `BoundingBox` 是否貼近真實樹冠（RPC 的外框可能是整個 RPC 資產盒）。實機請抽幾棵樹，把 `canopy` 貼回與 Revit 圖面的樹冠圓半徑比對。`export_family_symbols` 的 `packInstances`（公尺單位的打包輸出）未加 `canopy`。

### 24.5 版本與工具

版本 0.7.4：`ping.version`、`exporter`；`tools/run_probe.ps1` 檢查 0.7.4。單元測試 90 項（0.7.3 的 65 項＋`SectionInputCanopyTests` 25 項）。**以上全部尚未實機驗證**；驗證步驟見 `verify_0.7.4.md`。

## 25. 0.7.5：暫存視圖 RollBack 保護、V/G 核對不再被樣板擋住、排除暫存剖面線（2026-12-09）

### 25.1 0.7.4 實機結果（主線 02:50 部署，視圖 677684，`C:\Temp\drawing2d\sec074\`）

- 五案（id／shiftP／shiftM／flip／far）`originOk／dirOk／farOk` 全 true；`id` 線數相對 plain **+0.7%**（方向修正生效，屬性複製沒有明顯缺口）。
- 門符號 98.4／0.2。
- 兩個遺留問題：`overrideLog` 的 `section.vgCheck categories=0 hiddenDiff=0 overrideDiff=0 filterMissing=16 repaired=16`（類別一個都沒核對；過濾器缺 16 個）；暫存視圖 `tg.RollBack()` 失敗時只寫 log。

### 25.2 暫存視圖 RollBack 保護（`export_view_2d` 有覆寫時）

比照 `probe_plan_regions`（§19.x／§23）：`TransactionGroup.RollBack` 丟例外時間隔 200 ms 重試一次；匯出前後各數一次模型元件數。兩次都失敗、或元件數不同，視為暫存視圖可能殘留在使用者文件：

- 回應 `Data.rolledBack`、輸出 JSON `view.rolledBack`、`view.sectionOverride.rolledBack`＝`false`；`warnings` 說明原因（RollBack 失敗／元件數 before、after）。
- 指令回 `Success=false`、`Error="export_view_2d：暫存視圖未確認復原…"`，`Data` 仍附完整結果供診斷。
- 全部成功＝`rolledBack=true`；沒有覆寫（不建暫存視圖）時為 `null`／不輸出。
- 輸出 JSON 改為 **RollBack 之後才寫檔**（為了把 `rolledBack` 寫進去）；匯出本身丟例外時行為不變（`finally` 嘗試 RollBack，例外往外傳，沒有輸出檔）。

### 25.3 V/G 核對：為什麼 0.7.4 是 `categories=0`

0.7.4 的 `RepairCategory` 以 `src.CanCategoryBeHidden(cat)` 為前置條件，不成立就整類跳過。實機 `categories=0` ＝每個類別都回 false。來源視圖 677684 掛視圖樣板 1963720；**推測**（無官方文件佐證、不能動 Revit 驗證）是樣板控制 V/G 時此 API 回 false，所以 0.7.4 的逐類別核對**從未執行**，`hiddenDiff=0／overrideDiff=0` 是「沒比」不是「一致」。

0.7.5 修正：

- 不再用 `CanCategoryBeHidden` 當閘門（只計 `notHideable`）：直接讀來源與暫存的 `GetCategoryHidden`／`GetCategoryOverrides` 有效值比對，讀不到才計 `unreadable`。
- 新增 `section.vgTemplate src=… dst=… sameTemplate=… controlsModel=… controlsAnnotation=… controlsFilters=…`：暫存剖面掛的樣板與來源是否同一個，以及樣板是否控制「V/G Overrides Model／Annotation／Filters」（`GetNonControlledTemplateParameterIds`）。暫存視圖掛了同一樣板且樣板控制該區時，類別設定由樣板決定、無法也不需要寫入：只比對，差異記 `templateLocked`、不寫。沒有樣板或樣板不控制時，不一致照 0.7.4 補寫。
- `section.vgCheck` 增加 `notHideable／unreadable／templateLocked`；`categories` 現在應 > 0。若仍是 0，`sectionOverride.notes` 會明說。

### 25.4 過濾器為什麼缺 16 個

`filterMissing=16 repaired=16 failed=0`：`AddFilter` 全部成功，代表樣板**不控制**過濾器（若控制，`AddFilter` 會丟例外）。過濾器是各視圖自己的設定；新建的剖面沒有，`ApplyViewTemplateParameters(src)` 又不會從「非樣板視圖」複製過濾器，所以缺的 16 個是正常現象，由 0.7.4 的補洞補上——這個補洞**確實有效**（不是核對失靈）。0.7.5 多記 `section.vgFilters src=N dstBefore=0 dstAfter=N`（補完後讀回數量，應等於 src）供實機確認；`DrawingExportContext` 讀的是暫存視圖（`_view.GetFilters()`），補洞發生在建立 context 之前，順序正確。

**未驗證**：以上因果（樣板讓 `CanCategoryBeHidden` 回 false、過濾器不在樣板控制內）都是由 0.7.4 實機數字推得，尚未用 0.7.5 實機確認；請看 0.7.5 的 `section.vgTemplate`／`section.vgCheck`。

### 25.5 排除暫存剖面線

`CustomExporter` 會把臨時視圖本身（暫存剖面的剖面線，`cat=Views`、type＝`Building Section`）當成視圖內的元素輸出。0.7.5 在 `DrawingExportContext.OnElementBegin2D` 對「臨時視圖自己的 element id」回 `Skip`（不 push、`OnElementEnd2D` 也不 pop）；數量記在 `view.tempViewSelfSkipped`（`> 0` 才輸出）。**限制與注意**：

- 只排除「暫存視圖自己」。來源視圖在其他視圖（含來源視圖）裡的剖面線不受影響，所以 `id`（覆寫為恆等）與 `plain` **仍不是逐線相同**：已知差異例如來源剖面線的 element id（5274／46956）在 `id` 案對應到另一個 id（5275／47271），是 Revit 對暫存視圖重建的幾何，非重複輸出。比對線數請以 ±2% 容差，不要要求逐 id 相同。
- **【0.7.6 更正】此排除在 0.7.5 實機未生效**：剖面線輸出的是 Viewer 元素（取「建視圖前後 OST_Viewers」差集得到），不是視圖 id，見 §26.5。以下為 0.7.5 當時的說明：此排除只有離線推論（element id 由 `view.Id` 比對），Revit 是否真的以暫存視圖 id 回呼該元素**未實機驗證**；`tempViewSelfSkipped` 為 0 時代表沒有這個回呼（或 id 不同），不影響其他行為。

### 25.6 版本與工具

版本 0.7.5：`ping.version`、`exporter`；`tools/run_probe.ps1` 檢查 0.7.5。單元測試 90 項（本版改動都在 Revit 依賴層，無新增純函式測試）。**以上全部尚未實機驗證**；驗證步驟見 `verify_0.7.5.md`。

## 26. 0.7.6：圖面屬性規則匯出（`export_styles`）、線寬校準（`probe_line_weights`）、暫存剖面線排除修正（2026-12-09）

### 26.1 為什麼要做

網頁端 drawing2d 屬性一致化的審查指出：筆號→毫米、各類別切面／投影線寬、顏色、線型都是從 Revit 匯出的線**歸納**出來的（等於讀答案），新專案沒有答案就建不出表；`wmm` 是否已含視圖比例也沒驗證。0.7.6 讓外掛直接給出 Revit 的「規則」本身。

### 26.2 `export_styles`（獨立唯讀指令；不併入 `export_view_2d`）

選獨立指令的理由：①輸出是「規則表」（與哪一次匯出無關，可不帶視圖呼叫），併進 `export_view_2d` 每個視圖都會重複背一份數百 KB；②`export_view_2d` 的 JSON 格式（schema version 1）不變、不影響既有網頁與 `compare.py`；③讀取不碰 `CustomExporter`，不會改文件。

指令：`export_styles`，Parameters：選用 `viewId`／`viewUniqueId`（沒給＝只匯出文件層級的規則，不含視圖覆寫與元件覆寫）、`outPath`（絕對路徑 .json，有給就寫檔並回傳摘要）、`includeElementOverrides`（預設 true）、`maxElementOverrides`（預設 3000，逐筆上限；總數與統計不受限）、`includeAllMaterials`（預設 false，只輸出被類別物件樣式引用的材料）。

輸出（`schema`＝`revit-styles`、`version`＝1）：

| 欄位 | 內容 |
|---|---|
| `view` | `id／uniqueId／name／viewType／scale／detailLevel／displayStyle／templateId／templateName`（視圖比例與詳細程度） |
| `categories[]` | 全部非 Internal 類別與其子類別各一筆：`id`（負值＝內建類別，並有 `bic`）、`name`、`parentId／parentName`（子類別）、`categoryType`、`isCuttable`；`style`＝**物件樣式**（`cutPen`／`projPen`＝線寬筆號 1–16，`lineColor`，`cutPatternId／Name`、`projPatternId／Name`＝線型，`materialId／materialName`）；有給 `viewId` 時另有 `hiddenInView`（V/G 隱藏）與 `viewOverride`（該視圖對此類別的 OverrideGraphicSettings，**只含有設的欄位**，全預設則省略） |
| `linePatterns[]` | 全部線型：`id`、`name`、`solid`、`segments[]`（`type`＝Dash／Space／Dot、`lengthFt`、`lengthMm`＝×304.8）；另含內建 Solid（`GetSolidPatternId`） |
| `fillPatterns[]` | 全部填充圖樣：`id`、`name`、`target`（Drafting／Model）、`solid`、`grids[]`（`angleDeg`、`originU／V`、`shiftFt`、`offsetFt`、`segmentsFt`＝線族每條格線的 dash／space 長度） |
| `materials[]` | `id／name／color／transparency`、`surfaceFg／surfaceBg／cutFg／cutBg`（`patternId／patternName／color`）＝材料的表面與切面填充 |
| `filters[]` | 視圖過濾器：`id／name／enabled／visible／categories`、`override`（同 `viewOverride` 格式） |
| `elementOverrides` | 該視圖元件層級覆寫（`View.GetElementOverrides`）：`scanned`（掃過的元件數）、`total`（有非預設覆寫的元件數）、`byField`（各欄位被覆寫的件數）、`byCategory`、`items[]`（`id／cat／family／type／override`，最多 `maxElementOverrides` 筆）、`truncated` |
| `lineWeightTable` | 見 §26.3 |
| `stats／warnings／elapsedMs` | 各表筆數、`categoriesHiddenInView`、`categoriesWithViewOverride`、`elementOverrides` 總數 |

`override` 物件欄位（只輸出有設的）：`projWeight／cutWeight`（筆號）、`projColor／cutColor`、`projPatternId／Name`、`cutPatternId／Name`、`halftone`、`transparency`、`detailLevel`、`surfaceFg／surfaceBg／cutFg／cutBg`（`patternId／patternName／color／visible`）。

**A101 L1 的元件層級覆寫件數（0.7.6 實測，主線 03:16）**：`elementOverrides.scanned`＝1467、`total`＝0（A101 L1 沒有任何元件層級覆寫）；`stats`：categories 375、subCategories 459、linePatterns 53、fillPatterns 72、materials 40、filters 5、categoriesHiddenInView 90、categoriesWithViewOverride 5。`FilteredElementCollector(doc, view.Id)` 只掃該視圖可見的元件。

### 26.3 線寬表：Revit API 讀不到 → `probe_line_weights` 校準

查證（2026-12-09，RevitAPI 2024.3.60 的型別清單與 XML 文件）：**沒有公開 API 可讀 Manage → Additional Settings → Line Weights 的線寬表**（Model／Perspective／Annotation 各 16 筆）。只有 `Category.GetLineWeight`／`OverrideGraphicSettings.*LineWeight`（拿到的是**筆號**，不是厚度）、DGN／DWG 匯出的 `ExportLineweightTable`（筆號→目的檔線寬名稱，不是厚度）。因此 `export_styles` 的 `lineWeightTable.status`＝`api-unavailable`，並附 `penNumbersUsed`（物件樣式與覆寫實際用到的筆號）。

替代：新指令 `probe_line_weights`（臨時修改後一定 RollBack，模式同 `probe_plan_regions`）：

1. `TransactionGroup` 內建暫存視圖（`kind=auto`：先 Drafting；若沒量到任何線寬再試 FloorPlan＋小裁剪框；也可指定 `drafting`／`plan`），脫離視圖樣板、詳細程度 Fine。
2. 對每個筆號（預設 1–16）畫一條 3 ft 詳圖線，並以**元件層級覆寫** `OverrideGraphicSettings.SetProjectionLineWeight(筆號)`。
3. 對每個比例（`scales`，預設＝來源視圖比例＋50／100／200，最多 8 個）設 `view.Scale`、Regenerate，再以既有的 `CustomExporter` 路徑匯出，讀每條線的 `LineProperties.LineWidth`。
4. RollBack（失敗重試一次），並比對模型元件數；`ok=false`（沒量到線寬，或沒復原乾淨）時指令回 `Success=false`、`Data` 仍附完整結果。

Parameters：選用 `viewId`（讀其比例當預設比例之一）、`scales`、`pens`、`kind`、`outPath`。回應：`ok／error／rolledBack／clean／modelElementCount{before,after,unchanged}／kind／kinds[]`（各種暫存視圖的結果）、`scales／pens`、**`tableMm`**（`{筆號: {比例: 毫米}}`，毫米＝`LineWidth×304.8`，與匯出檔 `wmm` 同換算）、`analysis{scaleDependent, dependentPens, monotonicInPen, measured, total}`（線寬表是否隨比例改變、是否隨筆號單調）、`samples[]`（`pen／scale／widthFt／wmm`）、`log／warnings`。純函式在 `Core/LineWeightMath`（有單元測試）。

實測（0.7.6，主線 03:16，Snowdon、A101 L1，`probe.json`）：①**`CustomExporter` 不能匯出 Drafting 視圖**（`ArgumentException: The view is not exportable…`，`kinds[0]` 為 drafting、measured 0／total 0），自動改用 plan 路徑（`kind=plan`，`kinds[1]` measured 64／total 64）；②`ok=true`、`rolledBack=true`、`modelElementCount` 前後同為 34509（`unchanged=true`）；③64／64 全量到（16 筆號 × 4 比例 96／50／100／200，各比例「命中探針線 16/16」）；④`analysis.scaleDependent=true`、`dependentPens` 為筆號 2–16（筆號 1 在四個比例皆 0.0762 mm）、`monotonicInPen=true`；例如筆號 2：1:50＝0.1778、1:96＝1:100＝0.127、1:200＝0.0762 mm。**1:96 與 1:100 的線寬表值完全相同**，所以本測分不出這兩個比例。
限制（仍未驗證）：詳圖線的線寬是否與「模型線寬表」同一張——Annotation 線寬表與 Perspective 線寬表**沒有探測方法，未查證**；plan 路徑把裁剪框縮到探針線附近，輸出仍含少量其他元件（1:96 時 lines＝121、elements＝52，探針線佔 16 條）。

### 26.4 線寬單位：`wmm` 是否等於 Revit 給該筆號在視圖比例下的線寬表值

**現有證據（離線，推論，非結論）**：A101 L1（1:96）等 8 份既有匯出（皆 1:96）的 `wmm` 只有 0.0762／0.1270／0.2032／0.3048／0.4572／0.6350／0.8890 mm 七個離散值（＝0.003／0.005／0.008／0.012／0.018／0.025／0.035 英吋），不是連續值。離散且是整數千分之一英吋，**符合「Revit 查線寬表回傳的厚度」而不是「模型長度按比例換算」**；但所有既有匯出比例相同，**無法判斷線寬表是否隨比例改變**，也無法確認這些值就是 1:96 的表值。

**驗證法（0.7.6 實機）**：`tools/run_styles.ps1` 對 A101 L1 跑 `probe_line_weights`（比例 96／50／100／200）與 `export_view_2d`，再跑 `tools/check_line_widths.py export_plan.json probe.json`：匯出檔每一種 `wmm` 都在 `tableMm` 的 1:96 欄找得到（容差 0.002 mm）。

**實測結果（0.7.6，主線 03:16）**：15111／15111 線命中（0.0762／0.1270／0.2032／0.3048／0.4572／0.6350／0.8890 mm＝筆號 1–7），且線寬表確實隨比例改變（§26.3）。**結論的正確措辭（0.7.7 審查後收斂）**：證明的是「**匯出線寬＝Revit 給該筆號、在該比例下的線寬表值**」（已含比例）；**紙面毫米**（印出來實際幾毫米）另需 PDF 向量線寬或 UI 線寬表對照，本測沒有做；又因 1:96 與 1:100 的表值相同，本測分不出這兩個比例。**筆號核對（0.7.7 補）**：`check_line_widths.py` 另由 `wmm` 反查筆號，與匯出線的 `pen` 欄位比對（見 §7 `pen` 欄位：`pen` 是類別推定、以 `wmm` 為準）。

### 26.5 暫存剖面自身元素過濾（0.7.5 未生效 → 0.7.6 修正）

0.7.5 實測（sec075，主線 03:01）：`tempViewSelfSkipped` 欄位不存在、`id` 案 `elements[]` 仍有一個多出來的 `cat=Views`／`bic=OST_Viewers`／`type=Building Section`（element id 2492775）。

**根因**（由 `C:\Temp\drawing2d\sec075\id.json` 與 `resp_id.json` 的 `overrideLog` 對照）：`overrideLog` 記 `section.CreateSection 成功 id=2492776`（暫存**視圖**），而 `elements[]` 多出的是 **2492775＝`Viewer` 元素（OST_Viewers）**——剖面線在其他視圖裡是 Viewer 元素，**不是視圖本身**（這次剛好比視圖 id 小 1，但那只是巧合、不是規則，所以修法不靠 id 運算）。0.7.5 只跳過 `view.Id`（2492776），所以沒有任何回呼命中。

**修法**：`ViewExporter` 在建暫存視圖前記下全部 `OST_Viewers` 元素，建完後取差集（＝新出現的 Viewer），與暫存視圖 id 一起放進 `DrawingExportContext.SkipSelfElementIds`；`OnElementBegin2D` 命中就回 `Skip`。`overrideLog` 多一行 `tempView.selfSkipIds=…`、`view.tempViewSelfSkipped` 應為 1。來源視圖在其他視圖的剖面線（如 5274）不是新建的，不受影響。

**實測（0.7.6，主線 03:16，sec076 五案）**：`originOk／dirOk／farOk` 全 true；`id` 案 `elements` 5274＝與原視圖（plain）相同個數；`tempViewSelfSkipped`＝1（`plain` 案欄位不存在）；`overrideLog` 有 `tempView.selfSkipIds=…`。

### 26.6 版本與工具

版本 0.7.6：`ping.version`、`exporter`；`tools/run_probe.ps1`／`run_section_override.ps1` 版本檢查更新。新增 `tools/run_styles.ps1`（跑 `export_styles`＋`probe_line_weights`＋比對）、`tools/check_line_widths.py`。單元測試 99 項（0.7.5 的 90 項＋`LineWeightMathTests` 9 項）。**已於 2026-12-09 03:16 部署並實機驗證**（結果見 §26.2／26.3／26.4／26.5 與 `verify_0.7.6.md`）；0.7.6 審查（全新 Claude sonnet high）0 阻擋，其待修項由 0.7.7 處理（`StyleExporter` 的 `penNumbersUsed` 濾掉 <1、材料無 `patternId` 不輸出 `surfaceFg／surfaceBg／cutFg／cutBg`、`check_line_widths.py` 的筆號核對與措辭收斂）。

## 27. 0.7.7：`export_grids`、註記族群符號線座標修正（2026-12-09）

### 27.1 為什麼要做

網頁端 drawing2d 的註記軸線／軸號（cmp_annot，`notes.md` 第 0、2、6 節）有兩個卡關：①GLB 沒有 Grids 類別，外掛也沒有輸出軸線定義，網頁只能從 `export_view_2d` 的答案線反推（偷看，算不出真實召回）；②外掛匯出的註記族群符號類線（軸號圓、Tag 框、Generic Annotation）座標不是模型座標，全落在裁切框外，所有比對都沒把它們算進分母。0.7.7 補 `export_grids`、修座標。

### 27.2 `export_grids`（唯讀，不開 Transaction）

指令：`export_grids`，Parameters：`viewId`（或 `viewUniqueId`；必填）、選用 `outPath`（絕對路徑 .json；有給就寫檔，回傳 `{outPath, bytes, stats, head, view, notes, warnings, elapsedMs}`）、`includeHidden`（預設 false：連此視圖看不到的 Grid 也輸出，`visibleInView=false` 且沒有視圖內範圍）、`includeTypeParams`（預設 true）。

輸出格式＝網頁端 `src/lib/annotations2d/grid-view.ts` 的 `GridsFile`：`schema:"drawing2d-grids"`、`version:1`、`units:"m"`、`source.kind:"plugin-export_grids"`。座標：`viewPath／modelPath／leader*` 是 **Revit 世界座標的 X、Y（公尺）**；`viewPathUv` 是**視圖座標**（u 向右、v 向上，相對視圖原點，公尺；與 `export_view_2d` 同一座標系，÷0.3048 即英呎）。

| 欄位 | 內容 |
|---|---|
| `view` | `id／uniqueId／name／viewType／scale／origin`（公尺） |
| `head` | `radiusPaperMm`（軸號圓**紙面**半徑 mm；網頁 × 比例）、`gapPaperMm`（0）、`segments`（12）、`text.fontHeightFt`（軸號文字高度）；**查不到者為 `null` 並寫進 `notes`**。取各 Grid 類型中最多數者，各類型細節在 `headTypes[]` |
| `headTypes[]` | 每個 Grid 類型一筆：`typeId／typeName`、`typeParams`（該類型全部參數：`{名稱:{storage,value,display,id}}`）、`head`（`symbolId／symbolFamily／symbolType`＝類型的 `Symbol` 參數所指的 Grid Head 族群類型、`radiusPaperMm`＋`radiusSource`、`textHeightFt`＋`textHeightSource`、`symbolParams`＝該族群類型的 Double 參數） |
| `grids[]` | 每個 Grid：`id／uniqueId／name`（軸號）、`typeId／typeName`、`visibleInView`、`isCurved`、`multiSegment{id,text,gridIds}`（多段軸線）、`style`、`head`（同類型的 `headTypes[].head`） |
| 範圍 | `viewPath`（**實際顯示的視圖內範圍**，見下）、`viewPathUv`、`viewPathKind`（`ViewSpecific`／`Model`／`Mixed`／`…(fallback)`）、`viewSpecificPath`（`GetCurvesInView(DatumExtentType.ViewSpecific, view)`，直線＝兩端點，弧形離散化）、`modelInViewPath`（`GetCurvesInView(DatumExtentType.Model, view)`）、`modelPath`（`Grid.Curve`，3D extents 的 XY 投影）、`viewCurveCount` |
| 兩端狀態 | `extentEnd0／extentEnd1`＝`GetDatumExtentTypeInView`（`Model`＝3D 範圍、`ViewSpecific`＝2D 範圍）、`is2dEnd0／is2dEnd1`、`bubbleEnd0／bubbleEnd1`＝`IsBubbleVisibleInView(DatumEnds.End0／End1, view)` **且類型有 Grid Head 符號**（**軸號圓是否畫出來**；0.7.8 起排除 `Symbol＝<none>` 的類型，例：Dimension Reference），`bubbleApiEnd0／bubbleApiEnd1`＝API 原始旗標（0.7.8 新增）、`hasBubbleEnd0／1`＝`HasBubbleInView` |
| `leaderEnd0／leaderEnd1` | `GetLeader` 的 `{shape, anchor, elbow, end}`（公尺 XY；沒有引線不輸出） |
| `style` | 取自 Grid **類型**參數：`pen`（End Segment Weight）、`c`（End Segment Color，`#rrggbb`）、`pat／patName`（End Segment Pattern）、`centerSegment`（None／Continuous／Custom）、`center{pen,c,pat,patName}`（Center Segment 為 Custom 時才有，參數找不到就沒有）。**不輸出 `wmm`**（筆號→毫米請用 `probe_line_weights`）；V/G 對 Grids 類別的覆寫未套用（見 `export_styles`） |
| `stats／notes／warnings` | 計數（`grids／withViewPath／mixedExtents／bubbleEnd0／bubbleEnd1／curved／multiSegment／leaders／is2dEnd0／is2dEnd1／notVisibleInView／gridTypes`）、說明、讀取失敗訊息 |

**`viewPath` 的決定法**（0.7.8 修正，證據見 §27.5）：一律取 `GetCurvesInView(DatumExtentType.ViewSpecific, view)`（`viewPathKind`＝`ViewSpecific`）；取不到才退回 Model 曲線（`Model(fallback)`）。0.7.7 依兩端 `GetDatumExtentTypeInView` 分 `ViewSpecific`／`Model`／`Mixed` 取曲線，兩端都是 `Model` 時取 Model 曲線，但 A101 L1 實測畫出來的線是 ViewSpecific 曲線（Model 曲線每端少 8 ft）。`Mixed` 不再單獨處理（`stats.mixedExtents` 改為兩端範圍狀態不同的 Grid 數，僅供參考）。`GetCurvesInView` 對「此視圖不可見」的 Grid 會丟例外，先以 `CanBeVisibleInView` 擋掉。

**軸號圓大小與文字高度（Revit API 沒有直接屬性）**：Grid 類型的 `Symbol` 參數指向 `OST_GridHeads` 的族群類型；①該族群類型的 Double 參數若名稱像直徑／半徑（`GridHeadMath.BubbleSizeParamKind`：Bubble／Circle／Head＋Dia／Radius，含中文）→ 取為半徑（`radiusSource=symbolParam:<名稱>`）；②否則解析類型名開頭尺寸（`1/4" Bubble`→6.35 mm、`6.5mm Bubble`→6.5 mm；`GridHeadMath.ParseRadiusMmFromName`；`radiusSource=nameParse:symbolName|gridTypeName`）——**只有 `1/4" Bubble` 與 A101 L1 答案線互驗過（6.35 vs 6.32 mm）**，其他命名慣例未驗證；③都沒有則為 `null`。文字高度：族群類型有名稱像 Text Size／Text Height／字高的 Double 參數才填（`textHeightSource`），**標籤內文字的字高在族群內部，API 讀不到**，查不到就是 `null`（A101 L1 匯出的軸號文字 `fh`＝0.75 ft＝3/32 英吋×96，僅供參考，不是本指令的輸出）。

**未驗證（等實機，見 `verify_0.7.7.md`）**：①`viewPath` 起點＝`DatumEnds.End0`、終點＝`End1` 的對應（API 文件說兩端是 curve 的兩端；以「軸號圓心＝軸號文字位置」核對，`tools/check_grids.py` 自動做）；②斜向軸線、多段軸線、弧形軸線；③非平面視圖（立面／剖面）的 `viewPathUv`；④Center Segment＝Continuous 時的實際畫法（中段實線、兩端點劃線）未用 PDF 驗證；⑤連結模型內的 Grid 不輸出；⑥Scope Box 範圍、半色調、過濾器造成的隱藏未處理。API 名稱已對照 RevitAPI 2024.3.60 的 XML 文件（`DatumPlane.GetCurvesInView／GetLeader／IsBubbleVisibleInView／HasBubbleInView／GetDatumExtentTypeInView／CanBeVisibleInView`、`Grid.Curve／IsCurved`、`MultiSegmentGrid.GetMultiSegementGridId／GetGridIds`、`Leader.LeaderShape／Anchor／Elbow／End` 全部存在）。

### 27.3 註記族群符號線座標錯誤：現象、根因、修法

**現象**（cmp_annot `notes.md` 第 2 節，A101 L1，1:96）：`export_view_2d` 的 Grid Head 圓（`src=poly`、13 點）、Door／Room Tag 框、Generic Annotation（比例尺、北向箭頭）的 polyline 座標不是模型座標：一般（垂直）軸線的圓心＝真圓心 × 97、半徑＝真半徑 × 96（真半徑 2 ft；例：(−10718.5, 7255.19)＝(−110.5, 74.80) × 97，半徑 192 ft）；水平軸線與斜向軸線（9 號）關係又不同；21 個圓全落在裁切框（±129 × ±105 ft）外。`texts[]` 座標正確（軸號文字在圓心）。

**根因**（`src/Export/DrawingExportContext.cs`）：`OnInstanceBegin`（501 行起）把實例變換 `T` 推進 `_xfStack`，`ProjectInto`（原 124 行）對每個幾何點呼叫 `ToVec`（93 行）套 `T`。註記族群符號的實例變換是**帶比例的**：`T(p) ＝ O ＋ S·R·p`，S＝視圖比例（96）、R＝符號實例的旋轉（水平軸線上的符號轉 −90°）、O＝實例原點（＝圓心 C）。而這類符號內 `PolylineSegments`／`LineSegment`／`Curve` 的端點在回呼當下**已經是最終座標**（圓點座標就是 C ＋ 半徑 2 ft），再套一次 `T` 得到 `C ＋ S·R·C`。

**離線驗證**（`C:\Temp\drawing2d\a101_l1_v5.json`，0.7.6 之前的匯出；用同元件 `texts[]` 的位置當 C）：
- 垂直軸線（8 條）：`C ＋ 96·C ＝ 97·C`，x 與觀察值完全相符（例：軸 1 圓心 observed (−10718.5, 7255.191)，97 × (−110.5, 74.7957) ＝ 同值；文字位置 (−110.5, 74.788)，差 0.008 ft 是文字 baseline 對齊）。
- 水平軸線（E／D／C／A／B／B.1，各 2 圓）：R ＝ 旋轉 −90°，`C ＋ 96·R·C ＝ (Cx ＋ 96·Cy, Cy − 96·Cx)`；以軸 E 左圓為例，由觀察值 (3854.74, 12066.417) 解方程得 C＝(−125.26, 41.4)，**文字位置為 (−125.268, 41.459)**，吻合（`AnnotationXformMath.ObservedWhenDoubleApplied` 重現）。
- 半徑：觀察 192.0＝96 × 2.0 ft（垂直／水平）；斜向軸線（9 號）因外接方框量法為 185.458（旋轉的 12 邊形）。
- 這是「已是最終座標又被變換一次」的結構性解釋：觀察值對 C 是線性、且 (I ＋ S·R) 的形式同時解釋了 97、96、與水平／斜向軸線的不同。

**修法**：新增 `ToVecGeom`（111 行）供 `ProjectInto` 使用：實例變換帶比例（X 或 Y 基底向量長度與 1 差 > 1e-4，`AnnotationXformMath.IsScaledBasis`）時**不再套實例變換**，並累計 `stats.annotationSymbolPoints`；其餘情況（一般模型族群、連結變換都是剛體）維持原行為（門符號 98.4% 吻合，不能動）。文字（`OnText`，680 行）仍用 `ToVec` 套變換（實機：軸號文字位置正確，其局部座標需要 `T`）。純函式 `Core/AnnotationXformMath`。

**輸出旗標**（網頁端據此判斷舊／新匯出）：`view.annotationSymbolCoordFix`＝1（舊匯出沒有此欄位）、`stats.annotationSymbolPoints`＝因此不再套變換的幾何點數（0＝此視圖沒有帶比例的註記符號）。

**預期修好後**（`verify_0.7.7.md`／`tools/check_grids.py` 驗收）：Grid Head 圓心＝同元件軸號文字位置（距離 ≤ 0.5 ft）、半徑約 2 ft（`1/4" Bubble` × 96）、21 個圓全在裁切框內；Door／Room／Wall／Planting Tag 的框與 Generic Annotation 的線也應回到框內。

**0.7.9 補（0.7.7＋0.7.8 審查待補）**：判別條件是「實例基底向量長度 ≠ 1」（`AnnotationXformMath.IsScaledBasis`），**不是**「視圖比例 ≠ 1」——所以視圖比例為 1:1 時註記符號的實例變換不帶比例，雙重套用不會發生、也不會被這個修正處理（行為同 0.7.6，原本就沒有此偏差）；**連結模型內的註記族群符號未驗證**（連結變換為剛體，走舊路徑，未實測其座標）。實測影響範圍（A101 L1，主線 04:33 審查）：帶比例的實例只有 Generic Annotations 13 個（線長合計 96），253 個鏡像／翻轉的模型實例不受影響；逐線對照 0.5.0 舊匯出，非註記類別線座標 0 變動。另 **Views（剖面、立面標記）與 Elevations 約 600 條線也因此被修正**（0.7.7 的 CHANGELOG 只列了 Grid Head／Tag 框／Generic Annotation，漏列這兩類）。

**限制與風險**：①推論來自**單一視圖（A101 L1，1:96）、離線**，判別條件「變換帶比例」是本檔推出的（註記符號變換含 ×視圖比例），**未在 Revit 內實測**；若實機仍有偏差，`stats.annotationSymbolPoints` 與 `check_grids.py` 的 A 項會指出哪些圓沒修好。②比例為 1:1 的視圖變換不帶比例，不走新路徑（行為同 0.7.6）。③Tag 框、Generic Annotation 沒有逐一核對（只核對了 Grid Head），但結構相同（皆為註記族群符號）。④`export_family_symbols` 走另一條路徑（`SymbolExporter`），不受此修正影響。

### 27.4 版本與工具

版本 0.7.7：`ping.version`、`exporter`（`RevitDrawingExport 0.7.7`）；`tools/run_grids.ps1`（跑 `export_grids`＋`export_view_2d`＋`check_grids.py`）、`tools/check_grids.py`（核對座標修正與 `export_grids` 的吻合）；`run_styles／run_probe／run_section_override` 的版本檢查接受 0.7.7。0.7.6 審查待修同版處理：`check_line_widths.py` 筆號核對（§7 `pen`、§26.4）、`StyleExporter` 的 `penNumbersUsed` 濾掉 <1、材料無 `patternId` 不輸出 `surfaceFg／surfaceBg／cutFg／cutBg`。單元測試 99 項（既有，全過；新純函式 `AnnotationXformMath`／`GridHeadMath` 以專案外的暫存測試驗證 9 項，未加入測試專案）。**以上全部尚未實機驗證**；驗證步驟見 `verify_0.7.7.md`。

### 27.5 0.7.8：軸號圓位置差 8 ft 的根因與修法（2026-12-09）

**現象**（0.7.7 主線實測，A101 L1 view 1350581，1:96；`C:/Temp/drawing2d/grid077/`）：`check_grids.py` B 項未通過——由 `viewPathUv＋bubbleEnd＋head.radiusPaperMm` 推算 22 個軸號圓心，與圖面（`export_view_2d` 的 Grid Head 圓）21 個圓心**全部相距 8.0 ft**（9 號斜軸 8.07 ft）。

**根因一（位置差 8 ft）**：`viewPath` 取到的是 `GetCurvesInView(Model)` 的曲線，不是圖面實際畫出的線。16 條 Grid 的兩端 `GetDatumExtentTypeInView` 全是 `Model`，0.7.7 因此取 Model 曲線；但 `export_view_2d` 對該 Grid 元件輸出的線段（`src=seg`）16／16 與 `viewSpecificPath`（`GetCurvesInView(ViewSpecific)`）完全相同，Model 曲線每端都少 8 ft（2.4384 m）。證據（英呎）：

| Grid | modelInViewPath（0.7.7 的 viewPath） | viewSpecificPath ＝ 圖面線段 | 圖面軸號圓心 |
|---|---|---|---|
| 1（垂直） | y −35.561 → 64.796 | y −43.561 → 72.796 | (−110.5, 74.796) |
| A（水平） | x −115.26 → 77.77 | x −123.26 → 85.77 | (−125.26, −27.54)、(87.77, −27.54) |
| 9（斜） | (71.972,−35.561) → (58.76,64.796) | (73.025,−43.561) → (57.706,72.796) | (57.445, 74.779) |

圓心＝ViewSpecific 端點再往外 `radiusPaperMm×比例`＝6.35 mm × 96＝2.000 ft（1：74.796＝72.796＋2.0；A：−125.26＝−123.26−2.0；9：沿斜軸方向）。用 Model 端點推算（64.796＋2.0＝66.796）就差 8.0 ft。8 ft 為何存在（Revit 內部的延伸量）無法由匯出檔判斷，**未查證**；本規則只依 16／16 條的對照證據。端點順序（`viewPath` 起點＝`End0`、終點＝`End1`）同時驗證成立：`bubbleEnd1` 的 Grid 圓都在終點端，`bubbleEnd0` 的圓在起點端。

**根因二（圓數 22 對 21）**：多出的是 `NE Corner`（id 2405095，類型 `Dimension Reference`，`Symbol＝<none>`，線長約 1 ft）；`IsBubbleVisibleInView(End1)` 回 `true`，但類型沒有 Grid Head 符號，圖面沒有圓（該元件在 `export_view_2d` 只有 1 條線、沒有文字）。`bubbleEnd` 只是旗標，不等於畫出圓。

**修法**：①`GridExporter`：`viewPath／viewPathUv＝ViewSpecific` 曲線（`Model(fallback)` 僅在取不到時）；②`bubbleEnd0／1`＝旗標且 `head.symbolId` 存在，原始旗標改放 `bubbleApiEnd0／1`；`stats.bubbleEnd0／1` 依此計（A101 L1 預期 6＋15＝21）；③`check_grids.py`：0.7.8 檔直接用 `viewPathUv`；0.7.7 舊檔進「舊檔模式」（用 `viewSpecificPath` 平移到視圖座標、略過無符號的 Grid）。

**網頁端從 `export_grids` 算軸號圓位置**（`grid-view.ts` 照此）：對每個 Grid、每個 `bubbleEndN＝true` 的端：`A＝該端的 viewPathUv 端點`（`N＝0` 取第一點、`N＝1` 取最後一點）、`B＝緊鄰的另一點`（弧形取離散化後相鄰點）；單位向量 `d＝(A−B)/|A−B|`；圓心＝`A＋d×r`，`r＝head.radiusPaperMm/1000×view.scale`（公尺；÷0.3048 為英呎）；軸號文字位置＝圓心（`export_view_2d` 實測距離 ≤ 0.5 ft）。`bubbleEnd＝false` 的端不畫圓（含 `bubbleApiEnd＝true` 但類型沒有符號者）。

**離線核對（0.7.7 舊檔）**：`check_grids.py`（舊檔模式）B 項：推算 21 個，21 個落在圖面圓心 ≤ 0.5 ft 內，圓數 21＝21，通過；A 項 21／21 通過。實機重跑見 `verify_0.7.8.md`。

### 27.6 版本與工具（0.7.8）

版本 0.7.8：`ping.version`、`exporter`（`RevitDrawingExport 0.7.8`）；`tools/run_grids.ps1` 回應改以 UTF-8 讀取（curl `-o` 寫檔再 `ReadAllText`；0.7.7 用 console 字碼頁解碼，含中文的回應 `ConvertFrom-Json` 失敗），版本檢查改 0.7.8；`run_styles／run_probe／run_section_override` 版本檢查接受 0.7.8。單元測試 99 項（沒有新增）。**尚未實機驗證**，步驟見 `verify_0.7.8.md`。

## 28. 0.7.9：`export_tags`（唯讀，2026-12-09）

### 28.1 為什麼要做

網頁端 cmp_annot（`notes.md` 第 5、8.5 節）：標籤四類（Wall 38、Door 33、Room 14、Planting 4）缺口約 24,901 px，居註記第 3 優先。標籤的**文字內容**（牆／門的 Mark、房間名稱＋編號）與**被標元件**在 GLB 裡沒有，只有外掛取得到；標籤的框／圓／六角形狀由標籤族群符號資料包（`export_family_symbols`，0.7.7 起座標已修）貼上。`export_tags` 提供前者與引線、位置、方向。

### 28.2 指令

`export_tags`，Parameters：`viewId`（或 `viewUniqueId`；必填）、選用 `outPath`（絕對路徑 .json；有給就寫檔並回傳 `{outPath, bytes, stats, view, notes, warnings, elapsedMs}`）。唯讀、不開 Transaction。收集視圖內全部標籤（`IndependentTag`、`Architecture.RoomTag`、`AreaTag`、`Mechanical.SpaceTag`）。**0.7.10 起的做法**（0.7.9 對 `RoomTag`／`AreaTag`／`SpaceTag` 用 `OfClass(具體類別)`，Revit 拒絕，漏掉全部 14 個 Room Tag，見 §30.1）：`FilteredElementCollector(doc, view.Id)` 的 ①`OfClass(IndependentTag)` ②`OfClass(SpatialElementTag)`（例外訊息建議的基底類別）③`OfCategory(OST_RoomTags／OST_AreaTags／OST_MEPSpaceTags)` 補收，依 id 去重，只留 `IndependentTag`／`SpatialElementTag`。

輸出頂層：`schema`＝`drawing2d-tags`、`version`＝1、`units`＝`m`、`source{kind:"plugin-export_tags", exporter, document, note}`、`view{id, uniqueId, name, viewType, scale, origin}`、`tags[]`、`stats`、`notes`、`warnings`。

**座標慣例**（與 `export_grids` 同）：每個點是 `{xy:[x,y], uv:[u,v]}`——`xy`＝Revit 世界座標 X、Y（公尺）；`uv`＝視圖座標（u 向右、v 向上，相對視圖原點，公尺；與 `export_view_2d` 同座標系，÷0.3048＝英呎）。沒有該點為 `null`。

### 28.3 `tags[]` 欄位

| 欄位 | 內容 |
|---|---|
| `id／uniqueId／kind` | `kind`＝`IndependentTag`／`RoomTag`／`AreaTag`／`SpaceTag`（CLR 類別名） |
| `category／bic` | 標籤類別（`Wall Tags`、`Door Tags`、`Room Tags`、`Planting Tags`…）與內建類別名（`OST_WallTags`…） |
| `symbolId／typeName／familyName` | 標籤**族群類型**（`GetTypeId`）。標籤框／圓／六角的形狀＝這個類型的註記族群符號，用 `export_family_symbols` 取（座標已由 0.7.7 修好，Tag 框實測未驗證） |
| `bbox{min,max}` | `Element.get_BoundingBox(view)` 的 Min／Max（`{xy,uv}`）；座標系**未用實機驗證**，僅供框大小參考 |
| `tagHead` | `TagHeadPosition`（標籤元件的定位點；不一定是文字或框的中心） |
| `orientation／rotationDeg` | `TagOrientation`（Horizontal／Vertical／AnyModelDirection）、`RotationAngle`（弧度→度） |
| `hasLeader` | 是否有可見引線（`HasLeader`） |
| `leaderEndCondition` | 僅 `IndependentTag`：`Attached`／`Free`（`LeaderEndCondition`） |
| `leaderEnd／leaderElbow` | `RoomTag`／`AreaTag`／`SpaceTag`：`LeaderEnd`／`LeaderElbow`（`HasLeader`／`HasElbow` 為 true 才輸出）。`IndependentTag` 的引線端點在 `targets[]` 內（每個被標參照各一條引線） |
| `hasLeaderElbow` | 同上（RoomTag 等＝`HasElbow`） |
| `isOrphaned／isMultiCategory／isMaterialTag／isTaggingLink` | 失聯（被標元件不見）、多類別標籤、材料標籤；`isTaggingLink` 僅 RoomTag 等 |
| `text` | `TagText`（多段文字串接，換行保留；讀取失敗＝`null`，計入 `stats.noText`） |
| `targets[]` | 被標元件，見下 |

**`targets[]`**：`IndependentTag`＝`GetTaggedReferences()`，每個參照一筆（多參照標籤有多筆）；後備＝`GetTaggedLocalElementIds()`。`RoomTag`／`AreaTag`／`SpaceTag`＝`Room`／`Area`／`Space`（`SpatialElementTag.SpatialElement` 在 2024 參考組件編譯不到，改取子類別屬性）。每筆含元件摘要：`id／uniqueId／category／bic／typeId／typeName／familyName`（連結模型內的元件另有 `linkInstanceId／linkedElementId`，其 `uniqueId` 取自連結文件）；`IndependentTag` 另有 `referenceType`（`ElementReferenceType`）、`leaderEnd`（**只有 `LeaderEndCondition＝Free`** 才有，`GetLeaderEnd(reference)`）、`hasLeaderElbow`／`leaderElbow`（`HasLeaderElbow(reference)`／`GetLeaderElbow(reference)`）、`leaderVisible`（`IsLeaderVisible`）；房間類另有 `name`、`number`（`ROOM_NUMBER`）。被標元件的 `uniqueId` 就是網頁端 GLB 的 uid（對應 `annotations2d` 的 `Ref.uniqueId`）。

`stats`：`tags`、`byCategory`、`withLeader`、`orphaned`、`noText`（`text` 為 null 的標籤數）、`noTarget`（`targets` 為空）、`linkTargets`。

### 28.4 查不到／未驗證（誠實清單）

| 項目 | 狀況 |
|---|---|
| `SpatialElementTag.SpatialElement` | RevitAPI 2024.3.60 的 XML 文件有，**編譯不到**；改用 `RoomTag.Room`／`AreaTag.Area`／`SpaceTag.Space` |
| Room Tag 實際由哪條路徑收到 | 0.7.10 實測 Room Tags 14 個都收到、`warnings` 空；但 ②`OfClass(SpatialElementTag)` 當時失敗不記警告，**無法分辨是 ② 還是 ③（`OfCategory`）收到的**。0.7.12 起 ② 失敗也記警告，下次實測 `warnings` 有無 `SpatialElementTag` 即可判斷 |
| `Attached` 引線的端點 | Revit API 不提供（`GetLeaderEnd` 文件：Attached／無引線不支援）→ `leaderEnd＝null`。附著點通常在被標元件上，網頁端用被標元件位置推 |
| 標籤文字高度、框的實際大小 | API 沒有；用 `symbolId` 對應 `export_family_symbols`，或 `bbox` |
| `bbox` 座標系、`tagHead` 與文字／框中心的關係 | 未實機驗證（`verify_0.7.9.md` 以 `check_annot.py` B 項檢查 tagHead 是否落在匯出元件外框內） |
| `text` 與圖面文字完全一致 | 未實機驗證（多行、單位、前後綴；`check_annot.py` B 項比對） |
| 連結模型內標籤／被標元件 | 連結模型內的標籤本身不輸出（只收本文件視圖內元件）；被標元件在連結內只做摘要 |

## 29. 0.7.9：`export_dimensions`（唯讀，2026-12-09）

### 29.1 為什麼要做

網頁端 cmp_annot：尺寸（A101 L1：15 件、310 線、48 字、像素 10.1%）缺口 29,403 px，居註記第 2 優先；網頁已有 `annotations2d.resolveDimension`（由「參照元件 uid＋部位＋方向＋偏移」算端點與數值），缺的是「Revit 這 15 個尺寸各參照哪些元件、量哪一段、用哪個類型樣式」。`export_dimensions` 提供，**不能**用匯出線當來源（偷看）。

### 29.2 指令

`export_dimensions`，Parameters：`viewId`（或 `viewUniqueId`；必填）、選用 `outPath`（絕對路徑 .json；有給就寫檔並回傳 `{outPath, bytes, stats, view, notes, warnings, elapsedMs}`）。唯讀、不開 Transaction。收集視圖內 `OfClass(typeof(Dimension))`（含 `SpotDimension`，`shape＝Spot`）。

輸出頂層：`schema`＝`drawing2d-dimensions`、`version`＝1、`units`＝`m`、`source{kind:"plugin-export_dimensions",…}`、`view`、`dimensionTypes[]`、`dimensions[]`、`stats`、`notes`、`warnings`。座標慣例同 §28.2（`{xy, uv}`，公尺）。

### 29.3 `dimensions[]` 欄位

| 欄位 | 內容 |
|---|---|
| `id／uniqueId／category／bic／className` | `className`＝`Dimension`／`SpotDimension` |
| `shape` | `DimensionShape`（Linear／Angular／Radial／Diameter／ArcLength／Spot／Unknown） |
| `typeId／typeName／styleType` | `DimensionType` 與 `DimensionStyleType`（Linear／LinearFixed／Angular／Radial／…）；類型樣式與全部參數在頂層 `dimensionTypes[]` |
| `curve{kind, isBound, pointsKind, points[], lengthM, origin, direction}` | `Dimension.Curve`（整條尺寸線）；點為 `{xy,uv}`。**0.7.10 修正**：線性尺寸的 Curve 是無限長直線（`isBound＝false`），0.7.9 沒有 `points`；0.7.10 起未綁定直線以各段範圍補 `points`（`pointsKind＝spanExtent`），已綁定＝端點（`endpoints`），見 §30.2 |
| `numberOfSegments／isMultiSegment` | `NumberOfSegments`。**實測（0.7.10，Snowdon A101 L1）：單段尺寸 6／6 回 0**（多段 9 個為 2～9）；`isMultiSegment`＝`Segments.Size > 0`，所以單段＝0 是常態、不是錯誤 |
| `isLocked／areSegmentsEqual／areReferencesAvailable` | `IsLocked`、`AreSegmentsEqual`（等分）、`AreReferencesAvailable`（參照可解析） |
| `valueM／valueString／valueStringDisplay` | `Value`（英呎→公尺；多段與 Spot 為 `null`）、`ValueString`（Revit 顯示字串）、`valueStringDisplay`（0.7.10：依尺寸類型單位格式重新格式化 `Value`，見 §30.3；各段同） |
| `origin／textPosition／leaderEndPosition` | `Origin`（單段尺寸線中點）、`TextPosition`（文字拖曳點）、`LeaderEndPosition`；不適用的尺寸（多段、Spot Slope…）API 丟例外 → `null` |
| `hasLeader／valueOverride／prefix／suffix／above／below` | 引線、覆寫文字（`ValueOverride`，空字串輸出 `null`）、前後綴、上下文字。**`hasLeader` 不可靠**：0.7.10 實測 15／15 全為 `true`（6 個單段、9 個多段都是），0.7.10 審查對照圖面實際只有約 1 個有引線；請勿用它判斷圖面有無引線，改看 `leaderEndPosition`／圖面線 |
| `references[]` | 見下 |
| `segments[]` | 見下（單段尺寸為空陣列） |

**`references[]`**（`Dimension.References` 的順序）：`index`、元件摘要（`id／uniqueId／category／bic／typeId／typeName／familyName`；連結模型內為 `linkInstanceId／linkedElementId`；Level 另有 `elevationM`）、`referenceType`（`Reference.ElementReferenceType`：`REFERENCE_TYPE_LINEAR`／`SURFACE`／`INSTANCE`／`NONE`／`CUT_EDGE`…）、`globalPoint`（`Reference.GlobalPoint`；**實測 63／63 為 `null`，死欄位**，不要依賴）；本文件元件另有 `geometryKind`（`GetGeometryObjectFromReference` 的物件型別：`PlanarFace`／`Line`／`Edge`／…）、`normal`（平面的法向量，XYZ 單位向量）與 `faceOrigin`、或 `direction`＋`start`／`end`（線／邊）。**Revit API 不直接給「牆中心線／牆面 A／牆面 B／柱心」這類語意**（對應 `annotations2d` 的 `RefKind`），網頁端需用 `normal` 與被標牆位置自行判斷。

**`segments[]`**：`index`、`valueM／valueString`、`origin`（該段尺寸線中點）、`textPosition`、`leaderEndPosition`、`isLocked`、`valueOverride／prefix／suffix／above／below`、`fromRefIndex／toRefIndex`＝該段量的兩個參照在 `references[]` 的索引。**鏈式尺寸的慣例推定**：n 段有 n＋1 個參照，第 i 段量第 i 與 i＋1（`AnnotationExportMath.SegmentRefIndices`，有單元測試）；參照數不是段數＋1 時為 `null`；此對應未逐一用 Revit 驗證，`check_annot.py` 不驗它，請在 `verify_0.7.9.md` 步驟以「兩參照距離＝`valueM`」抽驗。`DimensionSegment` 沒有自己的曲線或端點屬性，各段端點由參照＋`resolveDimension` 重算。

**`dimensionTypes[]`**：每個類型一筆：`typeId／typeName／styleType`、`typeParams`（全部參數：`{名稱:{storage,value|id,display}}`，Double 為英呎）、`style`：

| `style` 欄位 | 來源 | 找不到時 |
|---|---|---|
| `textSize／textFont／textWidthScale／linePen／lineColor` | `BuiltInParameter.TEXT_SIZE／TEXT_FONT／TEXT_WIDTH_SCALE／LINE_PEN／LINE_COLOR` | `null` |
| `tickMark／tickMarkCenterline／tickMarkLeader` | `DIM_STYLE_INTERIOR_TICK_MARK／CENTERLINE_TICK_MARK／LEADER_TICK_MARK`（`tickMark` 找不到再依名稱 `Tick Mark`）；值含 `id` 與 `name`（線型 Tick 的族群名） | `null` |
| `witnessLineExtension／witnessLineGap／witnessLineControl／dimensionLineExtension／fixedWitnessLength／interiorTickMarkFlag` | **依英文 UI 參數名稱**查找（`Witness Line Extension`、`Witness Line Gap to Element`、`Witness Line Control`、`Dimension Line Extension`…）；這幾個在 2024 `BuiltInParameter` 文件裡沒有對應列舉 | `null`（中文版 UI 名稱不同；資料仍在 `typeParams`，網頁端依實際名稱讀） |

`stats`：`dimensions`、`byShape`、`multiSegment`、`locked`、`references`、`linkReferences`、`noReference`、`textOverrides`（含各段）、`dimensionTypes`。

### 29.4 查不到／未驗證（誠實清單）

| 項目 | 狀況 |
|---|---|
| 各段尺寸線端點 | `DimensionSegment` 沒有曲線／端點屬性 → 只有 `origin`（中點）與 `textPosition`；段端點由參照重算 |
| 參照的語意（牆中心／牆面／柱心…） | API 不給；只給 `geometryKind`＋`normal`／`direction`（網頁自行判斷） |
| `witnessLine*`／`dimensionLineExtension` 的 BuiltInParameter | 2024 文件沒有列舉，改依英文名稱；非英文 UI 為 `null`，見 `typeParams` |
| 單段尺寸的 `NumberOfSegments` 是 0 還是 1 | **已驗證：0**（6／6）；程式以 `Segments.Size > 0` 判斷是否輸出 `segments[]` |
| 以 Grid 為參照的尺寸 | 0.7.10 實測 63 個參照中 17 筆是 Grid（`bic＝OST_Grids`），**17 筆全無 `geometryKind` 與任何點／法向／方向**（`GetGeometryObjectFromReference` 對 Grid 參照沒有給可用幾何）；網頁端要用 Grid 自己的位置（`export_grids`）補 |
| `SpotDimension` 是否被 `OfClass(Dimension)` 收到 | **未驗證**：Snowdon A101 L1 的 15 件尺寸全是 `Linear`，沒有 Spot。換有高程點／坡度標註的視圖才能驗 |
| `Origin`／`TextPosition`／`LeaderEndPosition` 在多段尺寸 | API 文件：不適用 → 例外 → `null`；各段值在 `segments[]` |
| `fromRefIndex／toRefIndex` 對應 | 慣例推定，未逐一驗證（見上） |
| `Value` 英呎→公尺 | 內部單位英呎；`valueString` 受專案單位與取整影響，兩者不一定相等 |
| 連結模型內的參照 | 只做元件摘要（`linkInstanceId／linkedElementId`），不讀幾何 |
| Spot（高程／坡度）尺寸 | 只輸出共通欄位；`Value` 為 null，不展開高程值（`resolveDimension` 目前不支援 Spot） |

### 29.5 版本與工具（0.7.9）

版本 0.7.9：`ping.version`、`exporter`（`RevitDrawingExport 0.7.9`）；新增 `tools/run_annot.ps1`（跑 `export_tags`＋`export_dimensions`＋`export_view_2d`＋`check_annot.py`；預設 `-Port 8973`，Snowdon 驗證實例用 `-Port 8974`）、`tools/check_annot.py`（外掛輸出 vs 匯出圖面的數量／位置／文字互驗；離線以 grid078 的 `export_plan.json` 合成資料驗過腳本邏輯：標籤 89、尺寸 15，與匯出圖面元件數相同）；`run_grids／run_styles／run_probe／run_section_override` 版本檢查接受 0.7.9（`run_grids.ps1` 只認 0.7.9）。純函式 `Core/AnnotationExportMath`（段—參照索引、弧度轉角度、標籤種類、參數名候選）以專案外的暫存測試驗證 4 項（未加入測試專案，同 0.7.7 作法）；既有單元測試 99 項全過。**尚未實機驗證**，步驟見 `verify_0.7.9.md`。

## 30. 0.7.10：標籤漏 Room Tag、尺寸 curve 無 points、尺寸顯示字串（2026-12-09）

0.7.9 主線實測（`verify_0.7.9.md` 最後一節，Snowdon A101 L1）：A 項標籤 75 對 89、C 項 curve 0／15、valueString 14／15。根因與證據（離線分析 `annot079` 三份檔）：

### 30.1 標籤漏 14 個＝全是 Room Tag

- 證據：`export_plan.json` 只在圖面的 14 個元件（id 1351457～1351468、1351486、2241991）`bic＝OST_RoomTags`、`fam＝Room Tag`；`tags.json` 的 `byCategory` 沒有 `Room Tags`，且 `warnings` 有 3 筆 `ArgumentException … exists in the API, but not in Revit's native object model. Try using Autodesk.Revit.DB.SpatialElementTag instead`（`RoomTag`／`AreaTag`／`SpaceTag` 三個類別）。
- 根因：`TagExporter` 對 `RoomTag`／`AreaTag`／`SpaceTag` 用 `OfClass(具體類別)`，Revit 拒絕。0.7.9 的 `warnings` 其實已經寫了，但驗證步驟只看數量。
- 修法（0.7.10）：收集改為 ①`OfClass(IndependentTag)` ②`OfClass(SpatialElementTag)`（例外訊息建議的基底類別；是否可用**未實機驗證**，失敗時不記警告——0.7.12 已改為記警告）③`OfCategory(OST_RoomTags／OST_AreaTags／OST_MEPSpaceTags)` 補收；依 id 去重，只留 `IndependentTag`／`SpatialElementTag`。預期 `byCategory` 多 `Room Tags: 14`、`tags` 共 89（**未實機驗證**）。

### 30.2 尺寸 `curve` 沒有 `points`＝輸出缺欄位，不是核對腳本錯

- 證據：`dims.json` 15 條尺寸的 `curve` 全是 `{"kind":"Line"}`（沒有 `points`），`check_annot.py` 因此回傳距離 `None`；不是單位或座標系問題。
- 根因：線性尺寸的 `Dimension.Curve` 是**無限長直線**（`IsBound＝false`），`DimensionExporter` 只在 `curve.IsBound` 時輸出端點。
- 修法：`curve` 新增 `isBound`、`pointsKind`。已綁定＝端點（`pointsKind＝endpoints`，同 0.7.9）；未綁定直線＝輸出 `origin`（`Line.Origin`）、`direction`（`Line.Direction`），並以「各段（單段尺寸＝整體）`Origin` 沿 `direction` 的位置 ± 該段長度／2」的最小與最大值算兩端點（`pointsKind＝spanExtent`，純函式 `AnnotationExportMath.SpanExtent`，專案外暫存測試 7 項過）。`stats` 多 `curveSpanExtent`、`curveNoPoints`。
- 離線驗證：用 `annot079` 現有欄位（段 `origin`、`valueM`、參照法向）模擬同一公式，15 條尺寸兩端點到匯出圖面同元件線的最短距離全為 **0.000 ft**（`check_annot.py` C 項 curve：15／15）。這是公式驗證；外掛實際輸出的 `Line.Origin／Direction` 與 `Segment.Origin` 是否與模擬一致，**待實機**（`verify_0.7.10.md`）。
- 注意：這個範圍是「尺寸線本體（含各段）」，不含延伸線（witness line）與引線；延伸線仍由參照重算。
- **points（參照到參照）與圖面尺寸線端點的差（0.7.10 審查發現、0.7.12 以 `annot0710` 離線實證）**：`points` 是參照到參照的尺寸線本體；圖面同一垂直位置的尺寸線在沿線方向兩端各再長 **0.375 ft**（15／15 條，起端、末端都是 0.375，量法：`export_plan` 同元件、與 points 同垂直位置的線沿線方向外框 − points 外框）。這 0.375 ft 是尺寸線兩端的延伸（tick／箭頭外的 Dimension Line Extension 之類），來源參數未查證；要貼圖面線端點請在 `points` 兩端各外延 0.375 ft（本 Revit 檔、本類型 `Linear - 3/32" Trebuchet MS` 的觀察值，換類型要重量）。

### 30.3 尺寸顯示字串 `valueStringDisplay`

- 證據：id 2249020（單段）`valueString＝44' - 4 13/32"`、`valueM＝13.522762`（＝44' - 4.3921"），圖面文字 `44' - 4 3/8"`。4.3921" 取 1/16" 為 4 3/8"、取 1/32" 為 4 13/32"。
- **原因（0.7.12 以 `annot0710/dims.json` 的 `unitsFormat` 實證，取代 0.7.10 的「原因未查證」）**：專案預設單位格式 `projectDefault.accuracy＝0.00260417` ft＝**1/32"**；這 15 個尺寸共用的類型 `Linear - 3/32" Trebuchet MS` 覆寫 `useDefault＝false`、`override.accuracy＝0.00520833` ft＝**1/16"**。`Dimension.ValueString` 走專案預設（1/32"），圖面文字與 `valueStringDisplay` 走類型覆寫（1/16"）。其餘 14 筆（含各段）的 `valueString` 與 `valueStringDisplay` 逐字相同，是因為它們的值剛好是 1/16" 的倍數，兩種精度顯示一樣；只有 2249020 的 4.3921" 落在兩種精度之間。
- 官方方法（RevitAPI 2024.3.60 XML 文件）：`DimensionType.GetUnitsFormatOptions()`（類型的單位格式覆寫，`UseDefault＝true` 表示用專案單位）＋`DimensionType.GetSpecTypeId()`＋`Document.GetUnits()`＋`UnitFormatUtils.Format(units, spec, value, forEditing=false, FormatValueOptions)`（覆寫時 `FormatValueOptions.SetFormatOptions`）。
- 修法：每個尺寸與每段新增 `valueStringDisplay`（用上述方法對 `Value`／`Segment.Value` 格式化，失敗＝`null`）；`valueString` 原值保留。`dimensionTypes[].unitsFormat`＝`{specTypeId, useDefault, override{unitTypeId, accuracy, roundingMethod, suppress*…}, projectDefault{…}}` 供除錯。
- **已驗證（0.7.10 主線實測，2026-12-09 05:31）**：`valueStringDisplay` 15／15 等於圖面文字，2249020 為 `44' - 4 3/8"`。結論：要與圖面一致請用 `valueStringDisplay`，不要用 `valueString`（受專案預設精度影響）。`check_annot.py` C 項改為優先比 `valueStringDisplay`，沒有該欄位才比 `valueString`。

### 30.4 版本與工具（0.7.10）

版本 0.7.10：`ping.version`、`exporter`（`RevitDrawingExport 0.7.10`）；`run_annot.ps1`／`run_grids.ps1` 只認 0.7.10，`run_probe／run_styles／run_section_override` 接受 0.7.10。`check_annot.py`：curve 缺 points 時印「無 points」；數值字串優先比 `valueStringDisplay`。單元測試 99 項（既有，全過）；R24 建置 0 錯誤。步驟見 `verify_0.7.10.md`。

## 31. 0.7.11：`export_view_markers`（唯讀，2026-12-09；0.7.12 改線與文字來源，見 §31.7）

### 31.1 為什麼要做

網頁端 cmp_annot（`notes.md` 第 9 節）：A101 L1 的 Views 類別（剖面線、立面標記、詳圖框）約 2750 ft 線，34% 是剖面線本體、66% 是標頭符號（圓＋箭頭＋編號）；網頁只能從視圖定義推出 1 條剖面線的位置，長度與斷開方式是猜的，13 條 Building Section 只有 1 張有視圖定義。立面標記圓心不是視圖 origin 的函數（南立面離 origin 側向 34 ft、深向 9 ft）。要外掛直接匯出標記元件本身。欄位需求見網頁端 `annotations2d/SCHEMA.md` 第 8 節。

### 31.2 指令

`export_view_markers`，Parameters：`viewId`（或 `viewUniqueId`；必填）、選用 `outPath`（絕對路徑 .json；有給就寫檔並回傳 `{outPath, bytes, stats, view, notes, warnings, elapsedMs}`）。唯讀、不開 Transaction。

輸出頂層：`schema`＝`drawing2d-view-markers`、`version`＝3（0.7.11 是 2：幾何走 `geometry.curves[]`；0.7.12 改 `lines[]`／`texts[]`，見 §31.7；網頁端預留的 v1 是 `views[]` 版）、`units`＝`m`、`source{kind:"plugin-export_view_markers", exporter, document, note}`、`view{id, uniqueId, name, viewType, scale, origin}`、`markers[]`、`types[]`、`stats`、`notes`、`warnings`。

**座標慣例**同 `export_grids`／`export_tags`：點與曲線輸出世界 XY（`xy`，公尺）與視圖座標（`uv`，u 向右、v 向上，相對視圖原點，公尺；÷0.3048＝英呎＝`export_view_2d` 的 `p`）。曲線用 flat 陣列 `[x0,y0,x1,y1,…]`；單點用 `{xy:[x,y], uv:[u,v]}`。

### 31.3 怎麼收（API 對照 RevitAPI 2024.3.60 XML 文件）

| 項目 | 用什麼 |
|---|---|
| 剖面線／詳圖／立面箭頭／callout 的標記元件 | `FilteredElementCollector(doc, view.Id).OfCategory(OST_Viewers)`（Revit 類別名 Views；export_view_2d 的 `bic＝OST_Viewers`） |
| 立面標記（圓） | `FilteredElementCollector(doc, view.Id).OfClass(ElevationMarker)`（類別名 Elevations；`bic＝OST_Elev`） |
| 其他可能類別 | `OST_Callouts`／`OST_CalloutHeads`／`OST_CalloutBoundary`／`OST_ReferenceViewer`（用 `Enum.TryParse` 嘗試，有元件才輸出，`kind＝other`，`stats.extraCategory:*`） |
| Viewer → 它指的視圖 | **API 沒有 Viewer.GetView**。用 doc 內剖面／立面／詳圖／callout 視圖各自的 `Element.GetDependentElements(ElementCategoryFilter(OST_Viewers))` 反查（`view.linkSource＝GetDependentElements`）；對不上才退回「viewer id＋1＝視圖 id」（`idPlusOne(inferred)`，本專案觀察到、非 API 保證，`stats.viewLinkInferred` 計數） |
| 立面標記四個方向 | `ElevationMarker.MaximumViewCount`、`GetViewId(i)`（有視圖＝`enabled`） |
| callout 與父視圖 | `View.IsCallout`、`View.GetCalloutParentId()` |
| 編號文字 | 元件參數 `VIEWER_DETAIL_NUMBER`、`VIEWER_SHEET_NUMBER`；沒有時退回視圖的 `VIEWPORT_DETAIL_NUMBER`、`VIEWPORT_SHEET_NUMBER` |
| 在本視圖的線與文字（**0.7.12 改**） | 0.7.11 用 `Element.get_Geometry(Options{View})`，實測對 Viewer／ElevationMarker **41／41 一條曲線都沒回**（見 §31.7）。0.7.12 改跑一次 2D 匯出（`ViewExporter.ExportData`＝`CustomExporter`＋`IExportContext2D`，與 `export_view_2d` 同一套），依元件 id 把線與文字歸到各記錄的 `lines[]`／`texts[]` |
| 線樣式（0.7.12） | 同 `export_view_2d`：`w／wmm`（Revit 實際輸出線寬）、`pen`（由 cls 與類別物件樣式推定）、`c`、`linePattern`、`cls`、`src` |
| 剖面標頭、斷開顯示等 | 元件類型與視圖的 `ViewFamilyType` 的類型參數（`types[].typeParams` 全部；`types[].known` 取 `SECTION_ATTR_HEAD_TAG／TAIL_TAG／TAIL_LENGTH／TAIL_WIDTH`、`SECTION_BROKEN_DISPLAY_STYLE`、`SECTION_TAG`、`CALLOUT_ATTR_HEAD_TAG`、`CALLOUT_TAG`、`CALLOUT_CORNER_SHEET_RADIUS`、`ELEV_SHAPE`、`ELEV_SYMBOL_ID`、`ELEV_ARROW_FILLED`、`ELEV_ARROW_ANGLE`，值＝`{ft, mm, display}` 或 `{id, name}`；沒有該參數就省略） |

### 31.4 `markers[]` 欄位

每筆（頂層記錄與立面標記 `slots[].viewer`）都是同一種結構：

| 欄位 | 內容 |
|---|---|
| `id／uniqueId／category／bic／typeId／typeName／familyName` | 標記元件摘要（同 export_tags 的元件摘要） |
| `kind` | `section`／`detail`／`callout`／`elevationMarker`／`elevationViewer`（沒有被任何立面標記收走的立面箭頭 Viewer）／`other`／`unknown`（Viewer 對不到視圖）。`callout` 以 `IsCallout` 優先（callout 視圖本身的 `ViewType` 是平面或剖面） |
| `view{id, uniqueId, name, viewType, scale, isCallout, typeId, typeName, origin, right, viewDir, linkSource, parentViewId, parentViewName, parentIsHostView}` | 對應的剖面／立面／callout 視圖；`parentView*` 只有 callout |
| `detailNumber／sheetNumber` | 編號文字（標頭裡的字，如 `1`／`A201`）；查不到為 `null`。`parentViewName`（`SECTION_PARENT_VIEW_NAME`）有才輸出 |
| `params` | 元件全部參數（同 export_grids 的 `DumpParams`） |
| `bbox{min,max}` | `Element.get_BoundingBox(本視圖)`（同 export_tags，座標系未驗證） |
| `lines[]`／`texts[]`（0.7.12；取代 0.7.11 的 `geometry`） | 該元件在本視圖畫出的線與文字，見 §31.7 |
| `derived{…}` | 由視圖定義推出的後備幾何，見下 |

`lines[]`／`texts[]`（0.7.12）：見 §31.7。

`derived`（**不是 Revit 實際畫的線**）：`cropBox{originM, basisX, basisY, basisZ, minM, maxM, active}`（視圖 `CropBox` 原樣）；剖面／詳圖＝`sectionLine{xy,uv}`（`CropBox.Min.X～Max.X` 在原點線上的兩端點，純函式 `ViewMarkerMath.SectionLineFromCrop`）；callout＝`cropPolygon`（`CropBox` 四角，`ViewMarkerMath.RectCorners`）與 `cropShape.loops[]`（`GetCropRegionShapeManager().GetCropShape()` 曲線起點經 `CropBox.Transform` 轉世界；**座標系未實機驗證**）。網頁端實測剖面線實際比 crop 範圍兩端外伸 2.6／9.0 ft，所以 `sectionLine` 只是下限。

立面標記（`kind＝elevationMarker`）另有：`center{xy,uv}`（`Location(LocationPoint)`；沒有就用 `bbox` 中心，`centerSource＝bboxCenter(approx)`）、`isReference`、`maximumViewCount`、`currentViewCount`、`slots[]`＝`{index, enabled, view, viewDir, lookDirXY, lookAngleDeg, lookDirUv, viewerId, viewer}`。`lookDirXY`＝該立面視圖 `ViewDirection` 取反（`ViewDirection` 指向觀看者，看的方向相反；純函式 `ViewMarkerMath.LookDirectionXY`），`lookAngleDeg` 0＝+X、逆時針。`viewer`＝該方向箭頭 Viewer 的完整記錄（有幾何）；`viewerId＝null`＝這個方向的 Viewer 不在本視圖可見清單。

`stats`：`markers`、各 `kind` 數、`lineCount`、`textCount`、`recordsWithLines`／`recordsWithoutLines`、`recordsNotIn2dExport`（有才出現）、`export2dElements`、`export2dLines`、`viewLinkInferred`、`viewerWithoutView`、`extraCategory:*`。（0.7.11 的 `geometryCurves`／`recordsWithGeometry`／`recordsWithoutGeometry` 已移除。）

### 31.5 查不到／未驗證（誠實清單）

| 項目 | 狀況 |
|---|---|
| Viewer／ElevationMarker 的 `get_Geometry(View)` | **已驗證：取不到**（0.7.11 主線實測 41／41 無曲線）。0.7.12 改用 2D 匯出管線，見 §31.7 |
| 標頭裡的文字 | 不是幾何（`get_Geometry` 不含文字）；0.7.12 起由 2D 匯出的 `texts[]` 取得實際畫在圖面上的字，`detailNumber`／`sheetNumber` 仍來自參數 |
| 剖面線「斷開」的位置與長度 | API 沒有直接屬性；若 `lines[]` 有兩段本體線就是實際斷開；沒有則只剩 `types[].known.brokenSectionDisplayStyle`（Broken Section Display Style）與 `sectionTailLength` 供推算 |
| Viewer→視圖對照 | 沒有直接 API，用 `GetDependentElements` 反查（**未實機驗證**能否對到 `OST_Viewers`）；退回 `idPlusOne` 是觀察不是保證 |
| 立面箭頭「是否在本視圖顯示」 | 沒有直接屬性；以 Viewer 是否在本視圖可見清單近似（未驗證）。網頁端 SCHEMA 第 8 節期待的 `IsViewerVisible` 在 RevitAPI 2024.3.60 XML 文件**查不到** |
| `bbox` 座標系、callout `cropShape` 座標系 | 未實機驗證 |
| 連結模型內的標記 | 不收 |
| 圓半徑 | Viewer 若沒有幾何就沒有；有 `Arc` 才有 `arc.radiusM`；立面圓另可用 `export_family_symbols`（`ELEV_SYMBOL_ID` 指的標記族群）取 |

### 31.6 版本與工具（0.7.11）

版本 0.7.11：`ping.version`、`exporter`（`RevitDrawingExport 0.7.11`）。新增 `tools/run_markers.ps1`（`-Port 8974`；只認 0.7.11）、`tools/check_markers.py`（A 數量、B 幾何頂點到匯出同元件線 ≤0.5 ft 的比例、C derived 對照、D 編號文字；`--selftest <export_view_2d.json>` 離線用匯出檔合成輸入驗腳本邏輯）。`run_annot／run_grids` 版本檢查接受 0.7.10 與 0.7.11，`run_probe／run_styles／run_section_override` 接受 0.7.11。單元測試 105 項（新增 `ViewMarkerMathTests` 6 項，其餘既有全過）；R24 建置 0 錯誤。步驟見 `verify_0.7.11.md`。

### 31.7 0.7.12：標記線與文字改取自 2D 匯出管線、編號文字歸屬（2026-12-09）

**0.7.11 主線實測（Snowdon A101 L1，`C:/Temp/drawing2d/mark0711`，`verify_0.7.11.md` 最後一節）**：A 通過（41／41）；B 無法判定——`Element.get_Geometry(Options{View})` 對 41 個 Viewer／ElevationMarker 全部沒有回傳曲線（`recordsWithGeometry＝0`）；D 未通過 27／41。同一視圖的 `export_view_2d` 卻有這 41 個元件的線（共 2096 個頂點）與文字。

**線（B 項）**：`export_view_markers` 內部呼叫 `ViewExporter.ExportData(doc, view, new ExportOptionsEx())`（與 `export_view_2d` 同一套 `DrawingExportContext`、預設選項、同一個 `LineClassifier`），再依元件 id（排除連結模型內元件）把線與文字分給各記錄（含立面標記各方向的 `slots[].viewer`）。
- 代價：`CustomExporter` 不能只針對部分元件，所以**整張視圖都會匯出一次**，耗時實測約 7.9 秒（A101 L1：15111 條線；同次 export_view_2d 約 1.8 秒，多出部分推測來自 BuildViewerToViewMap 掃全專案視圖，未實測）；不寫檔、不開交易、不改模型。2D 匯出失敗時 `warnings` 有一筆、`lines／texts` 為空。
- 每筆記錄新增 `lines[]`：`{uv（flat 視圖座標，公尺；÷0.3048＝export_view_2d 的 p）, w, wmm, pen, c, patternId, linePattern, t, src, cls}`；沒有世界 XY（2D 匯出只給視圖座標）。`texts[]`：`{s（原樣，含結尾 \r）, uv（公尺）, dir, up, h, fh, font, c, ha, va}`（`h`／`fh` 同 export_view_2d，英呎）。
- 移除 0.7.11 的 `geometry` 與 `ReadGeometry`（`get_Geometry` 路徑）。`derived`、`bbox`、`params`、`types` 不變。
- 巢狀元件：只收 id 等於標記元件（含各方向 Viewer）的線與文字。離線資料（`mark0711/export_plan.json`）41 個元件各自都有線、文字也在自己 id 下，沒有看到標頭符號歸在別的元件 id；若實機 `stats.recordsWithoutLines` 不為 0 再查巢狀歸屬。

**編號文字歸屬（D 項，離線以 `mark0711` 實證）**：D 未通過的 14 筆都是「立面標記的各方向 Viewer」，原因是 0.7.11 的 check 把每個方向 Viewer 單獨拿去比自己的文字，但圖面文字不一定畫在 Viewer 上：

| 標記 | 文字畫在哪個元件 | 例（`export_plan.json`） |
|---|---|---|
| 剖面、callout | Viewer 自己（`detailNumber`＋`sheetNumber`，剖面兩端標頭各一份共 4 段） | 677683：`1`／`A301`／`1`／`A301` |
| 立面標記，**外部立面（單方向）** | **標記圓（ElevationMarker，`OST_Elev`）**：`detailNumber\rsheetNumber\r` 與一段 `____`；該方向的 Viewer 文字為空 | 854986（標記）`2\rA201\r`、854987（Viewer，13 線）無文字 |
| 立面標記，**室內立面（四方向）** | `sheetNumber` 在標記圓（`A404\r`）；各方向的 `detailNumber` 在**該方向的 Viewer**（`5\r`、`2\r`、`3\r`、`4\r`） | 1175905（標記）`A404`；2331649／2306133／2331658／1175906 各一位數 |

所以立面標記圓不是「沒有文字」，是方向 Viewer 的 `sheetNumber`／（外部立面的）`detailNumber` 畫在標記圓上。外掛輸出：每筆記錄自己的 `texts[]` 是該元件 id 下實際畫的字；立面標記記錄另附 `labelTexts[]`＝標記圓＋各方向 Viewer 的 `texts` 合併（`{ownerId, ownerBic, s, uv}`），要拿「圖面上這個立面標記顯示什麼」直接讀它。`check_markers.py` D 改為：每筆記錄期望的 `detailNumber`／`sheetNumber`，要出現在「本元件＋所屬立面標記圓＋（立面標記）各方向 Viewer」的匯出文字聯集；並核對外掛 `texts[]` 與匯出圖面同元件文字一致。**離線以 `mark0711`（舊格式）重算 D：41／41**。

**check_markers.py（0.7.12）**：B 改為「匯出圖面有線的標記元件都要帶 `lines[]`，且頂點到匯出同元件線 ≤0.5 ft 的比例 ≥95%（`--min-ratio`）」；`--selftest` 用 `export_plan.json` 合成 `lines[]／texts[]`，A、B（2096／2096）、D（36／36，外掛 texts 一致 41／41）全過，只證明腳本邏輯。

**同版文件小修（0.7.10 審查）**：§28.2／§28.4（Room Tag 收集敘述、`OfClass(SpatialElementTag)` 失敗現在會記 `warnings`）、§29.3／§29.4（單段 `numberOfSegments`＝0 實證 6／6、`hasLeader` 15／15 全 true 不可靠、`globalPoint` 63／63 null、Grid 參照 17 筆無點、`SpotDimension` 未驗）、§30.2（尺寸線本體 vs 圖面線端各 0.375 ft，15／15）、§30.3（`ValueString` 用專案預設 1/32"，類型覆寫 1/16"，已驗證）。`check_annot.py`：無 points 時以 `origin／direction／各段` 備援推算並標「備援」；`valueStringDisplay` 缺或 null 退回 `valueString` 時逐筆印出。

版本 0.7.12：`ping.version`、`exporter`（`RevitDrawingExport 0.7.12`）；`run_markers.ps1` 只認 0.7.12，`run_annot／run_grids／run_probe／run_styles／run_section_override` 接受 0.7.12。單元測試 105 項（無變動，本版新增程式皆依賴 Revit 執行環境，離線以 check 腳本驗證資料處理邏輯）。步驟見 `verify_0.7.12.md`。

## 32. 0.7.13：標籤族群符號、視圖專屬詳圖線、族群符號涵蓋率、探針失敗原因（2026-12-09）

### 32.1 為什麼要做

網頁端第十五輪 A102 L2（view 1350631）驗證（kunyufixr `cmp_annot/notes.md` 第 11 節）找到的外掛缺口：①Window Tags 在 Revit 是菱形，網頁只能用 bbox 畫矩形（召回 68.2%、多畫 36.1%），門標籤實為長圓角也畫成矩形；②L2 有 8 條視圖專屬詳圖線（Lines 類別，4 組 X 記號），GLB 沒有；③`export_family_symbols` 在 L2 只涵蓋 267／1,235；④`run_probe.ps1` 解析回應失敗（中文編碼），且 L2 的 4 個 Plan Region 中 1350650、1607271 量不到。

### 32.2 `export_tag_symbols`（唯讀，不開 Transaction）

> **資料來源注意（0.7.13 審查）**：符號線取自本視圖的 2D 匯出（`ViewExporter.ExportData` 依標籤 id），等於答案圖面的線；族群文件本身的幾何（`get_Geometry`）取不到。因此在同一視圖「貼回吻合」是循環論證，不算獨立驗證；真正有資訊量的是同類型多個實例換算後一致（consistency＝1.0）。要證明泛化需換視圖或比例實測。Wall／Planting 的 `variants` 是在含引線的線上分群，差異多半來自引線，不是符號本身（**0.7.14 已改為先共識過濾再分群，見 §33.2**）。非 0 旋轉、flip、垂直方向標籤未實測（目前處理與未驗證項見 §33.5）。

Parameters：`viewId`（或 `viewUniqueId`；必填）、選用 `outPath`（絕對路徑 .json；有給就寫檔並回傳 `{outPath, bytes, stats, view, notes, warnings, elapsedMs}`）、`tolMm`（同型實例符號線比對容差，模型座標毫米，預設 2）、`consensusFrac`（預設 0.6）、`probeApiGeometry`（預設 true）。

**取法與為什麼不直接讀族群幾何**：標籤（`IndependentTag`／`SpatialElementTag`）是註記元件，`Element.get_Geometry(Options{View})` 對同為註記元件的 Viewer／ElevationMarker 已實測 41／41 取不到曲線（§31.7）；`FamilySymbol` 的族群檔座標要 `EditFamily` 開族群文件（會建立文件、耗時、可能觸發載入，本版不用）。所以走與 `export_view_markers`（0.7.12）相同的路：跑一次 2D 匯出（`ViewExporter.ExportData`），依標籤元件 id 取 Revit 實際畫出的線與填充，再換算成標籤本地座標。好處：族群內 Yes/No 可見性參數、類型參數、細部層級都已由 Revit 套用，輸出的是「這張視圖這個比例下實際畫出的樣子」；代價：整張視圖匯出一次（約 2–8 秒），且不是族群檔裡的原始座標。`apiGeometry` 欄位（每個類型第一個實例的 `get_Geometry` 曲線數）供下次實測確認「標籤也取不到」（預期 `curves＝0`）。

**輸出**（`schema:"drawing2d-tag-symbols"`、`version:1`、`units:"m"`；**頂層 `symbols[typeId].lines` 就是網頁 `TagSymbolPack`**：`Record<string, {lines: number[][]}>`，`typeId` 字串＝`export_tags` 的 `symbolId`）：

| 欄位 | 內容 |
|---|---|
| `view` | `id／uniqueId／name／viewType／scale／origin`（公尺） |
| `symbols[typeId]` | `typeId／typeName／familyName／category／bic／kind`、`instances`（該類型標籤數）、`instancesWithLines`、`lines`（flat `[x0,y0,x1,y1,…]` 陣列的陣列，**公尺、標籤本地座標**）、`lineStyles[]`（與 `lines` 一一對應：`w／wmm／pen／c／linePattern／src／cls`）、`fills`／`fillStyles`（同格式，實心填充）、`lineCount`、`boundsM`、`referenceInstances`、`leaderMode`、`consistency`、`variants[]`、`yesNoInstance`／`yesNoType`、`apiGeometry` |
| `instances[]` | 每個標籤實例到符號的變換：`id／uniqueId／typeId／symbol（＝symbols 的鍵）／category／variant`、`originXy`（tagHead 世界 XY，公尺）、`originUv`（tagHead 視圖座標，公尺）、`rotationDeg`、`scale`（視圖比例）、`flip`（恆 null：標籤不鏡射）、`orientation／hasLeader／leaderEndCondition`、`drawnLines／drawnFills／drawnTexts`、`symbolCoverage`（符號線被該實例實際畫出的線涵蓋的比例）、`extraLines`（該實例畫出、符號沒有的線數＝引線等）、`inExport2d` |
| `stats／notes／warnings` | `tags／tagTypes／byCategory／typesWithoutLines／typesNoLeaderReference／typesConsensus／typesLeaderUnfiltered／tagsWithoutHead／tagsNotIn2dExport／export2dElements／export2dLines／tolMm` |

**座標與貼回**：本地座標原點＝`TagHeadPosition`（標籤元件定位點；房間標籤在框上緣中點，其他標籤在框中心），座標軸已轉回標籤旋轉 0 度（`TagSymbolMath.ToLocal`：先減 tagHead、再轉 −rotation）。**數值＝紙面尺寸×視圖比例**（模型座標；A102 L2 比例 1:96，窗標籤半徑 0.305 m＝1 ft）；`lines÷scale`＝紙面尺寸（跨比例重用時用）。貼回視圖座標：`P ＝ originUv ＋ R(rotationDeg)·(x, y)`（`TagSymbolMath.FromLocal`；網頁的 `TagSymbolPack` 原點＝tagHead，旋轉 0 時就是平移）。

**引線處理**：標籤元件畫出的線包含引線，每個實例不同。`leaderMode`：`noLeaderInstances`（同型有 `HasLeader＝false` 的實例，符號只用它們；最可靠）、`consensus`（同型全部都有引線且 ≥3 個實例：只留「在 ≥ `consensusFrac` 比例的實例也找得到」的線，引線被濾掉）、`unfiltered(…)`（全有引線且不到 3 個：符號可能含引線，未過濾）。同型實例畫出不同符號（實例參數或可見性造成）時分群（`SymbolMath.Cluster`，貪婪）：`variants[]`＝`{index, instances, lineCount, referenceTagId, lines, fills, yesNoInstance, yesNoType}`，`symbols[typeId].lines` 取群 0（實例最多）；`instances[].variant` 標群編號（沒有被分到群的有引線實例為 null）。

**可見性參數的處理**：Revit 匯出時已套用族群的 Yes/No 可見性與類型參數，`lines` 是結果。API 沒有「哪個 Yes/No 參數控制哪條線」的資訊，所以只附各群代表實例的 `yesNoInstance`／`yesNoType`（資料型別 `Boolean.YesNo` 的 Integer 參數，`{名稱: bool}`）供人對照；不做自動對應。

**離線驗證（Snowdon，以 `export_view_2d` 的標籤元件線＋`export_tags` 用 `check_tag_symbols.py --selftest` 的 Python 版演算法合成；只證明做法與腳本，不是外掛輸出）**：

| 視圖 | 標籤類型 | 結果 |
|---|---|---|
| L2（1350631） | Window Tag 2228382（17）、Door Tag 2240266（15）、Room Tag 516732（11）、Wall Tag 1225328（26）＝4 類＝`tags.json` 的 symbolId 集合 | 符號線 276／276 在匯出圖面同元件找得到；Window Tag＝4 條斜線（菱形，外框 ±0.305 m）、Door Tag＝4 條（2 條 5 點折線＋2 條直線＝長圓角，外框 0.914×0.457 m）、Room Tag＝4 條矩形（1.524×0.457 m，tagHead 在上緣中點）、Wall Tag 全部有引線→共識線 4 條矩形（±0.305 m），匯出圖面另有 63 條引線被排除 |
| L1（1350581） | Room 14、Wall 38、Door 33、Planting 4（Boxed）＝4 類 | 356／356；Planting Boxed＝4 條矩形（0.914×0.439 m）；134 條引線被排除 |

**查不到／未驗證**：①`get_Geometry` 對標籤的實際回傳（`apiGeometry` 下次實測填）；②族群檔原始座標（需 `EditFamily`，本版不做）；③非 0 旋轉（`AnyModelDirection` 標籤）的換算符號（轉 −rotation）；④`fills`（A101／A102 的 4 類標籤預期沒有填充，離線資料 0 個；有實心箭頭的標籤型未驗）；⑤連結模型內的標籤不收；⑥引線端的箭頭／圓點是否算進符號：有引線的實例才有，`noLeaderInstances` 模式不含；全有引線型（牆標籤）的共識線也不含，網頁要另畫引線端符號；⑦`tolMm=2` 是依離線 0.02 ft 通過設的，其他比例的視圖未驗。

### 32.3 `export_detail_lines`（唯讀，不開 Transaction）

Parameters：`viewId`（或 `viewUniqueId`；必填）、選用 `outPath`（絕對路徑 .json；回傳摘要）、`includeDetailComponents`（預設 true）、`includeFilledRegions`（預設 false）、`includeDrawn`（預設 true：跑一次 2D 匯出，附逐線線寬並對帳）。

`schema:"drawing2d-detail-lines"`、`version:1`、`units:"m"`；座標同 `export_grids`（`xy` 世界、`uv` 視圖座標，flat 陣列，÷0.3048＝`export_view_2d` 的 `p`）。

| 欄位 | 內容 |
|---|---|
| `curves[]` | `FilteredElementCollector(doc, view.Id).OfClass(CurveElement)` 中的 `DetailCurve`（`DetailLine／DetailArc／DetailEllipse／DetailNurbSpline`，類別 Lines）：`id／uniqueId／kind（Line｜Arc｜Ellipse｜HermiteSpline｜NurbSpline）／elementClass／xy／uv／closed／lengthM`、弧另有 `arc{center, radiusM, isCircle}`（直線＝兩端點；弧與其他曲線 `Tessellate()`；整圓＝unbound Arc 自取 64 點）、`lineStyle{id, name, cat, sub, gsType, pen（Category.GetLineWeight）, c, pat, patName, hiddenInView}`、`category／bic`、`overrides`（視圖對該元件的覆寫，只列非預設：`projLineWeight／projLineColor／projLinePatternId／halftone`）、`drawn[]`（2D 匯出實際畫的線：`uv／w／wmm／pen／c／linePattern／src／cls`） |
| `detailComponents[]` | 視圖專屬詳圖組件（`FamilyInstance`，類別 `OST_DetailComponents`，`OwnerViewId＝本視圖`）：`id／uniqueId／typeId／typeName／familyName／origin／rotationDeg／locationCurve／mirrored／handFlipped／facingFlipped`、`drawn[]`（線取自 2D 匯出，依元件 id） |
| `filledRegions[]` | 選用：`FilledRegion` 的 `id／uniqueId／typeId／typeName／loops[{xy,uv}]`（`GetBoundaries()`，曲線細分） |
| `stats` | `detailCurves／byKind／byLineStyle／modelCurvesSkipped／noGeometry／ownedByOtherView／detailComponents／filledRegions`；有跑 2D 匯出時另有 `detailCurvesWithDrawn／detailCurvesWithoutDrawn／drawnLines／export2dLinesCategory{elements, lines}／detailComponentsWithoutDrawn／export2dElements／export2dLines` |

**對帳**：`stats.export2dLinesCategory`＝2D 匯出裡類別名為 `Lines` 的元件數與線數；通常等於 `detailCurves` 與 `drawnLines`。離線資料：L2（1350631）2D 匯出 Lines 類別 8 個元件、8 條線（每條 2 點直線，`w＝0.0006667 ft＝0.2032 mm`，`pen 1`，`cls＝annotation`），L1（1350581）2 個、2 條；`check_detail_lines.py --selftest`（用匯出圖面合成輸入）兩者通過，只證明腳本邏輯。

**查不到／未驗證**：①`DetailCurve.GeometryCurve` 的座標確實是模型座標且落在視圖平面（預期；`uv` 與 2D 匯出線的距離由 `check_detail_lines.py` B 項核對）；②`ModelCurve`（模型線，非視圖專屬）不輸出（A102 L2 的 8 條是否全是 DetailCurve 未驗，若不是會在 A 項看到「只在匯出圖面」）；③詳圖組件的線全靠 2D 匯出（沒有逐線 API）；④連結模型內的詳圖線不收；⑤Filled Region 的填充圖樣與遮罩（`IsMasking`）未輸出。

### 32.4 族群符號涵蓋率：被哪個條件濾掉（`export_family_symbols`）

**「267／1,235」的分母不是視圖內元件**：離線 `l2/pack/fam.json`（0.7.12）的 `instancesRead＝1235` 是「本視圖主模型＋6 個連結模型的 `FamilyInstance`，過了收集階段者」，`instancesUsed＝267`。skipped 968 筆＝`noCurves` 510（沒有任何曲線的實體族群）＋`nonVertical` 458（基底 z 分量非 0）；收集階段另略過 `subComponent` 76、`viewSpecific` 17（0.7.12 只有總數，沒有類別，且不在 1235 內）。網頁端說的 1,235 與 `export_view_2d` 的 1,233 個元件剛好接近但是兩回事：後者含牆（211）、樓板（19）、樓梯（13）、欄杆（30）與其扶手／頂欄（32／21）… 等**不是 `FamilyInstance` 的元件**（系統族群），它們永遠不會有族群符號（帷幕牆豎框 108、嵌板 49 是 `Mullion`／`Panel`，屬 `FamilyInstance` 子類別，已在下表 noCurves／nonVertical 裡）。

| 原因（離線 L2，0.7.12） | 筆數 | 主要類別（筆） |
|---|---:|---|
| `noCurves`（族群沒有任何曲線，只有實體） | 510 | Supports 103、Duct Fittings 80、Curtain Wall Mullions 71、Structural Framing 56、Curtain Panels 49、Columns 39、Structural Columns 31、Lighting Fixtures 22、**Furniture 15**、Mechanical Equipment 9、Specialty Equipment 8、Windows 7、Site 6、Generic Models 5、Casework 4… |
| `nonVertical`（基底 z 分量非 0，2D 符號貼不上） | 458 | Duct Fittings 99、Pipe Fittings 87、Electrical Fixtures 79、Air Terminals 63、Curtain Wall Mullions 37、Lighting Fixtures 30、Conduit Fittings 27、Electrical Equipment 20… |
| `subComponent`（巢狀子元件，幾何已在父元件內）／`viewSpecific`（詳圖項目等） | 76／17 | 無類別資料（0.7.13 起有） |
| 用到（`used`） | 267 | Plumbing Fixtures 36、Casework 24、Windows 24、Doors 18、Specialty Equipment 17、Lighting Fixtures 62（含連結）、Furniture 8… |

Furniture：`export_view_2d` 有 61 個，其中 8 個有符號、15 個 `noCurves`（共 23 個 `FamilyInstance` 被讀到），其餘 38 個去向**離線資料無法判定**（可能是 `subComponent`、不是 `FamilyInstance` 的家具系統、或連結內 uid 不同），0.7.13 的 `stats.coverage` 會逐類別列出。

**0.7.13 的輸出**（`stats.coverage`，全部新增）：`hostViewElements`／`hostFamilyInstances`／`hostNotFamilyInstanceTotal`／`hostNotFamilyInstance{類別: 數}`（主模型視圖內元件與其中非族群實例者）、`collectSkippedTotal`／`readAttemptedTotal`／`familyInstancesTotal`（＝真正的分母：收集階段略過＋讀取階段）、`used／usedHost／usedLinked／usedByCategory`、`notUsedByReason{"collect:subComponent｜collect:viewSpecific｜collect:annotationCategory｜collect:categoryFilter｜read:noCurves｜read:nonVertical｜read:aboveCutModelLines｜read:noGeometry｜read:error": {類別: 數}}`、`footprintForNoCurvesInstances`／`footprintForNoCurvesEnabled`。`export_family_symbols` 的 `options` 多 `footprintForNoCurves`。

**放寬選項 `footprintForNoCurves`**（Parameters；預設 false，預設行為與 0.7.12 完全相同）：沒有任何曲線（`noCurves`）但有實體的實例，不論類別是否在 `solidFootprintCategories`、不論 `includeSolidFootprints` 是否關閉，都取實體平面輪廓（沿用 `ExtrusionAnalyzer`＋平面面備案）當符號線。只作用於「本來完全沒有符號」的實例，不動已有曲線者；`stats.coverage.footprintForNoCurvesInstances` 回報有多少實例因此取得符號。**風險（0.7.1 實測）**：全類別取輪廓會混入柱、Site、豎框，使 extra 3.2%→15.7%；本選項是否把 Furniture／燈具／設備的召回補起來、多出的線有多少，要實跑 `run_family_symbols.ps1 -FootprintForNoCurves` 與不帶的結果用 `compare_symbols.py` 按類別比對（`verify_0.7.13.md` 步驟 4）。**0.7.13 審查實測：全類別開啟 ALL recall 55.8→10.8、extra 3.1→24.7，0.7.14 起改為可指定類別（`footprintCategories`），見 §33.1**。

**不能放寬**：`nonVertical`（458）：基底 z 分量非 0（燈具、管件、豎框等斜放或垂直面上的元件），平面貼不上，屬 3D 投影，與 0.7.0 結論相同；`subComponent`：幾何已在父元件，另輸出會重複。**牆、樓板、樓梯、欄杆**等非 `FamilyInstance` 元件不在本指令範圍。

### 32.5 Plan Region 探針：1350650、1607271 為何量不到

**現象**（`l2/probe_l2.json`，view 1350631）：4 個區域中 1350641（cut 7.583／下緣 7.333）、2408688（cut 15.083／下緣 13.667）量得到，1350650、1607271 的 `cutFt／bottomFt／bestGuess` 全 null，`note＝"找不到空地（候選 0），此區無法探測"`，`points＝0`、`probes＝[]`。注意與「`planRegions[].viewRange＝null`」是兩回事：後者是 API 讀不到區域的 View Range（§20.4，所有區域都是 null），前者是探針量不到。

**離線可確定的事實**（`l2/export_plan.json` 的 `planRegions`）：1350650＝矩形 8.375×5.5 ft（x −48.75～−40.375、y 40.218～45.718）；1607271＝矩形 9.417×17.365 ft（x −19.177～−9.760、y −14.865～2.5）；裁剪框 ±129×±105 ft，兩區都在裡面。向內縮 0.8 ft 後仍有 6.8×3.9 與 7.8×15.8 ft 的搜尋範圍。所以**不是區域太小、也不是在裁剪框外**。**剩下的可能（未證實）**：格點都被視圖內既有元件的 3D 外框（`Element.get_BoundingBox(null)`，邊界另加 0.6 ft）占住——占用表收的是視圖內所有模型類別元件（排除樓板／屋頂／天花板／房間等），斜向或大型元件（牆、樓梯、欄杆、帷幕牆）的軸向外框會蓋住整個區域。

**0.7.13 的處置**：`PickPoints` 為每個區域記錄原因統計，輸出在 `regions.<id>.reason`（與 `sites[].reason`）：`searchBoxFt／searchSizeFt／stepFt／gridPoints`、被各條件濾掉的點數（`rejectedNotInRegion／rejectedNearBoundary(<0.8ft)／rejectedInOtherRegion／rejectedOutsideCropBox／rejectedByExistingElement`）、`candidates`、`topBlockers{類別#元件id: 次數}`（**0.7.14 改名 `firstHitOwners`：語意是第一個命中的元件歸屬，不是擋住最多格點的元件，見 §33.3**）、`occupancyBoxes`、`mainCause`；`note` 改為「找不到空地（候選 0；格點 N）。主因：…」。**探針的找點規則本版沒有放寬**（沒有證據證明放寬安全：探針與既有元件重疊會影響隱藏線判讀），拿到 `reason` 後再決定（例如對 `topBlockers` 的大型元件改用精確輪廓、或縮小 0.6 ft 邊界）。

### 32.6 `run_probe.ps1` 的中文解析失敗

根因同 §27.6：`$resp = & curl.exe …` 把 stdout 以 console 字碼頁（cp950）解碼成字串，回應裡的中文（`control.bestGuess.basis`「區間內最整的值：…」等 UTF-8）被破壞，`ConvertFrom-Json` 失敗，但結果檔（`outPath`）已由外掛寫出，所以「檔有寫、腳本報錯」。0.7.13 改：ping 與主指令都 `curl.exe … -o <resp 檔>`，再以 UTF-8 `ReadAllText` 讀回（`Read-Utf8Json`，同 `run_grids.ps1`）；並印每個區域的 `note` 與 `reason`。`run_family_symbols.ps1` 同樣改法（0.7.13 的 `stats.coverage.note` 是中文，舊寫法必壞），新增 `-FootprintForNoCurves` 與涵蓋率摘要。

### 32.7 版本與工具（0.7.13）

版本 0.7.13：`ping.version`、`exporter`（`RevitDrawingExport 0.7.13`）；新指令 `export_tag_symbols`、`export_detail_lines`；新純函式 `Core/TagSymbolMath`（`ToLocal／FromLocal／PolyToLocal／ConsensusLineIndexes／Coverage／Bounds`），單元測試 `TagSymbolMathTests` 7 項（共 112 項，全過）；`TagExporter.CollectTags` 抽出供共用。工具：`tools/run_tag_symbols.ps1`＋`tools/check_tag_symbols.py`（A 類型數、B 貼回、C／D 形狀；`--selftest`）、`tools/run_detail_lines.ps1`＋`tools/check_detail_lines.py`（A id 集合、B 位置、C 逐線、D 對帳、E 詳圖組件；`--selftest`）。`run_markers.ps1` 接受 0.7.12／0.7.13，其餘 run 腳本接受 0.7.13。R24 建置 0 錯誤。2026-12-09 06:29 已實機驗證，結果見 `verify_0.7.13.md`。

## 33. 0.7.14：0.7.13 審查次要項（footprint 類別、標籤共識順序、探針隱藏擋路元件、命名與文件）（2026-12-09）

起因：外掛 0.7.13 審查（`review_0713`）。程式可接受、無必修；本版處理審查列的次要項。**2026-12-09 07:23 已在 Snowdon（8974）實機驗證 33.1／33.2／33.3**（原始輸出見 `verify_0.7.14.md` 實測欄；實測值已併入下列各節）；33.5 的旋轉／flip／垂直標籤**仍未實測**。

### 33.1 `footprintCategories`：沒有曲線的實例只對指定類別取實體輪廓（`export_family_symbols`）

**審查數據**（`review_0713/fp_cmp.json` 對 `sym0713_l2/base_cmp.json`，L2、`directFlip`，`compare_symbols.py` 口徑）：整包開啟 `footprintForNoCurves`（全類別）時 ALL recall 55.8→10.8、extra 3.1→24.7；新增符號的類別 extra：Curtain Wall Mullions 27.2、Structural Columns 34.2、Columns 20.3、Site 85.5、Curtain Panels 6.8。逐類別（比對實例數、recall／extra，基準→開啟）：

| 類別 | 實例 | recall | extra | 判讀 |
|---|---|---|---|---|
| Furniture | 8→18 | 100.0→100.0 | 0.0→0.0 | 受益：多 10 個實例有符號，品質不變 |
| Specialty Equipment | 17→21 | 85.6→86.1 | 1.0→3.5 | 小幅受益：recall +0.5、extra +2.4（審查原稿寫「受益」，實際增益有限，數字以此為準） |
| Casework | 24→28 | 69.3→73.9 | 13.2→12.1 | **也受益**（recall +4.6、extra −1.1），但不在審查建議的兩類內，是否一起開下次實測決定 |
| Columns／Structural Columns／Curtain Wall Mullions／Curtain Panels／Site | 0→29／30／49／19／2 | 73.1／97.5／100／100／0.8 | 20.3／34.2／27.2／6.8／85.5 | 基準無符號，開啟後多出大量多畫的線：不要開 |
| 其他（Doors、Plumbing、Lighting、Windows…） | 不變 | 不變 | 不變 | 本來就有曲線，不受影響 |

**新選項 `footprintCategories`**（Parameters；`export_family_symbols`）：

| 值 | 效果 |
|---|---|
| 類別名陣列，例 `["Furniture","Specialty Equipment"]` | 只有這些類別的「沒有任何曲線（`noCurves`）但有實體」實例改取實體平面輪廓；並自動啟用 `footprintForNoCurves`。名稱可寫 BuiltInCategory 名（`OST_Furniture`）或顯示名（`Furniture`），不分大小寫、可省 `OST_` 與空白；內建名拼 `Speciality`、顯示名拼 `Specialty` 視為同一個（`OST_SpecialityEquipment`＝`Specialty Equipment`）。**不做部分比對**（`Columns` 不含 `Structural Columns`）。 |
| `"all"` | 全部類別（＝0.7.13 的 `footprintForNoCurves:true`） |
| `[]`（空陣列） | 關閉 |
| 不給 | 沿用 `footprintForNoCurves` |

相容：`footprintForNoCurves:true` 且沒給 `footprintCategories`＝全部類別（行為同 0.7.13）；`footprintForNoCurves:false` 一律關閉（優先於 `footprintCategories`）。**預設仍關閉**（兩者都不給＝行為同 0.7.12）。**優先序（由高到低）**：`footprintForNoCurves:false`（一律關閉）＞ `footprintCategories`（空陣列＝關閉、`"all"`＝全部、非空陣列＝指定類別並自動啟用）＞ 單獨的 `footprintForNoCurves:true`（全部類別）＞ 預設（關閉）。因此 **`footprintForNoCurves:true` 加 `footprintCategories:[]` ＝關閉**（空陣列在布林值 true 之下仍是關閉）。輸出：`stats.coverage.footprintCategories`（正規前的輸入字串陣列，已排序；`null`＝全部或關閉）、`footprintCategoriesAll`、`footprintForNoCurvesInstances`、`footprintForNoCurvesEnabled`；`options.footprintCategories`。比對函式 `Core/FootprintCategoryMath`（`Normalize／Matches／Describe`，單元測試 `Release0714Tests`）。

**實機驗證（07:23，L2，外掛 0.7.14）**：預設 `footprintForNoCurvesInstances＝0`；`OST_Furniture,OST_SpecialityEquipment` ＝ 19 個實例（used 267→281、types 68→74），`check_footprint_categories.py` 全部通過——Furniture 實例 8→18、recall 100→100、extra 0→0；Specialty Equipment 17→21、recall 85.6→86.1、extra 1.0→3.5；其餘類別全不變；ALL recall 55.8→58.7、extra 3.1→3.2。全類別（`all`／舊布林值）兩者都是 386 個實例、ALL recall 10.8／extra 24.7（與審查數據相同）。Casework 沒有實測。**0.7.15**：未知類別名（拼錯或被命令列拆壞的 `Equipment"`）現在直接報錯（`ArgumentException`，列出不認得的名稱），不再靜默沒有類別符合——07:21 第一次執行 `categories＝"Specialty,Furniture` 被接受、只有 Furniture 生效（15 個實例）就是這個缺口。

**建議**：先只開 `["Furniture","Specialty Equipment"]`（審查數據：Furniture 實例 8→18、品質不變；實機同）。`tools/check_footprint_categories.py` 核對「只動指定類別」；對 0.7.13 離線資料跑會報 Casework（範圍外、反而變好）與 5 個新增類別為範圍外變動、ALL recall 下降——這是預期（那份是全類別開啟的輸出）。

### 33.2 `export_tag_symbols`：共識過濾改在分群之前

**問題（0.7.13，離線 `tagsym0713_l2/tag_symbols.json` 重現）**：全部實例都有引線的類型（Wall Tag 1225328，26 個實例）`leaderMode＝consensus`，但流程是「先 `SymbolMath.Cluster` 分群，再只對第 0 群取共識線」。分群用的線含引線，每個實例的引線都不同，結果 `variants` 碎成 11 群（實例數 8、5、3、2、2、1、1、1、1、1、1；各群線數 4／6／8／11），第 0 群以外的群完全沒濾引線。

**修正**：`TagSymbolMath.ConsensusFilter(sets, tol, minFrac, out refUsed)`：在全部參考實例上選一個參考實例（試前 30 個，取「被保留的共識線最多」者，同數取最前面），用 `ConsensusLineIndexes` 得到共識線，再對**每個實例**只留與共識線吻合（`PolyMatch`）的線，然後用過濾後的線分群。符號線與 `variants[].lines` 都不含引線。實例數 < 3 不濾（同 0.7.13）。`noLeaderInstances` 與 `unfiltered` 模式行為不變。

**共識也會濾掉「出現比例 < `consensusFrac`（預設 0.6）」的線，包括可見性差異線**：若某個類型（consensus 模式）的實例因 Yes/No 可見性參數畫出不同的線（例如只有 40% 實例有的裝飾線），這些線會被當成引線一起濾掉，該類型的 `variants` 也就不會再因它們分群——**不同可見性的實例被併成同一個符號**。要保留可見性差異請調高 `consensusFrac`（降低濾掉的線）或改走 `noLeaderInstances`（同型有沒有引線的實例）。

**實機驗證（07:23）**：L2 Wall Tag（1225328，26 實例，consensus）`variants＝1`（各群實例 [26]、線數 [4]；過濾前參考實例線數 [6,6,6,6,6,8,8,6]，`consensusReferenceTagId＝2246528`），0.7.13 是 11 群；L1 Wall Tag（38 實例）`variants＝1`（過濾前 [6,6,8,6,6,6,6,10]、參考 2227005）；Planting Tags Boxed 2288901（4 實例）`variants＝1`（過濾前 [19,19,7,10]、參考 2289996）。符號線取自答案圖面，貼回 L2 276／276、L1 356／356（100.0%）。**先過濾再分群的順序在 Revit API 層（`TagSymbolExporter`）**，單元測試只蓋純函式 `ConsensusFilter`；順序有沒有寫對，只有部署後 `check_tag_symbols.py` 的 E 項看得出來（上列實測 E 項 OK）。新輸出：`symbols[typeId].consensusReferenceTagId`、`linesBeforeConsensus[]`（各參考實例過濾前的線數）。`check_tag_symbols.py` 增 E 項：共識類型的 `variants` 數超過 `max(2, 參考實例/5)` 視為過濾沒生效；對 0.7.13 離線資料報 FAIL（11 > 6），預期 0.7.14 實機輸出通過（variants ≈ 1）。

### 33.3 `probe_plan_regions`：`firstHitOwners` 改名、`hideBlockers` 選項

- **改名**：`regions.<id>.reason.topBlockers` → **`firstHitOwners`**。原名稱會讓人以為是「擋住最多格點的元件」，實際是占用判斷依序比對外框時**第一個命中的元件**的歸屬次數（`break` 在第一個命中，其他同時重疊的元件不計）。舊欄位 `topBlockers` 內容相同、保留一版並加 `topBlockers_deprecated` 說明，**0.7.15 已移除**（輸出只剩 `firstHitOwners`）；`note` 的主因文字改為「第一個命中最多：…」。
- **新選項 `hideBlockers`**（Parameters；預設 false）：據點（對照組與各區域）一批放不滿 `batchPerSite` 個探針時，不再被視圖內既有元件外框擋住：放寬占用判斷（沒有占用外框）重新選點，找出與每個選中點的探針（長 `probeLenFt`＋0.6 ft 邊界）重疊的**全部**元件（`ProbeMath.BoxesHit`，不只第一個），在 TransactionGroup 內的一個 Transaction 以 `View.HideElements` 暫時隱藏（已隱藏者與 `Element.CanBeHidden` 為 false 者略過，整批失敗改逐一），再照原流程量測，結束 `TransactionGroup.RollBack`——**文件不留任何修改**。放寬後點數沒有比原來多的據點（例如區域本身太小）維持原樣。
- **輸出**：頂層 `hideBlockers{enabled, sitesRelaxed[{kind, regionId, pointsBefore, pointsAfter, hiddenElements, owners[]}], requestedElements, hiddenElements, alreadyHidden, cannotBeHidden, hideFailed, restoredAfterRollback, stillHiddenAfterRollback, note}`；`options.hideBlockers`；被放寬據點的 `reason.hideBlockers`（人話：隱藏了哪些元件）與 `reason.reasonBeforeHide`（放寬前的原因統計）、`note`＝「空地不足，已暫時隱藏 N 個擋路元件後量測」。**`note` 寫「第一個命中最多」的句子只在主因是被既有元件外框占住時出現**（空地不足、區域太小、離邊界不足等主因不會有）。`restoredAfterRollback`＝RollBack 之後逐一對 `Element.IsHidden(view)` 核對，仍隱藏者數量在 `stillHiddenAfterRollback`（並寫 `warnings`）。`modelElementCount.unchanged`、`rolledBack` 仍是文件未改的判準。
- **實機結果（07:23，L2，外掛 0.7.14，56.8 秒）**：文件未改（元件數 34509→34509、`rolledBack`）；要求隱藏 47、實隱藏 36、`cannotBeHidden＝11`、`hideFailed＝0`、`restoredAfterRollback＝true`、`stillHiddenAfterRollback＝0`；原本量得到的 1350641、2408688 前後相同；**1607271 量到了**（cut [16.0521,16.0833]、bottom [15.8333,15.8646]、`confidence＝high`、隱藏 14 個）；**1350650 仍量不到**（隱藏 33 個後 12 點×64 切片全 none，原因見 §34）；對照組 `controlMatch＝true`。`check_probe_hide.py` 全部通過。
- **預期（離線 `probe0713_l2.json` 推論，實機已驗證如上）**：1350650（28 格點、占用 18、離邊界不足 10）與 1607271（128 格點、占用 124、離邊界 4）放寬後各有候選點；擋路元件是樓梯 881948、746421（外框為軸向，斜樓梯外框遠大於實際）。**未證實**：隱藏樓梯後該區域的剖切面／下緣量得到正確值；`View.HideElements` 在這些視圖（有視圖樣板時）是否被允許；hide 交易在 `ProbeFailuresPreprocessor` 之下的行為。探針是 DirectShape 長方體，不依賴被隱藏元件的幾何，理論上隱藏只會移除「探針線與既有元件線重疊」的干擾。
- `tools/run_probe.ps1 -HideBlockers`、`tools/check_probe_hide.py`（before／after 比對：文件未改、已還原、原本量得到的區域值不變、原本量不到的區域是否量到、controlMatch；`--selftest` 合成 after 驗證判斷邏輯）。

### 33.4 `lineStyle.pen` 與 `drawn[].pen` 的意義差別（`export_detail_lines`；`export_family_symbols`／`export_tag_symbols` 同）

| 欄位 | 來源 | 意義 | 能不能直接當紙面線寬 |
|---|---|---|---|
| `lineStyle.pen`（符號線 `lineStyles[].pen`、`export_family_symbols` 的 `pen`） | API：`GraphicsStyle` 的類別／子類別 `Category.GetLineWeight(GraphicsStyleType)` | 該**線樣式在「物件樣式」設定的筆號**（1–16，名目值）。不受視圖覆寫、視圖樣板、元件層級覆寫影響；與視圖比例無關。 | 否：筆號→毫米要查專案線寬表且隨比例改變（§26.3），API 沒有表。 |
| `drawn[].pen`（`export_view_2d` 的 `lines[].pen`） | 2D 匯出：`LineProperties` 只有寬度，`pen` 由 `cls`（cut／projection／annotation）＋類別物件樣式筆號**推定**（§2；切投影筆號相同時 `unknown` 也可定；其餘省略） | 這條線**實際畫出時**被推定使用的筆號；視圖覆寫（類別／元件）改了線寬時，`w／wmm` 是真值、`pen` 可能與之不符（元件層級線寬覆寫不反映在 `pen`）。 | `w／wmm`（紙面毫米）才是；`pen` 只是索引。 |

兩者相同＝沒有覆寫且 `cls` 推定正確（A102 L2 的 8 條詳圖線：Medium 6 條、Thin 2 條，`drawn.pen` 1，`w＝0.2032 mm`）；不同＝視圖覆寫或推定錯，**以 `drawn[].w／wmm` 為準**。網頁畫線寬用 `drawn`；`lineStyle.pen` 只用來辨識「這是哪種線樣式」。

### 33.5 標籤：非 0 旋轉、flip、垂直方向目前怎麼處理（`export_tag_symbols`）

| 情況 | 目前處理 | 狀態 |
|---|---|---|
| 非 0 旋轉 | `rotationDeg＝RotationAngle`（弧度轉度，逆時針為正）；符號線以 tagHead 為原點、轉 −rotation 換成本地座標（`TagSymbolMath.ToLocal`）；貼回 `P＝originUv＋R(rotationDeg)·(x,y)`（`FromLocal`）。單元測試證明 `ToLocal／FromLocal` 互為反運算、旋轉 90 度的標籤與不旋轉的標籤換算後一致（合成資料）。 | **未實測**：A101／A102 的標籤旋轉皆 0（離線資料）；`RotationAngle` 對 `SpatialElementTag`（房間標籤）與 `IndependentTag` 的定義是否一致、是否含視圖方向、與 2D 匯出實際畫的線旋轉是否同號，沒有實機資料。 |
| flip（鏡射） | `instances[].flip` 恆 `null`：假設標籤不鏡射，不做鏡射等價分群。 | **未實測**：標籤族群可有鏡射（Mirror）元件與「翻轉」控制（Flip 手把改的是引線／文字位置，不是鏡射元件）；API 沒有標籤的鏡射狀態，需實機找一個鏡射過的標籤對照。 |
| 垂直方向 | `instances[].orientation＝TagOrientation.ToString()`（`Horizontal`／`Vertical`／`AnyModelDirection`）只輸出字串；垂直標籤的旋轉由 `RotationAngle` 一併帶（若 API 把垂直折進角度則換算自然成立，否則會差 90 度）。 | **未實測**：離線資料沒有垂直標籤；`check_tag_symbols.py` 的 B 項（貼回吻合度）遇到非 0 旋轉或垂直標籤時是第一個能抓出換算錯誤的地方，**實機請找一個旋轉／垂直的標籤驗證**（`verify_0.7.14.md` 步驟 4）。 |

### 33.6 版本與工具（0.7.14）

版本 0.7.14（2026-12-09 07:23 實機驗證，見上）：`ping.version`、`exporter`（`RevitDrawingExport 0.7.14`）。新純函式：`Core/FootprintCategoryMath`（`Normalize／Matches／Describe`）、`TagSymbolMath.ConsensusFilter`、`ProbeMath.ProbeHitsBox／BoxesHit`；單元測試 `Release0714Tests` 17 項（共 129 項，全過）。工具：`run_probe.ps1 -HideBlockers`、`run_family_symbols.ps1 -FootprintCategories`、`check_footprint_categories.py`、`check_probe_hide.py`、`check_tag_symbols.py` E 項（皆含離線 `--selftest` 或可對 0.7.13 離線資料跑）；其餘 run 腳本接受 0.7.14。R24 建置 0 錯誤。步驟 `docs/verify_0.7.14.md`。

## 34. 0.7.15：0.7.14 實機結果收尾（參數引號、探針量不到的原因、`topBlockers` 移除）（2026-12-09）

起因：0.7.14 在 Snowdon（8974）實機（07:21–07:23）與審查（`review_0714`）。**本版新增的 `widenScanFt`、`reason.unmeasured`、未知類別名報錯尚未實機驗證**；實機步驟見 `verify_0.7.15.md`。

### 34.1 `probe_plan_regions`：區域「放了探針卻全部不顯示」（1350650）

**0.7.14 實機資料**（`probe0714_l2_hide.json`，view 1350631＝L2，GenLevel 標高 8.0833 ft，預設掃描範圍＝標高 −2～+14＝6.0833～22.0833 ft）：1350650 隱藏 33 個擋路元件後選了 12 個點，`sites[].probes` 64 個粗掃切片（步距 0.25 ft）**全部 `status＝none`、`lines＝0`、`fills＝0`、`error＝null`**，沒有精修切片；`failures` 全空、`probesLostToFailures＝0`、`unmeasuredProbes＝0`、`warnings＝[]`。同一批 1607271 有 48 個 `proj`＋32 個 `none`（cut 16.0677、bottom 15.8333；視圖範圍只有 0.25 ft 厚）。

**這份資料能推論的**：探針有放、量測沒出錯（不是 `error`／`unknown`），但掃描範圍內任何高度、12 個點都看不到探針。Plan Region 可以有自己的 View Range（這個專案另外 3 個區域的 cut 分別是 7.58、15.08、16.07 ft，與視圖的 12.08 差很大），所以 **最可能（未證實）是 1350650 的剖切面／下緣整個落在 6.08～22.08 ft 之外**；其次是探針被更高的實心元件遮住、或選到的點落在區域顯示範圍外。資料不足以區分，需要擴大掃描範圍重量才能判定。

**0.7.15 的處置**：
- 區域據點「有放探針、所有切片都 `none`」時，`regions.<id>.reason` 加 **`unmeasured`**（人話：量過的範圍、可能原因、怎麼重量）與 **`scanFtMeasured`**（`[最低 z0, 最高 z1]`），`note` 加「有放探針但所有高度切片都不顯示（見 reason.unmeasured）」。對照組不加。
- 新選項 **`widenScanFt`**（英呎，預設 0＝關閉＝行為同 0.7.14，範圍 0–200）：粗掃後，若區域據點全部 `none`，在原掃描範圍上下各補 `widenScanFt` 英呎的切片（同步距）再量一輪（只量這些據點；在同一個 TransactionGroup 內、仍受 `maxProbes`／`maxSeconds` 限制），然後照原流程精修。擴大後 `reason.unmeasured` 會註明擴到哪裡（擴大後的範圍）；仍全部不顯示表示①（範圍外）的機率降低，優先查「被遮住」與「點不在顯示範圍」。
- 命令列：`run_probe.ps1 -RegionIds "1350650" -WidenScanFt 20 -HideBlockers`（`-ZMinFt`／`-ZMaxFt` 手動指定絕對高程範圍亦可，指令參數 `zMinFt／zMaxFt／regionIds` 原本就有）。
- `check_probe_hide.py` D 項：仍量不到的區域，若 `sites[].probes` 全 none，印出量過的範圍與重量指令。

### 34.2 其他

- **`reason.topBlockers`／`topBlockers_deprecated` 已移除**（0.7.14 預告）；只剩 `firstHitOwners`。
- **`footprintCategories` 未知類別名直接報錯**（見 §33.1）：`FootprintCategoryMath.Unknown`（對 `BuiltInCategory` 列舉名正規化比對，不做部分比對）；顯示名只認英文（本機化的顯示名請改用 `OST_` 名）。
- **`run_*.ps1` 全部 `PositionalBinding=$false`**：`pwsh -File` 呼叫時，命令列把引號內有空白的值拆開（`Furniture,"Specialty Equipment"` → `Furniture,Specialty` 與 `Equipment"`），多出的字串過去默默落進位置參數 `-FsSymbols`；現在會直接報「找不到接受位置參數的…」。`run_family_symbols.ps1` 的 `-Categories`／`-FootprintCategories`／`-SolidFootprintCategories` 以 `;`（或 `,`）分隔，項目含引號字元就報錯；`-FsSymbols` 檔案不存在就報錯。其他 run 腳本沒有陣列參數。
- 版本 0.7.15；單元測試 132 項（新增 `Release0715Tests` 3 項）；R24 建置 0 錯誤。


## 35. 0.7.16：`export_view_2d` 的 `viewRangeOverride`（暫改 View Range 後匯出、RollBack）、詳圖弧線檢查（2026-12-09）

起因：①網頁要驗證「4 呎帶從 Bottom 量起」這條規則，需要 **Bottom ≠ View Depth** 的平面；Snowdon 候選平面（L3、L4、Lobby、Café、Mezzanine、Toilet、Parking）Bottom 都＝View Depth，沒有現成的視圖（07:59）。②P0（停車層）`check_detail_lines.py` B 項只有 30.7% 命中（07:36 實機）。**本版新增項尚未實機驗證**；步驟見 `verify_0.7.16.md`。

### 35.1 `viewRangeOverride`（Parameters；`export_view_2d`；只限平面類視圖 `ViewPlan`）

```json
"viewRangeOverride": { "topOffsetFt": 7, "cutOffsetFt": 4, "bottomOffsetFt": 0, "depthOffsetFt": -4 }
```

| 鍵 | 對應平面 | 意義 |
|---|---|---|
| `topOffsetFt`／`cutOffsetFt`／`bottomOffsetFt`／`depthOffsetFt` | top／cut／bottom／viewDepth | **相對視圖 GenLevel 的偏移（英呎）**；該平面的參照樓層改成 GenLevel、offset＝此值。省略或 `null`＝這個平面不改（維持原模式、原參照樓層、原偏移） |

- **與既有 `viewRange`（§16）的差別**：`viewRange` 用毫米、可指定任意樓層，走「複製視圖→套覆寫→匯出→RollBack」（匯出的是暫存複製視圖）；`viewRangeOverride` 用英呎、一律相對 GenLevel，**直接暫改來源視圖本身**（不複製視圖），匯出後 RollBack。兩者**不可併用**（也不可與 `section` 併用）、不可與 `probePlanRegions` 併用（後者略過並在 `warnings` 說明）。
- **流程**（`ViewExporter.ExportWithViewRangeOverride`，寫法同探針 `hideBlockers`）：讀原 View Range（`viewRangeOriginal`）→ **先驗證合法性（不動文件）** → `TransactionGroup` 內一個 Transaction：`PlanViewRange.SetLevelId／SetOffset`＋`ViewPlan.SetViewRange`、`doc.Regenerate()`、讀回比對要求值 → `CustomExporter.Export(同一個視圖)` → `finally` **一定 `TransactionGroup.RollBack()`**（匯出例外、讀回不符的例外路徑也是；失敗重試一次）→ RollBack 後**重新讀回** View Range（與視圖樣板 id）與原值核對 → 寫檔。**文件不存檔、不留任何修改。**
- **合法性檢查**（`ViewRangeOverrideMath.Validate`）：把要求值蓋過現值後，依 top、cut、bottom、viewDepth 的順序，**有高度的平面必須不增**（相等可以；例如 Snowdon 的 Bottom＝View Depth）。違反（depth 高於 bottom、bottom 高於 cut、cut 高於 top…）→ 直接回錯誤（`ArgumentException: viewRangeOverride：View Range 不合法：viewDepth（2 ft，要求值）高於 bottom（0 ft，要求值）…未改文件`），**不動文件、不匯出**；比較對象若是沒要求的平面，訊息標「現值」。現值是 unlimited 或讀不到絕對高度的平面不參與比較（只會被 Revit 自己的檢查擋）。
- **其他輸入檢查**（一律 `ArgumentException`，不默默略過）：不認得的鍵（訊息列出可用鍵）、值不是數字、NaN／無限大、`|值| > 1000`、物件裡一個有效鍵都沒有、視圖不是 `ViewPlan`、視圖沒有 GenLevel。
- **視圖樣板**：先不脫離樣板直接改；若讀回與要求不符且視圖有樣板，**暫時脫離樣板**（同 §16；視圖保留樣板當下的設定）後重套，仍不符就丟錯誤（已 RollBack）。樣板脫離寫在 `viewRangeOverride.templateDetached`、`notes`，並核對 RollBack 後視圖樣板 id 與原值相同。
- **輸出**（回應與 JSON 檔；沒用 `viewRangeOverride` 時這些欄位都不出現）：
  - `view.viewRange`（回應頂層 `viewRange`）：**匯出當下**的值（＝已套要求值）。
  - `view.viewRangeOriginal`（回應頂層 `viewRangeOriginal`）：改之前的原始 View Range（同 `viewRange` 格式）。
  - `view.viewRangeOverride`（回應頂層 `viewRangeOverride`）：`{requestedOffsetFt: {top?, cut?, bottom?, viewDepth?}, applied, viewRangeRestored, templateDetached, notes[]}`；`viewRangeRestored`＝RollBack 後重新讀回的 View Range（與視圖樣板 id）與原值相同。回應頂層另有 `viewRangeRestored`（同值）。
  - `view.rolledBack`／回應 `rolledBack`＝RollBack 成功**且** `viewRangeRestored`＝true **且**模型元件數不變。**任一不成立 → 回應 `Success＝false`**（`Error`「暫改的 View Range 未確認復原…」，`Data` 仍附完整結果與 `warnings` 供診斷），呼叫端要視為失敗並檢查 Revit 文件（關閉不存檔最安全）。
  - `overrideLog`：逐平面「viewRangeOverride.bottom＝GenLevel（L2）+ 0 ft」。
- **離線已證明**（單元測試 `Release0716Tests`）：參數解析、合法性檢查（含 Snowdon L2 的 bottom 0／depth −4 為合法、depth 高於 bottom／bottom 高於 cut／cut 高於 top 為錯誤、unlimited 平面不擋）、讀回比對、RollBack 後還原比對、JSON 輸出欄位。**未實機驗證**：`PlanViewRange.SetViewRange` 在視圖上直接改是否被視圖樣板／相依視圖擋、RollBack 後讀回是否真的還原（外掛有自我核對，但 `check_view_range.py` E 項才是獨立證據）、改 View Range 後 `CustomExporter` 的輸出是否符合預期（網頁驗證 4 呎規則要的正是這個）。
- **工具**：`tools/run_view_range.ps1`（`-ViewId 1350631 -BottomOffsetFt 0 -DepthOffsetFts "-4;-8" -Port 8974`：base → 各 depth → invalid → base_after）、`tools/check_view_range.py`（A 輸出 `viewRange`＝要求值（要求值取自 `body_*.json`）、B 沒要求的平面不變、C `viewRangeOriginal`＝baseline、D 回應 `rolledBack`／`viewRangeRestored`、E 改完再匯出＝baseline（view range 與元件／線／文字／填色數）、F 不合法組合被拒；`--selftest <export_view_2d.json>` 離線合成 8 個案例）。

### 35.2 `check_detail_lines.py` B 項：弧線改比「弧上的點」

**0.7.15 實機（07:36，P0 停車層，`C:/Temp/drawing2d/p0/detail/`）**：25 條詳圖線（18 條 `<Hidden Lines>` 弧、其餘直線），條數、線寬（C、D 項）全對，但 B 項 231 個頂點只有 71 個（30.7%）落在匯出圖面同元件線 0.02 ft 內。**根因（離線重現）**：外掛 `export_detail_lines` 的弧頂點是依弧**取樣**（例：2150263 有 24 點、R＝4.14 m；2151510 有 13 點、R＝48.768 m，全在真弧上），而 2D 匯出（`CustomExporter`）把同一條弧**切成很少的弦**（2150263 只有 7 點、2150264 與 2151510 只有 4 點），弦與弧的距離（矢高）遠大於 0.02 ft；原本「點到折線距離」量的是點到弦，必然不吻合。條數、線寬、頂點的位置都沒錯，是比對方法對弧不適用。

**修正**（只改驗證腳本，外掛輸出不變）：詳圖線 `kind＝Arc` 且有 `arc.center.uv`／`arc.radiusM` 時，改量「點到通過 2D 折線各頂點的圓弧」的距離——2D 折線每兩個相鄰頂點之間，取圓心＝`arc.center`、半徑＝`arc.radiusM` 的短弧；點在該弧的角度範圍內＝`|到圓心距離 − 半徑|`，範圍外＝到弧端點。另加 **B2**：弧的 2D 折線每個頂點本身也要在這個圓上（容差同 `--tol-ft`），否則 FAIL。非弧（直線／折線）仍用點到折線距離。

**離線結果**：P0（`p0/detail`）**231／231（100.0%）**，其中 18 條弧 217 個頂點全部命中、B2 的 72 個 2D 折線頂點 0 個不在圓上，結果「全部通過」；L1（`detail0713_l1`）4／4、L2（`detail0713_l2`）16／16、L3（`l3/detail`）8／8，皆「全部通過」（與修改前相同，它們沒有弧）；`--selftest` 通過。

### 35.3 其他（0.7.15 審查小修）

`verify_0.7.14.md` E 項補實測（1350641、2408688 前後相同，容差 0.02）與「先過濾再分群的順序在 API 層，單元測試只蓋純函式」；`verify_0.7.15.md` 「−11.9」改「−13.9」（掃描範圍 6.0833−20）、B 項註明驗收用 JSON 鍵檢查、不要字面 grep；`Commands.cs` `0.02||` 補空白。所有 `run_*.ps1` 的版本檢查接受 0.7.16。

### 35.4 版本與工具（0.7.16）

版本 0.7.16：`ping.version`、`exporter`（`RevitDrawingExport 0.7.16`）；新純函式 `Core/ViewRangeOverrideMath`（`Parse／CurrentRelative／Validate／Mismatches／Same`），單元測試 `Release0716Tests` 19 項（共 151 項，全過）；R24 建置 0 錯誤。新工具 `run_view_range.ps1`、`check_view_range.py`；`check_detail_lines.py` 改 B 項。步驟 `docs/verify_0.7.16.md`。

## 36. 0.7.17：`export_cut_patterns`（切面填充圖樣）、0.7.16 審查小修（2026-12-09）

### 36.1 動機與離線證據

網頁第二十、二十一輪審查：停車層 P0 的 Walls 少 17.1%，未命中 449.7 ft 中 96.8% 是 < 1 ft 的兩點 projection 線，86% 在 Foundation 24"、約 10% 在 Core Concrete 12"／18"。L3 Walls 缺口（未命中 84.5 ft 中 Solar Wall 57%、Core 12" 37.6%）**未解釋**（Solar Wall 短線只 6.5 ft，不是 L3 Walls 缺口主因；0.7.17 曾推論 Solar Wall、Core 12" 同樣，實機不支持，見 §37.5）。**P0 這批短線就是材料切面填充圖樣（Concrete，FillPatternElement 21874）的虛線段**：Revit 的 `Export2DGeometricObjectsIncludingPatternLines`（外掛預設開）把圖樣線輸出成短 `projection` 線，網頁沒有圖樣定義就畫不出來。

離線推估（`check_cut_patterns.py --estimate`，輸入 `p0/export_plan.json`、`l3/export_plan.json`，比例 1:96）：

- P0 的 Concrete（21874，`target＝Drafting`，13 組 FillGrid）：5420／5438 條短線（99.7%）的方向配得上某一組 FillGrid（13 個角度 7.5°、21°、37.5°、46.18°、50°、71.45°、96.64°、100.45°、137.5°、146°、147.5°、171.18°、175°）；**垂直間距＝|offset|×比例（紙面英呎×96）**：實測／預期 1.000～1.004（例：50° 組預期 1.8874 ft、實測 1.8896 ft；37.5° 組 0.8215／0.8218 ft）；dash 長（短線長度 95 百分位）＝segments 第一段×96（0.240、0.192、0.204、0.360、0.306、0.288、0.106 ft），與預期逐組相同。
- **相位**：以圖樣 origin×96 當線族起點，13 組的相位偏差都 ≤ 0.002 ft、集中度 R＝1.000＝**Drafting 圖樣的原點就是視圖 uv 原點（0,0，單位模型英呎＝紙面英呎×比例）**，所有元件共用同一個原點（不隨元件移動）。P0 視圖原點 xy＝(0,0)，所以此視圖分不出「跟視圖」或「跟模型座標」；L3 同樣 R＝1.000（見 `verify_0.7.17.md` 待實機區分）。
- 以此假設重建並逐線核對（`--check - … --from-export`）：P0 **5420／5446 條（99.52%）命中**（方向不符 24、垂直超差 2、落在空白段 0）；L3 763／875（87.20%）——**Concrete 709／725（97.79%）**，拉低整體的是別的圖樣：Wood - Finish 13／49（26.5%）、Crosshatch 0／36、Sand 41／65（63.1%）；這三種圖樣所屬元件的短 projection 線有一大部分不是圖樣線（元件是帷幕牆豎框、Rainscreen 外牆、柱等；Crosshatch 是連續線，不會產生 < 1 ft 的圖樣短線），**原因未逐一查證**。Diagonal Crosshatch（CMU 牆）是連續線，沒有 < 1 ft 的短線可估（`--short-ft` 要調大才看得到，會混入真實幾何）。
- 結論：**網頁只要拿到 FillGrid 定義與解析後的圖樣 ID，就能自己重建這批短線**（`check_cut_patterns.py` 的 `recon_dashes` 即參考實作：每組 FillGrid 的第 k 條線通過 `origin＋k×(shift·d＋offset·n)`，依 `segments` 交替「線段、空白」；多邊形用切面線的奇偶規則裁剪）。以上都是離線推估，**export_cut_patterns 的輸出與實機對照要等部署後**（見 `verify_0.7.17.md`）。

### 36.2 指令 `export_cut_patterns`（唯讀）

```json
{"CommandName":"export_cut_patterns","Parameters":{"viewId":1350555,"outPath":"C:/Temp/drawing2d/cp/v1350555_cut.json","elementIds":[679356],"maxElements":5000}}
```

| 參數 | 意義 |
|---|---|
| `viewId`／`viewUniqueId` | 必填 |
| `outPath` | 絕對路徑 `.json`；有給就寫檔，回應只回摘要（`view`、`stats`、`warnings`、`elapsedMs`） |
| `elementIds` | 只輸出這些元件 id（省略＝全部被剖切元件） |
| `maxElements` | 輸出元件上限（預設 5000），超過只計入 `stats.skippedByMax` |

做法：內部以與 `export_view_2d` 相同的 `CustomExporter` 匯出一次（不寫檔、不改文件、不開交易）找出「有任何 `cls＝cut` 線的元件」，再逐元件讀 Revit API。**被剖切元件的定義與 `export_view_2d` 完全一致**（`cut` 類別線是推定值，信心中，見 §3）。

輸出（schema `revit-cut-patterns` v1，單位英呎）：

- `view`：`id／uniqueId／name／viewType／scale／templateId／frame{origin,right,up,viewDir}`（模型座標，供網頁把 Model 圖樣換到視圖 uv）。
- `cutElements[]`：`id／uid／cat／family／type／host／docTitle／bbox3d／levelName`、`cutLines／projectionLines／shortProjectionLines`（`shortProjectionLines`＝長度 < 1 ft 的 projection 線，疑似圖樣虛線段）、`overrides{element?, category?, filters[]}`（每項 `{fg, bg}`＝`{patternId, color, source, visible}`；**只有主模型元件**，連結元件見 `overridesNote`）、`hasOverride`、`parts[]`、`summary`（第一個有圖樣的層，核心層 `Structure` 優先）。
  - `parts[]`：一般元件 1 個（`role＝self`）；**堆疊牆**每個成員牆各 1 個（`role＝stackedMember`）。`source＝compoundStructure`（牆／樓板／屋頂／天花板類型的複合結構，逐層：`index／function／widthFt／widthMm／materialId／materialName／materialCut{fg,bg,materialColor}／resolved{fg,bg}`）或 `materialIds`（沒有複合結構的元件，列 `GetMaterialIds(false)`，最多 12 個）。
  - `resolved.fg／bg`：`{patternId, color, source, visible?}`；沒有任何來源指定圖樣＝`null`。**優先序（推定）：元件覆寫＞過濾器覆寫（依視圖過濾器順序，先出現者勝）＞類別覆寫＞材料切面圖樣**（`CutPatternMath.ResolveSlot`，單元測試蓋）。複合結構時元件／類別／過濾器覆寫對**所有層**生效（推定）。
  - `visible`：`OverrideGraphicSettings.IsCutForegroundPatternVisible／IsCutBackgroundPatternVisible`；`false`＝覆寫把該圖樣設成不顯示，`resolved` 照實輸出不排除，網頁自行判斷。材料與型別沒有這個旗標（欄位不出現）。
- `patterns{<id>}`：只含被引用的圖樣。`name／target（Drafting|Model）／solid／basis（view|model）／alignment／grids[]`。`grids[]`：`angleDeg／originU／originV／shiftFt／offsetFt／segmentsFt`（API 原值，Drafting＝紙面英呎）與 **`spacingModelFt`（|offset|，Drafting ×比例）／`shiftModelFt`／`segmentsModelFt`**（已換成模型英呎，網頁直接用）。`segments` 交替「線段、空白」且第一段是線段；空陣列＝連續線。
  - `alignment`：`Drafting`＝跟視圖（紙面），`originViewUvFt＝null`（API 讀不到，**未測量**；離線推估＝uv 原點，見 §36.1）、`scaleToModel＝視圖比例`；`Model`＝跟模型座標（專案內部原點）、`originModelFt＝[0,0]`（推定，待實機核對；個別面上用 Move Pattern 位移過的圖樣 API 讀不到，未測量）。
- `stats`、`warnings`（含優先序與複合結構覆寫的推定聲明）。

### 36.3 查不到／未驗證（`null`＋說明，不填猜測值）

| 項目 | 狀態 |
|---|---|
| Drafting 圖樣原點在視圖 uv 的位置 | API 沒有；`alignment.originViewUvFt＝null`。離線推估＝(0,0)，實機要在原點不是 (0,0) 的視圖驗證 |
| Model 圖樣在平面剖切面上的實際方位 | 推定＝模型 XY；Move Pattern 位移 API 讀不到 |
| 覆寫優先序、複合結構覆寫是否整元件生效 | 推定，無官方文件 |
| 連結模型元件的元件／類別／過濾器覆寫 | 不處理（連結覆寫走 `GetLinkOverrides`），只輸出材料層 |
| 圖樣在每個切面多邊形上的實際線段 | 不輸出（網頁用 §36.1 方法重建）；`export_view_2d` 的短 projection 線仍是答案 |

### 36.4 0.7.16 審查小修（`ViewExporter.ExportWithViewRangeOverride`）

- `t.Commit()` 檢查 `TransactionStatus.Committed`（否則丟錯）；**提交後再讀回 View Range 與要求值比對，通過才設 `rec.Applied＝true`**。
- 第一次 `ApplyViewRangeOffsets` 丟例外（例如樣板鎖定）也走「脫離視圖樣板再重套」補救（`overrideLog` 記「第一次套用丟例外（…）」）；沒有樣板或重套仍失敗則報錯並 RollBack。
- 這兩處是 Revit API 層，單元測試蓋不到，需要實機遇到樣板鎖 View Range 的視圖才會走到（0.7.16 實機 L2 沒遇到）。

### 36.5 版本與工具（0.7.17）

版本 0.7.17：`ping.version`、`exporter`（`RevitDrawingExport 0.7.17`）；新純函式 `Core/CutPatternMath`（`ResolveSlot／ToModelFt／SpacingModelFt／SegmentsModelFt／Basis／LineAngleDeg／CutElementIndexes`），單元測試 `Release0717Tests` 7 項；`Export/CutPatternExporter`；工具 `tools/check_cut_patterns.py`（`--estimate`／`--check`／`--selftest`）、`tools/run_cut_patterns.ps1`（`-Views "1350555;1350675" -Port 8974`）；`run_*.ps1` 的版本檢查接受 0.7.17。

## 37. 0.7.18：`export_cut_patterns` 修正（覆寫只改色／不可見、過濾器停用、詳細程度）（2026-12-09）

起因：0.7.17 審查與實機（09:58，8974）。0.7.17 實機 `stats.withOverride＝0`，但 `SlotOf` 只在覆寫有 `patternId` 時才記錄，**「切面圖樣設成不可見」與「只改顏色」的覆寫被漏掉**，這個 0 不能證明沒有這兩類覆寫；過濾器沒查 `GetIsFilterEnabled`（與 `export_styles` 不一致）；也沒讀詳細程度，Coarse 視圖牆／樓板改用型別的 Coarse Scale Fill Pattern，材料圖樣不適用。

### 37.1 覆寫 slot 與 `resolved`

- `overrides.element／category／filters[]` 的 `fg`／`bg` 現在也會出現在**沒有 `patternId`** 的情況：`{patternId: null, color, source, visible}`——`visible＝false`（`IsCutForeground／BackgroundPatternVisible`）或有顏色就記錄；什麼都沒設＝`null`（`Is*Visible＝true`、無圖樣、無顏色視同沒覆寫）。
- `resolved.fg／bg`：**三個欄位各自取優先序最高、有說話的來源**（優先序仍是推定：元件覆寫＞過濾器覆寫（依視圖過濾器順序）＞類別覆寫＞材料）：
  - `patternId`／`source`：第一個有圖樣的來源，沒有才退回材料。
  - `color`／`colorSource`：第一個有顏色的覆寫，沒有才退回材料切面顏色。**覆寫只改色＝沿用材料圖樣、顏色用覆寫**。
  - `hidden`：任一覆寫來源 `visible＝false` ⇒ `hidden＝true`（`visible＝false`）。此時 `patternId` 仍保留依優先序得到的圖樣（材料的）供參考，沒有任何圖樣來源則為 `null`、`source` 為關掉它的覆寫。**網頁遇到 `hidden＝true` 不畫該圖樣。**
  - 沒有圖樣來源且沒有被設成不可見 ⇒ `null`（同 0.7.17）。
- `cutElements[].summary` 與 `check_cut_patterns.py` 的候選圖樣都排除 `hidden`／`patternId＝null` 的層。

### 37.2 過濾器

- 過濾器覆寫只算 `View.GetIsFilterEnabled＝true` **且** `GetFilterVisibility＝true` 的過濾器；停用的不算（與 `export_styles` 的 `enabled` 一致）；取消勾選可見性＝符合的元件被隱藏，覆寫無意義，同樣不算。
- 新增 `view.filters[]`：`{id, name, enabled, visibility, overridesCounted}`（全部視圖過濾器，`enabled／visibility` 讀取失敗為 `null`）；`stats.viewFilters／disabledFiltersIgnored／hiddenFiltersIgnored`。

### 37.3 詳細程度與 Coarse Scale Fill（推定）

- `view.detailLevel`：視圖的 `View.DetailLevel`（`Coarse／Medium／Fine`）；`cutElements[].detailLevel`／`detailLevelSource`：**有效詳細程度**＝元件覆寫＞過濾器覆寫（先出現者勝）＞類別覆寫＞視圖（`OverrideGraphicSettings.DetailLevel`，`Undefined` 視同沒指定；連結元件只用視圖）。
- 有效詳細程度為 **Coarse** 且型別有 `Coarse Scale Fill Pattern`／`Coarse Scale Fill Color` 參數（`COARSE_SCALE_FILL_PATTERN_ID_PARAM`／`COARSE_SCALE_FILL_PATTERN_COLOR`，牆、樓板等型別有）時：`resolved.fg` 的底層來源改成該型別粗略填充（`source＝typeCoarseScaleFill`，**無背景**；`resolved.bg＝null`），**不看材料切面圖樣**；型別沒設圖樣＝`resolved.fg＝null`。沒有這組參數的型別（族群、柱…）與 Medium／Fine 仍用材料。覆寫（元件／過濾器／類別）仍在底層來源之上（推定）。這個對應是依 Revit 介面行為的**推定**；**2026-12-09 10:20 實機（8974）：P0、L3 本身都是 Coarse，`resolvedByCoarseFill` 41／41、216／283，命中率 99.52%→99.76%、87.20%→93.64%，推定成立**。
- `parts[].coarseScaleFill`：`{hasParameter, patternId, color, usedForResolve, note}`（`usedForResolve＝true` 才代表 resolved 用了它；不是 Coarse 時只供參考）；`layers[].resolvedFrom`：`materialCut｜typeCoarseScaleFill`；`stats.viewIsCoarse`、`stats.resolvedByCoarseFill`。
- `warnings` 增三條說明上述推定。

### 37.4 工具

- `tools/check_cut_patterns.py`：**多層試配**——多層元件每條短線對「所有層」的前景圖樣逐一試配，任一個命中即命中，歸到命中的圖樣；全未中時歸到該元件命中最多的圖樣（`check` 表的圖樣欄顯示 `<id> <名稱>＋N`）。**按圖樣分組**——報告末尾列「各圖樣命中率」；結束碼看 `--gate-patterns`（預設 `Concrete`，門檻 `--min-hit`），其他圖樣只觀察；`--gate-patterns all`＝整體命中率（0.7.17 行為）。`--selftest` 增 9 項（多層試配、分組、閘門）。
- `tools/run_*.ps1`（11 支）：`-Port` **不再預設 8973**，沒給就印警告並以結束碼 2 離開（`-DryRun` 只警告、不送任何請求）。Snowdon 驗證實例一律 `-Port 8974`；8973 是另一個 Revit 實例。`run_cut_patterns.ps1` 新增 `-GatePatterns`，版本檢查只收 0.7.18。

### 37.5 0.7.17 實機結果（2026-12-09 09:58，Snowdon 8974，與離線完全一致）

- P0（1350555）：被剖切 41、圖樣 3、覆寫 0；短線 5446 命中 5420（**99.52%**）通過；Concrete 13 組間距比 1.000～1.004、R＝1.000、dash 同預期。
- L3（1350675）：被剖切 283、圖樣 6、覆寫 0；875 命中 763（**87.20%**）；Concrete 709／725（97.79%）、Sand 41／65（63.08%）、Wood - Finish 13／49（26.53%）、Crosshatch 0／36。**0.7.18 多層試配後仍是 763／875**（Rainscreen、Solar Wall 的兩個候選圖樣 Crosshatch＋Sand 都沒讓這些短線多命中）。
- 兩視圖 `view.frame.origin` xy＝(0,0)：Drafting 圖樣「跟視圖或跟模型座標」**未能區分**。
- **L3 Walls 缺口（未命中 84.5 ft 中 Solar Wall 57%、Core 12" 37.6%）未解釋**：0.7.17 曾推論 Solar Wall、Core 12" 同樣是圖樣短線，實機證據不支持（Solar Wall 的短線只有 6.5 ft，不是 L3 Walls 缺口主因）。

### 37.6 查不到／未驗證

| 項目 | 狀態 |
|---|---|
| 覆寫三欄位各取最高優先序來源的規則、`Is*Visible＝false` 的優先序 | 推定；兩個測試視圖沒有任何圖樣覆寫（0.7.17 讀法漏掉不可見／只改色，0.7.18 讀法尚未在有這類覆寫的視圖驗證） |
| Coarse 視圖的型別粗略填充取代材料圖樣 | 實機驗證成立（P0、L3，2026-12-09 10:20）；剖面／詳圖視圖未驗證 |
| 元件／過濾器／類別覆寫的 `DetailLevel` 優先序 | 推定 |
| 連結模型元件的覆寫與詳細程度 | 不處理（只用視圖詳細程度，覆寫略） |
| L3 Walls 缺口主因 | 未解釋 |


## 38. 0.7.19：`export_cut_patterns` 擴到剖面／立面／詳圖視圖、`resolved` 優先序修正（2026-12-09）

起因：要求平面、剖面、立面、詳圖的切面填充都要和 Revit 圖紙一致。0.7.17／0.7.18 只在平面（P0 1350555、L3 1350675）實機驗過（Coarse 填充後 Concrete 99.76%／98.20%）。剖面類視圖（`ViewSection`：Section、Elevation、Detail）沿用同一條路——被剖切元件＝該視圖 `export_view_2d` 內 `cls＝cut` 的元件，輸出格式不變。

### 38.1 剖面類視圖

- `view.kind`：`plan｜section｜elevation｜detail｜other`（純函式 `CutPatternMath.ViewKind`，依 `View.ViewType`：FloorPlan／CeilingPlan／EngineeringPlan／AreaPlan→plan，Section→section，Elevation→elevation，Detail→detail）。`view.viewType` 仍是 Revit 原字串。
- 座標：圖樣與切面線用**視圖 uv**（u＝`view.frame.right`、v＝`frame.up`，相對 `frame.origin`，英呎，與 `export_view_2d` 同座標系）。剖面的 frame 是剖切面的方向（`viewDir` 指向觀看者），平面是 X／Y。
- **Drafting 圖樣**：跟視圖（紙面）對齊，與平面相同，不需額外位移。
- **Model 圖樣**：專案內部原點 (0,0,0) 投影到視圖 uv 的落點＝`view.modelOriginViewUvFt`（也寫在每個 Model 圖樣的 `alignment.modelOriginViewUvFt`）：`u＝(0−origin)·right`、`v＝(0−origin)·up`（純函式 `CutPatternMath.ModelOriginUv`）。平面視圖 origin xy＝(0,0) 時為 (0,0)（與 0.7.18 相同）；剖面／立面／詳圖才非零。**推定**：Model 圖樣線落在剖切面上、以專案原點為相位基準；沒有在實機核對（見 38.4）。`check_cut_patterns.py` 預設把這個落點加到 Model 圖樣的位移上（`--no-model-origin` 關掉）。
- **立面**通常沒有被剖切的元件（沒有 `cls＝cut`），`stats.cutElements＝0` 是正常結果；`warnings` 會說明。`check_cut_patterns.py` 遇到沒有可比對的元件回「不適用」、結束碼 0。
- 詳細程度（`view.detailLevel`、各元件 `detailLevel`）與 Coarse Scale Fill 的做法同 §37.3；剖面／詳圖視圖的預設詳細程度常是 Medium／Fine（用材料切面圖樣），要看 `view.detailLevel`。
- 新增 `warnings` 兩條：立面 `cutElements＝0` 說明；非平面視圖的座標與對齊說明。

### 38.2 `resolved` 優先序修正（0.7.18 審查小修）

0.7.18：任何來源 `visible＝false` 就標 `hidden＝true`——分不出「明示可見」與「預設可見」，高優先序明示指定圖樣、低優先序（例如類別）把切面圖樣關掉時，會誤標隱藏。0.7.19 改成**依優先序取第一個「明示」來源**（元件覆寫＞過濾器覆寫（依視圖過濾器順序）＞類別覆寫＞材料；明示＝指定了圖樣，或把切面圖樣設為不可見；只改顏色或 `visible＝true` 且沒圖樣＝沒說話，略過）：

- 明示來源指定圖樣、沒設不可見 → 顯示該圖樣，**更低優先序的不可見不生效**。
- 明示來源設不可見 → `hidden＝true`；它若沒給圖樣，`patternId` 往更低優先序找第一個有圖樣的來源（僅供參考）。
- 顏色不變：各取第一個有說話的來源，沒有就退回材料顏色（`colorSource`）。
- 沒有任何明示來源 → 材料（或 Coarse 型別粗略填充），不隱藏。

### 38.3 `check_cut_patterns.py`

- **`--gate-pattern`**（`--gate-patterns` 為舊名別名）：結束碼只看這些圖樣名稱（逗號分隔、不分大小寫，預設 `Concrete`）的命中率。**閘門圖樣在本視圖沒出現 → 明確報錯、結束碼 2**，訊息列出本視圖實際有的圖樣；不再默默退回整體命中率（0.7.18 的行為）。`--gate-pattern all`＝整體命中率。整個視圖沒有可比對的元件（立面）→「不適用」、結束碼 0。`run_cut_patterns.ps1` 新增 `-GatePattern`（`-GatePatterns` 為別名）。
- **Model 圖樣專案原點落點**：從 `export_view_2d` 輸出的 `view.origin／right／up` 算 `model_origin_uv`，加到 Model 圖樣的位移（Drafting 不加）；報告結果行顯示落點。
- **修正**：`recon_dashes` 的圖樣線序號範圍 k 沒把圖樣原點位移算進去（`--shift` 或 Model 落點很大時重建召回會是 0）。平面視圖落點＝0，0.7.18 結果不受影響。
- `--selftest` 24 項（新增：閘門缺席報錯、`all`、無元件不適用、`model_origin_uv`、剖面 Model 圖樣加／不加落點、Drafting 不受影響）。
- 離線用 `C:/Temp/drawing2d/cp0718/`（P0、L3）重跑：P0 Concrete 5420／5433（99.76%）、L3 722／771（93.64%）、Concrete 709／722（98.20%），與 0.7.18 實機逐位相同。

### 38.4 離線觀察與未驗證

- 離線用既有剖面／立面匯出（只有 `export_view_2d`，沒有 `export_cut_patterns`，用 `--from-export`＝只看材料圖樣、不含 Coarse）：剖面 677684 整體 1070／2497（42.85%）——Concrete(21874) 39.71%（方向不符 1096）、748 Concrete 99.14%；立面 855058 整體 972／1207（80.53%），Concrete 100%、Sand 46.35%。**這不是外掛輸出的驗證**（沒套 Coarse、沒有逐層解析）：剖面 Concrete 方向大量不符，推測是 Coarse 視圖改用型別粗略填充（748 Concrete 而非 21874），要用部署後的 `export_cut_patterns` 才能判定。
- 這兩個剖面／立面匯出的 `fillPatterns` 裡，被剖切元件用到的非實心圖樣全是 Drafting；**沒有在剖面視圖驗到 Model 圖樣**，`modelOriginViewUvFt` 是推定。

| 項目 | 狀態 |
|---|---|
| 剖面（677684）／立面（855058）／詳圖視圖的 `export_cut_patterns` 實機輸出與 `check` 命中率 | 未驗證（`verify_0.7.19.md`，主線部署後） |
| 詳圖視圖挑哪一張 | 離線找不到既有詳圖視圖輸出（`C:/Temp/drawing2d/` 沒有 `viewType＝Detail`），由主線實機時用 `list_sheets`／視圖清單挑 |
| Model 圖樣在剖面視圖的相位基準＝專案原點在視圖 uv 的投影 | 推定，未驗證 |
| 剖面視圖內圖樣線的角度基準（u 軸＝`frame.right`） | 推定，未驗證 |
| `resolved` 優先序（元件＞過濾器＞類別＞材料） | 推定（0.7.18 起），兩個平面視圖沒有覆寫可驗 |

## 39. 0.7.20：連結文件圖樣、`resolved` 的 `patternSource`、`check_cut_patterns.py` 判讀修正（2026-12-09）

起因：0.7.19 實機剖面／立面／詳圖命中率只有 36%～60%，名為「None」的圖樣 748／1121 全部 0%。離線分析（`docs/research_cut_patterns_sections.md`）：缺口主因是連結文件圖樣在主文件查不到（外掛）、同角度多組 FillGrid 只試第一組（檢查腳本）、以及短 projection 線裡有表面圖樣／輪廓細線（不是切面圖樣）。

### 39.1 連結文件的圖樣（`export_cut_patterns`）

- 連結模型元件（`cutElements[].host＝false`）的圖樣 id 屬於**連結文件**；0.7.19 以前一律用主文件查 `FillPatternElement`，找不到（`patterns[id].error＝找不到 FillPatternElement`、`name＝null`、無 `grids`）。0.7.20 逐圖樣記錄來源文件，從連結文件讀定義。
- `patterns` 的 key：主文件的圖樣＝圖樣 id（不變）；連結文件的圖樣＝`L<連結實例id>:<圖樣id>`。連結圖樣的 `patterns[key]` 多 `linkInstanceId`、`key`、`docTitle`，`id` 仍是圖樣 id。
- `cutElements[].parts[].layers[].resolved.fg／bg`、`materialCut.fg／bg` 若來自連結元件，除 `patternId`（數字，連結文件內的 id）外多 `patternKey`（＝`patterns` 的 key）；`parts[].coarseScaleFill` 同（`patternKey`，沒有連結或沒有圖樣為 `null`）。主文件元件**沒有** `patternKey`（key 就是 `patternId`）。
- 連結元件的覆寫仍不處理（`overridesNote`），其圖樣只可能來自材料或型別粗略填充。
- 新增 `warnings` 一條說明。

### 39.2 `resolved` 的 `source`／`patternSource`（0.7.19 審查小修）

`hidden＝true`（高優先序明示把切面圖樣設為不可見）時：`source`＝**關掉圖樣的覆寫**（0.7.19 給的是圖樣 id 的來源，與 `warnings`「來源 source 為關掉它的覆寫」的說明相反）；`patternSource`＝保留的圖樣 id 的來源（材料／型別粗略填充／較低優先序覆寫），沒有圖樣為省略。沒有 hidden 時 `patternSource` 不輸出。同一來源既指定圖樣又設不可見：兩者相同。

### 39.3 `check_cut_patterns.py`（0.7.20）

- **同角度多組 FillGrid**：`match_segment` 對所有角度符合的格逐一試（0.7.19 只試角度最接近的第一組；Earth 0°×3／90°×3、Steel 45°×2 的線被判垂直超差）。
- **連結圖樣補定義**：讀 0.7.19 以前的 `cut.json`，`error`／無 `grids` 的圖樣用同視圖 `export_view_2d` 的 `fillPatterns` 補（標 `fromExport2d`）；新輸出用 `patternKey` 當候選圖樣鍵。
- **非圖樣短線單獨計數**（預設；`--no-region-filter` 還原 0.7.19 算法）：短 projection 線若**沒命中**，且（不在元件 `cls＝cut` 線的外框／奇偶規則範圍內，或線寬與該元件命中線的眾數線寬差 >5%）→ 不進命中率，單獨列在「範圍外」欄與總計行。命中的線不論位置都算命中（接合牆的切面邊界常歸給相鄰元件，範圍判斷不可靠到能剔除命中）。
- **`groups` 空時**：只有立面（`view.viewType＝Elevation`）或沒有被剖切元件（`cutElements＝0`）才回「不適用」（結束碼 0）；其他視圖有被剖切元件卻沒有可比對者＝「未通過」（結束碼 1），避免漏判 cut 時靜默通過（0.7.19 審查建議）。
- `--selftest` 24 → 34 項。
- 離線（`cp0719`／`cp0718`）：`--no-region-filter` 在平面逐位重現 0.7.19（P0 99.76%、L3 93.64%）；預設算法 P0 100.00%、L3 96.78%、A301 98.83%、A201 98.77%、詳圖 1460399 100.00%、2354138 99.49%（細節與排除條數見 `research_cut_patterns_sections.md` §5）。

### 39.4 查不到／未驗證

| 項目 | 狀態 |
|---|---|
| 外掛從連結文件讀圖樣、`patternKey`、`patterns[L…:…]`（Revit API 層） | 未驗證（`verify_0.7.20.md`，主線部署後；離線只驗了 `PatternKey` 與檢查腳本的補定義邏輯） |
| 表面圖樣（斜視牆面上的 Sand）的輸出與對齊 | 不在 `export_cut_patterns` 範圍；角度用幾何推導驗證（85.7°／94.3°），相位未驗證 |
| 剖面視圖的 Model 圖樣 | 本批 6 個視圖用到的圖樣全是 Drafting，未驗證 |
| 多層元件各層的範圍 | 未輸出，只能「任一層命中算命中」 |
| `export_view_2d` `fillPatterns` 以圖樣 id 當 key，主文件與連結文件同 id 異定義時先寫入者勝 | 未遇到（Snowdon 主文件沒有 748／1121）；未修 |
| 輪廓細線（Slab 邊緣、Toposolid 切邊延伸）被當短 projection 線 | 殘餘約 1%（A201 14 條、A301 約 10 條），需要線型欄才能區分 |

## 40. 0.7.21：柱的填充來源、`viewRangeOverride.planRegions`、`export_levels`、垂直視圖的視圖標記、0.7.20 審查小修（2026-12-09）

起因：0.7.20 實機（11:40，8974）六視圖全過，審查提出待辦：L3 柱的 Coarse 判讀、`viewRangeOverride` 沒有碰 Plan Region 所以「帶 vs depth」仍未決、剖面／立面的 Level 線與視圖標記（網頁缺口前幾名：Levels 65.0k、Views 26.7k）、`check` 只印預設分母、`fillPatterns` 以 id 當 key。

### 40.1 Coarse：只有 HostObject 用型別粗略填充（`export_cut_patterns`）

- 有效詳細程度 Coarse 時，**只有 HostObject**（牆、樓板、屋頂、天花板；元件型別是 `HostObjAttributes`）改用型別的 `Coarse Scale Fill Pattern／Color`。族群實例（柱、結構柱、豎框…；**不含 Slab Edge、Structural Foundations——0.7.22 改正，見下**）即使型別有這組參數，也一律用**材料切面圖樣**（`resolvedFrom＝materialCut`）。0.7.20 只看型別有沒有這個參數（`hasParameter`）。
- `parts[].coarseScaleFill` 新增 `hostObject`（型別是否 `HostObjAttributes`）；`usedForResolve＝（有效詳細程度 Coarse）且 hostObject 且有參數`；`note` 說明非 HostObject 的退回。`stats.resolvedByCoarseFill` 只計 `usedForResolve＝true` 的元件。
- 依據：L3 柱 1275855、1275998、1363785、1440827（Rectangular Column；型別有參數但沒設圖樣）答案短線與材料 Gypsum Wall Board 的 `materialCut` Sand（21875）重合。離線預演（`tools/recompute_coarse_0721.py`，以 `parts[].source＝compoundStructure` 當 HostObject 的代理）：L3 這 4 柱 25 條短線全命中、Sand 0→41／41；A301 3 個元件改回材料（Slab Edge 1、Structural Foundations 2）——**0.7.22 改正：這 3 個離線代理判錯**（實機 `hostObject＝true`，見下）。
- **未驗證**：①外掛 `type is HostObjAttributes` 的實際判定（與離線代理的差異：HostObjAttributes 但沒有複合結構，如帷幕牆型別）；②Slab Edge 的答案是否用型別粗略填充（離線代理把它也改回材料）。
- **0.7.22 改正（2026-12-09 12:05 實機）**：Slab Edge（L3 6 個、A301 1 個）與 Structural Foundations 的型別是 `HostObjAttributes`（`HostedSweepType` 繼承 `HostObjAttributes`），實機 `parts[].coarseScaleFill.hostObject＝true`、`usedForResolve＝true`、`resolvedFrom＝typeCoarseScaleFill`，型別沒設粗略填充時 `resolved.fg＝null`——**仍用型別 Coarse，不退回材料**。只有族群實例（柱 `hostObject＝false`、結構構架、結構柱、幕牆豎框）退回材料。離線預演（`recompute_coarse_0721.py`、`cp0721_offline`）以 `compoundStructure` 當 HostObject 代理，把 Slab Edge 也改回材料是代理的誤差，不是外掛行為。

### 40.2 `viewRangeOverride.planRegions`（`export_view_2d`）

```json
"viewRangeOverride": { "depthOffsetFt": -1, "bottomOffsetFt": 0, "planRegions": "follow" }
```
- `planRegions`：`"ignore"`（預設）｜`"follow"`（不分大小寫）；其他值、非字串＝錯誤（`ArgumentException`）。放在 `viewRangeOverride` 物件裡，不算偏移鍵；`follow` 可以沒有偏移鍵（只移除區域），`ignore` 單獨給仍要有偏移鍵。
- **為什麼 `follow` 不是「區域同樣位移」**：Revit 2024 API 讀不到也寫不了 Plan Region 的 View Range（`BuiltInParameter.PLAN_REGION_VIEW_RANGE` 的 `StorageType＝None`；`RevitAPI.xml` 沒有 `PlanViewRegion`，`PlanViewRange` 只能取自 `ViewPlan.GetViewRange`）。所以 `follow`＝在同一個 TransactionGroup 內**暫時刪除視圖擁有的 Plan Region（相依視圖加上主視圖擁有的）**，整張視圖套視圖自己（已位移）的範圍，匯出，RollBack。匯出內容的 `planRegions[]` 因此為空；被移除的 id 在 `viewRangeOverride.planRegions.removedIds`。
- **還原核對**：RollBack 後重新收集區域 id 與移除前逐一比對（`ViewRangeOverrideMath.SameIdSet`）；`viewRangeOverride.planRegions.restored`、回應 `planRegionsRestored`。區域沒全回來＝`rolledBack:false`、指令 `Success＝false`（同 View Range 沒還原）。例外路徑也 RollBack。
- 輸出（有用 `viewRangeOverride` 時才有）：`viewRangeOverride.planRegions{mode, removedIds[], removedCount, restored}`；回應 `planRegionsMode`、`planRegionsRemoved`、`planRegionsRestored`；`notes` 說明做法。
- **未驗證（風險最高）**：`Document.Delete` 刪 Plan Region 是否成功、RollBack 後 id 是否一致、相依視圖主視圖的區域處理。步驟見 `verify_0.7.21.md` §2。

### 40.3 `export_levels`（新指令，schema `drawing2d-levels` v1，units＝m）

- 輸出：`view`（含 `kind`）、`head`（全視圖共通的標頭符號半徑／文字高度，查不到為 null）、`headTypes[]`（每個 Level 類型的 `typeParams`／`head`）、`levels[]`、`stats`、`notes`、`warnings`。
- `levels[]`：`id`、`uniqueId`、`name`、`elevationFt`／`elevationM`、`text{name, elevationDisplay}`（標頭文字：名稱＋專案單位的高度字串）、`isStructural`、`visibleInView`、`typeId`／`typeName`、`style{pen, c, pat, patName}`（類型參數 `Line Weight`／`Color`／`Line Pattern`；V/G 對 Levels 類別的覆寫未套用）、`head`（`symbolId`＝類別 OST_LevelHeads 的族群類型、`radiusPaperMm`、`textHeightFt`、來源）。
- 視圖內（`CanBeVisibleInView`）才有：`extentEnd0／1`、`is2dEnd0／1`、`viewSpecificPath3dM`／`modelInViewPath3dM`（`GetCurvesInView`，世界 XYZ，公尺）、`viewPath3dM`＋`viewPathUv`（視圖 uv，公尺；優先 ViewSpecific，同 `export_grids` 0.7.8）、`viewPathKind`、`horizontalInView`、`expectedVFt`／`vFt`（視圖 up＝+Z 時，v 應等於 Level 高度－視圖原點高度）、`bubbleApiEnd0／1`／`bubbleEnd0／1`（旗標且類型有標頭符號）、`hasBubbleEnd0／1`、`leaderEnd0／1`（含 `xyz`／`uv`）。
- 平面視圖不畫 Level 線（`notes` 說明）；連結模型內的 Level 不輸出。`tools/check_levels.py` 對同視圖 `export_view_2d` 核對（Level 線水平、v 一致、標頭名稱在 Levels 元件的文字裡）。
- **未驗證**：全部（Revit API 層）；類型參數名稱用英文介面名（`Line Weight`／`Color`／`Line Pattern`），非英文介面可能讀不到（`style` 為空）。

### 40.4 `export_view_markers` 對剖面／立面 host

- 標記收集（`FilteredElementCollector(doc, view.Id)`）、Viewer→視圖對照、2D 匯出的線與文字本來就不限平面；0.7.21 確認並補：`view.kind`、垂直 host 的 `notes`（`markers＝[]` 是正常結果）、`derived.sectionLine3d`（剖面／詳圖）／`derived.cropPolygon3d`（callout）＝世界 XYZ（公尺）與以**真實 Z** 投影的 `uv`。0.7.20 以前 `derived.sectionLine／cropPolygon` 的 `uv` 以 host 原點高度投影（`LineObj`），host 是垂直視圖時不可信；`bbox`／`center` 的 `uv` 一直用真實 Z。純函式 `ViewMarkerMath.Point3d／RectCorners3d／SectionLine3d`。
- **未驗證**：Revit 在 A301／A201 實際會畫哪些標記（目標 677684、855058）；`derived.*3d` 與 2D 匯出畫出的線是否一致。

### 40.5 0.7.20 審查小修

- **`check_cut_patterns.py` 兩個分母**：嚴格＝所有短 projection 線；預設＝排除「沒命中、且線寬異於該元件命中線眾數線寬（差 >5%）」的線。0.7.20 還會因「只在切面範圍外」排除，0.7.21 起不再（`--exclude-outside` 還原）：範圍判斷對帷幕框、相鄰元件的切面線不可靠（L3 有 5 條帷幕框短線只因範圍外被移出）。報告的合計、各圖樣表（`命中%預設`／`命中%嚴格`／`異線寬排除`）、結果行都印兩個；閘門 `--gate-basis strict（預設）｜default｜both`。`--no-region-filter`＝不排除任何線（兩個分母相同）。離線（cp0720，預設分母／嚴格分母）：P0 100.00／99.76、L3 95.25／93.64、A301 46.12／45.77（`--exclude-outside`：98.83／45.77）、A201 98.77／93.43、1460399 100.00／97.49、2354138 99.49／99.49。
- **`export_view_2d` 的 `fillPatterns` key＝patternKey**：主文件＝圖樣 id 字串（同前）；連結文件＝`L<連結實例id>:<圖樣id>`，值多 `linkInstanceId`、`patternId`。元件／填充區的前景背景圖樣：`fgPattern`／`bgPattern` 欄位不變（連結文件內的 id），連結元件另給 `fgPatternKey`／`bgPatternKey`（`elements[].fill／fillOverride／catFillOverride／materials[].cut／surface` 與 `fills[]`）；主文件元件沒有 `*PatternKey`。0.7.20 以前 key 是圖樣 id，主檔與連結同 id 不同定義時先寫入者勝（Snowdon 沒遇到）。
- L3 `Wood - Finish` 13／37（0.7.20 log；0.7.21 預設分母 13／49）、方向不符 24（36）：**仍未說明**（圖樣 28915 只有 1 組 FillGrid；Curtain Wall Mullions 的短線多半不是圖樣線）。
- `verify_0.7.20.md` 實測欄照抄 11:40 實機 log。

### 40.6 查不到／未驗證

| 項目 | 狀態 |
|---|---|
| 外掛 `type is HostObjAttributes`、柱退回材料圖樣（Revit API 層） | 未驗證（`verify_0.7.21.md` §1；離線以 `compoundStructure` 代理預演） |
| `planRegions:"follow"` 刪除／還原 Plan Region | 未驗證（`verify_0.7.21.md` §2；第一次在實機刪除元件再 RollBack） |
| 帶 vs depth（L2 host Plan Region 1350641 內外） | 仍未決（`follow` 做出沒有區域的對照後才能判斷） |
| `export_levels`、`export_view_markers` 的垂直 host | 未驗證（`verify_0.7.21.md` §3） |
| Slab Edge Coarse 用型別填充或材料 | **已查明（0.7.22）**：用型別粗略填充（HostObjAttributes），不退回材料 |
| L3 Wood - Finish 36 條方向不符 | **已說明（0.7.22）**：幕牆豎框旋轉截面的輪廓線（見 §41.3） |

## 41. 0.7.22：斜視牆面上的表面圖樣、全模型符號清單 `scope:"model"`、植栽 Radius、0.7.21 文件改正（2026-12-09）

### 41.1 表面圖樣（`export_cut_patterns`＋`check_cut_patterns.py`）

- `cutElements[].parts[].layers[].materialSurface{fg,bg}`：材料的 **Surface** 前景／背景圖樣（`Material.SurfaceForegroundPatternId／Color`、`SurfaceBackgroundPatternId／Color`；欄位同 `materialCut`，`source＝materialSurface`，連結文件元件帶 `patternKey`）。材料沒有表面圖樣時沒有此欄。其圖樣定義一併進 `patterns`。**不是切面填充，`resolved` 不用它。**
- `cutElements[].surfaceFaces[]`（只有主文件的牆）：`HostObjectUtils.GetSideFaces`（Exterior／Interior）的平面面——`side`、`normal`、`dotViewDir`（法向與 `view.frame.viewDir` 內積）、`sinToView`（`CutPatternMath.VerticalFaceSinToView`＝|面內水平方向·view.right|，水平面為 null）、`origin`／`xVector`／`yVector`（面的參數座標，供查圖樣錨點）、`areaFt2`。
- 投影規則（純函式 `CutPatternMath.ObliqueAngleDeg／ObliqueSpacing／VerticalFaceSinToView`，單元測試）：面內座標 (fu,fv)＝(沿牆水平, 世界 Z)；視圖 u＝u0＋sgn·s·fu、v＝v0＋fv，s＝`sinToView`（牆軸與視線夾角的 sin）；面內角度 θ→視圖 atan(tanθ／s)；虛線段長乘 sqrt(s²cos²θ＋sin²θ)；垂直距離 d→d／sqrt(sin²θ／s²＋cos²θ)。A301 619623：s＝0.1305，Sand（0°／60°／120°）→0°／85.7°／94.3°，線長預測 0.0138／0.0923／0.0923（實測 0.0138／0.0917／0.0917）。
- `check_cut_patterns.py`：元件的切面圖樣沒配上的線，若元件有表面圖樣（`materialSurface.fg`，舊輸出用 `export_view_2d` 的 `materials[].surface`）與 s（`surfaceFaces[].sinToView`；沒有時，牆在非平面視圖由牆厚 `parts[0].totalWidthFt` 與切面 x 範圍推 `derive_oblique_s`），改用 `fit_surface`：每元件擬合**一組** (sgn,u0,v0)——v0 候選＝0（Drafting 跟視圖原點）與水平族相位眾數；u0 候選＝錨線法向條件解出的等差數列（±40 ft）；逐候選對取樣線（≤80）做完整比對（角度 0.75°、垂直距離 0.02 ft、虛線段），取命中最多者，命中不到取樣的 50% 不採用；採用後全部線用同一組參數、同一容差逐條比對。命中的線歸到「`<圖樣名>（斜面表面）`」，同時計入兩個分母。只處理 Drafting 表面圖樣。報告多「0.7.22 斜面表面圖樣」段（擬合參數）與「沒命中的短線分類」段（線寬異於命中線／平行且貼近切面邊界線／其他；只報告，**不排除**）。`stats_out` 新增 `surfaceHits`、`hits`、`residual`。
- 離線結果（`C:/Temp/drawing2d/cp0721/`，前後對照 `cp0721_0722/`）：A301 嚴格 926／2023＝45.77%→2003／2023＝**99.01%**（預設 46.12%→99.75%）；619623 擬合 sgn＝+1、u0＝90.4634、v0＝0（取樣 80／80，1,079 條中 1,077 條命中；u0 只定到格點等價類，不是實體位置）；其餘五視圖數字不變。
- **未驗證**：①`HostObjectUtils.GetSideFaces`、`Material.Surface*PatternId`（Revit API 層）；②u0、v0 的物理意義（面的圖樣錨點）——v0＝0 只是資料觀察（水平族 v mod 0.64＝0）；③只做垂直牆面；斜面、樓板／屋頂的表面圖樣、Model 型表面圖樣、連結牆都未處理；④`surfaceFaces` 兩側面 s 相同時才不需要逐面對應（目前取最大 s）。

### 41.2 A201 垂直距離超差 14 條（不是圖樣，無法修）

Toposolid 1264746：90° 短線 14 條（x＝−93.821、−69.821 各 7 條，每條 0.115 ft、連續共線，延伸 y 到 −9.928，與該元件切面垂直邊同 x），離 Earth 90° 線（x＝0.25／1.0／1.75＋2k）0.0708 ft＝切邊延伸碎線；另 65 條 2.2° 線寬 0.0004167 的線＝Grass／Substrate／Earth 交界（距地表 1/3、2/3 ft）。共 79 條，`check` 分類為「平行且貼近切面邊界線」14、「線寬異於命中線」65，都不排除。A201 嚴格 93.43%、預設 98.77%。

### 41.3 L3 殘差（無法修）

沒命中 66 條：線寬異於命中線 30（Concrete 牆 13、柱 Sand 17；預設分母已排除）；平行且貼近切面邊界線 36＝12 個 Curtain Wall Mullions（Orange）的 Wood - Finish 方向不符（65.5°／155.5°、長 0.047／0.208 ft、線寬 0.00025，與圖樣同寬；圖樣 28915 只有 45° 一組）＝豎框旋轉截面的輪廓線。L3 嚴格 92.04%、預設 95.49%。

### 41.4 `export_family_symbols` 全模型模式

- 參數 `scope`：`"view"`（預設，0.7.21 行為）｜`"model"`。`model`：主文件 `FilteredElementCollector(doc)`（不傳 viewId）的所有 FamilyInstance＋文件內所有已載入 `RevitLinkInstance`（`collector(doc)`，不限視圖可見；每個連結實例各自的 `GetTotalTransform`）。不套視圖剖切高度（`zRange` 不限；`DropAboveCutCategories` 不生效，植栽高於剖切面也輸出）。仍略過：annotation 類別、`OwnerViewId` 有值（視圖專屬）、`SuperComponent`、非垂直實例（`nonVertical`）。`viewId` 仍要給（平面視圖），用途只有符號線的 `Options.View`（詳細程度、子類別可見性）與 `ResolveStyle`；連結實例找不到連結視圖時 `Options` 不帶 View。
- 每個實例（含 `skipped`）新增 `bbox3d`（世界座標 `[minX,minY,minZ,maxX,maxY,maxZ]`；完整檔英呎、網頁包公尺；`ElementExtent.ReadBox`＝8 角點經 `BoundingBoxXYZ.Transform` 與連結轉換後取 min／max）與 `linkInstanceId`（連結實例；主文件為 null）。網頁實例包（`_instances.json`）另有 `canopyFt`（英呎，欄名帶 Ft）。
- Planting `canopy`：既有 `bbox3d`、`bboxSizeFt`、`bboxCenterXy`、`params[]`；新增 `radiusFt`（參數名稱完全相符 `Radius`）、`trunkRadiusFt`（`Trunk Radius`），找不到為 null；實例參數優先於類型參數（`CanopyMath.PickLengthByName`）。
- `options.scope`、`stats.scope`、`stats.instancesWithBbox3d`、`stats.instancesLinked`；`warnings` 說明 model 範圍。`tools/check_model_scope.py` 核對輸出。
- **未驗證**：全部（Revit API 層）；RPC 植栽是否有 `Radius`／`Trunk Radius` 參數；model 範圍的耗時與實例數；連結實例的 Options 不帶 View 時的符號線與帶 View 時是否一致。

### 41.5 0.7.21 文件改正

Slab Edge 與 Structural Foundations 的型別是 `HostObjAttributes`（`HostedSweepType` 繼承 `HostObjAttributes`），Coarse 仍用型別粗略填充——見 §40.1 改正段；`verify_0.7.21.md` 實測欄已照 `v0721.log` 填。
