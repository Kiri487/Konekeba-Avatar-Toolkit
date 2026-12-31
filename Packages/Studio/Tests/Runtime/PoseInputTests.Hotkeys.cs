using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        sealed class FakeKeys : IHotkeySource
        {
            public Hotkey[] Keys;
            public int Down = -1, Holding = -1;
            public bool Closed;
            public bool Held(int index) => index == Holding;
            public bool Registered(int index) => index != (int)HotkeyAction.Center;
            public bool Pressed(int index)
            {
                if (Down != index) return false;
                Down = -1;
                return true;
            }
            public void Dispose() => Closed = true;
        }

        [Test]
        public void HotkeysNeedModifiersAndHaveOneOwner()
        {
            const int both = Hotkey.Control | Hotkey.Alt;
            Assert.True(Hotkey.TryCreate(KeyCode.P, both, out var key));
            Assert.AreEqual("Ctrl+Alt+P", key.ToString());
            Assert.True(Hotkey.TryCreate(KeyCode.F9, 0, out key));
            Assert.AreEqual("F9", key.ToString());
            Assert.True(Hotkey.TryCreate(KeyCode.Keypad3, Hotkey.Alt | Hotkey.Shift, out key));
            Assert.AreEqual("Alt+Shift+Num3", key.ToString());
            Assert.True(Hotkey.TryCreate(KeyCode.Keypad3, 0, out key));
            Assert.AreEqual("Num3", key.ToString());
            // Would steal typing, copying or system keys from other programs.
            foreach (var code in new[] { KeyCode.C, KeyCode.Alpha1, KeyCode.Delete })
            {
                Assert.False(Hotkey.TryCreate(code, 0, out _));
                Assert.False(Hotkey.TryCreate(code, Hotkey.Control, out _));
            }
            Assert.False(Hotkey.TryCreate(KeyCode.Return, both, out _));
            Assert.False(Hotkey.TryCreate(KeyCode.Mouse3, both, out _));
            Assert.AreEqual(Hotkey.Count, Hotkey.Defaults.Select(k => k.ToString()).Distinct().Count());
            // Files from before an action existed keep their keys. The new one never doubles another.
            var old = Hotkey.Defaults.Take((int)HotkeyAction.Hide).ToArray();
            Hotkey.TryCreate(KeyCode.F9, 0, out old[0]);
            Assert.AreEqual("F9,Ctrl+Alt+2,Ctrl+Alt+3,Ctrl+Alt+P,Ctrl+Alt+C,Ctrl+Alt+H", string.Join(",", Hotkey.Restore(old)));
            Hotkey.TryCreate(KeyCode.H, both, out old[1]);
            Assert.AreEqual("F9,Ctrl+Alt+H,Ctrl+Alt+3,Ctrl+Alt+P,Ctrl+Alt+C,", string.Join(",", Hotkey.Restore(old)));
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator HotkeysAreRememberedAndNeverOpenACameraByThemselves()
        {
            var original = AvatarPreview.OpenPrefab;
            var transport = AvatarOutput.OpenSender;
            var dir = Path.Combine(Path.GetTempPath(), "StudioHotkeys-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic hotkeys");
            var host = new GameObject("Hotkey preview");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                var guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                AvatarOutput.OpenSender = (go, texture) => new FakeSender();
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                FakeKeys keys = null;
                int opened = 0, starts = 0;
                preview.OpenKeys = k => { opened++; return keys = new FakeKeys { Keys = k }; };
                preview.Open = (session, name) =>
                {
                    starts++;
                    feed = new Feed();
                    return session.StartInput(() => feed, () => new Engine(), () => new Engine(), () => hand = new Engine(), name);
                };
                host.SetActive(true);
                yield return null;
                yield return null;
                IEnumerator Press(HotkeyAction action)
                {
                    keys.Down = (int)action;
                    yield return null;
                    yield return null;
                    Assert.AreEqual(-1, keys.Down);
                }

                // Off until switched on.
                Assert.False(preview.HotkeysEnabled);
                Assert.Zero(opened);
                preview.HotkeysEnabled = true;
                Assert.AreEqual(1, opened);
                Assert.AreEqual(HotkeyState.Ready, preview.StateOf(HotkeyAction.Pause));
                Assert.AreEqual(HotkeyState.Taken, preview.StateOf(HotkeyAction.Center));

                // Nothing was started by hand, so there is nothing to resume.
                yield return Press(HotkeyAction.Pause);
                Assert.Zero(starts);
                var current = preview.TrackingFace;
                Assert.True(preview.StartTracking("mock", TrackingMode.UpperBody));
                yield return Press(HotkeyAction.Pause);
                Assert.True(current.Paused && feed.Closed);
                Assert.AreEqual("mock", current.PausedDevice);
                yield return Press(HotkeyAction.Pause);
                Assert.True(current.Camera.Active);
                Assert.AreEqual(2, starts);
                Assert.AreEqual("mock", current.InputDevice);
                Assert.AreEqual(TrackingMode.UpperBody, current.Mode);
                // Stop is final.
                current.Reset();
                yield return Press(HotkeyAction.Pause);
                Assert.AreEqual(2, starts);

                // A camera that did not come back can be tried again with the same key.
                Assert.True(preview.StartTracking("mock", TrackingMode.UpperBody));
                yield return Press(HotkeyAction.Pause);
                var open = preview.Open;
                preview.Open = (session, name) => session.StartInput(() => throw new IOException("In use"), () => new Engine(), device: name);
                yield return Press(HotkeyAction.Pause);
                Assert.False(current.Camera.Active || current.Paused);
                preview.Open = open;
                yield return Press(HotkeyAction.Pause);
                Assert.True(current.Camera.Active);
                Assert.AreEqual("mock", current.InputDevice);
                current.Reset();

                // Framing follows the same rule as its buttons and needs a running output.
                yield return Press(HotkeyAction.CloseUp);
                Assert.Zero(preview.OutputShot);
                Assert.True(preview.StartOutput());
                yield return Press(HotkeyAction.CloseUp);
                Assert.AreEqual(3, preview.OutputShot);
                yield return Press(HotkeyAction.FullBody);
                Assert.AreEqual(1, preview.OutputShot);
                yield return Press(HotkeyAction.Hide);
                Assert.True(preview.OutputHidden);
                yield return Press(HotkeyAction.Hide);
                Assert.False(preview.OutputHidden);

                // Every change releases the old keys first.
                var before = keys;
                Hotkey.TryCreate(KeyCode.F9, 0, out var f9);
                Assert.True(preview.SetHotkey(HotkeyAction.Pause, f9, out _));
                Assert.True(before.Closed);
                Assert.AreEqual("F9", keys.Keys[(int)HotkeyAction.Pause].ToString());
                Assert.False(preview.SetHotkey(HotkeyAction.Center, f9, out var owner));
                Assert.AreEqual(HotkeyAction.Pause, owner.Action);
                Assert.False(preview.SetHotkey(HotkeyAction.Center, new Hotkey { key = 'C' }, out _));
                Assert.True(preview.SetHotkey(HotkeyAction.HalfBody, default, out _));
                Assert.True(preview.SetHotkey(HotkeyAction.Center, default, out _));
                Assert.AreEqual(HotkeyState.Off, preview.StateOf(HotkeyAction.Center));
                before = keys;
                preview.HotkeysSuspended = true;
                Assert.True(before.Closed);
                Assert.AreEqual(HotkeyState.Off, preview.StateOf(HotkeyAction.Pause));
                preview.HotkeysSuspended = false;
                Assert.False(keys.Closed);

                // A stance that had the key before the action existed keeps it.
                Assert.True(preview.SetHotkey(HotkeyAction.Hide, default, out _));
                Hotkey.TryCreate(KeyCode.H, Hotkey.Control | Hotkey.Alt, out var h);
                Assert.True(preview.SetHotkey(Stance.Natural, h, out _));
                var daily = Directory.GetFiles(dir, "*.json").Single(f => File.ReadAllText(f).Contains("prefabGuid"));
                var older = JsonUtility.FromJson<DailySettings>(File.ReadAllText(daily));
                older.hotkeys = older.hotkeys.Take((int)HotkeyAction.Hide).ToArray();
                preview.enabled = false;
                File.WriteAllText(daily, JsonUtility.ToJson(older));
                preview.enabled = true;
                yield return null;
                yield return null;
                Assert.Zero(preview.HotkeyFor(HotkeyAction.Hide).key);
                Assert.True(preview.HotkeyFor(Stance.Natural).Same(h));
                Assert.True(preview.SetHotkey(Stance.Natural, default, out _));

                // Stopping releases them, starting again restores them.
                preview.enabled = false;
                Assert.True(keys.Closed);
                preview.enabled = true;
                yield return null;
                yield return null;
                Assert.False(keys.Closed);
                Assert.AreEqual("F9", preview.HotkeyFor(HotkeyAction.Pause).ToString());
                Assert.Zero(preview.HotkeyFor(HotkeyAction.HalfBody).key);
                preview.HotkeysEnabled = false;
                Assert.True(keys.Closed);
                preview.ResetHotkeys();
                Assert.AreEqual("Ctrl+Alt+P", preview.HotkeyFor(HotkeyAction.Pause).ToString());

                // Files from before hotkeys existed, or with damaged ones, keep everything else.
                var file = Directory.GetFiles(dir, "*.json").Single(f => File.ReadAllText(f).Contains("prefabGuid"));
                foreach (var part in new[] { "", ",\"hotkeys\":[{\"key\":67}]" })
                {
                    File.WriteAllText(file, "{\"version\":1,\"slot\":0,\"prefabGuid\":\"\",\"device\":\"Old\",\"mode\":2" + part + "}");
                    var loaded = preview.Store.LoadDaily();
                    Assert.AreEqual("Old", loaded.device);
                    Assert.False(loaded.hotkeysOn);
                    Assert.AreEqual("Ctrl+Alt+1", loaded.hotkeys[0].ToString());
                    Assert.AreEqual(Enum.GetValues(typeof(Stance)).Length, loaded.stanceKeys.Length);
                    Assert.True(loaded.stanceKeys.All(x => x.key == 0) && !loaded.stanceKeysOff);
                }
                // Stances added later have no key yet. A damaged or doubled key loses only itself.
                File.WriteAllText(file, "{\"version\":1,\"slot\":0,\"prefabGuid\":\"\",\"device\":\"Old\",\"mode\":2," +
                    "\"stanceKeys\":[{\"key\":112},{\"key\":13},{\"key\":112},{\"key\":113}]}");
                var stances = preview.Store.LoadDaily().stanceKeys;
                Assert.AreEqual(Enum.GetValues(typeof(Stance)).Length, stances.Length);
                Assert.AreEqual("F1,,,F2", string.Join(",", stances.Take(4)));
                Assert.True(stances.Skip(4).All(x => x.key == 0));
            }
            finally
            {
                AvatarPreview.OpenPrefab = original;
                host.SetActive(false);
                AvatarOutput.OpenSender = transport;
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif

#if UNITY_EDITOR_WIN
        [UnityTest]
        public IEnumerator LivePageReadsANewKeyAndReportsConflicts()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioHotkeys-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic hotkey page");
            var host = new GameObject("Hotkey page");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: Guid.NewGuid().ToString("N"));
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                FakeKeys keys = null;
                preview.OpenKeys = k => keys = new FakeKeys { Keys = k };
                host.SetActive(true);
                yield return null;
                yield return null;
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
                Button key = root.Q<Button>("hotkey-3-key");
                void Press(KeyCode code, EventModifiers held)
                {
                    using var down = KeyDownEvent.GetPooled('\0', code, held);
                    down.target = key;
                    key.SendEvent(down);
                }
                root.Q<Foldout>("live-hotkeys").value = true;
                double end = Time.realtimeSinceStartupAsDouble + .5;
                while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                root.Q<Toggle>("hotkeys-on").value = true;
                Assert.True(preview.HotkeysEnabled);
                string Note() => root.Q<Label>("hotkey-note").text;
                const EventModifiers both = EventModifiers.Control | EventModifiers.Alt;

                // Registered keys are released while a new one is read.
                Click("hotkey-3-key");
                Assert.True(keys.Closed);
                Assert.AreEqual("請按下按鍵…", key.text);
                Press(KeyCode.LeftControl, EventModifiers.Control);
                Press(KeyCode.K, EventModifiers.Control);
                StringAssert.Contains("F 鍵", Note());
                Press(KeyCode.Alpha2, both);
                StringAssert.Contains("半身", Note());
                Assert.True(preview.HotkeysSuspended);
                Press(KeyCode.K, both);
                Assert.AreEqual("Ctrl+Alt+K", key.text);
                Assert.False(preview.HotkeysSuspended || keys.Closed);
                Assert.AreEqual("Ctrl+Alt+K", keys.Keys[3].ToString());
                // The fake reports the last key as taken by another program.
                StringAssert.Contains("坐姿置中", Note());

                Click("hotkey-3-key");
                Press(KeyCode.Escape, EventModifiers.None);
                Assert.AreEqual("Ctrl+Alt+K", key.text);
                Click("hotkey-3-key");
                Click("tab-2");
                Assert.False(preview.HotkeysSuspended);
                Click("tab-0");
                root.Q<Toggle>("hotkey-3").value = false;
                Assert.True(preview.Store.LoadDaily().hotkeys[3].off);
                Click("hotkey-3-clear");
                Assert.AreEqual("＋ 設定按鍵", key.text);
                Assert.False(root.Q<Button>("hotkey-3-clear").enabledInHierarchy);

                // An added framing gets a button and a key of its own.
                Click("shot-manage");
                Click("shot-add");
                Assert.AreEqual("畫面 4", root.Q<Button>("shot-4").text);
                root.Q<TextField>("shot-name-4").value = "胸上";
                Assert.AreEqual("胸上", root.Q<Button>("shot-4").text);
                root.Q<TextField>("shot-name-1").value = "站姿";
                Assert.AreEqual("站姿", root.Q<Button>("shot-1").text);
                root.Q<TextField>("shot-name-1").value = "";
                Assert.AreEqual("全身", root.Q<Button>("shot-1").text);
                Click("shot-done");
                key = root.Q<Button>("hotkey-shot-4-key");
                Click("hotkey-shot-4-key");
                Press(KeyCode.F6, EventModifiers.None);
                Assert.AreEqual("F6", key.text);
                Assert.AreEqual("畫面：胸上", root.Q<Toggle>("hotkey-shot-4").text);
                Click("shot-manage");
                Click("shot-remove-4");
                Click("question-no");
                Assert.NotNull(root.Q("shot-4"), "Asked first, and back in the list");
                Click("shot-remove-4");
                Click("question-yes");
                Click("shot-done");
                Assert.IsNull(root.Q("shot-4"));
                Assert.IsNull(root.Q("hotkey-shot-4"));
                Click("hotkey-0-key");
                window.Close();
                window = null;
                Assert.False(preview.HotkeysSuspended);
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

        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        // These keys reach the whole computer. Whatever happens in a test, none may stay down afterwards.
        // Windows drops a release while a protected program is in front, so it is repeated until it arrives.
        sealed class RealKeys : IDisposable
        {
            [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
            readonly System.Collections.Generic.HashSet<byte> down = new System.Collections.Generic.HashSet<byte>();

            public void Press(params byte[] keys)
            {
                foreach (byte key in keys)
                {
                    down.Add(key);
                    keybd_event(key, 0, 0, UIntPtr.Zero);
                }
            }

            public void Release()
            {
                foreach (byte key in down) keybd_event(key, 0, 2, UIntPtr.Zero);
            }

            public void Dispose()
            {
                for (int i = 0; i < 100 && down.Count > 0; i++)
                {
                    Release();
                    System.Threading.Thread.Sleep(20);
                    down.RemoveWhere(k => (GetAsyncKeyState(k) & 0x8000) == 0);
                }
                if (down.Count > 0) Debug.LogError("Keys still down: " + string.Join(", ", down));
            }
        }

        // Other programs must not lose a key that is used without modifiers.
        [UnityTest]
        public IEnumerator SingleKeysAreOnlyWatched()
        {
            const byte code = 0x87;
            var keys = new[] { new Hotkey { key = code } };
            using var first = new WindowsHotkeys(keys);
            using var second = new WindowsHotkeys(keys);
            Assert.True(first.Registered(0) && second.Registered(0), "Nobody owns it");
            Assert.True(RegisterHotKey(IntPtr.Zero, 77, 0x4000, code), "Free for other programs");
            UnregisterHotKey(IntPtr.Zero, 77);
            if (!CanSimulateKeys()) Assert.Ignore("Real key presses are switched off, or a protected window is in front.");
            IEnumerator Wait(double seconds)
            {
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end) yield return null;
            }
            using var real = new RealKeys();
            real.Press(code);
            yield return Wait(.2);
            bool one = first.Pressed(0), two = second.Pressed(0), again = first.Pressed(0), holding = first.Held(0);
            bool early;
            // Keys are opened again right after one was chosen, while it is still down.
            using (var third = new WindowsHotkeys(keys))
            {
                yield return Wait(.2);
                early = third.Pressed(0);
            }
            real.Release();
            Assert.True(one && two && holding);
            Assert.False(again || early);
            yield return Wait(.2);
            Assert.False(first.Held(0));
            real.Press(0x10, code);
            yield return Wait(.2);
            bool shifted = first.Pressed(0);
            real.Release();
            Assert.False(shifted, "Combinations belong to someone else");
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

        // Windows drops simulated keys while an elevated or protected program, such as some games, is in front.
        // They also reach whatever the user is typing in, so they are pressed only when asked for:
        // UnityEditor.SessionState.SetBool("Studio.RealKeys", true), until the Editor closes.
        static bool CanSimulateKeys()
        {
            if (!UnityEditor.SessionState.GetBool("Studio.RealKeys", false)) return false;
            GetWindowThreadProcessId(GetForegroundWindow(), out uint id);
            if (id == 0) return false;
            var process = OpenProcess(0x1000, false, id);
            if (process == IntPtr.Zero) return false;
            bool open = OpenProcessToken(process, 8, out var token);
            if (open) CloseHandle(token);
            CloseHandle(process);
            return open;
        }

        [UnityTest]
        public IEnumerator WindowsDeliversEachPressOnceAndFreesTheKey()
        {
            // F13 to F24 do nothing in other programs. Another test run may hold one, so take a free one.
            byte code = 0x87;
            const int both = Hotkey.Control | Hotkey.Alt;
            Hotkey[] Keys() => new[] { new Hotkey { key = code, modifiers = both }, new Hotkey { key = 0x70, off = true } };
            using var real = new RealKeys();
            bool Free() { using (var probe = new WindowsHotkeys(Keys())) return probe.Registered(0); }
            while (!Free() && code > 0x7C) code--;
            var keys = Keys();
            bool simulate = CanSimulateKeys();
            using (var first = new WindowsHotkeys(keys))
            {
                Assert.True(first.Registered(0));
                Assert.False(first.Registered(1));
                using (var second = new WindowsHotkeys(keys)) Assert.False(second.Registered(0));
                Assert.False(first.Pressed(0));
                if (simulate)
                {
                    Assert.False(first.Held(0));
                    real.Press(0x11, 0x12, code);
                    bool pressed = false;
                    double end = Time.realtimeSinceStartupAsDouble + 2;
                    while (!(pressed = first.Pressed(0)) && Time.realtimeSinceStartupAsDouble < end) yield return null;
                    bool holding = first.Held(0);
                    real.Release();
                    Assert.True(pressed && holding);
                    end = Time.realtimeSinceStartupAsDouble + 2;
                    while (first.Held(0) && Time.realtimeSinceStartupAsDouble < end) yield return null;
                    Assert.False(first.Held(0));
                    yield return null;
                    Assert.False(first.Pressed(0) || first.Pressed(1));
                }
            }
            for (int i = 0; i < 20; i++)
                using (var again = new WindowsHotkeys(keys)) Assert.True(again.Registered(0));
            if (!simulate) Assert.Ignore("Real key presses are switched off, or a protected window is in front. Registration was checked, key presses were not.");
        }
#endif
    }
}
