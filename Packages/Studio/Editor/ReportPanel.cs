using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Studio.Validation
{
    // What helps to find a fault, for the user to read before passing it on. Nothing is sent.
    public sealed partial class StudioWindow
    {
        // As it was when asked for. Stays after Play ends, since that is often when it is needed.
        string report;
        VisualElement reportPanel;
        Label reportText;

        void BuildReport(VisualElement page)
        {
            var row = Add(page, "controls");
            row.name = "diagnostics-top";
            ActionButton(row, T("← 回到設定"), "diagnostics-back", () => Select(SettingsPage));
            ActionButton(row, T("產生診斷資訊"), "report-make", () => ShowReport(Report())).tooltip = T("回報問題時使用，內容可先確認再複製。");
            reportPanel = Add(page, "report");
            reportPanel.name = "report";
            Text(reportPanel, T("以下是全部內容。不含角色、裝置名稱與檔案路徑，不會自動傳送。"), "description");
            reportText = Text(reportPanel, "", "report-text");
            reportText.name = "report-text";
            reportText.enableRichText = false;
            ((ITextSelection)reportText).isSelectable = true;
            var actions = Add(reportPanel, "controls");
            Button copy = null;
            copy = ActionButton(actions, T("複製"), "report-copy", () =>
            {
                EditorGUIUtility.systemCopyBuffer = report;
                copy.text = T("已複製");
                copy.schedule.Execute(() => copy.text = T("複製")).StartingIn(1500);
            });
            ActionButton(actions, T("關閉|視窗"), "report-close", () => ShowReport(null));
            ShowReport(report);
        }

        void ShowReport(string text)
        {
            report = text;
            reportText.text = text ?? "";
            // Unity turns nothing into an empty text when it loads the scripts again.
            Display(reportPanel, !string.IsNullOrEmpty(text));
        }

        // In English whatever the language, so that every report reads the same.
        // Only fixed words and numbers: no names of characters, outfits, devices or files.
        public string Report()
        {
            var lines = new List<string>
            {
                $"Konekeba {PackageInfo.FindForAssembly(typeof(StudioWindow).Assembly)?.version ?? "?"} · Unity {Application.unityVersion}",
                SystemInfo.operatingSystem,
                $"CPU: {SystemInfo.processorType.Trim()}",
                $"GPU: {SystemInfo.graphicsDeviceName} · {SystemInfo.graphicsDeviceType}",
                $"Memory: {SystemInfo.systemMemorySize / 1024f:0} GB",
                string.Join(" · ", StudioSetup.Extras.Select(e => e.Name + ": " + (e.Installed ?
                    PackageInfo.FindForAssetPath("Packages/" + e.Id).version : e.Foreign ? "in the project" : "not installed"))),
                $"Programs: {(StudioSetup.Problem == null ? "ok" : "problem")} · Output available: {YesNo(AvatarOutput.Available)}",
                ""
            };
            var daily = Daily;
            var session = Dressing ? preview.TrackingFace : null;
            lines.Add("State: " + (!Dressing ? EditorApplication.isPlaying ? "no preview in this scene" : "not started" :
                preview.Loading ? "loading" : preview.NeedsModel ? "no character" : session == null ? "character not loaded" :
                $"running, preview {preview.PreviewFps:0} FPS") + (Dressing && preview.LoadFailed && !preview.NeedsModel ? ", last load failed" : ""));
            lines.Add($"Settings: {daily.mode}, " + (daily.deviceDefaults ? "camera defaults" :
                new[] { "640x480", "1280x720", "1920x1080" }[daily.resolution] + (daily.frameRate == 1 ? " 60 FPS" : " 30 FPS")) + $", mouth {daily.mouth}");
            if (session != null)
            {
                var c = session.Camera;
                lines.Add($"Camera: {c.Status.Replace("Camera ", "")}" + (c.Active ? $", {c.Size}, {c.Fps:0.0} FPS, dropped {c.CaptureDrops} + {c.Drops}" : ""));
                string Tracker(TrackerStats t, bool on) => !c.Active || !on ? "off" :
                    $"{(t.Error != null ? "error" : !t.Ready ? "loading" : t.Tracking(session.Now) ? "tracking" : "not detected")}, " +
                    $"{t.Fps:0.0} FPS, {t.InferenceMs:0.0} ms, delay {t.DelayMs:0} ms, dropped {t.Dropped}, skipped {t.Skipped}" +
                    (t.Error != null ? ", " + t.Error : "");
                lines.Add("Face: " + Tracker(c.FaceStats, true));
                lines.Add("Body: " + Tracker(c.PoseStats, c.PoseEnabled) + (session.Torso.Calibrated ? ", centered" : ""));
                lines.Add("Hands: " + Tracker(c.HandStats, c.HandsEnabled) + (c.Active && c.HandsEnabled ? $", left {c.Hands.Left.State}, right {c.Hands.Right.State}" : ""));
                lines.Add($"Model: {session.Rig.Map.Mapped} face channels, arms {YesNo(preview.Hands != null)}");
            }
            if (Dressing)
            {
                var voice = preview.Voice;
                lines.Add($"Microphone: {voice.State}{(voice.Muted ? ", silent" : "")}, vowels {(voice.Vowels.Profile != null ? "calibrated" : "not calibrated")}");
                lines.Add("Output: " + (!preview.Outputting ? "off" : "on" + (preview.OutputHidden ? ", character hidden" : "") + (OutputWindowOpen() ? "" : ", window closed")));
                if (preview.PreferencesNotSaved || preview.ChangeSaveFailed || preview.MotionsNotSaved) lines.Add("Saving: failed");
            }
            return string.Join("\n", lines);
        }

        static string YesNo(bool value) => value ? "yes" : "no";
    }
}
