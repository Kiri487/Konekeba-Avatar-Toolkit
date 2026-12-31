using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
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
        VisualElement faceRows;
        ListView faceFound;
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
            (faceShare, faceLast, faceRows, faceFound) = (null, null, null, null);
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
                faceShare = TickBox(fold, T("套用到所有穿搭"), "face-share", on =>
                {
                    if (!Dressing) return;
                    if (on) preview.ShareFace();
                    // The others return to how they were, this one stays.
                    else if (!preview.RecallFace(lastFace, true)) preview.SplitFace();
                    faceChanged = true;
                    RefreshFace();
                }, T("此角色的所有穿搭會使用相同臉型。"));
            }
            faceRows = Add(fold, "settings");
            ListFace();
            var find = ActionButton(fold, T("＋ 加入形狀"), "face-find", () =>
            {
                findingFace = !findingFace;
                RedrawParts();
            });
            find.AddToClassList("find-shape");
            find.EnableInClassList("live", findingFace);
            if (findingFace)
                faceFound = BuildShapeSearch(fold, "face", () => faceSearch, value => faceSearch = value,
                    shape => shape.Driven ? T("追蹤使用中") : preview.HasFace(shape) ? T("已加入") : null, shape =>
                    {
                        if (!Dressing || !ChangingFace()) return;
                        preview.SetFace(shape, shape.Value);
                        StayInPlace(faceFound, pages[WardrobePage]);
                        ListFace();
                        RefreshShapes();
                    });
            var back = Add(fold, "material-actions");
            back.AddToClassList("restore");
            ActionButton(back, T("恢復初始值"), "face-restore", () =>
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

        // Only the sliders, so the list of the others below stays where it was.
        void ListFace()
        {
            faceRows.Clear();
            faceControls.Clear();
            shapeControls.RemoveAll(c => c.shape.Kind == ShapeKind.Face);
            foreach (var shape in preview.Shapes.Face.Where(s => preview.HasFace(s) || (s.Original > 0 && !s.Driven)))
            {
                var row = Add(faceRows, "face-row");
                AddSlider(row, shape);
                var remove = Cross(row, "face-remove-" + shape.Name, T("恢復原始外觀。"), () =>
                {
                    if (!Dressing || !ChangingFace()) return;
                    preview.RemoveFace(shape);
                    ListFace();
                    faceFound?.RefreshItems();
                    RefreshShapes();
                });
                faceControls.Add((shape, row, remove));
            }
        }

        // What is added above moves an element down. The page follows, so it stays under the pointer.
        static void StayInPlace(VisualElement element, ScrollView page)
        {
            float y = element.worldBound.y;
            EventCallback<GeometryChangedEvent> moved = null;
            moved = e =>
            {
                element.UnregisterCallback(moved);
                page.scrollOffset += new Vector2(0, element.worldBound.y - y);
            };
            element.RegisterCallback(moved);
            // Nothing moved after all. A later change has to leave the page alone.
            element.schedule.Execute(() => element.UnregisterCallback(moved)).ExecuteLater(200);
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
        // Pointing at a name shows on the face what it does.
        ListView BuildShapeSearch(VisualElement fold, string id, Func<string> searched, Action<string> remember,
            Func<BodyShape, string> state, Action<BodyShape> choose)
        {
            var found = new List<(string heading, BodyShape shape)>();
            var search = SearchField(fold, id + "-search", T("輸入部分名稱，例如 eye。"), searched());
            Text(fold, T("將滑鼠移至名稱上可預覽。"), "description");
            var none = Text(fold, T("未找到符合的名稱。"), "description");
            ListView list = null;
            list = NameList(fold, id + "-list", found, Fill, x =>
            {
                if (x.shape == null || !Dressing) return;
                choose(x.shape);
                list.RefreshItems();
            }, x => { if (Dressing) preview.TryShape(x.shape); });
            search.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                remember(e.newValue);
                Find();
            });
            Find();
            return list;

            void Find()
            {
                found.Clear();
                found.AddRange(FindFace(preview.Shapes.Face, searched()));
                ShowFound(none, list, found.Count);
                list.Rebuild();
            }

            void Fill(Button row, (string heading, BodyShape shape) x)
            {
                var why = x.shape == null ? null : state(x.shape);
                row.name = x.shape == null ? id + "-heading" : id + "-add-" + x.shape.Name;
                row.text = x.shape == null ? x.heading : x.shape.Name + (why == null ? "" : T("　") + why);
                row.EnableInClassList("face-heading", x.shape == null);
                row.SetEnabled(x.shape != null && why == null);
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
