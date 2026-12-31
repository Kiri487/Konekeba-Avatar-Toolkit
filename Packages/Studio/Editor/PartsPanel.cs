using System.Collections.Generic;
using System.Linq;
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
        // What can be seen, and below it what changes the whole look.
        VisualElement partItems, partSettings;
        Foldout content;
        // The objects of the model itself. Open without added clothes, until the user decides.
        bool ownOpen, ownChosen;
        [SerializeField] bool outfitFolded;
        ModelParts shownParts;
        readonly List<(ModelPart part, Toggle toggle)> switches = new List<(ModelPart, Toggle)>();
        readonly List<(string guid, Toggle toggle)> wholes = new List<(string, Toggle)>();
        readonly HashSet<string> closedGarments = new HashSet<string>();

        void BuildParts(VisualElement page)
        {
            shownParts = null;
            parts = Add(page, "settings");
            parts.name = "parts";
            parts.RegisterCallback<ChangeEvent<bool>>(e => { if (e.target is Foldout && !e.newValue) FinishLook(); });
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
            // The outfit may have been renamed since.
            content.text = preview.WornOutfit.name;
            var off = new HashSet<string>(preview.WornOutfit.garments.Where(g => g.off).Select(g => g.Key));
            foreach (var (guid, toggle) in wholes) toggle.SetValueWithoutNotify(!off.Contains(guid));
            foreach (var (part, toggle) in switches)
            {
                toggle.SetValueWithoutNotify(part.Shown);
                toggle.SetEnabled((part.Usable || part.Shown) && (part.Garment == null || !off.Contains(part.Garment.Key)));
            }
            RefreshDetails();
            RefreshAccessories();
            RefreshShapes();
            foreach (var refresh in syncPhysics) refresh(preview.WornOutfit.physics);
            Display(missingParts, current.Missing.Count > 0);
            missingParts.text = T("模型中未找到：") + string.Join(T("、"), current.Missing.Select(k => k.Substring(k.LastIndexOf('/') + 1))) +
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
            syncAccessories.Clear();
            accessories.Clear();
            faceControls.Clear();
            propPanes.Clear();
            if (Dressing) preview.Marked = null;
            if (shownParts == null) return;
            CloseMenu();
            missingParts = Text(parts, "", "hint");
            missingParts.name = "parts-missing";
            // Props stand above the outfit, so both can be adjusted together.
            var propContent = Add(parts, "settings");
            content = Group(parts, preview.WornOutfit.name, !outfitFolded);
            content.AddToClassList("content");
            content.name = "outfit-content";
            content.RegisterValueChangedCallback(e => { if (e.target == content) outfitFolded = !e.newValue; });
            partItems = Add(content, "settings");
            AcceptModels(partItems, () => Shown);
            partItems.name = "wardrobe-items";
            Text(content, T("整體調整"), "heading");
            partSettings = Add(content, "settings");
            partSettings.name = "wardrobe-settings";
            CloseMaterial();
            OpenNewest();
            // Clothes that were put on keep their objects together, as both may have a "Bag".
            foreach (var group in shownParts.Items.Where(p => p.Garment != null).GroupBy(p => p.Garment.Key))
                if (AvatarPreview.IsProp(group.First().Garment)) BuildPropPane(propContent, group.First().Garment, group.ToArray());
                else AddGarment(partItems, group);
            var own = Group(partItems, T("模型原有的物件"), ownChosen ? ownOpen : wholes.Count == 0);
            own.name = "own-parts";
            own.RegisterValueChangedCallback(e => { if (e.target == own) (ownOpen, ownChosen) = (e.newValue, true); });
            foreach (var group in shownParts.Items.Where(p => p.Garment == null).GroupBy(p => PartGroups.Of(p.Name, out _)).OrderBy(g => g.Key))
            {
                int index = (int)group.Key;
                var fold = Group(own, T(GroupTitles[index]), openGroups[index]);
                fold.name = "parts-" + index;
                fold.RegisterValueChangedCallback(e => { if (e.target == fold) openGroups[index] = e.newValue; });
                AddParts(fold, group);
            }
            RefreshAdjusting();
            BuildShapes();
            BuildPhysics();

            void AddGarment(VisualElement parent, IGrouping<string, ModelPart> group)
            {
                var guid = group.Key;
                var garment = group.First().Garment;
                var fold = Group(parent, garment.name, !closedGarments.Contains(guid));
                fold.name = "garment-" + guid;
                fold.RegisterValueChangedCallback(e =>
                {
                    if (e.target != fold) return;
                    if (e.newValue) closedGarments.Remove(guid);
                    else closedGarments.Add(guid);
                });
                var title = fold.Q<Label>(className: Foldout.textUssClassName);
                var whole = TickBox(title.parent, "", "garment-worn-" + guid, on =>
                {
                    if (Dressing) preview.ShowGarment(guid, on);
                    RefreshParts(Dressing && !preview.Loading);
                }, T("整組顯示或隱藏，會保留個別勾選。"));
                whole.AddToClassList("whole");
                // Sits between the arrow and the name. It handles its own clicks, so the group does not fold.
                title.parent.Insert(title.parent.IndexOf(title), whole);
                title.parent.AddToClassList("garment-title");
                // The whole line folds, except its end. That lies on top and not inside, as the line would take the clicks.
                fold.AddToClassList("garment");
                var end = TitleActions(fold);
                var adjust = Gear(end, "garment-adjust-" + guid, T("調整位置、角度與大小"), () => Adjust(openAccessory == guid ? null : guid));
                RemoveButton(end, "garment-remove-" + guid, F("從穿搭移除「{0}」？\nPrefab 保留。", garment.name),
                    null, () => preview.Undress(guid), T("移除|穿搭"));
                wholes.Add((guid, whole));
                AddParts(fold, group);
                // Right below the name, also while the objects are folded.
                fold.hierarchy.Insert(1, BuildAccessory(parent, adjust, garment));
            }
        }

        // For several adjustments of the worn outfit at once, which nothing else brings back.
        void AskRestore(string name, System.Action restore)
        {
            var outfit = Dressing ? preview.WornOutfit : null;
            if (outfit == null) return;
            Ask(F("將「{0}」恢復初始值？\n這套穿搭的相關調整會被取代。", name), T("恢復初始值"), () =>
            {
                if (Dressing && preview.WornOutfit == outfit) restore();
                OnInspectorUpdate();
            });
        }

        readonly List<System.Action<OutfitPhysics>> syncPhysics = new List<System.Action<OutfitPhysics>>();
        bool physicsOpen;

        void BuildPhysics()
        {
            var motion = preview.Hair;
            if (motion == null) return;
            var fold = Group(partSettings, T("物理"), physicsOpen);
            fold.name = "outfit-physics";
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) physicsOpen = e.newValue; });
            Text(fold, T("僅套用至這套穿搭，不會匯出。"), "description");
            Toggle Option(string label, string id, System.Action<bool> set)
            {
                return TickBox(fold, label, id, on => { if (Dressing && !preview.Loading) set(on); });
            }
            var swing = Option(T("啟用物理"), "hair-enabled", v => preview.HairEnabled = v);
            if (motion.HasAutomatic)
            {
                var automatic = Option(T("自動補足物理"), "physics-auto", preview.SetAutomaticPhysics);
                automatic.tooltip = T("僅控制自動補上的骨鏈，保留模型原有設定。");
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
                    var slider = PlainSlider(parent, name, "physics-" + part + "-" + id, min, max, value =>
                    {
                        if (Dressing && !preview.Loading)
                            preview.TunePhysics(part, set(preview.WornOutfit.physics.parts[(int)part], value));
                    });
                    syncPhysics.Add(p => slider.SetValueWithoutNotify(get(p.parts[(int)part])));
                }
                SliderFor(group, T("擺動幅度"), "amount", 0, p => p.amount, (p,v) => { p.amount = v; return p; });
                SliderFor(group, T("回彈速度"), "speed", .25f, p => p.speed, (p,v) => { p.speed = v; return p; });
                var more = Group(group, T("進階設定"), false);
                SliderFor(more, T("阻尼"), "damping", .25f, p => p.damping, (p,v) => { p.damping = v; return p; });
                SliderFor(more, T("額外重力"), "gravity", -1, p => p.gravity, (p,v) => { p.gravity = v; return p; }, 1);
                SliderFor(more, T("角度限制"), "angle", 0, p => p.angle, (p,v) => { p.angle = v; return p; });
                var restore = TitleButton(group, T("恢復初始值"), "physics-" + part + "-reset", () => AskRestore(names[(int)part], () =>
                {
                    if (!preview.Loading) preview.TunePhysics(part, Sway.Default);
                }));
                syncPhysics.Add(p => Display(restore, group.value && !p.parts[(int)part].Equals(Sway.Default)));
            }
            var restoreAll = TitleButton(fold, T("全部恢復初始值"), "physics-reset", () => AskRestore(T("物理"), () =>
            {
                if (!preview.Loading) preview.ResetPhysics();
            }));
            syncPhysics.Add(p => Display(restoreAll, fold.value && (p.off || p.hands || p.collisionsOff || p.automaticOff ||
                p.parts.Any(x => !x.Equals(Sway.Default)))));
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
            var place = part.Garment == null ? part.Key : part.Garment.name + part.Key.Substring(part.Key.IndexOf('/'));
            var toggle = TickBox(row, PartLabel(part), "part-" + part.Key, on =>
            {
                if (Dressing) preview.ShowPart(part, on);
                RefreshParts(Dressing && !preview.Loading);
            }, part.Usable ? place : place + T("\n有材質無法顯示，請檢查 Shader。"));
            toggle.SetEnabled(part.Usable || part.Shown);
            switches.Add((part, toggle));
            MarkOnHover(row, part);
        }

        // Marks something on the model, for names that say little.
        void MarkOnHover(VisualElement element, object subject)
        {
            element.RegisterCallback<PointerEnterEvent>(e => { if (Dressing) preview.Marked = subject; });
            element.RegisterCallback<PointerLeaveEvent>(e => Leave());
            // Rows are rebuilt while the pointer is on them.
            element.RegisterCallback<DetachFromPanelEvent>(e => Leave());

            void Leave()
            {
                if (Dressing && preview.Marked == subject) preview.Marked = null;
            }
        }
    }
}
