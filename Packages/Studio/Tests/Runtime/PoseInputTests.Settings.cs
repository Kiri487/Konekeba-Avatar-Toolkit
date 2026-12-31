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
        public IEnumerator SettingsAreRememberedPerModelWithoutASaveButton()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioModel-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic model settings");
            var host = new GameObject("Model settings");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                string first = Guid.NewGuid().ToString("N"), next = first;
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: next);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                host.SetActive(true);
                yield return null;
                yield return null;
                var session = preview.TrackingFace;
                var calibration = session.Motion.Calibration;
                Assert.False(session.ModelChanged);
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
                Click("tab-6");
                root.Q("page-6").Query<Foldout>().ForEach(f => f.value = true);
                IEnumerator Reload(int slot)
                {
                    preview.ChooseModel(slot);
                    yield return null;
                    yield return null;
                    // The panel follows ten times a second and ignores input for a model it has not seen.
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                bool Shown(string id) => root.Q<Button>(id).style.display.value == DisplayStyle.Flex;
                float Saved(Func<FaceProfile, float> read)
                {
                    var motion = new FaceMotion();
                    new FaceStore(dir).Load("avatar-prefab-" + first, motion);
                    return read(motion.Profile);
                }

                // Without tracking the arms hang down, evenly on both sides.
                float Down(HumanoidHands.Arm arm) => Vector3.Angle(arm.Lower.position - arm.Upper.position, Vector3.down);
                var hands = preview.Hands;
                foreach (var arm in new[] { hands.Left, hands.Right })
                {
                    Assert.AreEqual(8, Down(arm), .1f);
                    Assert.AreEqual(10, Vector3.Angle(arm.Lower.position - arm.Upper.position,
                        arm.Hand.position - arm.Lower.position), .1f);
                    Assert.AreEqual(arm.A, Vector3.Distance(arm.Upper.position, arm.Lower.position), .0001f);
                    Assert.AreEqual(arm.B, Vector3.Distance(arm.Lower.position, arm.Hand.position), .0001f);
                }
                Assert.False(hands.Manual);
                hands.Select(HandPose.Raise);
                for (int i = 0; i < 20; i++) yield return null;
                hands.Select(HandPose.Reset);
                Assert.AreEqual(8, Down(hands.Left), .1f);
                Assert.AreEqual(8, Down(hands.Right), .1f);

                // Edits apply at once, are written shortly after, and need no button.
                Assert.IsNull(root.Q("save-model"));
                var fade = root.Q<Slider>("arm-fade");
                Assert.False(Shown("reset-Arms"));
                fade.value = 550;
                root.Q<Slider>("cheek-spread").value = 120;
                Assert.AreEqual(.55f, session.Motion.Profile.arms.fade);
                Assert.True(session.ModelChanged);
                double deadline = Time.realtimeSinceStartupAsDouble + 4;
                while (session.ModelChanged && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                Assert.False(session.ModelChanged);
                Assert.AreEqual(.55f, Saved(x => x.arms.fade));
                Assert.AreEqual(1.2f, Saved(x => x.surface.cheekSpread), .001f);
                yield return null;
                Assert.AreEqual(1.2f, preview.Hands.Surface.CheekSpread, .001f);

                // Offered only for a section that was changed, and asks first.
                deadline = Time.realtimeSinceStartupAsDouble + 4;
                while (!Shown("reset-Arms") && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                Assert.True(Shown("reset-Arms") && Shown("reset-Surface"));
                Assert.False(Shown("reset-HeadAndGaze"));
                // In percent there, as a factor in the file.
                var turn = root.Q<Slider>("Yaw-gain");
                float usual = turn.value, gain = session.Motion.Profile.rules[(int)FaceChannel.Yaw].gain;
                Assert.AreEqual(gain * 100, usual, .01f);
                turn.value = 150;
                Assert.AreEqual(1.5f, session.Motion.Profile.rules[(int)FaceChannel.Yaw].gain, .0001f);
                turn.value = usual;
                Assert.AreEqual(gain, session.Motion.Profile.rules[(int)FaceChannel.Yaw].gain, .0001f);
                Click("reset-Arms");
                Click("question-yes");
                Assert.AreEqual(.65f, session.Motion.Profile.arms.fade);
                Assert.False(Shown("reset-Arms"));
                var arms = session.Motion.Profile.arms;
                arms.modeEnabled = true;
                fade.value = 400;
                Click("reset-Arms");
                Click("question-no");
                Assert.AreEqual(.4f, session.Motion.Profile.arms.fade);
                Click("reset-Arms");
                Click("question-yes");
                Assert.AreEqual(.65f, session.Motion.Profile.arms.fade);
                Assert.True(session.Motion.Profile.arms.Active, "Reset must not stop the arms");
                Click("reset-Surface");
                Click("question-yes");
                Assert.AreEqual(1, session.Motion.Profile.surface.cheekSpread);

                // Expressions have a page of their own. What is changed there leaves the calibration alone.
                Assert.IsNull(root.Q("page-2").Q("face-mapping"));
                var rules = session.Motion.Profile.rules;
                Assert.AreEqual(1, LiveExpression.Amount(rules[(int)FaceChannel.EyeBlinkLeft]));
                session.Remap((FaceChannel.EyeBlinkLeft, FaceMap.Disabled));
                Assert.AreEqual(FaceMap.Disabled, rules[(int)FaceChannel.EyeBlinkLeft].key);
                session.ResetChannels(FaceChannel.EyeBlinkLeft);
                Assert.AreEqual("", rules[(int)FaceChannel.EyeBlinkLeft].key);
                Assert.AreSame(calibration, session.Motion.Calibration);
                // A section and single channels in one go. Channels that are not named stay.
                session.Remap((FaceChannel.EyeBlinkLeft, FaceMap.Disabled), (FaceChannel.EyeBlinkRight, FaceMap.Disabled));
                session.Motion.Profile.wideIris = false;
                session.ResetSection(ModelSection.Response, FaceChannel.EyeBlinkLeft);
                Assert.AreEqual((true, "", FaceMap.Disabled), (session.Motion.Profile.wideIris, rules[(int)FaceChannel.EyeBlinkLeft].key, rules[(int)FaceChannel.EyeBlinkRight].key));
                session.ResetChannels(FaceChannel.EyeBlinkRight);

                // Camera format is shared by all models and remembered.
                Assert.AreEqual(0, session.Resolution);
                root.Q<DropdownField>("resolution").index = 1;
                root.Q<DropdownField>("frame-rate").index = 1;
                Assert.AreEqual(1, session.Resolution);
                Assert.AreEqual(1, preview.Store.LoadDaily().resolution);
                Assert.AreEqual(1, preview.Store.LoadDaily().frameRate);
                preview.HairEnabled = false;
                Assert.True(preview.Store.LoadDaily().hairOff);
                Assert.False(preview.HairHands || preview.Store.LoadDaily().hairHands);
                preview.HairHands = true;
                Assert.True(preview.Store.LoadDaily().hairHands);

                // Switching right after an edit still keeps it, and the other model stays separate.
                fade.value = 610;
                next = Guid.NewGuid().ToString("N");
                yield return Reload(1);
                Assert.AreNotSame(session, preview.TrackingFace);
                Assert.AreEqual(.65f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(1, preview.TrackingFace.Resolution);
                fade.value = 330;
                next = first;
                yield return Reload(0);
                Assert.AreEqual(.61f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.False(preview.TrackingFace.ModelChanged);
                Assert.False(preview.TrackingFace.Camera.Active);

                // Reloading the same model keeps an edit that has not been written yet.
                fade.value = 470;
                session = preview.TrackingFace;
                Click("tab-0");
                Click("reload-model");
                yield return null;
                yield return null;
                Assert.AreNotSame(session, preview.TrackingFace);
                Assert.AreEqual(.47f, preview.TrackingFace.Motion.Profile.arms.fade);

                // A file that another program holds is written once it is free, at the latest when Play ends.
                var own = Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes("avatar-prefab-" + first)) + ".json");
                preview.TrackingFace.Motion.Profile.arms.fade = .49f;
                using (File.Open(own, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    deadline = Time.realtimeSinceStartupAsDouble + 4;
                    while (!preview.ChangeSaveFailed && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                    Assert.True(preview.ChangeSaveFailed);
                }
                preview.enabled = false;
                Assert.False(preview.ChangeSaveFailed);
                Assert.AreEqual(.49f, Saved(x => x.arms.fade));
                preview.enabled = true;
                yield return null;
                yield return null;

                // Values that cannot be stored are reported and never replace the saved file.
                preview.TrackingFace.Motion.Profile.arms.fade = 9999;
                yield return Reload(0);
                Assert.True(preview.ChangeSaveFailed);
                Assert.AreEqual(.49f, preview.TrackingFace.Motion.Profile.arms.fade);

                // Leaving Play writes the last edit, and everything returns next time.
                preview.TrackingFace.Motion.Profile.arms.fade = .52f;
                preview.enabled = false;
                Assert.AreEqual(.52f, Saved(x => x.arms.fade));
                preview.enabled = true;
                yield return null;
                yield return null;
                Assert.AreEqual(.52f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(1, preview.TrackingFace.FrameRate);
                Assert.False(preview.HairEnabled);
                Assert.True(preview.HairHands);
                Assert.False(preview.TrackingFace.Camera.Active);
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
