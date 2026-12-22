# ShadowDust：手影推方塊＋吹灰塵

兩個小互動，放在同一個 Unity 專案裡：

- **手影推方塊**：手放到鏡頭前，牆上的手影可以推動方塊。
- **吹灰塵**：對麥克風吹氣，把箱子上的灰吹掉。

## 怎麼打開

1. 用 Unity Hub 安裝 **Unity 6000.6.0f1**（版本要一樣）。
2. Unity Hub 按「Add」→「Add project from disk」，選 `ShadowDust` 資料夾。第一次開要等幾分鐘。
3. 按上方的 ▶ Play。

系統問能不能用相機、麥克風，或防火牆跳出詢問，都按允許。

## 怎麼玩

- **F1** 手影推方塊、**F2** 吹灰塵
- **R** 重來

手影推方塊：W／A／S／D／Q／E 移動燈，燈越靠近手影子越大。

吹灰塵：滑鼠指哪裡就吹哪裡；沒有麥克風時按住空白鍵也能吹。

## 想調整

點 Project 視窗裡的設定檔，在右邊 Inspector 改數字，每一項滑鼠停上去都有說明：

- 手影：`Assets/ShadowCubes/Settings/ShadowCubesSettings`（手的大小、鏡頭、掉方塊的速度）
- 吹灰塵：`Assets/DustBox/Settings/DustBoxSettings`（吹氣靈敏度、灰塵數量、風力）

吹灰塵的靈敏度也可以在 Play 時用左上角的滑桿調。

## 有問題

- **沒有鏡頭畫面**：Windows「設定 > 隱私權與安全性 > 相機」打開「讓桌面應用程式存取相機」，關掉其他在用鏡頭的軟體。
- **吹氣沒反應**：把左上角的「觸發門檻」滑桿往左拉。
- **其他錯誤**：截 Unity 下方 Console 的紅字給負責的人。

要改程式、看完整按鍵和資料夾說明，看 `開發說明.md`。

Quest 3 版的玩法和輸出看 [README_Quest.md](README_Quest.md)，Arduino 拉繩與氣泵的接線和操作看 [arduino/README.md](arduino/README.md)。
