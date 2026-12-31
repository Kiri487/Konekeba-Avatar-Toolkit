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
    // Colors, pictures and materials of what is worn. All three open the same panel below the row of a material.
    public sealed partial class StudioWindow
    {
        // Replaced by tests, which cannot answer a file dialog.
        public static Func<string> ChooseImage = () =>
            EditorUtility.OpenFilePanelWithFilters(T("換圖"), "", new[] { T("圖片"), "png,jpg,jpeg" });
        Foldout materialFold;
        VisualElement materialRows;
        bool openMaterials;
        string shownMaterials, materialSearch = "", materialNotice;
        // The open panel. No object stands for all of them.
        MaterialSlot openMaterial;
        MaterialAspect openAspect;
        ModelPart openPart;
        Outfit openOutfit;
        // From when the panel was opened.
        MaterialMemory lastLook;
        bool sharing, materialChanged;
        Button lastButton;
        // Unity draws the pictures of materials in the background.
        readonly List<(Image image, Material material)> waiting = new List<(Image, Material)>();
        readonly List<(Image image, MaterialSlot slot, ModelPart part)> rowPictures = new List<(Image, MaterialSlot, ModelPart)>();
        readonly List<(Button button, MaterialSlot slot, ModelPart part)> placeButtons = new List<(Button, MaterialSlot, ModelPart)>();

        void BuildMaterials()
        {
            materialFold = null;
            shownMaterials = null;
            if (preview.Materials.Items.Count == 0) return;
            AssetPreview.SetPreviewTextureCacheSize(128);
            materialFold = Group(partSettings, T("材質"), openMaterials);
            Explain(materialFold, T("使用相同材質的物件會一起變更，也可單獨修改。道具各自獨立。"));
            materialFold.name = "materials";
            materialFold.RegisterValueChangedCallback(e =>
            {
                if (e.target != materialFold) return;
                openMaterials = e.newValue;
                CloseMaterial();
                RefreshMaterials();
            });
            materialRows = Add(materialFold, "materials");
        }

        // Only what can be seen, or was changed already.
        bool Listed(MaterialSlot slot, ModelPart part) => preview.ChosenMaterial(slot, part) != null ||
            part.Shown && part.Garment?.off != true;

        void RefreshMaterials()
        {
            if (materialFold == null || !materialFold.value) return;
            // Another outfit or model has its own look.
            if (openMaterial != null && (openOutfit != preview.WornOutfit || !preview.Materials.Items.Contains(openMaterial))) CloseMaterial();
            // What was hidden meanwhile is not offered any more, so it must not change unseen.
            if (openPart != null && !Listed(openMaterial, openPart)) openPart = null;
            // The rows stay while nothing about them changes, so a search is not interrupted.
            var state = string.Join("\n", preview.Materials.Items.Select(slot => slot.Key + Look(slot, null) +
                string.Concat(slot.Parts.Select(p => Listed(slot, p) + Look(slot, p))))) + "\n" + materialNotice + preview.Materials.Missing +
                "\n" + openMaterial?.Key + openAspect + openPart?.Key + preview.WornOutfit.id + preview.WornCharacter.outfits.Count;
            if (state != shownMaterials)
            {
                shownMaterials = state;
                RebuildMaterials();
            }
            foreach (var (image, material) in waiting)
                if (!image.image && material) image.image = AssetPreview.GetAssetPreview(material);
            waiting.RemoveAll(w => w.image.image || !w.material);
            foreach (var (image, slot, part) in rowPictures)
                if (slot == openMaterial) ShowRow(image, slot, part);
            RefreshPlaces();

            string Look(MaterialSlot slot, ModelPart part)
            {
                // The sliders of the open panel must survive what they change.
                if (slot == openMaterial) return "";
                var change = preview.ChosenMaterial(slot, part);
                return change == null ? "-" : change.material + "/" + change.image + "/" + change.color.on + change.color.Id;
            }
        }

        // Which objects differ changes while the panel stays open.
        void RefreshPlaces()
        {
            foreach (var (button, slot, part) in placeButtons)
            {
                bool alone = preview.ChosenMaterial(slot, part) != null;
                button.text = PartLabel(part) + (alone ? " •" : "");
                button.tooltip = alone ? T("已單獨修改。選「全部」修改時會被取代。") : T("僅修改此物件。");
            }
        }

        void RebuildMaterials()
        {
            materialRows.Clear();
            waiting.Clear();
            rowPictures.Clear();
            placeButtons.Clear();
            lastButton = null;
            string hint = string.IsNullOrEmpty(materialNotice) ? "" : materialNotice;
            if (preview.Materials.Missing > 0)
                hint += (hint == "" ? "" : "\n") + F("未找到 {0} 個圖片或材質，已顯示原始外觀。", preview.Materials.Missing);
            if (hint != "") Text(materialRows, hint, "hint").name = "materials-hint";
            foreach (var slot in preview.Materials.Items)
            {
                var visible = slot.Parts.Where(p => Listed(slot, p)).ToArray();
                if (visible.Length == 0 && preview.ChosenMaterial(slot) == null) continue;
                AddRow(slot, visible);
                if (slot == openMaterial) BuildPanel(slot, visible);
            }
        }

        // Shows what the open panel changed by other means than its own controls.
        void RebuildPanel()
        {
            shownMaterials = null;
            RefreshMaterials();
        }

        void AddRow(MaterialSlot slot, ModelPart[] visible)
        {
            var row = Add(materialRows, "material-row");
            row.name = "material-row-" + slot.Key;
            MarkOnHover(row, slot);
            var picture = new Image { scaleMode = ScaleMode.ScaleToFit };
            picture.AddToClassList("material-picture");
            row.Add(picture);
            ShowRow(picture, slot, null);
            rowPictures.Add((picture, slot, null));
            var text = Add(row, "material-text");
            // The same material may be listed for the clothes and for each prop.
            var owner = slot.Parts[0].Garment;
            var name = slot.Name + (owner != null && AvatarPreview.IsProp(owner) ? F("（{0}）", owner.name) : "");
            Text(text, name, "material-name").tooltip = name + T("\n使用物件：") + string.Join(T("、"), visible.Select(PartLabel));
            var change = preview.ChosenMaterial(slot);
            var now = new List<string>();
            if (change != null && change.material != "" && change.material != slot.Source) now.Add(FileName(change.material.Split(':')[0]));
            if (change != null && change.image != "") now.Add(FileName(change.image));
            if (change?.color.Id.Length > 0) now.Add(T("已換色"));
            var alone = slot.Parts.Where(p => preview.ChosenMaterial(slot, p) != null).Select(PartLabel).ToArray();
            if (alone.Length > 0) now.Add(string.Join(T("、"), alone) + T(" 單獨修改"));
            if (now.Count > 0)
            {
                var label = Text(text, string.Join("・", now), "material-now");
                label.name = "material-now-" + slot.Key;
                label.tooltip = label.text;
            }
            var actions = Add(text, "material-actions");
            bool picturable = ModelMaterials.MainPicture(preview.Materials.Shown(slot)) != null;
            Opener(T("換色"), "material-color-", MaterialAspect.Color, preview.CanRecolor(slot, null),
                T("調整顏色，不會更改原圖。"), T("沒有可換色的圖片。"));
            Opener(T("換圖"), "material-image-", MaterialAspect.Image, picturable, T("換成 PNG 或 JPG，不會更改原圖。"), T("沒有可更換的圖片。"));
            Opener(T("換材質"), "material-choose-", MaterialAspect.Material, true, T("換成專案內的其他材質。"), "");

            void Opener(string title, string id, MaterialAspect aspect, bool possible, string can, string cannot)
            {
                bool open = openMaterial == slot && openAspect == aspect;
                var button = ActionButton(actions, title, id + slot.Key, () =>
                {
                    CloseMaterial();
                    if (open) FinishLook();
                    else if (Dressing) OpenMaterial(slot, aspect);
                    RefreshMaterials();
                });
                button.EnableInClassList("live", open);
                button.SetEnabled(possible || open);
                button.tooltip = possible ? can : cannot;
            }
        }

        void OpenMaterial(MaterialSlot slot, MaterialAspect aspect)
        {
            (openMaterial, openAspect, openPart, openOutfit) = (slot, aspect, null, preview.WornOutfit);
            lastLook = preview.Remember(slot);
            materialChanged = false;
            materialNotice = null;
            materialSearch = "";
            // Hair and skin usually look the same in every outfit, unless one already went its own way.
            sharing = slot.Personal && !preview.OthersDiffer(slot);
        }

        void CloseMaterial()
        {
            (openMaterial, openPart, openOutfit, lastLook) = (null, null, null, null);
            if (Dressing) preview.TryMaterial();
            materialNotice = null;
        }

        bool Changing(MaterialSlot slot) => Dressing && openMaterial == slot && openOutfit == preview.WornOutfit;

        // Everything is kept at once, here and in the other outfits.
        void Changed(MaterialSlot slot, bool later = false)
        {
            if (sharing) preview.ShareMaterial(slot, later);
            materialChanged = true;
            lastButton?.SetEnabled(true);
        }

        // Where a change goes comes first, then the change itself, then the ways back.
        void BuildPanel(MaterialSlot slot, ModelPart[] visible)
        {
            var panel = Add(materialRows, "details");
            panel.name = "material-panel";
            if (visible.Length > 1)
            {
                Text(panel, T("套用範圍"), "description");
                var places = Add(panel, "material-actions");
                places.AddToClassList("places");
                Place(T("全部"), null).tooltip = T("套用到所有物件，包含單獨修改過的。");
                foreach (var part in visible)
                {
                    var button = Place("", part);
                    MarkOnHover(button, part);
                    placeButtons.Add((button, slot, part));
                }
                RefreshPlaces();

                Button Place(string title, ModelPart part)
                {
                    var button = ActionButton(places, title, "material-place-" + (part?.Key ?? ""), () =>
                    {
                        openPart = part;
                        RebuildPanel();
                    });
                    button.EnableInClassList("live", openPart == part);
                    return button;
                }
            }
            if (slot.Personal && preview.WornCharacter.outfits.Count > 1)
            {
                var others = TickBox(panel, T("套用到所有穿搭"), "material-share", on =>
                {
                    if (!Changing(slot)) return;
                    sharing = on;
                    if (sharing) Changed(slot);
                    // The others return to how they were, this one stays.
                    else if (materialChanged) preview.Recall(lastLook, true);
                    RefreshMaterials();
                }, T("此角色的所有穿搭會使用相同材質。"));
                others.SetValueWithoutNotify(sharing);
            }
            if (openAspect == MaterialAspect.Color) BuildColor(panel, slot);
            else if (openAspect == MaterialAspect.Image) BuildImage(panel, slot);
            else BuildChoices(panel, slot);

            var back = Add(panel, "material-actions");
            back.AddToClassList("restore");
            ActionButton(back, T("恢復初始值"), "material-restore", () =>
            {
                if (!Changing(slot)) return;
                materialNotice = null;
                if (preview.ResetMaterial(slot, openPart, openAspect)) Changed(slot);
                RebuildPanel();
            }).tooltip = openAspect == MaterialAspect.Color ? T("恢復原始顏色。") :
                openAspect == MaterialAspect.Image ? T("恢復原始圖片。") : T("恢復原始材質。");
            lastButton = ActionButton(back, T("恢復上次"), "material-last", () =>
            {
                if (!Changing(slot) || !preview.Recall(lastLook)) return;
                materialNotice = null;
                materialChanged = false;
                sharing = slot.Personal && !preview.OthersDiffer(slot);
                RebuildPanel();
            });
            lastButton.tooltip = T("恢復到開啟前的狀態，包含其他穿搭。");
            lastButton.SetEnabled(materialChanged);
        }

        // A material of the project as Unity shows it, one that was made here by its picture.
        void ShowRow(Image image, MaterialSlot slot, ModelPart part)
        {
            var shown = preview.Materials.Shown(slot, part);
            if (AssetDatabase.Contains(shown))
            {
                if (image.userData as Material != shown) ShowMaterial(image, shown);
            }
            else image.image = ModelMaterials.MainPicture(shown) is string main ? shown.GetTexture(main) : null;
            image.userData = shown;
        }

        static string FileName(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return path == "" ? T("未找到檔案") : Path.GetFileNameWithoutExtension(path);
        }

        void ShowMaterial(Image image, Material material)
        {
            image.image = AssetPreview.GetAssetPreview(material);
            if (!image.image) waiting.Add((image, material));
        }

        void BuildImage(VisualElement panel, MaterialSlot slot)
        {
            var shown = preview.Materials.Shown(slot, openPart);
            var picture = ModelMaterials.MainPicture(shown) is string main ? shown.GetTexture(main) : null;
            var image = new Image { image = picture, scaleMode = ScaleMode.ScaleToFit };
            image.AddToClassList("material-large");
            panel.Add(image);
            if (picture) Text(panel, picture.name, "material-now").name = "image-now";
            ActionButton(panel, T("匯入圖片"), "image-pick", () => ImportImage(slot, openPart)).tooltip = T("選擇 PNG 或 JPG。");
        }

        void ImportImage(MaterialSlot slot, ModelPart part)
        {
            materialNotice = null;
            var file = ChooseImage();
            if (string.IsNullOrEmpty(file) || !Changing(slot)) return;
            try
            {
                var shown = preview.Materials.Shown(slot, part);
                var old = shown.GetTexture(ModelMaterials.MainPicture(shown));
                var guid = MaterialFiles.Import(file, Recolor.Source(old) ?? old);
                if (preview.SetImage(slot, part, guid)) Changed(slot);
                else materialNotice = T("無法套用圖片。");
            }
            catch (InvalidDataException e) { materialNotice = e.Message; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                materialNotice = T("無法讀取或複製圖片，檔案可能被其他程式佔用。");
            }
            RebuildPanel();
        }

        void BuildChoices(VisualElement panel, MaterialSlot slot)
        {
            var part = openPart;
            var search = SearchField(panel, "material-search", T("輸入部分材質或資料夾名稱。"), materialSearch);
            Text(panel, T("將滑鼠移至圖片上可預覽。"), "description");
            var none = Text(panel, "", "description");
            none.name = "material-none";
            // Pictures side by side. Rows are only made while visible, since a project may have thousands of materials.
            var found = new List<(string path, Material material)>();
            var rows = new List<int>();
            int columns = 3;
            // The picture below the pointer. Passing over many of them does not load them all.
            const int Rest = 150;
            VisualElement pointed = null;
            IVisualElementScheduledItem trying = null;
            ListView list = null;
            list = new ListView(rows, 108, Line, Fill) { name = "material-list", selectionType = SelectionType.None };
            list.AddToClassList("material-list");
            panel.Add(list);
            list.RegisterCallback<GeometryChangedEvent>(e =>
            {
                int fit = Mathf.Max(1, Mathf.FloorToInt((e.newRect.width - 18) / 76));
                if (fit == columns) return;
                columns = fit;
                Arrange();
            });
            search.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                materialSearch = e.newValue;
                Find();
            });
            Find();
            trying = list.schedule.Execute(() =>
            {
                if (Changing(slot)) preview.TryMaterial(slot, part, pointed?.enabledSelf == true ? pointed.userData as string : null);
            });
            trying.Pause();
            list.Q<ScrollView>().RegisterCallback<PointerOverEvent>(e =>
                Point(e.target as Button ?? (e.target as VisualElement)?.GetFirstAncestorOfType<Button>()));
            list.RegisterCallback<PointerLeaveEvent>(e => Leave());
            list.RegisterCallback<DetachFromPanelEvent>(e => Leave());

            void Point(VisualElement cell)
            {
                pointed = cell;
                trying?.ExecuteLater(Rest);
            }

            void Leave()
            {
                pointed = null;
                trying?.Pause();
                if (Dressing) preview.TryMaterial();
            }

            void Find()
            {
                found.Clear();
                if (materialSearch == "" && AssetDatabase.Contains(slot.Original)) found.Add((null, slot.Original));
                found.AddRange(MaterialFiles.Find(slot.Name, AssetDatabase.GetAssetPath(slot.Original), materialSearch).Select(x => (x, (Material)null)));
                none.text = materialSearch == "" ? T("Assets 內沒有其他材質。") : T("未找到符合的名稱。");
                ShowFound(none, list, found.Count);
                Arrange();
            }

            void Arrange()
            {
                rows.Clear();
                rows.AddRange(Enumerable.Range(0, (found.Count + columns - 1) / columns));
                list.Rebuild();
            }

            VisualElement Line()
            {
                var line = new VisualElement();
                line.AddToClassList("material-line");
                return line;
            }

            void Fill(VisualElement line, int row)
            {
                while (line.childCount > columns) line.RemoveAt(line.childCount - 1);
                while (line.childCount < columns) AddCell(line);
                for (int i = 0; i < columns; i++)
                {
                    int index = row * columns + i;
                    var cell = (Button)line[i];
                    cell.visible = index < found.Count;
                    if (!cell.visible)
                    {
                        cell.name = "";
                        if (cell == pointed) Leave();
                        continue;
                    }
                    var material = found[index].material;
                    if (!material) material = AssetDatabase.LoadAssetAtPath<Material>(found[index].path);
                    var key = MaterialFiles.Key(material);
                    bool usable = key != null && ModelParts.CanShow(material);
                    cell.userData = key;
                    cell.name = "material-pick-" + key;
                    cell.SetEnabled(usable);
                    cell.EnableInClassList("live", key == MaterialFiles.Key(preview.Materials.Shown(slot, part)));
                    cell.tooltip = usable ? AssetDatabase.GetAssetPath(material) : T("無法顯示材質。");
                    var picture = cell.Q<Image>();
                    waiting.RemoveAll(w => w.image == picture);
                    picture.image = null;
                    if (usable) ShowMaterial(picture, material);
                    cell.Q<Label>().text = material ? material.name : "";
                    // Scrolling gives the place below the pointer another material.
                    if (cell == pointed) Point(cell);
                }
            }

            void AddCell(VisualElement line)
            {
                Button cell = null;
                cell = ActionButton(line, "", "", () =>
                {
                    if (!(cell.userData is string key) || !Changing(slot)) return;
                    materialNotice = null;
                    if (preview.SetMaterial(slot, part, key))
                    {
                        // The list stays where it was scrolled to.
                        Changed(slot);
                        list.RefreshItems();
                    }
                    else materialNotice = T("無法套用材質。");
                    RefreshMaterials();
                });
                cell.AddToClassList("material-pick");
                cell.Add(new Image { scaleMode = ScaleMode.ScaleToFit });
                Text(cell, "", "material-name");
            }
        }
    }
}
