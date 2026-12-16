# ShadowDust《間隙》開發進度盤點

- 盤點日期：2026-12-15
- Unity 版本：6000.6.0f1
- 最後更新：2026-12-16，加入 Level002 的終點與過關
- 盤點以 `624f57e` 為基準，之後的修改已同步更新在各節

## 摘要

**手部追蹤、手影投射、捏合拖曳的程式都已寫好，但遊戲還不能從頭玩到尾。** 目前的重點有四個：

1. **Level001 已可完整遊玩：** 抓取、吸附、過關，然後自動進入 Level002（使用者已於 2026-12-15 實測）。
2. **主選單沒有開始按鈕**，只能直接播放 Level001。
3. **Level002 已可從頭玩到過關：** 用雙手捧起小鳥、穿越迷宮，依序啟動印記打開石門，到達終點後進入 Level003（已實測）。視覺回饋、動畫與音效尚未製作。
4. **Level003 仍是測試場景**，沒有自己的玩法。

另外，專案目前使用 **Built-in 渲染管線，不是 URP**，這會影響 Shader 的開發方式，需要先決定。

## 如何閱讀本文件

| 標記 | 意義 |
|---|---|
| ✅ 已實作 | 程式完整，且場景中的元件與參考已接好 |
| 🟡 部分實作 | 有程式或物件，但缺少必要部分，或目前設定下無法運作 |
| ❌ 尚未實作 | 找不到對應的程式或物件 |
| 🎮 需實際遊玩確認 | 靜態檢查無法判斷實際效果，可與其他標記並列 |

**「已實作」不代表已通過遊玩測試。** 本次沒有進入 Play Mode。

資料來源：

- **Level001**：透過 Unity MCP 讀取執行中 Editor 的即時數值。
- **MainMenu、Level002、Level003、Ending、DustBox、ShadowCubes**：只讀取場景檔，沒有在 Editor 中開啟。
- **程式碼與 Python**：閱讀原始碼，並確認內附 Python 能匯入 mediapipe 1.2.2、OpenCV 5.0.0、numpy 2.5.4。沒有開啟鏡頭。

路徑如未特別註明，都以 `ShadowDust/Assets/` 為起點。

---

## 1. 專案架構

```
ShadowDust_Package/
├── PythonBridge/            手部追蹤（MediaPipe），由 Unity 自動啟動
│   ├── shadow_bridge.py     主程式：鏡頭 → 3D 關節點、剪影、預覽畫面
│   ├── bridge.py            3D 關節點封包格式，也可單獨執行或重播
│   ├── models/              MediaPipe 模型
│   └── python_win/          Windows 免安裝 Python（被 git 忽略）
├── Tests/                   hand3d_replay.jsonl（427 包錄製資料）
├── tools/                   打包腳本（Mac 用）
└── ShadowDust/Assets/
    ├── 01. Scenes/          正式流程場景
    ├── 02. Scripts/         遊戲流程與各關卡程式；Common/ 為 F1/F2 換場景、命令列截圖
    ├── 03. Meterials/       只有 Walls.mat（資料夾名稱拼錯）
    ├── 04. Shaders/         空資料夾
    ├── 05. Prefabs/         空資料夾
    ├── ShadowCubes/         手影模組（原型，正式關卡沿用）
    ├── DustBox/             吹灰塵模組（原型，尚未接入關卡）
    ├── Editor/              首次開啟專案時打開 ShadowCubes
    └── Scenes/              原型與測試場景
```

### 場景清單（Build Profiles）

| 場景 | 清單狀態 | 內容 |
|---|---|---|
| `Scenes/ShadowCubes` | 停用 | 手影推方塊原型 |
| `Scenes/DustBox` | 停用 | 吹灰塵原型 |
| `01. Scenes/00. MainMenu` | 啟用（第一個載入） | 4 個 Cube、相機、燈光、`GameManager` 物件，無 UI |
| `01. Scenes/Level001` | 啟用 | 拼圖關卡 |
| `01. Scenes/Level002` | 啟用 | 雙手運送小鳥的迷宮關卡 |
| `01. Scenes/Level003` | 啟用 | 身分辨識關卡 |
| `01. Scenes/Ending` | 啟用 | 只有相機與燈光 |
| `Scenes/Level01` | 不在清單 | 舊版測試場景 |

- 專案中的結局場景名稱是 `Ending`，不是 EndScene。
- 沒有自訂的 Build Profile 資產，使用共用的場景清單。

### 資料流

```
鏡頭 → shadow_bridge.py
         ├─ UDP 5065（3D 關節點）→ MediaPipeHandSource ─┬→ MediaPipeHandRig（3D 手）
         │                                              │     └→ ShadowHandProjector → ShadowHand3D（影子碰撞體）
         │                                              └→ ShadowPinchInteractor（捏合、抓取、拖曳）
         ├─ UDP 5067（剪影）    → ShadowHandReceiver → ShadowHand3D（剪影模式）
         └─ TCP 5069（預覽）    → MediaPipePreview
```

---

## 2. 各功能完成狀態

### A. 遊戲架構

| 功能 | 狀態 | 依據 |
|---|---|---|
| GameManager 單例與跨場景保留 | ✅ 🎮 | `02. Scripts/GameManager.cs`：`Awake()` 使用 `DontDestroyOnLoad` |
| 遊戲狀態流程 | 🟡 | `ChangeState()` 只記錄狀態並輸出 Log，沒有事件通知。`Paused` 沒有使用，`LevelComplete` 只有測試選單會設定 |
| LevelManager 關卡載入方法 | ✅ 🎮 | `02. Scripts/LevelManager.cs`：`StartGame()`、`LoadLevel()`、`NextLevel()`、`RestartLevel()`、`ReturnToMainMenu()`、`FinishGame()`。它與 GameManager 在同一物件上，因此也會跨場景保留 |
| 由遊戲觸發關卡切換 | ❌ | 全專案沒有其他程式呼叫上述方法，目前只能用 Inspector 右鍵選單（ContextMenu）觸發 |
| 場景清單 | ✅ | 場景名稱與 `LevelManager` 的 `levelScenes`、`mainMenuScene`、`endingScene` 一致 |
| MainMenu | 🟡 | 有管理物件與 `CameraController`，沒有標題、按鈕或任何 UI |
| Level001 | 🟡 | 見 C 節 |
| Level002、Level003 | 🟡 | 見 D 節 |
| Ending（EndScene） | 🟡 | 只有空場景，沒有結局內容或返回主選單的方式 |

### B. 核心互動系統

| 功能 | 狀態 | 依據 |
|---|---|---|
| PythonBridge 自動啟動與關閉 | ✅ 🎮 | `ShadowCubes/Scripts/MediaPipeBridgeProcess.cs`：`StartBridge()`、`StopBridge()`。設定檔 `autoStartBridge` 為開啟 |
| MediaPipe 手部辨識 | ✅ 🎮 | `PythonBridge/shadow_bridge.py`：`run_camera()`；`bridge.py`：`to_packet()`，最多兩隻手 |
| 手部追蹤資料接收 | ✅ 🎮 | `ShadowCubes/Scripts/MediaPipeHandSource.cs`：`ReceiveLoop()`、`Apply()`、`ToLocalJoints()`，含距離估算與平滑 |
| 3D 手部模型 | ✅ 🎮 | `ShadowCubes/Scripts/MediaPipeHandRig.cs`：`Pose()`。Level001 的 `Left Hand`、`Right Hand` 都已指定來源 |
| 手影投射（視覺） | ✅ 🎮 | Level001 的 `Spot Light (照 3D 手，投影子)` 照射 3D 手，由 Unity 即時陰影產生 |
| 手影碰撞體 | ✅ 🎮 | `ShadowHandProjector.Rasterize()` 計算剪影，`ShadowHand3D.RebuildColliders()` 轉成 BoxCollider |
| Pinch 捏合偵測 | ✅ 🎮 | `02. Scripts/Level01/ShadowPinchInteractor.cs`：`Update()`。拇指尖到食指尖距離除以手掌長度，小於 0.35 開始、大於 0.50 放開 |
| 物件抓取 | ✅ 🎮 | `UpdatePuzzleInteraction()`：抓取游標 XY 範圍 1.2 內最近且 Tag 為 `PuzzlePiece` 的物件 |
| 拖曳 | ✅ 🎮 | 同上，直接寫入 `heldPuzzlePiece.position`，只會改變 XY |
| 放開 | ✅ 🎮 | 手指張開或手部追蹤遺失時放開 |
| 左右手操作 | ✅ | `ShadowPinchInteractor.UpdateHand()`：兩手狀態獨立，可同時各抓一個；另一手拿著的拼圖不會被搶走。左手游標於執行時自動複製 |

### C. Level001 拼圖遊戲

**互動器設定**（物件 `05. LevelController/Level01 Manager`）

| 欄位 | 值 |
|---|---|
| `handSource` | `MediaPipe Hand Source` |
| `spotLight` | `Spot Light (照 3D 手，投影子)` |
| `pinchCursor` | `04. PuzzleGame/Pinch Point` |
| `pinchThreshold` / `releaseThreshold` | 0.35 / 0.50 |
| `projectionPlaneZ` | -1 |
| `puzzlePieceTag` / `grabDistance` | `PuzzlePiece` / 1.2 |

所有 Reference 都已指定。

**三組拼圖比較**

| 項目 | 第 1 組 | 第 2 組 | 第 3 組 |
|---|---|---|---|
| 拼圖世界座標 | (3.68, -0.84, -0.5) | (1.57, 1.06, -0.5) | (1.57, 3.09, -0.5) |
| Slot 世界座標 | (-3.23, -1.01, -0.5) | (-0.56, -1.01, -0.5) | (1.19, -1.01, -0.5) |
| Tag / Layer | `PuzzlePiece` / 7 `Interactive` | 相同 | 相同 |
| BoxCollider | 有 | 有 | 有 |
| `PuzzleCube` | 有 | 有 | 有 |
| `targetSlot` | `Slot01` | `Slot02` | `Slot03` |
| `snapDistance` | 0.5 | 0.5 | 0.5 |
| Rigidbody | Is Kinematic，無重力，凍結 Z 位置與全部旋轉 | 相同 | 相同 |
| 配色（拼圖亮色，Slot 為同色暗色薄片，無碰撞體） | 紅 | 藍 | 綠 |

**功能狀態**

| 功能 | 狀態 | 依據 |
|---|---|---|
| 三個拼圖可被抓取、拖曳 | ✅ | 三者的 Tag 都正確 |
| 三組吸附，各對應一個 Slot | ✅ | `PuzzleCube.Update()`、`Snap()`。拼圖與 Slot 的 Z 已對齊 |
| 吸附後鎖定並自動放手 | ✅ | `PuzzleCube.Snap()` 將 Rigidbody 設為 Kinematic；`ShadowPinchInteractor.IsSnapped()` 排除已吸附的拼圖 |
| 過關判定 | ✅ | `02. Scripts/Level01Controller.cs`：三個拼圖都吸附後觸發一次，畫面顯示「PASS」，並將 `GameManager` 狀態改為 `LevelComplete`。掛在 `Level01 Manager` |
| 過關後切換關卡 | ✅ | `Level01Controller.LoadNextLevel()`：過關 3 秒後呼叫 `LevelManager.NextLevel()`；沒有 `LevelManager` 時直接載入 Level002 |

### D. Level002、Level003

**Level002：雙手手影運送小鳥**（腳本在 `02. Scripts/Level02/`）

| 功能 | 狀態 | 依據 |
|---|---|---|
| 雙手影子位置、距離與高度差 | ✅ | `DualHandShadowInteractor`。門檻以手影長度的倍數表示，不受手的遠近影響 |
| 少一隻手時推算位置 | ✅ | 同上，`ApplySingle()`，最多 1 秒 |
| 捧起、平滑跟隨、平衡、失敗復原 | ✅ | `BirdController`：`Idle`、`Carried`、`Unstable`、`Failed` |
| 迷宮碰撞 | ✅ | `BirdController.MoveUntilWall()` 檢查整段移動路徑。牆壁使用 `BoxCollider2D`，放在 `MazeWalls` |
| 追蹤品質測試（T 鍵） | ✅ | `HandTrackingMonitor`，只供測試 |
| 印記、石門與 Checkpoint | ✅ | `BirdCheckpoint`、`GateController`，順序由 `Level02 Manager` 的 `Level02Controller` 管理，數量可在 Inspector 調整 |
| 終點與過關 | ✅ | 印記全部啟動後到達 `Goal` 即過關。`LevelCompletion` 顯示「PASS」，3 秒後進入下一關 |

印記順序不會隨位置自動改變。修改迷宮路線後，要在 `Level02Controller` 的 `Checkpoints` 清單依小鳥經過的順序排列；目前是 `Checkpoint02`、`Checkpoint01`。

2026-12-15 使用者實測：遊戲可用率 99.5%；原始追蹤為雙手 94.7%、左右認錯 1.6%、只看到一手 3.7%。

舊的測試物件收在 `99. Prototype (disabled)`，沒有刪除。

**Level003：WHO ARE YOU？**（開發中，腳本在 `02. Scripts/Level03/`）

| 功能 | 狀態 | 依據 |
|---|---|---|
| 場景分組 | ✅ | 與 Level002 相同，舊測試物件收在 `99. Prototype (disabled)` |
| 左右手獨立的手勢、掌心與指尖投影 | ✅ | `HandGestureDetector`（已實測） |
| 手勢測試顯示 | ✅ | `HandGestureMonitor`，只供測試 |
| 觸手攻擊與 Space 掙脫 | ✅ | `ShadowAttackController`、`ShadowTentacle`（已實測） |
| 硬體接口 | 🟡 | `HardwareBridge`，目前只輸出 Log，尚未接硬體 |
| 手掌擦除「頓」 | ✅ | `NameEraseController`、`04. Shaders/ErasableText.shader`（已實測）。文字為圖片，放在 `03. Meterials/Identity/Textures` |
| 食指書寫「門」 | ✅ | `StrokeWritingController`、`StrokeCheckpoint`（已實測）。筆畫在 `WhoAreYou/Name_4_Correct`，移動 `Point` 可修改形狀 |
| 霧氣循環 | ✅ | `FogController`、`04. Shaders/WallFog.shader`（已實測）。目前用 F 鍵，外部吹氣輸入呼叫 `SetExternalBlow()` |
| 黑液與觸手質感 | ✅ | `CorruptionController`、`BlackLiquidLine.shader`、`BlackLiquidPool.shader`（已實測） |
| 結局演出 | ❌ | 黑影化煙、名字發光，暫緩 |
| 完整流程與過關 | ✅ | `Level03Controller`、`LevelCompletion`，過關後進入 Ending（已實測）。壁畫為暫代圖 |

### E. 其他功能

| 功能 | 狀態 | 依據 |
|---|---|---|
| DustBox 麥克風吹氣偵測 | ✅ 🎮 | `DustBox/Scripts/MicBlowDetector.cs`：`ProcessBlock()`，用音量與頻譜平坦度區分吹氣和說話 |
| DustBox 灰塵與氣流 | ✅ 🎮 | `DustBox/Scripts/DustField.cs`：`Step()`、`Air()`，26,000 顆粒子 |
| DustBox 表面灰塵層 | ✅ 🎮 | `DustBox/Scripts/DustCover.cs`：`Apply()` |
| DustBox 接入正式遊戲流程 | ❌ | 只存在於已停用的 `Scenes/DustBox` |
| 自訂 Shader | ❌ | `04. Shaders` 是空的，19 個材質都使用 Unity 內建 Shader |
| 筆刷殘影 | ❌ | 沒有 Trail、Line Renderer 或累積貼圖相關程式 |
| Render Texture | ❌ | 只有 `Shadow3DAutoTest.cs` 用來量測亮度，沒有遊戲功能使用 |
| Prefab | ❌ | `05. Prefabs` 是空的，手部系統在各場景中各有一份複本 |
| 音效與音樂 | ❌ | 場景中沒有 AudioSource |

**測試場景與可重複利用的模組**

| 項目 | 用途 |
|---|---|
| `Scenes/ShadowCubes` | 測試手部追蹤與手影碰撞的乾淨環境 |
| `Scenes/DustBox` | 測試吹氣與灰塵 |
| `Scenes/Level01` | 舊測試場景，存有已改名的舊欄位 `puzzlePiece`，`Test_Grab Cube` 沒有 Tag，目前抓不到方塊 |
| `ShadowPinchInteractor` | 以 Tag 尋找物件，其他關卡可直接使用 |
| `MediaPipeHandSource`、`MediaPipeHandRig`、`ShadowHandProjector`、`ShadowHand3D` | 完整手影系統，適合做成 Prefab |
| `MicBlowDetector` | 可單獨作為吹氣輸入 |
| `DustField` | 可重用，但箱子與房間範圍以欄位設定，需依新場景調整 |
| `Shadow3DAutoTest`、`DustAutoTest` | 輸出執行檔後以命令列參數執行的自動測試 |
| `Tests/hand3d_replay.jsonl` | 沒有鏡頭時重播手部資料。**其中沒有捏合動作**（最小比值 0.67，門檻為 0.35），不能用來測試抓取 |

---

## 3. 已知問題

### 高：阻擋遊戲流程

**問題 1、2：三組拼圖無法吸附**（已修正，已實測）
- 原因一：`Puzzle01` 與 `Slot01` 的 Z 差 0.34，大於吸附距離。已將三個拼圖與三個 Slot 的 Z 統一為 -0.5，並貼齊牆面。
- 原因二：吸附後若手仍捏著，互動器會在下一幀把拼圖拉走。現在會自動放手，並且要張開手再捏合才能抓下一個。
- 原因三：`Puzzle02`、`Puzzle03` 缺少 `PuzzleCube`。已補上元件、Rigidbody 與 Slot 外觀。

**問題 3：關卡推進**（已完成）
- 三個關卡過關後都會進入下一個場景，Level003 之後進入 Ending。Ending 目前是空場景。

**問題 4：主選單無法開始遊戲**
- 場景中沒有 UI，也沒有其他輸入會呼叫 `StartGame()`。
- 專案沒有安裝 uGUI 套件（`com.unity.ugui`）。製作選單前需選擇 UI Toolkit，或安裝 uGUI。

### 中：會影響遊玩或後續開發

**問題 5：實際渲染管線不是 URP**
- MCP 回報為 Built-in，`manifest.json` 沒有 URP 套件，Graphics 與所有 Quality 等級也沒有指定管線資產。
- 若要改用 URP，需轉換 19 個材質，並重新確認聚光燈陰影的效果。

**問題 6：Level003 會持續掉落方塊**（已修正）
- 三個關卡的 `ShadowCubeSpawner` 都已停用。

**問題 7：手影碰撞體可能推開尚未吸附的拼圖**（已修正，已實測）
- 影子碰撞體的 Z 範圍（-4 到 0.5）涵蓋拼圖，原本可能在抓取前先把拼圖推走。三個拼圖的 Rigidbody 已勾選 Is Kinematic，不再受力。

**問題 8：吸附後可能被彈開**（已修正，已實測）
- 三個 Slot 外觀的碰撞體已停用，吸附後的拼圖也會固定住。

**問題 9：直接從關卡啟動時沒有 GameManager 與 LevelManager**
- `GameManager` 與 `LevelManager` 只存在於 MainMenu。直接播放 Level001 時，兩者的 `Instance` 都是空的。
- `Level01Controller` 已處理兩者為空的情況。Level002 使用的 `LevelCompletion` 也已處理，日後 Level003 可以直接沿用。

**問題 10：F1、F2 切換場景可能失效** 🎮
- `SceneSwitcher` 會載入 `ShadowCubes` 和 `DustBox`，但兩者在場景清單中已停用。`README.md` 仍寫著可以使用。

### 低：整理與維護

- **問題 11：** MainMenu 的 `LevelManager.currentLevelIndex` 存成 0，程式預設為 -1。在主選單呼叫 `NextLevel()` 會直接跳到 Level002。
- **問題 12：** 原型的除錯文字與快捷鍵（R、F、V、H、C、P、M、WASD、QE）仍會在正式關卡作用。Level001 已停用 `ShadowCubesHud` 與 `ShadowCubeSpawner`，所以沒有除錯文字，R 與 F 也無作用；其餘快捷鍵仍有效。
- **問題 13：** 捏住後再移動到拼圖上也會抓取，不限於捏合的瞬間。需確認是否為預期手感。🎮
- **問題 14：** 每次切換場景都會關閉並重開 Python 與鏡頭，可能造成停頓。🎮
- **問題 15：** `python_win` 被 git 忽略。從 git 取得專案的人需另外執行 `setup_windows.bat`。
- **問題 16：** Unity MCP 套件指向 `#main`，版本不固定。
- **問題 17：** `README.md` 與 `開發說明.md` 只介紹兩個原型，沒有提到正式關卡。

**Console 狀態：** 盤點開始時為 0 個 Error、0 個 Warning。盤點期間新增 16 筆 `MCP-FOR-UNITY` 訊息，來自 MCP 讀取元件資料，與遊戲程式無關。

---

## 4. 腳本依賴關係

```
GameManager ←── LevelManager ←── Level01Controller

ShadowPinchInteractor ──→ MediaPipeHandSource、Spot Light、Pinch Point、PuzzleCube.isSnapped
        │
        └─（以 Tag "PuzzlePiece" 尋找）──→ Puzzle01～03

PuzzleCube ──→ targetSlot（Transform）
Level01Controller ──→ PuzzleCube.isSnapped（三個拼圖）、GameManager、LevelManager.NextLevel()

MediaPipeBridgeProcess ──→ PythonBridge/shadow_bridge.py ──→ bridge.py
MediaPipeHandRig       ──→ MediaPipeHandSource
DualHandShadowInteractor ──→ MediaPipeHandSource、Spot Light、ShadowProjection、OneEuroFilter
BirdController           ──→ DualHandShadowInteractor、BirdSpawnPoint、迷宮的 Collider2D
Level02Controller        ──→ BirdController、BirdCheckpoint ──→ GateController
Level02Controller        ──→ LevelCompletion ──→ GameManager、LevelManager

ShadowHandProjector    ──→ MediaPipeHandRig、Spot Light、ShadowHand3D、ShadowHandReceiver
ShadowHand3D           ──→ ShadowHandReceiver
ShadowSourceSwitch     ──→ ShadowHand3D、ShadowHandProjector、燈光
ShadowCubesHud         ──→ 上述手影元件、ShadowCubeSpawner

DustHud ──→ DustField ──→ MicBlowDetector
                      ──→ DustCover
```

- 手影元件共用 `ShadowCubes/Settings/ShadowCubesSettings.asset`，DustBox 共用 `DustBox/Settings/DustBoxSettings.asset`。修改設定檔會影響所有使用它的場景。
- **目前缺少的連結：** 主選單 → `LevelManager.StartGame()`。
- `ShadowPinchInteractor` 會讀取 `PuzzleCube.isSnapped`，用來自動放手並排除已吸附的拼圖。

---

## 5. 建議的後續開發順序

| 順序 | 工作 | 完成條件 |
|---|---|---|
| 1 | ✅ 已完成：實際遊玩確認三組吸附 | 三組都能抓取、吸附並保持固定 |
| 2 | ✅ 已完成：過關後自動換關 | 從主選單進入 Level001，三組完成後進入 Level002 |
| 3 | 製作最簡單的主選單與結局畫面 | 不用右鍵選單就能走完整個流程 |
| 4 | 決定使用 URP 或 Built-in | 決定寫入本文件，需要時完成材質轉換 |
| 5 | 將手部系統做成 Prefab | 各場景共用同一份 |
| 6 | ✅ Level002 終點與過關已完成；設計並實作 Level003 | 兩關各有玩法與過關條件 |
| 7 | 自訂 Shader、筆刷殘影、音效 | 依美術方向決定 |

第 4 項必須在製作 Shader 與 Render Texture 效果之前完成，否則可能需要重做。

---

## 6. 下一個最小可執行任務

**目標：讓主選單可以開始遊戲。** Level001 已經可以玩，但還不能從主選單進入。

**驗收條件**

- [ ] 在 MainMenu 場景按下 Play 後，可以用畫面上的操作呼叫 `LevelManager.StartGame()` 進入 Level001
- [ ] 從主選單開始，完成 Level001 後會經由 `LevelManager.NextLevel()` 進入 Level002
