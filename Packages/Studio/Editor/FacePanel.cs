using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // How the face looks at rest. A face has hundreds of shapes, so only those in use are listed.
    // The others are found by name.
    public sealed partial class StudioWindow
    {
        readonly List<(BodyShape shape, VisualElement row, Button remove)> faceControls =
            new List<(BodyShape, VisualElement, Button)>();
        bool findingFace;
        string faceSearch = "";

        // The outfit whose face is listed, and all faces from when the list was opened.
        Outfit faceOutfit;
        FaceMemory lastFace;
        bool faceChanged;
        Toggle faceShare;
        Button faceLast;

        void RememberFace()
        {
            lastFace = preview.RememberFace();
            faceChanged = false;
        }

        // Before every change: once one outfit went its own way, the worn one does so too.
        bool ChangingFace(BodyShape shape = null)
        {
            if (shape != null && shape.Kind != ShapeKind.Face) return true;
            if (preview.FacesDiffer) preview.SplitFace();
            return faceChanged = true;
        }

        void BuildFace()
        {
            (faceShare, faceLast) = (null, null);
            if (faceOutfit != preview.WornOutfit)
            {
                faceOutfit = preview.WornOutfit;
                RememberFace();
            }
            if (preview.Shapes.Face.Count == 0) return;
            var fold = ShapeFold(2, T("臉型"), "face");
            Explain(fold, T("眨眼、張嘴等仍由追蹤控制。"));
            fold.RegisterValueChangedCallback(e => { if (e.target == fold && e.newValue && Dressing) RememberFace(); });
            if (preview.WornCharacter.outfits.Count > 1)
            {
                faceShare = new Toggle { name = "face-share", text = T("套用到所有穿搭"), tooltip = T("此角色的所有穿搭會使用相同臉型。") };
                faceShare.RegisterValueChangedCallback(e =>
                {
                    e.StopPropagation();
                    if (!Dressing) return;
                    if (e.newValue) preview.ShareFace();
                    // The others return to how they were, this one stays.
                    else if (!preview.RecallFace(lastFace, true)) preview.SplitFace();
                    faceChanged = true;
                    RefreshFace();
                });
                fold.Add(faceShare);
            }
            foreach (var shape in preview.Shapes.Face.Where(s => preview.HasFace(s) || (s.Original > 0 && !s.Driven)))
            {
                var row = Add(fold, "face-row");
                AddSlider(row, shape);
                var remove = ActionButton(row, "×", "face-remove-" + shape.Name, () =>
                {
                    if (Dressing && ChangingFace()) preview.RemoveFace(shape);
                    RedrawParts();
                });
                remove.AddToClassList("remove");
                remove.tooltip = T("恢復原始外觀。");
                faceControls.Add((shape, row, remove));
            }
            ActionButton(fold, T("＋ 加入調整"), "face-find", () =>
            {
                findingFace = !findingFace;
                RedrawParts();
            }).EnableInClassList("live", findingFace);
            if (findingFace)
                BuildShapeSearch(fold, "face", () => faceSearch, value => faceSearch = value,
                    shape => shape.Driven ? T("追蹤使用中") : preview.HasFace(shape) ? T("已加入") : null, shape =>
                    {
                        if (!Dressing || !ChangingFace()) return;
                        preview.SetFace(shape, shape.Value);
                        RedrawParts();
                    });
            var back = Add(fold, "material-actions");
            back.AddToClassList("restore");
            ActionButton(back, T("恢復初始"), "face-restore", () =>
            {
                if (Dressing && ChangingFace()) preview.ResetFace();
                RedrawParts();
            }).tooltip = T("恢復原始臉型。");
            faceLast = ActionButton(back, T("恢復上次"), "face-last", () =>
            {
                if (Dressing && preview.RecallFace(lastFace)) faceChanged = false;
                RedrawParts();
            });
            faceLast.tooltip = T("恢復到開啟前的狀態，包含其他穿搭。");
        }

        void RefreshFace()
        {
            // Another outfit may have other shapes in use, so the list is made again at the next update.
            if (faceOutfit != preview.WornOutfit) shownParts = null;
            faceShare?.SetValueWithoutNotify(!preview.FacesDiffer);
            faceLast?.SetEnabled(faceChanged);
            foreach (var (shape, row, remove) in faceControls)
            {
                // Without a change there is nothing to take back, but the space stays, so sliders keep their width.
                remove.style.visibility = preview.HasFace(shape) ? Visibility.Visible : Visibility.Hidden;
                row[0].SetEnabled(!shape.Driven);
                row.tooltip = shape.Driven ? T("追蹤使用中，暫時無法調整。") : "";
            }
        }

        // A state means that a shape cannot be chosen, and why.
        void BuildShapeSearch(VisualElement fold, string id, Func<string> searched, Action<string> remember,
            Func<BodyShape, string> state, Action<BodyShape> choose)
        {
            var found = new List<(string heading, BodyShape shape)>();
            var search = new TextField(T("搜尋")) { name = id + "-search", tooltip = T("輸入部分名稱，例如 eye。") };
            search.AddToClassList("face-search");
            search.SetValueWithoutNotify(searched());
            fold.Add(search);
            var none = Text(fold, T("未找到符合的名稱。"), "description");
            var list = new ListView(found, 24, NewRow, FillRow) { name = id + "-list", selectionType = SelectionType.None };
            list.AddToClassList("face-list");
            fold.Add(list);
            search.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                remember(e.newValue);
                Find();
            });
            Find();

            void Find()
            {
                found.Clear();
                found.AddRange(FindFace(preview.Shapes.Face, searched()));
                none.style.display = found.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                list.style.display = found.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                list.Rebuild();
            }

            VisualElement NewRow()
            {
                var button = new Button();
                button.AddToClassList("face-choice");
                button.clicked += () =>
                {
                    if (button.userData is BodyShape shape && Dressing) choose(shape);
                };
                return button;
            }

            void FillRow(VisualElement row, int index)
            {
                var (heading, shape) = found[index];
                var button = (Button)row;
                var why = shape == null ? null : state(shape);
                button.userData = shape;
                button.name = shape == null ? id + "-heading" : id + "-add-" + shape.Name;
                button.text = shape == null ? heading : shape.Name + (why == null ? "" : T("　") + why);
                button.EnableInClassList("face-heading", shape == null);
                button.SetEnabled(shape != null && why == null);
            }
        }

        // One side alone only shows up when searched for, as most shapes come three times. Every word has to match.
        public static IEnumerable<(string heading, BodyShape shape)> FindFace(IReadOnlyList<BodyShape> shapes, string search)
        {
            var words = SearchWords(search);
            string last = "";
            foreach (var shape in shapes)
            {
                if (words.Length == 0 ? shape.Sided : !Holds(words, shape.Name, shape.Heading)) continue;
                if (shape.Heading != last) yield return (last = shape.Heading, null);
                yield return (null, shape);
            }
        }

        static string[] SearchWords(string search) => search.Split(new[] { ' ', '_', '　' }, StringSplitOptions.RemoveEmptyEntries);

        // Every word has to be in one of the texts.
        static bool Holds(string[] words, params string[] texts) =>
            words.All(word => texts.Any(text => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));

        void RedrawParts()
        {
            shownParts = null;
            OnInspectorUpdate();
        }
    }
}
