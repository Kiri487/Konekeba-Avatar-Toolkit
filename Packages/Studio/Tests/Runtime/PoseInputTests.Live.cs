#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        [UnityTest]
        public IEnumerator LiveExpressionsAreChosenAndAdjustedForBothSidesOrOne()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioLive-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic live");
            var host = new GameObject("Live");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
            var mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                foreach (var shape in new[] { "jawOpen", "mouthSmileLeft", "mouthSmileRight", "mouthSmile2Left", "mouthSmile2Right", "mouthGrin", "eye_other" })
                    mesh.AddBlendShapeFrame(shape, 100, corners, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.NotNull(preview.TrackingFace, preview.Status);
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                window.position = new Rect(80, 80, 384, 680);
                var root = window.rootVisualElement;
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                void Press(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.NotNull(button, id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                FaceRule Rule(FaceChannel c) => preview.TrackingFace.Motion.Profile.rules[(int)c];
                FaceRule left() => Rule(FaceChannel.MouthSmileLeft);
                FaceRule right() => Rule(FaceChannel.MouthSmileRight);
                float Weight(string shape)
                {
                    var live = preview.TrackingFace.Rig.Shapes.Single(s => s.Name == shape);
                    return live.Renderer.GetBlendShapeWeight(live.Index);
                }
                yield return Wait(.5);
                Press("tab-5");
                yield return Wait(.3);
                Assert.False(root.Q<Foldout>("live-expressions").value, "The list below stays in reach");
                root.Q<Foldout>("live-expressions").value = true;
                yield return Wait(.3);
                Assert.AreEqual("自動配對", root.Q<Button>("live-MouthSmile-pick").text);
                StringAssert.Contains("mouthSmileLeft", root.Q("live-MouthSmile-pick").tooltip);
                Assert.AreEqual("未對應", root.Q<Button>("live-MouthPucker-pick").text);
                Assert.False(root.Q("live-MouthPucker-amount").enabledSelf, "Nothing to make stronger");
                Assert.True(root.Q("live-MouthSmile-amount").enabledSelf);
                Assert.IsNull(root.Q("live-MouthSmile-left-pick"));

                // Both corners get their own half of the pair.
                Press("live-MouthSmile-pick");
                yield return Wait(.4);
                var pair = root.Q<Button>("live-choice-mouthSmile2");
                Assert.NotNull(pair);
                Assert.NotNull(root.Q("live-choice-mouthGrin"));
                Assert.IsNull(root.Q("live-choice-eye_other"));
                using (var enter = PointerOverEvent.GetPooled())
                {
                    enter.target = pair;
                    pair.SendEvent(enter);
                }
                yield return Wait(.2);
                Assert.AreEqual(100, Weight("mouthSmile2Left"), "Shown before it is chosen");
                Assert.AreEqual(100, Weight("mouthSmile2Right"));
                Assert.AreEqual("", left().key);
                Press("live-choice-mouthSmile2");
                yield return Wait(.3);
                Assert.IsNull(root.Q("live-picker"));
                Assert.Zero(Weight("mouthSmile2Left"), "And gone without a trace");
                Assert.AreEqual("Synthetic live/Face | mouthSmile2Left", left().key);
                Assert.AreEqual("Synthetic live/Face | mouthSmile2Right", right().key);
                Assert.AreEqual("mouthSmile2", root.Q<Button>("live-MouthSmile-pick").text);

                // One amount for both, or one each. Together they keep their difference, also through zero.
                Slider Amount(string id) => root.Q<Slider>("live-MouthSmile" + id + "-amount");
                Amount("").value = 60;
                Assert.AreEqual(.6f, left().gain, .001f);
                Assert.AreEqual(.6f, right().gain, .001f);
                yield return Wait(.3);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("live-reset").resolvedStyle.display, "Something was changed");
                Press("live-tune");
                yield return Wait(.3);
                Assert.IsNull(root.Q("live-MouthSmile-pick"));
                Assert.NotNull(root.Q("live-JawOpen-pick"));
                Assert.NotNull(root.Q("live-MouthStretch-pick"), "A vowel is one mouth");
                Amount("-right").value = 30;
                Assert.AreEqual(.6f, left().gain, .001f);
                Assert.AreEqual(.3f, right().gain, .001f);
                Press("live-tune");
                yield return Wait(.3);
                Assert.AreEqual(45, Amount("").value, .1f);
                Amount("").value = 0;
                Amount("").value = 90;
                Assert.AreEqual(1.2f, left().gain, .001f);
                Assert.AreEqual(.6f, right().gain, .001f);

                // Another character starts from its own sides, not from what these were before zero.
                Amount("").value = 0;
                var motion = preview.TrackingFace.Motion;
                var first = motion.Profile;
                motion.Profile = JsonUtility.FromJson<FaceProfile>(JsonUtility.ToJson(first));
                Assert.AreEqual((0f, 0f), (left().gain, right().gain));
                Amount("").SetValueWithoutNotify(0);
                Amount("").value = 100;
                Assert.AreEqual((1f, 1f), (left().gain, right().gain));
                motion.Profile = first;
                left().gain = 1.2f;
                right().gain = .6f;
                yield return Wait(.3);

                // One side alone, and one shape for both.
                Press("live-tune");
                Press("live-MouthSmile-left-pick");
                yield return Wait(.4);
                Press("live-choice-none");
                Assert.AreEqual(FaceMap.Disabled, left().key);
                Assert.AreEqual("Synthetic live/Face | mouthSmile2Right", right().key);
                Press("live-tune");
                yield return Wait(.3);
                Assert.AreEqual("左右不同", root.Q<Button>("live-MouthSmile-pick").text);
                Press("live-MouthSmile-pick");
                yield return Wait(.4);
                Press("live-choice-mouthGrin");
                Assert.AreEqual("Synthetic live/Face | mouthGrin", left().key);
                Assert.AreEqual("Synthetic live/Face | mouthGrin", right().key);
                Assert.True(preview.TrackingFace.Rig.Map.Shared(FaceChannel.MouthSmileLeft));
                Press("live-tune");
                yield return Wait(.3);
                Assert.NotNull(root.Q("live-MouthSmile-pick"), "Nothing to separate");

                // Another mapping while the old shape moves and is being looked at. Nothing of it stays on the face.
                var session = preview.TrackingFace;
                session.SelectSource(false);
                session.Demo = false;
                session.Selected = FaceChannel.MouthSmileLeft;
                session.TestValue = 1;
                preview.ToggleFace(true);
                yield return Wait(.6);
                Assert.Greater(Weight("mouthGrin"), 10, "Driven");
                foreach (bool looking in new[] { false, true })
                {
                    session.Remap((FaceChannel.MouthSmileLeft, "Synthetic live/Face | mouthGrin"), (FaceChannel.MouthSmileRight, "Synthetic live/Face | mouthGrin"));
                    yield return Wait(.3);
                    Assert.Greater(Weight("mouthGrin"), 10, "Driven");
                    if (looking) preview.TryShapes(session.Rig.Shapes.Single(s => s.Name == "mouthGrin"));
                    yield return Wait(.1);
                    session.Remap((FaceChannel.MouthSmileLeft, FaceMap.Disabled), (FaceChannel.MouthSmileRight, FaceMap.Disabled));
                    preview.TryShapes();
                    yield return Wait(.2);
                    Assert.Zero(Weight("mouthGrin"), looking ? "Looked at" : "Not looked at");
                }
                // The same when the input is closed meanwhile.
                session.Remap((FaceChannel.MouthSmileLeft, "Synthetic live/Face | mouthGrin"), (FaceChannel.MouthSmileRight, "Synthetic live/Face | mouthGrin"));
                yield return Wait(.3);
                preview.TryShapes(session.Rig.Shapes.Single(s => s.Name == "mouthGrin"));
                yield return Wait(.1);
                session.TestValue = 0;
                preview.ToggleFace(false);
                preview.TryShapes();
                yield return Wait(.2);
                Assert.Zero(Weight("mouthGrin"), "Closed");

                // A redrawn list only ends what was looked at in itself.
                var type = window.GetType();
                var close = type.GetMethod("CloseLivePicker", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                close.Invoke(window, null);
                preview.TryShapes(preview.TrackingFace.Rig.Shapes.Single(s => s.Name == "eye_other"));
                close.Invoke(window, null);
                yield return Wait(.1);
                Assert.AreEqual(100, Weight("eye_other"), "Looked at elsewhere");
                Press("tab-0");
                yield return Wait(.1);
                Assert.Zero(Weight("eye_other"), "But not from another page");
                Press("tab-5");
                yield return Wait(.3);

                // Leaving the page ends a preview, and a reset asks first.
                Press("live-MouthSmile-pick");
                yield return Wait(.4);
                preview.TryShapes(preview.TrackingFace.Rig.Shapes.Single(s => s.Name == "eye_other"));
                yield return Wait(.1);
                Assert.AreEqual(100, Weight("eye_other"));
                Press("tab-0");
                yield return Wait(.1);
                Assert.Zero(Weight("eye_other"));
                Press("tab-5");
                yield return Wait(.3);
                Press("live-reset");
                Press("question-no");
                Assert.AreEqual("Synthetic live/Face | mouthGrin", left().key);
                Press("live-reset");
                Press("question-yes");
                Assert.AreEqual("", left().key);
                Assert.AreEqual(1, right().gain);
                yield return Wait(.3);
                Assert.AreEqual(DisplayStyle.None, root.Q("live-reset").resolvedStyle.display, "Nothing to reset");

                // The vowels stand together where speaking is set up. The E has no channel of its own and is kept the same way.
                root.Q<Foldout>("speech").value = true;
                yield return Wait(.3);
                CollectionAssert.AreEqual(new[] { "live-JawOpen-pick", "live-MouthStretch-pick", "live-MouthPucker-pick", "live-MouthMid-pick", "live-MouthFunnel-pick" },
                    root.Q("vowel-shapes").Query<Button>(className: "live-shape").ToList().Select(b => b.name));
                Assert.IsNull(root.Q("live-expressions").Q("live-JawOpen-pick"), "Only once");
                FaceRule mid() => preview.TrackingFace.Motion.Profile.mid;
                Press("live-MouthMid-pick");
                yield return Wait(.4);
                root.Q<TextField>("live-search").value = "grin";
                yield return Wait(.3);
                Press("live-choice-mouthGrin");
                Assert.AreEqual("Synthetic live/Face | mouthGrin", mid().key);
                Assert.AreEqual("mouthGrin", root.Q<Button>("live-MouthMid-pick").text);
                root.Q<Slider>("live-MouthMid-amount").value = 70;
                preview.ReloadModel();
                yield return Wait(.5);
                Assert.AreEqual(("Synthetic live/Face | mouthGrin", .7f), (mid().key, mid().gain));
                // Each reset takes back only its own part.
                Amount(root.Q("live-MouthSmile-pick") == null ? "-left" : "").value = 50;
                yield return Wait(.3);
                Press("live-reset");
                Press("question-yes");
                Assert.AreEqual(("Synthetic live/Face | mouthGrin", .7f, 1f), (mid().key, mid().gain, left().gain));
                yield return Wait(.3);
                Amount(root.Q("live-MouthSmile-pick") == null ? "-left" : "").value = 50;
                yield return Wait(.3);
                Press("vowel-shapes-reset");
                Press("question-yes");
                Assert.AreEqual(("", 1f, .5f), (mid().key, mid().gain, left().gain));
                yield return Wait(.3);

                // Kept with the model.
                Press("live-MouthSmile-pick".Replace("Smile-", "Smile-left-"));
                yield return Wait(.4);
                Press("live-choice-mouthGrin");
                Amount("-left").value = 40;
                preview.ReloadModel();
                yield return Wait(.5);
                Assert.AreEqual("Synthetic live/Face | mouthGrin", left().key);
                Assert.AreEqual(.4f, left().gain, .001f);
            }
            finally
            {
                if (window) window.Close();
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(avatar);
                UnityEngine.Object.DestroyImmediate(mesh);
                AvatarPreview.OpenPrefab = original;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
#endif
