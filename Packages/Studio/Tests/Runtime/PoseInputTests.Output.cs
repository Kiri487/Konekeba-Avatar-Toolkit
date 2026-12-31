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
        sealed class FakeSender : IDisposable
        {
            public int Releases;
            public void Dispose() => Releases++;
        }

        [Test]
        public void OutputRateIgnoresDisplayRate()
        {
            foreach (double fps in new[] { 60, 144, 345 })
            {
                double next = 0;
                int count = 0;
                for (int i = 0; i < fps * 10; i++) if (AvatarOutput.Due(5 + i / fps, ref next)) count++;
                Assert.AreEqual(600, count, 3, fps + " FPS");
            }
            // A long stall never causes a burst of catch-up frames.
            double due = 0;
            Assert.True(AvatarOutput.Due(100, ref due));
            Assert.False(AvatarOutput.Due(100.001, ref due));
        }

        [Test]
        public void OutputViewTravelsWholeAndRejectsBadValues()
        {
            string name = "Konekeba.Test." + Guid.NewGuid().ToString("N");
            using var window = OutputViewLink.Create(name);
            using var editor = OutputViewLink.Create(name);
            Assert.False(editor.Poll(out var view));
            Assert.AreEqual(1, view.zoom);
            view.Orbit(new Vector2(100, 1000));
            Assert.AreEqual(30, view.yaw, .001f);
            Assert.AreEqual(85, view.pitch);
            view.pitch = 0;
            // The picture follows the pointer: half the height moves one unit at zoom 1.
            view.yaw = 0;
            view.Move(new Vector2(0, 540), 1080);
            Assert.Less(Vector3.Distance(Vector3.down, view.pan), .0001f);
            view.Scroll(1);
            Assert.Less(view.zoom, 1);
            view.Scroll(1000);
            Assert.AreEqual(.1f, view.zoom);
            window.Write(view);
            Assert.True(editor.Poll(out var read));
            Assert.AreEqual(view, read);
            view.zoom = float.NaN;
            window.Write(view);
            Assert.False(editor.Poll(out _));
            window.Write(OutputView.Default);
            Assert.True(editor.Poll(out read));
            Assert.AreEqual(OutputView.Default, read);
            // Nothing repeats, and the Editor can answer over the same block.
            Assert.False(editor.Poll(out _) || window.Poll(out _));
            view = new OutputView { zoom = .5f, yaw = 10 };
            editor.Write(view);
            Assert.False(editor.Poll(out _));
            Assert.True(window.Poll(out read));
            Assert.AreEqual(view, read);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator OutputIsTransparentAroundTheAvatarAndSurvivesModelChange()
        {
            var original = AvatarPreview.OpenPrefab;
            var transport = AvatarOutput.OpenSender;
            string dir = Path.Combine(Path.GetTempPath(), "StudioOutput-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic output");
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            var host = new GameObject("Output preview");
            host.SetActive(false);
            var read = new Texture2D(AvatarOutput.Width, AvatarOutput.Height, TextureFormat.RGBA32, false, true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                cube.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Unlit/Color")) { color = Color.red };
                IAvatarBinding Named(string identity)
                {
                    var made = PrefabAdapter.Create(source);
                    return new AvatarBinding(made.Root, made.Animator, made.Eyes, made.Dispose, identity: identity);
                }
                AvatarPreview.OpenPrefab = () => Named("first");
                var preview = host.AddComponent<DailyTestPreview>();
                preview.External = () => Named("second");
                var store = preview.Store = new FaceStore(dir);
                int opens = 0;
                FakeSender sender = null;
                RenderTexture sent = null;
                AvatarOutput.OpenSender = null;
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.NotNull(preview.TrackingFace, preview.Status);
                Assert.False(preview.StartOutput());
                AvatarOutput.OpenSender = (go, texture) => { opens++; sent = texture; return sender = new FakeSender(); };
                Assert.True(preview.StartOutput());
                Assert.True(preview.StartOutput());
                Assert.AreEqual(1, opens);

                Color32[] Pixels()
                {
                    var active = RenderTexture.active;
                    var flat = RenderTexture.GetTemporary(AvatarOutput.Width, AvatarOutput.Height, 0,
                        RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(sent, flat);
                    RenderTexture.active = flat;
                    read.ReadPixels(new Rect(0, 0, AvatarOutput.Width, AvatarOutput.Height), 0, 0);
                    RenderTexture.active = active;
                    RenderTexture.ReleaseTemporary(flat);
                    return read.GetPixels32();
                }
                void Check()
                {
                    var pixels = Pixels();
                    Assert.AreEqual(new Color32(0, 0, 0, 0), pixels[0]);
                    Assert.AreEqual(new Color32(0, 0, 0, 0), pixels[pixels.Length - 1]);
                    Assert.AreEqual(new Color32(255, 0, 0, 255),
                        pixels[AvatarOutput.Width * (AvatarOutput.Height / 2) + AvatarOutput.Width / 2]);
                }
                Check();
                // Shots move only the OBS camera. An unsaved change can be undone or stored.
                using var window = OutputViewLink.Create(preview.LinkName);
                var camera = preview.Output.GetComponent<Camera>();
                float whole = camera.orthographicSize, game = host.GetComponent<Camera>().orthographicSize;
                IEnumerator Settle()
                {
                    int frames = preview.Output.Frames + 2;
                    double end = Time.realtimeSinceStartupAsDouble + 3;
                    while (preview.Output.Frames < frames && Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                Assert.Zero(preview.OutputShot);
                Assert.False(preview.ShotChanged || preview.SaveShot());
                preview.ShowShot(4);
                Assert.Zero(preview.OutputShot);
                preview.ShowShot(2);
                yield return Settle();
                float half = camera.orthographicSize;
                Assert.Less(half, whole);
                Assert.True(window.Poll(out var view));
                preview.ShowShot(3);
                yield return Settle();
                Assert.Less(camera.orthographicSize, half);
                Assert.AreEqual(game, host.GetComponent<Camera>().orthographicSize);
                Assert.False(preview.ShotChanged);
                Assert.True(window.Poll(out var close));
                view = close;
                view.Orbit(new Vector2(100, 0));
                window.Write(view);
                yield return Settle();
                Assert.True(preview.ShotChanged);
                preview.ShowShot(3);
                yield return Settle();
                Assert.False(preview.ShotChanged);
                window.Write(view);
                yield return Settle();
                Assert.True(preview.SaveShot());
                Assert.False(preview.ShotChanged);
                Assert.AreEqual(view, store.LoadShots("first")[3]);
                Assert.False(store.LoadShots("first").ContainsKey(1));
                Assert.IsNull(store.LoadShots("second"));
                Assert.AreEqual(3, store.LoadDaily().shot);
                Assert.False(store.SaveShots("first", new System.Collections.Generic.Dictionary<int, OutputView> { [0] = view }));
                // An added framing starts with what is shown, also on models without their own.
                Assert.False(preview.AddShot(" "));
                Assert.True(preview.AddShot(" Waist "));
                Assert.AreEqual(4, preview.OutputShot);
                Assert.False(preview.ShotChanged);
                var added = AvatarPreview.MoreShots(preview.Daily)[0];
                Assert.AreEqual("Waist", added.name);
                Assert.True(preview.SetHotkey(added, new Hotkey { key = 0x78 }, out _));
                Assert.False(preview.SetHotkey(HotkeyAction.Pause, new Hotkey { key = 0x78 }, out var user));
                Assert.AreSame(added, user.Shot);
                var wider = view;
                wider.Scroll(-2);
                window.Write(wider);
                yield return Settle();
                Assert.True(preview.ShotChanged && preview.SaveShot());
                Assert.AreEqual(wider, store.LoadShots("first")[4]);
                Assert.AreEqual(view, store.LoadShots("first")[3]);
                Assert.True(preview.RenameShot(1, "Whole"));
                Assert.False(preview.RenameShot(4, ""));
                Assert.AreEqual("Whole", AvatarPreview.ShotName(store.LoadDaily(), 1));
                Assert.AreEqual("F9", AvatarPreview.MoreShots(store.LoadDaily())[0].key.ToString());
                preview.ShowShot(3);
                preview.ShowShot(4);
                Assert.True(preview.RemoveShot(4));
                Assert.Zero(preview.OutputShot);
                preview.ShowShot(4);
                Assert.Zero(preview.OutputShot, "Gone");
                // A number is never used twice, so nothing of the removed one comes back.
                Assert.True(preview.AddShot("Next"));
                Assert.AreEqual(5, preview.OutputShot);
                for (int i = 1; i < AvatarPreview.MaxMoreShots; i++) Assert.True(preview.AddShot("More " + i));
                Assert.False(preview.AddShot("Too many"));
                foreach (var slot in AvatarPreview.MoreShots(preview.Daily).ToArray()) Assert.True(preview.RemoveShot(slot.id));
                Assert.False(preview.RemoveShot(1));
                Assert.True(preview.RenameShot(1, ""));
                preview.ShowShot(3);
                yield return Settle();
                // Switching models keeps the same sender and texture.
                var first = preview.TrackingFace;
                preview.SelectSource(1);
                yield return null;
                yield return null;
                Assert.AreNotSame(first, preview.TrackingFace, preview.Status);
                Assert.True(preview.Outputting);
                Assert.AreSame(sent, preview.Output.Texture);
                Assert.AreEqual(1, opens);
                Assert.Zero(sender.Releases);
                // The other model starts from its own close-up, not the saved one.
                yield return Settle();
                Assert.AreEqual(3, preview.OutputShot);
                Assert.False(preview.ShotChanged);
                Assert.True(window.Poll(out var other));
                Assert.Zero(other.yaw);
                preview.ShowShot(1);
                while (preview.Fading) yield return null;
                yield return Settle();
                Check();
                preview.ShowShot(3);
                preview.SelectSource(0);
                yield return null;
                yield return Settle();
                Assert.True(window.Poll(out other));
                Assert.AreEqual(view, other);

                // Hiding fades only what OBS gets and keeps sending. Color and alpha fall together.
                preview.ShowShot(1);
                while (preview.Fading) yield return null;
                yield return Settle();
                Color32 Middle() => Pixels()[AvatarOutput.Width * (AvatarOutput.Height / 2) + AvatarOutput.Width / 2];
                preview.Clock = 100;
                yield return Settle();
                Assert.AreEqual(new Color32(255, 0, 0, 255), Middle());
                preview.HideOutput(true);
                Assert.True(preview.OutputHidden);
                preview.Clock += .15;
                yield return Settle();
                var faint = Middle();
                Assert.AreEqual(128, faint.a, 3);
                Assert.That(faint.r, Is.InRange(100, 200));
                Assert.Zero(faint.g + faint.b);
                preview.Clock += .3;
                yield return Settle();
                Assert.True(Array.TrueForAll(Pixels(), p => p.r + p.g + p.b + p.a == 0));
                Assert.True(preview.Outputting && preview.TrackingFace != null);
                Assert.Zero(sender.Releases);
                // The framing can be prepared meanwhile.
                preview.ShowShot(3);
                yield return Settle();
                Assert.False(preview.ShotChanged);
                preview.ShowShot(1);
                preview.HideOutput(false);
                preview.Clock += .3;
                yield return Settle();
                Check();
                preview.ShowShot(3);
                preview.HideOutput(true);
                preview.Clock = null;

                // The way out is where the way in was. While the output runs, it asks first.
                var type = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
                var ending = type.GetField("EndPlay", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                var really = ending.GetValue(null);
                var panel = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(type);
                try
                {
                    int ended = 0;
                    ending.SetValue(null, (Action)(() => ended++));
                    panel.Show();
                    var root = panel.rootVisualElement;
                    void Press(string id)
                    {
                        var button = root.Q<Button>(id);
                        Assert.True(button.enabledInHierarchy, id);
                        using var submit = NavigationSubmitEvent.GetPooled();
                        submit.target = button;
                        button.SendEvent(submit);
                    }
                    double until = Time.realtimeSinceStartupAsDouble + .6;
                    while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                    // Started with the same button, which then has the focus.
                    var stop = root.Q<Button>("output-toggle");
                    stop.Focus();
                    yield return null;
                    yield return null;
                    Assert.AreSame(stop, root.focusController.focusedElement);
                    var frame = stop.resolvedStyle.borderTopColor;
                    Assert.Greater(frame.r, frame.g + .2f, "Red, not grey");
                    var end = root.Q("end");
                    StringAssert.StartsWith("角色已隱藏，輸出仍在進行。", root.Q<Label>("live-hint").text);
                    var devices = root.Q<DropdownField>("devices");
                    devices.choices = new System.Collections.Generic.List<string> { "Synthetic" };
                    devices.SetValueWithoutNotify("Synthetic");
                    foreach (var (hidden, says) in new[] { (false, "輸出中，攝影機未開啟。"), (true, "角色已隱藏，輸出仍在進行。\n已就緒，攝影機未開啟。") })
                    {
                        preview.HideOutput(hidden);
                        until = Time.realtimeSinceStartupAsDouble + .4;
                        while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                        Assert.AreEqual(says, root.Q<Label>("live-hint").text);
                    }
                    Assert.AreEqual(DisplayStyle.None, root.Q("begin").resolvedStyle.display);
                    Assert.LessOrEqual(root.Q("output-hide").worldBound.xMax, end.worldBound.xMin);
                    Assert.LessOrEqual(end.worldBound.xMax, root.worldBound.xMax);
                    Press("end");
                    Assert.Zero(ended);
                    Press("question-no");
                    Assert.Zero(ended);
                    Press("end");
                    Press("question-yes");
                    Assert.AreEqual(1, ended);
                    // Over a box the character can still be hidden, and nothing else behind it be reached.
                    IEnumerator Settled()
                    {
                        until = Time.realtimeSinceStartupAsDouble + .3;
                        while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                    }
                    Press("shot-manage");
                    yield return Settled();
                    Assert.True(root.Q("question").Contains((VisualElement)root.focusController.focusedElement), "For Escape");
                    Assert.False(end.enabledInHierarchy || root.Q("tab-0").enabledInHierarchy);
                    var hide = root.Q("output-hide");
                    Assert.AreSame(hide, root.panel.Pick(hide.worldBound.center), "Not covered");
                    Assert.True(preview.OutputHidden);
                    Press("output-hide");
                    Assert.False(preview.OutputHidden);
                    Press("output-hide");
                    Assert.True(preview.OutputHidden);
                    using (var key = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None))
                    {
                        key.target = root.focusController.focusedElement;
                        ((VisualElement)root.focusController.focusedElement).SendEvent(key);
                    }
                    Assert.IsNull(root.Q("question"));
                    Assert.True(end.enabledInHierarchy && root.Q("tab-0").enabledInHierarchy);
                    preview.StopOutput();
                    Press("end");
                    Assert.AreEqual(2, ended, "Nothing to lose without an output");
                    // The tracking program failed, not the camera.
                    LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Face tracking stopped"));
                    preview.Open = (session, name) => session.StartInput(() => new Feed(), () => throw new EndOfStreamException(), device: name);
                    Assert.True(preview.StartTracking("Synthetic", TrackingMode.Face));
                    until = Time.realtimeSinceStartupAsDouble + 4;
                    while (preview.TrackingFace.Camera.Active && Time.realtimeSinceStartupAsDouble < until) yield return null;
                    yield return Settled();
                    StringAssert.StartsWith("追蹤程式中斷，請再試一次。", root.Q<Label>("live-hint").text);
                }
                finally
                {
                    ending.SetValue(null, really);
                    panel.Close();
                }
                Assert.AreEqual(1, sender.Releases);
                Assert.False(preview.Outputting || preview.OutputHidden);
                Assert.True(preview.OutputWasHidden, "The next start shows it again, which the panel says");
                preview.HideOutput(true);
                Assert.False(preview.OutputHidden, "Nothing to hide");
                yield return null;
                Assert.False(sent);
                AvatarOutput.OpenSender = (go, texture) => throw new InvalidOperationException();
                LogAssert.Expect(LogType.Warning, "Output failed: InvalidOperationException");
                Assert.False(preview.StartOutput());
                Assert.False(preview.Outputting);

                // Leaving the preview always releases the sender.
                AvatarOutput.OpenSender = (go, texture) => sender = new FakeSender();
                Assert.True(preview.StartOutput());
                Assert.False(preview.OutputHidden || preview.OutputWasHidden, "Starts in view");
                host.SetActive(false);
                Assert.AreEqual(1, sender.Releases);

                // The next session starts with the saved framing of the chosen shot, not with an old one.
                window.Dispose();
                yield return null;
                UnityEngine.Object.Destroy(host);
                AvatarPreview.OpenPrefab = () => Named("first");
                host = new GameObject("Next preview");
                host.SetActive(false);
                preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.AreEqual(3, preview.OutputShot);
                Assert.False(preview.ShotChanged);
                Assert.True(preview.StartOutput());
                yield return Settle();
                Assert.False(preview.ShotChanged);
                using (var fresh = OutputViewLink.Create(preview.LinkName))
                {
                    Assert.True(fresh.Poll(out other), "A window opened later gets it");
                    Assert.AreEqual(view, other);
                    // One that is open already keeps what it shows.
                    preview.StopOutput();
                    yield return null;
                    var moved = view;
                    moved.Orbit(new Vector2(60, 0));
                    fresh.Write(moved);
                    Assert.True(preview.StartOutput());
                    yield return Settle();
                    Assert.True(preview.ShotChanged);
                    preview.StopOutput();
                }
            }
            finally
            {
                AvatarPreview.OpenPrefab = original;
                AvatarOutput.OpenSender = transport;
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                UnityEngine.Object.Destroy(read);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
