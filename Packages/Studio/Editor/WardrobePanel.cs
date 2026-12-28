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
        Label dressingTitle, dressingHint;
        DropdownField dressingBase;
        Button dressNew, dressSame;
        // Clothes that were dropped and wait for a choice.
        string clothesName, clothesGuid, clothesFor;
        Label wardrobeHint;
        Button borrow, export;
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
            var title = Add(page, "title");
            Text(title, T("角色"), "heading");
            borrow = MenuButton(title, T("沿用其他角色的設定"), "character-borrow", T("選擇來源角色"), () =>
                preview.Characters.Where(c => c != preview.WornCharacter).Select(c => (c.name, "borrow-" + c.id, (Action)(() => Borrow(c)))).ToArray());
            borrow.AddToClassList("tune");
            borrow.tooltip = T("複製臉型、臉部追蹤、嘴型幅度與手部位置。");
            people = Add(page, "people");
            people.name = "people";
            AcceptModels(people, () => null);
            MovesCards(people);
            Text(Add(page, "title"), T("穿搭"), "heading");
            cards = Add(page, "cards");
            cards.name = "cards";
            AcceptModels(cards, () => Shown);
            MovesCards(cards);
            outfitFade = new Toggle { text = T("換裝時淡入淡出"), name = "outfit-fade", tooltip = T("會套用至預覽與 OBS。") };
            outfitFade.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) preview.FadeOutfits = e.newValue;
            });
            page.Add(outfitFade);
            BuildDressing(page);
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
            if (worn?.id != wornCharacter)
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
            people.SetEnabled(ready);
            cards.SetEnabled(ready);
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
            wardrobeHint.text = WardrobeMessage(playing);
            wardrobeHint.tooltip = wardrobeHint.text.StartsWith(CardHint) ? T("追蹤不會中斷。\n第一套穿搭會作為角色頭像。") : "";
        }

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
            if (message == null && preview.NeedsModel) message = T("請將模型拖入「＋新角色」，或點選後選擇檔案。");
            if (message == null && plainModel) message = T("已加入 FBX。有 Prefab 時建議改用 Prefab，材質與物理會較完整。");
            message ??= CardHint;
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
                case "Several Animators": return F("模型有多個 Animator（{0}），請僅保留角色本身的。", name);
                case "Missing model file": return T("未找到模型檔，可能已移動或刪除。");
                case "Invalid Humanoid":
                case "Unsupported Humanoid or active controller": return T("非人形模型，無法使用。");
                case "Missing or unsupported shader": return F("「{0}」的材質無法顯示，請檢查 Shader。", name);
                case "No renderers":
                case "Empty mesh":
                case "Empty preview frame": return T("模型沒有可顯示的物件。");
                case "Missing skin mesh": return F("「{0}」的網格遺失，請重新匯入或從 Prefab 移除。", name);
                case "VRM 1.0": return T("不支援 VRM 1.0，請使用 VRM 0.x 檔。");
                case "Embedded resources only": return T("VRM 缺少貼圖或資料。");
                case "Missing clothes file": return T("未找到衣服的 Prefab，可能已移動或刪除。");
                case "No matching bones": return T("骨架不符，可能不適用此素體。");
                case "No adapter": return T("使用 VRM 需先安裝 UniVRM。請到「設定」的「額外的模型支援」前往官方頁面。");
                default: return T("模型不支援（") + reason + T("）。");
            }
        }

        void RebuildWardrobe()
        {
            EndDrag(false);
            CloseMenu();
            people.Clear();
            cards.Clear();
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
                CopyButton(slot, "character-copy-" + i, T("複製成新角色。\n包含臉型、表情、追蹤與嘴型幅度，穿搭只帶最後穿的一套。手部位置共用。"), () =>
                    dropNotice = preview.CopyCharacter(character) == null ? T("無法複製角色，設定保存失敗。") : null);
                RemoveButton(slot, "character-remove-" + i, F("移除角色「{0}」？\n表情、快捷鍵、穿搭與設定會一併刪除，無法復原。\n模型檔案保留。", character.name),
                    character == preview.WornCharacter ? T("角色使用中，切換後才能移除。") : null,
                    () => dropNotice = preview.Remove(character) ? null : T(NotRemoved));
            }
            EmptyCard(people, T("＋\n新角色"), "character-add", () => null).AddToClassList("person");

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
                    CopyButton(slot, "outfit-copy-" + i, T("複製成新的一套，不會換上。"), () => preview.CopyOutfit(shown, outfit));
                    RemoveButton(slot, "outfit-remove-" + i, F("移除穿搭「{0}」？\n顯示、身形與材質設定會一併刪除，無法復原。\n模型檔案保留。", outfit.name),
                        shown.outfits.Count < 2 ? T("至少保留一套穿搭。") : outfit == worn ? T("穿搭使用中，切換後才能移除。") : null,
                        () => dropNotice = preview.Remove(shown, outfit) ? null : T(NotRemoved));
                }
                EmptyCard(cards, T("＋\n新衣服"), "outfit-add", () => Shown);
            }
        }

        // In the other corner than the cross. What is worn stays, so it can also be used while streaming.
        void CopyButton(VisualElement slot, string id, string tooltip, Action copy)
        {
            var button = ActionButton(slot, "", id, () =>
            {
                dropNotice = null;
                if (Dressing) copy();
                OnInspectorUpdate();
            });
            button.AddToClassList("copy");
            button.tooltip = tooltip;
            // Two sheets, drawn here because the icon of Unity is a blur at this size.
            foreach (string sheet in new[] { "back", "front" })
            {
                var part = Add(button, "sheet");
                part.AddToClassList(sheet);
                part.pickingMode = PickingMode.Ignore;
            }
        }

        // Appears when the pointer is on the card. A click says why something has to stay.
        void RemoveButton(VisualElement parent, string id, string text, string blocked, Action remove)
        {
            var button = ActionButton(parent, "×", id, () =>
            {
                dropNotice = blocked;
                if (blocked == null && Dressing) Ask(text, T("移除"), () => { if (Dressing) remove(); });
                OnInspectorUpdate();
            });
            button.AddToClassList("remove");
            button.EnableInClassList("blocked", blocked != null);
            button.tooltip = blocked ?? T("移除");
        }

        // Lies on the lower part of the card, so the picture chooses and the name renames.
        Button NameButton(VisualElement slot, string id, string name, Action<string> write)
        {
            Button button = null;
            button = ActionButton(slot, name, id, () =>
            {
                Rename(slot, id + "-field", name, write);
                if (!slot.ClassListContains("line")) return;
                // On a line, the field takes the place of the name.
                renaming.PlaceInFront(button);
                button.style.display = DisplayStyle.None;
            });
            button.EnableInClassList("live", slot[0].ClassListContains("live"));
            button.AddToClassList("caption");
            button.tooltip = name + T("\n按一下改名");
            return button;
        }

        static Button Card(VisualElement slot, string id, string title, Image picture, bool live, Action choose)
        {
            var card = ActionButton(slot, "", id, choose);
            card.AddToClassList("card");
            card.EnableInClassList("live", live);
            card.tooltip = title;
            picture.scaleMode = ScaleMode.ScaleToFit;
            picture.AddToClassList("picture");
            card.Add(picture);
            return card;
        }

        Button EmptyCard(VisualElement list, string title, string id, Func<Character> character)
        {
            var card = ActionButton(Add(list, "slot"), title, id, () => Browse(character));
            card.tooltip = T("可從 Project 拖入 Prefab 或 FBX，或從檔案總管拖入 VRM 0.x。\n也可點選後選擇檔案。");
            card.AddToClassList("card");
            card.AddToClassList("empty");
            return card;
        }

        // Until the first outfit has been worn, the upper part of its picture stands in for the face.
        Image Portrait(Character character)
        {
            var face = LoadPicture(preview.Portrait(character));
            if (face) return new Image { image = face };
            return new Image { image = LoadPicture(preview.Picture(character.outfits[0])), uv = new Rect(0, .25f, 1, .75f) };
        }

        Texture2D LoadPicture(byte[] png) => LoadPicture(png, pictures);

        static Texture2D LoadPicture(byte[] png, List<Texture2D> pictures)
        {
            if (png == null) return null;
            var texture = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
            pictures.Add(texture);
            texture.LoadImage(png);
            return texture;
        }

        void ClearPictures()
        {
            foreach (var picture in pictures) DestroyImmediate(picture);
            pictures.Clear();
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

        void AddModel(Character character, string file)
        {
            if (!Dressing || preview.Loading) return;
            dropNotice = null;
            plainModel = false;
            if (!ModelSource(file, out var name, out var guid, out var path))
                dropNotice = T("僅支援專案內的 Prefab、FBX") + (preview.OpensFiles ? T(" 與 VRM 檔。") : T("。"));
            else if (path.Length > 0 && !preview.OpensFiles) dropNotice = Reason("No adapter");
            else if (guid.Length > 0 && NeedsHumanoid(guid, character != null))
                dropNotice = F("「{0}」的骨架尚未設為 Humanoid。請在 Project 選取檔案，到 Inspector 的 Rig 將 Animation Type 改為 Humanoid 並套用，再重新拖入。\n衣服請拖入「＋新衣服」。", name);
            else if (guid.Length > 0 && IsGarment(guid, character != null)) Dress(character, name, guid);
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

        void Dress(Character character, string name, string guid)
        {
            // Unity adds this word to the name of every variant.
            if (name.EndsWith(" Variant") && name.Length > 8) name = name.Substring(0, name.Length - 8);
            if (character == null)
            {
                dropNotice = F("「{0}」不是完整的人形模型。衣服請拖入「＋新衣服」。", name);
                return;
            }
            clothesName = name;
            clothesGuid = guid;
            clothesFor = character.id;
            dressingBase.SetValueWithoutNotify((character == preview.WornCharacter ? preview.WornOutfit : character.Current).name);
            RefreshDressing(true);
            dressing.schedule.Execute(() => dressing.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(dressing));
        }

        // Asks inside the panel, because a dialog would stop Unity and with it the picture on stream.
        void BuildDressing(VisualElement page)
        {
            clothesGuid = null;
            dressing = Add(page, "dressing");
            dressing.name = "dressing";
            dressing.style.display = DisplayStyle.None;
            dressingTitle = Text(dressing, "", "heading");
            dressingBase = Choice(dressing, T("基底"), "dressing-base");
            dressingBase.tooltip = T("衣服會加到此穿搭，並沿用其顯示設定。");
            dressingBase.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                RefreshDressing(Dressing && !preview.Loading);
            });
            dressingHint = Text(dressing, "", "description");
            dressingHint.name = "dressing-hint";
            var actions = Add(dressing, "controls");
            dressNew = ActionButton(actions, T("存為新穿搭"), "dress-new", () => FinishDressing(false));
            dressNew.tooltip = T("基底不會改變。");
            dressSame = ActionButton(actions, T("加入此穿搭"), "dress-same", () => FinishDressing(true));
            dressSame.tooltip = T("會直接變更基底。");
            ActionButton(actions, T("取消"), "dress-cancel", () =>
            {
                clothesGuid = null;
                OnInspectorUpdate();
            });
        }

        void FinishDressing(bool replace)
        {
            var character = Shown;
            var on = character?.outfits.Find(o => o.name == dressingBase.value);
            if (on != null) preview.Dress(character, on, clothesName, clothesGuid, replace);
            clothesGuid = null;
            OnInspectorUpdate();
        }

        void RefreshDressing(bool ready)
        {
            var character = Shown;
            if (character == null || character.id != clothesFor) clothesGuid = null;
            bool open = !string.IsNullOrEmpty(clothesGuid);
            dressing.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (!open) return;
            dressing.SetEnabled(ready);
            dressingTitle.text = F("加入「{0}」", clothesName);
            var names = character.outfits.Select(o => o.name).ToList();
            if (!names.SequenceEqual(dressingBase.choices)) dressingBase.choices = names;
            // The chosen outfit may have been renamed or removed meanwhile.
            if (!names.Contains(dressingBase.value)) dressingBase.SetValueWithoutNotify(character.Current.name);
            var on = character.outfits.Find(o => o.name == dressingBase.value);
            bool worn = on.garments.Exists(g => g.guid == clothesGuid);
            dressNew.SetEnabled(!worn);
            dressSame.SetEnabled(!worn);
            dressingHint.text = worn ? F("「{0}」已有此衣服，請選其他穿搭。", on.name) : "";
            dressingHint.style.display = worn ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void Browse(Func<Character> character)
        {
            if (!Dressing) return;
            var file = EditorUtility.OpenFilePanel(T("選擇模型"), Application.dataPath, preview.OpensFiles ? "prefab,fbx,vrm" : "prefab,fbx");
            if (file.Length > 0) AddModel(character(), file);
        }

        void AcceptModels(VisualElement target, Func<Character> character)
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
                AddModel(character(), DragAndDrop.paths[0]);
            });
        }
    }
}
