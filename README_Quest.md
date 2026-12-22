# 《間隙》Quest 3 版

《間隙》的頭盔版。手用 Quest 3 原生的手部追蹤，吹氣用頭盔麥克風，不用鏡頭、鍵盤、滑鼠或 Python。從主選單一路玩到結局都在頭盔裡完成。

## 打開專案

1. Unity Hub 安裝 **Unity 6000.6.0f1**（版本要一樣，不同版本會要求升級專案）。
2. 要輸出給頭盔，再加裝 **Android Build Support**，底下的 OpenJDK、Android SDK & NDK 都要勾。
3. Unity Hub 按「Add」，選 `ShadowDust` 資料夾（裡面有 Assets 的那一層）。第一次開要重建 Library，十幾分鐘。
4. 開 `Assets/Quest/Scenes/00. MainMenu.unity` 按 Play，會用錄好的手（`Tests/hand3d_replay.jsonl`）代替頭盔跑。按 Play 不會出現在頭盔裡，要在頭盔裡玩就輸出 APK。

Windows 上專案放淺一點的資料夾，例如 `C:\ShadowDust`，避免路徑太長。

## 裝進頭盔

1. 頭盔開啟開發人員模式（手機 Meta Horizon App → 頭戴裝置設定 → 開發者模式）。
2. Unity 選單「ShadowDust → Quest：輸出《間隙》APK」，檔案在 `ShadowDust/Build/JianxiQuest.apk`。
3. 頭盔接 USB，戴上後會跳「允許 USB 偵錯」，勾「一律允許這台電腦」再按允許。
4. 安裝：`adb install -r JianxiQuest.apk`，或把 APK 拖進 Meta Quest Developer Hub。adb 在 Unity 安裝資料夾的 `PlaybackEngines/AndroidPlayer/SDK/platform-tools` 裡。

裝好之後就一直在頭盔裡，關機也不會不見。從頭盔打開：Meta 鍵 → 應用程式庫 → 右上角選「未知來源」→ ShadowDust。第一次開會問能不能用麥克風，按允許。

## 怎麼玩

每個場景都通用：

- **雙手舉到眼前**：主選單開始遊戲、結局回到主選單；開場和 Level001 醒來的運鏡中舉 2 秒跳過。手要先放下再舉，只是被頭盔看到不算。
- **右下角「設定」**：食指往前戳。可以跳到任一場景、調麥克風靈敏度（1～10，存在頭盔裡）。它固定在房間裡，轉頭不會跟著動；找不到就長按 Meta 鍵重設視角。

各關：

- **主選單**：牆上寫 SHADOW DUST，雙手舉到眼前開始，接著播開場。運鏡時整個視角跟著鏡頭走，低頭抬頭由自己控制。
三個關卡開始前各有一段示範，教這一關的手勢。雙手舉到眼前可以跳過，右下角設定的「示範」按鈕可以重看。

- **Level001 壁畫拼圖**：從棺木醒來後，拇指和食指捏住碎片的影子拖到壁畫缺口，兩隻手可以各抓一塊。全部拼上就過關。
- **Level002 小鳥迷宮**：兩隻手並攏靠近小鳥把它捧起來，雙手一起移動帶牠走。照順序碰印記打開石門，帶到終點就過關。兩手分開、高低差太大或碰到牆，小鳥會飛回上一個印記。
- **Level003 霧牆**：
  1. 對著頭盔下緣吹氣把霧吹散，吹越用力散越快。
  2. 看到壁畫後觸手會抓手。沒接 Arduino 時被抓住 3 秒自動掙脫；接了 Arduino 拉繩，要甩手掙脫，10 秒沒掙脫 Arduino 會自己放鬆。霧會重新長回來。
  3. 字換成 WHO ARE YOU？後再吹散一次。
  4. 手掌張開對著牆抹，把名字擦掉。
  5. 伸出食指照筆順寫字，寫完過關。
- **結局**：雙手舉到眼前回主選單。

## 接 Arduino 拉繩

Arduino Mega 用 USB 接在電腦上（程式是 `arduino/shadow_rope`，115200）。遊戲在這些時候送指令：主選單 e（全部解除）、z（換下一位）；開場跌倒 j；Level001 醒來 t，結束 r；Level003 觸手抓住 b，放開 x。

接線、燒錄、測試和排除問題，看 [arduino/README.md](arduino/README.md)。全部在 Unity 選單 **ShadowDust → Arduino：接線與測試** 操作。

- **頭盔單機玩（APK）**：頭盔和電腦連同一個 Wi-Fi，在 Arduino 視窗勾「讓頭盔也能連」後按「連線」，再開遊戲。Unity 要開著，不要按 Play。
- **用 Quest Link 在 Windows 玩**：直接按 Play，遊戲會自己連 Arduino。視窗會先讓出序列埠，停止後再接回來。
- **沒有開 Unity 的電腦**：改開 `tools/arduino_relay.command`（Mac，要先 `python3 -m pip install pyserial`）或 `tools/arduino_relay.bat`（Windows）。和 Arduino 視窗二選一。
- **預設會充氣**：Level003 被抓住時送 `b`，繩子拉緊、氣囊打氣（板子限制每次 3 秒、每輪共 10 秒，氣不會自己放掉，換下一位玩家前要拔管放氣）。右下角設定的「會充氣／不充氣」開關可以關掉。不充氣時遊戲不送 `b`，Level003 被抓住時氣囊不充、繩子也不拉（`b` 同時管這兩個），3 秒後自動放開。其他拉繩照常。
- Arduino IDE 的序列埠監控視窗要關掉，不然序列埠被佔住。
- 右下角設定會顯示 Arduino 狀態：「已連上」、「沒訊號」（電腦有回應，Arduino 沒接好）、「未連線」（找不到電腦）。Mac 顯示未連線時，先到 系統設定 → 隱私權與安全性 → 區域網路，打開 Unity（用中繼程式時是「終端機」）。
- 右下角設定的「拉力 －／＋」調繩子的初始鬆緊，只有接上 Arduino、繩子是鬆的時候能調。

## 想調整

- 吹氣靈敏度：頭盔裡用右下角設定調；預設值在 `Assets/Quest/Scripts/QuestMicSensitivity.cs`，吹氣細節在 `Assets/Quest/Settings/QuestMicSettings.asset`。
- 「手舉到眼前」的範圍：`Assets/Quest/Scripts/QuestRaiseHands.cs` 開頭的 MinForward、MaxForward、MinUp、MaxSide（公尺，以頭為原點）。
- 站的位置、手的大小：`Assets/ShadowCubes/Settings/ShadowCubesSettings` 的 questHeadPosition、handScale。

## 改了關卡之後

`Assets/Quest/Scenes` 裡的場景是產生出來的，不要直接改。改原本的關卡場景後，用選單「ShadowDust → Quest：從遊戲場景產生 VR 場景」重新產生；輸出 APK 時也會自動先產生一次。產生時會把相機換成頭盔架、手換成頭盔原生的手、OnGUI 文字改寫在牆上，並加上舉手、吹氣、右下角設定這些頭盔版元件。

## 程式在哪

- `Assets/Quest/Scripts`：關卡用的頭盔元件
  - QuestCutscene（運鏡跟著走、跳過）
  - QuestRaiseHands（舉手開始）
  - QuestFogBlow（麥克風吹霧）
  - QuestSceneMenu（右下角設定）
  - QuestAutoEscape（觸手自動掙脫）
  - QuestFlowTest（流程測試）
- `Assets/ShadowCubes/Scripts/Quest`：手和頭盔架
  - QuestHandSource、QuestNativeHand（原生的手）
  - QuestRig（頭盔架）
  - QuestPokePanel（右下角面板）
  - QuestFakeHands（測試用的假手）
- `Assets/Editor/QuestScenes.cs`：產生 VR 場景
- `Assets/Editor/QuestBuild.cs`：輸出 APK 和測試版

關卡程式讀手要用 `HandTracker` 和 `IHandPose`，不要寫死 MediaPipe 的 21 點編號，這樣電腦版和頭盔版都能用。

## 自動測試

用選單「Quest：輸出《間隙》Windows 測試版」（Mac 用 `QuestBuild.BuildGameMacTest`）輸出執行檔，再加參數執行：

`-questflowtest 輸出資料夾 -questreplay Tests/hand3d_replay.jsonl`

會用錄好的手從主選單走到結局，在輸出資料夾留下截圖和 result.json。有接 Arduino 時再加 `-questarduino`，會一起檢查送出的指令和 Arduino 的回報；這會真的拉繩和充氣。

## 有問題

- **頭盔顯示未授權、裝不進去**：拔插一次 USB 線，戴著頭盔等「允許 USB 偵錯」跳出來。每次 Unity 用批次模式輸出都可能讓授權失效。
- **吹不動霧**：右下角設定把靈敏度調高；確認第一次開啟時有允許麥克風。
- **手不見或手影是歪的**：長按 Meta 鍵重設視角，再重新進場景。
- **Windows 開專案有紅字**：截 Console 的紅字給負責的人。
- 這個分支把色彩空間改成 Linear，電腦版的光線也會跟著不一樣，合回 main 前要先決定。
