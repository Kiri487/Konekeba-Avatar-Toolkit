using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        readonly List<Action<FaceSession>> diagnosticUpdates = new List<Action<FaceSession>>();
        VisualElement diagnosticBody;
        Label diagnosticHint;
        static readonly int[] Limits = { 0, 10, 15, 30 };
        static readonly string[] Poses = { "解除", "合掌", "分開", "交叉", "抬左手", "超出臂長" };
        static readonly C[] Signals = Enumerable.Range(1, FaceMotion.Size - 1).Select(i => (C)i)
            .Where(FaceMotion.Active).ToArray();

        void BuildDiagnostics(VisualElement page)
        {
            diagnosticUpdates.Clear();
            BuildReport(page);
            diagnosticHint = Text(page, "", "hint");
            diagnosticBody = Add(page, "settings");
            diagnosticBody.name = "diagnostics";
            diagnosticBody.AddToClassList("model-only");
            Text(diagnosticBody, T("狀態"), "heading");
            BuildLiveState(diagnosticBody);
            BuildPerformance(Group(diagnosticBody, T("效能與幀率"), true));
            BuildPoseDiagnostics(Group(diagnosticBody, T("姿態與關節")));
            Text(diagnosticBody, T("測試"), "heading");
            BuildSimulation(Group(diagnosticBody, T("模擬輸入與映射")));
            BuildBlink(Group(diagnosticBody, T("眨眼測試")));
            BuildIk(Group(diagnosticBody, T("手動 IK")));
            Text(diagnosticBody, T("錄製|診斷"), "heading");
            BuildArmStudy(Group(diagnosticBody, T("手臂錄製與重播")));
        }

        // What each tracker delivers. In daily use the status at the top is enough.
        void BuildLiveState(VisualElement page)
        {
            var summary = Add(page, "summary");
            summary.name = "live-state";
            // Two fixed lines. A wrapping container reports only its first line as its height.
            var upper = Add(summary, "pair");
            var face = Row(upper, T("臉部"));
            var pose = Row(upper, T("上半身"));
            var lower = Add(summary, "pair");
            var hands = Row(lower, T("手部"));
            var sides = Row(lower, T("左右手"));
            face.text = pose.text = hands.text = sides.text = "—";
            diagnosticUpdates.Add(s =>
            {
                var source = s.Camera;
                bool active = source.Active;
                face.text = active ? Rate(source.FaceStats, s.Now) : "—";
                pose.text = active && source.PoseEnabled ? Rate(source.PoseStats, s.Now) : "—";
                hands.text = active && source.HandsEnabled ? Rate(source.HandStats, s.Now) : "—";
                sides.text = active && source.HandsEnabled ?
                    F("左 {0}  右 {1}", Side(source.Hands.Left.State), Side(source.Hands.Right.State)) : "—";
            });
        }

        VisualElement armGuide;
        Label armTask, armPhase, armIndex;
        Button armStop;

        void BuildArmGuide(VisualElement shell)
        {
            // Stay above the scroll views, including when another tab is selected.
            armGuide = Add(shell,"arm-guide");
            armGuide.name = "arms-guide";
            var line = Add(armGuide,"row");
            armIndex = Text(line,"","arm-index");
            armPhase = Text(line,"","arm-phase");
            armStop = ActionButton(line,T("停止"),"arms-stop", () =>
            {
                if (Current && boundSession.Study.Busy) boundSession.Study.Stop();
                RefreshArmGuide();
            });
            armTask = Text(armGuide,"","arm-task");
        }

        void RefreshArmGuide()
        {
            var study = Current ? boundSession.Study : null;
            bool busy = study?.Busy == true;
            armGuide.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            armStop.SetEnabled(busy);
            if (!busy) return;
            armIndex.text = $"{study.Exercise+1}/5";
            armPhase.text = study.Status;
            armTask.text = study.Instruction;
        }

        void BuildArmStudy(Foldout group)
        {
            Text(group, T("完整追蹤並完成坐姿置中後開始。依控制台上方提示動作，每組倒數 3 秒、錄 10 秒。"), "description");
            Text(group, T("只存本機追蹤與骨骼數值，不含影音。停止時捨棄未完成的一組。"), "description");
            var state = Text(group, "", "mapping-state");
            var row = Add(group,"controls");
            var begin = ActionButton(row,T("錄製五組"),"arms-record", () =>
            {
                if (Current) boundSession.Study.Begin(boundSession,preview.Hands);
                RefreshArmGuide();
            });
            var contact = ActionButton(row,T("錄製接觸對照"),"contact-record", () =>
            {
                if (Current) boundSession.Study.Begin(boundSession,preview.Hands,ArmClips.Contact);
                RefreshArmGuide();
            });
            var palms = ActionButton(group,T("錄製合掌"),"palms-record", () =>
            {
                if (Current) boundSession.Study.Begin(boundSession,preview.Hands,ArmClips.Palms);
                RefreshArmGuide();
            });
            palms.tooltip = T("合掌五組：左右、上下、前後移動，快速開合，以及合掌後放下一隻手。");
            contact.tooltip = T("接觸對照另存鼻眼耳、嘴角、頭部旋轉及平滑參數。依提示靠近、保持、移開。懸停時朝鏡頭留出距離。");
            var files = Choice(group,T("錄製檔"),"arms-file");
            files.formatListItemCallback = ArmStudy.ClipLabel;
            files.formatSelectedValueCallback = ArmStudy.ClipLabel;
            var keep = new Toggle { text = T("手被擋住時保留位置校正"), name = "keep-offset" };
            keep.tooltip = T("供對照用。換模型或重新進入 Play 後恢復開啟。");
            keep.RegisterValueChangedCallback(e => { if (Current && preview.Hands != null) preview.Hands.KeepOffset = e.newValue; });
            group.Add(keep);
            string last = null;
            string error = null;
            void Scan()
            {
                error = null;
                try
                {
                    if (!Current) return;
                    var items = new List<string>(boundSession.Study.Files());
                    files.choices = items;
                    files.SetValueWithoutNotify(items.Count == 0 ? "" : items[0]);
                }
                catch (Exception) { error = T("無法列出錄製檔。"); }
            }
            row = Add(group,"controls");
            var play = ActionButton(row,T("重播"),"arms-play", () =>
            {
                if (Current) boundSession.Study.Play(boundSession,preview.Hands,files.value);
            });
            play.tooltip = T("停止攝影機後選檔重播。用目前模型與設定重新計算手臂，建議使用同一模型。");
            ActionButton(row,T("重新整理"),"arms-scan",Scan);
            ActionButton(row,T("資料夾"),"arms-folder", () =>
            {
                if (Current && System.IO.Directory.Exists(boundSession.Study.Folder))
                    UnityEditor.EditorUtility.RevealInFinder(boundSession.Study.Folder);
            });
            diagnosticUpdates.Add(s =>
            {
                var study = s.Study;
                string latest = study.Latest ?? "";
                if (latest != last) { last = latest; Scan(); }
                state.text = study.Busy ? "" : error ?? study.Status;
                keep.SetEnabled(preview.Hands != null);
                keep.SetValueWithoutNotify(preview.Hands?.KeepOffset == true);
                begin.SetEnabled(!study.Busy && ArmStudy.CanRecord(s,preview.Hands));
                contact.SetEnabled(begin.enabledSelf);
                palms.SetEnabled(begin.enabledSelf);
                files.SetEnabled(!study.Busy && files.choices.Count > 0);
                play.SetEnabled(!study.Busy && files.index >= 0 && preview.Hands != null &&
                    !preview.Hands.Manual && preview.Hands.Space?.Draft == null &&
                    !s.Camera.Active && (!s.Active || s.Webcam));
            });
        }

        void RefreshDiagnostics()
        {
            diagnosticBody.SetEnabled(Current);
            if (!Current)
            {
                diagnosticHint.text = T("載入角色後可測試。");
                return;
            }
            var s = boundSession;
            diagnosticHint.text = (s.Camera.Active ? T("攝影機取像中") : s.Active && !s.Webcam ? T("模擬輸入中") : T("攝影機已關閉")) +
                F("   ·   預覽 {0:0} FPS", preview.PreviewFps) +
                (preview.Hands?.Manual == true ? T("\n手動 IK 已接管雙手，解除後才能恢復追蹤。") : "");
            foreach (var update in diagnosticUpdates) update(s);
        }

        // Set bounds before callbacks are attached. Synchronizing a view never changes a value.
        static Slider DiagnosticSlider(VisualElement parent, string title, string id, float min, float max, Action<float> edit)
        {
            Text(parent, title, "key");
            var slider = new Slider(min, max) { name = id, showInputField = true };
            slider.RegisterValueChangedCallback(e =>
            {
                if (!float.IsNaN(e.newValue) && !float.IsInfinity(e.newValue)) edit(e.newValue);
            });
            parent.Add(slider);
            return slider;
        }

        void BuildIk(Foldout group)
        {
            var state = Text(group, "", "mapping-state");
            var body = Add(group, "ik");
            for (int i = 0; i < Poses.Length; i += 2)
            {
                var pair = Add(body, "controls");
                for (int j = i; j < i + 2; j++)
                {
                    var pose = (HandPose)j;
                    var button = ActionButton(pair, T(Poses[j]), "ik-" + pose, () =>
                    {
                        if (!Current || preview.Hands == null) return;
                        preview.Hands.Select(pose);
                        OnInspectorUpdate();
                    });
                    diagnosticUpdates.Add(s =>
                    {
                        var h = preview.Hands;
                        button.SetEnabled(!s.Study.Busy && (pose != HandPose.Reset || h?.Manual == true));
                        button.EnableInClassList("active-pose", h?.Manual == true && pose != HandPose.Reset && h.Pose == pose);
                    });
                }
            }
            var info = Text(body, "", "description");
            var gizmos = new Toggle { text = T("Scene 骨架輔助線"), name = "ik-gizmos" };
            body.Add(gizmos);
            gizmos.RegisterValueChangedCallback(e =>
            {
                if (Current && preview.Hands != null) preview.Hands.DebugDraw = e.newValue;
            });
            var palm = Group(body, T("掌心微調 · 僅本次預覽"));
            void Adjust(string title, string id, Func<HumanoidHands, float> get, Action<HumanoidHands, float> set)
            {
                var slider = DiagnosticSlider(palm, title + " (mm)", "ik-" + id, -10, 10, v =>
                {
                    if (Current && preview.Hands != null) set(preview.Hands, v);
                });
                diagnosticUpdates.Add(s => slider.SetValueWithoutNotify(preview.Hands == null ? 0 : get(preview.Hands)));
            }
            Adjust(T("左掌深度"), "left-depth", h => h.Left.DepthMm, (h,v) => h.Left.DepthMm = v);
            Adjust(T("右掌深度"), "right-depth", h => h.Right.DepthMm, (h,v) => h.Right.DepthMm = v);
            Adjust(T("左掌長度"), "left-length", h => h.Left.LengthMm, (h,v) => h.Left.LengthMm = v);
            Adjust(T("右掌長度"), "right-length", h => h.Right.LengthMm, (h,v) => h.Right.LengthMm = v);
            ActionButton(palm, T("清除掌心微調"), "ik-clear", () =>
            {
                if (!Current || preview.Hands == null) return;
                var h = preview.Hands;
                h.Left.DepthMm = h.Right.DepthMm = h.Left.LengthMm = h.Right.LengthMm = 0;
                RefreshDiagnostics();
            });
            diagnosticUpdates.Add(s =>
            {
                var h = preview.Hands;
                body.SetEnabled(h != null);
                gizmos.SetValueWithoutNotify(h?.DebugDraw == true);
                if (h == null)
                {
                    state.text = T("此模型不支援手動 IK。");
                    info.text = "";
                    return;
                }
                state.text = h.Manual ? T("手動控制中 · ") + (h.Pose == HandPose.Reset ? T("自訂目標") : T(Poses[(int)h.Pose])) :
                    (h.Tracking ? T("正在追蹤雙手。") : "") + T("選擇姿勢會接管手臂與手指。");
                string limit = h.Contact ? T("已接觸") : h.Left.Limited || h.Right.Limited ? T("受限") : "";
                info.text = F("掌距 {0:F1} mm   {1}\n左右誤差 {2:F1} / {3:F1} mm", h.Gap * 1000, limit, h.Left.Error * 1000, h.Right.Error * 1000) +
                    F("\n臂長／身高 {0:P0} · 指骨 {1} / {2}", h.Left.Reach / h.Height, h.Left.Fingers.BoneCount, h.Right.Fingers.BoneCount);
            });
        }

        bool Simulating => Current && boundSession.Active && !boundSession.Webcam;

        void BuildSimulation(Foldout group)
        {
            var run = ActionButton(group, T("開始模擬"), "simulate", () =>
            {
                if (!Current || boundSession.Camera.Active || boundSession.Calibrating) return;
                if (Simulating) preview.ToggleFace(false);
                else
                {
                    preview.ToggleFace(true);
                    if (boundSession.Webcam) boundSession.SelectSource(false);
                    boundSession.Demo = true;
                    boundSession.TestValue = 0;
                    boundSession.SimulateLoss = false;
                }
                OnInspectorUpdate();
            });
            var neutral = ActionButton(group, T("模擬姿勢歸零"), "sim-neutral", () =>
            {
                if (!Simulating || boundSession.Calibrating) return;
                boundSession.Reset();
                OnInspectorUpdate();
            });
            var demo = new Toggle { text = T("循環表情與頭部"), name = "sim-demo" };
            var loss = new Toggle { text = T("模擬失聯"), name = "sim-loss" };
            group.Add(demo);
            group.Add(loss);
            demo.RegisterValueChangedCallback(e =>
            {
                if (!Simulating) return;
                boundSession.Demo = e.newValue;
                RefreshDiagnostics();
            });
            loss.RegisterValueChangedCallback(e => { if (Simulating) boundSession.SimulateLoss = e.newValue; });
            var signal = Choice(group, T("輸入"), "sim-signal");
            signal.choices = Signals.Select(c => c.ToString()).ToList();
            signal.RegisterValueChangedCallback(e =>
            {
                if (!Current || signal.index < 0) return;
                boundSession.Selected = Signals[signal.index];
                boundSession.TestValue = 0;
                RefreshDiagnostics();
            });
            var test = DiagnosticSlider(group, T("單一通道測試值"), "sim-value", 0, 1, v =>
            {
                if (Simulating && !boundSession.Demo) boundSession.TestValue = v;
            });
            var mapping = Text(group, "", "description");
            mapping.name = "sim-mapping";
            var head = Text(group, "", "mapping-state");
            var all = Group(group, T("全部輸出與映射"));
            var summary = Text(all, "", "description");
            summary.name = "mapping-summary";
            diagnosticUpdates.Add(s =>
            {
                neutral.SetEnabled(Simulating && !s.Calibrating);
                run.SetEnabled(!s.Camera.Active && !s.Calibrating);
                run.text = s.Camera.Active ? T("請先停止攝影機") : Simulating ? T("結束模擬") : T("開始模擬");
                demo.SetEnabled(Simulating);
                loss.SetEnabled(Simulating);
                demo.SetValueWithoutNotify(Simulating && s.Demo);
                loss.SetValueWithoutNotify(Simulating && s.SimulateLoss);
                signal.SetValueWithoutNotify(s.Selected.ToString());
                test.SetEnabled(Simulating && !s.Demo && !s.Calibrating);
                bool angle = (int)s.Selected >= FaceMotion.Angles;
                if (angle != (test.lowValue < 0))
                {
                    // Changing bounds can emit a clamped value from the previous channel.
                    test.SetValueWithoutNotify(0);
                    test.lowValue = angle ? -70 : 0;
                    test.highValue = angle ? 70 : 1;
                }
                test.SetValueWithoutNotify(s.TestValue);
                if (!group.value) return;
                var m = s.Motion;
                var map = s.Rig.Map;
                var target = m.SourceFor(s.Selected);
                int i = (int)target;
                string path = angle ? T("頭頸角度 (°)") : MappingState(map.Labels[i]);
                mapping.text = F("輸入 {0:F2} → {1}\n目標 {2:F2} · 輸出 {3:F2}\n", m.Raw[(int)s.Selected], target, m.Target[i], m.Output[i]) +
                    (m.Profile.rules[i].enabled ? path : T("通道已停用")) +
                    (map.Has(target) ? F(" · 套用 {0:F2}", map.Applied[i]) : "") + F("\n形變映射 {0} 個通道", map.Mapped);
                head.text = HeadReadout(s);
                if (!all.value) return;
                var lines = new System.Text.StringBuilder();
                foreach (var channel in Signals)
                {
                    int index = (int)channel;
                    string label = index >= FaceMotion.Angles ? T("頭頸角度 (°)") : MappingState(map.Labels[index]);
                    lines.AppendLine($"{channel}  {m.Output[index]:F2}");
                    lines.AppendLine(m.Profile.rules[index].enabled ? label : T("已停用"));
                }
                summary.text = lines.ToString();
            });
        }

        static string HeadReadout(FaceSession s)
        {
            var m = s.Motion;
            float Center(C c) => m.Raw[(int)c] - m.Calibration.neutral[(int)c];
            string Angles(float[] v) => $"{v[(int)C.Pitch]:F1} / {v[(int)C.Yaw]:F1} / {v[(int)C.Roll]:F1}";
            string Eye(int side)
            {
                string Pair(float[] values, int index)
                {
                    float x = (values[(int)C.EyeLookInLeft + index] - values[(int)C.EyeLookOutLeft + index]) * (index == 0 ? 1 : -1);
                    float y = values[(int)C.EyeLookUpLeft + index] - values[(int)C.EyeLookDownLeft + index];
                    return $"{x:F2} / {y:F2}";
                }
                return Pair(m.Raw, m.MirrorMotion ? 1 - side : side) + " → " + Pair(m.Output, side);
            }
            return $"{m.State} · {s.Rate:F1} FPS · {s.Latency:F0} ms" +
                (m.State == FaceState.Live ? "" : T("\n目前無有效新輸入")) +
                F("\n頭部 · 俯仰／轉頭／歪頭 (°)\n原始 {0}\n置中 {1:F1} / {2:F1} / {3:F1}", Angles(m.Raw), Center(C.Pitch), Center(C.Yaw), Center(C.Roll)) +
                F("\n目標 {0}\n實際 {1}\n視線 · 水平／垂直\n左 {2}\n右 {3}", Angles(m.Target), Rotation(s.Rig.Head.Actual), Eye(0), Eye(1));
        }

        static string Rotation(Quaternion value)
        {
            var a = value.eulerAngles;
            return $"{Mathf.DeltaAngle(0,a.x):F1} / {Mathf.DeltaAngle(0,a.y):F1} / {Mathf.DeltaAngle(0,a.z):F1}";
        }

        void BuildBlink(Foldout group)
        {
            Text(group, T("停止追蹤及模擬後，可獨立測試眨眼。"), "description");
            var auto = new Toggle { text = T("自動眨眼"), name = "blink-auto" };
            group.Add(auto);
            auto.RegisterValueChangedCallback(e =>
            {
                if (!Current || boundSession.Active) return;
                preview.ResetExpression();
                preview.SetAuto(e.newValue);
            });
            var left = DiagnosticSlider(group, T("左眼"), "blink-left", 0, 1, v =>
            {
                if (Current && !boundSession.Active) preview.Manual(v, preview.Right);
            });
            var right = DiagnosticSlider(group, T("右眼"), "blink-right", 0, 1, v =>
            {
                if (Current && !boundSession.Active) preview.Manual(preview.Left, v);
            });
            var both = ActionButton(group, T("雙眼閉合"), "blink-both", () =>
            {
                if (Current && !boundSession.Active) preview.Manual(1, 1);
            });
            var reset = ActionButton(group, T("重設眨眼"), "blink-reset", () =>
            {
                if (Current && !boundSession.Active) preview.ResetExpression();
            });
            var exit = ActionButton(group, T("退出臉部控制"), "exit-face", () =>
            {
                if (Current && !boundSession.Camera.Active) preview.ToggleFace(false);
                OnInspectorUpdate();
            });
            diagnosticUpdates.Add(s =>
            {
                exit.SetEnabled(s.Active && !s.Camera.Active);
                auto.SetEnabled(!s.Active && preview.HasBothBlink);
                auto.SetValueWithoutNotify(preview.Automatic);
                left.SetEnabled(!s.Active && preview.HasLeftBlink);
                right.SetEnabled(!s.Active && preview.HasRightBlink);
                left.SetValueWithoutNotify(preview.Left);
                right.SetValueWithoutNotify(preview.Right);
                both.SetEnabled(!s.Active && preview.HasBothBlink);
                reset.SetEnabled(!s.Active);
            });
        }
    }
}
