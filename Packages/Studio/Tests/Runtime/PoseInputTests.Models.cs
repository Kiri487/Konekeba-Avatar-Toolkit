using System;
using System.Collections;
using System.IO;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        sealed class Talker : IFaceEngine
        {
            public bool Detect(byte[] rgb, int w, int h, long time, float[] data)
            {
                data[(int)FaceChannel.JawOpen] = .8f;
                return true;
            }
            public void Dispose() { }
        }

        [Test]
        public void ABlockedApplicationIsNeitherAStalledCameraNorALostFace()
        {
            camera.Start(() => feed, () => face, 0);
            Tick(1, 1);
            camera.Skip(6);
            Tick(7.5);
            Assert.True(camera.Active);
            Tick(12);
            Assert.False(camera.Active, "A real stall still ends the input");

            var motion = new FaceMotion();
            var input = new float[FaceGeometry.SampleSize];
            input[(int)FaceChannel.JawOpen] = 1;
            Assert.True(motion.Accept(0, 1, 1, 1, input));
            for (int i = 0; i < 20; i++) motion.Tick(1, .05f);
            var next = new FaceMotion();
            next.Continue(motion);
            next.Skip(6);
            next.Tick(7.2, .05f);
            Assert.AreEqual(FaceState.Holding, next.State);
            Assert.AreEqual(motion.Output[(int)FaceChannel.JawOpen], next.Output[(int)FaceChannel.JawOpen]);
            Assert.False(next.Accept(0, 1, 7.2, 7.2, input), "Old results stay old");
            next.Tick(9, .05f);
            Assert.AreEqual(FaceState.Lost, next.State);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator TrackingContinuesOnTheNextModel()
        {
            var originalModel = AvatarPreview.OpenModel;
            var originalPrefab = AvatarPreview.OpenPrefab;
            var transport = AvatarOutput.OpenSender;
            var dir = Path.Combine(Path.GetTempPath(), "StudioModels-" + Guid.NewGuid().ToString("N"));
            var host = new GameObject("Models");
            host.SetActive(false);
            var shelf = new GameObject("Shelf");
            shelf.SetActive(false);
            var sources = new GameObject[3];
            var avatars = new Avatar[3];
            var materials = new Material[3];
            var ids = new string[3];
            var read = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            try
            {
                var colors = new[] { Color.red, Color.blue, Color.green };
                for (int i = 0; i < 3; i++)
                {
                    sources[i] = new GameObject("Model " + i);
                    // The last one has no shoulder bones, so its arms cannot follow.
                    avatars[i] = AvatarPreviewTests.Skeleton(sources[i], i < 2, fullHands: true);
                    sources[i].AddComponent<Animator>().avatar = avatars[i];
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.transform.SetParent(sources[i].transform, false);
                    materials[i] = new Material(Shader.Find("Unlit/Color")) { color = colors[i] };
                    cube.GetComponent<Renderer>().sharedMaterial = materials[i];
                    // Hidden by a parent, so only the loaded copy is in the picture.
                    sources[i].transform.SetParent(shelf.transform, false);
                    ids[i] = Guid.NewGuid().ToString("N");
                }
                int delay = 0;
                IAvatarBinding Create(string id)
                {
                    int i = Array.IndexOf(ids, id);
                    if (i < 0) throw new InvalidDataException("Missing model file");
                    if (delay > 0) Thread.Sleep(delay);
                    return PrefabAdapter.Create(sources[i], guid: id);
                }
                AvatarPreview.OpenPrefab = () => Create(ids[0]);
                AvatarPreview.OpenModel = Create;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                int opens = 0;
                preview.Open = (s, name) => s.StartInput(() => { opens++; return feed; }, () => new Talker(), () => body, () => hand, name);
                RenderTexture sent = null;
                AvatarOutput.OpenSender = (go, texture) => { sent = texture; return new FakeSender(); };
                host.SetActive(true);
                yield return null;
                yield return null;
                IEnumerator Run(Func<bool> done)
                {
                    double end = Time.realtimeSinceStartupAsDouble + 6;
                    while (!done() && Time.realtimeSinceStartupAsDouble < end)
                    {
                        feed.Next = 100;
                        yield return null;
                    }
                    Assert.True(done(), preview.Status + " | " + preview.TrackingFace?.Camera.Status);
                }
                Color32 Middle()
                {
                    var active = RenderTexture.active;
                    var flat = RenderTexture.GetTemporary(sent.width, sent.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(sent, flat);
                    RenderTexture.active = flat;
                    read.ReadPixels(new Rect(sent.width / 2, sent.height / 2, 1, 1), 0, 0);
                    RenderTexture.active = active;
                    RenderTexture.ReleaseTemporary(flat);
                    return read.GetPixels32()[0];
                }
                var character = preview.WornCharacter;
                var first = preview.WornOutfit;
                Assert.True(preview.StartOutput());
                Assert.True(preview.StartTracking("mock", TrackingMode.Full));
                const int jaw = (int)FaceChannel.JawOpen;
                yield return Run(() => preview.TrackingFace.InputReady && preview.TrackingFace.Torso.Shoulders &&
                    preview.TrackingFace.Motion.Output[jaw] > .7f);
                preview.TrackingFace.CenterTorso();
                yield return Run(() => preview.TrackingFace.Torso.Calibrated);
                yield return Run(() => preview.Hands.Tracking);

                // The load takes longer than a lost face is held.
                var old = preview.TrackingFace;
                var camera = old.Camera;
                var torso = old.Torso;
                old.Motion.Profile.arms.fade = .33f;
                float open = old.Motion.Output[jaw];
                double before = old.Now;
                delay = 1000;
                preview.Clock = 100;
                preview.AddOutfit(character, "Second", ids[1], null);
                feed.Next = 100;
                yield return new WaitUntil(() => preview.TrackingFace != old);
                var next = preview.TrackingFace;
                Assert.AreSame(camera, next.Camera);
                Assert.AreSame(torso, next.Torso);
                Assert.True(next.Active && next.Webcam && next.Camera.Active && next.Torso.Calibrated);
                Assert.AreEqual(TrackingMode.Full, next.Mode);
                Assert.AreEqual("mock", next.InputDevice);
                Assert.AreNotSame(old.Motion.Profile, next.Motion.Profile);
                Assert.True(next.Motion.Profile.arms.Active);
                Assert.AreEqual(open, next.Motion.Output[jaw], .1f, "The mouth must not close");
                Assert.False(old.Active || old.Camera.Active || feed.Closed);
                Assert.AreEqual(1, opens);

                // The old model stays in the picture until the new one follows, then fades.
                Assert.True(preview.Fading);
                int frames = preview.Output.Frames;
                yield return Run(() => preview.Output.Frames > frames + 1);
                Assert.AreEqual(new Color32(255, 0, 0, 255), Middle());
                // Results made after the change really reach the new model.
                double changed = next.Now;
                Assert.Greater(changed, before + 1, "Time goes on");
                yield return Run(() => next.Motion.State == FaceState.Live && next.Motion.Last > changed &&
                    camera.Pose.Time > changed && camera.Pose.Fresh(next.Now) && preview.Hands.Tracking);
                Assert.True(next.Followed(changed));
                frames = preview.Output.Frames;
                yield return Run(() => preview.Output.Frames > frames + 1);
                preview.Clock = 100.15;
                frames = preview.Output.Frames;
                yield return Run(() => preview.Output.Frames > frames + 1);
                var mixed = Middle();
                Assert.True(mixed.r > 100 && mixed.b > 100 && mixed.a >= 254, mixed.ToString());
                preview.Clock = 101;
                frames = preview.Output.Frames;
                yield return Run(() => preview.Output.Frames > frames + 1);
                Assert.AreEqual(new Color32(0, 0, 255, 255), Middle());
                Assert.False(preview.Fading);
                preview.Clock = null;
                delay = 0;

                // A failed load leaves everything running, without a fade.
                preview.AddOutfit(character, "Broken", "0123456789abcdef0123456789abcdef", null);
                yield return null;
                yield return null;
                Assert.True(preview.LoadFailed);
                Assert.AreSame(next, preview.TrackingFace);
                Assert.True(next.Camera.Active);
                Assert.False(preview.Fading);

                // A model without usable arms does not switch them off for the ones after it.
                preview.AddOutfit(null, "Third", ids[2], null);
                yield return new WaitUntil(() => preview.TrackingFace != next);
                Assert.IsNull(preview.Hands);
                Assert.True(preview.TrackingFace.Camera.Active);
                Assert.False(preview.TrackingFace.Motion.Profile.arms.modeEnabled);
                for (int i = 0; i < 4; i++)
                {
                    var previous = preview.TrackingFace;
                    preview.Wear(character, i % 2 == 0 ? first : character.outfits[1]);
                    yield return new WaitUntil(() => preview.TrackingFace != previous);
                }
                Assert.AreSame(camera, preview.TrackingFace.Camera);
                Assert.True(preview.TrackingFace.Motion.Profile.arms.modeEnabled);
                double again = preview.TrackingFace.Now;
                yield return Run(() => preview.TrackingFace.Followed(again) && preview.Hands.Tracking);
                Assert.AreEqual(1, opens);
                preview.Wear(character, first);
                yield return new WaitUntil(() => preview.WornOutfit == first);
                Assert.AreEqual(.33f, preview.TrackingFace.Motion.Profile.arms.fade, "Settings stay with their model");

                // A paused camera stays paused and can be resumed on the next model.
                preview.TrackingFace.PauseCamera();
                Assert.AreEqual(1, feed.Releases);
                var paused = preview.TrackingFace;
                preview.Wear(character, character.outfits[1]);
                yield return new WaitUntil(() => preview.TrackingFace != paused);
                Assert.True(preview.TrackingFace.Paused && !preview.TrackingFace.Camera.Active);
                Assert.AreEqual("mock", preview.TrackingFace.PausedDevice);
                Assert.AreEqual(1, opens);

                // Closing in the middle of a fade leaves nothing behind.
                Assert.True(preview.Fading);
                preview.enabled = false;
                yield return null;
                Assert.False(preview.Fading);
            }
            finally
            {
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarOutput.OpenSender = transport;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(shelf);
                foreach (var source in sources) UnityEngine.Object.Destroy(source);
                foreach (var avatar in avatars) UnityEngine.Object.Destroy(avatar);
                foreach (var material in materials) UnityEngine.Object.Destroy(material);
                UnityEngine.Object.Destroy(read);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
