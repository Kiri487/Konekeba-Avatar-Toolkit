using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Where clothes and accessories sit on the model, by numbers or by the handles of the Scene View.
    public sealed partial class StudioWindow
    {
        // The usual places come first.
        static readonly (string at, string name)[] Places =
        {
            ("Head", "頭"), ("LeftHand", "左手"), ("RightHand", "右手"), ("Chest", "胸"), ("Hips", "腰"), (Garment.Beside, "固定在角色旁"),
            ("Neck", "脖子"), ("UpperChest", "上胸"), ("Spine", "腹部"), ("LeftShoulder", "左肩"), ("RightShoulder", "右肩"),
            ("LeftUpperArm", "左上臂"), ("RightUpperArm", "右上臂"), ("LeftLowerArm", "左前臂"), ("RightLowerArm", "右前臂"),
            ("LeftUpperLeg", "左大腿"), ("RightUpperLeg", "右大腿"), ("LeftLowerLeg", "左小腿"), ("RightLowerLeg", "右小腿"),
            ("LeftFoot", "左腳"), ("RightFoot", "右腳")
        };

        // One thing of the outfit and one prop can be open together. The handle in the Scene View is that of the last one.
        string openAccessory, openProp, handled;
        // Position, angle, size or grip. The same for all of them.
        int accessoryTab;
        readonly List<Action> syncAccessories = new List<Action>();
        readonly List<(string key, Button button, VisualElement panel)> accessories = new List<(string, Button, VisualElement)>();

        // Null until something without a matching skeleton was given a place.
        string dressingAt;
        // The outfit that this was asked for.
        Outfit dressingOn;
        bool dressingHair;
        DropdownField dressingPlace;
        // Told by where it was dropped.
        GarmentKind clothesKind;
        bool AddingProp => clothesKind == GarmentKind.Prop;

        // Asked together with the place. Only things for the head can be aligned.
        Toggle dressingAlign, dressingHide;
        bool forHead;
        // The key of what was just put on, until its place was looked at.
        string placed;
        bool openNewest, showAccessory;

        static bool Offered(VisualElement element) => element.style.display.value != DisplayStyle.None;

        void RefreshFitting()
        {
            bool head = !AddingProp && dressingAt == "Head" || (dressingAt == "" && forHead);
            Display(dressingAlign, head);
            Display(dressingHide, head && dressingHair);
        }

        void PutOn()
        {
            bool follows = dressingAt == "" && !forHead;
            placed = follows ? null : preview.Fitting;
            openNewest = !follows;
        }

        string PutOnHint() => preview.WornOutfit?.garments.Find(g => g.Key == placed) is Garment added ?
            F("已加入「{0}」。\n可在下方微調位置、角度與大小。", added.name) : null;

        static string PlaceName(string at)
        {
            if (string.IsNullOrEmpty(at)) return T("跟隨骨架");
            var known = Places.FirstOrDefault(p => p.at == at).name;
            return known == null ? at : T(known);
        }

        static DropdownField PlaceChoice(VisualElement parent, string id, Action<string> chosen)
        {
            var field = Choice(parent, T("放置部位"), id);
            field.formatSelectedValueCallback = value => string.IsNullOrEmpty(value) ? T("請選擇") : value;
            field.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                // The text shown inside also tells when it changes, in the name of the field. After a drop that
                // comes late, and would undo the place that was found.
                if (e.newValue != field.value) return;
                chosen(e.newValue == PlaceName("") ? "" : Places.FirstOrDefault(p => T(p.name) == e.newValue).at);
            });
            return field;
        }

        static List<string> PlaceNames(bool follows)
        {
            var names = Places.Select(p => T(p.name)).ToList();
            if (follows) names.Insert(0, PlaceName(""));
            return names;
        }

        static string PlaceValue(DropdownField field, string at) => at == null ? null :
            field.choices.Find(c => c == PlaceName(at));

        void BuildPlaces(VisualElement parent)
        {
            dressingPlace = PlaceChoice(parent, "dressing-place", at =>
            {
                dressingAt = at;
                RefreshDressing(Dressing && !preview.Loading);
            });
            dressingPlace.tooltip = T("「跟隨骨架」適合衣服。選擇其他部位時，會整件固定在該處，適合頭髮與道具，不適合需要彎曲的衣服。");
            dressingAlign = TickBox(parent, T("自動對齊頭部"), "dressing-align", null, T("加入時依模型原本的頭髮估算位置與大小，適合頭髮。\n之後可再手動調整或恢復初始值。"));
            dressingHide = TickBox(parent, T("隱藏原本的頭髮"), "dressing-hide", null, T("可在「模型原有的物件」重新顯示。"));
        }

        void AskPlace(string guid, GarmentKind kind)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            bool hair = kind != GarmentKind.Prop && asset && HairShape.LooksLikeHair(asset);
            dressingAlign.SetValueWithoutNotify(hair);
            dressingHide.SetValueWithoutNotify(false);
            clothesKind = kind;
            (dressingAt, dressingOn) = (null, null);
        }

        // A matching skeleton says where clothes belong. Nothing else is guessed. Another model may have another one,
        // but a place that was chosen by hand stays.
        void JudgePlace(Outfit on)
        {
            if (on == dressingOn) return;
            dressingOn = on;
            // The skeleton of a prop would have to fit the model of every outfit.
            bool follows = !AddingProp && preview.Follows(clothesGuid, on);
            forHead = follows && preview.HeadOnly(clothesGuid, on);
            dressingHair = preview.HasHair(on);
            if (string.IsNullOrEmpty(dressingAt)) dressingAt = follows ? "" : null;
            dressingPlace.choices = PlaceNames(follows);
            dressingPlace.SetValueWithoutNotify(PlaceValue(dressingPlace, dressingAt));
        }

        Garment Accessory(string key) => Dressing && !preview.Loading ? preview.WornOutfit?.garments.Find(g => g.Key == key) : null;

        // What was just added is ready to be adjusted, and in sight.
        void OpenNewest()
        {
            if (!openNewest || !(preview.WornOutfit.garments.Find(g => g.Key == placed) is Garment added)) return;
            openNewest = false;
            handled = placed;
            if (AvatarPreview.IsProp(added)) openProp = handled;
            else
            {
                openAccessory = handled;
                content.value = true;
                outfitFolded = false;
            }
            showAccessory = true;
        }

        void Adjust(string key, bool prop = false)
        {
            if (prop) openProp = key;
            else openAccessory = key;
            handled = key ?? openProp ?? openAccessory;
            // The hint has done its work.
            placed = null;
            if (key == null) FinishLook();
            RefreshAdjusting();
            SceneView.RepaintAll();
        }

        void RefreshAdjusting()
        {
            foreach (var pane in propPanes) Display(pane.Value, pane.Key == openProp);
            RefreshProps();
            foreach (var (key, button, panel) in accessories)
            {
                bool open = key == (propPanes.ContainsKey(key) ? openProp : openAccessory);
                Display(panel, open);
                button?.EnableInClassList("live", open);
                if (!open || !showAccessory) continue;
                var target = propPanes.TryGetValue(key, out var pane) ? pane : panel;
                // The page only knows how far it can scroll some time after the panel got its size.
                IVisualElementScheduledItem show = null;
                show = target.schedule.Execute(() =>
                {
                    if (!(target.layout.height > 0) || !(target.GetFirstAncestorOfType<ScrollView>() is ScrollView page)) return;
                    show.Pause();
                    showAccessory = false;
                    page.ScrollTo(target);
                }).StartingIn(100).Every(100);
            }
        }

        VisualElement BuildAccessory(VisualElement parent, Button adjust, Garment garment)
        {
            var key = garment.Key;
            var group = Add(parent, "details");
            group.AddToClassList("accessory");
            group.name = "accessory-" + key;
            accessories.Add((key, adjust, group));
            var place = PlaceChoice(group, "accessory-place-" + key, at =>
            {
                if (Accessory(key) == null) return;
                preview.AttachGarment(key, at);
                OnInspectorUpdate();
            });
            place.choices = PlaceNames(!AvatarPreview.IsProp(garment) && preview.Follows(garment.guid));
            place.tooltip = T("改變後，位置、角度與大小會恢復初始值。") + (garment.InHand ? T("\n移到手以外的部位時，握法也會恢復初始值。") : "");
            syncAccessories.Add(() => place.SetValueWithoutNotify(PlaceValue(place, Accessory(key)?.at ?? "")));

            var tabs = Add(group, "switcher");
            var names = new List<string> { T("位置（公分）"), T("角度"), T("大小（%）") };
            if (garment.InHand) names.Add(T("手指"));
            var pages = new VisualElement[names.Count];
            var buttons = new Button[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                int index = i;
                pages[i] = Add(group, "settings");
                buttons[i] = ActionButton(tabs, names[i], "accessory-tab-" + i + "-" + key, () =>
                {
                    accessoryTab = index;
                    RefreshAccessories();
                });
            }
            syncAccessories.Add(() =>
            {
                int tab = accessoryTab < pages.Length ? accessoryTab : 0;
                for (int i = 0; i < pages.Length; i++)
                {
                    Display(pages[i], i == tab);
                    buttons[i].EnableInClassList("live", i == tab);
                }
            });
            BuildPlacement(pages, garment);
            if (garment.InHand) BuildGrip(pages[3], key, preview.HasFingers(garment.at == "LeftHand"));
            BuildAccessoryActions(group, garment);
            return group;
        }

        // Position, angle and size, each on a page of its own.
        void BuildPlacement(VisualElement[] pages, Garment garment)
        {
            var key = garment.Key;
            // In the hand, the axes are those of the hand, whichever way the arm points.
            var axes = garment.InHand ? new[] { T("手指方向"), T("手背方向"), T("拇指方向") } : new[] { T("左右"), T("上下"), T("前後") };
            var turns = garment.InHand ? new[] { T("繞手指"), T("繞手背"), T("繞拇指") } : new[] { T("前後傾"), T("左右轉"), T("側傾") };
            float reach = preview.ModelHeight * (garment.IsBeside ? 200 : 50);
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                Number(pages[0], axes[i], "move-" + "xyz"[i], reach, g => g.position[axis] * 100, (g, v) => g.position[axis] = v / 100);
            }
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                Number(pages[1], turns[i], "turn-" + "xyz"[i], 180, g => Mathf.DeltaAngle(0, g.angles[axis]), (g, v) => g.angles[axis] = v);
            }
            Number(pages[2], T("大小（%）"), "size", 0, g => g.Size * 100, (g, v) => g.scale = v / 100);

            void Number(VisualElement page, string label, string id, float range, Func<Garment, float> get, Action<Garment, float> set)
            {
                var slider = PlainSlider(page, label, "accessory-" + id + "-" + key, range > 0 ? -range : Garment.Smallest * 100, range > 0 ? range : 300, value =>
                {
                    var next = Accessory(key)?.Copy();
                    if (next == null) return;
                    set(next, value);
                    preview.PlaceGarment(key, next.position, next.angles, next.Size);
                    SceneView.RepaintAll();
                });
                syncAccessories.Add(() =>
                {
                    var now = Accessory(key);
                    if (now == null) return;
                    float value = get(now);
                    // A handle can take it further than the slider goes at first.
                    if (value > slider.highValue) slider.highValue = value;
                    if (value < slider.lowValue) slider.lowValue = value;
                    // More digits do not fit, and say nothing.
                    slider.SetValueWithoutNotify(Mathf.Round(value * 10) / 10);
                });
            }
        }

        void BuildAccessoryActions(VisualElement group, Garment garment)
        {
            var key = garment.Key;
            var actions = Add(group, "material-actions");
            if (AvatarPreview.IsProp(garment))
            {
                // Its card does the rest.
                ActionButton(actions, T("恢復初始值"), "accessory-reset-" + key, Reset);
                syncAccessories.Add(() => Display(actions, Accessory(key)?.Moved == true));
                return;
            }
            var align = ActionButton(actions, T("自動對齊"), "accessory-align-" + key, () =>
            {
                if (Accessory(key) == null) return;
                preview.AlignGarment(key);
                Moved();
            });
            align.tooltip = T("依模型原本的頭髮估算位置與大小。結果可再手動調整。");
            var reset = ActionButton(actions, T("恢復初始值"), "accessory-reset-" + key, Reset);
            var share = TickBox(group, T("套用到所有穿搭"), "accessory-share-" + key, on =>
            {
                if (Accessory(key) != null) preview.ShareGarment(key, on);
                Moved();
            }, T("此角色的所有穿搭都會加入，位置同步變更。\n取消後，其他穿搭會保留目前狀態。"));
            syncAccessories.Add(() =>
            {
                var now = Accessory(key);
                if (now == null) return;
                Display(align, preview.CanAlign(key));
                Display(reset, now.Moved);
                share.SetValueWithoutNotify(now.shared);
                Display(share, now.shared || preview.CanShare(key));
            });

            void Reset()
            {
                if (Accessory(key) == null) return;
                preview.PlaceGarment(key, Vector3.zero, Vector3.zero, 1);
                Moved();
            }
        }

        static readonly string[] Grips = { "不握", "握住", "捏住" };

        // The fingers close around what is in the hand. The arm stays with the camera.
        void BuildGrip(VisualElement page, string key, bool fingers)
        {
            if (!fingers)
            {
                Text(page, T("此模型沒有手指骨架，無法握住。"), "description");
                return;
            }
            void Change(Action<Garment> set)
            {
                var next = Accessory(key)?.Copy();
                if (next == null) return;
                set(next);
                preview.GripGarment(key, next.grip, next.tight, next.thumb, next.index, next.others);
                RefreshAccessories();
            }
            var kind = Choice(page, T("握法"), "grip-kind-" + key);
            kind.choices = Grips.Select(T).ToList();
            kind.tooltip = T("握住適合杯子、麥克風，捏住適合筆、卡片。\n握住時手指不受追蹤影響，手臂仍會追蹤。");
            kind.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (kind.index >= 0) Change(g => g.grip = (GripKind)kind.index);
            });
            var sliders = Add(page, "settings");
            void Finger(string label, string id, float least, float most, Func<Garment, float> get, Action<Garment, float> set, string tooltip)
            {
                var slider = new UnitSlider(label, "grip-" + id + "-" + key, least, most, v => Change(g => set(g, v))) { tooltip = tooltip };
                sliders.Add(slider);
                syncAccessories.Add(() =>
                {
                    if (Accessory(key) is Garment now) slider.Show(get(now));
                });
            }
            Finger(T("鬆緊（%）"), "tight", 0, 1, g => g.tight, (g, v) => g.tight = v, T("數值越高，握得越緊。"));
            float apart = Garment.MostApart;
            string more = T("個別調整彎曲程度。");
            Finger(F("{0}（%）", T("拇指")), "thumb", -apart, apart, g => g.thumb, (g, v) => g.thumb = v, more);
            Finger(F("{0}（%）", T("食指")), "index", -apart, apart, g => g.index, (g, v) => g.index = v, more);
            Finger(F("{0}（%）", T("其他三指")), "others", -apart, apart, g => g.others, (g, v) => g.others = v, more);
            syncAccessories.Add(() =>
            {
                if (!(Accessory(key) is Garment now)) return;
                kind.SetValueWithoutNotify(T(Grips[(int)now.grip]));
                Display(sliders, now.grip != GripKind.None);
            });
        }

        void Moved()
        {
            RefreshAccessories();
            SceneView.RepaintAll();
        }

        void RefreshAccessories()
        {
            foreach (var sync in syncAccessories) sync();
        }

        // The tool of the editor decides what the handle does, as for any other object.
        void DrawHandle(SceneView view)
        {
            if (handled == null || selected != WardrobePage || !EditorApplication.isPlaying) return;
            var garment = Accessory(handled);
            if (garment == null || !preview.GarmentHandle(handled, out var frame, out var anchor)) return;
            using (new Handles.DrawingScope(frame))
            {
                var at = anchor + garment.position;
                var turn = Quaternion.Euler(garment.angles);
                var (position, angles, size) = (garment.position, garment.angles, garment.Size);
                EditorGUI.BeginChangeCheck();
                if (Tools.current == Tool.Rotate) angles = Handles.RotationHandle(turn, at).eulerAngles;
                else if (Tools.current == Tool.Scale) size = Handles.ScaleSlider(size, at, Vector3.up, Quaternion.identity, HandleUtility.GetHandleSize(at), 0);
                else position = Handles.PositionHandle(at, Quaternion.identity) - anchor;
                if (!EditorGUI.EndChangeCheck()) return;
                preview.PlaceGarment(handled, position, angles, Mathf.Max(Garment.Smallest, size));
            }
            RefreshAccessories();
        }
    }
}
