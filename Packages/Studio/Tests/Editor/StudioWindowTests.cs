using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Studio.Validation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Studio.Tests
{
    public class StudioWindowTests
    {
        [TestCase(1920, 1080)]
        [TestCase(1080, 1920)]
        [TestCase(600, 600)]
        [TestCase(240, 180)]
        public void FullBodyIsCentredAndFitsTheView(int width, int height)
        {
            foreach (float span in new[] { .5f, 1.8f, 3.2f })
            {
                var size = new Vector2(span, 1.8f);
                var layout = new PreviewLayout(width, height, size);
                var body = layout.Body;
                Assert.GreaterOrEqual(body.xMin, 0);
                Assert.GreaterOrEqual(body.yMin, 0);
                Assert.LessOrEqual(body.xMax, width);
                Assert.LessOrEqual(body.yMax, height);
                Assert.AreEqual(body.height, height * size.y / (2 * layout.HalfHeight), .01f);
                Assert.AreEqual(width * .5f, body.center.x, .01f);
                Assert.AreEqual(height * .5f, body.center.y, .01f);
            }
        }

        [Test]
        public void EveryExpressionHasItsOwnChineseName()
        {
            var names = Enumerable.Range(1, FaceMotion.Angles - 1).Select(i => (FaceChannel)i)
                .Where(FaceMotion.Active).Select(StudioWindow.ChannelName).ToArray();
            CollectionAssert.AllItemsAreUnique(names);
            foreach (var name in names) Assert.False(name.Any(c => c < 128), name);
            Assert.AreEqual("左眼閉合", StudioWindow.ChannelName(FaceChannel.EyeBlinkLeft));
            Assert.AreEqual("嘴巴往右", StudioWindow.ChannelName(FaceChannel.MouthRight));
        }

        [Test]
        public void CameraSelectionRejectsMissingAndAmbiguousNames()
        {
            var names = new[] { "A", "B", "A", "", "C" };
            var choices = FaceSession.DeviceChoices(names, "A", out string selected);
            CollectionAssert.AreEqual(new[] { "B", "C" }, choices);
            Assert.IsNull(selected);
            FaceSession.DeviceChoices(names, "C", out selected);
            Assert.AreEqual("C", selected);
            FaceSession.DeviceChoices(new[] { "B" }, "C", out selected);
            Assert.IsNull(selected);
            FaceSession.DeviceChoices(new[] { "B" }, "", out selected);
            Assert.AreEqual("B", selected);
            FaceSession.DeviceChoices(names, "", out selected);
            Assert.IsNull(selected);
        }

        [Test]
        public void DailySettingsDefaultRecoverAndProtectNewerData()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioDaily-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var settings = store.LoadDaily();
                Assert.AreEqual(-1, settings.slot);
                Assert.AreEqual(TrackingMode.Full, settings.mode);
                Assert.IsEmpty(settings.device);
                Assert.False(Directory.Exists(dir));
                settings.device = "Synthetic 1";
                settings.mode = TrackingMode.UpperBody;
                Assert.True(store.SaveDaily(settings));
                var file = Directory.GetFiles(dir, "*.json").Single();
                settings.mode = (TrackingMode)(-1);
                Assert.False(store.SaveDaily(settings));
                Assert.AreEqual(TrackingMode.UpperBody, store.LoadDaily().mode);
                settings.mode = TrackingMode.Face;
                settings.device = "Synthetic 2";
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.False(store.SaveDaily(settings));
                Assert.AreEqual("Synthetic 1", store.LoadDaily().device);
                Assert.True(store.SaveDaily(settings));
                File.WriteAllText(file, "{");
                Assert.AreEqual("Synthetic 1", store.LoadDaily().device);
                Assert.True(store.SaveDaily(settings));
                Assert.AreEqual("Synthetic 2", store.LoadDaily().device);
                File.WriteAllText(file, "{\"version\":0}");
                Assert.AreEqual("Synthetic 1", store.LoadDaily().device);
                // Files written before microphone support omit its fields.
                File.WriteAllText(file, "{\"version\":1,\"slot\":0,\"prefabGuid\":\"\",\"device\":\"Old\",\"mode\":2}");
                Assert.AreEqual("Old", store.LoadDaily().device);
                Assert.IsEmpty(store.LoadDaily().mic);
                Assert.AreEqual(VoiceMeter.DefaultGate, store.LoadDaily().voiceGate);
                Assert.AreEqual(MouthMode.Hybrid, store.LoadDaily().mouth);
                Assert.AreEqual(MouthMixer.DefaultMix, store.LoadDaily().voiceMix);
                Assert.AreEqual(1, store.LoadDaily().voiceStrength);
                Assert.AreEqual("zh", store.LoadDaily().language);
                Assert.AreEqual(1.5f, store.LoadVoiceStrength("model", 1.5f));
                Assert.True(store.SaveVoiceStrength("model", .5f));
                Assert.AreEqual(.5f, store.LoadVoiceStrength("model", 1.5f));
                Assert.AreEqual(1.5f, store.LoadVoiceStrength("other", 1.5f));
                Assert.False(store.SaveVoiceStrength("model", float.NaN));
                Assert.False(store.SaveVoiceStrength(null, 1));
                settings.voiceGate = 0;
                Assert.False(store.SaveDaily(settings));
                settings.voiceGate = VoiceMeter.DefaultGate;
                // Files written before these settings existed keep the previous behaviour.
                Assert.False(store.LoadDaily().hairOff || store.LoadDaily().hairHands || store.LoadDaily().deviceDefaults ||
                    store.LoadDaily().fadeOff);
                Assert.Zero(store.LoadDaily().resolution);
                settings.resolution = 3;
                Assert.False(store.SaveDaily(settings));
                settings.resolution = 0;
                const string future = "{\"version\":2}";
                File.WriteAllText(file, future);
                Assert.AreEqual(-1, store.LoadDaily().slot);
                Assert.IsEmpty(store.LoadDaily().device);
                Assert.False(store.SaveDaily(settings));
                Assert.AreEqual(future, File.ReadAllText(file));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void OnlyTheOutputWindowOfThisProjectIsFound()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioTwins-" + Guid.NewGuid().ToString("N"));
            var name = "StudioTwin" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe";
            string own = Path.Combine(dir, "One", name), other = Path.Combine(dir, "Two", name), idle = Path.Combine(dir, "Three", name);
            var link = Path.Combine(dir, "連結");
            var started = new System.Collections.Generic.List<System.Diagnostics.Process>();
            System.Diagnostics.Process Start(string file, string arguments) => System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true });
            try
            {
                foreach (var file in new[] { own, other, idle })
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    // Any program without a window that waits by itself.
                    File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), file);
                    if (file != idle) started.Add(Start(file, "-n 60 127.0.0.1"));
                }
                CollectionAssert.AreEqual(new[] { started[0].Id }, StudioWindow.Running(own).Select(p => p.Id));
                CollectionAssert.AreEqual(new[] { started[1].Id }, StudioWindow.Running(other.ToUpperInvariant()).Select(p => p.Id));
                Assert.IsEmpty(StudioWindow.Running(idle));
                // A project may lie in a folder that is a link to another one.
                using (var make = Start("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(idle)}\"")) make.WaitForExit();
                var linked = Path.Combine(link, name);
                started.Add(Start(linked, "-n 60 127.0.0.1"));
                CollectionAssert.AreEqual(new[] { started[2].Id }, StudioWindow.Running(linked).Select(p => p.Id));
                CollectionAssert.AreEqual(new[] { started[2].Id }, StudioWindow.Running(idle).Select(p => p.Id));
                Assert.False(StudioWindow.Runs(started[0].Id, linked));
                // Looked up every two seconds while streaming, so it has to fit into a frame.
                var times = new System.Collections.Generic.List<double>();
                for (int i = 0; i < 9; i++)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    Assert.True(StudioWindow.Runs(started[2].Id, linked));
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                TestContext.WriteLine($"Lookup: median {times[4]:0.000} ms, longest {times[8]:0.000} ms");
                Assert.Less(times[4], 2);
                Assert.False(StudioWindow.Runs(started[1].Id, own) || StudioWindow.Runs(int.MaxValue, own));
            }
            finally
            {
                foreach (var process in started)
                    using (process)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                if (Directory.Exists(link)) Directory.Delete(link);
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void DroppedFilesAreRecognisedByType()
        {
            Assert.True(StudioWindow.ModelSource("C:/Models/Dress.vrm", out var name, out var guid, out var path));
            Assert.AreEqual("Dress", name);
            Assert.IsEmpty(guid);
            Assert.True(Path.IsPathRooted(path));
            foreach (var file in new[] { "", "C:/Models/Dress.fbx", "Assets/Missing-3f1c.fbx", "Assets/Missing-3f1c.prefab", "C:/Outside/Dress.prefab" })
                Assert.False(StudioWindow.ModelSource(file, out _, out _, out _), file);
        }

        [TestCase("Upper_arm_OFF", true, ShapeKind.Shrink)]
        [TestCase("Upper_leg_01_OFF", true, ShapeKind.Shrink)]
        [TestCase("Knee_OFF_left", true, ShapeKind.Shrink)]
        [TestCase("Shrink_Chest", false, ShapeKind.Shrink)]
        [TestCase("胸_縮小", false, ShapeKind.Shrink)]
        [TestCase("Leg_slim", true, ShapeKind.Figure)]
        [TestCase("High_heel", true, ShapeKind.Figure)]
        [TestCase("Breast_big", false, ShapeKind.Figure)]
        [TestCase("upperarm_shrink", true, ShapeKind.Shrink)]
        [TestCase("Leg_brown", true, ShapeKind.Figure)]
        [TestCase("じと目", true, ShapeKind.None)]
        [TestCase("ウィンク右", true, ShapeKind.None)]
        [TestCase("Ribs", true, ShapeKind.Figure)]
        [TestCase("Ribs", false, ShapeKind.None)]
        [TestCase("other_earOFF", false, ShapeKind.None)]
        [TestCase("eye_pupil_OFF", false, ShapeKind.None)]
        [TestCase("mouth_tang_OFF", true, ShapeKind.None)]
        [TestCase("----------Separate-----------", true, ShapeKind.None)]
        [TestCase("▼Leg▼", true, ShapeKind.None)]
        public void BodyShapesAreRecognisedByNameAndExpressionsLeftOut(string name, bool bodyOnly, ShapeKind kind)
        {
            Assert.AreEqual(kind, ShapeNames.KindOf(name, bodyOnly));
        }

        [TestCase("----------EYE_CUSTOM-----------", "EYE_CUSTOM")]
        [TestCase("▼目▼", "目")]
        public void HeadingsLoseTheirDecoration(string name, string title)
        {
            Assert.True(ShapeNames.Heading(name));
            Assert.AreEqual(title, ShapeNames.Title(name));
        }

        [TestCase("Outfit_Shirts", PartGroup.Clothes, "Shirts")]
        [TestCase("Outfit_Cap", PartGroup.Clothes, "Cap")]
        [TestCase("Item_Boots", PartGroup.Items, "Boots")]
        [TestCase("Hair_BunRibbon", PartGroup.Hair, "BunRibbon")]
        [TestCase("Hair_Front", PartGroup.Hair, "Front")]
        [TestCase("Glove_Left", PartGroup.Items, "Glove_Left")]
        [TestCase("Shirt_White", PartGroup.Clothes, "Shirt_White")]
        [TestCase("Cat_Ear", PartGroup.Hair, "Cat_Ear")]
        [TestCase("UnderWear_Pants", PartGroup.Clothes, "UnderWear_Pants")]
        [TestCase("Body", PartGroup.Body, "Body")]
        [TestCase("Hair001", PartGroup.Hair, "Hair001")]
        [TestCase("BallToy", PartGroup.Other, "BallToy")]
        [TestCase("BodySuit", PartGroup.Clothes, "BodySuit")]
        [TestCase("Body_Base", PartGroup.Body, "Body_Base")]
        [TestCase("EarRing_L", PartGroup.Items, "EarRing_L")]
        [TestCase("Head_Ribbon", PartGroup.Items, "Head_Ribbon")]
        [TestCase("上着", PartGroup.Other, "上着")]
        public void PartsAreGroupedByNameWithoutGuessing(string name, PartGroup group, string label)
        {
            Assert.AreEqual(group, PartGroups.Of(name, out var shown));
            Assert.AreEqual(label, shown);
        }

        [Test]
        public void EmptyAndHeldFilesNeverLoseNewerSettings()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioHeld-" + System.Guid.NewGuid().ToString("N"));
            string Id() => System.Guid.NewGuid().ToString("N");
            string FileOf(string id) => Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes(id)) + ".json");
            try
            {
                // A power cut can leave an empty file.
                var store = new FaceStore(dir);
                var settings = DailySettings.Defaults;
                foreach (var device in new[] { "First", "Second" })
                {
                    settings.device = device;
                    Assert.True(store.SaveDaily(settings));
                }
                File.WriteAllText(FileOf("daily"), "");
                Assert.AreEqual("First", store.LoadDaily().device);
                settings.device = "Third";
                Assert.True(store.SaveDaily(settings));
                Assert.AreEqual("Third", store.LoadDaily().device);

                // The defaults that stand in for a file in use never replace it.
                File.Delete(FileOf("daily") + ".bak");
                var kept = File.ReadAllText(FileOf("daily"));
                using (File.Open(FileOf("daily"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.IsEmpty(store.LoadDaily().device);
                Assert.False(store.SaveDaily(DailySettings.Defaults));
                Assert.AreEqual(kept, File.ReadAllText(FileOf("daily")));
                Assert.AreEqual("Third", store.LoadDaily().device);
                Assert.True(store.SaveDaily(settings), "Reading it makes it writable again");

                // Neither does the older backup.
                var outfit = new Outfit { id = Id(), name = "Clothes", guid = Id() };
                var character = new Character { id = Id(), name = "Old", outfit = outfit.id };
                character.outfits.Add(outfit);
                var data = new Wardrobe { character = character.id };
                data.characters.Add(character);
                Assert.True(store.SaveWardrobe(data));
                character.name = "New";
                Assert.True(store.SaveWardrobe(data));
                Wardrobe older;
                bool writable;
                using (File.Open(FileOf("wardrobe"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    older = store.LoadWardrobe(out writable);
                Assert.AreEqual("Old", older.characters[0].name);
                Assert.False(writable);
                Assert.False(store.SaveWardrobe(older));
                Assert.AreEqual("New", store.LoadWardrobe(out writable).characters[0].name);
                Assert.True(writable);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void AWardrobeWithManyPropsIsStillSaved()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioWardrobe-" + System.Guid.NewGuid().ToString("N"));
            string Id() => System.Guid.NewGuid().ToString("N");
            try
            {
                var character = new Character { id = Id(), name = "Many" };
                for (int i = 0; i < 40; i++)
                {
                    var outfit = new Outfit { id = Id(), name = "Outfit " + i, guid = Id() };
                    for (int n = 0; n < 600; n++) outfit.parts.Add(new PartState { key = "Prop " + n + "/A part with a longer name", shown = n % 2 == 0 });
                    character.outfits.Add(outfit);
                }
                character.outfit = character.outfits[0].id;
                var data = new Wardrobe { character = character.id };
                data.characters.Add(character);
                Assert.True(new FaceStore(dir).SaveWardrobe(data));
                character.name = "Changed later";
                Assert.True(new FaceStore(dir).SaveWardrobe(data));
                Assert.Greater(new FileInfo(Directory.GetFiles(dir, "*.json").Single()).Length, 1024 * 1024);
                var read = new FaceStore(dir).LoadWardrobe(out bool writable);
                Assert.True(writable);
                Assert.AreEqual(UnityEngine.JsonUtility.ToJson(data), UnityEngine.JsonUtility.ToJson(read));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void WardrobeRecoversAndProtectsNewerData()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioWardrobe-" + System.Guid.NewGuid().ToString("N"));
            string Id() => System.Guid.NewGuid().ToString("N");
            try
            {
                var store = new FaceStore(dir);
                var data = store.LoadWardrobe(out bool writable);
                Assert.True(writable);
                Assert.IsEmpty(data.characters);
                Assert.False(Directory.Exists(dir));
                var outfit = new Outfit { id = Id(), name = "便服", guid = Id() };
                var character = new Character { id = Id(), name = "First", outfit = outfit.id };
                character.outfits.Add(outfit);
                data.characters.Add(character);
                data.character = character.id;
                Assert.True(store.SaveWardrobe(data));
                var file = Directory.GetFiles(dir, "*.json").Single();
                character.name = "Second";
                Assert.True(store.SaveWardrobe(data));
                Assert.AreEqual("便服", store.LoadWardrobe(out _).characters[0].Current.name);

                // Files from before breathing, and damaged values, start with the usual breath.
                var saved = File.ReadAllText(file);
                var breath = System.Text.RegularExpressions.Regex.Match(saved, "\"breathing\":\\{[^}]*\\},\"stance\":0,");
                Assert.True(breath.Success);
                foreach (var other in new[] { "", "\"breathing\":{\"depth\":-5,\"rate\":900},\"stance\":77," })
                {
                    File.WriteAllText(file, saved.Replace(breath.Value, other));
                    var old = store.LoadWardrobe(out _).characters[0];
                    Assert.AreEqual("Second", old.name);
                    Assert.AreEqual(50, old.breathing.depth);
                    Assert.AreEqual(15, old.breathing.rate);
                    Assert.AreEqual(Stance.Flat, old.stance);
                    Assert.False(old.noDoze);
                }
                File.WriteAllText(file, saved);

                // Neither or both sources, or a missing selection, never reach the disk.
                outfit.path = "C:/a.vrm";
                Assert.False(store.SaveWardrobe(data));
                outfit.path = "";
                character.outfit = Id();
                Assert.False(store.SaveWardrobe(data));
                character.outfit = outfit.id;

                File.WriteAllText(file, "{");
                Assert.AreEqual("First", store.LoadWardrobe(out writable).characters[0].name);
                Assert.True(writable);
                File.WriteAllText(file + ".bak", "{");
                Assert.IsEmpty(store.LoadWardrobe(out writable).characters);
                Assert.True(writable);
                Assert.True(store.SaveWardrobe(data));
                Assert.AreEqual("{", File.ReadAllText(file + ".bad"));

                File.Delete(file + ".bak");
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    store.LoadWardrobe(out writable);
                    Assert.False(writable, "A locked file may still be valid");
                }
                const string future = "{\"version\":3}";
                File.WriteAllText(file, future);
                store.LoadWardrobe(out writable);
                Assert.False(writable);
                Assert.False(store.SaveWardrobe(data));
                Assert.AreEqual(future, File.ReadAllText(file));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        // Sections must follow one another, and nothing may spill out of its section.
        static void AssertNoOverlap(ScrollView page)
        {
            float bottom = float.MinValue;
            foreach (var section in page.contentContainer.Children())
            {
                if (section.resolvedStyle.display == DisplayStyle.None) continue;
                var bounds = section.worldBound;
                string name = section.name + " " + (section as TextElement)?.text;
                Assert.GreaterOrEqual(bounds.yMin, bottom - 1, name);
                bottom = bounds.yMax;
                if (section is TextElement) continue;
                section.Query<TextElement>().ForEach(text =>
                {
                    if (text.resolvedStyle.display == DisplayStyle.None || string.IsNullOrEmpty(text.text)) return;
                    Assert.LessOrEqual(text.worldBound.yMax, bounds.yMax + 1, name + " " + text.text);
                    Assert.GreaterOrEqual(text.worldBound.yMin, bounds.yMin - 1, name + " " + text.text);
                });
            }
        }

        static bool Shown(VisualElement element)
        {
            for (; element != null; element = element.parent)
                if (element.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        // As with a character, to measure what is folded away without one.
        internal static void ShowAll(VisualElement root) =>
            root.Query(className: "model-only").ToList().ForEach(e => e.RemoveFromClassList("model-only"));

        static void FillLiveState(ScrollView page)
        {
            var values = page.Q("live-state").Query<Label>(className: "value").ToList();
            Assert.AreEqual(4, values.Count);
            for (int i = 0; i < 3; i++) values[i].text = "未偵測到  30 FPS";
            values[3].text = "左 未偵測  右 未偵測";
        }

        static void Submit(Button button)
        {
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        [UnityTest]
        public IEnumerator EveryTextureOfTheFontSurvivesASceneChange()
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                yield return null;
                var font = window.rootVisualElement.Q(className: "studio").resolvedStyle.unityFontDefinition.fontAsset;
                if (!font) Assert.Ignore("The font of Windows is missing");
                // More characters than one texture holds.
                font.TryAddCharacters(new string(Enumerable.Range(0x4e00, 900).Select(i => (char)i).ToArray()));
                Assert.Greater(font.atlasTextures.Count(t => t), 1);
                typeof(StudioWindow).GetMethod("OnInspectorUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(window, null);
                foreach (var texture in font.atlasTextures.Where(t => t))
                    Assert.AreEqual(HideFlags.HideAndDontSave, texture.hideFlags);
            }
            finally { window.Close(); }
        }

        class WiderPreview : AvatarPreview { }

        [Test]
        public void StartingKeepsAPreviewThatFitsAndScenesOfTheUser()
        {
            System.Type plain = typeof(AvatarPreview), wider = typeof(WiderPreview);
            Assert.False(PrefabPreviewScene.Fits(null, null, plain));
            Assert.True(PrefabPreviewScene.Fits(plain, PrefabPreviewScene.Plain, plain));
            Assert.True(PrefabPreviewScene.Fits(wider, "Assets/StudioVrmPreview.unity", wider));
            // With UniVRM, the plain scene gives way to the one that also reads VRM files.
            Assert.False(PrefabPreviewScene.Fits(plain, PrefabPreviewScene.Plain, wider));
            Assert.True(PrefabPreviewScene.Fits(plain, "Assets/My stage.unity", wider));
        }

        [UnityTest]
        public IEnumerator ArmGuideFitsNarrowWindowOutsideScrollingPages()
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                window.position = new Rect(window.position.position,window.minSize);
                yield return null;
                // Outside Play, the way in takes the place of the mode.
                var open = window.rootVisualElement.Q<Button>("begin");
                Assert.AreEqual(DisplayStyle.Flex, open.resolvedStyle.display);
                Assert.AreEqual(DisplayStyle.None, window.rootVisualElement.Q<Label>(className: "mode").resolvedStyle.display);
                Assert.Greater(open.worldBound.xMin, window.rootVisualElement.Q<Label>(className: "brand").worldBound.xMax);
                Assert.LessOrEqual(open.worldBound.xMax, window.rootVisualElement.worldBound.xMax);
                Assert.AreEqual(DisplayStyle.None, window.rootVisualElement.Q("end").resolvedStyle.display);
                var guide = window.rootVisualElement.Q("arms-guide");
                Assert.IsNull(guide.GetFirstAncestorOfType<ScrollView>());
                Assert.AreEqual(DisplayStyle.None,guide.resolvedStyle.display);
                var phase = guide.Q<Label>(className:"arm-phase");
                var task = guide.Q<Label>(className:"arm-task");
                var stop = guide.Q<Button>("arms-stop");
                guide.Q<Label>(className:"arm-index").text = "5/5";
                phase.text = "錄製中 10 秒";
                task.text = "雙手靠近、合掌、分開";
                for (int i=0;i<8 && guide.layout.height<1;i++)
                {
                    guide.style.display = DisplayStyle.Flex;
                    yield return null;
                }
                Assert.Greater(guide.layout.height,60);
                Assert.GreaterOrEqual(task.resolvedStyle.fontSize,26);
                Assert.GreaterOrEqual(phase.resolvedStyle.fontSize,22);
                Assert.LessOrEqual(phase.worldBound.xMax,stop.worldBound.xMin+1);
                Assert.LessOrEqual(stop.worldBound.xMax,guide.worldBound.xMax+1);
                Assert.LessOrEqual(task.worldBound.xMax,guide.worldBound.xMax+1);
                Assert.LessOrEqual(task.worldBound.yMax,window.rootVisualElement.worldBound.yMax+1);
            }
            finally { window.Close(); }
        }

        [UnityTest]
        public IEnumerator NewFloatingSizeFitsDailyControlsAndKeepsLargerWindows()
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                window.position = new Rect(window.position.position, window.minSize);
                window.rootVisualElement.schedule.Execute(window.FitDailyView);
                yield return null;
                yield return null;
                var daily = window.rootVisualElement.Q<ScrollView>("page-0");
                // The editor may cap a floating window on small screens, so compare content with
                // the room a 680 point window leaves below the header and tabs.
                float room = 680 - daily.worldBound.yMin;
                Assert.Greater(daily.contentContainer.layout.height, 300);
                Assert.LessOrEqual(daily.contentContainer.layout.height, room);
                AssertNoOverlap(daily);
                Assert.IsNull(daily.Q("live-state"), "Only needed for finding faults");
                // Longest messages while everything runs.
                daily.Q<Label>("live-hint").text = "未偵測到人物，請檢查攝影機與光線。";
                daily.Q<Label>("mic-hint").text = "收音中 · 說話";
                daily.Q<Label>("output-hint").text = "輸出中。OBS 請用「遊戲擷取」，勾選「允許透明」。\n「半身」已調整。可保存角度，或按「半身」還原。";
                yield return null;
                Assert.LessOrEqual(daily.contentContainer.layout.height, room);
                AssertNoOverlap(daily);
                // Status values sit side by side and must not run into each other.
                Submit(window.rootVisualElement.Q<Button>("diagnostics-open"));
                var faults = window.rootVisualElement.Q<ScrollView>("page-3");
                ShowAll(window.rootVisualElement);
                FillLiveState(faults);
                yield return null;
                yield return null;
                AssertNoOverlap(faults);
                foreach (var row in faults.Q("live-state").Query(className: "row").ToList())
                {
                    var value = row.Q<Label>(className: "value");
                    Assert.LessOrEqual(value.worldBound.xMax, row.worldBound.xMax + 1);
                    // A label only as wide as its text can wrap from pixel rounding.
                    var needed = value.MeasureTextSize(value.text, 0, VisualElement.MeasureMode.Undefined,
                        0, VisualElement.MeasureMode.Undefined);
                    Assert.Greater(value.contentRect.width, needed.x + 2, value.text);
                    Assert.Less(value.layout.height, needed.y * 1.5f, value.text);
                }
                Assert.GreaterOrEqual(window.position.width, 382);
                window.position = new Rect(window.position.position, new Vector2(432, window.position.height));
                window.FitDailyView();
                Assert.GreaterOrEqual(window.position.width, 430);
            }
            finally { window.Close(); }
        }

        [UnityTest]
        public IEnumerator OnlyWhatCanBePressedLightsUpUnderThePointer()
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                var root = window.rootVisualElement;
                yield return null;
                yield return null;
                // The state that the pointer gives, for everything at once.
                var state = typeof(VisualElement).GetProperty("pseudoStates", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                int hover = (int)Enum.Parse(state.PropertyType, "Hover");
                void Hover(VisualElement e, bool on) =>
                    state.SetValue(e, Enum.ToObject(state.PropertyType, on ? (int)state.GetValue(e) | hover : (int)state.GetValue(e) & ~hover));
                (Color, Color, Color, float) Look(VisualElement e) =>
                    (e.resolvedStyle.borderTopColor, e.resolvedStyle.backgroundColor, e.resolvedStyle.color, e.resolvedStyle.opacity);
                int grey = 0;
                foreach (int page in new[] { 0, 4, 5, 6, 1, 2 })
                {
                    Submit(root.Q<Button>("tab-" + page));
                    root.Q("page-" + page).Query<Foldout>().ForEach(f => f.value = true);
                    yield return null;
                    yield return null;
                    var off = root.Q("page-" + page).Query<VisualElement>().Where(e => !e.enabledInHierarchy).ToList();
                    grey += off.Count;
                    var before = off.Select(Look).ToArray();
                    foreach (var e in off) Hover(e, true);
                    double until = EditorApplication.timeSinceStartup + .3;
                    while (EditorApplication.timeSinceStartup < until) yield return null;
                    var lit = off.Where((e, i) => !Look(e).Equals(before[i])).Select(e => e.name + " ." + string.Join(".", e.GetClasses())).Distinct().ToArray();
                    foreach (var e in off) Hover(e, false);
                    Assert.IsEmpty(lit, "Page " + page);
                }
                Assert.Greater(grey, 100);
                var usable = root.Q<Button>("diagnostics-open");
                var usual = Look(usable);
                Hover(usable, true);
                yield return null;
                yield return null;
                Assert.AreNotEqual(usual, Look(usable));
            }
            finally { window.Close(); }
        }

        [UnityTest]
        public IEnumerator TheReportIsShownBeforeItIsCopiedAndNamesNothing()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioReport-" + Guid.NewGuid().ToString("N"));
            var real = StudioWindow.OpenStore;
            StudioWindow.OpenStore = () => new FaceStore(dir);
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                var daily = DailySettings.Defaults;
                daily.device = "Private camera";
                daily.mic = "Private microphone";
                daily.mode = TrackingMode.UpperBody;
                Assert.True(new FaceStore(dir).SaveDaily(daily));
                window.Show();
                yield return null;
                yield return null;
                var root = window.rootVisualElement;
                Submit(root.Q<Button>("diagnostics-open"));
                yield return null;
                yield return null;
                VisualElement back = root.Q("diagnostics-back"), make = root.Q("report-make");
                Assert.AreEqual(back.worldBound.y, make.worldBound.y, 1);
                Assert.Greater(make.worldBound.xMin, back.worldBound.xMax);
                Assert.AreEqual(DisplayStyle.None, root.Q("report").resolvedStyle.display);
                Submit((Button)make);
                yield return null;
                Assert.AreEqual(DisplayStyle.Flex, root.Q("report").resolvedStyle.display);
                string text = root.Q<Label>("report-text").text;
                StringAssert.Contains(Application.unityVersion, text);
                StringAssert.Contains("State: not started", text);
                StringAssert.Contains("Settings: UpperBody, 640x480 30 FPS", text);
                foreach (string secret in new[] { "Private", Environment.UserName, Path.GetFullPath("."), dir, ":\\", ":/" })
                    StringAssert.DoesNotContain(secret, text);
                // Leaving Play builds the page anew. What was made stays.
                window.CreateGUI();
                root = window.rootVisualElement;
                Assert.AreEqual(text, root.Q<Label>("report-text").text);
                Submit(root.Q<Button>("report-close"));
                Assert.AreEqual(DisplayStyle.None, root.Q("report").style.display.value);
                // As after Unity loads the scripts again.
                typeof(StudioWindow).GetField("report", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(window, "");
                window.CreateGUI();
                Assert.AreEqual(DisplayStyle.None, window.rootVisualElement.Q("report").style.display.value);
            }
            finally
            {
                window.Close();
                StudioWindow.OpenStore = real;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator WhatWasSavedIsShownBeforeTheStartAndReadOnce()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioSaved-" + Guid.NewGuid().ToString("N"));
            var real = StudioWindow.OpenStore;
            int opened = 0;
            StudioWindow.OpenStore = () => { opened++; return new FaceStore(dir); };
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                var store = new FaceStore(dir);
                var daily = DailySettings.Defaults;
                daily.hotkeysOn = true;
                Assert.True(Hotkey.TryCreate(KeyCode.F9, 0, out daily.hotkeys[0]));
                daily.hotkeys[1].off = true;
                daily.hotkeys[2] = default;
                daily.stanceKeys = new Hotkey[8];
                Assert.True(Hotkey.TryCreate(KeyCode.F8, 0, out daily.stanceKeys[(int)Stance.HandOnHip]));
                daily.stanceKeysOff = daily.expressionKeysOff = true;
                daily.mouth = MouthMode.Voice;
                daily.voiceMix = .35f;
                daily.voiceGate = -50;
                daily.mode = TrackingMode.UpperBody;
                daily.deviceDefaults = daily.fadeOff = true;
                daily.resolution = 2;
                daily.frameRate = 1;
                daily.expressionFade = .5f;
                daily.language = VowelSet.Japanese.Id;
                Assert.True(store.SaveDaily(daily));
                File.WriteAllText(Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes("motions")) + ".json"),
                    "{\"version\":1,\"entries\":[],\"still\":[" + (int)Stance.SitCrossed + "]}");
                var before = Directory.GetFiles(dir).ToDictionary(f => f, File.ReadAllText);
                window.Show();
                var root = window.rootVisualElement;
                double until = EditorApplication.timeSinceStartup + .6;
                while (EditorApplication.timeSinceStartup < until) yield return null;
                Assert.True(root.Q<Toggle>("hotkeys-on").value);
                Assert.AreEqual("F9", root.Q<Button>("hotkey-0-key").text);
                Assert.True(root.Q<Toggle>("hotkey-0").value);
                Assert.False(root.Q<Toggle>("hotkey-1").value);
                Assert.AreEqual("＋ 設定按鍵", root.Q<Button>("hotkey-2-key").text);
                Assert.AreEqual("F8", root.Q<Button>("stand-" + (int)Stance.HandOnHip + "-key").text);
                Assert.False(root.Q<Toggle>("stance-keys-on").value || root.Q<Toggle>("expression-keys-on").value);
                Assert.AreEqual("僅聲音", root.Q<DropdownField>("mouth-mode").value);
                Assert.AreEqual(35, root.Q<Slider>("voice-mix").value);
                Assert.AreEqual(-50, root.Q<Slider>("mic-gate").value);
                Assert.AreEqual((int)TrackingMode.UpperBody, root.Q<DropdownField>("tracking-mode").index);
                Assert.True(root.Q<Toggle>("device-defaults").value);
                Assert.AreEqual(2, root.Q<DropdownField>("resolution").index);
                Assert.AreEqual(1, root.Q<DropdownField>("frame-rate").index);
                Assert.False(root.Q<Toggle>("outfit-fade").value);
                Assert.AreEqual(500, root.Q<Slider>("expression-fade").value);
                Assert.AreEqual(Visibility.Visible, root.Q("voice-mix").Q(className: "unity-base-slider__text-field").resolvedStyle.visibility);
                Assert.AreEqual("日文", root.Q<DropdownField>("vowel-language").value);
                Assert.AreEqual("日文母音尚未校正。", root.Q<Label>("vowel-hint").text);
                foreach (Stance stance in Enum.GetValues(typeof(Stance)))
                {
                    var tick = root.Q("stand-" + (int)stance + "-breath") as Toggle;
                    Assert.AreEqual(stance != Stance.SitCrossed, tick.value, stance.ToString());
                }
                // Only to look at.
                foreach (string id in new[] { "hotkeys-on", "hotkey-0-key", "hotkey-0-clear", "tracking-mode", "device-defaults", "resolution", "frame-rate", "outfit-fade", "stance-keys-on", "expression-keys-on", "mouth-mode", "voice-mix", "vowel-language", "vowel-capture" })
                    Assert.False(root.Q(id).enabledInHierarchy, id);
                Assert.AreEqual(1, opened);
                foreach (var file in before) Assert.AreEqual(file.Value, File.ReadAllText(file.Key));
                // Calibrated meanwhile, and shown once it is read again.
                var profile = new VowelProfile { language = "ja", device = "Synthetic", vowels = Enumerable.Range(0, VowelSet.Japanese.Count).Select(v => new VowelProfile.Template
                    { mean = Enumerable.Repeat((float)v, VowelTracker.Features).ToArray(), variance = Enumerable.Repeat(1f, VowelTracker.Features).ToArray() }).ToArray() };
                Assert.True(store.SaveVowels(VowelSet.Japanese, profile));
                window.CreateGUI();
                until = EditorApplication.timeSinceStartup + .4;
                while (EditorApplication.timeSinceStartup < until) yield return null;
                Assert.AreEqual("日文母音已校正。", window.rootVisualElement.Q<Label>("vowel-hint").text);
                Assert.AreEqual(2, opened);
            }
            finally
            {
                window.Close();
                StudioWindow.OpenStore = real;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator FloatingWindowFitsNarrowLayoutAndKeepsSelectionOnRebuild()
        {
            // Starts with the defaults, whatever was chosen in this project.
            var real = StudioWindow.OpenStore;
            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            StudioWindow.OpenStore = () => new FaceStore(dir);
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                window.position = new Rect(window.position.position, window.minSize);
                var root = window.rootVisualElement;
                yield return null;
                yield return null;
                Assert.False(window.docked);
                Assert.AreEqual(6, root.Query<Button>(className: "tab").ToList().Count);
                Assert.AreEqual(DisplayStyle.None, root.Q("status").resolvedStyle.display, "Nothing runs");
                foreach (string id in new[] { "face-guide", "face-step", "face-capture", "face-skip",
                    "face-restore", "gaze-center", "vowel-capture", "vowel-language" })
                    Assert.False(root.Q(id).enabledInHierarchy, id);
                foreach (string id in new[] { "start", "center", "mic-toggle", "output-toggle", "shot-1",
                    "camera-settings", "device-defaults", "resolution", "frame-rate", "mic-settings", "mic-gate" })
                    Assert.NotNull(root.Q("page-0").Q(id), id);
                foreach (string id in new[] { "vowel-capture", "vowel-language", "vowel-hint" })
                    Assert.NotNull(root.Q("page-1").Q(id), id);
                foreach (string id in new[] { "mouth-mode", "voice-mix", "voice-strength", "vowel-use", "live-JawOpen-pick" })
                    Assert.NotNull(root.Q("page-5").Q("speech").Q(id), id);
                Assert.NotNull(root.Q("page-4").Q("outfit-fade"));
                var closet = root.Q<ScrollView>("page-4").contentContainer;
                Assert.AreEqual(closet.IndexOf(root.Q("wardrobe-hint")) + 1, closet.IndexOf(root.Q("outfit-fade")), "Above all that it applies to");
                Assert.NotNull(root.Q("page-5").Q("expression-keys-on"));
                Assert.NotNull(root.Q("page-6").Q("stance-keys-on"));
                foreach (string id in new[] { "Yaw-gain", "gaze", "arm-fade", "cheek-spread", "reset-HeadAndGaze", "reset-Arms", "reset-Surface" })
                    Assert.NotNull(root.Q("page-6").Q("live-motion").Q(id), id);
                Assert.NotNull(root.Q("page-5").Q("jelly-eyes").Q("reset-EyeRebound"));
                // No model is loaded yet, so none of its values are shown, and nobody is told to do anything.
                Assert.AreEqual(DisplayStyle.None, root.Q("vowel-go").style.display.value);
                Assert.AreEqual("開始後載入", root.Q<DropdownField>("devices").value);
                Assert.AreEqual("開始後載入", root.Q<DropdownField>("mics").value);
                StringAssert.DoesNotContain("1.2", root.Q<Label>("face-instruction").text + root.Q<Label>("gaze-hint").text);
                foreach (string id in new[] { "voice-strength", "breath-depth", "breath-rate", "breath-hint", "doze" })
                    Assert.AreEqual(DisplayStyle.None, root.Q(id).resolvedStyle.display, id);
                foreach (var hidden in new[] { root.Q("motions"), root.Q("motion-import").parent })
                    Assert.AreEqual(DisplayStyle.None, hidden.resolvedStyle.display, hidden.name);
                foreach (string id in new[] { "page-5", "page-6" })
                    Assert.AreEqual(1, root.Q(id).Query<Label>(className: "waiting").Where(l => l.text == "載入角色後會顯示。" && l.resolvedStyle.display == DisplayStyle.Flex).ToList().Count, id);
                Assert.AreEqual(1, root.Q("page-5").Query(className: "entry-titles").ToList().Count(e => e.resolvedStyle.display == DisplayStyle.None));
                Assert.AreEqual(1, root.Q("page-6").Query(className: "entry-titles").ToList().Count(e => e.resolvedStyle.display == DisplayStyle.None));
                foreach (string id in new[] { "live-expressions", "vowel-shapes", "jelly-eyes", "live-motion" })
                {
                    var shown = root.Q(id).Q(className: "unity-foldout__content").Children().Where(e => e.resolvedStyle.display == DisplayStyle.Flex).ToArray();
                    Assert.AreEqual(1, shown.Length, id);
                    Assert.AreEqual("載入角色後可調整。", ((Label)shown[0]).text, id);
                }
                Submit(root.Q<Button>("vowel-go"));
                Assert.AreEqual(DisplayStyle.Flex, root.Q("page-1").style.display.value);
                Assert.True(root.Q("vowel-capture").GetFirstAncestorOfType<Foldout>().value);
                foreach (string id in new[] { "hotkeys-on", "hotkey-0", "hotkey-4-key", "hotkey-4-clear", "hotkey-5-key", "hotkeys-reset" })
                    Assert.NotNull(root.Q("page-0").Q(id), id);
                Assert.AreEqual(Visibility.Visible, root.Q("shot-save").resolvedStyle.visibility, "Grey while there is nothing to save");
                // Shown from the start, so that they neither leave a gap nor move the buttons later.
                foreach (string id in new[] { "face-instruction", "gaze-hint" })
                    Assert.AreEqual(Visibility.Visible, root.Q(id).resolvedStyle.visibility, id);
                foreach (string id in new[] { "mic-hint", "output-hint" })
                    Assert.AreNotEqual("需先載入模型。", root.Q<Label>(id).text, id);
                Assert.AreEqual("快速（建議）", root.Q<DropdownField>("face-guide").value);
                StringAssert.Contains("自然正視", root.Q<DropdownField>("face-step").value);
                Assert.AreEqual((int)TrackingMode.Full, root.Q<DropdownField>("tracking-mode").index);
                foreach (string id in new[] { "characters", "outfits", "character-add", "character-borrow", "outfit-export", "outfit-fade", "mouth-mode", "voice-mix", "voice-strength", "vowel-use", "devices", "scan", "start", "stop", "center", "mirror", "output-toggle", "shot-1", "shot-2", "shot-3", "shot-save",
                    "ik-Together", "simulate", "limit-face",
                    "reload-model", "sim-neutral", "Yaw-gain", "rebound-enabled", "reset-Arms", "live-MouthSmile-pick", "live-tune", "cheek-spread", "device-defaults", "resolution", "frame-rate", "mic-gate", "hotkeys-on", "hotkey-3-key",
                    "arms-record", "contact-record", "palms-record", "arms-stop", "arms-play" })
                    Assert.False(root.Q(id).enabledInHierarchy, id);
                foreach (string id in new[] { "save-model", "show-legacy", "open-space", "hair-enabled", "hair-hands", "hair-spring", "unified-xy", "relative-wrists", "basic-hands", "continuous-body", "continuous-palms",
                    "near-head-xy", "index-projection", "surface-projection", "hand-projection", "palm-projection" })
                    Assert.IsNull(root.Q(id), id);
                const string longName = "Synthetic camera with a particularly long device name 0123456789";
                var devices = root.Q<DropdownField>("devices");
                devices.choices = new System.Collections.Generic.List<string> { longName };
                devices.SetValueWithoutNotify("請選擇");
                Assert.AreEqual(-1, devices.index);
                devices.SetValueWithoutNotify(longName);
                Assert.AreEqual(0, devices.index);
                Assert.False(root.Q<Button>("start").enabledInHierarchy);
                Assert.AreEqual(DisplayStyle.None, root.Q("diagnostics").resolvedStyle.display);
                ShowAll(root);
                var titles = new[] { "直播", "校正", "設定", "診斷", "衣櫃", "表情", "動作" };
                for (int i = 0; i < titles.Length; i++)
                {
                    // Diagnostics open from the settings, whose tab stays selected.
                    var tab = root.Q<Button>("tab-" + (i == 3 ? 2 : i));
                    if (i != 3) Assert.AreEqual(titles[i], tab.text);
                    Submit(i == 3 ? root.Q<Button>("diagnostics-open") : tab);
                    var page = root.Q<ScrollView>("page-" + i);
                    page.Query<Foldout>().ForEach(f => f.value = true);
                    // Folded until asked for, one device at a time.
                    foreach (string id in i == 0 ? new[] { "camera-settings", "mic-settings" } : new string[0])
                    {
                        Assert.AreEqual(DisplayStyle.None, page.Q(id + "-body").style.display.value, id);
                        Submit(page.Q<Button>(id));
                        Assert.AreEqual(DisplayStyle.Flex, page.Q(id + "-body").style.display.value, id);
                    }
                    window.Repaint();
                    yield return null;
                    yield return null;
                    Assert.True(tab.ClassListContains("selected"));
                    for (int j = 0; j < titles.Length; j++)
                        Assert.AreEqual(i == j ? DisplayStyle.Flex : DisplayStyle.None,
                            root.Q("page-" + j).resolvedStyle.display);
                    Assert.Greater(tab.layout.width, 30);
                    Assert.LessOrEqual(tab.worldBound.xMax, root.worldBound.xMax + 1);
                    // Without a model, there are no expressions. The motion page is short.
                    if (i < 5) Assert.Greater(page.verticalScroller.highValue, 0, titles[i]);
                    foreach (var part in page.Children())
                        if (Shown(part)) Assert.LessOrEqual(part.worldBound.xMax, page.contentViewport.worldBound.xMax - 9, titles[i] + " " + part.name);
                    if (i == 0)
                    {
                        // Shown only while the output runs. A refresh in between hides it again.
                        var hide = root.Q("output-hide");
                        var status = root.Q("status");
                        for (int tries = 0; tries < 10 && (tries == 0 || hide.style.display.value == DisplayStyle.None); tries++)
                        {
                            root.Q("begin").style.display = root.Q<Label>(className: "mode").style.display = DisplayStyle.None;
                            hide.style.display = root.Q("end").style.display = status.style.display = DisplayStyle.Flex;
                            root.Q<Label>("status-camera").text = tries % 2 == 0 ? "攝影機 未偵測到人物" : "攝影機 關閉";
                            root.Q<Label>("status-mic").text = "麥克風 啟動中";
                            root.Q<Label>("status-output").text = "輸出 視窗未開";
                            yield return null;
                            yield return null;
                        }
                        Assert.AreEqual(DisplayStyle.Flex, hide.style.display.value);
                        // The longest texts stay on one line and never move the page.
                        Assert.IsNull(hide.GetFirstAncestorOfType<ScrollView>());
                        Assert.GreaterOrEqual(hide.worldBound.xMin, root.Q<Label>(className: "brand").worldBound.xMax);
                        Assert.LessOrEqual(hide.worldBound.xMax, root.Q("end").worldBound.xMin);
                        Assert.LessOrEqual(root.Q("end").worldBound.xMax, root.worldBound.xMax);
                        Assert.LessOrEqual(hide.worldBound.yMax, status.worldBound.yMin + 1);
                        Assert.AreEqual(20, status.layout.height, 1);
                        Assert.LessOrEqual(root.Q("status-output").worldBound.xMax, status.worldBound.xMax + 1);
                        AssertNoOverlap(page);
                        foreach (string id in new[] { "characters", "outfits", "reload-model", "devices", "scan", "start", "stop", "center", "mirror",
                            "device-defaults", "resolution", "frame-rate", "mic-gate",
                            "mic-toggle", "output-toggle", "output-window", "shot-1", "shot-save" })
                        {
                            var element = root.Q(id);
                            Assert.Greater(element.layout.width, 32, id);
                            Assert.LessOrEqual(element.worldBound.xMax, page.contentViewport.worldBound.xMax + 1, id);
                        }
                    }
                    if (i == 0)
                    {
                        page.Q<Foldout>("live-hotkeys").value = true;
                        // Short and long key names both leave room for the action and the clear button.
                        var keys = Enumerable.Range(0, Hotkey.Count).Select(k => page.Q<Button>($"hotkey-{k}-key")).ToArray();
                        for (int k = 0; k < keys.Length; k++) keys[k].text = k % 2 == 0 ? "Ctrl+Alt+1" : "Ctrl+Alt+Shift+PageDown";
                        for (int frame = 0; frame < 4; frame++) yield return null;
                        for (int k = 0; k < keys.Length; k++)
                        {
                            var name = page.Q<Toggle>("hotkey-" + k).Q<Label>();
                            var clear = page.Q<Button>($"hotkey-{k}-clear");
                            string place = $"{name.worldBound} {keys[k].worldBound} {clear.worldBound}";
                            var full = name.MeasureTextSize(name.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                            Assert.GreaterOrEqual(name.contentRect.width, full.x - 1, place);
                            Assert.LessOrEqual(name.worldBound.xMax, keys[k].worldBound.xMin + 1, place);
                            Assert.Greater(keys[k].layout.width, 60, place);
                            Assert.LessOrEqual(keys[k].worldBound.xMax, clear.worldBound.xMin + 1, place);
                            Assert.LessOrEqual(clear.worldBound.xMax, page.contentViewport.worldBound.xMax + 1, place);
                        }
                    }
                    // Field names must not be cut off with an ellipsis.
                    foreach (var field in page.Query<DropdownField>().ToList())
                    {
                        if (!Shown(field)) continue;
                        var name = field.labelElement;
                        var needed = name.MeasureTextSize(name.text, 0, VisualElement.MeasureMode.Undefined,
                            0, VisualElement.MeasureMode.Undefined);
                        Assert.GreaterOrEqual(name.contentRect.width, needed.x, name.text);
                    }
                    foreach (var label in page.Query<Label>().ToList())
                    {
                        if (string.IsNullOrEmpty(label.text) || !Shown(label)) continue;
                        Assert.Greater(label.layout.height, 8, label.text);
                        Assert.LessOrEqual(label.worldBound.xMax, page.contentViewport.worldBound.xMax + 1, label.text);
                    }
                }
                window.CreateGUI();
                Assert.True(root.Q("tab-6").ClassListContains("selected"));
                Assert.AreEqual(8, root.Query<ScrollView>().ToList().Count(s => !s.ClassListContains("strip")));
                Assert.False(EditorApplication.isPlayingOrWillChangePlaymode);
            }
            finally
            {
                window.Close();
                StudioWindow.OpenStore = real;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
