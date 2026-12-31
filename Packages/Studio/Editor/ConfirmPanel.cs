using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Asks inside the window. A dialog of Unity would stop the character on stream while the user reads.
    public sealed partial class StudioWindow
    {
        VisualElement question;
        // What the question is about. It goes away with them.
        AvatarPreview questionPreview;
        FaceSession questionSession;

        // A box over everything else. One with choices in it does not close by a click beside it.
        VisualElement Popup(string title, bool closes)
        {
            CloseMenu();
            CloseQuestion();
            StopReading();
            var shell = rootVisualElement.Q(className: "studio");
            // Nothing behind it can be reached, also not with the keyboard. Only the character can still be hidden at once.
            var header = shell.Q(className: "header");
            foreach (var part in shell.Children()) if (part != header) part.SetEnabled(false);
            (questionPreview, questionSession) = (preview, boundSession);
            question = Add(shell, "question");
            question.name = "question";
            AllowBegin();
            // The header can become higher when it wraps.
            question.style.top = header.layout.yMax;
            var cover = question;
            header.RegisterCallback<GeometryChangedEvent>(Follow);
            cover.RegisterCallback<DetachFromPanelEvent>(e => header.UnregisterCallback<GeometryChangedEvent>(Follow));
            void Follow(GeometryChangedEvent e) => cover.style.top = header.layout.yMax;
            question.RegisterCallback<PointerDownEvent>(e => { if (closes && e.target == question) CloseQuestion(); });
            question.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Escape) return;
                e.StopPropagation();
                CloseQuestion();
            }, TrickleDown.TrickleDown);
            var box = Add(question, "question-box");
            // Keeps the keys here after a click beside the buttons.
            box.focusable = true;
            // For Escape. Whoever asks can give the focus to something else afterwards.
            box.schedule.Execute(box.Focus);
            Text(box, title, "question-title");
            return box;
        }

        // The first line is the question itself, the others explain it.
        // back returns to where the question was asked, if that was a box as well.
        void Ask(string text, string yes, Action run, bool danger = true, Action back = null)
        {
            int end = text.IndexOf('\n');
            var box = Popup(end < 0 ? text : text.Substring(0, end), true);
            if (end >= 0)
            {
                var body = new ScrollView(ScrollViewMode.Vertical);
                body.AddToClassList("question-body");
                box.Add(body);
                Text(body, text.Substring(end + 1), "question-text");
            }
            var actions = Add(box, "question-actions");
            var no = ActionButton(actions, T("取消"), "question-no", () => { CloseQuestion(); back?.Invoke(); });
            ActionButton(actions, yes, "question-yes", () =>
            {
                CloseQuestion();
                run();
                back?.Invoke();
                OnInspectorUpdate();
            }).AddToClassList(danger ? "danger" : "live");
            // Enter must not remove anything by accident.
            no.schedule.Execute(no.Focus);
        }

        void CloseQuestion()
        {
            if (question == null) return;
            var shell = question.parent;
            question.RemoveFromHierarchy();
            question = null;
            questionPreview = null;
            questionSession = null;
            dressing = null;
            clothesGuid = null;
            if (shell == null) return;
            foreach (var part in shell.Children()) part.SetEnabled(true);
            AllowBegin();
        }

        void RefreshQuestion()
        {
            if (question != null && (preview != questionPreview || boundSession != questionSession)) CloseQuestion();
        }
    }
}
