using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // The cards for characters, outfits and props, and the row they lie in.
    public sealed partial class StudioWindow
    {
        // With its margin, as in the style sheet.
        const float CardWidth = 104;

        Button MoreButton(VisualElement parent, string id, Action change)
        {
            var button = ActionButton(parent, "", id, () =>
            {
                change();
                FoldCards();
            });
            button.AddToClassList("tune");
            Display(button, false);
            return button;
        }

        void FoldCards()
        {
            FoldCards(peopleStrip, morePeople, allPeople);
            FoldCards(cardStrip, moreCards, allCards);
            FoldCards(propStrip, moreProps, allProps);
        }

        static void FoldCards(CardStrip strip, Button more, bool all)
        {
            bool folds = strip.Arrange(all);
            Display(more, folds);
            more.text = all ? T("收起") : F("展開（{0}）", strip.Count);
        }

        // One row, so that what is below stays near. It moves sideways, and the card for adding stays beside it.
        sealed class CardStrip
        {
            public readonly VisualElement Row, List, End;
            readonly ScrollView view;
            bool all, cleared, follow;
            string live;
            float from, across;

            // Off when several cards can be lit, so none of them is the one to stay in sight.
            readonly bool follows;

            public CardStrip(VisualElement row, string name, Action changed, bool follows = true)
            {
                this.follows = follows;
                Row = row;
                view = new ScrollView(ScrollViewMode.Horizontal) { name = name + "-strip" };
                view.AddToClassList("strip");
                row.Add(view);
                List = Add(view, name);
                List.name = name;
                End = Add(row, "card-end");
                row.RegisterCallback<GeometryChangedEvent>(e => { if (e.oldRect.width != e.newRect.width) changed(); });
                // A mouse has only one wheel. At either end, it moves the page again.
                view.RegisterCallback<WheelEvent>(e =>
                {
                    float by = Mathf.Abs(e.delta.x) > Mathf.Abs(e.delta.y) ? e.delta.x : e.delta.y;
                    if (Slide(by * 20)) e.StopImmediatePropagation();
                }, TrickleDown.TrickleDown);
            }

            public int Count => List.childCount - (End.parent == List ? 1 : 0);

            public void Clear()
            {
                if (!cleared) from = view.scrollOffset.x;
                cleared = true;
                if (End.parent == List) Row.Add(End);
                List.Clear();
                End.Clear();
            }

            public bool Slide(float by)
            {
                float most = all ? 0 : Count * CardWidth - view.contentViewport.layout.width, now = view.scrollOffset.x;
                float next = Mathf.Clamp(now + by, 0, Mathf.Max(0, most));
                if (float.IsNaN(next) || Mathf.Abs(next - now) < .5f) return false;
                view.scrollOffset = new Vector2(next, 0);
                return true;
            }

            // Whether there are more cards than one row can show.
            public bool Arrange(bool unfold)
            {
                float width = Row.contentRect.width;
                if (float.IsNaN(width) || width <= 0) return false;
                int count = Count;
                float room = width - CardWidth;
                bool folds = count * CardWidth > room + 1;
                all = folds && unfold;
                view.EnableInClassList("all", all);
                view.horizontalScrollerVisibility = folds && !all ? ScrollerVisibility.Auto : ScrollerVisibility.Hidden;
                view.style.width = all ? width : Mathf.Min(count * CardWidth, room);
                List.style.width = all ? width : count * CardWidth;
                var place = all ? List : Row;
                if (End.parent != place) place.Add(End);
                // Rebuilding keeps the place, unless something else was chosen or the window has another width.
                VisualElement chosen = null;
                for (int i = 0; follows && i < count; i++) if (List[i].childCount > 0 && List[i][0].ClassListContains("live")) chosen = List[i];
                if (chosen?[0].name != live || width != across) follow = true;
                live = chosen?[0].name;
                across = width;
                if (!cleared) from = view.scrollOffset.x;
                view.schedule.Execute(() =>
                {
                    // Built again in the meantime, which has its own turn.
                    if (chosen != null && chosen.panel == null) return;
                    if (cleared) view.scrollOffset = new Vector2(all ? 0 : from, 0);
                    cleared = false;
                    if (all) view.scrollOffset = Vector2.zero;
                    else if (follow && chosen != null) view.ScrollTo(chosen);
                    follow = false;
                }).StartingIn(30);
                return folds;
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
        void RemoveButton(VisualElement parent, string id, string text, string blocked, Action remove, string title = null)
        {
            var button = Cross(parent, id, blocked ?? title ?? T("移除"), () =>
            {
                dropNotice = blocked;
                if (blocked == null && Dressing) Ask(text, title ?? T("移除"), () => { if (Dressing) remove(); });
                OnInspectorUpdate();
            });
            button.EnableInClassList("blocked", blocked != null);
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
                Display(button, false);
            });
            button.EnableInClassList("live", slot[0].ClassListContains("live"));
            button.AddToClassList("caption");
            button.tooltip = name + T("\n點選可改名");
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

        Button EmptyCard(VisualElement list, string title, string id, Func<Character> character, GarmentKind kind = GarmentKind.Unset)
        {
            var card = ActionButton(Add(list, "slot"), title, id, () => Browse(character, kind));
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
    }
}
