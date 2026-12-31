using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        readonly List<Action<FaceSession>> syncSettings = new List<Action<FaceSession>>();
        // Those that need no model, so they can show what was saved.
        readonly List<Action<FaceSession>> syncSaved = new List<Action<FaceSession>>();
        // What depends on the loaded model, on several pages.
        readonly List<VisualElement> settingsBodies = new List<VisualElement>();
        readonly List<Button> sectionResets = new List<Button>();
        bool liveMotionOpen;

        void BuildSettings(VisualElement page)
        {
            BuildLanguage(page);
            BuildExtras(page);
            var links = Add(page, "page-links");
            links.name = "settings-links";
            ActionButton(links, T("診斷工具"), "diagnostics-open", () => Select(DiagnosticsPage)).tooltip =
                T("錄製、重播、模擬輸入與效能數據。");
            ActionButton(links, T("關於"), "about-open", () => Select(AboutPage));
            BuildSetupCheck(page, links);
        }

        VisualElement SettingsBody(VisualElement parent)
        {
            var body = Add(parent, "settings");
            settingsBodies.Add(body);
            return body;
        }

        // How the head, the arms and the hands follow the camera, above the poses.
        void BuildLiveMotion(VisualElement page)
        {
            var fold = Group(page, T("即時動作"), liveMotionOpen);
            fold.name = "live-motion";
            Explain(fold, T("調整追蹤時頭部與手臂的動作。頭部依角色保存，手臂與手依模型保存。"));
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) liveMotionOpen = e.newValue; });
            Await(fold);
            var body = SettingsBody(fold);
            body.AddToClassList("model-only");
            var defaults = new FaceProfile();
            BuildHead(body, defaults);
            BuildArms(body, defaults.arms);
            BuildSurface(body, defaults.surface);
        }

        void BuildHead(VisualElement body, FaceProfile defaults)
        {
            string name = T("頭部與視線");
            var head = Add(body, "live-part");
            // Right below the title of the fold, so without a line above.
            head.AddToClassList("first");
            Text(head, name, "part");
            foreach (var axis in new[] { C.Yaw, C.Pitch, C.Roll })
            {
                int i = (int)axis;
                string title = axis == C.Pitch ? T("點頭幅度") : axis == C.Yaw ? T("左右轉頭幅度") : T("歪頭幅度");
                Number(head, F("{0}（%）", title), axis + "-gain", 4, defaults.rules[i].gain,
                    s => s.Motion.Profile.rules[i].gain, (s,v) => s.Motion.Profile.rules[i].gain = v, scale: UnitSlider.Percent);
            }
            Switch(head, T("追蹤視線"), "gaze", s => s.Motion.Profile.gazeEnabled, (s,v) => s.Motion.Profile.gazeEnabled = v, defaults.gazeEnabled);
            ResetGroup(head, head, name, ModelSection.HeadAndGaze);
        }

        void BuildArms(VisualElement body, ArmSettings defaults)
        {
            string name = T("手臂");
            var arms = Add(body, "live-part");
            Text(arms, name, "part");
            ArmSettings Arm(FaceSession s) => s.Motion.Profile.arms;
            Number(arms, F("{0}（ms）", T("動作平滑")), "arm-smooth", .5f, defaults.smooth, s => Arm(s).smooth, (s,v) => Arm(s).smooth = v, scale: UnitSlider.Milliseconds);
            Number(arms, F("{0}（ms）", T("放下時間")), "arm-fade", 3, defaults.fade, s => Arm(s).fade, (s,v) => Arm(s).fade = v, .1f, UnitSlider.Milliseconds);
            ResetGroup(arms, arms, name, ModelSection.Arms);
        }

        void BuildSurface(VisualElement parent, SurfaceAdjust defaults)
        {
            string name = T("手部位置微調");
            var group = Add(parent, "live-part");
            Text(group, name, "part");
            Text(group, T("修正手碰觸臉部與肩膀的位置。正值往上或往外。"), "description");
            var info = Text(group, "", "mapping-state");
            var body = new VisualElement();
            group.Add(body);
            SurfaceAdjust Map(FaceSession s) => s.Motion.Profile.surface;
            Number(body, F("{0}（%）", T("臉頰左右")), "cheek-spread", 1.5f, defaults.cheekSpread, s => Map(s).cheekSpread, (s,v) => Map(s).cheekSpread = v, .5f, UnitSlider.Percent);
            Number(body, F("{0}（%）", T("臉部上下")), "face-lift", .3f, defaults.faceLift, s => Map(s).faceLift, (s,v) => Map(s).faceLift = v, -.3f, UnitSlider.Percent);
            Number(body, F("{0}（%）", T("肩膀內外")), "shoulder-spread", .3f, defaults.shoulderSpread, s => Map(s).shoulderSpread, (s,v) => Map(s).shoulderSpread = v, -.3f, UnitSlider.Percent);
            Number(body, F("{0}（%）", T("肩膀上下")), "shoulder-lift", .3f, defaults.shoulderLift, s => Map(s).shoulderLift, (s,v) => Map(s).shoulderLift = v, -.3f, UnitSlider.Percent);
            ResetGroup(group, body, name, ModelSection.Surface);
            syncSettings.Add(s =>
            {
                var map = preview.Hands?.Surface;
                bool face = map?.FaceReady == true, shoulders = map != null && map.ShoulderReady(true) && map.ShoulderReady(false);
                body.SetEnabled(face || shoulders);
                info.text = face && shoulders && map.PalmsReady ? "" :
                    F("模型表面　臉 {0}　肩膀 {1}　手掌 {2}", (face ? T("可用") : T("未找到")), (shoulders ? T("可用") : T("未找到")), (map?.PalmsReady == true ? T("可用") : T("未找到")));
            });
        }

        void ConfirmSettings(string prompt, Action<FaceSession> apply)
        {
            if (!Current) return;
            var session = boundSession;
            Ask(prompt, T("恢復預設"), () =>
            {
                if (Current && boundSession == session) apply(session);
                RefreshSettings();
            });
        }

        // Small, beside the title, and only there while something in the section was changed.
        void ResetGroup(VisualElement host, VisualElement body, string name, ModelSection section)
        {
            ResetButton(host, "reset-" + section, () => body.Q(className: "changed") != null, () =>
                ConfirmSettings(F("將「{0}」恢復預設？\n目前的設定會被取代。", name), s => s.ResetSection(section)));
        }

        void ResetButton(VisualElement host, string id, Func<bool> changed, Action run)
        {
            var reset = TitleButton(host, T("恢復預設"), id, run);
            Display(reset, false);
            sectionResets.Add(reset);
            syncSettings.Add(s => Display(reset, (host as Foldout)?.value != false && changed()));
        }

        Toggle Switch(VisualElement parent, string title, string id, Func<FaceSession,bool> read, Action<FaceSession,bool> write, bool? initial = null)
        {
            var toggle = TickBox(parent, title, id, on => { if (Current) write(boundSession, on); });
            syncSettings.Add(s =>
            {
                toggle.SetValueWithoutNotify(read(s));
                toggle.EnableInClassList("changed", initial.HasValue && read(s) != initial);
            });
            return toggle;
        }

        void Number(VisualElement parent, string title, string id, float max, float initial,
            Func<FaceSession,float> read, Action<FaceSession,float> write, float min = 0, float scale = 1)
        {
            var slider = new UnitSlider(title, id, min, max, value => { if (Current) write(boundSession, value); }, scale);
            parent.Add(slider);
            syncSettings.Add(s =>
            {
                float value = read(s);
                slider.Show(value);
                slider.EnableInClassList("changed", Mathf.Abs(value - initial) > .0005f);
            });
        }

        void RefreshSettings()
        {
            var s = boundSession;
            foreach (var body in settingsBodies) body.SetEnabled(Current);
            if (!Current)
            {
                // Nothing of the last model stays.
                foreach (var reset in sectionResets) Display(reset, false);
                if (!Dressing) foreach (var sync in syncSaved) sync(null);
                foreach (var body in settingsBodies)
                    body.Query<Label>(className: "mapping-state").ForEach(note => Display(note, false));
                return;
            }
            foreach (var sync in syncSettings) sync(s);
            // An empty note would leave a gap.
            foreach (var body in settingsBodies)
                body.Query<Label>(className: "mapping-state").ForEach(note => Display(note, !string.IsNullOrEmpty(note.text)));
        }

        // Only when something is wrong. Saving by itself needs no words.
        string SaveProblem()
        {
            var s = boundSession;
            if (!Current) return "";
            return !s.CanSaveModel ? T("\n模型沒有識別碼，調整無法保存。") :
                preview.ChangeSaveFailed || Unread(s.ModelMessage) ? "\n" + ModelResult(s.ModelMessage) : "";
        }

        static string MappingState(Mapping mapping)
        {
            switch (mapping.State)
            {
                case MapState.Unsupported: return T("無自動配對，可手動指定。");
                case MapState.SwitchedOff: return T("未對應");
                case MapState.Missing: return T("未找到指定的形狀");
                case MapState.Ambiguous: return T("有多個相符，請手動指定。");
                case MapState.Duplicate: return T("對應重複，已停用。");
                case MapState.Animator: return T("由 Animator 控制，已鎖定。");
                case MapState.NoTravel: return T("形狀未啟用或無法調整。");
                case MapState.EyeBone: return T("眼球骨骼");
                case MapState.BothOnly: return T("僅支援雙眼同時閉合");
                case MapState.JawOnly: return T("自動配對");
                case MapState.Shape: return mapping.ToString();
                default: return "";
            }
        }

        static bool Unread(string message) => message == "Newer version - kept current" ||
            message == "Read failed - kept current";

        static string ModelResult(string message) => message.StartsWith("Newer version") ? T("設定檔版本較新，調整無法保存。") :
            message.StartsWith("Read failed") ? T("設定檔讀取失敗，目前使用預設值。") : T("保存失敗，請檢查本機設定檔。");
    }
}
