using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // One switch for each object on the model that is worn.
    public sealed partial class StudioWindow
    {
        static readonly string[] GroupTitles = { "衣服", "配件", "其他", "頭髮、耳朵、尾巴", "身體" };
        // Hair and body start closed, so they are not switched off by accident.
        readonly bool[] openGroups = { true, true, true, false, false };
        VisualElement parts;
        Label missingParts;
        // What can be seen, and how it looks. Only one of them is open.
        readonly VisualElement[] partPages = new VisualElement[2];
        readonly Button[] partTabs = new Button[2];
        int partPage;
        ModelParts shownParts;
        readonly List<(ModelPart part, Toggle toggle)> switches = new List<(ModelPart, Toggle)>();
        readonly List<(string guid, Toggle toggle)> wholes = new List<(string, Toggle)>();
        readonly HashSet<string> closedGarments = new HashSet<string>();

        void BuildParts(VisualElement page)
        {
            shownParts = null;
            parts = Add(page, "settings");
            parts.name = "parts";
        }

        void RefreshParts(bool ready)
        {
            var current = ready ? preview.Parts : null;
            if (current != shownParts || (current == null && parts.childCount > 0))
            {
                shownParts = current;
                RebuildParts();
            }
            if (current == null) return;
            var off = new HashSet<string>(preview.WornOutfit.garments.Where(g => g.off).Select(g => g.guid));
            foreach (var (guid, toggle) in wholes) toggle.SetValueWithoutNotify(!off.Contains(guid));
            foreach (var (part, toggle) in switches)
            {
                toggle.SetValueWithoutNotify(part.Shown);
                toggle.SetEnabled((part.Usable || part.Shown) && (part.Garment == null || !off.Contains(part.Garment.guid)));
            }
            RefreshDetails();
            RefreshShapes();
            foreach (var refresh in syncPhysics) refresh(preview.WornOutfit.physics);
            missingParts.style.display = current.Missing.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            missingParts.text = T("模型中找不到：") + string.Join(T("、"), current.Missing.Select(k => k.Substring(k.LastIndexOf('/') + 1))) +
                T("。可能已改名或移除。");
        }

        void RebuildParts()
        {
            parts.Clear();
            switches.Clear();
            wholes.Clear();
            syncPhysics.Clear();
            shapeControls.Clear();
            shapeResets.Clear();
            faceControls.Clear();
            if (Dressing) preview.Marked = null;
            if (shownParts == null) return;
            CloseMenu();
            var choice = Add(parts, "switcher");
            for (int i = 0; i < partPages.Length; i++)
            {
                int index = i;
                partTabs[i] = ActionButton(choice, i == 0 ? T("顯示") : T("調整"), "wardrobe-page-" + i, () => ShowPartPage(index));
                partTabs[i].tooltip = i == 0 ? T("選擇顯示物件。") : T("防穿模、身形、臉型、部件、材質與物理。");
            }
            missingParts = Text(parts, "", "hint");
            missingParts.name = "parts-missing";
            for (int i = 0; i < partPages.Length; i++)
            {
                partPages[i] = Add(parts, "settings");
                partPages[i].name = "wardrobe-body-" + i;
            }
            ShowPartPage(partPage);
            // Clothes that were put on keep their objects together, as both may have a "Bag".
            foreach (var group in shownParts.Items.Where(p => p.Garment != null).GroupBy(p => p.Garment.guid))
            {
                var guid = group.Key;
                var fold = Group(partPages[0], group.First().Garment.name, !closedGarments.Contains(guid));
                fold.name = "garment-" + guid;
                fold.RegisterValueChangedCallback(e =>
                {
                    if (e.target != fold) return;
                    if (e.newValue) closedGarments.Remove(guid);
                    else closedGarments.Add(guid);
                });
                var whole = new Toggle { name = "garment-worn-" + guid, tooltip = T("整組顯示或隱藏，會保留個別勾選。") };
                whole.AddToClassList("whole");
                whole.RegisterValueChangedCallback(e =>
                {
                    e.StopPropagation();
                    if (Dressing) preview.ShowGarment(guid, e.newValue);
                    RefreshParts(Dressing && !preview.Loading);
                });
                // Sits between the arrow and the name. It handles its own clicks, so the group does not fold.
                var title = fold.Q<Label>(className: Foldout.textUssClassName);
                title.parent.Insert(title.parent.IndexOf(title), whole);
                title.parent.AddToClassList("garment-title");
                RemoveButton(title.parent, "garment-remove-" + guid, F("從穿搭移除「{0}」？\nPrefab 保留。", group.First().Garment.name),
                    null, () => preview.Undress(guid));
                wholes.Add((guid, whole));
                AddParts(fold, group);
            }
            foreach (var group in shownParts.Items.Where(p => p.Garment == null).GroupBy(p => PartGroups.Of(p.Name, out _)).OrderBy(g => g.Key))
            {
                int index = (int)group.Key;
                var fold = Group(partPages[0], T(GroupTitles[index]), openGroups[index]);
                fold.name = "parts-" + index;
                fold.RegisterValueChangedCallback(e => { if (e.target == fold) openGroups[index] = e.newValue; });
                AddParts(fold, group);
            }
            BuildShapes();
            BuildPhysics();
        }

        readonly List<System.Action<OutfitPhysics>> syncPhysics = new List<System.Action<OutfitPhysics>>();
        bool physicsOpen;

        void BuildPhysics()
        {
            var motion = preview.Hair;
            if (motion == null) return;
            var fold = Group(partPages[1], T("物理"), physicsOpen);
            fold.name = "outfit-physics";
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) physicsOpen = e.newValue; });
            Text(fold, T("只套用至這套穿搭，不會匯出。"), "description");
            Toggle Option(string label, string id, System.Action<bool> set)
            {
                var toggle = new Toggle { name = id, text = label };
                toggle.RegisterValueChangedCallback(e =>
                {
                    if (Dressing && !preview.Loading) set(e.newValue);
                });
                fold.Add(toggle);
                return toggle;
            }
            var swing = Option(T("頭髮與配件晃動"), "hair-enabled", v => preview.HairEnabled = v);
            if (motion.HasAutomatic)
            {
                var automatic = Option(T("自動補足物理"), "physics-auto", preview.SetAutomaticPhysics);
                automatic.tooltip = T("只控制自動補上的骨鏈，保留模型原有設定。");
                syncPhysics.Add(p =>
                {
                    automatic.SetValueWithoutNotify(!p.automaticOff);
                    automatic.SetEnabled(!p.off);
                });
            }
            var contact = Option(T("碰撞"), "physics-collisions", preview.SetCollisions);
            var hands = Option(T("手部碰撞"), "hair-hands", v => preview.HairHands = v);
            syncPhysics.Add(p =>
            {
                swing.SetValueWithoutNotify(!p.off);
                contact.SetValueWithoutNotify(!p.collisionsOff);
                contact.SetEnabled(!p.off);
                hands.SetValueWithoutNotify(p.hands);
                hands.SetEnabled(!p.off && !p.collisionsOff && motion.CanTouch);
            });
            var names = new[] { T("頭髮"), T("獸耳"), T("尾巴"), T("裙子"), T("其他") };
            foreach (MotionPart part in System.Enum.GetValues(typeof(MotionPart)))
            {
                if (!motion.Has(part)) continue;
                var title = names[(int)part];
                if (motion.HasSource(part, true))
                    title += " · " + (motion.HasSource(part, false) ? T("部分自動") : T("自動"));
                var group = Group(fold, title, false);
                group.name = "physics-" + part;
                syncPhysics.Add(p => group.SetEnabled(!p.off && motion.HasActive(part)));
                void SliderFor(VisualElement parent, string name, string id, float min,
                    System.Func<Sway, float> get, System.Func<Sway, float, Sway> set, float max = 2)
                {
                    var slider = new Slider(name, min, max) { name = "physics-" + part + "-" + id, showInputField = true };
                    slider.AddToClassList("shape");
                    slider.RegisterValueChangedCallback(e =>
                    {
                        e.StopPropagation();
                        if (Dressing && !preview.Loading)
                            preview.TunePhysics(part, set(preview.WornOutfit.physics.parts[(int)part], e.newValue));
                    });
                    parent.Add(slider);
                    syncPhysics.Add(p => slider.SetValueWithoutNotify(get(p.parts[(int)part])));
                }
                SliderFor(group, T("擺動幅度"), "amount", 0, p => p.amount, (p,v) => { p.amount = v; return p; });
                SliderFor(group, T("回彈速度"), "speed", .25f, p => p.speed, (p,v) => { p.speed = v; return p; });
                var more = Group(group, T("進階設定"), false);
                SliderFor(more, T("阻尼"), "damping", .25f, p => p.damping, (p,v) => { p.damping = v; return p; });
                SliderFor(more, T("額外重力"), "gravity", -1, p => p.gravity, (p,v) => { p.gravity = v; return p; }, 1);
                SliderFor(more, T("角度限制"), "angle", 0, p => p.angle, (p,v) => { p.angle = v; return p; });
                var restore = ActionButton(group, T("恢復初始"), "physics-" + part + "-reset", () =>
                {
                    if (Dressing && !preview.Loading) preview.TunePhysics(part, Sway.Default);
                    OnInspectorUpdate();
                });
                restore.AddToClassList("tune");
                TitleActions(group).Add(restore);
                syncPhysics.Add(p => Display(restore, group.value && !p.parts[(int)part].Equals(Sway.Default)));
            }
            var restoreAll = ActionButton(fold, T("全部恢復初始"), "physics-reset", () =>
            {
                if (Dressing && !preview.Loading) preview.ResetPhysics();
                OnInspectorUpdate();
            });
            restoreAll.AddToClassList("tune");
            TitleActions(fold).Add(restoreAll);
            syncPhysics.Add(p => Display(restoreAll, fold.value && (p.off || p.hands || p.collisionsOff || p.automaticOff ||
                p.parts.Any(x => !x.Equals(Sway.Default)))));
        }

        void ShowPartPage(int index)
        {
            partPage = index;
            CloseMaterial();
            if (Dressing) preview.Marked = null;
            for (int i = 0; i < partPages.Length; i++)
            {
                partTabs[i].EnableInClassList("live", i == index);
                partPages[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        // Objects in two columns.
        void AddParts(VisualElement fold, IEnumerable<ModelPart> group)
        {
            var list = Add(fold, "parts");
            foreach (var part in group) AddPart(list, part);
        }

        // The same words wherever an object is named.
        static string PartLabel(ModelPart part)
        {
            PartGroups.Of(part.Name, out var label);
            // Clothes are not sorted by kind, so the first word still says something.
            if (part.Garment != null) label = part.Name;
            return part.Count > 1 ? label + " ×" + part.Count : label;
        }

        void AddPart(VisualElement list, ModelPart part)
        {
            var row = Add(list, "part-row");
            var toggle = new Toggle { name = "part-" + part.Key, text = PartLabel(part) };
            var place = part.Garment == null ? part.Key : part.Garment.name + part.Key.Substring(part.Key.IndexOf('/'));
            toggle.tooltip = part.Usable ? place : place + T("\n有材質無法顯示，請檢查 Shader。");
            toggle.SetEnabled(part.Usable || part.Shown);
            toggle.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) preview.ShowPart(part, e.newValue);
                RefreshParts(Dressing && !preview.Loading);
            });
            row.Add(toggle);
            switches.Add((part, toggle));
            MarkOnHover(row, () => part);
        }

        // Marks something on the model, for names that say little. Rows of a list change what they stand for.
        void MarkOnHover(VisualElement element, System.Func<object> subject)
        {
            element.RegisterCallback<PointerEnterEvent>(e => { if (Dressing) preview.Marked = subject(); });
            element.RegisterCallback<PointerLeaveEvent>(e => Leave());
            // Rows are rebuilt while the pointer is on them.
            element.RegisterCallback<DetachFromPanelEvent>(e => Leave());

            void Leave()
            {
                if (Dressing && preview.Marked == subject()) preview.Marked = null;
            }
        }
    }
}
