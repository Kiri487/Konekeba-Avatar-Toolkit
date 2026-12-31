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
        public sealed class VoiceFeed : IVoiceFeed
        {
            public int Rate { get; set; } = 48000;
            public int Channels { get; set; } = 1;
            public bool Alive { get; set; } = true;
            public float Amplitude = .1f;
            public int Buffers, Releases;
            public bool Endless, Fault;
            long phase;

            public bool Read(float[] buffer)
            {
                if (Fault) throw new IOException();
                if (!Endless && Buffers == 0) return false;
                if (!Endless) Buffers--;
                for (int i = 0; i < buffer.Length; i++)
                    buffer[i] = Amplitude * Mathf.Sin(2 * Mathf.PI * 200 * phase++ / Rate);
                return true;
            }

            public void Dispose() => Releases++;
        }

        [Test]
        public void VoiceInputReleasesOnStopFaultLossAndTimeout()
        {
            var mic = new MicInput();
            VoiceFeed feed = null;
            void Open(double now)
            {
                feed = new VoiceFeed { Buffers = 20 };
                Assert.True(mic.Start("fake", () => feed, now));
                Assert.AreEqual(VoiceState.Starting, mic.State);
            }
            void Closed(VoiceState state)
            {
                Assert.AreEqual(state, mic.State);
                Assert.False(mic.Active || mic.Meter.Speaking);
                Assert.Zero(mic.Meter.Level);
                Assert.AreEqual(1, feed.Releases);
                mic.Tick(100);
                Assert.AreEqual(1, feed.Releases);
            }
            // Without a sound, in the small steps of a running application.
            void Wait(double from, double seconds)
            {
                for (int i = 1; i <= 20; i++) mic.Tick(from + seconds * i / 20);
            }
            Assert.False(mic.Active);
            Open(0);
            mic.Tick(.1);
            Assert.AreEqual(VoiceState.Live, mic.State);
            Assert.True(mic.Meter.Speaking);
            Assert.False(mic.Muted);
            mic.Stop();
            Closed(VoiceState.Off);

            Open(1);
            mic.Tick(1.1);
            Wait(1.1, MicInput.StallTimeout - .01);
            Assert.True(mic.Active);
            mic.Tick(1.1 + MicInput.StallTimeout + .01);
            Closed(VoiceState.Failed);

            Open(4);
            feed.Alive = false;
            mic.Tick(4.1);
            Closed(VoiceState.Failed);

            Open(5);
            feed.Fault = true;
            mic.Tick(5.1);
            Closed(VoiceState.Failed);

            Open(6);
            feed.Buffers = 0;
            Wait(6, MicInput.FirstSampleTimeout - .01);
            Assert.True(mic.Active);
            mic.Tick(6 + MicInput.FirstSampleTimeout + .01);
            Closed(VoiceState.Failed);

            Assert.False(mic.Start("none", () => null, 20));
            Assert.AreEqual(VoiceState.Failed, mic.State);
            feed = new VoiceFeed { Rate = 1 };
            Assert.False(mic.Start("format", () => feed, 20));
            Closed(VoiceState.Failed);

            // Restarting always retires the previous device first.
            Open(21);
            var old = feed;
            Open(22);
            Assert.AreEqual(1, old.Releases);
            // A driver that never runs dry cannot hold the main thread.
            feed.Endless = true;
            feed.Amplitude = 0;
            mic.Tick(22.1);
            mic.Tick(24.5);
            Assert.True(mic.Muted);
            mic.Dispose();
            Closed(VoiceState.Off);
        }

        [Test]
        public void AFrozenApplicationIsNotALostMicrophone()
        {
            var feed = new VoiceFeed { Buffers = 20 };
            var mic = new MicInput();
            Assert.True(mic.Start("fake", () => feed, 0));
            // Frozen while opening and while running. The first read afterwards may find nothing.
            mic.Tick(30);
            Assert.AreEqual(VoiceState.Live, mic.State);
            mic.Tick(60);
            Assert.AreEqual(VoiceState.Live, mic.State);
            feed.Buffers = 1;
            mic.Tick(60.1);
            Assert.AreEqual(VoiceState.Live, mic.State);
            Assert.Zero(feed.Releases);
            // A device that stays silent after a freeze is still found out.
            mic.Tick(90);
            for (int i = 1; i <= 20; i++) mic.Tick(90 + i * .1);
            Assert.AreEqual(VoiceState.Failed, mic.State);
            Assert.AreEqual(1, feed.Releases);
        }

        [Test]
        public void MicrophoneChoicesNeverSubstituteAnotherDevice()
        {
            FaceSession.DeviceChoices(new[] { "A", "B" }, "", out string pick);
            Assert.IsNull(pick);
            FaceSession.DeviceChoices(new[] { "A" }, "", out pick);
            Assert.AreEqual("A", pick);
            FaceSession.DeviceChoices(new[] { "A" }, "B", out pick);
            Assert.IsNull(pick);
            var choices = FaceSession.DeviceChoices(new[] { "A", "A", "B", " " }, "B", out pick);
            Assert.AreEqual("B", pick);
            CollectionAssert.AreEqual(new[] { "B" }, choices);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator VoiceOpensOnlyOnCommandAndSurvivesModelChange()
        {
            var original = AvatarPreview.OpenPrefab;
            string dir = Path.Combine(Path.GetTempPath(), "StudioVoice-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic voice");
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            var host = new GameObject("Voice preview");
            host.SetActive(false);
            UnityEditor.EditorWindow window = null;
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.up, Vector3.right }, triangles = new[] { 0, 1, 2 } };
            mesh.AddBlendShapeFrame("jawOpen", 100, new[] { Vector3.up, Vector3.up, Vector3.up }, null, null);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var skin = new GameObject("Mouth").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                skin.sharedMaterial = new Material(Shader.Find("Standard"));
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                IAvatarBinding Named(string identity)
                {
                    var made = PrefabAdapter.Create(source);
                    return new AvatarBinding(made.Root, made.Animator, made.Eyes, made.Dispose, identity: identity);
                }
                AvatarPreview.OpenPrefab = () => Named("first");
                var preview = host.AddComponent<DailyTestPreview>();
                preview.External = () => Named("second");
                var store = preview.Store = new FaceStore(dir);
                var saved = store.LoadDaily();
                saved.mic = "remembered";
                saved.voiceGate = -50;
                saved.voiceStrength = 1.2f;
                Assert.True(store.SaveVoiceStrength("second", 2));
                Assert.True(store.SaveDaily(saved));
                int opens = 0;
                VoiceFeed feed = null;
                preview.OpenMic = name =>
                {
                    opens++;
                    return feed = new VoiceFeed { Endless = true };
                };
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.NotNull(preview.TrackingFace, preview.Status);
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(
                    Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                var root = window.rootVisualElement;
                Button Toggle() => root.Q<Button>("mic-toggle");
                void Click()
                {
                    if (!MicInput.Available)
                    {
                        Assert.False(Toggle().enabledInHierarchy && !preview.Voice.Active);
                        if (preview.Voice.Active) preview.StopVoice();
                        else Assert.True(preview.StartVoice(root.Q<DropdownField>("mics").value));
                        return;
                    }
                    Assert.True(Toggle().enabledInHierarchy);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = Toggle();
                    Toggle().SendEvent(submit);
                }
                double end = Time.realtimeSinceStartupAsDouble + 4;
                while (root.Q<DropdownField>("mics")?.enabledInHierarchy != true && Time.realtimeSinceStartupAsDouble < end) yield return null;
                // A remembered device is offered, never opened.
                Assert.Zero(opens);
                Assert.AreEqual("remembered", root.Q<DropdownField>("mics").value);
                Assert.AreEqual(-50, preview.Voice.Meter.Gate);
                // A model without its own value starts from the earlier shared one.
                Assert.AreEqual(1.2f, preview.Mouth.Strength);
                Assert.False(preview.StartVoice(" "));
                // While it is off, the mouth settings lead to it. In percent there.
                Assert.AreEqual(DisplayStyle.Flex, root.Q("speech-mic").style.display.value);
                Assert.AreEqual("攝影機與麥克風都未開啟。", root.Q("speech-mic").Q<Label>().text);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("vowel-go").style.display.value, "Not calibrated");
                Assert.AreEqual(Visibility.Visible, root.Q("voice-strength").Q(className: "unity-base-slider__text-field").resolvedStyle.visibility);
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = root.Q("mic-go");
                    root.Q("mic-go").SendEvent(submit);
                }
                Assert.AreEqual(DisplayStyle.Flex, root.Q("page-0").style.display.value);
                Assert.Zero(opens, "Only shown the way");
                float mix = preview.Mouth.Mix;
                Assert.AreEqual(Mathf.Round(mix * 100), root.Q<Slider>("voice-mix").value);
                root.Q<Slider>("voice-mix").value = 35;
                Assert.AreEqual(.35f, preview.Mouth.Mix, .0001f);
                preview.Mouth.Mix = mix;
                Click();
                Assert.AreEqual(1, opens);
                yield return null;
                yield return null;
                Assert.AreEqual(VoiceState.Live, preview.Voice.State);
                Assert.False(preview.StartVoice("other"));
                Assert.False(preview.TrackingFace.Camera.Active);
                // Voice alone moves the model. The camera and demo expressions stay off.
                Assert.True(preview.TrackingFace.Active && preview.TrackingFace.Webcam);
                float Weight() => preview.TrackingFace.Rig.Shapes[0].Renderer.GetBlendShapeWeight(0);
                end = Time.realtimeSinceStartupAsDouble + 3;
                while (Weight() < 30 && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.Greater(Weight(), 30);
                root.Q<DropdownField>("mouth-mode").index = (int)MouthMode.Camera;
                Assert.AreEqual(MouthMode.Camera, store.LoadDaily().mouth);
                end = Time.realtimeSinceStartupAsDouble + 3;
                while (Weight() > 0 && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.Zero(Weight());
                root.Q<DropdownField>("mouth-mode").index = (int)MouthMode.Voice;
                // Calibration needs a pause first, can be cancelled and never survives a stop.
                Assert.True(preview.StartVowels());
                yield return null;
                Assert.NotNull(preview.Voice.Vowels.Capture);
                Assert.Zero(preview.Voice.Vowels.Capture.Progress);
                preview.CancelVowels();
                Assert.IsNull(preview.Voice.Vowels.Capture);
                Assert.IsNull(store.LoadVowels(VowelSet.Mandarin));
                root.Q<DropdownField>("vowel-language").index = 1;
                Assert.AreSame(VowelSet.Japanese, preview.Voice.Vowels.Set);
                Assert.AreEqual("ja", store.LoadDaily().language);
                Assert.AreEqual(1, opens);
                Assert.True(preview.StartVowels());
                root.Q<Slider>("voice-strength").value = 150;
                root.Q<Slider>("mic-gate").value = -40;
                Assert.AreEqual(-40, preview.Voice.Meter.Gate);
                // Kept once the sliders rest, with the microphone still open.
                end = Time.realtimeSinceStartupAsDouble + .8;
                while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreEqual((-40f, 1.5f), (store.LoadDaily().voiceGate, store.LoadVoiceStrength("first", 0)));

                var session = preview.TrackingFace;
                preview.SelectSource(1);
                yield return null;
                yield return null;
                Assert.AreNotSame(session, preview.TrackingFace);
                Assert.AreEqual(1, opens);
                Assert.Zero(feed.Releases);
                Assert.True(preview.Voice.Active);
                Assert.True(preview.TrackingFace.Webcam);
                // Switching saves the old model's strength and applies the new one's.
                Assert.AreEqual(1.5f, store.LoadVoiceStrength("first", 0));
                Assert.AreEqual(2, preview.Mouth.Strength);
                preview.Mouth.Strength = .8f;
                end = Time.realtimeSinceStartupAsDouble + 3;
                while (Weight() < 30 && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.Greater(Weight(), 30);
                // Off works even before the panel has noticed the new model.
                Click();
                Assert.False(preview.Voice.Active);
                Assert.IsNull(preview.Voice.Vowels.Capture);
                Assert.False(preview.StartVowels());
                Assert.AreEqual(1, feed.Releases);
                Assert.AreEqual(-40, store.LoadDaily().voiceGate);
                Assert.AreEqual("remembered", store.LoadDaily().mic);
                Assert.AreEqual(1.2f, store.LoadDaily().voiceStrength);
                Assert.AreEqual(1.5f, store.LoadVoiceStrength("first", 0));
                Assert.AreEqual(.8f, store.LoadVoiceStrength("second", 0));
                Assert.AreEqual(MouthMode.Voice, store.LoadDaily().mouth);
                end = Time.realtimeSinceStartupAsDouble + 3;
                while (Weight() > 0 && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.Zero(Weight());

                Assert.True(preview.StartVoice("second"));
                yield return null;
                yield return null;
                Assert.AreEqual("second", store.LoadDaily().mic);
                host.SetActive(false);
                Assert.AreEqual(1, feed.Releases);
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.AreEqual(2, opens);
                Assert.False(preview.Voice.Active);
                Assert.AreSame(VowelSet.Japanese, preview.Voice.Vowels.Set);

                // After a loss, the button says that it opens the device again.
                Assert.True(preview.StartVoice("second"));
                feed.Alive = false;
                end = Time.realtimeSinceStartupAsDouble + 4;
                while (Toggle().text != "重新開啟" && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.AreEqual("重新開啟", Toggle().text);
                Assert.False(preview.Voice.Active);
                Assert.AreEqual(3, opens, "Never opened again without a click");

                // What could not be written is tried again by itself.
                var locks = Array.ConvertAll(Directory.GetFiles(dir, "*.json"), f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None));
                try
                {
                    Assert.Greater(locks.Length, 1);
                    preview.SetVoiceGate(-45);
                    preview.SetVoiceStrength(1.3f);
                    end = Time.realtimeSinceStartupAsDouble + 3;
                    while (!preview.PreferencesNotSaved && Time.realtimeSinceStartupAsDouble < end) yield return null;
                    Assert.True(preview.PreferencesNotSaved);
                }
                finally { foreach (var item in locks) item.Dispose(); }
                end = Time.realtimeSinceStartupAsDouble + 8;
                while (preview.PreferencesNotSaved && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.False(preview.PreferencesNotSaved);
                Assert.AreEqual((-45f, 1.3f), (store.LoadDaily().voiceGate, store.LoadVoiceStrength("second", 0)));
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = original;
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
