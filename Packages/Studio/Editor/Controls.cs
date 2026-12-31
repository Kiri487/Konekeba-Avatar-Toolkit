using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // What all pages are built from. Look here before making a control by hand.
    public sealed partial class StudioWindow
    {
        const int NameRow = 24;

        static VisualElement Add(VisualElement parent, string style)
        {
            var element = new VisualElement();
            element.AddToClassList(style);
            parent.Add(element);
            return element;
        }

        static Label Text(VisualElement parent, string text, string style)
        {
            var label = new Label(text);
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        static void Display(VisualElement element, bool on) => element.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;

        static VisualElement Section(VisualElement page, string title)
        {
            Text(page, title, "heading");
            return Add(page, "summary");
        }

        static Label Row(VisualElement section, string title)
        {
            var row = Add(section, "row");
            Text(row, title, "key");
            return Text(row, "", "value");
        }

        static Foldout Group(VisualElement page, string title, bool expanded = false)
        {
            var group = new Foldout { text = title, value = expanded };
            group.AddToClassList("guide");
            page.Add(group);
            return group;
        }

        // Only on the title, so the controls below keep their own.
        static void Explain(Foldout fold, string text) => fold.Q<Toggle>().tooltip = text;

        // Beside the title and not in it, where a click would also close the group.
        static VisualElement TitleActions(VisualElement fold)
        {
            var actions = fold.hierarchy.Children().FirstOrDefault(e => e.ClassListContains("title-actions"));
            if (actions != null) return actions;
            actions = new VisualElement();
            actions.AddToClassList("title-actions");
            fold.hierarchy.Add(actions);
            return actions;
        }

        static Button ActionButton(VisualElement parent, string title, string id, Action callback, bool keepsFocus = false)
        {
            var button = new Button(callback) { name = id, text = title };
            button.AddToClassList("command");
            if (!keepsFocus) DropFocus(button);
            parent.Add(button);
            return button;
        }

        // The focus shows where the keyboard is. After a click it would only look as if the button were still on.
        static void DropFocus(Button button) => button.RegisterCallback<PointerUpEvent>(e => button.Blur(), TrickleDown.TrickleDown);

        static Button TuneButton(Foldout fold, string id, string tooltip, Action toggle)
        {
            var tune = ActionButton(TitleActions(fold), "", id, toggle);
            tune.AddToClassList("tune");
            tune.tooltip = tooltip;
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) Display(tune, e.newValue); });
            Display(tune, fold.value);
            return tune;
        }

        // For settings that unfold.
        static Button Gear(VisualElement parent, string id, string tooltip, Action callback)
        {
            var gear = ActionButton(parent, "", id, callback);
            gear.AddToClassList("adjust");
            gear.tooltip = tooltip;
            // Always the bright one, which the style sheet colours for both themes.
            gear.Add(new Image { image = EditorGUIUtility.IconContent("d_SettingsIcon").image, scaleMode = ScaleMode.ScaleToFit });
            return gear;
        }

        static DropdownField Choice(VisualElement parent, string title, string id)
        {
            var field = new DropdownField(title) { name = id };
            field.AddToClassList("choice");
            parent.Add(field);
            return field;
        }

        // The button at the end of a title. The one of a group lies beside it.
        static Button TitleButton(VisualElement host, string title, string id, Action run)
        {
            var button = ActionButton(host, title, id, run);
            button.AddToClassList("tune");
            if (host is Foldout) TitleActions(host).Insert(0, button);
            return button;
        }

        // The small round cross, at the end of a row or in the corner of a card.
        static Button Cross(VisualElement parent, string id, string tooltip, Action callback)
        {
            var cross = ActionButton(parent, "×", id, callback);
            cross.AddToClassList("remove");
            cross.tooltip = tooltip;
            return cross;
        }

        static TextField SearchField(VisualElement parent, string id, string tooltip, string value)
        {
            var search = new TextField(T("搜尋")) { name = id, tooltip = tooltip };
            search.AddToClassList("face-search");
            search.SetValueWithoutNotify(value);
            parent.Add(search);
            return search;
        }

        // What is around these does not hear of a change, or a fold would take it for its own.
        static Toggle TickBox(VisualElement parent, string title, string id, Action<bool> write, string tooltip = "")
        {
            var box = new Toggle { text = title, name = id, tooltip = tooltip };
            box.AddToClassList("tick-box");
            box.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                write?.Invoke(e.newValue);
            });
            parent.Add(box);
            return box;
        }

        // For values that are stored as they are shown. Others need a UnitSlider.
        static Slider PlainSlider(VisualElement parent, string title, string id, float from, float to, Action<float> write, string tooltip = "")
        {
            var slider = new Slider(title, from, to) { name = id, showInputField = true, tooltip = tooltip };
            slider.AddToClassList("shape");
            slider.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (!float.IsNaN(e.newValue)) write(e.newValue);
            });
            parent.Add(slider);
            return slider;
        }

        // A long list to choose from, which only makes the rows in sight. Pointing at one looks at it, leaving looks at nothing.
        static ListView NameList<T>(VisualElement parent, string id, List<T> found, Action<Button, T> fill, Action<T> choose, Action<T> look)
        {
            // The row below the pointer.
            VisualElement pointed = null;
            var list = new ListView(found, NameRow, NewRow, FillRow) { name = id, selectionType = SelectionType.None };
            list.AddToClassList("face-list");
            parent.Add(list);
            // Asked of what holds the rows, because those that cannot be chosen hear nothing themselves.
            // The list itself would only be told that something in it was meant.
            list.Q<ScrollView>().RegisterCallback<PointerOverEvent>(e => Look(e.target as Button));
            list.RegisterCallback<PointerLeaveEvent>(e => Look(null));
            list.RegisterCallback<DetachFromPanelEvent>(e => Look(null));
            return list;

            bool Holds(VisualElement row, out T item)
            {
                bool any = row?.userData is int index && index < found.Count;
                item = any ? found[(int)row.userData] : default;
                return any;
            }

            void Look(VisualElement row)
            {
                pointed = row;
                Holds(row, out var item);
                look(item);
            }

            VisualElement NewRow()
            {
                var button = new Button();
                button.AddToClassList("face-choice");
                button.clicked += () => { if (Holds(button, out var item)) choose(item); };
                return button;
            }

            void FillRow(VisualElement row, int index)
            {
                row.userData = index;
                fill((Button)row, found[index]);
                // Scrolling gives the row below the pointer another shape.
                if (row == pointed) Look(row);
            }
        }

        // The list, or the words that nothing was found.
        static void ShowFound(Label none, ListView list, int count)
        {
            Display(none, count == 0);
            Display(list, count > 0);
        }

        // As high as it needs to be, up to ten rows.
        static void FitRows(ListView list, int count) => list.style.height = Math.Min(count, 10) * NameRow + 2;
    }
}
