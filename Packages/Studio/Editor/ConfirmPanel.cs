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

        // The first line is the question itself, the others explain it.
        void Ask(string text, string yes, Action run, bool danger = true)
        {
            CloseMenu();
            CloseQuestion();
            StopReading();
            var shell = rootVisualElement.Q(className: "studio");
            // Nothing behind it can be reached, also not with the keyboard.
            foreach (var part in shell.Children()) part.SetEnabled(false);
            (questionPreview, questionSession) = (preview, boundSession);
            question = Add(shell, "question");
            question.name = "question";
            question.RegisterCallback<PointerDownEvent>(e => { if (e.target == question) CloseQuestion(); });
            question.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Escape) return;
                e.StopPropagation();
                CloseQuestion();
            }, TrickleDown.TrickleDown);
            var box = Add(question, "question-box");
            // Keeps the keys here after a click beside the buttons.
            box.focusable = true;
            int end = text.IndexOf('\n');
            Text(box, end < 0 ? text : text.Substring(0, end), "question-title");
            if (end >= 0)
            {
                var body = new ScrollView(ScrollViewMode.Vertical);
                body.AddToClassList("question-body");
                box.Add(body);
                Text(body, text.Substring(end + 1), "question-text");
            }
            var actions = Add(box, "question-actions");
            var no = ActionButton(actions, T("取消"), "question-no", CloseQuestion);
            ActionButton(actions, yes, "question-yes", () =>
            {
                CloseQuestion();
                run();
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
            if (shell == null) return;
            foreach (var part in shell.Children()) part.SetEnabled(true);
        }

        void RefreshQuestion()
        {
            if (question != null && (preview != questionPreview || boundSession != questionSession)) CloseQuestion();
        }
    }
}
