# Konekeba Avatar Toolkit

[English](README.md) | 繁體中文 | [日本語](README.ja.md)

免費開源的 3D 虛擬角色工具，只需一支網路攝影機，即可即時追蹤臉部、上半身與雙手。

## 系統與裝置需求

- Windows 10/11（64 位元）
- 網路攝影機
- [OBS](https://obsproject.com/)
- [Unity Hub](https://unity.com/download) 與 [**Unity 2022.3.62f3**](https://unity.com/releases/editor/whats-new/2022.3.62f3)
- 角色模型：Unity Prefab、FBX（Humanoid 骨架）或 VRM 0.x。有 Prefab 時建議用 Prefab。目前還不支援 VRM 1.x，用 VRoid Studio 匯出時請選 VRM 0.0

## 1. 安裝

1. 從 [Releases](https://github.com/Kiri487/Konekeba-Avatar-Toolkit/releases) 下載 `Konekeba.unitypackage`。
2. 用 Unity 2022.3.62f3 建立新專案，範本選 **3D (Built-In Render Pipeline)**。
3. 從選單 **Assets → Import Package → Custom Package** 選擇 `Konekeba.unitypackage`，再按「Import」。
4. 完成後會自動開啟控制台。沒有出現時，可從選單 **Konekeba → Control Panel** 開啟。

## 2. 放入角色

1. 依模型安裝需要的元件，「設定 → 額外的模型支援」有官方頁面的連結。安裝前請先停止 Play。
   - **lilToon**（模型使用 lilToon 材質時）：從[官方 GitHub](https://github.com/lilxyzw/lilToon/releases) 下載 `jp.lilxyzw.liltoon-版本.zip`。在專案的 `Packages` 資料夾裡新增 `jp.lilxyzw.liltoon` 資料夾，把 zip 的內容解壓縮到裡面，再回到 Unity 等待匯入。
   - **UniVRM**（使用 VRM 檔時）：從[官方 GitHub](https://github.com/vrm-c/UniVRM/releases) 下載標示 **VRM 0.x** 的 `UniVRM-版本.unitypackage`，用和 Konekeba 相同的方式匯入。請勿選擇 VRM 1.0 的檔案。
   - 已測試的版本是 lilToon 1.9.0 與 UniVRM 0.131.4。其他版本無法使用時，請改用這兩個版本。
2. 匯入模型的 unitypackage。VRM 檔可跳過這一步。
   - 只有 FBX 時，把 FBX 和貼圖拖進 Project 視窗。選取 FBX，在 Inspector 的「Rig」將 Animation Type 設為 Humanoid，再按「Apply」。
3. 按控制台右上角的「▶︎ 開始使用」，會自動進入 Play。結束時，按同一個位置的「■ 停止使用」。
4. 把 Prefab、FBX 或 VRM 檔拖進「衣櫃」分頁的「＋ 新角色」。

角色和設定會自動保存。模型檔不會另外複製，請先把 VRM 檔放在固定的資料夾，移動或刪除後會無法載入。

## 3. 開始追蹤

1. 在「直播」分頁按「掃描」，選擇攝影機和模式。
2. 讓臉和雙肩入鏡，按「開始追蹤」，第一次啟動可能需要較久的時間。
3. 坐好後按「坐姿置中」。「僅臉部」模式不需要這一步。

### 表情校正與自動辨識

1. 到「校正 → 表情校正」，流程選「快速（建議）」，再按「開始校正」。想要更準確，可改選「標準」。
2. 到「表情」分頁按「＋ 新表情」，再按「＋ 加入形狀」，選擇要改變的臉部形狀。
3. 按「錄製」展開設定，再按「錄製我的表情」，依提示做出表情。

之後做出相同的表情，角色就會自動切換，不需要時可以關閉。如果經常誤判，按齒輪調高「觸發門檻」。錄製只記錄數值，不保存影像。

如果校正後角色笑得太大，或想換一種嘴型，到「表情 → 即時表情」調整「幅度」或選擇「形狀」。

### 聲音輔助嘴型（母音辨識）

1. 在「直播」分頁的「聲音」按「掃描」，選麥克風後按「開啟麥克風」。
2. 到「校正 → 麥克風嘴型校正」選擇語言，按下方的校正按鈕（例如「校正中文母音」），再依提示發音。未校正時，聲音只控制嘴巴開合的大小。
3. 想換某個母音的嘴型，到「表情 → 說話嘴型 → 母音形狀」選擇「形狀」或調整「幅度」。

## 4. OBS 擷取

1. 在「直播」分頁按「開始輸出」。
2. 在 OBS 新增「遊戲擷取」，模式選「擷取特定視窗」，視窗選 KonekebaOutput，勾選「允許透明」。
3. 用「全身、半身、特寫」切換畫面範圍。選好範圍後，也可以在輸出視窗拖曳或滾動滾輪來微調，再按「保存角度」。按旁邊的齒輪可以改名，或再新增最多五個範圍。

直播時請勿按「■ 停止使用」。暫時離開時，可按右上角的「隱藏角色」，回來後再按一次即可解除隱藏。隱藏角色不會關閉麥克風。

## 其他功能

| 分頁 | 功能 |
|---|---|
| 衣櫃 | 換角色、換穿搭、加衣服、放置與開關道具和頭髮、防穿模、調整身形與物件形狀、換色、換材質、調整物理 |
| 表情 | 即時表情、自動眨眼、離席閉眼、果凍眼、說話嘴型，以及手動、快捷鍵或依自己的表情自動切換 |
| 動作 | 頭部與手臂的幅度與平滑、呼吸、站姿、坐姿、匯入 FBX 動作 |
| 校正 | 表情、視線與麥克風嘴型校正 |
| 設定 | 語言、額外的模型支援 |

### 調整物理

到「衣櫃 → 物理」，可以分別調整頭髮、獸耳、尾巴和裙子的擺動，每套穿搭各自保存。想用手撥動頭髮，可開啟「手部碰撞」。

- Prefab 和 VRM 會沿用模型作者的物理設定，擺動方式可能與其他軟體略有不同。
- 缺少物理設定的部位（包含 FBX）會依骨骼名稱自動補上，標示為「自動」或「部分自動」。效果不理想時，可關閉「自動補足物理」。
- 這裡的調整只用於直播畫面，不會隨穿搭匯出。

## 常見問題

| 情況 | 處理 |
|---|---|
| Prefab 是粉紅色，或拖入後顯示「材質無法顯示」 | 缺少 Shader，通常是 lilToon，見「2. 放入角色」 |
| 安裝 lilToon 後角色仍是粉紅色 | 確認 `Packages/jp.lilxyzw.liltoon` 裡直接就是 `package.json`，中間沒有多一層資料夾 |
| 安裝 UniVRM 後仍無法使用 VRM 檔 | 確認下載的是 VRM 0.x 的檔案，並改用已測試的版本 |
| 拖入模型沒有反應 | 先按「▶︎ 開始使用」 |
| 提示骨架不是 Humanoid | 依「2. 放入角色」設定 Rig 後重新拖入 |
| FBX 的顏色或材質不正確 | 有 Prefab 時改用 Prefab，或在「衣櫃 → 材質」更換材質 |
| 控制台顯示無法安裝追蹤或輸出程式 | 先按「■ 停止使用」並關閉輸出視窗，再按訊息旁的「重試」。之後如果程式遺失，可到「設定」按「檢查並修復程式」 |
| 無法開始追蹤，或攝影機沒有畫面 | 關閉其他使用攝影機的程式，例如 Discord、瀏覽器，以及 OBS 的「視訊擷取裝置」。仍失敗時，重新插拔攝影機，或停止追蹤後，在「直播」按攝影機旁的齒輪，勾選「使用裝置預設」 |
| OBS 沒有畫面 | 確認控制台顯示「輸出 開啟」，並重選視窗。顯示「視窗未開」時，按「顯示輸出視窗」 |
| OBS 出現其他專案的角色 | 請勿同時從多個專案輸出，並停止另一個專案的輸出 |
| 選檔案時角色停住 | 正常現象，關閉選檔視窗就會恢復 |

## 更新與移除

- **更新**：按「■ 停止使用」，關閉輸出視窗，匯入新的 unitypackage。角色和設定會保留，建議先備份 `UserSettings/StudioFace`。
- **移除**：關閉 Unity，刪除專案 `Packages` 裡的 `com.kiri487.konekeba`、`com.kiri487.konekeba.vrm`、`jp.keijiro.klak.spout`。
  - 追蹤與輸出程式約 110 MB，要一併刪除 `UserSettings` 裡的 `StudioFace/bin`、`StudioOutput` 和 `StudioPrograms.txt`。
  - 角色和設定在 `UserSettings/StudioFace`，想保留就不要刪除整個資料夾。
  - `Assets` 裡可能留下預覽場景，以及換圖時匯入的圖片 `Konekeba Images`，不需要時可自行刪除。

## 隱私

攝影機與麥克風的內容只在你的電腦上處理，不會上傳。

## 開發

想修改程式、執行測試或自行製作安裝包，請見 [CONTRIBUTING.md](CONTRIBUTING.md)（英文）。

## 授權

以 [MIT License](LICENSE) 授權。第三方元件依[各自的條款](Packages/Studio/ThirdPartyNotices.txt)，模型、衣服和動作請遵守原作者的規定。

輸出視窗包含 Unity 的執行檔，不適用 MIT，使用條件見上述條款的 C 節。

## 作者

由 [Kiri487](https://kiri487.github.io/) 開發，程式與翻譯皆有 AI 協作。

[請我吃罐頭 :3](https://ko-fi.com/kiri487_xxx)
