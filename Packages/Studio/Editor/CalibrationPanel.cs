using System;
using System.Collections.Generic;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        // Indexed by FaceCapture.Steps. Left and right always refer to the performer.
        static readonly string[] Expressions =
        {
            "自然正視", "閉左眼", "閉右眼", "睜大雙眼", "微笑", "張嘴", "挑眉", "皺眉", "嘟嘴", "瞇眼",
            "嘴巴向左挪", "嘴巴向右挪", "嘴巴向左下歪", "嘴巴向右下歪", "左嘴角上揚", "右嘴角上揚",
            "左嘴角下撇", "右嘴角下撇", "閉上雙眼"
        };
        DropdownField guide, step;
        Label performer, instruction, gazeHint;
        Button capture, skip, restore, gazeCenter;
        int displayedGuide, displayedStep;
        bool showingCapture, showingGaze, showingCenter;

        void BuildCalibration(VisualElement page)
        {
            displayedGuide = -1;
            performer = Text(page, "", "hint");
            performer.name = "calibration-hint";
            var expression = Group(page, T("表情校正"), true);
            guide = Choice(expression, T("流程"), "face-guide");
            guide.choices = new List<string> { T("快速（建議）"), F("標準（{0} 步）", FaceCapture.Guides[1].Length), F("進階（{0} 步）", FaceCapture.Guides[2].Length) };
            guide.RegisterValueChangedCallback(e =>
            {
                if (!Current || guide.index < 0) return;
                boundSession.SelectGuide(guide.index);
                OnInspectorUpdate();
            });
            step = Choice(expression, T("步驟"), "face-step");
            step.RegisterValueChangedCallback(e =>
            {
                if (!Current || displayedGuide != boundSession.Guide) return;
                boundSession.SelectStep(step.index);
                OnInspectorUpdate();
            });
            instruction = Text(expression, "", "description");
            instruction.name = "face-instruction";
            var actions = Add(expression, "controls");
            capture = ActionButton(actions, T("開始校正"), "face-capture", () => ToggleCapture(false));
            skip = ActionButton(actions, T("跳過"), "face-skip", () =>
            {
                if (Current && boundSession.Stage == displayedStep) boundSession.Skip();
                OnInspectorUpdate();
            });
            restore = ActionButton(expression, T("恢復上次校正"), "face-restore", RestoreCalibration);

            var gaze = Group(page, T("視線校正"));
            gazeHint = Text(gaze, "", "description");
            gazeHint.name = "gaze-hint";
            gazeCenter = ActionButton(gaze, T("視線置中"), "gaze-center", () => ToggleCapture(true));
            BuildVowels(vowelFold = Group(page, T("麥克風嘴型校正")));
        }

        void ToggleCapture(bool gaze)
        {
            if (!Current) return;
            var s = boundSession;
            if (gaze ? showingGaze : showingCapture)
            {
                if (s.Calibrating && s.CenteringGaze == gaze) s.CancelCapture();
            }
            else if (!s.Calibrating && s.Active && (!s.Webcam || s.Camera.Active))
            {
                if (gaze) s.BeginGaze();
                else if (s.Stage == displayedStep) s.BeginCapture(s.Stage);
            }
            OnInspectorUpdate();
        }

        void RestoreCalibration()
        {
            if (!Current || !boundSession.Active || boundSession.Calibrating) return;
            var session = boundSession;
            bool webcam = session.Webcam;
            string source = webcam ? T("攝影機") : T("模擬輸入");
            Ask(F("恢復上次校正？\n「{0}」目前的表情與視線校正會被取代。", source), T("恢復"), () =>
            {
                if (Current && boundSession == session && session.Active && !session.Calibrating && session.Webcam == webcam)
                    session.RestorePrevious();
            });
        }

        void ToggleCenter()
        {
            if (!Current) return;
            if (showingCenter)
            {
                if (boundSession.Torso.Calibrating) boundSession.Torso.Cancel();
            }
            else boundSession.CenterTorso();
            OnInspectorUpdate();
        }

        void RefreshCalibration(FaceSession s)
        {
            bool active = Current && s.Active;
            bool available = active && (!s.Webcam || s.Camera.Active);
            // Without a face, a capture can only fail.
            bool seen = available && (!s.Webcam || s.Camera.FaceStats.Tracking(s.Now));
            bool taking = active && s.Calibrating;
            showingGaze = taking && s.CenteringGaze;
            showingCapture = taking && !showingGaze;
            performer.text = !UnityEditor.EditorApplication.isPlaying ? PressPlay + T("。") : !Dressing ? NoScene : preview.Loading ? T("正在載入模型…") :
                !Current ? T("請先到「衣櫃」載入角色。") : !available ? T("表情與視線：請先到「直播」開始追蹤。") :
                !seen && !taking ? T("未偵測到臉部，無法校正表情與視線。\n請面向鏡頭，並檢查光線。") :
                s.Webcam ? T("攝影機・校正成功後會自動保存。") : T("模擬輸入・不會影響攝影機校正。");
            // Progress and result take the place of the usual hint, so nothing below moves for them.
            string feedback = taking ? F("{0}校正中，已收集 {1} 幀。", (showingGaze ? T("視線") : T("表情")), s.CaptureCount) :
                active ? CalibrationFeedback(s) : "";
            if (feedback.Length > 0) performer.text = feedback + (seen || taking ? "" : "\n" + performer.text);

            int nextGuide = active ? s.Guide : 0;
            if (nextGuide != displayedGuide)
            {
                displayedGuide = nextGuide;
                guide.SetValueWithoutNotify(guide.choices[nextGuide]);
                var labels = new List<string>();
                var steps = FaceCapture.Guides[nextGuide];
                // A plain slash would open a submenu.
                for (int i = 0; i < steps.Length; i++)
                    labels.Add(i + 1 + "／" + steps.Length + $"  {T(Expressions[steps[i]])}");
                step.choices = labels;
            }
            displayedStep = active ? s.Stage : 0;
            step.SetValueWithoutNotify(step.choices[active ? s.GuidePosition : 0]);
            bool needsNeutral = active && s.Webcam && FaceCapture.Derived(displayedStep) && !s.Motion.Calibration.sideNeutral;
            // Nobody is told to pose before it can be taken.
            string prompt = !seen && !taking ? T("依你的臉調整表情的範圍。") : needsNeutral ? T("請先用快速流程校正自然正視。") :
                displayedStep == 0 ? T("請放鬆臉部，直視前方約 1.2 秒，不要眨眼。") :
                F("{0}，維持約 1.2 秒。", T(Expressions[displayedStep])) +
                (FaceCapture.SingleSide(displayedStep) ? T("左右以自身為準。") : "");
            if (available && displayedStep != 0)
            {
                int i = (int)FaceCapture.Primary(displayedStep);
                var m = s.Motion;
                prompt += F("\n輸入 {0:F2} · 中性 {1:F2} · 峰值 {2:F2}", m.Raw[i], m.Calibration.neutral[i], m.Calibration.peak[i]);
            }
            // Always shown. Hidden, it would leave a gap, and coming later it would move the buttons.
            instruction.text = prompt;
            guide.SetEnabled(active && !taking);
            bool several = FaceCapture.Guides[nextGuide].Length > 1;
            Display(step, several);
            Display(skip, several);
            step.SetEnabled(active && !taking && s.GuideLength > 1);
            skip.SetEnabled(active && !taking && s.GuideLength > 1);
            bool saved = active && s.CanRestore;
            restore.SetEnabled(saved && !taking);
            restore.tooltip = active && !saved ? T("沒有可恢復的校正。") : T("表情與視線會一起恢復。");
            capture.text = showingCapture ? T("取消校正") : T("開始校正");
            capture.SetEnabled(showingCapture || (seen && !taking && !needsNeutral));
            capture.EnableInClassList("next", capture.enabledSelf && !showingCapture);
            bool gazeDone = active && s.Motion.Calibration.gazeNeutral;
            gazeHint.text = (gazeDone ? T("已校正。") : "") + (seen || taking ? T("請自然睜眼，直視前方約 1.2 秒。") : gazeDone ? "" : T("設定直視前方時的視線位置。"));
            gazeCenter.text = showingGaze ? T("取消校正") : T("視線置中");
            gazeCenter.SetEnabled(showingGaze || (seen && !taking));

            showingCenter = active && s.Torso.Calibrating;
            bool canCenter = active && s.CanCenterTorso && (showingCenter ||
                (s.Camera.PoseStats.Tracking(s.Now) && s.Torso.Shoulders));
            center.SetEnabled(canCenter);
            center.EnableInClassList("next", canCenter && !showingCenter && !s.Torso.Calibrated);
            center.text = showingCenter ? T("取消置中") :
                active && s.Torso.Calibrated ? T("重新置中") : T("坐姿置中");
            center.tooltip = !active || !s.CanCenterTorso ? T("請選擇含上半身的模式並開始追蹤。置中僅在本次追蹤有效。") :
                showingCenter ? T("請面向正前方，放鬆雙肩並坐正。") :
                !canCenter ? T("請讓雙肩入鏡，畫面需包含頭頂至腰部。") :
                s.Torso.Status.StartsWith("Retry") ? T("雙肩不穩，請坐正後重試。") :
                !s.Torso.Calibrated ? T("請坐正後按「坐姿置中」。") :
                s.Torso.PitchCalibrated ? T("本次坐姿已置中。") : T("已置中。若需前後傾，請讓雙髖入鏡後重新置中。");
        }

        static string CalibrationFeedback(FaceSession s)
        {
            string message = s.Message, done = F("「{0}」", T(Expressions[s.LastStep]));
            if (message.StartsWith("Success - "))
                return s.GuideLength == 1 ? T("表情校正已保存。") :
                    (message.Contains("Updated") ? F("已保存{0}的部分項目，其餘不變。", done) : F("已保存{0}。", done)) +
                    (s.GuideFinished ? T("本輪已結束。") : s.Guide == 1 ? T("請繼續下一步。") : "");
            if (message.Contains("save refused")) return T("設定檔版本較新，未保存。");
            if (message.Contains("Save failed")) return T("保存失敗，請檢查本機設定檔。");
            if (message.StartsWith("Retry recommended")) return T("校正失敗，請保持表情後重試，過程中不要眨眼。");
            switch (message)
            {
                case "Gaze center saved": return T("視線校正已保存。");
                case "Previous calibration restored": return T("已恢復上次校正。");
                case "No previous calibration": return T("沒有可恢復的校正。");
                case "Restore failed - kept current": return T("恢復失敗，已保留原設定。");
                case "Cancelled - settings kept": return T("已取消，保留原設定。");
                case "Skipped - settings kept": return F("已跳過{0}，保留原設定。", done) + (s.GuideFinished ? T("本輪已結束。") : "");
                default: return "";
            }
        }
    }
}
