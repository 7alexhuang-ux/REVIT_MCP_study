# imrevitfarclip 報告：export_named_views 的 farClipMeters 在真的 Revit 上驗證（2026-12-06）

結論：**外掛輸出正確，不需要修。** 之前未驗證的兩個假設（偏移量＝屬性面板的值；起算點＝眼點）都在 Revit 2024 實機上成立。

## 環境與做法

- Revit 2024.3（本機 2023／2024／2025 都有；外掛 R24 build 0 錯誤，R25 有既有的 System.Drawing 錯誤，沒動）。
- 外掛：`dotnet build -c Release.R24`（分身 `im3dlead2r`，commit d363cbb）→ 只換 `%APPDATA%\Autodesk\Revit\Addins\2024\RevitMCP\RevitMCP.dll`。原檔先備份到 `C:\Temp\imrevitfarclip\addin_backup\`，測完還原並用 `cmp` 確認逐位元相同。
- 模型：Revit 內建範例 Snowdon Towers Architectural 的**複本**（`C:\Temp\imrevitfarclip\snowdon_copy.rvt`），原檔與 NAS／Drive 都沒碰。該模型本來就有 20 台透視相機、16 個正交 3D 視圖，不用另建模型。
- 外掛埠：`REVIT_MCP_PORT=9333`（不用預設 8964）。呼叫端用 Node 22 內建 WebSocket 寫的 `tools/farclip/rc.mjs`（不需 npm 安裝）。
- 測試用資料沒有存檔：測邊界值時用 `set_camera_pose` 改了複本裡 At Ramp 的遠裁剪，Revit 以強制結束收場、沒有儲存。

## 逐點結果（計畫見 docs/FARCLIP_REVIT_VERIFY.md）

| 點 | 結果 | 數值與證據 |
|---|---|---|
| M1 數值＝屬性面板 | PASS | At Ramp：屬性面板「遠裁剪偏移」136' 2 19/64" ＝ 136.1914 ft ＝ 41.511 m；JSON `farClipMeters` 41.511（截圖 revit_atramp_props.png）。另 14 台由相機管理的 `FarClipCm` 對照，全部相等（crop_far_vs_farclip.json） |
| M2 單位換算 | PASS | 專案顯示單位是英呎英吋（屬性面板 136' 2 19/64"），輸出是公尺，換算 ×0.3048 後四捨五入到 0.001，15 台全部吻合 |
| M3 起算點 | PASS：**眼點起算** | 用 `viewsync_debug_fov` 讀相機裁剪框（原點＝眼點）：遠面距離 `cropMin.z` 與偏移量 15/15 相等（例：Spiral Stair Loft 32.856 ft ＝ 10.015 m；Green Roof 430.44 ft ＝ 131.199 m）。所以扇形半徑直接用 farClipMeters 正確，不需加眼點到目標點的距離。這是 API 讀值證據，不是看圖估的 |
| M4 遠裁剪關閉 | PASS | 5 台（River View、Street View ×2、Roof Garden、Camera fr Above）欄位省略。Roof Garden 的屬性面板「遠裁剪啟用」未勾、偏移量欄灰色但仍有 179' 5 189/256"（＝54.705 m），外掛因關閉而不輸出，行為正確（截圖 revit_roofgarden_props.png） |
| M5 正交視圖 | PASS | 16 個正交 3D 視圖（含 `{3D}`）全部沒有欄位 |
| M6 範圍外 | PASS | 偏移 0.30 m、0.49 m 省略；0.51 m 輸出 0.51；200000 cm 輸出 2000；199999 cm 輸出 1999.99；250000 cm（2500 m）省略（edge_cases.json） |
| M7 端到端（IM） | PASS（用測試建築搭真資料） | ① 真實匯出檔進 `convertNamedViews`→`buildCameraMarks`：15 台有值＝實線且長度＝該值、5 台＝預設長度虛線、正交不畫，10 項測試通過；② 索引圖瀏覽器測試：3 台實線＋1 台虛線，扇形半徑實線 90 px（上限夾 18～90 px）、虛線 76.1 px（預設 6 m）；③ 手機 390 寬 scrollWidth 390（無橫向溢出）、scrollHeight 2170 |

M7 的限制要講清楚：真正的 Snowdon 模型沒有轉成網站用的 GLB／平面圖，所以索引圖是把 4 台**真實相機的眼點平移**到網站既有的測試建築裡看（方向與 `farClipMeters` 照原值）。扇形長度被畫面上限夾在 90 px，所以 10 m／30 m／34 m 看起來一樣長；長度數值本身由單元測試保證。

## 外掛觀察（不影響本次結論）

- 所有透視視圖 `fovVerticalDeg` 都是 null（LESSONS L-06，已知，網站用預設 60°）。
- 少數相機（Street View (Real)、Green Roof、Camera fr Above）在匯出的 warnings 有「RealisticWithEdges 沒有對應 viewerMode」，是既有行為。

## 過程中的事件（誠實記錄）

1. 開 Revit 一共跳出：未簽署外掛安全提示（逐個按「Load Once」，不是 Autodesk 登入）、Rhino.Inside 版本選擇（選 Rhino 8，Esc 無效）、Snowdon 6 個連結找不到（選「忽略並繼續」）。沒有出現任何 Autodesk 登入或密碼畫面。
2. 第一次要重開 Revit 時，`taskkill /PID` 被 Git Bash 把 `/PID` 當路徑轉換、沒有生效，結果同時有兩個 Revit（都是我開的，PID 58336、59504）。立刻用 `MSYS_NO_PATHCONV=1 taskkill /PID` 停掉這兩個，之後只剩一個。
3. 用座標點擊「Load Once」時前景切換失敗，約 30 次點擊落在使用者螢幕上的 VS Code「是否允許不信任檔案」對話框的空白處（沒有點到任何按鈕，對話框原樣還在）。之後改用 PostMessage 直接送給 Revit 按鈕，不再動滑鼠。**請 Alex 確認 VS Code 該對話框仍是未回答狀態**。
4. 為了讓 Revit 在前景截圖，用 ALT 鍵切前景，造成一次功能表快速鍵提示（已按 Esc 解除）。
5. 沒有動：ProgramData 的 RhinoInside 設定（無權限改，沒改）、使用者其他外掛、任何 NAS／Drive 檔案。Revit 與外掛都已結束，`REVIT_LOCK.txt` 已刪，外掛 DLL 已還原。

## 產出

- REVIT_MCP_study 分支 `im3dlead2r`：規格 commit `4059429`（spec:），本報告與 `tools/farclip/`（rc.mjs、verify-crop-far.mjs、verify-edges.mjs，可重跑）。
- issue-manager 分支 `imrevitfarclip`（起點 origin/im3dlead2）commit `79125e6c`：真實匯出樣本、10 項單元測試、2 項瀏覽器測試、規格 §11.9 補記、CHANGELOG。
- 截圖：本目錄 `revit_*.png`、`im_keyplan_real_farclip_*.png`；副本在 `C:\Users\womic\imrevitfarclip_*.png`。
- 完整匯出：`named_views_snowdon_r2024.json`（36 視圖）。

## 沒做 / 後續

- `aspect`（畫面長寬比）匯出仍未做（D-1105 範圍外）。
- 沒用實際 Revit 畫面做「哪些牆被裁掉」的圖像比對，因為 API 讀到的裁剪框遠面距離已直接證明起算點；若 Alex 想再有圖證，可補一輪放標記牆的圖像測試。
