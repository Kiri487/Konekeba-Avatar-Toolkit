using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Switches and sliders for the shapes of the body, and of single objects.
    public sealed partial class StudioWindow
    {
        readonly List<(BodyShape shape, Toggle toggle, Slider slider)> shapeControls = new List<(BodyShape, Toggle, Slider)>();
        // Beside a title, while something below it is not as its author made it.
        readonly List<(Button button, Foldout fold, BodyShape[] shapes)> shapeResets = new List<(Button, Foldout, BodyShape[])>();
        readonly bool[] openShapes = new bool[4];
        // How far each part shrinks. Few need it, so sliders take the place of the switches only when asked for.
        bool tuning;
        const int DetailRow = 24;
        // Only one object shows its shapes, so the list stays short.
        string openDetails;
        Foldout detailFold;
        ListView detailList;
        Label noDetails;
        VisualElement detailBody;
        // Those the search finds, out of those that are shown.
        readonly List<ModelPart> detailParts = new List<ModelPart>();
        string detailSearch = "", listedDetails, shownDetails;

        void RefreshShapes()
        {
            SyncShapes();
            RefreshFace();
            RefreshMaterials();
        }

        // Only the controls. While the page is being built the face is not ready to be looked at.
        void SyncShapes()
        {
            foreach (var (shape, toggle, slider) in shapeControls)
            {
                toggle?.SetValueWithoutNotify(shape.Value > 0);
                slider?.SetValueWithoutNotify(shape.Value);
                if (toggle == null || slider == null) continue;
                Display(toggle, !tuning);
                Display(slider, tuning);
            }
            foreach (var (button, fold, shapes) in shapeResets)
                Display(button, fold?.value != false && shapes.Any(x => x.Value != x.Original));
        }

        static void Display(VisualElement element, bool on) => element.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;

        // Closed at first, since these are set once for each outfit and not touched while streaming.
        void BuildShapes()
        {
            var shrinks = preview.Shapes.Items.Where(x => x.Kind == ShapeKind.Shrink).ToArray();
            if (shrinks.Length > 0)
            {
                var fold = ShapeFold(0, T("防穿模"), "shrink");
                Explain(fold, T("縮起被衣服覆蓋的部位，避免穿模。"));
                var list = Add(fold, "parts");
                list.AddToClassList("single");
                foreach (var shape in shrinks) AddSwitch(list, shape);
                AddReset(fold, "shrink-reset", shrinks, fold);
                Button tune = null;
                void Tune(bool on)
                {
                    tuning = on;
                    tune.text = T(on ? "完成" : "微調");
                    list.EnableInClassList("tuned", on);
                    SyncShapes();
                }
                tune = TuneButton(fold, "shrink-tune", T("調整每個部位的縮起程度。"), () => Tune(!tuning));
                Tune(tuning);
            }
            var sizes = preview.Shapes.Items.Where(x => x.Kind == ShapeKind.Figure).ToArray();
            if (sizes.Length > 0)
            {
                var fold = ShapeFold(1, T("身形"), "figure");
                foreach (var shape in sizes) AddSlider(fold, shape);
                AddReset(fold, "figure-reset", sizes, fold);
            }
            BuildFace();
            BuildDetails();
            BuildMaterials();
        }

        // Beside the title and not in it, where a click would also close the group.
        static VisualElement TitleActions(Foldout fold)
        {
            var actions = fold.hierarchy.Children().FirstOrDefault(e => e.ClassListContains("title-actions"));
            if (actions != null) return actions;
            actions = new VisualElement();
            actions.AddToClassList("title-actions");
            fold.hierarchy.Add(actions);
            return actions;
        }

        static Button TuneButton(Foldout fold, string id, string tooltip, System.Action toggle)
        {
            var tune = new Button(toggle) { name = id, tooltip = tooltip };
            tune.AddToClassList("command");
            tune.AddToClassList("tune");
            TitleActions(fold).Add(tune);
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) Display(tune, e.newValue); });
            Display(tune, fold.value);
            return tune;
        }

        // Only what shrinks below clothes has switches, as there are many and most are all or nothing.
        void AddSwitch(VisualElement list, BodyShape shape)
        {
            var row = Add(list, "part-row");
            var toggle = new Toggle { name = "shape-" + shape.Name, text = shape.Name, tooltip = shape.Name };
            toggle.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing)
                {
                    float on = shape.On;
                    if (!e.newValue) shape.Used = shape.Value;
                    preview.SetShape(shape, e.newValue ? on : 0);
                }
                RefreshShapes();
            });
            row.Add(toggle);
            var slider = ShapeSlider(row, "tune-", shape, value =>
            {
                shape.Used = 0;
                preview.SetShape(shape, value);
                toggle.SetValueWithoutNotify(shape.Value > 0);
            });
            MarkOnHover(row, () => shape);
            shapeControls.Add((shape, toggle, slider));
        }

        void AddSlider(VisualElement list, BodyShape shape)
        {
            var slider = ShapeSlider(list, "shape-", shape, value =>
            {
                if (ChangingFace(shape)) preview.SetShape(shape, value);
            });
            // On a face the lines would cover what is being adjusted.
            if (shape.Kind != ShapeKind.Face) MarkOnHover(slider, () => shape);
            shapeControls.Add((shape, null, slider));
        }

        Slider ShapeSlider(VisualElement parent, string prefix, BodyShape shape, System.Action<float> set)
        {
            var slider = new Slider(shape.Name, 0, shape.Max) { name = prefix + shape.Name, tooltip = shape.Name, showInputField = true };
            slider.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) set(e.newValue);
            });
            slider.AddToClassList("shape");
            parent.Add(slider);
            return slider;
        }

        void AddReset(VisualElement host, string id, BodyShape[] shapes, Foldout fold = null)
        {
            var reset = ActionButton(host, T("恢復初始"), id, () =>
            {
                if (Dressing) preview.ResetShapes(shapes);
                OnInspectorUpdate();
            });
            reset.AddToClassList("tune");
            if (fold != null) TitleActions(fold).Insert(0, reset);
            Display(reset, false);
            shapeResets.Add((reset, fold, shapes));
        }

        // Shapes of clothes, hair and other objects. One is chosen from a list with a search, like the shapes of the face.
        void BuildDetails()
        {
            (detailFold, listedDetails, shownDetails) = (null, null, null);
            if (preview.Shapes.Details.Count == 0) return;
            detailFold = ShapeFold(3, T("部件微調"), "details");
            Explain(detailFold, T("調整衣服、頭髮與配件的形狀。只列出顯示中的部件。"));
            var search = new TextField(T("搜尋")) { name = "details-search", tooltip = T("輸入部分名稱，例如 hair。") };
            search.AddToClassList("face-search");
            search.SetValueWithoutNotify(detailSearch);
            search.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                detailSearch = e.newValue;
                if (Dressing) RefreshDetails();
            });
            detailFold.Add(search);
            noDetails = Text(detailFold, T("未找到符合的名稱。"), "description");
            detailList = new ListView(detailParts, DetailRow, NewRow, FillRow) { name = "details-list", selectionType = SelectionType.None };
            detailList.AddToClassList("face-list");
            detailFold.Add(detailList);
            detailBody = Add(detailFold, "settings");
            RefreshDetails();

            VisualElement NewRow()
            {
                var button = new Button { tooltip = T("● 表示已調整。") };
                button.AddToClassList("face-choice");
                button.clicked += () =>
                {
                    if (!Dressing || !(button.userData is ModelPart part)) return;
                    openDetails = openDetails == part.Key ? null : part.Key;
                    RefreshDetails();
                };
                MarkOnHover(button, () => button.userData as ModelPart);
                return button;
            }

            void FillRow(VisualElement row, int index)
            {
                var part = detailParts[index];
                row.userData = part;
                row.name = "details-pick-" + part.Key;
                ((Button)row).text = PartLabel(part) + (Adjusted(part) ? " ●" : "");
                row.EnableInClassList("live", part.Key == openDetails);
            }
        }

        bool Adjusted(ModelPart part) => preview.Shapes.Details.Any(d => d.Part == part.Key && d.Value != d.Original);

        // Objects come and go with the switches of the first page. The chosen one returns when it is shown again.
        void RefreshDetails()
        {
            if (detailFold == null) return;
            var off = new HashSet<string>(preview.WornOutfit.garments.Where(g => g.off).Select(g => g.guid));
            var own = preview.Shapes.Details.ToLookup(d => d.Part, d => d.Name);
            var shown = shownParts.Items.Where(p => p.Shown && own.Contains(p.Key) && (p.Garment == null || !off.Contains(p.Garment.guid)))
                .OrderBy(p => p.Garment != null ? -1 : (int)PartGroups.Of(p.Name, out _)).ToList();
            Display(detailFold, shown.Count > 0);
            // Also found by their clothes and by what can be changed on them.
            var words = SearchWords(detailSearch);
            detailParts.Clear();
            detailParts.AddRange(shown.Where(p => Holds(words, own[p.Key].Append(p.Name).Append(p.Garment?.name ?? "").ToArray())));
            var chosen = shown.Find(p => p.Key == openDetails);
            ListDetails(chosen);
            ShowDetails(chosen);
        }

        // Only when something changed, as this is asked for all the time.
        void ListDetails(ModelPart chosen)
        {
            var listed = string.Join("\n", detailParts.Select(p => p.Key + (Adjusted(p) ? "●" : ""))) + "\n>" + chosen?.Key;
            if (listed == listedDetails) return;
            listedDetails = listed;
            Display(noDetails, detailParts.Count == 0);
            Display(detailList, detailParts.Count > 0);
            // As high as it needs to be, up to ten rows.
            detailList.style.height = System.Math.Min(detailParts.Count, 10) * DetailRow + 2;
            detailList.RefreshItems();
        }

        void ShowDetails(ModelPart chosen)
        {
            if (shownDetails == chosen?.Key) return;
            shownDetails = chosen?.Key;
            shapeControls.RemoveAll(x => x.shape.Kind == ShapeKind.Detail);
            shapeResets.RemoveAll(x => x.fold == null);
            detailBody.Clear();
            if (chosen == null) return;
            var title = Add(detailBody, "detail-title");
            Text(title, PartLabel(chosen), "description").name = "details-title";
            var shapes = preview.Shapes.Details.Where(d => d.Part == chosen.Key).ToArray();
            foreach (var shape in shapes) AddSlider(detailBody, shape);
            AddReset(title, "details-reset", shapes);
            SyncShapes();
        }

        // Only on the title, so the controls below keep their own.
        static void Explain(Foldout fold, string text) => fold.Q<Toggle>().tooltip = text;

        Foldout ShapeFold(int index, string title, string id)
        {
            var fold = Group(partPages[1], title, openShapes[index]);
            fold.name = id;
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) openShapes[index] = e.newValue; });
            return fold;
        }
    }
}
