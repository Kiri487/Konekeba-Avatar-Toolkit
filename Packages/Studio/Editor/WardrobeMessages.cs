using System;
using static Studio.Words;

namespace Studio.Validation
{
    // What the wardrobe says above the cards, also when a model could not be loaded.
    public sealed partial class StudioWindow
    {
        static string CardHint => T("點選可換上，拖曳可排序。");

        string WardrobeMessage(bool playing)
        {
            if (!playing) return PressPlay + T("，載入衣櫃。\n之後可拖入角色的 Prefab、FBX 或 VRM 0.x。");
            if (!Dressing) return NoScene;
            if (preview.Loading) return T("正在載入模型…");
            // Unity restores an unset string as empty after reloading scripts.
            string message = string.IsNullOrEmpty(dropNotice) ? null : dropNotice;
            if (message == null && preview.FailedReason != null)
                message = (preview.FailedOutfit.Length > 0 ? T("「") + preview.FailedOutfit + T("」") : T("模型")) + T("無法載入：") +
                    Reason(preview.FailedReason) + (preview.TrackingFace != null ? T("\n已保留原穿搭。") : T("\n請選擇其他穿搭，或重新拖入模型。"));
            if (message == null && preview.NeedsModel) message = T("請將模型拖入「＋ 新角色」，或點選後選擇檔案。");
            if (message == null && plainModel) message = T("已加入 FBX。有 Prefab 時建議改用 Prefab，材質與物理會較完整。");
            message ??= PutOnHint() ?? CardHint;
            if (preview.LooseFit) message += T("\n骨架位置差異較大，可能不適用此素體。");
            if (preview.WardrobeNotSaved) message += T("\n衣櫃無法保存，重新開啟後變更會遺失。");
            return message;
        }

        // Some reasons name the object: "reason: name".
        public static string Reason(string reason)
        {
            int at = reason.IndexOf(": ", StringComparison.Ordinal);
            string name = at < 0 ? "" : reason.Substring(at + 2);
            switch (at < 0 ? reason : reason.Substring(0, at))
            {
                case "No model chosen": return T("尚未選擇模型。");
                case "Several Animators": return F("模型有多個 Animator（{0}），請僅保留角色本身的 Animator。", name);
                case "Missing model file": return T("未找到模型檔，可能已移動或刪除。");
                case "Invalid Humanoid":
                case "Unsupported Humanoid or active controller": return T("非人形模型，無法使用。");
                case "Missing or unsupported shader": return F("「{0}」的材質無法顯示。使用 lilToon 的模型，請到「設定」的「額外的模型支援」安裝，其他模型請檢查 Shader。", name);
                case "No renderers":
                case "Empty mesh":
                case "Empty preview frame": return T("模型沒有可顯示的物件。");
                case "Missing skin mesh": return F("「{0}」的網格遺失，請重新匯入或從 Prefab 移除。", name);
                case "VRM 1.0": return T("不支援 VRM 1.0，請使用 VRM 0.x 檔。");
                case "Embedded resources only": return T("VRM 缺少貼圖或資料。");
                case "Missing clothes file": return T("未找到衣服的 Prefab，可能已移動或刪除。");
                case "No matching bones": return T("骨架不符。請重新加入，並選擇放置部位。");
                case "No adapter": return T("使用 VRM 需先安裝 UniVRM。請到「設定」的「額外的模型支援」前往官方頁面。");
                default: return T("模型不支援（") + reason + T("）。");
            }
        }
    }
}
