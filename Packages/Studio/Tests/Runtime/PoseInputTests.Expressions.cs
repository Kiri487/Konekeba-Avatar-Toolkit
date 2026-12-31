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
        public IEnumerator ExpressionsLieOnTopOfTheFaceAndLeaveItAsItWas()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalGarment = AvatarPreview.OpenGarment;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioExpressions-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic expressions");
            var host = new GameObject("Expressions");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var made = new List<UnityEngine.Object>();
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
                var mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
                made.Add(mesh);
                foreach (var shape in new[] { "jawOpen", "eyeBlinkLeft", "eyeBlinkRight", "mouthSmile", "eye_joy", "eye_tare", "eye_OFF" })
                    mesh.AddBlendShapeFrame(shape, 100, shape == "eye_tare" ? Enumerable.Repeat(Vector3.forward, 3).ToArray() : corners, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                var clothes = new GameObject("Coat");
                made.Add(clothes);
                var hips = new GameObject("Hips").transform;
                hips.SetParent(clothes.transform, false);
                hips.localPosition = Vector3.up;
                var coat = GameObject.CreatePrimitive(PrimitiveType.Cube);
                coat.transform.SetParent(clothes.transform, false);
                var preset = new Expression { name = "Preset" };
                preset.shapes.Add(new ShapeState { key = "eye_joy", value = 100 });
                preset.shapes.Add(new ShapeState { key = "not there", value = 100 });
                string guid = Guid.NewGuid().ToString("N");
                IAvatarBinding Open(string id)
                {
                    var next = UnityEngine.Object.Instantiate(source);
                    return new AvatarBinding(next, next.GetComponent<Animator>(), ExpressionBinding.Map(ExpressionBinding.Scan(next.transform), null),
                        () => UnityEngine.Object.Destroy(next), identity: "prefab-" + id, presets: new[] { preset });
                }
                AvatarPreview.OpenPrefab = () => Open(guid);
                AvatarPreview.OpenModel = Open;
                AvatarPreview.OpenGarment = _ => clothes;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Frames() { for (int i = 0; i < 4; i++) yield return null; }
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Frames();
                float Weight(string shape)
                {
                    var live = preview.Hands.Left.Hand.root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(s => s.name == "Face");
                    return live.GetBlendShapeWeight(live.sharedMesh.GetBlendShapeIndex(shape));
                }

                // What came with the file is there once, without the shapes that the model lacks.
                var character = preview.WornCharacter;
                Assert.AreEqual("Preset", preview.Expressions.Single().name);
                Assert.AreEqual("eye_joy", preview.Expressions[0].shapes.Single().key);
                Assert.True(preview.Expressions[0].noBlink, "It closes the eyes");
                var given = preview.Expressions[0];
                using (var locked = File.Open(Directory.GetFiles(dir, "*.json").Single(f => File.ReadAllText(f).Contains(given.id)),
                    FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.False(preview.Remove(given));
                Assert.AreSame(given, preview.Expressions.Single());
                Assert.True(preview.Remove(given));
                foreach (string saved in Directory.GetFiles(dir, "*.json*")) StringAssert.DoesNotContain(given.id, File.ReadAllText(saved));
                preview.ReloadModel();
                yield return Frames();
                Assert.AreEqual(0, preview.Expressions.Count, "Removed ones stay away");

                // Made by hand, on top of a resting face.
                Assert.AreEqual(.2f, preview.ExpressionFade);
                preview.ExpressionFade = 0;
                Assert.AreEqual(0, preview.ExpressionFade);
                BodyShape Face(string name) => preview.Shapes.Face.Single(s => s.Name == name);
                preview.SetFace(Face("eye_tare"), 40);
                var smile = preview.AddExpression("Smile");
                var blush = preview.AddExpression("Smile");
                Assert.AreEqual("Smile 2", blush.name);
                void Add(Expression to, string key, float value) => preview.Edit(to, x => x.shapes.Add(new ShapeState { key = key, value = value }));
                Add(smile, "eye_tare", 90);
                Add(smile, "mouthSmile", 100);
                Add(smile, "jawOpen", 30);
                Add(blush, "eye_tare", 0);
                preview.Edit(blush, x => x.layer = true);
                preview.ShowExpression(smile, true);
                yield return Frames();
                Assert.AreEqual(90, Weight("eye_tare"));
                Assert.AreEqual(100, Weight("mouthSmile"));
                Assert.AreEqual(30, Weight("jawOpen"), "Also shapes that tracking uses");
                Assert.AreEqual(40, character.face.Single().value, "The resting face is not changed");
                preview.ShowExpression(blush, true);
                yield return Frames();
                Assert.True(preview.IsOn(smile));
                Assert.AreEqual(0, Weight("eye_tare"), "The later one decides");
                preview.ShowExpression(blush, false);
                yield return Frames();
                Assert.AreEqual(90, Weight("eye_tare"));

                // Other clothes on the same model keep it, also when the model has to be loaded again.
                var plain = preview.WornOutfit;
                WearCopy(preview);
                yield return Frames();
                Assert.True(preview.IsOn(smile));
                Assert.AreEqual(90, Weight("eye_tare"));
                Assert.True(preview.Dress(character, plain, "Coat", Guid.NewGuid().ToString("N"), false));
                yield return Frames();
                Assert.AreNotSame(plain, preview.WornOutfit);
                Assert.AreEqual(1, preview.WornOutfit.garments.Count);
                Assert.True(preview.IsOn(smile));
                Assert.AreEqual(90, Weight("eye_tare"));
                preview.ClearExpressions();
                yield return Frames();
                Assert.AreEqual(40, Weight("eye_tare"));
                Assert.AreEqual(0, Weight("mouthSmile"));
                Assert.AreEqual(0, Weight("jawOpen"));

                // A fade passes through the middle.
                preview.ExpressionFade = 1;
                preview.ShowExpression(smile, true);
                yield return Wait(.4);
                Assert.That(Weight("mouthSmile"), Is.InRange(5, 95));
                preview.ExpressionFade = 0;

                // Another model starts without any, and has the same ones.
                preview.AddOutfit(character, "Other", Guid.NewGuid().ToString("N"), "");
                yield return Frames();
                Assert.AreEqual("Other", preview.WornOutfit.name);
                Assert.False(preview.IsOn(smile));
                Assert.AreEqual(0, Weight("mouthSmile"));
                Assert.AreEqual(2, preview.Expressions.Count);

                // A copied character has its own.
                Assert.True(BeCopy(preview));
                yield return Frames();
                Assert.AreNotSame(character, preview.WornCharacter);
                CollectionAssert.AreEqual(new[] { "Smile", "Smile 2" }, preview.Expressions.Select(e => e.name));
                preview.Edit(preview.Expressions[0], x => x.shapes.Clear());
                Assert.AreEqual(3, smile.shapes.Count);
                Assert.AreNotEqual(smile.id, preview.Expressions[0].id);
                preview.ChooseCharacter(character);
                yield return Frames();

                // The page: a click only switches, another one takes it off. The gear opens the settings.
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                var root = window.rootVisualElement;
                void Press(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.NotNull(button, id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                yield return Wait(.5);
                Press("tab-5");
                yield return Wait(.5);
                Assert.True(root.Q("expression-none").ClassListContains("live"), "No expression is the first card");
                Assert.AreEqual(0, root.Q("expressions").IndexOf(root.Q("expression-none").parent.parent));
                Assert.NotNull(preview.RestingPicture);
                Assert.IsNull(root.Q("expression-panel"));
                float place = root.Q("expression-1").worldBound.y;
                Press("expression-settings-0");
                yield return Wait(.3);
                Assert.NotNull(root.Q("expression-panel"));
                Assert.False(preview.IsOn(smile), "Looking at the settings changes nothing");
                Press("expression-settings-0");
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-panel"));
                Press("expression-0");
                yield return Wait(.3);
                Assert.True(preview.IsOn(smile));
                Assert.IsNull(root.Q("expression-panel"));
                Assert.AreEqual(place, root.Q("expression-1").worldBound.y, .5f, "Nothing moves");
                var gear = root.Q("expression-settings-0").worldBound;
                Assert.GreaterOrEqual(gear.xMin, root.Q("expression-face-0-record").worldBound.xMax);
                Assert.LessOrEqual(gear.xMax, root.Q("expression-remove-0").worldBound.xMin + 1);
                Press("expression-settings-0");
                yield return Wait(.3);
                Assert.True(root.Q("expression-settings-0").ClassListContains("live"));
                Assert.True(root.Q("expression-0").ClassListContains("live"));
                Assert.False(root.Q("expression-none").ClassListContains("live"));
                Assert.NotNull(root.Q("expression-shape-mouthSmile"), "Its settings");
                VisualElement Slot(int i) => root.Q("expression-" + i).parent.parent;
                Assert.AreSame(Slot(0), root.Q("expression-panel").parent.parent, "Inside its own line");
                Assert.GreaterOrEqual(root.Q("expression-panel").worldBound.yMin, root.Q("expression-0").worldBound.yMax);
                Assert.GreaterOrEqual(root.Q("expression-1").worldBound.yMin, root.Q("expression-panel").worldBound.yMax);

                Assert.True(root.Q("expression-press").ClassListContains("live"));
                Press("expression-hold");
                Assert.True(smile.hold && root.Q("expression-hold").ClassListContains("live"));
                Assert.False(root.Q("expression-press").ClassListContains("live"));
                yield return Wait(.3);
                Press("expression-press");
                Assert.False(smile.hold);
                yield return Wait(.3);
                // Renaming stays in the place of the name.
                Press("expression-name-0");
                yield return Wait(.3);
                Assert.LessOrEqual(root.Q("expression-name-0-field").worldBound.xMax, root.Q("expression-0-key").worldBound.xMin);
                Assert.Greater(root.Q("expression-name-0-field").worldBound.width, 30);
                window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-name-0-field"));
                // With a layer on top. The settings follow the gear and not the click.
                float before = root.Q("expression-1").worldBound.y;
                Press("expression-1");
                yield return Wait(.3);
                Assert.True(preview.IsOn(smile) && preview.IsOn(blush));
                Assert.NotNull(root.Q("expression-shape-mouthSmile"));
                Assert.AreEqual(before, root.Q("expression-1").worldBound.y, .5f);
                Press("expression-settings-1");
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-shape-mouthSmile"));
                Assert.AreSame(Slot(1), root.Q("expression-panel").parent.parent);
                Assert.LessOrEqual(root.Q("expression-1").worldBound.y, before + 1);
                Press("expression-settings-0");
                yield return Wait(.3);
                Assert.True(preview.IsOn(smile) && preview.IsOn(blush));
                Assert.False(root.Q("expression-last").enabledSelf);
                root.Q<Slider>("expression-shape-mouthSmile").value = 70;
                yield return Frames();
                Assert.AreEqual(70, Weight("mouthSmile"));
                var held = root.Q("expression-shape-mouthSmile");
                int taken = preview.ExpressionPictures;
                yield return Wait(1);
                Assert.AreEqual(taken, preview.ExpressionPictures, "Not while it is being changed");
                Assert.AreSame(held, root.Q("expression-shape-mouthSmile"));
                Press("expression-settings-1");
                yield return Frames();
                Assert.Greater(preview.ExpressionPictures, taken);
                yield return Wait(.3);
                Press("expression-settings-0");
                yield return Wait(.3);
                Press("expression-last");
                yield return Wait(.3);
                Assert.AreEqual(100, smile.shapes.Find(s => s.key == "mouthSmile").value, "Also after looking at another one");
                Press("expression-1");
                yield return Wait(.3);
                Assert.True(preview.IsOn(smile) && !preview.IsOn(blush));
                Assert.NotNull(root.Q("expression-panel"));
                Press("expression-none");
                yield return Wait(.3);
                Assert.False(preview.IsOn(smile) || preview.IsOn(blush));
                Assert.True(root.Q("expression-none").ClassListContains("live"));
                Assert.NotNull(root.Q("expression-panel"), "Only the gear closes them");
                Press("expression-settings-0");
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-panel"));

                Press("expression-0");
                yield return Wait(.3);
                Press("expression-0");
                yield return Wait(.3);
                Assert.False(preview.IsOn(smile));
                Assert.False(root.Q("expression-0").ClassListContains("live"));
                Assert.IsNull(root.Q("expression-panel"));

                // Dragging changes the order, but nothing goes before the first card.
                void Mouse(EventType type, Vector2 at) => window.SendEvent(new Event { type = type, mousePosition = at, button = 0,
                    delta = type == EventType.MouseDrag ? Vector2.one : Vector2.zero, clickCount = 1 });
                IEnumerator Drag(string id, string onto, float y)
                {
                    root.Q<ScrollView>("page-5").ScrollTo(root.Q(id));
                    yield return Wait(.3);
                    var from = root.Q(id).worldBound;
                    // By its picture. In a narrow window the key lies in the middle.
                    var at = new Vector2(from.xMin + 24, from.center.y);
                    var box = root.Q(onto).worldBound;
                    var to = new Vector2(box.center.x, box.yMin + box.height * y);
                    Mouse(EventType.MouseDown, at);
                    Mouse(EventType.MouseDrag, at + new Vector2(8, 0));
                    Mouse(EventType.MouseDrag, to);
                    Assert.NotNull(root.Q("card-mark"));
                    Mouse(EventType.MouseUp, to);
                    yield return Wait(.3);
                }
                yield return Drag("expression-1", "expression-none", .1f);
                CollectionAssert.AreEqual(new[] { blush, smile }, preview.Expressions);
                Assert.AreEqual(0, root.Q("expressions").IndexOf(root.Q("expression-none").parent.parent));
                yield return Drag("expression-0", "expression-1", .9f);
                CollectionAssert.AreEqual(new[] { smile, blush }, preview.Expressions);
                Assert.False(preview.Expressions.Any(preview.IsOn), "Dragging does not switch");

                // A new one opens at once, with the search, and shows what it does.
                Press("expression-new");
                yield return Wait(.5);
                var fresh = preview.Expressions[2];
                Assert.True(preview.IsOn(fresh));
                Press("expression-add-mouthSmile");
                yield return Wait(.5);
                Assert.AreEqual(100, Weight("mouthSmile"));
                Assert.False(root.Q<Button>("expression-add-mouthSmile").enabledSelf);
                Assert.True(root.Q<Button>("expression-add-jawOpen").enabledSelf);
                root.Q<Slider>("expression-shape-mouthSmile").value = 60;
                root.Q<Toggle>("expression-mouth").value = true;
                root.Q<Toggle>("expression-layer").value = true;
                yield return Frames();
                Assert.AreEqual(60, Weight("mouthSmile"));
                Assert.True(fresh.noMouth && fresh.layer);
                Press("expression-find");
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-search"));
                Press("expression-2");
                Press("expression-settings-2");
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-panel"));
                Assert.False(preview.IsOn(fresh));
                Assert.AreEqual(0, Weight("mouthSmile"));

                // Back to how it was before this visit to the page. What is on stays on meanwhile.
                Press("expression-2");
                yield return Wait(.3);
                Press("tab-0");
                yield return Frames();
                Assert.True(preview.IsOn(fresh));
                Assert.IsNull(root.Q("expression-panel"));
                Press("tab-5");
                yield return Wait(.3);
                Assert.IsNull(root.Q("expression-panel"), "The page starts with the list alone");
                Press("expression-settings-2");
                yield return Wait(.3);
                Assert.False(root.Q("expression-last").enabledSelf);
                Press("expression-drop-mouthSmile");
                yield return Wait(.3);
                Assert.AreEqual(0, fresh.shapes.Count);
                Press("expression-last");
                yield return Wait(.3);
                Assert.AreEqual(60, fresh.shapes.Single().value);
                Assert.AreEqual(60, root.Q<Slider>("expression-shape-mouthSmile").value);
                Press("expression-none");
                yield return Wait(1);
                Assert.NotNull(preview.Picture(fresh));
                Press("expression-remove-2");
                Press("question-yes");
                yield return Wait(.3);
                Assert.AreEqual(2, preview.Expressions.Count);
                Assert.IsNull(preview.Picture(fresh));

                // Keys: one switches, one holds, and one takes everything off.
                FakeKeys keys = null;
                preview.OpenKeys = k => keys = new FakeKeys { Keys = k };
                const int none = (int)HotkeyAction.Hide + 1, first = none + 1, second = none + 2;
                Hotkey Key(KeyCode code)
                {
                    Assert.True(Hotkey.TryCreate(code, 0, out var made));
                    return made;
                }
                IEnumerator Down(int index, bool hold = false)
                {
                    keys.Down = index;
                    if (hold) keys.Holding = index;
                    yield return Frames();
                    Assert.AreEqual(-1, keys.Down);
                }
                IEnumerator Up() { keys.Holding = -1; yield return Frames(); }
                Assert.True(preview.ExpressionKeysEnabled && !preview.HotkeysEnabled);
                Assert.AreEqual("＋ 設定按鍵", root.Q<Button>("expression-none-key").text);
                // With the mouse and the keyboard, on every card.
                IEnumerator Choose(string id, KeyCode code)
                {
                    root.Q<ScrollView>("page-5").ScrollTo(root.Q(id));
                    yield return Wait(.3);
                    var at = root.Q(id).worldBound.center;
                    Mouse(EventType.MouseDown, at);
                    Mouse(EventType.MouseUp, at);
                    yield return Wait(.3);
                    Assert.AreEqual("請按下按鍵…", root.Q<Button>(id).text, id);
                    window.SendEvent(new Event { type = EventType.KeyDown, keyCode = code });
                    yield return Wait(.3);
                }
                foreach (var card in new[] { "expression-none", "expression-0" })
                {
                    var row = root.Q(card + "-key").worldBound;
                    var name = root.Q(card).parent.Q(className: "caption").worldBound;
                    Assert.True(root.Q(card).worldBound.Contains(row.center), "On the same line");
                    Assert.LessOrEqual(name.xMax, row.xMin, "The name does not lie on the key");
                    Assert.Greater(row.height, 20);
                }
                yield return Choose("expression-0-key", KeyCode.Keypad1);
                Assert.AreEqual("Num1", smile.key.ToString());
                Assert.AreEqual("Num1", root.Q<Button>("expression-0-key").text);
                Assert.IsNull(root.Q("expression-panel"), "Choosing a key does not switch the expression");
                yield return Choose("expression-1-key", KeyCode.F2);
                Assert.AreEqual("F2", blush.key.ToString());
                yield return Choose("expression-none-key", KeyCode.F2);
                StringAssert.Contains("Smile 2", root.Q<Label>("expression-hint").text);
                window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
                yield return Wait(.3);
                Assert.AreEqual("＋ 設定按鍵", root.Q<Button>("expression-none-key").text);
                Press("expression-1-clear");
                yield return Wait(.3);
                Assert.AreEqual(0, blush.key.key);
                // The switch is separate from the one of the other keys.
                root.Q<Toggle>("expression-keys-on").value = false;
                Assert.True(keys.Closed);
                Assert.AreEqual(HotkeyState.Off, preview.StateOf(smile));
                root.Q<Toggle>("expression-keys-on").value = true;
                Assert.AreEqual(HotkeyState.Ready, preview.StateOf(smile));
                Assert.AreEqual(HotkeyState.Off, preview.StateOf(HotkeyAction.Pause));
                Assert.AreEqual(0, keys.Keys[(int)HotkeyAction.Pause].key);
                Assert.False(preview.SetHotkey(blush, Key(KeyCode.Keypad1), out var owner));
                Assert.AreSame(smile, owner.Expression);
                Assert.False(preview.SetHotkey(HotkeyAction.Pause, Key(KeyCode.Keypad1), out _));
                Assert.True(preview.SetHotkey(blush, Key(KeyCode.Keypad2), out _));
                Assert.True(preview.SetHotkey(HotkeySlot.NoExpression, Key(KeyCode.Keypad0), out _));
                Assert.AreEqual("Num0", keys.Keys[none].ToString());
                Press("expression-none");
                yield return Wait(.3);
                yield return Down(first);
                Assert.True(preview.IsOn(smile));
                Assert.IsNull(root.Q("expression-panel"), "A key leaves the settings alone");
                yield return Down(first);
                Assert.False(preview.IsOn(smile));
                yield return Down(first);
                yield return Down(second);
                Assert.True(preview.IsOn(smile) && preview.IsOn(blush));
                yield return Down(none);
                Assert.False(preview.IsOn(smile) || preview.IsOn(blush));

                // While held it replaces the other one, which then returns.
                preview.Edit(blush, x => x.layer = false);
                preview.SetHold(blush, true);
                yield return Down(first);
                yield return Down(second, true);
                Assert.True(preview.IsOn(blush) && !preview.IsOn(smile));
                yield return Up();
                Assert.True(preview.IsOn(smile) && !preview.IsOn(blush));
                yield return Down(second, true);
                yield return Down(none);
                yield return Up();
                Assert.False(preview.IsOn(smile) || preview.IsOn(blush), "Taking everything off is final");
                // Releasing the keys lets go as well.
                yield return Down(second, true);
                Assert.True(preview.IsOn(blush));
                preview.ExpressionKeysEnabled = false;
                Assert.False(preview.IsOn(blush));
                preview.ExpressionKeysEnabled = true;
                // Only the worn character has its keys registered.
                var copy = preview.Characters.First(c => c != character);
                preview.ChooseCharacter(copy);
                yield return Frames();
                Assert.AreEqual(0, keys.Keys[first].key);
                preview.ChooseCharacter(character);
                yield return Frames();
                Assert.AreEqual("Num1", keys.Keys[first].ToString());
                preview.ResetHotkeys();
                Assert.AreEqual("Num0", preview.HotkeyFor(HotkeySlot.NoExpression).ToString());
                // A damaged key is dropped, and nothing else.
                var file = Directory.GetFiles(dir, "*.json").Single(f => File.ReadAllText(f).Contains("\"expressions\""));
                var text = File.ReadAllText(file);
                StringAssert.Contains("\"key\":97", text);
                File.WriteAllText(file, text.Replace("\"key\":97", "\"key\":13"));
                var damaged = preview.Store.LoadWardrobe(out _).characters.Single(c => c.id == character.id).expressions;
                Assert.AreEqual(0, damaged[0].key.key);
                Assert.AreEqual("Num2", damaged[1].key.ToString());
                Assert.True(damaged[1].hold);
                File.WriteAllText(file, text);

                // The own face: recorded once, then it switches the expression.
                preview.ClearExpressions();
                // The page follows the change of the character a moment later.
                yield return Wait(.5);
                Press("expression-settings-0");
                yield return Wait(.3);
                Assert.False(root.Q("face-record").enabledSelf, "Nobody is seen");
                var tracked = preview.TrackingFace;
                tracked.SelectSource(false);
                tracked.Demo = false;
                tracked.Selected = FaceChannel.BrowInnerUp;
                tracked.TestValue = 0;
                tracked.Open();
                yield return Wait(.5);
                Assert.AreEqual(DisplayStyle.None, root.Q("face-tuning").resolvedStyle.display);
                Press("face-record");
                Assert.True(preview.RecordingFace);
                Assert.False(preview.Expressions.Any(preview.IsOn), "The own face is seen meanwhile");
                double limit = Time.realtimeSinceStartupAsDouble + 12;
                while (preview.RecordingFace && Time.realtimeSinceStartupAsDouble < limit)
                {
                    tracked.TestValue = preview.Recording >= FaceRecording.Prepare ? .6f : 0;
                    yield return null;
                }
                Assert.AreEqual(FaceRecording.Done, preview.Recording);
                Assert.True(smile.sample.Recorded);
                yield return Wait(.5);
                Assert.Greater(preview.Likeness(smile), .9f);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("face-tuning").resolvedStyle.display);
                bool Visible(string id) => root.Q(id).resolvedStyle.display == DisplayStyle.Flex;
                Assert.True(Visible("expression-face-0") && !Visible("expression-face-0-record"));
                Assert.True(!Visible("expression-face-1") && Visible("expression-face-1-record"));
                Assert.NotNull(root.Q("expression-panel"), "The settings stay open");
                Assert.GreaterOrEqual(root.Q("expression-face-0").worldBound.xMin, root.Q("expression-0-key").worldBound.xMax);
                Assert.True(root.Q("expression-none").ClassListContains("live"));
                yield return Wait(.6);
                Assert.False(preview.IsOn(smile), "The face has to be let go once");
                StringAssert.StartsWith("請放鬆", root.Q<Label>("face-state").text);
                tracked.TestValue = 0;
                yield return Wait(.5);
                tracked.TestValue = .6f;
                yield return Wait(.8);
                Assert.True(preview.IsOn(smile) && preview.IsRecognized(smile));
                Assert.True(root.Q("expression-0").ClassListContains("live"));
                Assert.NotNull(root.Q("expression-panel"), "The face leaves the settings alone");
                // Each line has its own tick.
                Assert.True(root.Q<Toggle>("expression-face-0").value);
                root.Q<Toggle>("expression-face-0").value = false;
                yield return Wait(.3);
                Assert.False(preview.IsOn(smile));
                Assert.False(root.Q<Toggle>("expression-face-0").value);
                Assert.True(smile.sample.Recorded && smile.sample.off);
                Assert.Greater(preview.Likeness(smile), .9f, "Still shown");
                root.Q<Toggle>("expression-face-0").value = true;
                yield return Wait(.8);
                Assert.True(preview.IsOn(smile));
                tracked.TestValue = 0;
                yield return Wait(.8);
                Assert.False(preview.IsOn(smile));
                // By hand goes first.
                preview.ShowExpression(blush, true);
                tracked.TestValue = .6f;
                yield return Wait(.8);
                Assert.True(preview.IsOn(blush) && !preview.IsOn(smile));
                preview.ShowExpression(blush, false);
                tracked.TestValue = 0;
                yield return Wait(.5);
                tracked.TestValue = .6f;
                yield return Wait(.8);
                Assert.True(preview.IsRecognized(smile));
                preview.ClearExpressions();
                yield return Wait(.8);
                Assert.False(preview.IsOn(smile), "Taken off by hand while the face is still made");
                tracked.TestValue = 0;
                yield return Wait(.5);
                tracked.TestValue = .6f;
                yield return Wait(.8);
                Assert.True(preview.IsOn(smile));
                // Loading the model again starts the simulated face from the beginning. Nothing stays on as if switched by hand.
                var wornBefore = preview.WornOutfit;
                Assert.True(preview.Dress(preview.WornCharacter, wornBefore, "Coat", Guid.NewGuid().ToString("N"), false));
                yield return Wait(.8);
                Assert.AreNotSame(wornBefore, preview.WornOutfit);
                tracked = preview.TrackingFace;
                Assert.True(tracked.Active);
                tracked.Demo = false;
                tracked.Selected = FaceChannel.BrowInnerUp;
                tracked.TestValue = 0;
                yield return Wait(.8);
                Assert.IsEmpty(preview.ExpressionsOn);
                tracked.TestValue = .6f;
                yield return Wait(.8);
                Assert.True(preview.IsRecognized(smile));
                tracked.SimulateLoss = true;
                yield return Wait(1.5);
                Assert.False(preview.IsOn(smile), "Nobody is seen any more");
                tracked.Close();
                yield return Frames();

                // The next start has them all, and none is on.
                preview.ShowExpression(smile, true);
                preview.ExpressionFade = .7f;
                preview.enabled = false;
                preview.enabled = true;
                yield return Frames();
                Assert.AreEqual(2, preview.Expressions.Count);
                Assert.AreEqual(3, preview.Expressions[0].shapes.Count);
                Assert.False(preview.Expressions.Any(preview.IsOn));
                Assert.AreEqual(.7f, preview.ExpressionFade);
                Assert.AreEqual("Num1", preview.HotkeyFor(preview.Expressions[0]).ToString());
                Assert.True(preview.Expressions[0].sample.Recorded && !preview.Expressions[0].sample.off);
                Assert.False(preview.Expressions[1].sample.Recorded);
                Assert.AreEqual(0, Weight("mouthSmile"));
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.OpenGarment = originalGarment;
                AvatarPreview.LoadHair = originalHair;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                foreach (var item in made) UnityEngine.Object.Destroy(item);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
#endif
