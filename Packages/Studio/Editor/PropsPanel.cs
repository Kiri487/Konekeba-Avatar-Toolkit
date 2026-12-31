using System;
using System.Collections.Generic;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Props as cards. A click shows or hides one, and its gear opens the settings below, above those of the outfit.
    public sealed partial class StudioWindow
    {
        readonly List<(string key, Button card, Button name, Button gear)> propCards = new List<(string, Button, Button, Button)>();
        readonly Dictionary<string, VisualElement> propPanes = new Dictionary<string, VisualElement>();

        void BuildProps(VisualElement page)
        {
            var title = Add(page, "title");
            Text(title, T("道具"), "heading");
            moreProps = MoreButton(Add(title, "title-actions"), "props-more", () => allProps = !allProps);
            propStrip = new CardStrip(Add(page, "card-row"), "props", FoldCards, false);
            AcceptModels(propStrip.Row, () => Shown, GarmentKind.Prop);
        }

        void RebuildProps(Character shown)
        {
            var outfit = shown == preview.WornCharacter ? preview.WornOutfit : shown.Current;
            foreach (var prop in outfit.garments)
            {
                if (!AvatarPreview.IsProp(prop)) continue;
                var key = prop.Key;
                var problem = AvatarPreview.PropProblem(prop);
                bool missing = problem == AvatarPreview.MissingFile, broken = problem != null;
                var slot = Add(propStrip.List, "slot");
                var card = Card(slot, "prop-" + key, prop.name + "\n" + (missing ? T("未找到 Prefab，可能已移動或刪除。") : broken ? Reason(problem) : T("點選可顯示或隱藏。")), new Image { image = LoadPicture(broken ? null : preview.PropPicture(prop)) }, false, () =>
                {
                    if (Accessory(key) is Garment now) preview.ShowGarment(key, now.off);
                    OnInspectorUpdate();
                });
                card.AddToClassList("person");
                if (broken) Text(card, missing ? T("未找到檔案") : T("無法使用"), "description").name = "prop-missing-" + key;
                var name = NameButton(slot, "prop-name-" + key, prop.name, value => preview.RenameGarment(key, value));
                name.AddToClassList("beside-gear");
                var gear = Gear(slot, "garment-adjust-" + key, T("調整位置、角度與大小"), () =>
                {
                    if (!propPanes.ContainsKey(key)) return;
                    showAccessory = openProp != key;
                    Adjust(showAccessory ? key : null, true);
                });
                Display(gear, !broken);
                if (!broken) CopyButton(slot, "prop-copy-" + key, T("複製一份，可單獨調整。"), () => preview.CopyGarment(key));
                RemoveButton(slot, "garment-remove-" + key, F("從所有穿搭移除「{0}」？\nPrefab 保留。", prop.name), null, () => preview.Undress(key), T("移除|穿搭"));
                propCards.Add((key, card, name, gear));
            }
            var add = EmptyCard(propStrip.End, T("＋\n新道具"), "prop-add", () => Shown, GarmentKind.Prop);
            add.AddToClassList("person");
            add.tooltip = T("換穿搭時會保留，例如麥克風、杯子。\n可從 Project 拖入 Prefab 或 FBX，也可點選後選擇檔案。");
            RefreshProps();
        }

        void RefreshProps()
        {
            foreach (var (key, card, name, gear) in propCards)
            {
                bool on = propPanes.ContainsKey(key) && Accessory(key)?.off == false;
                card.EnableInClassList("live", on);
                name.EnableInClassList("live", on);
                gear.EnableInClassList("live", key == openProp);
            }
        }

        void BuildPropPane(VisualElement parent, Garment prop, ModelPart[] objects)
        {
            var pane = Add(parent, "content");
            Text(pane, F("「{0}」的設定", prop.name), "pane-title");
            pane.name = "prop-settings-" + prop.Key;
            propPanes.Add(prop.Key, pane);
            BuildAccessory(pane, null, prop);
            // A single object is what the card itself switches, unless its file hides it.
            if (objects.Length > 1 || Array.Exists(objects, o => !o.ShownAtFirst)) AddParts(pane, objects);
        }
    }
}
