# RevitDrawingExport 變更日誌

版本字串：`src/Server/Commands.cs` 的 `CommandRouter.Version`（`ping` 回傳）。根目錄 `CHANGELOG.md` 另有彙整條目。規格見 `docs/schema.md`。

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
