# 0.7.13 驗證步驟（主線部署後）

> 對象：Snowdon 驗證專案，**`-Port 8974`**（8973 是另一個 Revit 實例，不要送指令）。視圖：A101 L1＝**1350581**、A102 L2＝**1350631**。
> 部署：`DrawingExport/deploy.ps1`（Revit 關閉時）；`ping` 回 `0.7.13` 才往下。所有工具都在 `DrawingExport/tools/`，輸出資料夾下方範例可自訂。
> **本文件建立時全部尚未實機驗證**；離線（`check_*.py --selftest`）只證明腳本邏輯與做法。

## 0. 先確認

```powershell
curl.exe -s -X POST http://127.0.0.1:8974/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
```
`data.version` 要是 `0.7.13`。

## 1. 標籤族群符號 `export_tag_symbols`（約 10 秒／視圖）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_tag_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/tagsym0713_l2 -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_tag_symbols.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/tagsym0713_l1 -Port 8974
```

| 項目 | 預期（離線資料推得；實機要比對） | 實測 |
|---|---|---|
| A. 標籤類型數＝標籤類型數 | L2：4 類（Window Tag 2228382、Door Tag 2240266、Room Tag 516732、Wall Tag 1225328），標籤 69 個；L1：4 類（Room 516732、Wall 1225328、Door 2240266、Planting Boxed 2288901），標籤 89 個；且與 `export_tags` 的 `symbolId` 集合相同 | |
| B. 貼回 | 符號線貼回後在匯出圖面同元件找得到 ≥ 95%（離線合成 100%：L2 276／276、L1 356／356） | |
| C. Window Tag 形狀 | `lines` 4 條斜線（菱形），外框約 ±0.305 m；`check_tag_symbols.py` 標「含斜線」 | |
| D. Door Tag 形狀 | 4 條（兩條折線＋兩條直線＝長圓角），外框約 0.914×0.457 m；Room Tag 4 條矩形約 1.524×0.457 m（tagHead 在上緣中點） | |
| E. 引線 | Wall Tag（全有引線）`leaderMode＝consensus`，符號 4 條矩形；Window／Door／Room `noLeaderInstances`；`extraLines`＝引線數 | |
| F. `apiGeometry.curves` | 預期 0（標籤也取不到 `get_Geometry`）；非 0 就是新發現，記下來 | |
| G. 耗時／警告 | `stats.warnings` 空；`elapsedMs` 約等於一次 export_view_2d（2–8 秒） | |

通過判準：`check_tag_symbols.py` 輸出「結果： 全部通過」，C／D 的形狀與上表相符。不符時看 `tag_symbols.json` 的 `symbols[typeId].variants`（同型被分成幾群）與 `instances[].symbolCoverage`。

## 2. 詳圖線 `export_detail_lines`（約 5 秒／視圖）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_detail_lines.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/detail0713_l2 -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_detail_lines.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/detail0713_l1 -Port 8974
```

| 項目 | 預期 | 實測 |
|---|---|---|
| A. 數量 | L2：`curves` 8 條＝`export_view_2d` 的 Lines 類別 8 個元件 8 條線（4 組 X 記號）；L1：2 條＝2 個元件 | |
| B. 位置 | 頂點到匯出圖面同元件線 ≤ 0.02 ft，100% | |
| C. 逐線 | `drawn[]` 條數與匯出圖面相同；`wmm`＝0.2032（離線資料，pen 1） | |
| D. 對帳 | `stats.export2dLinesCategory` 與腳本算的相同 | |
| E. 線樣式 | `lineStyle.name`／`cat`／`sub`／`pen` 有值（記下實際線樣式名稱）；`overrides` 若有，記下 | |
| F. 非 DetailCurve | `stats.modelCurvesSkipped`、`noGeometry` 應為 0；非 0 要查是哪些元件（A 項若報「只在匯出圖面」就是這種） | |

加 `-FilledRegions` 另看 Filled Region 邊界（L2 是否有 Filled Region 離線資料沒有，`stats.filledRegions` 記下數量）。

## 3. 族群符號涵蓋率（`export_family_symbols`，約 1–2 分鐘；**先不帶、再帶 `-FootprintForNoCurves`**）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0713_l2 -Name base -Port 8974
pwsh -NoProfile -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/sym0713_l2 -Name fp -Port 8974 -FootprintForNoCurves -SkipRevitExport
```
（第二次沿用第一次的 `base_revit.json`：把 `fp_revit.json` 複製自 `base_revit.json`，或不加 `-SkipRevitExport` 重匯出。）

| 項目 | 預期／要記的數字 | 實測 base | 實測 fp |
|---|---|---|---|
| `stats.coverage.familyInstancesTotal`（真分母） | 離線推得：1235＋93（收集階段略過）＝約 1328 | | |
| `coverage.used`（用到） | base：267（與 0.7.12 相同）；fp：267＋`footprintForNoCurvesInstances` | | |
| `coverage.notUsedByReason` | `read:noCurves`≈510、`read:nonVertical`≈458、`collect:subComponent`≈76、`collect:viewSpecific`≈17；fp 時 `read:noCurves` 減少 | | |
| `coverage.hostNotFamilyInstance` | 牆、樓板、樓梯、欄杆等（不是 FamilyInstance，不可能有符號） | | |
| Furniture 涵蓋 | base：用到 8、`read:noCurves` 15；其餘 38 個去向由 `coverage` 解開 | | |
| `compare_symbols.py` 各類別 recall／extra | fp 相對 base：Furniture／燈具／設備的 recall 上升多少、extra 上升多少；柱、豎框、Site 的 extra 是否變糟（0.7.1 的教訓） | | |

決策規則：fp 讓 Furniture／設備類 recall 明顯上升（建議 ≥ +20 點）且整體 extra 增加 ≤ 3 點，才建議網頁端預設開 `footprintForNoCurves`；否則維持預設關，只對 Furniture 開（`solidFootprintCategories` 已可指定類別，`footprintForNoCurves` 目前不分類別）。

## 4. 探針失敗原因與 `run_probe.ps1`（約 1–5 分鐘）

```powershell
pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350631 -OutPath C:/Temp/drawing2d/probe0713_l2.json -Port 8974
```

| 項目 | 預期 | 實測 |
|---|---|---|
| 腳本不再報 JSON 解析錯誤 | 完整印出 control／region／log，最後 `wrote …` | |
| 1350650、1607271 的 `reason` | 印 `note`（主因）與 `reason`（各條件濾掉的點數、`topBlockers`）；離線推論：不是區域太小、不在裁剪框外，**疑為被既有元件外框占住**——實測證實或推翻（`rejectedByExistingElement` 是否≈`gridPoints`） | |
| 1350641、2408688 | 與 0.7.12 的結果相同（cut 7.583／下緣 7.333；cut 15.083／下緣 13.667） | |
| `modelElementCount.unchanged` | `true`、`rolledBack＝true` | |

`reason.topBlockers` 若是少數大型元件（牆、樓梯、欄杆）占住，下一版考慮用精確輪廓取代軸向外框或縮小 0.6 ft 邊界；若是格點少（`gridPoints` 很小）才是區域問題。

## 5. 回報內容

各步驟的「實測」欄、`check_*.py` 輸出、`stats.coverage`、`regions.<id>.reason`、`apiGeometry` 的值貼回，並更新 `docs/schema.md` §32 的「未驗證」項與 `CHANGELOG.md`。

## 主線實測（2026-12-09 06:29，Snowdon 實例 port 8974）
- 部署：關 Snowdon、備份 backup/20261209_062506、直接覆蓋（雜湊一致）、重開按 Always Load 與 Rhino 8；ping 0.7.13。
- 標籤符號：L2 標籤 69／類型 4（Door 15、Room 11、Wall 26、Window 17）全部通過；L1 標籤 89／類型 4 全部通過；typesWithoutLines 0、tagsNotIn2dExport 0。
- 詳圖線：L2 8 條（Medium 6、Thin 2）、L1 2 條，與 export_view_2d 的 Lines 類別對帳一致，全部通過。
- 族群符號涵蓋率（L2）：預設 267／1235（host 113、linked 154）；開 FootprintForNoCurves 後 459（host 254、linked 205、footprint 386）。未用原因：子元件（Furniture 38 等）、視圖專屬 Generic Annotations 17、無曲線（Duct Fittings 76 等）。
- 探針（L2）：已回滾、元件數不變；兩個量不到的區域原因＝區域內格點全被既有元件外框占住（樓梯 881948、746421），找不到放探針的空地。
