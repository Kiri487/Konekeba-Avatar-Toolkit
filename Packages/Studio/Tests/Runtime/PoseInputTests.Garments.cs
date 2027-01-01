using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine.UIElements;
#endif

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator ClothesJoinTheBodyAndBecomeAnOutfitOfTheirOwn()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalGarment = AvatarPreview.OpenGarment;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioGarments-" + Guid.NewGuid().ToString("N"));
            string folder = "Assets/StudioGarments-" + Guid.NewGuid().ToString("N");
            var source = new GameObject("Synthetic body");
            var host = new GameObject("Garments");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var made = new List<UnityEngine.Object>();
            EditorWindow window = null;
            try
            {
                Transform Find(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
                Transform Bone(Transform parent, string name, Vector3 place)
                {
                    var bone = new GameObject(name).transform;
                    bone.SetParent(parent, false);
                    bone.localPosition = place;
                    return bone;
                }
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Bag";
                cube.transform.SetParent(source.transform, false);
                var material = cube.GetComponent<Renderer>().sharedMaterial;
                source.AddComponent<Animator>().avatar = avatar;

                // Clothes with the same skeleton, but every bone carries an extra ending.
                GameObject Clothes(string name, string ending, Vector3 shift)
                {
                    var root = new GameObject(name);
                    made.Add(root);
                    // The place of the Prefab itself says nothing about the fit.
                    root.transform.position = new Vector3(5, 0, 0);
                    var skeleton = UnityEngine.Object.Instantiate(Find(source.transform, "Hips").gameObject, root.transform, false).transform;
                    skeleton.localPosition += shift;
                    foreach (var t in skeleton.GetComponentsInChildren<Transform>(true))
                        t.name = (t == skeleton ? "Hips" : t.name) + ending;
                    return root;
                }
                var shirt = Clothes("Shirt", "_New", Vector3.zero);
                var bodyChest = Find(source.transform, "Chest");
                Bone(bodyChest, "Twist", Vector3.up * .05f);
                Bone(bodyChest, "Skirt", Vector3.up * .05f);
                Bone(Find(source.transform, "Spine"), "Strap", Vector3.zero);
                var chest = Find(shirt.transform, "Chest_New");
                var bones = new[]
                {
                    chest, Bone(chest, "Twist_New", Vector3.up * .05f), Bone(chest, "Skirt_New", Vector3.up * .15f),
                    Bone(chest, "Strap_New", Vector3.zero), Bone(chest, "Lace", Vector3.right * .1f)
                };
                var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f }, triangles = new[] { 0, 1, 2 } };
                made.Add(mesh);
                // The name of an expression, which must not count as one of the face.
                mesh.AddBlendShapeFrame("jawOpen", 100, new[] { Vector3.up, Vector3.up, Vector3.up }, null, null);
                mesh.boneWeights = new[] { 1, 2, 4 }.Select(i => new BoneWeight { boneIndex0 = i, weight0 = 1 }).ToArray();
                mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * shirt.transform.localToWorldMatrix).ToArray();
                SkinnedMeshRenderer Skin(GameObject root, string name, Transform[] rig)
                {
                    var skin = new GameObject(name).AddComponent<SkinnedMeshRenderer>();
                    skin.transform.SetParent(root.transform, false);
                    skin.sharedMesh = mesh;
                    skin.bones = rig;
                    skin.sharedMaterial = material;
                    return skin;
                }
                Skin(shirt, "Bag", bones);
                Skin(shirt, "Scarf", bones).gameObject.SetActive(false);
                var beside = Clothes("Beside", "", Vector3.right * .2f);
                Skin(beside, "Vest", Enumerable.Repeat(Find(beside.transform, "Chest"), 5).ToArray());
                // Written in another way, but still the same bones.
                foreach (var t in Find(beside.transform, "Hips").GetComponentsInChildren<Transform>(true)) t.name = t.name.ToUpperInvariant();
                var stranger = new GameObject("Stranger");
                made.Add(stranger);
                Skin(stranger, "Cloak", Enumerable.Repeat(Bone(stranger.transform, "Root", Vector3.zero), 5).ToArray());

                string Id() => Guid.NewGuid().ToString("N");
                string body = Id(), shirtId = Id(), besideId = Id(), strangerId = Id(), gone = Id();
                var closet = new Dictionary<string, GameObject> { [shirtId] = shirt, [besideId] = beside, [strangerId] = stranger };
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: body);
                AvatarPreview.OpenModel = guid => PrefabAdapter.Create(source, guid: guid);
                AvatarPreview.OpenGarment = guid => closet.TryGetValue(guid, out var found) ? found : null;
                Transform owner = null;
                AvatarPreview.LoadHair = (asset, copies, _) =>
                {
                    if (asset != shirt) return null;
                    var motion = new HairMotion(owner = copies[asset.transform]);
                    motion.Add(copies[bones[2]], Vector3.down * .1f, new HairMotion.Parameters { part = MotionPart.Other, pull = .2f, spring = .5f });
                    return motion;
                };
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                preview.Open = (s, name) =>
                {
                    feed = new Feed();
                    return s.StartInput(() => feed, () => new Engine(), () => new Engine(), () => new Engine(), name);
                };
                host.SetActive(true);
                IEnumerator Frames() { for (int i = 0; i < 3; i++) yield return null; }
                yield return Frames();
                var plain = preview.WornOutfit;
                var character = preview.WornCharacter;
                Transform Live() => preview.Hands.Left.Hand.root;
                SkinnedMeshRenderer Worn(string name) => Live().GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(s => s.name.EndsWith("_" + name));
                bool Dress(string name, string guid, bool replace = false) =>
                    preview.Dress(preview.WornCharacter, preview.WornOutfit, name, guid, replace);
                bool Seen(string name) => Worn(name).enabled && Worn(name).gameObject.activeInHierarchy;
                var jaw = preview.TrackingFace.Rig.Map.Labels[(int)FaceChannel.JawOpen];
                Assert.True(preview.StartTracking("mock", TrackingMode.Face));
                var camera = preview.TrackingFace.Camera;
                preview.ShowPart(preview.Parts.Items.Single(p => p.Key == "Bag"), false);

                Assert.True(Dress("Shirt", shirtId));
                yield return Frames();
                var dressed = preview.WornOutfit;
                Assert.IsNull(preview.FailedReason);
                Assert.AreNotSame(plain, dressed);
                Assert.AreEqual("Shirt", dressed.name);
                Assert.AreSame(character, preview.WornCharacter);
                Assert.AreSame(camera, preview.TrackingFace.Camera, "Tracking continues");
                Assert.True(preview.TrackingFace.Active);
                Assert.AreEqual(0, plain.garments.Count);
                Assert.False(preview.LooseFit);

                // Body bones merge, and so does the same helper bone. A shared name alone is not enough.
                var worn = Worn("Bag").bones;
                Assert.AreSame(Find(Live(), "Chest"), worn[0]);
                Assert.AreSame(Find(Live(), "Twist"), worn[1]);
                for (int i = 2; i < 5; i++)
                {
                    StringAssert.StartsWith("Shirt_", worn[i].name);
                    Assert.AreSame(worn[0], worn[i].parent);
                }
                Assert.AreEqual(.15f, worn[2].localPosition.y, .001f);
                Assert.AreEqual(1, Live().GetComponentsInChildren<Transform>(true).Count(t => t.name == "Hips"));
                Assert.AreEqual(1, preview.Hair.Count, "Clothes bring their physics");
                Assert.AreSame(preview.Hands.Left.Hand.GetComponentInParent<Animator>().transform, owner);
                Assert.AreEqual(jaw, preview.TrackingFace.Rig.Map.Labels[(int)FaceChannel.JawOpen], "Clothes must not change expressions");

                // Both have a "Bag". Each keeps its own switch.
                var bag = preview.Parts.Items.Single(p => p.Name == "Bag" && p.Garment != null);
                Assert.False(preview.Parts.Items.Single(p => p.Key == "Bag").Shown, "Starts from the worn outfit");
                Assert.True(Seen("Bag"));
                Assert.False(Seen("Scarf"));
                preview.ShowPart(preview.Parts.Items.Single(p => p.Name == "Scarf"), true);
                preview.ShowGarment(shirtId, false);
                Assert.False(Seen("Bag") || Seen("Scarf"));
                Assert.False(preview.Hair.HasActive(MotionPart.Other));
                preview.ShowGarment(shirtId, true);
                Assert.True(Seen("Bag") && Seen("Scarf"));
                Assert.True(preview.Hair.HasActive(MotionPart.Other));
                preview.ShowPart(bag, false);
                Assert.False(Seen("Bag"));

                // Copies are independent and need no reload.
                var live = Live();
                var tuning = Sway.Default;
                tuning.amount = .6f;
                preview.TunePhysics(MotionPart.Other, tuning);
                preview.HairHands = true;
                WearCopy(preview);
                Assert.AreEqual(.6f, preview.WornOutfit.physics.parts[(int)MotionPart.Other].amount);
                Assert.True(preview.HairHands);
                preview.HairEnabled = false;
                preview.HairHands = false;
                preview.SetCollisions(false);
                preview.ShowGarment(shirtId, false);
                var copyId = preview.WornOutfit.id;
                preview.TunePhysics(MotionPart.Other, Sway.Default);
                Assert.AreEqual(.6f, dressed.physics.parts[(int)MotionPart.Other].amount);
                Assert.True(preview.Store.LoadWardrobe(out _).characters.Single(c => c.id == character.id).Current.physics.off);
                preview.Wear(character, dressed);
                Assert.AreEqual(1f, preview.Store.LoadWardrobe(out _).characters.Single(c => c.id == character.id)
                    .outfits.Single(o => o.id == copyId).physics.parts[(int)MotionPart.Other].amount);
                Assert.True(preview.HairEnabled && preview.HairHands && !preview.WornOutfit.physics.collisionsOff);
                Assert.AreSame(live, Live());
                Assert.True(Seen("Scarf"));
                Assert.False(Seen("Bag"));

                // Back to the plain model and to the clothes again.
                preview.Wear(character, plain);
                yield return Frames();
                Assert.False(Live().GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("Shirt")));
                preview.Wear(character, dressed);
                yield return Frames();
                Assert.True(Seen("Scarf"));
                Assert.False(Seen("Bag"));
                Assert.False(Dress("Shirt", shirtId), "Already worn");

                // Clothes that cannot be worn leave everything as it is.
                int count = character.outfits.Count;
                foreach (var (id, reason) in new[] { (strangerId, "No matching bones"), (gone, "Missing clothes file") })
                {
                    Assert.True(Dress("Other", id));
                    yield return Frames();
                    Assert.AreEqual(reason, preview.FailedReason);
                    Assert.AreSame(dressed, preview.WornOutfit);
                    Assert.AreEqual(count, character.outfits.Count);
                    Assert.True(Seen("Scarf"));
                }
                // A skeleton beside the body still works, keeps its shape and is reported.
                Assert.True(Dress("Beside", besideId));
                yield return Frames();
                Assert.True(preview.LooseFit);
                Assert.AreEqual(2, preview.WornOutfit.garments.Count);
                var vest = Worn("Vest").bones[0];
                Assert.AreSame(Find(Live(), "Chest"), vest.parent);
                Assert.AreEqual(.2f, vest.localPosition.x, .001f);
                preview.Wear(character, dressed);
                yield return Frames();
                Assert.False(preview.LooseFit);

                // Everything returns after a restart.
                var stored = new FaceStore(dir).LoadWardrobe(out bool writable);
                Assert.True(writable);
                var saved = stored.characters.Single(c => c.id == character.id).outfits.Single(o => o.id == dressed.id);
                Assert.AreEqual(shirtId, saved.garments.Single().guid);
                Assert.AreEqual(2, saved.parts.Count(p => p.key.StartsWith("garment-" + shirtId)));
                Assert.AreEqual(0, JsonUtility.FromJson<Outfit>("{\"name\":\"Old\"}").garments.Count);

                // The panel groups clothes and asks before putting them on.
                AssetDatabase.CreateFolder("Assets", folder.Substring(7));
                var asset = new GameObject("Dropped Variant");
                made.Add(asset);
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(asset.transform, false);
                string file = folder + "/Dropped Variant.prefab";
                PrefabUtility.SaveAsPrefabAsset(asset, file);
                closet[AssetDatabase.AssetPathToGUID(file)] = beside;
                var type = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
                // Many clothes carry a humanoid of their own. Without a body they are still clothes, but only on a character.
                var isGarment = type.GetMethod("IsGarment");
                bool Garment(string name, string mesh, bool onCharacter)
                {
                    var human = new GameObject(name);
                    made.Add(human);
                    var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    part.name = mesh;
                    part.transform.SetParent(human.transform, false);
                    human.AddComponent<Animator>().avatar = AssetDatabase.LoadAssetAtPath<Avatar>(folder + "/Human.asset");
                    string target = folder + "/" + name + ".prefab";
                    PrefabUtility.SaveAsPrefabAsset(human, target);
                    return (bool)isGarment.Invoke(null, new object[] { AssetDatabase.AssetPathToGUID(target), onCharacter });
                }
                AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(avatar), folder + "/Human.asset");
                Assert.True(AssetDatabase.LoadAssetAtPath<Avatar>(folder + "/Human.asset").isHuman);
                Assert.True(Garment("HumanClothes", "Skirt", true));
                Assert.False(Garment("HumanClothes", "Skirt", false));
                Assert.False(Garment("HumanModel", "Body", true));
                window = (EditorWindow)ScriptableObject.CreateInstance(type);
                window.Show();
                var root = window.rootVisualElement;
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Panel();
                var physics = root.Q("wardrobe-settings").Q<Foldout>("outfit-physics");
                Assert.NotNull(physics);
                Assert.IsNull(physics.Q<Toggle>("physics-auto"), "Only authored chains");
                var amount = physics.Q<Slider>("physics-Other-amount");
                OutfitPhysics SavedPhysics() => preview.Store.LoadWardrobe(out _).characters.Single(c => c.id == character.id).Current.physics;
                Assert.AreEqual(.6f, amount.value);
                amount.value = .9f;
                Assert.AreEqual(.6f, SavedPhysics().parts[(int)MotionPart.Other].amount);
                amount.value = 1.25f;
                Assert.AreEqual(1.25f, preview.WornOutfit.physics.parts[(int)MotionPart.Other].amount);
                Assert.AreEqual(.6f, SavedPhysics().parts[(int)MotionPart.Other].amount);
                yield return new WaitForSecondsRealtime(.6f);
                yield return null;
                Assert.AreEqual(1.25f, SavedPhysics().parts[(int)MotionPart.Other].amount);
                // One kind returns by itself. The others and the switches stay.
                var kept = Sway.Default;
                kept.speed = 1.5f;
                preview.TunePhysics(MotionPart.Hair, kept);
                yield return Panel();
                Button Restore() => root.Q("wardrobe-settings").Q<Button>("physics-Other-reset");
                Restore().GetFirstAncestorOfType<Foldout>().value = true;
                yield return Panel();
                Assert.AreEqual(DisplayStyle.Flex, Restore().style.display.value);
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = Restore();
                    Restore().SendEvent(submit);
                }
                Assert.AreNotEqual(Sway.Default, preview.WornOutfit.physics.parts[(int)MotionPart.Other], "Asked first");
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = root.Q<Button>("question-yes");
                    root.Q<Button>("question-yes").SendEvent(submit);
                }
                yield return Panel();
                Assert.AreEqual(Sway.Default, preview.WornOutfit.physics.parts[(int)MotionPart.Other]);
                Assert.AreEqual(kept, preview.WornOutfit.physics.parts[(int)MotionPart.Hair]);
                Assert.True(preview.HairEnabled && preview.HairHands);
                Assert.AreEqual(1f, amount.value);
                Assert.AreEqual(DisplayStyle.None, Restore().style.display.value, "Nothing to restore");
                physics.Q<Toggle>("hair-enabled").value = false;
                Assert.False(preview.HairEnabled);
                Assert.True(SavedPhysics().off);
                preview.ResetPhysics();
                Assert.True(preview.HairEnabled && !preview.HairHands);
                var fold = root.Q<Foldout>("garment-" + shirtId);
                Assert.AreEqual("Shirt", fold.text);
                Assert.AreEqual(2, fold.Query(className: "part-row").ToList().Count);
                // The switch sits in the heading, and a click on it must not fold the group.
                var whole = fold.Q<Toggle>("garment-worn-" + shirtId);
                void Click(VisualElement target)
                {
                    foreach (var kind in new[] { EventType.MouseDown, EventType.MouseUp })
                        window.SendEvent(new Event { type = kind, button = 0, clickCount = 1, mousePosition = target.worldBound.center });
                }
                ScrollView page = whole.GetFirstAncestorOfType<ScrollView>();
                type.GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Public).Invoke(window, new object[] { 4 });
                yield return Panel();
                page.ScrollTo(whole);
                yield return Panel();
                Click(whole);
                yield return Panel();
                Assert.False(whole.value);
                Assert.True(fold.value);
                Click(fold.Q<Label>(className: Foldout.textUssClassName));
                yield return Panel();
                Assert.False(fold.value);
                Assert.False(whole.value);
                fold.value = true;
                yield return Panel();
                Assert.False(Seen("Scarf"));
                Assert.False(root.Q<Toggle>("part-" + bag.Key).enabledSelf);
                fold.Q<Toggle>("garment-worn-" + shirtId).value = true;
                yield return Panel();
                Assert.True(Seen("Scarf"));

                var add = type.GetMethod("AddModel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                VisualElement Ask() => root.Q("dressing");
                void Press(string id)
                {
                    using (var submit = NavigationSubmitEvent.GetPooled())
                    {
                        submit.target = root.Q<Button>(id);
                        root.Q<Button>(id).SendEvent(submit);
                    }
                }
                add.Invoke(window, new object[] { null, file, GarmentKind.Unset });
                StringAssert.Contains("Dropped", root.Q<Label>("wardrobe-hint").text);
                Assert.IsNull(Ask());

                // Any outfit can be the base. Nothing happens before the choice.
                add.Invoke(window, new object[] { character, file, GarmentKind.Unset });
                yield return Panel();
                Assert.NotNull(Ask());
                var bases = root.Q<DropdownField>("dressing-base");
                Assert.AreEqual(dressed.name, bases.value);
                CollectionAssert.AreEqual(character.outfits.Select(o => o.name), bases.choices);
                Press("dress-cancel");
                yield return Panel();
                Assert.IsNull(Ask());
                Assert.AreSame(dressed, preview.WornOutfit);

                // A drop is itself an event, so the texts of the new fields are only told about after it.
                // They are no choice, and the place that was found stays.
                void Drop(ChangeEvent<int> e)
                {
                    root.UnregisterCallback<ChangeEvent<int>>(Drop);
                    add.Invoke(window, new object[] { character, file, GarmentKind.Unset });
                }
                root.RegisterCallback<ChangeEvent<int>>(Drop);
                using (var drop = ChangeEvent<int>.GetPooled(0, 1))
                {
                    drop.target = root;
                    root.SendEvent(drop);
                }
                yield return Panel();
                Assert.AreEqual(root.Q<DropdownField>("dressing-place").choices[0], root.Q<DropdownField>("dressing-place").value);
                Assert.True(root.Q<Button>("dress-add").enabledSelf, "Dropped with the mouse");
                Press("dress-cancel");
                yield return Panel();
                Assert.IsNull(Ask());

                add.Invoke(window, new object[] { character, file, GarmentKind.Unset });
                bases = root.Q<DropdownField>("dressing-base");
                bases.value = plain.name;
                Assert.True(root.Q<Toggle>("dressing-new").value, "A set of clothes is an outfit of its own");
                Press("dress-add");
                yield return Panel();
                Assert.AreEqual("Dropped", preview.WornOutfit.name);
                Assert.AreEqual(1, preview.WornOutfit.garments.Count);
                Assert.AreEqual(0, plain.garments.Count);
                Assert.IsNull(Ask());
                // The same clothes cannot go on twice.
                add.Invoke(window, new object[] { character, file, GarmentKind.Unset });
                yield return Panel();
                bases = root.Q<DropdownField>("dressing-base");
                Assert.False(root.Q<Button>("dress-add").enabledSelf);

                // Added to an outfit that already has clothes, in its place and with its switches.
                count = character.outfits.Count;
                int place = character.outfits.IndexOf(dressed);
                bases.value = dressed.name;
                yield return Panel();
                root.Q<Toggle>("dressing-new").value = false;
                yield return Panel();
                Press("dress-add");
                yield return Panel();
                var mixed = preview.WornOutfit;
                Assert.AreEqual(count, character.outfits.Count);
                Assert.AreSame(mixed, character.outfits[place]);
                Assert.AreEqual(dressed.id, mixed.id);
                Assert.AreEqual(dressed.name, mixed.name);
                Assert.AreEqual(2, mixed.garments.Count);
                Assert.True(Seen("Scarf") && Seen("Vest"));
                Assert.False(Seen("Bag"));

                // Clothes that do not fit leave the outfit as it was.
                Assert.True(Dress("Stranger", strangerId, true));
                yield return Frames();
                Assert.AreSame(mixed, preview.WornOutfit);
                Assert.AreSame(mixed, character.outfits[place]);

                // One of them can be taken out again, after a question. The other keeps its switches.
                Press("garment-remove-" + mixed.garments[1].guid);
                Press("question-no");
                yield return Panel();
                Assert.AreEqual(2, preview.WornOutfit.garments.Count);
                Press("garment-remove-" + mixed.garments[1].guid);
                Press("question-yes");
                yield return Panel();
                Assert.AreEqual(shirtId, preview.WornOutfit.garments.Single().guid);
                Assert.AreEqual(dressed.id, preview.WornOutfit.id);
                Assert.True(Seen("Scarf"));
                Assert.False(Seen("Bag"));
                Press("garment-remove-" + shirtId);
                Press("question-yes");
                yield return Panel();
                Assert.AreEqual(0, preview.WornOutfit.garments.Count);
                Assert.False(preview.WornOutfit.parts.Any(p => p.key.StartsWith("garment-")));
                Assert.AreEqual(count, character.outfits.Count);
                Assert.AreSame(camera, preview.TrackingFace.Camera, "Tracking continued throughout");
                Assert.AreEqual(0, new FaceStore(dir).LoadWardrobe(out _).characters
                    .Single(c => c.id == character.id).outfits[place].garments.Count);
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
                AssetDatabase.DeleteAsset(folder);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            yield return null;
        }
#endif
    }
}
