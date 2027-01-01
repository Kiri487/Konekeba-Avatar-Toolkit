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
        public IEnumerator PlayDrawsNoFasterThanNeededAndGivesTheProjectItsRateBack()
        {
            int before = Application.targetFrameRate;
            var path = Path.Combine(Path.GetTempPath(), "StudioFrames-" + Guid.NewGuid().ToString("N"));
            var host = new GameObject("Frame limit");
            host.SetActive(false);
            try
            {
                host.AddComponent<DailyTestPreview>().Store = new FaceStore(path);
                // No limit, and one above ours.
                foreach (int own in new[] { -1, 240 })
                {
                    Application.targetFrameRate = own;
                    host.SetActive(true);
                    Assert.AreEqual(AvatarPreview.MostFrames, Application.targetFrameRate);
                    yield return null;
                    int first = Time.frameCount;
                    double start = Time.realtimeSinceStartupAsDouble;
                    while (Time.realtimeSinceStartupAsDouble - start < .5) yield return null;
                    double rate = (Time.frameCount - first) / (Time.realtimeSinceStartupAsDouble - start);
                    TestContext.WriteLine($"{rate:F0} FPS");
                    Assert.Less(rate, AvatarPreview.MostFrames * 1.15);
                    host.SetActive(false);
                    Assert.AreEqual(own, Application.targetFrameRate);
                }
                // Someone who chose less keeps it, and so does a change made while it runs.
                Application.targetFrameRate = 30;
                host.SetActive(true);
                Assert.AreEqual(30, Application.targetFrameRate);
                host.SetActive(false);
                Assert.AreEqual(30, Application.targetFrameRate);
                Application.targetFrameRate = -1;
                host.SetActive(true);
                Application.targetFrameRate = 50;
                host.SetActive(false);
                Assert.AreEqual(50, Application.targetFrameRate);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                Application.targetFrameRate = before;
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
        }

        [UnityTest]
        public IEnumerator DailyModesWaitForAllLanesAndNeverRestartAcrossModelSwitches()
        {
            var original = AvatarPreview.OpenPrefab;
            var path = Path.Combine(Path.GetTempPath(), "StudioDaily-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic daily model");
            var host = new GameObject("Daily controls");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                var guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                var preview = host.AddComponent<DailyTestPreview>();
                var store = preview.Store = new FaceStore(path);
                int starts = 0;
                preview.Open = (session, name) =>
                {
                    starts++;
                    feed = new Feed();
                    hand = new Engine { Block = name == "mock-Full" };
                    return session.StartInput(() => name == "failed" ? null : feed, () => new Engine(),
                        () => new Engine(), () => hand, name);
                };
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.AreEqual(TrackingMode.Full, preview.PreferredMode);
                Assert.AreEqual(guid, store.LoadDaily().prefabGuid);
                Assert.Zero(starts);
                var current = preview.TrackingFace;
                Assert.False(preview.StartTracking("", TrackingMode.Full));
                Assert.False(preview.StartTracking("mock", (TrackingMode)99));
                Assert.Zero(starts);
                foreach (var mode in new[] { TrackingMode.Face, TrackingMode.UpperBody, TrackingMode.Full })
                {
                    string name = "mock-" + mode;
                    string last = preview.PreferredDevice;
                    Assert.True(preview.StartTracking(name, mode));
                    Assert.False(preview.StartTracking(name, mode));
                    Assert.True(current.Active && current.Webcam && current.Camera.Active);
                    Assert.AreEqual(mode, current.Mode);
                    Assert.AreEqual(mode != TrackingMode.Face, current.Camera.PoseEnabled);
                    Assert.AreEqual(mode == TrackingMode.Full, current.Camera.HandsEnabled);
                    Assert.AreEqual(mode == TrackingMode.Full, current.Motion.Profile.arms.modeEnabled, "Arms belong to the hands");
                    Assert.False(current.ModelChanged);
                    Assert.False(current.Torso.Calibrating || current.Torso.Calibrated);
                    yield return null;
                    Assert.AreEqual(last, store.LoadDaily().device);
                    feed.Next = 1;
                    double end = Time.realtimeSinceStartupAsDouble + 4;
                    if (mode == TrackingMode.Full)
                    {
                        while ((current.Camera.FaceStats.Sequence == 0 || current.Camera.PoseStats.Sequence == 0 ||
                            !hand.Started) && Time.realtimeSinceStartupAsDouble < end) yield return null;
                        Assert.True(hand.Started);
                        Assert.False(current.InputReady);
                        Assert.AreEqual(last, store.LoadDaily().device);
                        hand.Block = false;
                    }
                    while (!current.InputReady && Time.realtimeSinceStartupAsDouble < end) yield return null;
                    Assert.True(current.InputReady);
                    Assert.AreEqual(name, store.LoadDaily().device);
                    Assert.AreEqual(mode, store.LoadDaily().mode);
                    if (mode == TrackingMode.Full) break;
                    current.PauseCamera();
                    Assert.True(feed.Closed && current.Paused);
                    yield return null;
                    Assert.False(current.Camera.Active);
                }
                Assert.AreEqual(3, starts);
                preview.SelectSource(99);
                yield return null;
                yield return null;
                Assert.True(preview.LoadFailed);
                Assert.AreSame(current, preview.TrackingFace);
                Assert.True(current.Camera.Active);
                Assert.Zero(store.LoadDaily().slot);
                preview.SelectSource(1);
                yield return null;
                yield return null;
                Assert.AreNotSame(current, preview.TrackingFace);
                Assert.True(preview.TrackingFace.Camera.Active, "The running camera moves on");
                Assert.False(feed.Closed || current.Camera.Active);
                Assert.AreEqual(TrackingMode.Full, preview.TrackingFace.Mode);
                preview.TrackingFace.Reset();
                Assert.True(feed.Closed);
                Assert.AreEqual(1, store.LoadDaily().slot);
                Assert.AreEqual(3, starts);
                Assert.False(preview.StartTracking("failed", TrackingMode.UpperBody));
                Assert.False(preview.TrackingFace.Motion.Profile.arms.enabled);
                Assert.AreEqual(TrackingMode.Full, preview.TrackingFace.Mode);
                Assert.AreEqual("mock-Full", store.LoadDaily().device);
                preview.SelectSource(99);
                yield return null;
                yield return null;
                Assert.True(preview.LoadFailed);
                Assert.True(preview.StartTracking("pending", TrackingMode.UpperBody));
                Assert.False(preview.LoadFailed, "An old failure isn't told while live");
                Assert.NotNull(preview.FailedReason);
                preview.TrackingFace.Reset();
                Assert.True(feed.Closed);
                preview.enabled = false;
                preview.enabled = true;
                yield return null;
                yield return null;
                Assert.AreEqual(1, preview.Slot);
                Assert.AreEqual("mock-Full", preview.PreferredDevice);
                Assert.AreEqual(TrackingMode.Full, preview.PreferredMode);
                Assert.False(preview.TrackingFace.Camera.Active);
                Assert.AreEqual(5, starts);
                preview.enabled = false;
                preview.RejectExternal = true;
                preview.enabled = true;
                yield return null;
                yield return null;
                yield return null;
                Assert.AreEqual(0, preview.Slot);
                Assert.NotNull(preview.TrackingFace);
                Assert.False(preview.TrackingFace.Camera.Active);
                Assert.AreEqual(5, starts);
            }
            finally
            {
                hand.Block = false;
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator TheFirstStartAsksForAModelInsteadOfReportingAFailure()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioFirst-" + Guid.NewGuid().ToString("N"));
            var windowType = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
            var host = new GameObject("First start");
            host.SetActive(false);
            GameObject source = null;
            UnityEditor.EditorWindow window = null;
            try
            {
                // A list of motions that is damaged beyond repair starts over, as the wardrobe does.
                Directory.CreateDirectory(dir);
                var motions = Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes("motions")) + ".json");
                File.WriteAllText(motions, "{");
                File.WriteAllText(motions + ".bak", "{");

                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.True(preview.NeedsModel);
                Assert.IsNull(preview.FailedReason);
                Assert.IsNull(preview.TrackingFace);
                Assert.False(preview.MotionsNotSaved);
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(windowType);
                window.Show();
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                string Shown() => string.Join("\n", window.rootVisualElement.Query<Label>().ToList().Select(l => l.text));
                yield return Panel();
                StringAssert.Contains("尚無模型", Shown());
                StringAssert.Contains("新增角色", Shown());
                StringAssert.DoesNotContain("載入失敗", Shown());
                StringAssert.DoesNotContain("無法載入", Shown());
                string Report() => (string)windowType.GetMethod("Report", Type.EmptyTypes).Invoke(window, null);
                StringAssert.Contains("State: no character\n", Report());
                // Nothing that a character brings is shown as an empty control.
                foreach (var part in window.rootVisualElement.Query(className: "model-only").ToList())
                    Assert.AreEqual(DisplayStyle.None, part.resolvedStyle.display, part.name);
                Assert.True(window.rootVisualElement.Query(className: "waiting").ToList().All(l => l.resolvedStyle.display == DisplayStyle.Flex));

                // A real failure names what is in the way.
                source = new GameObject("Two");
                source.AddComponent<Animator>();
                var prop = new GameObject("Umbrella");
                prop.transform.SetParent(source.transform, false);
                prop.AddComponent<Animator>();
                preview.RequestLoad();
                yield return null;
                yield return null;
                Assert.False(preview.NeedsModel);
                yield return Panel();
                StringAssert.Contains("Umbrella", Shown());
                StringAssert.Contains("載入失敗", Shown());
                StringAssert.Contains("last load failed", Report());
            }
            finally
            {
                AvatarPreview.OpenPrefab = original;
                if (window) window.Close();
                UnityEngine.Object.DestroyImmediate(host);
                if (source) UnityEngine.Object.DestroyImmediate(source);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator AnotherLanguageKeepsWhatWasChosenButNotStarted()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioChoice-" + Guid.NewGuid().ToString("N"));
            var use = Type.GetType("Studio.Validation.PanelLanguage, Studio.Editor", true).GetMethod("Use");
            var before = Words.Language;
            var source = new GameObject("Synthetic choice");
            var host = new GameObject("Choice preview");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            UnityEditor.EditorWindow window = null;
            try
            {
                use.Invoke(null, new object[] { Language.Chinese });
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                var daily = preview.Store.LoadDaily();
                (daily.device, daily.mic, daily.mode) = ("Camera A", "Mic A", TrackingMode.Full);
                Assert.True(preview.Store.SaveDaily(daily));
                int starts = 0;
                preview.Open = (session, name) => { starts++; return false; };
                preview.OpenMic = name => { starts++; return null; };
                host.SetActive(true);
                yield return null;
                yield return null;
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(
                    Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                DropdownField Field(string id) => window.rootVisualElement.Q<DropdownField>(id);
                double end = Time.realtimeSinceStartupAsDouble + 4;
                while (Field("devices")?.value != "Camera A" && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreEqual("Camera A", Field("devices").value);
                Assert.AreEqual("Mic A", Field("mics").value);

                // As after a scan.
                Field("devices").choices = new List<string> { "Camera A", "Camera B" };
                Field("devices").index = 1;
                Field("mics").choices = new List<string> { "Mic A", "Mic B" };
                Field("mics").index = 1;
                Field("tracking-mode").index = (int)TrackingMode.Face;
                string chinese = Field("tracking-mode").value;
                foreach (var language in new[] { Language.English, Language.Japanese })
                {
                    use.Invoke(null, new object[] { language });
                    Assert.AreEqual("Camera B", Field("devices").value);
                    Assert.AreEqual(2, Field("devices").choices.Count);
                    Assert.AreEqual("Mic B", Field("mics").value);
                    Assert.AreEqual((int)TrackingMode.Face, Field("tracking-mode").index);
                    Assert.AreNotEqual(chinese, Field("tracking-mode").value);
                }

                // Neither does another model.
                var session = preview.TrackingFace;
                preview.SelectSource(1);
                end = Time.realtimeSinceStartupAsDouble + .7;
                while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreNotSame(session, preview.TrackingFace);
                Assert.AreEqual(("Camera B", "Mic B", (int)TrackingMode.Face), (Field("devices").value, Field("mics").value, Field("tracking-mode").index));
                Assert.True(Field("devices").enabledSelf);

                // Nothing chosen after a scan does not bring the last one back.
                Field("devices").SetValueWithoutNotify("");
                use.Invoke(null, new object[] { Language.Chinese });
                Assert.AreEqual(-1, Field("devices").index);
                Assert.AreEqual("請選擇", Field("devices").value);
                Assert.Zero(starts);
            }
            finally
            {
                if (window) window.Close();
                use.Invoke(null, new object[] { before });
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif

        // Uses the project's own settings folder, so it must stay away from the user's wardrobe.
        public class PlainPreview : AvatarPreview
        {
            protected override bool UsesWardrobe => false;
        }

        [UnityTest]
        public IEnumerator AScaledModelIsMeasuredAsItIsSeen()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioScale-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic scale");
            var host = new GameObject("Scale preview");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.up * 1.6f, Vector3.right * .5f }, triangles = new[] { 0, 1, 2, 0, 2, 1 } };
            mesh.RecalculateNormals();
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var bone = source.transform.Find("Hips");
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 3).ToArray();
                mesh.bindposes = new[] { bone.worldToLocalMatrix };
                var skin = new GameObject("Skin").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                (skin.sharedMesh, skin.bones, skin.sharedMaterial) = (mesh, new[] { bone }, cube.GetComponent<Renderer>().sharedMaterial);
                // Some files bring the scale on the object, others on the whole model.
                skin.transform.localScale = Vector3.one * 100;
                source.transform.localScale = Vector3.one * .5f;
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.NotNull(preview.TrackingFace);
                Assert.AreEqual(.8f, preview.ModelHeight, .001f);
            }
            finally
            {
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                UnityEngine.Object.Destroy(mesh);
                UnityEngine.Object.Destroy(cube);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        public class DailyTestPreview : AvatarPreview
        {
            public bool Wardrobe;
            // Set to drive outfit fades by hand.
            public double? Clock;
            protected override double FadeClock => Clock ?? base.FadeClock;
            public Func<string, IAvatarBinding> OpenFile;
            protected override bool UsesWardrobe => Wardrobe;
            public override bool OpensFiles => OpenFile != null;
            protected override IAvatarBinding LoadFile(string path) => OpenFile(path);
            public void Mouse(EventType type, int button, float x = 0, float wheel = 0)
            {
                HandleViewInput(new Event
                {
                    type = type, button = button, delta = new Vector2(0, wheel),
                    mousePosition = new Vector2(Screen.width * .5f + x, Screen.height * .5f)
                });
            }

            public readonly string LinkName = "Konekeba.Test." + Guid.NewGuid().ToString("N");
            protected override string ViewLinkName => LinkName;
            public FaceStore Store;
            public bool RejectExternal;
            public Func<FaceSession, string, bool> Open;
            public Func<string, IVoiceFeed> OpenMic;
            public Func<IAvatarBinding> External;
            public Func<Hotkey[], IHotkeySource> OpenKeys;
            protected override IHotkeySource OpenHotkeys(Hotkey[] keys) => OpenKeys(keys);
            protected override IVoiceFeed OpenVoice(string device) => OpenMic(device);
            protected override FaceStore CreateStore() => Store;
            protected override string[] ExternalLabels => new[] { "Synthetic" };
            protected override IAvatarBinding LoadExternal(int slot) =>
                RejectExternal ? throw new InvalidDataException("Missing slot") : (External ?? OpenPrefab)();
            protected override bool StartDevice(FaceSession session, string device) => Open(session, device);
        }

        [UnityTest]
        public IEnumerator PreviewSwitchRetiresOnlyTheReplacedSession()
        {
            var original = AvatarPreview.OpenPrefab;
            var source = new GameObject("Synthetic switch");
            var host = new GameObject("Switch preview");
            var avatar = AvatarPreviewTests.Skeleton(source,true,fullHands:true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform,false);
                IAvatarBinding current = null;
                int loads = 0;
                IAvatarBinding CreateModel()
                {
                    loads++;
                    current = PrefabAdapter.Create(source);
                    // As in a VRM file, where Unity goes by the place the face had at first.
                    var box = current.Root.GetComponentInChildren<MeshFilter>();
                    var face = new GameObject("Late face").AddComponent<SkinnedMeshRenderer>();
                    face.transform.SetParent(current.Root.transform, false);
                    face.sharedMesh = box.sharedMesh;
                    face.sharedMaterials = box.GetComponent<Renderer>().sharedMaterials;
                    face.updateWhenOffscreen = false;
                    return current;
                }
                AvatarPreview.OpenPrefab = CreateModel;
                var preview = host.AddComponent<PlainPreview>();
                yield return null;
                yield return null;
                Assert.True(Array.TrueForAll(current.Root.GetComponentsInChildren<SkinnedMeshRenderer>(), s => s.updateWhenOffscreen),
                    "A pose must not hide the face");
                var first = current.Root;
                var old = preview.TrackingFace;
                var oldHands = preview.Hands;
                preview.ToggleFace(true);
                old.SelectSource(true);
                old.Camera.EnablePose(true);
                old.Camera.EnableHands(true);
                hand.Block = true;
                feed.Next = 1;
                old.Camera.Start(() => feed, () => face, old.Now, pose: () => body, hand: () => hand);
                double deadline = Time.realtimeSinceStartupAsDouble + 3;
                while (!(face.Started && hand.Started && body.Started) && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.True(face.Started && hand.Started && body.Started);
                old.Motion.Profile.arms.enabled = true;
                old.Torso.Enabled = true;
                old.BeginCapture(0);

                var invalid = new GameObject("Rejected");
                int rejected = 0;
                AvatarPreview.OpenPrefab = () => new AvatarBinding(invalid,null,null,() =>
                {
                    rejected++;
                    UnityEngine.Object.Destroy(invalid);
                    throw new IOException("Synthetic release failure");
                });
                preview.RequestLoad();
                yield return null;
                yield return null;
                Assert.AreEqual(1,rejected);
                StringAssert.Contains("Release failed",preview.Status);
                Assert.False(invalid);
                Assert.True(first.activeInHierarchy && old.Camera.Active && old.Calibrating);
                Assert.AreSame(old,preview.TrackingFace);
                Assert.AreSame(oldHands,preview.Hands);

                AvatarPreview.OpenPrefab = CreateModel;
                preview.SelectSource(0);
                preview.SelectSource(99);
                preview.SelectSource(0);
                yield return null;
                yield return null;
                Assert.AreEqual(2,loads);
                Assert.False(first);
                Assert.False(feed.Closed, "The camera moves on to the next model");
                Assert.False(old.Active);
                Assert.False(old.Camera.Active);
                Assert.False(old.Calibrating);
                var next = preview.TrackingFace;
                Assert.AreNotSame(old,next);
                Assert.AreNotSame(oldHands,preview.Hands);
                Assert.True(next.Active && next.Webcam && next.Camera.Active);
                Assert.False(next.Calibrating || face.Closed || body.Closed || hand.Closed);
                hand.Block = false;
                var second = current.Root;
                preview.enabled = false;
                Assert.IsNull(preview.TrackingFace);
                Assert.IsNull(preview.Hands);
                Assert.AreEqual(1,feed.Releases);
                yield return Until(0,() => face.Closed && body.Closed && hand.Closed);
                Assert.False(second);
                preview.enabled = true;
                yield return null;
                yield return null;
                Assert.AreEqual(3,loads);
                Assert.True(current.Root.activeInHierarchy);
                Assert.False(preview.TrackingFace.Active || preview.TrackingFace.Camera.Active);

                // A callback can disable the host while a candidate is being prepared.
                var third = current.Root;
                AvatarPreview.OpenPrefab = () =>
                {
                    var candidate = CreateModel();
                    preview.enabled = false;
                    return candidate;
                };
                preview.RequestLoad();
                yield return null;
                yield return null;
                Assert.AreEqual(4,loads);
                Assert.False(third);
                Assert.False(current.Root);
                Assert.IsNull(preview.TrackingFace);
                Assert.IsNull(preview.Hands);
            }
            finally
            {
                hand.Block = false;
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
            }
        }
    }
}
