using System;
using UnityEngine.UIElements;
using static Studio.Words;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        bool jellyOpen;

        void BuildEyeRebound(VisualElement page, EyeReboundSettings defaults)
        {
            var fold = Group(page, T("果凍眼"), jellyOpen);
            fold.name = "jelly-eyes";
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target != fold) return;
                jellyOpen = e.newValue;
                RefreshSettings();
            });
            Await(fold);
            var group = SettingsBody(fold);
            group.AddToClassList("model-only");
            var hint = Text(group, "", "mapping-state");
            syncSettings.Add(s =>
            {
                var map = s.Rig.Map;
                hint.text = map.HasIrisRebound ? "" :
                    map.HasLidRebound ? T("此模型僅支援眼皮回彈。") : T("此模型不支援果凍眼。");
            });
            EyeReboundSettings Eye(FaceSession s) => s.Motion.Profile.rebound;
            Switch(group, T("啟用果凍眼"), "rebound-enabled", s => Eye(s).enabled,
                (s,v) => { Eye(s).enabled = v; s.Rig.Map.ResetRebound(); }, defaults.enabled);
            Number(group, T("回彈時間"), "rebound-duration", .8f, defaults.duration,
                s => Eye(s).duration, (s,v) => Eye(s).duration = v, .18f, true);
            Number(group, T("眼皮上抬 (%)"), "rebound-lid", 100, defaults.lid,
                s => Eye(s).lid, (s,v) => Eye(s).lid = v);
            Number(group, T("虹膜放大 (%)"), "rebound-expansion", 100, defaults.expansion,
                s => Eye(s).expansion, (s,v) => Eye(s).expansion = v);
            Number(group, T("回彈時縮小"), "rebound-compression", 20, defaults.compression,
                s => Eye(s).compression, (s,v) => Eye(s).compression = v);
            Number(group, T("第二彈力道 (%)"), "rebound-second", 200, defaults.second,
                s => Eye(s).second, (s,v) => Eye(s).second = v);
            ResetGroup(fold, group, fold.text, ModelSection.EyeRebound, fold);
        }

        static readonly string[] ChannelNames =
        {
            "BrowDown", "{0}眉下壓", "BrowInnerUp", "眉頭上抬", "BrowOuterUp", "{0}眉尾上抬", "CheekSquint", "{0}臉頰上提",
            "EyeBlink", "{0}眼閉合", "EyeLookDown", "{0}眼往下看", "EyeLookIn", "{0}眼往內看", "EyeLookOut", "{0}眼往外看",
            "EyeLookUp", "{0}眼往上看", "EyeSquint", "{0}眼瞇起", "EyeWide", "{0}眼睜大", "JawForward", "下巴往前",
            "Jaw", "下巴往{0}", "JawOpen", "張嘴", "MouthClose", "閉嘴", "MouthDimple", "{0}嘴角內縮", "MouthFrown", "{0}嘴角下垂",
            "MouthFunnel", "嘴巴圓張", "Mouth", "嘴巴往{0}", "MouthLowerDown", "{0}下唇下拉", "MouthPress", "{0}嘴唇壓緊",
            "MouthPucker", "嘟嘴", "MouthRollLower", "下唇內捲", "MouthRollUpper", "上唇內捲", "MouthShrugLower", "下唇上推",
            "MouthShrugUpper", "上唇上推", "MouthSmile", "{0}嘴角微笑", "MouthStretch", "{0}嘴角橫拉", "MouthUpperUp", "{0}上唇上提",
            "NoseSneer", "{0}鼻翼上提", "MouthTilt", "嘴巴歪向{0}"
        };

        public static string ChannelName(C channel)
        {
            string id = channel.ToString();
            string side = id.EndsWith("Left") ? "左" : id.EndsWith("Right") ? "右" : "";
            string key = side == "左" ? id.Substring(0, id.Length - 4) : side == "右" ? id.Substring(0, id.Length - 5) : id;
            int index = Array.IndexOf(ChannelNames, key);
            return index < 0 ? id : F(ChannelNames[index + 1], T(side));
        }
    }
}
