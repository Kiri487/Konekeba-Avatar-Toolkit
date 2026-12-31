using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEngine.UIElements;
#endif

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator DiagnosticsAndGameViewOperateOnTheCurrentPreviewOnly()
        {
            var original = AvatarPreview.OpenPrefab;
            string dir = Path.Combine(Path.GetTempPath(), "StudioView-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic diagnostics");
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            var host = new GameObject("Isolated preview");
            host.SetActive(false);
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source);
                var body = host.AddComponent<Camera>();
                body.orthographic = true;
                var preview = host.AddComponent<DailyTestPreview>();
                var inset = preview.Face = new GameObject("Detail").AddComponent<Camera>();
                inset.transform.SetParent(host.transform);
                inset.orthographic = true;
                preview.Store = new FaceStore(dir);
                host.SetActive(true);
                yield return null;
                yield return null;
                var s = preview.TrackingFace;
                Assert.NotNull(s, preview.Status);
                // Older scenes still contain the removed close-up camera.
                Assert.False(inset.enabled);
                var projected = new Rect();
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) - .5f, ((i >> 1) & 1) - .5f, ((i >> 2) & 1) - .5f);
                    Vector3 p = body.WorldToScreenPoint(corner);
                    Assert.Greater(p.z, 0);
                    Assert.That(p.x, Is.InRange(0f, (float)Screen.width));
                    Assert.That(p.y, Is.InRange(0f, (float)Screen.height));
                    if (i == 0) projected = new Rect(p.x, p.y, 0, 0);
                    projected = Rect.MinMaxRect(Mathf.Min(projected.xMin, p.x), Mathf.Min(projected.yMin, p.y),
                        Mathf.Max(projected.xMax, p.x), Mathf.Max(projected.yMax, p.y));
                }
                Assert.AreEqual(Screen.width * .5f, projected.center.x, .5f);
                var startPosition = body.transform.position;
                var facing = body.transform.rotation;
                float initialSize = body.orthographicSize;
                preview.Mouse(EventType.ScrollWheel, 0, wheel: -3);
                preview.Mouse(EventType.MouseDown, 0);
                preview.Mouse(EventType.MouseDrag, 0, 80);
                preview.Mouse(EventType.MouseUp, 0, 80);
                yield return null;
                Assert.Less(body.orthographicSize, initialSize);
                Assert.Greater(Quaternion.Angle(facing, body.transform.rotation), 10);
                var beforePan = body.transform.position;
                preview.Mouse(EventType.MouseDown, 2);
                preview.Mouse(EventType.MouseDrag, 2, 40);
                preview.Mouse(EventType.MouseUp, 2, 40);
                yield return null;
                Assert.Greater(Vector3.Distance(beforePan, body.transform.position), .001f);
                for (int click = 0; click < 2; click++)
                {
                    preview.Mouse(EventType.MouseDown, 2);
                    preview.Mouse(EventType.MouseUp, 2);
                }
                yield return null;
                Assert.AreEqual(initialSize, body.orthographicSize);
                Assert.Less(Vector3.Distance(startPosition, body.transform.position), .0001f);
                Assert.Less(Quaternion.Angle(facing, body.transform.rotation), .1f);
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(
                    Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                var root = window.rootVisualElement;
                void Click(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                double end = Time.realtimeSinceStartupAsDouble + 4;
                while (root.Q<Button>("reload-model")?.enabledInHierarchy != true &&
                    Time.realtimeSinceStartupAsDouble < end) yield return null;
                Click("tab-2");
                Click("diagnostics-open");
                Assert.True(root.Q("tab-2").ClassListContains("selected"));
                root.Q("page-3").Query<Foldout>().ForEach(f => f.value = true);
                foreach (HandPose pose in new[] { HandPose.Together, HandPose.Apart, HandPose.Cross, HandPose.Raise, HandPose.Far })
                {
                    Click("ik-" + pose);
                    Assert.True(preview.Hands.Manual);
                    Assert.AreEqual(pose, preview.Hands.Pose);
                    Assert.True(root.Q<Button>("ik-" + pose).ClassListContains("active-pose"));
                }
                root.Q<Slider>("ik-left-depth").value = 6;
                Assert.AreEqual(6, preview.Hands.Left.DepthMm);
                Click("ik-clear");
                Assert.Zero(preview.Hands.Left.DepthMm);
                Click("ik-Reset");
                Assert.False(preview.Hands.Manual);
                Assert.False(root.Q<Button>("ik-Reset").enabledInHierarchy);
                Click("simulate");
                Assert.True(s.Active && !s.Webcam && s.Demo);
                root.Q<Toggle>("sim-demo").value = false;
                root.Q<DropdownField>("sim-signal").value = "Yaw";
                root.Q<Slider>("sim-value").value = -25;
                Assert.AreEqual(-25, s.TestValue);
                end = Time.realtimeSinceStartupAsDouble + 2;
                while (s.Motion.Raw[(int)FaceChannel.Yaw] != -25 && Time.realtimeSinceStartupAsDouble < end)
                    yield return null;
                Assert.AreEqual(-25, s.Motion.Raw[(int)FaceChannel.Yaw]);
                root.Q<Slider>("sim-value").value = 35;
                root.Q<DropdownField>("sim-signal").value = "EyeBlinkLeft";
                Assert.Zero(s.TestValue);
                root.Q<Slider>("sim-value").value = .8f;
                Assert.AreEqual(.8f, s.TestValue, .001f);
                StringAssert.Contains("EyeBlinkRight", root.Q<Label>("sim-mapping").text);
                root.Q<Toggle>("sim-loss").value = true;
                Assert.True(s.SimulateLoss);
                Click("sim-neutral");
                Assert.True(s.Active && !s.Webcam && !s.Camera.Active);
                Assert.False(s.Demo || s.SimulateLoss);
                Assert.Zero(s.TestValue);
                StringAssert.Contains("EyeBlinkRight", root.Q<Label>("mapping-summary").text);
                Click("simulate");
                Assert.False(s.Active || s.Camera.Active);
                foreach (string id in new[] { "limit-face", "limit-pose", "limit-hand" })
                    root.Q<DropdownField>(id).index = 1;
                Assert.AreEqual(10, s.Camera.FaceLimit);
                Assert.AreEqual(10, s.Camera.PoseLimit);
                Assert.AreEqual(10, s.Camera.HandLimit);
                var input = new Feed { Next = 1 };
                preview.Open = (session, name) => session.StartInput(() => input, () => new Engine(),
                    () => new Engine(), () => new Engine(), name);
                Assert.True(preview.StartTracking("fake", TrackingMode.Full));
                end = Time.realtimeSinceStartupAsDouble + 4;
                while ((!s.InputReady || root.Q<Button>("simulate").enabledInHierarchy) &&
                    Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.True(s.InputReady);
                // Seen on every page.
                end = Time.realtimeSinceStartupAsDouble + 2;
                while (root.Q<Label>("status-camera").text != "攝影機 追蹤中" && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreEqual("攝影機 追蹤中", root.Q<Label>("status-camera").text);
                Assert.AreEqual("麥克風 關閉", root.Q<Label>("status-mic").text);
                Assert.AreEqual("輸出 關閉", root.Q<Label>("status-output").text);
                Assert.IsNull(root.Q("status").GetFirstAncestorOfType<ScrollView>());
                Assert.False(root.Q<Button>("simulate").enabledInHierarchy);
                Assert.False(input.Closed);
                StringAssert.Contains("ms", root.Q<Label>("stats-pose").text);
                Click("report-make");
                string report = root.Q<Label>("report-text").text;
                foreach (string part in new[] { "State: running", "Camera: ON", "Face: tracking", "Body: ", "Hands: ", "Microphone: Off", "Output: off" })
                    StringAssert.Contains(part, report);
                StringAssert.DoesNotContain("fake", report);
                StringAssert.DoesNotContain(preview.ModelName, report);
                Click("report-close");
                bool mirrored = s.Motion.MirrorMotion;
                root.Q<Toggle>("mirror-wire").value = true;
                Assert.AreEqual(mirrored, s.Motion.MirrorMotion);
                Click("ik-Together");
                Click("tab-0");
                Click("release");
                Assert.False(preview.Hands.Manual);
                Click("stop");
                Assert.True(input.Closed);
                Assert.False(s.ModelChanged);
                preview.SelectSource(1);
                yield return null;
                yield return null;
                Assert.AreNotSame(s, preview.TrackingFace);
                Assert.False(preview.TrackingFace.Camera.Active || inset.enabled);
                Assert.False(preview.Hands.Manual);
                host.SetActive(false);
                Assert.False(inset.enabled);
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator CalibrationWindowDrivesOnlyTheSyntheticPreview()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioCalibration-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic calibration");
            var host = new GameObject("Isolated preview");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                host.SetActive(true);
                yield return null;
                yield return null;
                preview.ToggleFace(true);
                var session = preview.TrackingFace;
                Assert.False(session.Webcam);
                // The PlayMode assembly also builds in a player, without a Studio.Editor reference.
                var type = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(type);
                window.Show();
                var root = window.rootVisualElement;
                void Click(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                double end = Time.realtimeSinceStartupAsDouble + 4;
                while (root.Q<Button>("face-capture")?.enabledInHierarchy != true &&
                    Time.realtimeSinceStartupAsDouble < end) yield return null;
                Click("tab-1");
                root.Q("page-1").Query<Foldout>().ForEach(f => f.value = true);
                var guide = root.Q<DropdownField>("face-guide");
                var step = root.Q<DropdownField>("face-step");
                Assert.AreEqual(DisplayStyle.None, step.resolvedStyle.display, "One step needs no choice");
                Assert.AreEqual(DisplayStyle.None, root.Q("face-skip").resolvedStyle.display);
                guide.index = 2;
                Assert.AreEqual(DisplayStyle.Flex, step.style.display.value);
                Assert.AreEqual(FaceCapture.Guides[2].Length, step.choices.Count);
                step.index = step.choices.Count - 1;
                Assert.AreEqual(17, session.Stage);
                Click("face-skip");
                Assert.AreEqual(1, session.Stage);
                string Feedback() => root.Q("page-1").Q<Label>("calibration-hint").text;
                Assert.AreEqual("已跳過「右嘴角下撇」，保留原設定。本輪已結束。", Feedback());
                Click("face-skip");
                Assert.AreEqual("已跳過「閉左眼」，保留原設定。", Feedback());
                Assert.False(root.Q("face-restore").enabledInHierarchy, "Nothing to restore");
                guide.index = 1;
                Assert.AreEqual(8, step.choices.Count);
                Click("face-capture");
                Assert.True(session.Calibrating);
                Assert.False(root.Q<Button>("gaze-center").enabledInHierarchy);
                Click("face-capture");
                Assert.False(session.Calibrating);
                Assert.False(Directory.Exists(dir));
                Click("face-capture");
                end = Time.realtimeSinceStartupAsDouble + 6;
                while (session.Calibrating && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreEqual(1, session.GuidePosition, session.Message);
                end = Time.realtimeSinceStartupAsDouble + 2;
                while (!Feedback().StartsWith("已保存") && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreEqual("已保存「自然正視」。請繼續下一步。", Feedback());
                Click("gaze-center");
                Assert.True(session.CenteringGaze);
                end = Time.realtimeSinceStartupAsDouble + 6;
                while (session.Calibrating && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.True(session.Motion.Calibration.gazeNeutral, session.Message);
                end = Time.realtimeSinceStartupAsDouble + 2;
                while (!root.Q("face-restore").enabledInHierarchy && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.True(root.Q("face-restore").enabledInHierarchy, "The first one was kept");
                Assert.AreEqual(1, Directory.GetFiles(dir, "*.json").Length);
                Assert.False(session.Camera.Active);
                Assert.False(root.Q<Button>("center").enabledInHierarchy);
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
