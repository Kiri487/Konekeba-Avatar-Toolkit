using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Studio.Validation
{
    // A small list below a button. It lies above the pages, so opening it moves nothing.
    public sealed partial class StudioWindow
    {
        ScrollView menu;
        // What opened the list, and what a press just closed it from.
        Button menuOwner, menuPressed;

        Button MenuButton(VisualElement parent, string text, string id, string title, Func<IEnumerable<(string title, string id, Action run)>> commands)
        {
            Button button = null;
            button = ActionButton(parent, text, id, () =>
            {
                bool open = menuOwner == button || menuPressed == button;
                CloseMenu();
                if (!open) OpenMenu(button, title, commands());
            });
            return button;
        }

        void OpenMenu(Button owner, string title, IEnumerable<(string title, string id, Action run)> commands)
        {
            CloseMenu();
            var shell = rootVisualElement.Q(className: "studio");
            menuOwner = owner;
            owner.AddToClassList("live");
            menu = new ScrollView(ScrollViewMode.Vertical) { name = "menu" };
            menu.AddToClassList("menu");
            Text(menu, title, "key").AddToClassList("menu-title");
            Button first = null;
            foreach (var command in commands)
            {
                var button = ActionButton(menu, command.title, command.id, () =>
                {
                    CloseMenu();
                    command.run();
                });
                first ??= button;
            }
            shell.Add(menu);
            var box = shell.worldBound;
            var place = owner.worldBound;
            menu.style.right = Mathf.Max(4, box.xMax - place.xMax);
            menu.style.top = place.yMax - box.yMin + 2;
            // Above the button when there is no room below it, and never past the left edge.
            menu.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (menu == null) return;
                if (menu.worldBound.xMin < box.xMin + 4) menu.style.right = Mathf.Max(4, box.width - menu.layout.width - 4);
                if (menu.worldBound.yMax <= box.yMax - 4) return;
                menu.style.top = Mathf.Max(4, Mathf.Min(place.yMin - box.yMin - menu.layout.height - 2, box.height - menu.layout.height - 4));
            });
            first?.schedule.Execute(first.Focus);
        }

        void CloseMenu()
        {
            menuOwner?.RemoveFromClassList("live");
            menuOwner = menuPressed = null;
            menu?.RemoveFromHierarchy();
            menu = null;
        }

        // A press elsewhere, scrolling or Escape closes the list.
        void WatchMenu(VisualElement shell)
        {
            bool Inside(EventBase e) => e.target is VisualElement t && menu != null && (t == menu || menu.Contains(t));
            shell.RegisterCallback<PointerDownEvent>(e =>
            {
                menuPressed = null;
                if (menu == null || Inside(e)) return;
                var owner = menuOwner;
                CloseMenu();
                // Its own button would otherwise open the list again on release.
                if (e.target is VisualElement t && (t == owner || owner.Contains(t))) menuPressed = owner;
            }, TrickleDown.TrickleDown);
            shell.RegisterCallback<WheelEvent>(e => { if (menu != null && !Inside(e)) CloseMenu(); }, TrickleDown.TrickleDown);
            shell.RegisterCallback<KeyDownEvent>(e =>
            {
                if (menu == null || e.keyCode != KeyCode.Escape) return;
                e.StopPropagation();
                CloseMenu();
            }, TrickleDown.TrickleDown);
        }
    }
}
