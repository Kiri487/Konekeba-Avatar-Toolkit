using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Studio.Validation
{
    // Cards change places by dragging. A short press without moving still chooses or renames.
    public sealed partial class StudioWindow
    {
        const float DragStart = 6;

        sealed class CardDrag
        {
            public VisualElement Handle, Slot, Place, Mark;
            // Cards before the first one that can move stay where they are.
            public int Pointer, First, Count, From, To;
            public Action<int> Move;
            public Vector2 Pointed;
            public IVisualElementScheduledItem Slide;
        }

        CardDrag drag;

        void MovesCards(VisualElement place)
        {
            place.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (drag?.Place != place) return;
                drag.Pointed = e.position;
                MarkPlace(place.WorldToLocal(e.position));
            });
            place.RegisterCallback<PointerUpEvent>(e =>
            {
                if (drag?.Place != place) return;
                e.StopPropagation();
                // Where it was let go counts, even if no move was reported on the way there.
                MarkPlace(place.WorldToLocal(e.position));
                EndDrag(true);
            });
            place.RegisterCallback<PointerCaptureOutEvent>(e =>
            {
                if (drag?.Place == place && e.target == place) EndDrag(false);
            });
            place.RegisterCallback<KeyDownEvent>(e =>
            {
                if (drag?.Place != place || e.keyCode != KeyCode.Escape) return;
                e.StopPropagation();
                EndDrag(false);
            }, TrickleDown.TrickleDown);
        }

        // The button under the pointer holds it, so the press is watched there and taken over once it moves.
        void Draggable(Button handle, VisualElement slot, int index, int count, Action<int> move)
        {
            Vector2? pressed = null;
            handle.RegisterCallback<PointerDownEvent>(e => pressed = e.button == 0 ? e.position : (Vector2?)null,
                TrickleDown.TrickleDown);
            handle.RegisterCallback<PointerUpEvent>(e => pressed = null, TrickleDown.TrickleDown);
            handle.RegisterCallback<PointerMoveEvent>(e =>
            {
                if ((e.pressedButtons & 1) == 0) pressed = null;
                if (pressed == null || drag != null || count < 2 ||
                    ((Vector2)e.position - pressed.Value).magnitude < DragStart) return;
                pressed = null;
                e.StopImmediatePropagation();
                var place = slot.parent;
                var mark = new VisualElement { name = "card-mark", pickingMode = PickingMode.Ignore };
                mark.AddToClassList("card-mark");
                mark.EnableInClassList("flat", place.ClassListContains("entries"));
                slot.AddToClassList("dragged");
                drag = new CardDrag { Handle = handle, Slot = slot, Place = place, Mark = mark, Pointer = e.pointerId, First = place.IndexOf(slot) - index,
                    Count = count, From = index, To = index, Move = move };
                // Losing the pointer also cancels the click of the button.
                handle.ReleasePointer(e.pointerId);
                place.CapturePointer(e.pointerId);
                handle.Focus();
                drag.Pointed = e.position;
                MarkPlace(place.WorldToLocal(e.position));
                // Held at the edge of a row, a card reaches those that are out of sight.
                var strip = place == people ? peopleStrip : place == cards ? cardStrip : null;
                if (strip == null) return;
                drag.Slide = place.schedule.Execute(() =>
                {
                    if (drag?.Place != place) return;
                    var seen = place.GetFirstAncestorOfType<ScrollView>().contentViewport.worldBound;
                    float x = drag.Pointed.x;
                    if (x < seen.xMin + 16 ? strip.Slide(-12) : x > seen.xMax - 16 && strip.Slide(12)) MarkPlace(place.WorldToLocal(drag.Pointed));
                }).Every(30);
            }, TrickleDown.TrickleDown);
        }

        // Cards wrap into rows. The line stays in the row of the pointer, also behind its last card.
        void MarkPlace(Vector2 point)
        {
            var place = drag.Place;
            if (drag.Mark.ClassListContains("flat")) { MarkLine(point.y); return; }
            int to = drag.First, end = drag.First + drag.Count, last = -1;
            bool behind = false;
            float y = float.NaN;
            for (; to < end; to++)
            {
                // Folded away.
                if (place[to].resolvedStyle.display == DisplayStyle.None) continue;
                var card = place[to].layout;
                if (last < 0) y = Mathf.Max(point.y, card.yMin);
                if (y < card.yMin) { behind = true; break; }
                if (y < card.yMax + place[to].resolvedStyle.marginBottom && point.x < card.center.x) break;
                last = to;
            }
            behind |= to == end;
            var near = place[behind ? last : to];
            // Right behind the card before it, not behind those that are folded away.
            if (last >= 0) to = last + 1;
            drag.To = to - drag.First;
            // Directly inside the wrapping list, the line would stretch the cards of all rows.
            if (drag.Mark.parent != near) near.Add(drag.Mark);
            drag.Mark.style.left = behind ? near.layout.width + 2 : -4;
        }

        // In a list of lines. One of them may have its settings unfolded below.
        void MarkLine(float y)
        {
            var place = drag.Place;
            int to = drag.First, end = drag.First + drag.Count;
            while (to < end && y >= place[to].layout.yMin + place[to][0].layout.height / 2) to++;
            var near = place[to == end ? to - 1 : to];
            drag.To = to - drag.First;
            if (drag.Mark.parent != near) near.Add(drag.Mark);
            drag.Mark.style.top = to == end ? near.layout.height + 2 : -4;
        }

        void EndDrag(bool keep)
        {
            if (drag == null) return;
            var done = drag;
            drag = null;
            done.Place.ReleasePointer(done.Pointer);
            done.Mark.RemoveFromHierarchy();
            done.Slide?.Pause();
            // It only had the focus for Escape.
            done.Handle.Blur();
            done.Slot.RemoveFromClassList("dragged");
            // Taking the card out shifts everything behind it.
            int to = done.To > done.From ? done.To - 1 : done.To;
            if (keep && Dressing && to != done.From) done.Move(to);
            OnInspectorUpdate();
        }
    }
}
