using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Records the performer's own face for an expression and shows how close it is right now.
    public sealed partial class StudioWindow
    {
        readonly List<(Expression expression, Toggle on, Button record)> faceMarks = new List<(Expression, Toggle, Button)>();
        Label faceState;
        Button faceRecord, faceForget;
        VisualElement faceTuning, faceLevel, faceLimit;
        Slider faceSense;

        // Ticks the recognition of one expression, right on its line. Without a recording, a button leads there.
        void FaceMark(VisualElement line, string id, Expression expression, VisualElement slot)
        {
            var cell = Add(line, "face-mark");
            var on = new Toggle { name = id };
            on.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) preview.SetRecognized(expression, e.newValue);
                OnInspectorUpdate();
            });
            cell.Add(on);
            var record = ActionButton(cell, T("錄製"), id + "-record", () =>
            {
                if (!Dressing) return;
                if (editing != expression) Unfold(expression, slot);
                pages[5].schedule.Execute(() => { if (editing == expression) pages[5].ScrollTo(faceRecord); }).ExecuteLater(100);
                OnInspectorUpdate();
            });
            record.tooltip = T("錄製表情後，做出相同表情會自動觸發。");
            faceMarks.Add((expression, on, record));
        }

        void BuildRecognition(VisualElement panel, Expression expression)
        {
            panel = Add(panel, "recognition");
            Text(panel, T("臉部表情自動辨識"), "option-title");
            faceState = Text(panel, "", "description");
            faceState.name = "face-state";
            faceTuning = Add(panel, "face-tuning");
            faceTuning.name = "face-tuning";
            var meter = Add(faceTuning, "meter");
            meter.tooltip = T("目前表情的相似度，超過直線即觸發。");
            faceLevel = Add(meter, "level");
            faceLimit = Add(meter, "mark");
            faceSense = new Slider(T("靈敏度"), 0, 1) { name = "face-sense", tooltip = T("越高越容易觸發，也越容易誤判。") };
            faceSense.AddToClassList("shape");
            faceSense.SetValueWithoutNotify(expression.sample.sense);
            faceSense.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) preview.SetSense(expression, e.newValue);
                RefreshRecognition();
            });
            faceTuning.Add(faceSense);
            var actions = Add(panel, "material-actions");
            faceRecord = ActionButton(actions, "", "face-record", () =>
            {
                if (!Dressing) return;
                if (preview.RecordingFace) preview.CancelRecording();
                else preview.RecordFace(expression);
                RefreshRecognition();
            });
            faceForget = ActionButton(actions, T("刪除錄製"), "face-forget", () =>
            {
                if (Dressing) preview.ForgetFace(expression);
                RefreshRecognition();
            });
        }

        void RefreshRecognition()
        {
            if (expressionPage == null || !Current || preview.WornCharacter == null) return;
            foreach (var (expression, on, record) in faceMarks)
            {
                bool has = expression.sample.Recorded;
                on.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
                record.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
                on.SetValueWithoutNotify(has && !expression.sample.off);
                on.tooltip = on.value ? T("臉部表情自動辨識：啟用\n停用後會保留錄製") : T("臉部表情自動辨識：停用");
            }
            if (editing == null || faceState == null) return;
            bool busy = preview.RecordingFace, recorded = editing.sample.Recorded;
            faceRecord.text = busy ? T("取消") : recorded ? T("重新錄製") : T("錄製我的表情");
            faceRecord.SetEnabled(busy || preview.SeesFace);
            faceRecord.EnableInClassList("live", busy);
            faceForget.style.display = recorded && !busy ? DisplayStyle.Flex : DisplayStyle.None;
            faceTuning.style.display = recorded && !busy ? DisplayStyle.Flex : DisplayStyle.None;
            float likeness = preview.Likeness(editing);
            faceLevel.style.width = Length.Percent(100 * likeness);
            faceLevel.EnableInClassList("live", likeness >= editing.sample.Enter);
            faceLimit.style.left = Length.Percent(100 * editing.sample.Enter);
            faceSense.SetValueWithoutNotify(editing.sample.sense);
            faceState.EnableInClassList("busy", busy);
            faceState.text = RecognitionState(recorded);
        }

        string RecognitionState(bool recorded)
        {
            string left = Mathf.CeilToInt(preview.RecordingLeft).ToString();
            var step = preview.RecordedFor == editing ? preview.Recording : null;
            switch (step)
            {
                case FaceRecording.Relax: return F("請放鬆，直視前方… {0}", left);
                case FaceRecording.HoldRest: return F("保持放鬆… {0}", left);
                case FaceRecording.Prepare: return F("請做出「{0}」… {1}", editing.name, left);
                case FaceRecording.HoldFace: return F("請保持表情… {0}", left);
                case FaceRecording.Lost: return T("未偵測到臉部，請重新錄製。");
                case FaceRecording.Restless: return T("表情不穩定，請重新錄製。");
                case FaceRecording.Faint: return T("表情不明顯，請重新錄製。");
            }
            if (!recorded) return preview.SeesFace ? T("約 8 秒，請先放鬆，再做出表情。僅記錄數值，不保存影像。") : T("請先到「直播」開始追蹤，偵測到臉部後即可錄製。");
            var twins = preview.Twins(editing).Select(e => F("「{0}」", e.name)).ToArray();
            if (twins.Length > 0) return F("與{0}相似，可能誤判，建議重新錄製。", string.Join(T("、"), twins));
            if (editing.sample.off) return T("已停用，勾選「自動」可啟用。");
            if (!preview.SeesFace) return T("已錄製，開始追蹤後生效。");
            if (preview.IsRecognized(editing)) return T("自動觸發中。");
            if (preview.Expressions.Any(preview.IsOn)) return T("手動套用中，取消後會恢復自動觸發。");
            if (preview.MustRelax(editing)) return T("請放鬆後再做一次表情。");
            return editing.sample.WorksSpeaking ? T("做出表情時會觸發。") : T("做出表情時會觸發，說話時除外。");
        }
    }
}
