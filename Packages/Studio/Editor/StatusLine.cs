using UnityEditor;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // What is running, beside the title, so that it is seen on every page.
    public sealed partial class StudioWindow
    {
        VisualElement status;
        Label statusCamera, statusMic, statusOutput;
        Button outputHide;

        void BuildStatus(VisualElement header, VisualElement actions)
        {
            status = Add(header, "status");
            status.name = "status";
            statusCamera = Text(status, "", "status-part");
            statusCamera.name = "status-camera";
            statusMic = Text(status, "", "status-part");
            statusMic.name = "status-mic";
            statusOutput = Text(status, "", "status-part");
            statusOutput.name = "status-output";
            // On every page and in one place, for when it has to be quick.
            outputHide = ActionButton(actions, T("隱藏角色"), "output-hide", () =>
            {
                if (preview) preview.HideOutput(!preview.OutputHidden);
                // Escape still closes the question below.
                question?.Q(className: "question-box").Focus();
                OnInspectorUpdate();
            });
            statusOutput.tooltip = T("僅表示畫面已送出，不代表 OBS 已收到。");
        }

        // Only reads.
        void RefreshStatus(bool playing)
        {
            bool shown = playing && !EditorApplication.isPaused && preview && preview.isActiveAndEnabled;
            Display(status, shown);
            bool sending = shown && preview.Outputting, hidden = sending && preview.OutputHidden;
            Display(outputHide, sending);
            if (!shown) return;
            outputHide.text = hidden ? T("顯示角色") : T("隱藏角色");
            outputHide.EnableInClassList("next", hidden);
            var key = preview.StateOf(HotkeyAction.Hide) == HotkeyState.Ready ? F("\n快捷鍵 {0}", preview.HotkeyFor(HotkeyAction.Hide)) : "";
            outputHide.tooltip = T("僅對觀眾隱藏，不影響追蹤與收音。") + key;
            Show(statusCamera, T("攝影機"), CameraState(preview.TrackingFace));
            Show(statusMic, T("麥克風"), MicState(preview.Voice));
            Show(statusOutput, T("輸出"), !preview.Outputting ? (T("關閉"), Status.Off) :
                !OutputWindowOpen() ? (T("視窗未開"), Status.Problem) :
                hidden ? (T("開啟（角色已隱藏）"), Status.Problem) : (T("開啟"), Status.On));
        }

        enum Status { Off, On, Problem }

        static void Show(Label label, string name, (string text, Status state) now)
        {
            label.text = name + " " + now.text;
            label.EnableInClassList("live", now.state == Status.On);
            label.EnableInClassList("problem", now.state == Status.Problem);
        }

        static (string, Status) CameraState(FaceSession session)
        {
            if (session == null) return (T("關閉"), Status.Off);
            var source = session.Camera;
            if (!source.Active)
                return session.Active && !session.Webcam ? (T("模擬中"), Status.On) :
                    session.Paused ? (T("已暫停"), Status.Off) :
                    session.InputDevice != null || source.InputStatus.Length > 0 ? (T("中斷"), Status.Problem) : (T("關閉"), Status.Off);
            if (source.FaceStats.Error != null || source.PoseStats.Error != null || source.HandStats.Error != null)
                return (T("異常"), Status.Problem);
            if (!session.InputReady) return (T("啟動中"), Status.On);
            return SeesPerson(session) ? (T("追蹤中"), Status.On) : (T("未偵測到人物"), Status.Problem);
        }

        static bool SeesPerson(FaceSession session) => session.Camera.FaceStats.Tracking(session.Now) ||
            (session.Camera.PoseEnabled && session.Camera.PoseStats.Tracking(session.Now));

        static (string, Status) MicState(MicInput voice)
        {
            if (voice == null) return (T("關閉"), Status.Off);
            switch (voice.State)
            {
                case VoiceState.Starting: return (T("啟動中"), Status.On);
                case VoiceState.Failed: return (T("中斷"), Status.Problem);
                case VoiceState.Live: return voice.Muted ? (T("靜音"), Status.Problem) : (T("開啟"), Status.On);
                default: return (T("關閉"), Status.Off);
            }
        }
    }
}
