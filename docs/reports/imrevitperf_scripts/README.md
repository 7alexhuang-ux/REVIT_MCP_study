# imrevitperf 驗證腳本（2026-12-06）

pyRevit CLI 用的唯讀探測腳本，對**模型複本**執行（不存檔）。路徑寫死為 `C:\Temp\imrevitperf\`，換機器要改。

| 檔案 | 用途 |
|---|---|
| `probe.py` | 找 Aluminium Sheet 面板、其材質與外觀資產的沖孔相關屬性 |
| `probe2.py` | 傾印 `Aluminum 1100-H14` 外觀資產全部屬性（含連接的 UnifiedBitmap）、列出所有 `metal_perforations=1` 的材質 |
| `probe3.py` | 匯出單片板的 Revit 寫實模式影像 |
| `probe6.py` | 反射載入 R25 建置，用**新的匯出器**對小範圍剖切盒匯出 GLB |
| `measure.py` | 從 Revit 影像量孔徑與列距 |

執行：`pyrevit run <腳本> <複本.rvt> --revit=2025`（先確認沒有 Revit 在跑、可用記憶體 ≥10 GB、取得 REVIT_LOCK）。
