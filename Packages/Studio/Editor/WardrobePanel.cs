using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Characters on top, their outfits as cards below. Dropping a model decides by place what it becomes.
    public sealed partial class StudioWindow
    {
        VisualElement people, cards, dressing;
        CardStrip peopleStrip, cardStrip, propStrip;
        Label dressingHint;
        DropdownField dressingBase;
        Button dressAdd;
        // A set of clothes becomes an outfit of its own, a single thing joins the worn one, until the user decides.
        Toggle dressingNew;
        bool newChosen;
        // Clothes that were dropped and wait for a choice.
        string clothesName, clothesGuid, clothesFor;
        Label wardrobeHint;
        Button borrow, export, morePeople, moreCards, moreProps;
        [SerializeField] bool allPeople, allCards, allProps;
        // Replaced by tests, which cannot answer a file dialog.
        public static Func<string, string> ChooseExport = name => EditorUtility.SaveFilePanel(T("匯出穿搭"), "", name, "unitypackage");
        // Open while a name is typed.
        TextField renaming;
        int shownVersion = -1, shownPictures;
        const string NotRemoved = "無法移除，設定保存失敗。";
        string shownCharacter, wornCharacter, dropNotice;
        // The last model that was added is an FBX.
        bool plainModel;
        readonly List<Texture2D> pictures = new List<Texture2D>();

        bool Busy => renaming?.panel != null || drag != null;
        bool Dressing => preview && preview.isActiveAndEnabled;
        Character Shown => Dressing ? preview.Characters.FirstOrDefault(c => c.id == shownCharacter) : null;

        Toggle outfitFade;

        void BuildWardrobe(VisualElement page)
        {
            shownVersion = -1;
            wardrobeHint = Text(page, "", "hint");
            wardrobeHint.name = "wardrobe-hint";
            // It counts for everything on this page.
            outfitFade = TickBox(page, T("切換時淡入淡出"), "outfit-fade", on => { if (Dressing) preview.FadeOutfits = on; }, T("角色、穿搭、衣服與道具切換時都會套用，包含 OBS 畫面。"));
            var title = Add(page, "title");
            Text(title, T("角色"), "heading");
            var actions = Add(title, "title-actions");
            borrow = MenuButton(actions, T("沿用其他角色的設定"), "character-borrow", T("選擇來源角色"), () =>
                preview.Characters.Where(c => c != preview.WornCharacter).Select(c => (c.name, "borrow-" + c.id, (Action)(() => Borrow(c)))).ToArray());
            borrow.AddToClassList("tune");
            borrow.tooltip = T("複製臉型、臉部追蹤、嘴型幅度與手部位置。");
            morePeople = MoreButton(actions, "people-more", () => allPeople = !allPeople);
            peopleStrip = new CardStrip(Add(page, "card-row"), "people", FoldCards);
            people = peopleStrip.List;
            AcceptModels(peopleStrip.Row, () => null);
            MovesCards(people);
            title = Add(page, "title");
            Text(title, T("穿搭"), "heading");
            moreCards = MoreButton(Add(title, "title-actions"), "cards-more", () => allCards = !allCards);
            cardStrip = new CardStrip(Add(page, "card-row"), "cards", FoldCards);
            cards = cardStrip.List;
            AcceptModels(cardStrip.Row, () => Shown);
            MovesCards(cards);
            BuildProps(page);
            BuildParts(page);
            export = ActionButton(page, T("匯出目前穿搭"), "outfit-export", ExportOutfit);
        }

        void Borrow(Character from)
        {
            var to = Dressing ? preview.WornCharacter : null;
            if (to == null) return;
            Ask(F("將「{0}」的設定複製到「{1}」？\n「{2}」的臉型、臉部追蹤、嘴型幅度與手部位置會被取代。", from.name, to.name, to.name), T("複製"), () =>
            {
                if (!Dressing || preview.WornCharacter != to) return;
                dropNotice = preview.Borrow(from) ? F("「{0}」已沿用「{1}」的設定。", to.name, from.name) :
                    F("無法沿用「{0}」的設定，已保留原設定。", from.name);
            });
        }

        void ExportOutfit()
        {
            if (!Dressing || preview.WornOutfit == null) return;
            var name = OutfitExport.Name(preview);
            try
            {
                var report = OutfitExport.Check(preview);
                var text = F("匯出「{0}」？\n包含模型、衣服、材質與貼圖。\n匯出時畫面會短暫停頓，請避免在直播中使用。", name);
                if (report.Needs.Count > 0) text += T("\n\n目標專案需先安裝：") + string.Concat(report.Needs.Select(n => "\n• " + n));
                if (report.MissingFiles > 0) text += F("\n\n有 {0} 個檔案不在專案中，不會匯出。", report.MissingFiles);
                if (report.LostSettings > 0) text += F("\n\n有 {0} 項元件設定無法匯出，匯出後請檢查頭髮與衣服的擺動。", report.LostSettings);
                text += T("\n\n分享前請確認模型與衣服的使用條款。");
                var outfit = preview.WornOutfit;
                Ask(text, T("匯出"), () => { if (Dressing && preview.WornOutfit == outfit) WriteOutfit(name); }, false);
            }
            catch (Exception e) { ExportFailed(name, e); }
        }

        void WriteOutfit(string name)
        {
            try
            {
                var file = ChooseExport(name);
                if (string.IsNullOrEmpty(file)) return;
                OutfitExport.Write(preview, file);
                dropNotice = F("已匯出「{0}」。", name);
            }
            catch (Exception e) { ExportFailed(name, e); }
        }

        void ExportFailed(string name, Exception e)
        {
            Debug.LogException(e);
            dropNotice = F("無法匯出「{0}」：", name) + (e is UnauthorizedAccessException || e is IOException && !(e is InvalidDataException) ?
                T("檔案無法寫入，請更換位置。") : e is InvalidDataException ? Reason(e.Message) : T("發生錯誤，詳見 Console。"));
            OnInspectorUpdate();
        }

        // Typing takes the place of the name. Enter or a click elsewhere keeps it, Escape does not.
        void Rename(VisualElement place, string id, string name, Action<string> write)
        {
            var field = new TextField { name = id, maxLength = Wardrobe.MaxName };
            field.AddToClassList("rename");
            field.SetValueWithoutNotify(name);
            bool done = false;
            void Finish(bool keep)
            {
                if (done) return;
                done = true;
                renaming = null;
                if (keep && field.value != name && Dressing) write(field.value);
                // Shows the stored name again, also after an empty or repeated one.
                shownVersion = -1;
                shownExpressions = default;
                shownMotions = -1;
                OnInspectorUpdate();
            }
            field.RegisterValueChangedCallback(e => e.StopPropagation());
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                bool enter = e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter;
                if (!enter && e.keyCode != KeyCode.Escape) return;
                e.StopPropagation();
                Finish(enter);
            }, TrickleDown.TrickleDown);
            field.RegisterCallback<FocusOutEvent>(e => Finish(true));
            place.Add(field);
            renaming = field;
            field.schedule.Execute(() =>
            {
                field.Focus();
                field.SelectAll();
            });
        }

        void RefreshWardrobe(bool playing)
        {
            if (people == null) return;
            var worn = Dressing ? preview.WornCharacter : null;
            // Also when another character could not be worn, because everything below belongs to the worn one.
            if (worn?.id != wornCharacter || worn != null && !preview.Loading && shownCharacter != worn.id)
            {
                wornCharacter = shownCharacter = worn?.id;
                shownVersion = -1;
            }
            if (Dressing && Shown == null && preview.Characters.Count > 0)
            {
                shownCharacter = preview.Characters[0].id;
                shownVersion = -1;
            }
            int version = Dressing ? preview.WardrobeVersion : -2;
            if (version != shownVersion)
            {
                shownVersion = version;
                RebuildWardrobe();
                shownParts = null;
            }
            // New pictures leave the sliders alone, since one of them may be held right now.
            // A name that is being typed or a card that is being moved is not interrupted either.
            else if (Dressing && preview.PictureVersion != shownPictures && !Busy) RebuildWardrobe();
            if (!Busy) shownPictures = Dressing ? preview.PictureVersion : 0;
            bool ready = Dressing && !preview.Loading;
            peopleStrip.Row.SetEnabled(ready);
            cardStrip.Row.SetEnabled(ready);
            propStrip.Row.SetEnabled(ready);
            outfitFade.SetEnabled(ready);
            outfitFade.SetValueWithoutNotify(Dressing ? preview.FadeOutfits : !Daily.fadeOff);
            RefreshDressing(ready);
            if (!ready) CloseMenu();
            borrow.SetEnabled(ready);
            Display(borrow, ready && preview.WornCharacter != null && preview.TrackingFace != null && preview.Characters.Count > 1);
            bool file = Dressing && preview.WornOutfit?.path.Length > 0;
            export.SetEnabled(ready && preview.WornOutfit != null && !file);
            export.tooltip = file ? T("VRM 角色目前無法匯出。") : T("存成 unitypackage，可匯入其他專案。");
            RefreshParts(ready);
            RefreshProps();
            wardrobeHint.text = WardrobeMessage(playing);
            wardrobeHint.tooltip = wardrobeHint.text.StartsWith(CardHint) ? T("追蹤不會中斷。\n第一套穿搭會作為角色頭像。") : "";
        }

        void RebuildWardrobe()
        {
            EndDrag(false);
            CloseMenu();
            peopleStrip.Clear();
            cardStrip.Clear();
            propStrip.Clear();
            propCards.Clear();
            ClearPictures();
            var shown = Shown;
            var worn = Dressing ? preview.WornOutfit : null;
            var characters = Dressing ? preview.Characters : Array.Empty<Character>();
            for (int i = 0; i < characters.Count; i++)
            {
                var character = characters[i];
                var slot = Add(people, "slot");
                var card = Card(slot, "character-" + i, character.name, Portrait(character), character == shown, () =>
                {
                    dropNotice = null;
                    plainModel = false;
                    shownCharacter = character.id;
                    shownVersion = -1;
                    if (Dressing) preview.ChooseCharacter(character);
                    OnInspectorUpdate();
                });
                card.AddToClassList("person");
                // The portrait shows the first outfit, which may not be the one that a click puts on.
                if (character != preview.WornCharacter) card.tooltip += T("\n會換上：") + character.Current.name;
                var caption = NameButton(slot, "character-name-" + i, character.name, value => preview.Rename(character, value));
                foreach (var handle in new[] { card, caption })
                    Draggable(handle, slot, i, characters.Count, to => preview.Move(character, to));
                CopyButton(slot, "character-copy-" + i, T("複製為新角色。\n包含臉型、表情、追蹤與嘴型幅度，穿搭僅包含最後使用的一套，手部位置共用。"), () =>
                    dropNotice = preview.CopyCharacter(character) == null ? T("無法複製角色，設定保存失敗。") : null);
                RemoveButton(slot, "character-remove-" + i, F("移除角色「{0}」？\n表情、快捷鍵、穿搭與設定會一併刪除，無法復原。\n模型檔案保留。", character.name),
                    character == preview.WornCharacter ? T("角色使用中，切換後才能移除。") : null,
                    () => dropNotice = preview.Remove(character) ? null : T(NotRemoved));
            }
            EmptyCard(peopleStrip.End, T("＋\n新角色"), "character-add", () => null).AddToClassList("person");

            if (shown != null)
            {
                for (int i = 0; i < shown.outfits.Count; i++)
                {
                    var outfit = shown.outfits[i];
                    var slot = Add(cards, "slot");
                    var picture = new Image { image = LoadPicture(preview.Picture(outfit)) };
                    var card = Card(slot, "outfit-" + i, outfit.name, picture, outfit == worn, () =>
                    {
                        dropNotice = null;
                        plainModel = false;
                        if (Dressing) preview.Wear(shown, outfit);
                        OnInspectorUpdate();
                    });
                    var caption = NameButton(slot, "outfit-name-" + i, outfit.name, value => preview.Rename(shown, outfit, value));
                    foreach (var handle in new[] { card, caption })
                        Draggable(handle, slot, i, shown.outfits.Count, to => preview.Move(shown, outfit, to));
                    CopyButton(slot, "outfit-copy-" + i, T("複製為新穿搭，不會換上。"), () => preview.CopyOutfit(shown, outfit));
                    RemoveButton(slot, "outfit-remove-" + i, F("移除穿搭「{0}」？\n顯示、身形與材質設定會一併刪除，無法復原。\n模型檔案保留。", outfit.name),
                        shown.outfits.Count < 2 ? T("至少保留一套穿搭。") : outfit == worn ? T("穿搭使用中，切換後才能移除。") : null,
                        () => dropNotice = preview.Remove(shown, outfit) ? null : T(NotRemoved));
                }
                var add = EmptyCard(cardStrip.End, T("＋\n新衣服"), "outfit-add", () => Shown);
                add.tooltip = T("可加入衣服或頭髮。") + "\n" + add.tooltip;
                RebuildProps(shown);
            }
            FoldCards();
        }

        // Prefabs and FBX files are kept by asset GUID, so moving one inside the project does not lose it.
        public static bool ModelSource(string file, out string name, out string guid, out string path)
        {
            name = guid = path = "";
            if (string.IsNullOrEmpty(file)) return false;
            name = Path.GetFileNameWithoutExtension(file);
            if (file.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase))
            {
                path = Path.GetFullPath(file);
                return true;
            }
            if (!file.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) && !IsFbx(file)) return false;
            guid = AssetDatabase.AssetPathToGUID(Path.IsPathRooted(file) ? FileUtil.GetProjectRelativePath(file.Replace('\\', '/')) : file);
            return guid.Length > 0;
        }

        static bool IsFbx(string file) => file.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        void AddModel(Character character, string file, GarmentKind kind = GarmentKind.Unset)
        {
            if (!Dressing || preview.Loading) return;
            dropNotice = placed = null;
            plainModel = false;
            if (!ModelSource(file, out var name, out var guid, out var path))
                dropNotice = T("僅支援專案內的 Prefab、FBX") + (preview.OpensFiles ? T(" 與 VRM 檔。") : T("。"));
            else if (kind == GarmentKind.Prop)
            {
                if (path.Length > 0) dropNotice = T("VRM 檔無法作為道具，請使用 Prefab 或 FBX。");
                else if (character == null) dropNotice = T("請將模型拖入「＋ 新角色」，或點選後選擇檔案。");
                else Dress(character, name, guid, kind);
            }
            else if (path.Length > 0 && !preview.OpensFiles) dropNotice = Reason("No adapter");
            else if (guid.Length > 0 && NeedsHumanoid(guid, character != null))
                dropNotice = F("「{0}」的骨架尚未設為 Humanoid。請在 Project 選取檔案，到 Inspector 的 Rig 將 Animation Type 改為 Humanoid 並套用，再重新拖入。\n衣服請拖入「＋ 新衣服」。", name);
            else if (guid.Length > 0 && IsGarment(guid, character != null)) Dress(character, name, guid, kind);
            else
            {
                preview.AddOutfit(character, name, guid, path);
                plainModel = IsFbx(file);
            }
            OnInspectorUpdate();
        }

        // Clothes come without a humanoid, or with one but no body or face. The latter could also be an unusual
        // model, so they only count as clothes when dropped on a character.
        public static bool IsGarment(string guid, bool onCharacter)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (!asset || asset.GetComponentsInChildren<Renderer>(true).Length == 0) return false;
            if (!asset.GetComponentsInChildren<Animator>(true).Any(a => a.avatar && a.avatar.isHuman)) return true;
            return onCharacter && !HasBody(asset);
        }

        static bool HasBody(GameObject asset) =>
            new ModelParts(asset.transform).Items.Any(p => PartGroups.Of(p.Name, out _) == PartGroup.Body) ||
            asset.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(s => ShapeNames.Face(s.sharedMesh));

        // Unity imports an FBX without a humanoid. Its settings belong to the user, so they are only told how to set it.
        // On a character it still counts as clothes, unless it has a body or a face.
        public static bool NeedsHumanoid(string guid, bool onCharacter)
        {
            var file = AssetDatabase.GUIDToAssetPath(guid);
            var asset = IsFbx(file) ? AssetDatabase.LoadAssetAtPath<GameObject>(file) : null;
            return asset && asset.GetComponentsInChildren<Renderer>(true).Length > 0 &&
                !asset.GetComponentsInChildren<Animator>(true).Any(a => a.avatar && a.avatar.isHuman) &&
                (!onCharacter || HasBody(asset));
        }

        void Dress(Character character, string name, string guid, GarmentKind kind = GarmentKind.Unset)
        {
            // Unity adds this word to the name of every variant.
            if (name.EndsWith(" Variant") && name.Length > 8) name = name.Substring(0, name.Length - 8);
            if (character == null)
            {
                dropNotice = F("「{0}」不是完整的人形模型。衣服請拖入「＋ 新衣服」。", name);
                return;
            }
            BuildDressing(name);
            (clothesName, clothesGuid, clothesFor) = (name, guid, character.id);
            AskPlace(guid, kind);
            dressingBase.SetValueWithoutNotify((character == preview.WornCharacter ? preview.WornOutfit : character.Current).name);
            RefreshDressing(true);
        }

        // Asks inside the window, because a dialog would stop Unity and with it the picture on stream.
        void BuildDressing(string name)
        {
            var box = Popup(F("加入「{0}」", name), false);
            dressing = new ScrollView(ScrollViewMode.Vertical) { name = "dressing" };
            dressing.AddToClassList("question-body");
            box.Add(dressing);
            BuildPlaces(dressing);
            dressingBase = Choice(dressing, T("加入至"), "dressing-base");
            dressingBase.tooltip = T("會沿用此穿搭的顯示設定。");
            dressingBase.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                RefreshDressing(Dressing && !preview.Loading);
            });
            newChosen = false;
            dressingNew = TickBox(dressing, T("存為新穿搭"), "dressing-new", on => { newChosen = true; }, T("原本的穿搭不會改變。"));
            dressingHint = Text(dressing, "", "description");
            dressingHint.name = "dressing-hint";
            var actions = Add(box, "question-actions");
            ActionButton(actions, T("取消"), "dress-cancel", CloseQuestion);
            dressAdd = ActionButton(actions, T("加入"), "dress-add", () => FinishDressing(!dressingNew.value));
            dressAdd.AddToClassList("live");
        }

        void FinishDressing(bool replace)
        {
            var character = Shown;
            var on = character?.outfits.Find(o => o.name == dressingBase.value);
            if (AddingProp && character != null) on = character == preview.WornCharacter ? preview.WornOutfit : character.Current;
            if (on != null && preview.Dress(character, on, clothesName, clothesGuid, replace || AddingProp, dressingAt, Offered(dressingAlign) && dressingAlign.value, Offered(dressingHide) && dressingHide.value, clothesKind))
                PutOn();
            CloseQuestion();
            OnInspectorUpdate();
        }

        void RefreshDressing(bool ready)
        {
            if (dressing == null) return;
            var character = Shown;
            if (character == null || character.id != clothesFor)
            {
                CloseQuestion();
                return;
            }
            dressing.SetEnabled(ready);
            var names = character.outfits.Select(o => o.name).ToList();
            if (!names.SequenceEqual(dressingBase.choices)) dressingBase.choices = names;
            // The chosen outfit may have been renamed or removed meanwhile.
            if (!names.Contains(dressingBase.value)) dressingBase.SetValueWithoutNotify(character.Current.name);
            var on = character.outfits.Find(o => o.name == dressingBase.value);
            JudgePlace(on);
            bool worn = dressingAt == "" && on.garments.Exists(g => g.guid == clothesGuid && !g.Placed);
            RefreshFitting();
            if (!newChosen) dressingNew.SetValueWithoutNotify(!AddingProp && dressingAt == "" && !forHead);
            Display(dressingBase, !AddingProp);
            Display(dressingNew, !AddingProp);
            dressAdd.SetEnabled(ready && !worn && dressingAt != null);
            dressingHint.text = worn ? F("「{0}」已有此衣服，請選擇其他穿搭或放置部位。", on.name) : "";
            Display(dressingHint, worn);
        }

        void Browse(Func<Character> character, GarmentKind kind = GarmentKind.Unset)
        {
            if (!Dressing) return;
            var file = EditorUtility.OpenFilePanel(T("選擇模型"), Application.dataPath, preview.OpensFiles && kind != GarmentKind.Prop ? "prefab,fbx,vrm" : "prefab,fbx");
            if (file.Length > 0) AddModel(character(), file, kind);
        }

        void AcceptModels(VisualElement target, Func<Character> character, GarmentKind kind = GarmentKind.Unset)
        {
            target.RegisterCallback<DragUpdatedEvent>(e =>
            {
                bool usable = Dressing && !preview.Loading && DragAndDrop.paths.Length == 1 &&
                    ModelSource(DragAndDrop.paths[0], out _, out _, out _);
                DragAndDrop.visualMode = usable ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                target.EnableInClassList("drop", usable);
                e.StopPropagation();
            });
            target.RegisterCallback<DragLeaveEvent>(e => target.RemoveFromClassList("drop"));
            target.RegisterCallback<DragPerformEvent>(e =>
            {
                target.RemoveFromClassList("drop");
                e.StopPropagation();
                if (DragAndDrop.paths.Length != 1) return;
                DragAndDrop.AcceptDrag();
                AddModel(character(), DragAndDrop.paths[0], kind);
            });
        }
    }
}
