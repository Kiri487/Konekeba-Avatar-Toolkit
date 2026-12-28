using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        static readonly string[] Joints = { "左肩", "右肩", "左肘", "右肘", "左腕", "右腕", "左髖", "右髖" };
        static readonly int[] Edges = { 0,1, 0,2, 2,4, 1,3, 3,5, 0,6, 1,7, 6,7 };

        void BuildPerformance(Foldout group)
        {
            var input = Text(group, "", "description");
            diagnosticUpdates.Add(s =>
            {
                var c = s.Camera;
                input.text = c.Active ? F("取像 {0} · {1:F1} FPS\n擷取丟幀 {2} · 排程丟幀 {3}", c.Size, c.Fps, c.CaptureDrops, c.Drops) :
                    T("攝影機已關閉。可預先設定各路 FPS 上限。");
            });

            void Tracker(string title, string id, Func<FaceCamera, TrackerStats> stats,
                Func<FaceCamera, int> limit, Action<FaceCamera, int> set, Func<FaceCamera, bool> enabled)
            {
                Text(group, title, "heading");
                var picker = Choice(group, T("上限"), "limit-" + id);
                picker.choices = new List<string> { T("自動"), "10 FPS", "15 FPS", "30 FPS" };
                picker.RegisterValueChangedCallback(e =>
                {
                    if (Current && picker.index >= 0) set(boundSession.Camera, Limits[picker.index]);
                });
                var output = Text(group, "", "mapping-state");
                output.name = "stats-" + id;
                diagnosticUpdates.Add(s =>
                {
                    var c = s.Camera;
                    picker.SetValueWithoutNotify(picker.choices[Mathf.Max(0, Array.IndexOf(Limits, limit(c)))]);
                    var t = stats(c);
                    output.text = !c.Active || !enabled(c) ? T("已關閉") :
                        F("{0}   {1:0.#} FPS\n推論 {2:F1} ms · 延遲 {3:F0} ms\n", State(t, s.Now), t.Fps, t.InferenceMs, t.DelayMs) +
                        F("序號 {0} · 丟幀 {1} · 跳過 {2}", t.Sequence, t.Dropped, t.Skipped) +
                        (t.Error != null ? "\n" + t.Error : "");
                });
            }
            Tracker(T("臉部"), "face", c => c.FaceStats, c => c.FaceLimit, (c,v) => c.FaceLimit = v, c => true);
            Tracker(T("上半身"), "pose", c => c.PoseStats, c => c.PoseLimit, (c,v) => c.PoseLimit = v, c => c.PoseEnabled);
            Tracker(T("手部"), "hand", c => c.HandStats, c => c.HandLimit, (c,v) => c.HandLimit = v, c => c.HandsEnabled);
        }

        void BuildPoseDiagnostics(Foldout group)
        {
            var torso = Text(group, "", "description");
            var arms = Text(group, "", "mapping-state");
            var wire = new VisualElement { name = "skeleton" };
            var mirrorPose = new Toggle { text = T("只鏡像骨架預覽"), name = "mirror-wire" };
            group.Add(wire);
            group.Add(mirrorPose);
            wire.generateVisualContent += context =>
            {
                if (!Current) return;
                var camera = boundSession.Camera;
                if (!camera.Active || !camera.PoseEnabled) return;
                DrawSkeleton(context.painter2D, camera, wire.contentRect, boundSession.Now, mirrorPose.value);
            };
            Text(group, T("關節 · 可見度／存在度"), "heading");
            var scores = new Label[Joints.Length];
            for (int i = 0; i < scores.Length; i++) scores[i] = Row(group, T(Joints[i]));

            diagnosticUpdates.Add(s =>
            {
                if (!group.value) return;
                var c = s.Camera;
                var t = s.Torso;
                bool live = c.Active && c.PoseEnabled;
                string Angles(TorsoAngles v) => $"{v.Pitch:F1} / {v.Yaw:F1} / {v.Roll:F1}";
                var u = t.Upper.Output;
                torso.text = !live ? T("姿態追蹤已關閉。此處僅顯示骨架。") :
                    F("軀幹 · 俯仰／轉身／側傾 (°)\n原始 {0}\n置中 {1}", Angles(t.Raw), Angles(t.Center)) +
                    F("\n目標 {0}\n輸出 {1}\n實際 {2}", Angles(t.Target), Angles(t.Output), Rotation(s.Rig.Head.Inherited)) +
                    F("\n抬肩 {0:F1}° / {1:F1}°\n位移 {2:F2} / {3:F2} 肩寬", u.Left, u.Right, u.X, u.Y);
                var h = preview.Hands;
                arms.text = h?.Tracking == true ? F("左 {0}\n右 {1}", ArmReadout(h.Left), ArmReadout(h.Right)) :
                    h?.Manual == true ? T("手動 IK 控制中") : T("手臂未追蹤");
                if (live && c.HandsEnabled) arms.text += F("\n手部輸入 · 左 {0}／右 {1}", Side(c.Hands.Left.State), Side(c.Hands.Right.State));
                var now = s.Now;
                wire.MarkDirtyRepaint();
                for (int i = 0; i < scores.Length; i++)
                {
                    var joint = (BodyJoint)i;
                    var p = c.Pose.Image(joint);
                    bool valid = live && c.Pose.Valid(joint, now);
                    var state = valid ? T("有效") : T("不足");
                    scores[i].text = live && c.Pose.Fresh(now) ? $"{state}   {p.Visibility:F2} / {p.Presence:F2}" : "—";
                    scores[i].EnableInClassList("live", valid);
                }
            });
        }

        static readonly string[] ArmStates = { "放下", "追蹤中", "推估", "保持", "返回" };

        static string ArmReadout(HumanoidHands.Arm arm)
        {
            float reach = Vector3.Distance(arm.WristTarget, arm.Upper.position) / arm.Reach;
            float error = Vector3.Distance(arm.WristTarget, arm.Hand.position) * 1000;
            return $"{T(ArmStates[(int)arm.Motion.State])} · {reach:P0} · {error:F0} mm" + (arm.Limited ? T(" 受限") : "");
        }

        static void DrawSkeleton(Painter2D painter, FaceCamera camera, Rect rect, double now, bool flip)
        {
            var pose = camera.Pose;
            if (!pose.Fresh(now)) return;
            float width = Mathf.Min(rect.width, rect.height * camera.Aspect);
            float height = width / camera.Aspect;
            Vector2 Point(BodyJoint joint)
            {
                var p = pose.Image(joint);
                return rect.center + new Vector2((flip ? .5f - p.X : p.X - .5f) * width, (p.Y - .5f) * height);
            }
            painter.strokeColor = new Color(.56f, .77f, 1f);
            painter.lineWidth = 2;
            painter.BeginPath();
            for (int i = 0; i < Edges.Length; i += 2)
            {
                var a = (BodyJoint)Edges[i];
                var b = (BodyJoint)Edges[i + 1];
                if (!pose.Valid(a, now) || !pose.Valid(b, now)) continue;
                painter.MoveTo(Point(a));
                painter.LineTo(Point(b));
            }
            painter.Stroke();
        }
    }
}
