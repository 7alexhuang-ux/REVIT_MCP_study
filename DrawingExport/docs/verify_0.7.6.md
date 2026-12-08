# 0.7.6 部署後驗證（主線執行）

前提：dll 已編譯（`DrawingExport\bin\Release.R24\RevitDrawingExport.dll`）。**部署由主線做**。指令在 `C:\Project\REVIT_MCP_study` 執行；輸出放 `C:\Temp\drawing2d\`；**JSON 參數裡的路徑一律用正斜線**。規格見 `schema.md` §26。門符號、探針、單元測試照 `verify_0.7.3.md` 第 2～4 節，版本檢查改 0.7.6，單元測試 99 項。

## 0. 版本

`ping` 的 `Data.version` 必須是 `0.7.6`。

## 1. 一次跑完（export_styles＋probe_line_weights＋比對）

```
pwsh -NoProfile -File DrawingExport\tools\run_styles.ps1 -PlanViewId 1350581 -SectionViewId 677684 -OutDir C:/Temp/drawing2d/sty076
```

它依序送出（body 存在 OutDir，可單獨重送；`curl.exe -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@body_xxx.json"`）：

| 名稱 | 指令 | Parameters |
|---|---|---|
| styles_plan | `export_styles` | `{"viewId":1350581,"outPath":"C:/Temp/drawing2d/sty076/styles_plan.json"}`（A101 L1 平面） |
| styles_sec | `export_styles` | `{"viewId":677684,"outPath":"C:/Temp/drawing2d/sty076/styles_sec.json"}`（Longitudinal Section） |
| export_plan | `export_view_2d` | `{"viewId":1350581,"outPath":"C:/Temp/drawing2d/sty076/export_plan.json"}` |
| probe | `probe_line_weights` | `{"viewId":1350581,"scales":[96,50,100,200],"outPath":"C:/Temp/drawing2d/sty076/probe.json"}` |

最後腳本自動跑 `python DrawingExport/tools/check_line_widths.py export_plan.json probe.json`。

### 驗收

1. **styles_plan**（`stats`）：`categories`／`subCategories` > 0；`linePatterns`、`fillPatterns`、`materials`、`filters` 有筆數；`warnings` 空或只有個別項目讀取失敗。回報 `stats` 全文、`elapsedMs`、檔案大小。
2. **物件樣式抽查**（`styles_plan.json` 的 `categories[]`）：Walls（`bic=OST_Walls`）的 `style.cutPen／projPen`、`lineColor`、`cutPatternName／projPatternName`；Doors；任一有 `viewOverride` 的類別。對照 Revit UI（Manage → Object Styles、視圖 V/G）抽 3 項。
3. **元件層級覆寫**（`styles_plan.json` 的 `elementOverrides`）：回報 `scanned`／`total`／`byField`／`byCategory` 前幾名；`total=0` 也要回報（代表 A101 L1 沒有元件層級覆寫）。抽 3 筆 `items[]` 對 Revit（選取元件 → 右鍵 Override Graphics in View）。
4. **styles_sec**：同上，視圖為剖面；`view.templateId` 應為 1963720。
5. **probe**（`probe.json`）：
   - `ok=true`、`rolledBack=true`、`modelElementCount.unchanged=true`；`Success=true`。回報 `kind`（drafting 或 plan）與 `kinds[]`（drafting 失敗的訊息＝CustomExporter 能否匯出 Drafting 的答案）。
   - `tableMm`：1–16 號筆在各比例的毫米值；`analysis.scaleDependent`（線寬表是否隨比例改變）、`dependentPens`、`monotonicInPen`、`measured／total`（應為 16×比例數）。
   - `log` 每個比例的「命中探針線 N/16」；少於 16＝該筆號沒量到（貼回 `log`）。
6. **線寬單位（schema.md §26.4）**：`check_line_widths.py` 的結論。**全部命中**＝`wmm` 就是線寬表在 1:96 的厚度（含比例）；有未命中的，貼回整張表。同時回報 `analysis.scaleDependent`。
7. **版面驗證**：Revit 畫面不應殘留暫存視圖（Project Browser 看 Drafting Views／Floor Plans 沒有新視圖）；Edit → Undo 清單沒有多出項目。

## 2. 暫存剖面自身元素過濾（修正）

```
pwsh -NoProfile -File DrawingExport\tools\run_section_override.ps1 -ViewId 677684 -OutDir C:/Temp/drawing2d/sec076
```

### 驗收

1. 五案 `originOk／dirOk／farOk` 全 True；`id` 與 `plain` 的 polylines 差 ≤ 2%（0.7.5 為 +0.7%，現在少了暫存剖面線，預期略低）。
2. `Data.tempViewSelfSkipped`／輸出 JSON `view.tempViewSelfSkipped` **應為 1**（0.7.5 為欄位不存在）。
3. `overrideLog` 有一行 `tempView.selfSkipIds=<視圖id>,<Viewer id>`（例如 `2492776,2492775`）。
4. `id` 案 `elements[]` 不應再有 `bic=OST_Viewers` 且 id 為上述 Viewer 的項目；`id` 的 `elements` 數應等於 `plain` 的 `elements`（0.7.5：id 多一個）。
5. `plain` 案不受影響（`tempViewSelfSkipped` 不存在）。

## 3. 其他

- RollBack 失敗路徑、門符號、探針、單元測試：同 `verify_0.7.5.md`／`verify_0.7.3.md`。
- 若 `probe_line_weights` 兩種暫存視圖都沒量到線寬（`ok=false`），把 `kinds[]` 與 `log` 貼回；`export_styles` 不受影響。

- 0.7.6 實測（主線 03:16）：run_styles 全成功；probe_line_weights 64／64 量到、線寬隨比例變（筆號 2–16）、模型未變；check_line_widths 15111／15111 線命中；sec076 五案全對、id 5274 元件（＝原視圖）、tempViewSelfSkipped=1。

## 0.7.6 獨立審查（03:20，全新 Claude sonnet high）：可接受，0 阻擋
下一版（0.7.7）待修：
- 中：check_line_widths.py 只驗線寬值是否在表中，未驗筆號對應；export 的 pen 欄位為類別推定、與實測不符（pen=2 有 1173 條是 0.0762）。補「pen 欄位 vs 反查筆號」不一致數，schema 註明 pen 欄位不可信、以 wmm 為準。
- 中（措辭）：證明的是「匯出線寬＝Revit 給該筆號在該比例的值」，「紙面毫米」需另以 PDF 或 UI 線寬表對照；1:96 與 1:100 線寬相同，本測分不出。
- 低：StyleExporter penNumbersUsed 濾掉 <1（-1／0）。
- 低：materials 無 patternId 時不輸出 surfaceFg 等欄位。
- 低：schema §26.3～26.6 與根 CHANGELOG 0.7.6 條仍寫「未實機驗證」，回填 64/64、15111/15111、tempViewSelfSkipped=1、drafting 視圖不可匯出自動改用 plan；「id＝視圖 id−1」改寫為「建視圖前後 OST_Viewers 差集」。
