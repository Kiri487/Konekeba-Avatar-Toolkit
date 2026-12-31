#if UNITY_EDITOR
using System;
using System.Collections;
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
        public IEnumerator EyesBlinkWithoutAFaceAndStayClosedForAnAbsence()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioBlink-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic blink");
            var host = new GameObject("Blink");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            UnityEditor.EditorWindow window = null;
            Mesh mesh = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
                mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
                foreach (var shape in new[] { "eyeBlinkLeft", "eyeBlinkRight", "blink", "jawOpen" }) mesh.AddBlendShapeFrame(shape, 100, corners, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                string guid = Guid.NewGuid().ToString("N");
                IAvatarBinding Open(string id)
                {
                    var next = UnityEngine.Object.Instantiate(source);
                    return new AvatarBinding(next, next.GetComponent<Animator>(), ExpressionBinding.Map(ExpressionBinding.Scan(next.transform), null),
                        () => UnityEngine.Object.Destroy(next), identity: "prefab-" + id);
                }
                AvatarPreview.OpenPrefab = () => Open(guid);
                AvatarPreview.OpenModel = Open;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Wait(.2);

                var hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var blink = typeof(AvatarPreview).GetField("idleBlink", hidden).GetValue(preview);
                var doze = (DozeMotion)typeof(AvatarPreview).GetField("doze", hidden).GetValue(preview);
                float Blinking() => ((IdleBlink)blink).Closed;
                // The next one is due at once, if one may come at all.
                void Due()
                {
                    typeof(IdleBlink).GetField("wait", hidden).SetValue(blink, .001f);
                    typeof(IdleBlink).GetField("again", hidden).SetValue(blink, false);
                }
                float Lid()
                {
                    var face = preview.TrackingFace.Rig.Shapes;
                    float Of(string name) { var s = face.Single(x => x.Name == name); return s.Renderer.GetBlendShapeWeight(s.Index); }
                    return Mathf.Max(Of("eyeBlinkLeft"), Of("blink")) / 100;
                }
                float most = 0;
                IEnumerator Watch(double seconds)
                {
                    most = 0;
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        most = Mathf.Max(most, Lid());
                    }
                }
                IEnumerator Blinks(bool expected, string when)
                {
                    yield return null;
                    Due();
                    yield return Watch(.6);
                    if (expected) Assert.Greater(most, .8f, when);
                    else Assert.Less(most, .01f, when);
                    Assert.Less(Lid(), .01f, when);
                }
                Assert.True(preview.Blinks);
                yield return Blinks(true, "Before tracking");
                preview.Manual(0, 0);
                yield return Blinks(false, "Held by hand");
                preview.SetAuto(true);

                // The camera off: paused, or the microphone alone.
                preview.ToggleFace(true);
                preview.TrackingFace.SelectSource(true);
                Assert.AreEqual(FaceState.Waiting, preview.TrackingFace.Motion.State);
                yield return Blinks(true, "Without the camera");
                preview.TrackingFace.SelectSource(false);
                preview.TrackingFace.Demo = false;
                yield return Wait(.2);
                yield return Blinks(false, "The face decides");

                // Out of sight, but not away.
                preview.SetDoze(false);
                preview.TrackingFace.SimulateLoss = true;
                yield return Wait(1.2);
                Assert.AreEqual(FaceState.Lost, preview.TrackingFace.Motion.State);
                yield return Blinks(true, "Out of sight");
                var closed = preview.AddExpression("Own eyes");
                preview.ExpressionFade = 0;
                preview.Edit(closed, x => x.noBlink = true);
                preview.ShowExpression(closed, true);
                yield return null;
                yield return Blinks(false, "An expression keeps its eyes");
                preview.ShowExpression(closed, false);
                yield return null;
                preview.Blinks = false;
                Assert.True(preview.Store.LoadDaily().blinkOff);
                yield return Blinks(false, "Switched off");
                preview.Blinks = true;

                // They close for an absence. Whatever is due meanwhile does not open them.
                preview.SetDoze(true);
                var limit = Time.realtimeSinceStartupAsDouble + 6;
                while (doze.Closed == 0 && Time.realtimeSinceStartupAsDouble < limit) yield return null;
                Assert.Greater(doze.Closed, 0);
                while (Blinking() > 0) yield return null;
                float before = Lid();
                for (var end = Time.realtimeSinceStartupAsDouble + 2.5; Time.realtimeSinceStartupAsDouble < end;)
                {
                    Due();
                    yield return null;
                    Assert.Zero(Blinking());
                    Assert.GreaterOrEqual(Lid(), before - .001f, "Never back open");
                    before = Lid();
                }
                Assert.AreEqual(1, Lid(), .01f);
                preview.TrackingFace.SimulateLoss = false;
                yield return Wait(.4);
                yield return Watch(1);
                Assert.Less(most, .01f, "Open, and no blink right after");

                // Both switches lie on the page of the face. The one for blinking is the same for all characters.
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                yield return Wait(.5);
                var page = window.rootVisualElement.Q("page-5");
                Assert.True(page.Q<Toggle>("idle-blink").value && page.Q<Toggle>("doze").value);
                Assert.IsNull(window.rootVisualElement.Q("page-6").Q("doze"));
                page.Q<Toggle>("idle-blink").value = false;
                page.Q<Toggle>("doze").value = false;
                Assert.False(preview.Blinks || preview.Dozes);
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.LoadHair = originalHair;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                UnityEngine.Object.Destroy(mesh);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator EyesCloseBySettingsInEveryState()
        {
            var originals = (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.LoadHair);
            var dir = Path.Combine(Path.GetTempPath(), "StudioLids-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic lids");
            var host = new GameObject("Lids");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            Mesh mesh = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
                mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
                var names = new[] { "eyeBlinkLeft", "eyeBlinkRight", "other_L", "other_R" };
                foreach (var shape in names) mesh.AddBlendShapeFrame(shape, 100, corners, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenModel = id => PrefabAdapter.Create(source, guid: id);
                AvatarPreview.OpenPrefab = () => AvatarPreview.OpenModel(guid);
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                yield return null;
                yield return null;
                yield return null;
                var hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                object Field(string name) => typeof(AvatarPreview).GetField(name, hidden).GetValue(preview);
                var session = preview.TrackingFace;
                var most = new float[names.Length];
                float Weight(int i)
                {
                    var shape = session.Rig.Shapes.Single(s => s.Name == names[i]);
                    return shape.Renderer.GetBlendShapeWeight(shape.Index);
                }
                IEnumerator Blink()
                {
                    var blink = Field("idleBlink");
                    typeof(IdleBlink).GetField("wait", hidden).SetValue(blink, .001f);
                    typeof(IdleBlink).GetField("again", hidden).SetValue(blink, false);
                    Array.Clear(most, 0, most.Length);
                    for (var end = Time.realtimeSinceStartupAsDouble + .5; Time.realtimeSinceStartupAsDouble < end;)
                    {
                        yield return null;
                        for (int i = 0; i < most.Length; i++) most[i] = Mathf.Max(most[i], Weight(i));
                    }
                }
                IEnumerator States(string setting, params float[] expected)
                {
                    void Same(string state)
                    {
                        for (int i = 0; i < most.Length; i++) Assert.AreEqual(expected[i], most[i], 12, setting + ", " + state + ": " + names[i]);
                    }
                    session.Rig.Bind(session.Motion.Profile);
                    preview.ToggleFace(false);
                    preview.SetAuto(true);
                    yield return Blink();
                    Same("before the start");
                    preview.ToggleFace(true);
                    session.SelectSource(true);
                    yield return Blink();
                    Same("camera off");
                    // Away. Nothing has been seen since the camera went off, so only the end of it is set here.
                    var doze = (DozeMotion)Field("doze");
                    for (int i = 0; i < 400 && doze.Closed < 1; i++) doze.Tick(.1f, true);
                    yield return null;
                    for (int i = 0; i < most.Length; i++) most[i] = Weight(i);
                    Same("away");
                    while (doze.Closed > 0) yield return null;
                }
                FaceRule left() => session.Motion.Profile.rules[(int)FaceChannel.EyeBlinkLeft];
                FaceRule right() => session.Motion.Profile.rules[(int)FaceChannel.EyeBlinkRight];
                yield return States("Usual", 100, 100, 0, 0);
                LiveExpression.SetAmount(left(), .5f);
                yield return States("One side half", 50, 100, 0, 0);
                LiveExpression.SetAmount(right(), 0);
                yield return States("The other not at all", 50, 0, 0, 0);
                session.ResetChannels(FaceChannel.EyeBlinkLeft, FaceChannel.EyeBlinkRight);
                left().key = FaceMap.Disabled;
                yield return States("One side without a shape", 0, 100, 0, 0);
                left().key = session.Rig.Shapes.Single(s => s.Name == "other_L").Key;
                right().key = session.Rig.Shapes.Single(s => s.Name == "other_R").Key;
                yield return States("Chosen by hand", 0, 0, 100, 100);

                // The tools show what the model came with, and leave nothing of the other shapes.
                preview.ToggleFace(false);
                preview.SetAuto(true);
                yield return null;
                preview.Manual(1, 0);
                yield return null;
                CollectionAssert.AreEqual(new[] { 100f, 0, 0, 0 }, Enumerable.Range(0, 4).Select(Weight));
            }
            finally
            {
                (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.LoadHair) = originals;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                UnityEngine.Object.Destroy(mesh);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
#endif
