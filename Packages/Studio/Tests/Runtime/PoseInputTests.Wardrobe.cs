using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        // The list came from the backup, which another program may hold at the moment of the removal.
        [UnityTest]
        public IEnumerator WhatWasRemovedNeverReturnsFromABackup([Values] bool damaged, [Values] bool locked, [Values] bool outfitOnly)
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioRemoval-" + Guid.NewGuid().ToString("N"));
            var host = new GameObject("Removal");
            host.SetActive(false);
            try
            {
                string Id() => Guid.NewGuid().ToString("N");
                Outfit Clothes() => new Outfit { id = Id(), name = "Clothes", guid = Id() };
                Character Person(string name)
                {
                    var made = new Character { id = Id(), name = name, outfits = { Clothes(), Clothes() } };
                    made.outfit = made.outfits[0].id;
                    return made;
                }
                var store = new FaceStore(dir);
                Assert.True(store.SaveWardrobe(new Wardrobe { characters = { Person("Gone"), Person("Stays") } }));
                string main = Directory.GetFiles(dir, "*.json").Single(), backup = main + ".bak";
                File.Copy(main, backup);
                if (damaged) File.WriteAllText(main, "{");
                else File.Delete(main);

                AvatarPreview.OpenPrefab = () => throw new NoModelException();
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.AreEqual(2, preview.Characters.Count);
                var gone = preview.Characters[0];
                string id = outfitOnly ? gone.outfits[0].id : gone.id, chosen = gone.outfit;
                bool Remove() => outfitOnly ? preview.Remove(gone, gone.outfits[0]) : preview.Remove(gone);
                if (locked)
                {
                    using (File.Open(backup, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.False(Remove());
                    Assert.AreSame(gone, preview.Characters[0]);
                    Assert.AreEqual(2, gone.outfits.Count);
                    Assert.AreEqual(chosen, gone.outfit);
                    StringAssert.Contains(id, File.ReadAllText(backup));
                }
                Assert.True(Remove());
                foreach (string saved in Directory.GetFiles(dir)) StringAssert.DoesNotContain(id, File.ReadAllText(saved));
                File.WriteAllText(main, "{");
                var again = new FaceStore(dir).LoadWardrobe(out _);
                Assert.AreEqual(outfitOnly ? 2 : 1, again.characters.Count);
                Assert.AreEqual("Stays", again.characters.Last().name);
                Assert.False(again.characters.Any(c => c.id == id || c.outfits.Any(o => o.id == id)));
            }
            finally
            {
                AvatarPreview.OpenPrefab = originalPrefab;
                UnityEngine.Object.DestroyImmediate(host);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator WardrobeRemembersOutfitsAndKeepsCharactersApart()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var dir = Path.Combine(Path.GetTempPath(), "StudioWardrobe-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic outfit");
            var host = new GameObject("Wardrobe");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                string first = Guid.NewGuid().ToString("N"), second = Guid.NewGuid().ToString("N"),
                    broken = Guid.NewGuid().ToString("N");
                var missing = new HashSet<string> { broken };
                int loads = 0;
                IAvatarBinding Open(string guid)
                {
                    loads++;
                    if (missing.Contains(guid)) throw new InvalidDataException("Missing model file");
                    return PrefabAdapter.Create(source, guid: guid);
                }
                AvatarPreview.OpenPrefab = () => Open(first);
                AvatarPreview.OpenModel = Open;
                string vrm = "vrm-1";
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                preview.OpenFile = path =>
                {
                    var root = PrefabAdapter.Create(source);
                    return new AvatarBinding(root.Root, root.Animator, root.Eyes, root.Dispose, identity: vrm);
                };
                // Settings made before the wardrobe existed.
                var old = new FaceMotion();
                old.Profile.smooth = .1f;
                old.Profile.arms.fade = .55f;
                Assert.AreEqual(FaceStore.Saved, preview.Store.Save("avatar-prefab-" + first, old));
                Assert.True(preview.Store.SaveVoiceStrength("prefab-" + first, 1.5f));
                host.SetActive(true);
                IEnumerator Frames()
                {
                    yield return null;
                    yield return null;
                }
                yield return Frames();

                // The model used so far becomes the first character with its settings intact.
                var hero = preview.WornCharacter;
                Assert.AreEqual(1, preview.Characters.Count);
                Assert.AreEqual("Synthetic outfit", hero.name);
                var casual = preview.WornOutfit;
                Assert.AreEqual(first, casual.guid);
                Assert.AreEqual(.55f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(1.5f, preview.Mouth.Strength);
                Assert.Greater(preview.Picture(casual).Length, 100);

                // Wearing the same outfit again must not interrupt anything.
                var session = preview.TrackingFace;
                preview.Wear(hero, casual);
                preview.AddOutfit(hero, "Again", first, null);
                yield return Frames();
                Assert.AreSame(session, preview.TrackingFace);
                Assert.AreEqual(1, loads);

                // A new outfit starts from the current values. Expressions stay shared, arms do not.
                preview.AddOutfit(hero, "Dress/A", second, null);
                yield return Frames();
                var dress = preview.WornOutfit;
                Assert.AreSame(hero, preview.WornCharacter);
                Assert.AreEqual("Dress／A", dress.name);
                var profile = preview.TrackingFace.Motion.Profile;
                Assert.AreEqual(.1f, profile.smooth);
                Assert.AreEqual(.55f, profile.arms.fade);
                Assert.AreEqual(1.5f, preview.Mouth.Strength);
                profile.smooth = .2f;
                profile.arms.fade = .3f;
                preview.Mouth.Strength = .7f;
                preview.Wear(hero, casual);
                yield return Frames();
                profile = preview.TrackingFace.Motion.Profile;
                Assert.AreEqual(.2f, profile.smooth);
                Assert.AreEqual(.55f, profile.arms.fade);
                Assert.AreEqual(.7f, preview.Mouth.Strength);

                // Another character on the same model is independent from its first moment.
                preview.AddOutfit(null, "Synthetic outfit", first, null);
                yield return Frames();
                var guest = preview.WornCharacter;
                Assert.AreNotSame(hero, guest);
                Assert.AreEqual("Synthetic outfit 2", guest.name);
                float start = preview.TrackingFace.Motion.Profile.smooth;
                preview.ChooseCharacter(hero);
                yield return Frames();
                preview.TrackingFace.Motion.Profile.smooth = .25f;
                preview.Wear(hero, dress);
                yield return Frames();
                preview.ChooseCharacter(guest);
                yield return Frames();
                Assert.AreEqual(start, preview.TrackingFace.Motion.Profile.smooth);
                preview.ChooseCharacter(hero);
                yield return Frames();
                Assert.AreSame(dress, preview.WornOutfit);
                Assert.AreEqual(.25f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.3f, preview.TrackingFace.Motion.Profile.arms.fade);

                // Another character's settings are copied once. A model both wear keeps its hands.
                preview.ChooseCharacter(guest);
                yield return Frames();
                float hands = preview.TrackingFace.Motion.Profile.arms.fade;
                Assert.False(preview.Borrow(guest));
                hero.face.Add(new ShapeState { key = "eye_tare", value = 40 });
                preview.TrackingFace.Motion.Profile.rules[0].key = FaceMap.Disabled;
                Assert.True(preview.Borrow(hero));
                Assert.AreEqual(FaceMap.Disabled, preview.TrackingFace.Motion.Profile.rules[0].key, "Both wear this model");
                preview.TrackingFace.Motion.Profile.rules[0].key = "";
                Assert.AreEqual(40, guest.face.Single().value);
                Assert.AreNotSame(hero.face[0], guest.face[0], "Both change on their own afterwards");
                Assert.AreEqual(.25f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.7f, preview.Mouth.Strength);
                Assert.AreEqual(hands, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(1, guest.outfits.Count, "Clothes are not copied");
                preview.TrackingFace.Motion.Profile.smooth = .15f;
                preview.Mouth.Strength = 1.2f;
                // On a model of its own, the hands come along from what the other one wears.
                string own = Guid.NewGuid().ToString("N");
                preview.AddOutfit(null, "Cool", own, null);
                yield return Frames();
                var cool = preview.WornCharacter;
                Assert.AreNotEqual(.3f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.True(preview.Borrow(hero));
                Assert.AreEqual(.25f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.3f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(.7f, preview.Mouth.Strength);
                preview.TrackingFace.Motion.Profile.smooth = .3f;
                preview.TrackingFace.Motion.Profile.arms.fade = .12f;
                preview.ChooseCharacter(hero);
                yield return Frames();
                Assert.AreEqual(.25f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.3f, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(.7f, preview.Mouth.Strength);
                preview.ChooseCharacter(cool);
                yield return Frames();
                Assert.AreEqual(.3f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.12f, preview.TrackingFace.Motion.Profile.arms.fade);
                // A failed write leaves the character as it was.
                var locks = Directory.GetFiles(dir, "*.json").Select(f => File.Open(f, FileMode.Open, FileAccess.Read, FileShare.Read)).ToArray();
                try { Assert.False(preview.Borrow(hero)); }
                finally { foreach (var held in locks) held.Dispose(); }
                Assert.AreEqual(.3f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.12f, preview.TrackingFace.Motion.Profile.arms.fade);
                preview.ChooseCharacter(hero);
                yield return Frames();
                Assert.True(preview.Remove(cool));
                // The backup does not bring it back either.
                foreach (string saved in Directory.GetFiles(dir)) StringAssert.DoesNotContain(cool.id, File.ReadAllText(saved));

                // A copied character takes only the worn outfit and starts from the current values.
                casual.parts.Add(new PartState { key = "Gone", shown = false });
                casual.shapes.Add(new ShapeState { key = "Gone", value = 20 });
                preview.Wear(hero, casual);
                yield return Frames();
                preview.TrackingFace.Motion.Profile.smooth = .22f;
                preview.Mouth.Strength = .9f;
                float fade = preview.TrackingFace.Motion.Profile.arms.fade;
                int people = preview.Characters.Count;
                Assert.True(BeCopy(preview));
                Assert.IsNull(preview.CopyCharacter(hero), "Not while a model loads");
                Assert.IsNull(preview.CopyOutfit(hero, dress));
                yield return Frames();
                var twin = preview.WornCharacter;
                Assert.AreNotSame(hero, twin);
                Assert.AreEqual(people + 1, preview.Characters.Count);
                Assert.AreEqual(2, hero.outfits.Count);
                Assert.AreSame(preview.WornOutfit, twin.outfits.Single());
                Assert.AreEqual(casual.name, preview.WornOutfit.name);
                Assert.AreNotEqual(casual.id, preview.WornOutfit.id);
                Assert.AreEqual("Gone", preview.WornOutfit.parts.Single().key);
                Assert.AreEqual(20, preview.WornOutfit.shapes.Single().value);
                Assert.AreNotSame(casual.shapes[0], preview.WornOutfit.shapes[0]);
                Assert.AreEqual(40, twin.face.Single().value);
                Assert.AreNotSame(hero.face[0], twin.face[0]);
                Assert.AreEqual(.22f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(fade, preview.TrackingFace.Motion.Profile.arms.fade);
                Assert.AreEqual(.9f, preview.Mouth.Strength);
                Assert.NotNull(preview.Portrait(twin));
                Assert.AreEqual(people + 1, preview.Store.LoadWardrobe(out _).characters.Count);
                preview.TrackingFace.Motion.Profile.smooth = .4f;
                preview.Mouth.Strength = 1.4f;
                preview.ChooseCharacter(hero);
                yield return Frames();
                Assert.AreEqual(.22f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.9f, preview.Mouth.Strength);
                preview.ChooseCharacter(twin);
                yield return Frames();
                Assert.AreEqual(.4f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(1.4f, preview.Mouth.Strength);
                // One that is not worn is copied from what was stored, without its model and without a change of clothes.
                missing.Add(first);
                session = preview.TrackingFace;
                loads = 0;
                var still = preview.CopyCharacter(hero);
                Assert.AreSame(still, preview.Characters[preview.Characters.ToList().IndexOf(hero) + 1], "Beside the first");
                Assert.AreEqual(casual.name, still.outfits.Single().name);
                CollectionAssert.AreEqual(preview.Portrait(new Character { outfits = { casual } }), preview.Portrait(still));
                var spare = preview.CopyOutfit(hero, dress);
                Assert.AreSame(spare, hero.outfits[hero.outfits.IndexOf(dress) + 1]);
                Assert.AreNotEqual(dress.name, spare.name);
                CollectionAssert.AreEqual(preview.Picture(dress), preview.Picture(spare));
                yield return Frames();
                Assert.Zero(loads);
                Assert.AreSame(twin, preview.WornCharacter);
                Assert.AreSame(session, preview.TrackingFace);
                Assert.AreEqual(people + 2, preview.Store.LoadWardrobe(out _).characters.Count);
                missing.Remove(first);
                Assert.True(preview.Remove(hero, spare));
                preview.ChooseCharacter(still);
                yield return Frames();
                Assert.AreEqual(.22f, preview.TrackingFace.Motion.Profile.smooth);
                Assert.AreEqual(.9f, preview.Mouth.Strength);
                Assert.AreEqual(40, still.face.Single().value);
                preview.ChooseCharacter(twin);
                yield return Frames();
                bool Kept(Character c) => preview.Store.Load("avatar-character-" + c.id, new FaceMotion()) == "Loaded" &&
                    !float.IsNaN(preview.Store.LoadVoiceStrength("character-" + c.id, float.NaN));
                Assert.True(Kept(still) && Kept(hero) && Kept(twin));
                Assert.True(preview.Remove(still));
                Assert.AreEqual("No saved settings", preview.Store.Load("avatar-character-" + still.id, new FaceMotion()));
                Assert.IsNaN(preview.Store.LoadVoiceStrength("character-" + still.id, float.NaN));
                Assert.True(Kept(hero) && Kept(twin), "Only its own");
                preview.Wear(hero, dress);
                yield return Frames();
                // A failed write leaves the character, its pictures and its settings as they were.
                int twinAt = preview.Characters.ToList().IndexOf(twin);
                var cards = preview.Picture(twin.Current);
                Assert.NotNull(cards);
                int dressed = hero.outfits.Count;
                locks = Directory.GetFiles(dir, "*.json").Select(f => File.Open(f, FileMode.Open, FileAccess.Read, FileShare.Read)).ToArray();
                try
                {
                    Assert.False(preview.Remove(twin));
                    Assert.False(preview.Remove(hero, casual));
                }
                finally { foreach (var held in locks) held.Dispose(); }
                Assert.AreSame(twin, preview.Characters[twinAt]);
                Assert.AreEqual(dressed, hero.outfits.Count);
                CollectionAssert.AreEqual(cards, preview.Picture(twin.Current));
                Assert.NotNull(preview.Picture(casual));
                Assert.True(Kept(twin));
                Assert.True(preview.Remove(twin));
                Assert.False(Kept(twin));
                foreach (string saved in Directory.GetFiles(dir, "*.json*")) StringAssert.DoesNotContain(twin.id, File.ReadAllText(saved));
                casual.parts.Clear();
                casual.shapes.Clear();
                preview.TrackingFace.Motion.Profile.smooth = .25f;
                preview.Mouth.Strength = .7f;

                // A model that cannot be loaded is never added, and only the latest request counts.
                session = preview.TrackingFace;
                preview.AddOutfit(hero, "Broken", broken, null);
                yield return Frames();
                Assert.True(preview.LoadFailed);
                Assert.AreEqual("Broken", preview.FailedOutfit);
                Assert.AreSame(session, preview.TrackingFace);
                Assert.AreEqual(2, hero.outfits.Count);
                loads = 0;
                preview.AddOutfit(hero, "Broken", broken, null);
                preview.Wear(hero, casual);
                preview.Wear(hero, dress);
                preview.Wear(hero, casual);
                yield return Frames();
                Assert.AreEqual(1, loads);
                Assert.AreSame(casual, preview.WornOutfit);
                Assert.IsNull(preview.FailedReason);

                // An outfit whose file is gone keeps the current one and the recorded choice.
                missing.Add(second);
                preview.Wear(hero, dress);
                yield return Frames();
                Assert.AreSame(casual, preview.WornOutfit);
                Assert.AreEqual(casual.id, preview.Store.LoadWardrobe(out _).characters[0].outfit);
                missing.Remove(second);

                // A re-exported VRM keeps its tuning.
                preview.AddOutfit(hero, "File", null, "C:/Synthetic/File.vrm");
                yield return Frames();
                var file = preview.WornOutfit;
                preview.TrackingFace.Motion.Profile.arms.fade = .41f;
                vrm = "vrm-2";
                preview.ReloadModel();
                yield return Frames();
                Assert.AreEqual("vrm-2", file.identity);
                Assert.AreEqual(.41f, preview.TrackingFace.Motion.Profile.arms.fade);

                // The panel follows the wardrobe.
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(
                    Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                // Other UI tests can leave this floating window at its minimum size.
                // Start with all three outfit cards visible before exercising the narrow layout.
                window.position = new Rect(window.position.position, new Vector2(460, 800));
                var root = window.rootVisualElement;
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                void Click(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.NotNull(button, id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                yield return Panel();
                Click("tab-4");
                Assert.True(root.Q("outfit-2").ClassListContains("live"));
                Assert.NotNull(root.Q("outfit-0").Q<Image>().image);
                // Characters show their face in a square.
                var portrait = root.Q("character-0").Q<Image>().image;
                Assert.AreEqual(portrait.width, portrait.height);
                Assert.NotNull(preview.Portrait(guest));
                StringAssert.Contains(guest.Current.name, root.Q("character-1").tooltip);
                // The button of a list also closes it again.
                Assert.IsNull(root.Q("menu"));
                Click("character-borrow");
                Assert.NotNull(root.Q("menu"));
                Click("character-borrow");
                Assert.IsNull(root.Q("menu"));
                Assert.False(root.Q("outfit-export").enabledSelf, "A VRM file is worn");
                Click("outfit-copy-0");
                yield return Panel();
                Assert.AreEqual(4, hero.outfits.Count);
                Assert.True(root.Q("outfit-3").ClassListContains("live"), "The copy is not worn");
                Click("outfit-remove-1");
                Click("question-yes");
                yield return Panel();
                Assert.AreEqual(3, hero.outfits.Count);
                void Borrow()
                {
                    Click("character-borrow");
                    Assert.AreEqual(1, root.Q("menu").Query<Button>().ToList().Count, "Everyone but the wearer");
                    Click("borrow-" + guest.id);
                    Assert.IsNull(root.Q("menu"));
                }
                float mine = preview.TrackingFace.Motion.Profile.smooth;
                Borrow();
                Click("question-no");
                yield return Panel();
                Assert.AreEqual(mine, preview.TrackingFace.Motion.Profile.smooth);
                Borrow();
                Click("question-yes");
                yield return Panel();
                Assert.AreEqual(.15f, preview.TrackingFace.Motion.Profile.smooth);
                StringAssert.Contains(guest.name, root.Q<Label>("wardrobe-hint").text);
                // Dragging a card changes only the order. A short press still chooses.
                void Mouse(EventType type, Vector2 at) => window.SendEvent(new Event { type = type, mousePosition = at, button = 0,
                    delta = type == EventType.MouseDrag ? Vector2.one : Vector2.zero, clickCount = 1 });
                Vector2 Side(string id, float x)
                {
                    var box = root.Q(id).worldBound;
                    return new Vector2(box.xMin + box.width * x, box.yMin + Mathf.Min(30, box.height / 2));
                }
                IEnumerator Drag(string id, Vector2 to, bool escape = false)
                {
                    var at = Side(id, .5f);
                    float height = root.Q(id).worldBound.height;
                    Mouse(EventType.MouseDown, at);
                    Mouse(EventType.MouseDrag, at + new Vector2(8, 0));
                    Mouse(EventType.MouseDrag, to);
                    Assert.NotNull(root.Q("card-mark"), $"{id} at {at}, picked {root.panel.Pick(at)?.name}, window {window.position.size}");
                    yield return Panel();
                    Assert.NotNull(root.Q("card-mark"), "Refreshing does not interrupt");
                    Assert.AreEqual(height, root.Q(id).worldBound.height, 1, "The line does not stretch the cards");
                    if (escape) window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
                    Mouse(EventType.MouseUp, to);
                    yield return Panel();
                    Assert.IsNull(root.Q("card-mark"));
                    Assert.IsNull(root.focusController.focusedElement, "No card stays lit");
                }
                root.Q<ScrollView>("page-4").ScrollTo(root.Q("outfit-0"));
                yield return Panel();
                session = preview.TrackingFace;
                var order = hero.outfits.ToArray();
                Assert.AreEqual(3, order.Length);
                yield return Drag("outfit-0", Side("outfit-1", .8f));
                CollectionAssert.AreEqual(new[] { order[1], order[0], order[2] }, hero.outfits);
                CollectionAssert.AreEqual(hero.outfits.Select(o => o.id),
                    preview.Store.LoadWardrobe(out _).characters[0].outfits.Select(o => o.id));
                // The portrait is always the first outfit, also while another one is worn.
                byte[] Face(Outfit outfit) => preview.Store.LoadPicture(outfit.id + "-face");
                File.WriteAllBytes(Path.Combine(dir, "outfit-" + order[0].id + "-face.png"), preview.Picture(order[0]));
                CollectionAssert.AreEqual(Face(order[1]), preview.Portrait(hero));
                CollectionAssert.AreNotEqual(Face(order[0]), preview.Portrait(hero));
                yield return Drag("outfit-1", Side("outfit-0", .2f), true);
                CollectionAssert.AreEqual(new[] { order[1], order[0], order[2] }, hero.outfits);
                yield return Drag("outfit-name-1", Side("outfit-0", .2f));
                CollectionAssert.AreEqual(order, hero.outfits);
                CollectionAssert.AreEqual(Face(order[0]), preview.Portrait(hero));
                Assert.IsNull(root.Q("outfit-name-1-field"), "Dragging by the name does not rename");
                // One row is enough at first. What is worn is in sight, and the wheel brings the others.
                bool InSight(string id)
                {
                    var seen = root.Q<ScrollView>("cards-strip").contentViewport.worldBound;
                    var card = root.Q(id).worldBound;
                    return card.xMin > seen.xMin - 1 && card.xMax < seen.xMax + 1;
                }
                Assert.True(InSight("outfit-0") && InSight("outfit-1") && InSight("outfit-2"));
                Assert.AreEqual(DisplayStyle.None, root.Q("cards-more").resolvedStyle.display, "Nothing to unfold");
                var wide = window.position;
                window.position = new Rect(wide.x, wide.y, 300, 760);
                yield return Panel();
                Assert.Less(Enumerable.Range(0, 3).Count(i => InSight("outfit-" + i)), 3);
                Assert.True(InSight("outfit-" + hero.outfits.IndexOf(preview.WornOutfit)), "The worn one stays");
                void Wheel(float by) => window.SendEvent(new Event { type = EventType.ScrollWheel, delta = new Vector2(0, by),
                    mousePosition = root.Q("cards-strip").worldBound.center });
                float page = root.Q<ScrollView>("page-4").scrollOffset.y;
                foreach (var (by, end) in new[] { (3f, "outfit-2"), (-3f, "outfit-0") })
                {
                    for (int i = 0; i < 8 && !InSight(end); i++)
                    {
                        Wheel(by);
                        yield return null;
                        yield return null;
                    }
                    Assert.True(InSight(end), end);
                    Assert.AreEqual(page, root.Q<ScrollView>("page-4").scrollOffset.y, .5f, "The page stays");
                }
                Assert.Greater(root.Q("outfit-add").worldBound.xMin, root.Q<ScrollView>("cards-strip").worldBound.xMax - 7, "Beside the cards");
                Assert.AreEqual(root.Q("outfit-add").worldBound.yMin, root.Q("outfit-" + hero.outfits.IndexOf(preview.WornOutfit)).worldBound.yMin, 1);
                // In a narrow window the cards wrap, and the line follows into the next row.
                Click("cards-more");
                yield return Panel();
                root.Q<ScrollView>("page-4").ScrollTo(root.Q("outfit-2"));
                yield return Panel();
                Assert.Greater(root.Q("outfit-2").worldBound.yMin, root.Q("outfit-0").worldBound.yMax);
                yield return Drag("outfit-0", Side("outfit-2", .8f));
                CollectionAssert.AreEqual(new[] { order[1], order[2], order[0] }, hero.outfits);
                yield return Drag("outfit-2", Side("outfit-0", .2f));
                CollectionAssert.AreEqual(order, hero.outfits);
                window.position = wide;
                yield return Panel();
                yield return Drag("character-1", Side("character-0", .2f));
                CollectionAssert.AreEqual(new[] { guest, hero }, preview.Characters);
                CollectionAssert.AreEqual(preview.Characters.Select(c => c.name), root.Q<DropdownField>("characters").choices);
                preview.Move(hero, 0);
                yield return Panel();
                Assert.AreSame(session, preview.TrackingFace, "Nothing was loaded");
                Assert.AreSame(file, preview.WornOutfit);
                Mouse(EventType.MouseDown, Side("outfit-0", .5f));
                Mouse(EventType.MouseDrag, Side("outfit-0", .5f) + new Vector2(2, 0));
                Mouse(EventType.MouseUp, Side("outfit-0", .5f));
                yield return Panel();
                Assert.AreSame(casual, preview.WornOutfit);
                Click("outfit-2");
                yield return Panel();
                Click("character-copy-1");
                yield return Panel();
                Assert.AreEqual(3, preview.Characters.Count);
                Assert.AreSame(hero, preview.WornCharacter);
                Assert.True(root.Q("character-0").ClassListContains("live"));
                Assert.AreNotEqual(guest.name, preview.Characters[2].name);
                Click("character-remove-2");
                Click("question-yes");
                Assert.AreEqual(2, preview.Characters.Count);
                Click("outfit-1");
                yield return Panel();
                Assert.AreSame(dress, preview.WornOutfit);
                Assert.True(root.Q("outfit-1").ClassListContains("live"));
                Assert.AreEqual(dress.name, root.Q<DropdownField>("outfits").value);
                // What is in use stays, and says why.
                Click("outfit-remove-1");
                StringAssert.Contains("穿搭使用中", root.Q<Label>("wardrobe-hint").text);
                Click("character-remove-0");
                StringAssert.Contains("角色使用中", root.Q<Label>("wardrobe-hint").text);
                Assert.AreEqual(3, hero.outfits.Count);
                Assert.AreEqual(2, preview.Characters.Count);
                // The question lies over everything, fits a narrow window, and Escape or a click beside it means no.
                var size = window.position;
                window.position = new Rect(size.position, window.minSize);
                Click("outfit-remove-2");
                yield return Panel();
                Assert.False(root.Q("tab-0").enabledInHierarchy);
                Assert.AreSame(root.Q("question-no"), root.focusController.focusedElement);
                foreach (var id in new[] { "question-no", "question-yes" })
                {
                    var place = root.Q(id).worldBound;
                    Assert.True(place.height > 10 && place.yMax <= root.worldBound.yMax && place.xMin >= root.worldBound.xMin && place.xMax <= root.worldBound.xMax, id);
                }
                using (var key = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None))
                {
                    key.target = root.Q("question-no");
                    root.Q("question-no").SendEvent(key);
                }
                Assert.IsNull(root.Q("question"));
                Assert.True(root.Q("tab-0").enabledInHierarchy);
                Click("outfit-remove-2");
                yield return Panel();
                Mouse(EventType.MouseDown, new Vector2(3, root.worldBound.yMax - 3));
                Mouse(EventType.MouseUp, new Vector2(3, root.worldBound.yMax - 3));
                Assert.IsNull(root.Q("question"));
                window.position = size;
                yield return Panel();
                Assert.AreEqual(3, hero.outfits.Count);
                Click("outfit-remove-2");
                Click("question-yes");
                Assert.AreEqual(2, hero.outfits.Count);
                // A click on a name opens it in place. Escape keeps the old one.
                IEnumerator Retype(string id, string text, KeyCode end)
                {
                    Click(id);
                    yield return Panel();
                    var field = root.Q<TextField>(id + "-field");
                    field.value = text;
                    using (var key = KeyDownEvent.GetPooled('\0', end, EventModifiers.None))
                    {
                        key.target = field;
                        field.SendEvent(key);
                    }
                    yield return Panel();
                    Assert.IsNull(root.Q(id + "-field"));
                }
                string before = hero.name;
                yield return Retype("character-name-0", "Other", KeyCode.Escape);
                Assert.AreEqual(before, hero.name);
                yield return Retype("character-name-0", "Renamed", KeyCode.Return);
                Assert.AreEqual("Renamed", hero.name);
                yield return Retype("outfit-name-1", casual.name, KeyCode.Return);
                Assert.AreEqual(casual.name + " 2", dress.name);
                Assert.AreSame(dress, preview.WornOutfit, "Renaming does not change clothes");
                Click("character-remove-1");
                Click("question-yes");
                Assert.AreEqual(1, preview.Characters.Count);
                Assert.IsNull(preview.Portrait(guest));
                Assert.NotNull(preview.Portrait(hero));

                // Everything returns after a restart. A face kept by an older version moves to what was worn last.
                preview.enabled = false;
                string face = Path.Combine(dir, "outfit-" + dress.id + "-face.png");
                File.Move(face, Path.Combine(dir, "outfit-" + hero.id + ".png"));
                preview.enabled = true;
                yield return Frames();
                Assert.IsNull(preview.Store.LoadPicture(hero.id));
                Assert.NotNull(preview.Store.LoadPicture(dress.id + "-face"));
                Assert.AreEqual("Renamed", preview.WornCharacter.name);
                Assert.AreEqual(dress.id, preview.WornOutfit.id);
                Assert.AreEqual(2, preview.WornCharacter.outfits.Count);
                Assert.False(preview.WardrobeNotSaved);

                // If the last outfit is gone, nothing else is loaded in its place, but others can be chosen.
                preview.enabled = false;
                missing.Add(second);
                preview.enabled = true;
                yield return Frames();
                yield return null;
                Assert.IsNull(preview.TrackingFace);
                Assert.True(preview.LoadFailed);
                Assert.AreEqual(dress.id, preview.Store.LoadWardrobe(out _).characters[0].outfit);
                yield return Panel();
                StringAssert.Contains("未找到模型檔", root.Q<Label>("wardrobe-hint").text);
                Click("outfit-0");
                yield return Panel();
                Assert.AreEqual(casual.id, preview.WornOutfit.id);
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator TheWardrobeAndMovementsAreWrittenAgainAfterAFailure()
        {
            var originals = (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.LoadHair);
            var dir = Path.Combine(Path.GetTempPath(), "StudioRetry-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic retry");
            var host = new GameObject("Retry");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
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
                preview.SetBreathes(Stance.Flat, false);
                bool Stored(string name) => new FaceStore(dir).LoadWardrobe(out _).characters.Single().expressions.Exists(e => e.name == name);
                // Another program holds the files for a moment.
                void Fail(string name, bool breathes)
                {
                    var files = Directory.GetFiles(dir, "*.json").Select(f => File.Open(f, FileMode.Open, FileAccess.Read, FileShare.Read)).ToArray();
                    try
                    {
                        preview.AddExpression(name);
                        preview.SetBreathes(Stance.Flat, breathes);
                    }
                    finally { foreach (var file in files) file.Dispose(); }
                    Assert.True(preview.WardrobeNotSaved && preview.MotionsNotSaved);
                    Assert.False(Stored(name));
                }
                Fail("One", true);
                yield return null;
                yield return null;
                Assert.True(preview.WardrobeNotSaved, "Not in every frame");
                var next = typeof(AvatarPreview).GetField("nextRetry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                Assert.Greater((double)next.GetValue(preview), Time.unscaledTimeAsDouble);
                next.SetValue(preview, .001);
                yield return null;
                yield return null;
                Assert.False(preview.WardrobeNotSaved || preview.MotionsNotSaved);
                Assert.True(Stored("One"));
                CollectionAssert.IsEmpty(new FaceStore(dir).LoadStill());

                // The end is the last chance.
                Fail("Two", false);
                host.SetActive(false);
                Assert.True(Stored("Two"));
                CollectionAssert.AreEqual(new[] { Stance.Flat }, new FaceStore(dir).LoadStill());
            }
            finally
            {
                (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.LoadHair) = originals;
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
