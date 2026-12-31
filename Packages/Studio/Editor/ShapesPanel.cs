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

        // Closed at first, since these are set once for each outfit and not touched while streaming.
        void BuildShapes()
        {
            var shrinks = preview.Shapes.Items.Where(x => x.Kind == ShapeKind.Shrink).ToArray();
            if (shrinks.Length > 0)
            {
                var fold = ShapeFold(0, T("防穿模"), "shrink");
                Explain(fold, T("縮小被衣服覆蓋的部位，避免穿模。"));
                var list = Add(fold, "parts");
                list.AddToClassList("single");
                foreach (var shape in shrinks) AddSwitch(list, shape);
                AddReset(fold, "shrink-reset", shrinks);
                Button tune = null;
                void Tune(bool on)
                {
                    tuning = on;
                    tune.text = T(on ? "完成" : "微調");
                    list.EnableInClassList("tuned", on);
                    SyncShapes();
                }
                tune = TuneButton(fold, "shrink-tune", T("調整每個部位的縮小程度。"), () => Tune(!tuning));
                Tune(tuning);
            }
            var sizes = preview.Shapes.Items.Where(x => x.Kind == ShapeKind.Figure).ToArray();
            if (sizes.Length > 0)
            {
                var fold = ShapeFold(1, T("身形"), "figure");
                foreach (var shape in sizes) AddSlider(fold, shape);
                AddReset(fold, "figure-reset", sizes);
            }
            BuildFace();
            BuildDetails();
            BuildMaterials();
        }

        // Only what shrinks below clothes has switches, as there are many and most are all or nothing.
        void AddSwitch(VisualElement list, BodyShape shape)
        {
            var row = Add(list, "part-row");
            var toggle = TickBox(row, shape.Name, "shape-" + shape.Name, used =>
            {
                if (Dressing)
                {
                    float on = shape.On;
                    if (!used) shape.Used = shape.Value;
                    preview.SetShape(shape, used ? on : 0);
                }
                RefreshShapes();
            }, shape.Name);
            var slider = ShapeSlider(row, "tune-", shape, value =>
            {
                shape.Used = 0;
                preview.SetShape(shape, value);
                toggle.SetValueWithoutNotify(shape.Value > 0);
            });
            MarkOnHover(row, shape);
            shapeControls.Add((shape, toggle, slider));
        }

        void AddSlider(VisualElement list, BodyShape shape)
        {
            var slider = ShapeSlider(list, "shape-", shape, value =>
            {
                if (ChangingFace(shape)) preview.SetShape(shape, value);
            });
            // On a face the lines would cover what is being adjusted.
            if (shape.Kind != ShapeKind.Face) MarkOnHover(slider, shape);
            shapeControls.Add((shape, null, slider));
        }

        Slider ShapeSlider(VisualElement parent, string prefix, BodyShape shape, System.Action<float> set) =>
            PlainSlider(parent, shape.Name, prefix + shape.Name, 0, shape.Max, value => { if (Dressing) set(value); }, shape.Name);

        void AddReset(VisualElement host, string id, BodyShape[] shapes)
        {
            // Only the groups ask. The other place is a single chosen object.
            var reset = TitleButton(host, T("恢復初始值"), id, () =>
            {
                if (host is Foldout group) AskRestore(group.text, () => preview.ResetShapes(shapes));
                else if (Dressing) preview.ResetShapes(shapes);
                OnInspectorUpdate();
            });
            Display(reset, false);
            shapeResets.Add((reset, host as Foldout, shapes));
        }

        // Shapes of clothes, hair and other objects. One is chosen from a list with a search, like the shapes of the face.
        void BuildDetails()
        {
            (detailFold, listedDetails, shownDetails) = (null, null, null);
            if (preview.Shapes.Details.Count == 0) return;
            detailFold = ShapeFold(3, T("物件微調"), "details");
            Explain(detailFold, T("調整衣服、頭髮與道具的形狀。僅列出顯示中的物件。"));
            var search = SearchField(detailFold, "details-search", T("輸入部分名稱，例如 hair。"), detailSearch);
            search.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                detailSearch = e.newValue;
                if (Dressing) RefreshDetails();
            });
            noDetails = Text(detailFold, T("未找到符合的名稱。"), "description");
            detailList = NameList(detailFold, "details-list", detailParts, Fill, part =>
            {
                if (!Dressing) return;
                openDetails = openDetails == part.Key ? null : part.Key;
                RefreshDetails();
            }, part => { if (Dressing) preview.Marked = part; });
            detailBody = Add(detailFold, "settings");
            RefreshDetails();

            void Fill(Button row, ModelPart part)
            {
                row.name = "details-pick-" + part.Key;
                row.text = PartLabel(part) + (Adjusted(part) ? " ●" : "");
                row.tooltip = T("● 表示已調整。");
                row.EnableInClassList("live", part.Key == openDetails);
            }
        }

        bool Adjusted(ModelPart part) => preview.Shapes.Details.Any(d => d.Part == part.Key && d.Value != d.Original);

        // Objects come and go with the switches of the first page. The chosen one returns when it is shown again.
        void RefreshDetails()
        {
            if (detailFold == null) return;
            var off = new HashSet<string>(preview.WornOutfit.garments.Where(g => g.off).Select(g => g.Key));
            var own = preview.Shapes.Details.ToLookup(d => d.Part, d => d.Name);
            var shown = shownParts.Items.Where(p => p.Shown && own.Contains(p.Key) && (p.Garment == null || !off.Contains(p.Garment.Key)))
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
            ShowFound(noDetails, detailList, detailParts.Count);
            FitRows(detailList, detailParts.Count);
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

        Foldout ShapeFold(int index, string title, string id)
        {
            var fold = Group(partSettings, title, openShapes[index]);
            fold.name = id;
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) openShapes[index] = e.newValue; });
            return fold;
        }
    }
}
