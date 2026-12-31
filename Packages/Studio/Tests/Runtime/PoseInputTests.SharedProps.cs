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
        public IEnumerator PropsLeaveClothesAndOtherCharactersAlone()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalGarment = AvatarPreview.OpenGarment;
            var originalMaterial = AvatarPreview.OpenMaterial;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioProps-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic body");
            var host = new GameObject("Accessories");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            var made = new List<UnityEngine.Object>();
            EditorWindow window = null;
            try
            {
                Transform Find(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Body";
                cube.transform.SetParent(source.transform, false);
                var material = cube.GetComponent<Renderer>().sharedMaterial;
                var sourceHead = Find(source.transform, "Head");
                var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                made.Add(ball);
                var sphere = ball.GetComponent<MeshFilter>().sharedMesh;
                GameObject Ball(string name, Transform parent, Vector3 at, float size)
                {
                    var item = new GameObject(name);
                    item.AddComponent<MeshFilter>().sharedMesh = sphere;
                    item.AddComponent<MeshRenderer>().sharedMaterial = material;
                    item.transform.SetParent(parent, false);
                    item.transform.localPosition = at;
                    item.transform.localScale = Vector3.one * size;
                    return item;
                }
                var crown = new Vector3(0, .1f, .01f);
                Ball("Hair", sourceHead, crown, .2f);

                // A single object without a skeleton, turned and scaled by its file, and away from its own origin.
                var cup = new GameObject("Cup");
                made.Add(cup);
                cup.transform.position = Vector3.one * 7;
                cup.transform.localRotation = Quaternion.Euler(-90, 0, 0);
                Ball("Glass", cup.transform, Vector3.right * 3, .1f);
                var wig = new GameObject("Wig");
                made.Add(wig);
                Ball("Hair_Long", wig.transform, Vector3.zero, .2f);
                var pin = new GameObject("Pin");
                made.Add(pin);
                Ball("Star", pin.transform, Vector3.zero, .05f);
                string Id() => Guid.NewGuid().ToString("N");
                string body = Id(), cupId = Id(), wigId = Id(), pinId = Id();
                var closet = new Dictionary<string, GameObject> { [cupId] = cup, [wigId] = wig, [pinId] = pin };
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: body);
                AvatarPreview.OpenModel = guid => PrefabAdapter.Create(source, guid: guid);
                AvatarPreview.OpenGarment = guid => closet.TryGetValue(guid, out var found) ? found : null;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Frames() { for (int i = 0; i < 3; i++) yield return null; }
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Frames();
                Assert.IsNull(preview.FailedReason);
                var character = preview.WornCharacter;
                bool Put(string name, string guid, string at, GarmentKind kind = GarmentKind.Unset, bool replace = true) =>
                    preview.Dress(character, preview.WornOutfit, name, guid, replace, at, kind: kind);
                Garment In(Outfit outfit, string guid) => outfit.garments.SingleOrDefault(g => g.guid == guid);
                Outfit Named(string name) => character.outfits.Single(o => o.name == name);
                bool Seen(string name) => preview.Hands.Left.Hand.GetComponentInParent<Animator>().GetComponentsInChildren<Renderer>(true)
                    .Any(r => r.name.EndsWith("_" + name) && r.enabled && r.gameObject.activeInHierarchy);
                ModelPart Hair() => preview.Parts.Items.Single(p => p.Name == "Hair" && p.Garment == null);
                // The coat of one outfit and two props are made of the same material.
                var cloth = new Material(material) { name = "Cloth" };
                made.Add(cloth);
                var red = new Material(material) { name = "Red" };
                made.Add(red);
                var blue = new Material(material) { name = "Blue" };
                made.Add(blue);
                foreach (var thing in new[] { cup, wig, pin }) thing.GetComponentInChildren<Renderer>().sharedMaterial = cloth;
                string redId = Id() + ":2100000", blueId = Id() + ":2100000";
                AvatarPreview.OpenMaterial = key => key == redId ? red : key == blueId ? blue : null;
                MaterialSlot Cloth(string guid) => preview.Materials.Items.Single(m => m.Name == "Cloth" && m.Parts[0].Garment.guid == guid);
                Material On(string name) => preview.Hands.Left.Hand.GetComponentInParent<Animator>().GetComponentsInChildren<Renderer>(true)
                    .Last(r => r.name.EndsWith("_" + name)).sharedMaterial;
                IEnumerator Wear(string name)
                {
                    preview.Wear(character, Named(name));
                    yield return Frames();
                    Assert.IsNull(preview.FailedReason);
                    Assert.AreEqual(name, preview.WornOutfit.name);
                }
                preview.Rename(character, preview.WornOutfit, "One");
                preview.Rename(character, preview.CopyOutfit(character, preview.WornOutfit), "Two");
                Assert.True(Put("Coat", wigId, "Hips"));
                yield return Frames();
                Assert.True(preview.SetMaterial(Cloth(wigId), null, redId));
                yield return Wear("Two");
                Assert.True(Put("Pin", pinId, "RightHand", GarmentKind.Prop));
                yield return Frames();
                yield return Wear("One");
                Assert.AreEqual((red, cloth), (On("Hair_Long"), On("Star")), "Each as it was");
                yield return Wear("Two");
                Assert.True(preview.SetMaterial(Cloth(pinId), null, blueId));
                yield return Wear("One");
                Assert.AreEqual((red, blue), (On("Hair_Long"), On("Star")), "Only the prop follows");
                yield return Wear("Two");
                Assert.AreEqual(blueId, preview.ChosenMaterial(Cloth(pinId)).material);
                Assert.True(preview.ResetMaterial(Cloth(pinId), null, MaterialAspect.Material));
                yield return Wear("One");
                Assert.AreEqual((red, cloth), (On("Hair_Long"), On("Star")));

                // A copy looks the same, also where one object was changed alone.
                string pinKey = In(preview.WornOutfit, pinId).Key;
                Assert.True(preview.SetMaterial(Cloth(pinId), Cloth(pinId).Parts[0], blueId));
                Assert.True(preview.CopyGarment(pinKey));
                yield return Frames();
                string second = preview.WornOutfit.garments.Last(g => g.guid == pinId).Key;
                Assert.AreNotEqual(pinKey, second);
                Assert.AreEqual((red, blue), (On("Hair_Long"), On("Star")));
                string[] Props(Outfit outfit) => outfit.garments.Where(AvatarPreview.IsProp).Select(g => g.Key).ToArray();

                // Each has its own color, which stays while the file of one is gone, also when the other one is removed.
                Assert.True(Put("Cup", cupId, "RightHand", GarmentKind.Prop));
                yield return Frames();
                Assert.True(preview.SetMaterial(Cloth(cupId), null, redId));
                Assert.AreEqual((blue, red), (On("Star"), On("Glass")));
                Assert.True(preview.CopyGarment(pinKey));
                yield return Frames();
                string third = Props(preview.WornOutfit)[1];
                Assert.AreEqual(4, Props(preview.WornOutfit).Length);
                foreach (var outfit in character.outfits) CollectionAssert.AreEqual(Props(preview.WornOutfit), Props(outfit), "The same order everywhere");
                foreach (var extra in new[] { third, second })
                {
                    closet.Remove(cupId);
                    preview.Undress(extra);
                    yield return Frames();
                    Assert.IsNull(preview.FailedReason);
                    Assert.False(Seen("Glass"));
                    closet[cupId] = cup;
                    Assert.False(preview.IsTaken(In(preview.WornOutfit, cupId)), "Back again, but not loaded yet");
                    preview.ReloadModel();
                    yield return Frames();
                    Assert.AreEqual((blue, red), (On("Star"), On("Glass")));
                }

                // A broken one is left out as well, whatever is wrong with it, but cannot be added.
                var glass = cup.GetComponentInChildren<MeshFilter>();
                var skin = new GameObject("Lost").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(cup.transform, false);
                IEnumerator Broken(string problem)
                {
                    StringAssert.StartsWith(problem, AvatarPreview.PropProblem(In(preview.WornOutfit, cupId)));
                    preview.ReloadModel();
                    yield return Frames();
                    Assert.IsNull(preview.FailedReason);
                    Assert.True(Seen("Star") && !Seen("Glass"));
                }
                yield return Broken("Missing skin mesh");
                UnityEngine.Object.DestroyImmediate(skin.gameObject);
                glass.sharedMesh = null;
                yield return Broken("No renderers");
                glass.sharedMesh = sphere;
                glass.GetComponent<Renderer>().sharedMaterial = null;
                yield return Broken("Missing or unsupported shader");
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Model not loaded"));
                Assert.True(Put("Cup", cupId, "RightHand", GarmentKind.Prop));
                yield return Frames();
                StringAssert.StartsWith("Missing or unsupported shader", preview.FailedReason);
                Assert.AreEqual(2, Props(preview.WornOutfit).Length);
                glass.GetComponent<Renderer>().sharedMaterial = cloth;
                preview.ReloadModel();
                yield return Frames();
                Assert.AreEqual((blue, red), (On("Star"), On("Glass")));

                // One that comes back is there with the next outfit.
                closet.Remove(cupId);
                preview.ReloadModel();
                yield return Frames();
                Assert.False(Seen("Glass"));
                closet[cupId] = cup;
                yield return Wear("Two");
                Assert.True(Seen("Glass") && preview.IsTaken(In(preview.WornOutfit, cupId)));

                // The live objects follow the record of the outfit that is worn.
                yield return Wear("One");
                yield return Wear("Two");
                foreach (var part in preview.Parts.Items.Where(p => p.Garment != null))
                    Assert.AreSame(preview.WornOutfit.garments.Find(g => g.Key == part.Garment.Key), part.Garment);
                yield return Wear("One");
                preview.Undress(In(preview.WornOutfit, cupId).Key);
                yield return Frames();
                yield return Wear("Two");
                Assert.AreEqual(blue, On("Star"));
                Assert.AreEqual(redId, Named("One").materials.Single(m => m.part == "").material, "Taking a prop away leaves the coat alone");

                // Another character with a prop of its own, whose model is gone.
                var type = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
                var twin = preview.CopyCharacter(character);
                Assert.True(preview.Dress(twin, twin.Current, "Cup", cupId, true, "RightHand", kind: GarmentKind.Prop));
                yield return Frames();
                Assert.AreEqual(twin, preview.WornCharacter);
                string cupKey = In(preview.WornOutfit, cupId).Key;
                Assert.True(preview.GripGarment(cupKey, GripKind.Hold, .7f, 0, 0, 0));
                yield return Wear("Two");
                window = (EditorWindow)ScriptableObject.CreateInstance(type);
                window.Show();
                yield return Panel();
                var root = window.rootVisualElement;
                void Press(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.True(button != null && button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                Press("tab-4");
                yield return Panel();
                Assert.IsNull(root.Q("prop-" + cupKey));
                var gone = Id();
                foreach (var outfit in twin.outfits) outfit.guid = gone;
                var openModel = AvatarPreview.OpenModel;
                AvatarPreview.OpenModel = guid => guid == gone ? null : openModel(guid);
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Model not loaded"));
                Press("character-" + preview.Characters.ToList().IndexOf(twin));
                yield return Panel();
                Assert.AreEqual(character, preview.WornCharacter);
                Assert.NotNull(preview.FailedReason);
                Assert.IsNull(root.Q("prop-" + cupKey), "The cards are those of the worn character");
                Assert.NotNull(root.Q("prop-" + pinKey));
                foreach (var outfit in twin.outfits) outfit.guid = body;

                // Without its file, a prop is left out and can still be removed.
                closet.Remove(cupId);
                preview.Wear(twin, twin.Current);
                yield return Panel();
                Assert.IsNull(preview.FailedReason);
                Assert.AreEqual(twin, preview.WornCharacter);
                Assert.True(Seen("Star") && !Seen("Glass"));
                Assert.NotNull(root.Q("prop-missing-" + cupKey));
                Assert.True(!root.Q("prop-" + cupKey).ClassListContains("live") && root.Q("prop-" + pinKey).ClassListContains("live"));
                Assert.AreEqual(DisplayStyle.None, root.Q("garment-adjust-" + cupKey).resolvedStyle.display);
                Assert.True(twin.outfits.All(o => In(o, cupId)?.grip == GripKind.Hold), "Nothing is lost");
                Assert.False(preview.IsTaken(In(preview.WornOutfit, cupId)));
                Assert.True(preview.IsTaken(In(preview.WornOutfit, pinId)));
                preview.ShowGarment(pinKey, false);
                Assert.False(preview.IsTaken(In(preview.WornOutfit, pinId)), "Put away, so it is not exported");
                Press("garment-remove-" + cupKey);
                Press("question-yes");
                yield return Panel();
                Assert.True(twin.outfits.All(o => In(o, cupId) == null));
                Assert.IsNull(root.Q("prop-" + cupKey));

                // What was just added opens, also when its name was taken.
                closet[cupId] = cup;
                string opened = null;
                foreach (string at in new[] { "左手", "右手" })
                {
                    type.GetMethod("Dress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(window, new object[] { twin, "Cup", cupId, GarmentKind.Prop });
                    yield return Panel();
                    root.Q<DropdownField>("dressing-place").value = at;
                    yield return Panel();
                    Press("dress-add");
                    yield return Panel();
                    Assert.IsNull(preview.FailedReason);
                    var newest = preview.WornOutfit.garments.Last();
                    Assert.AreNotEqual(opened, opened = newest.Key);
                    Assert.True(root.Q("garment-adjust-" + opened).ClassListContains("live"), newest.name);
                    Assert.True(root.Query<Label>().ToList().Any(l => l.text.Contains("已加入「" + newest.name + "」")), newest.name);
                }

                // An object that its file hides is offered, or it could never be seen.
                Assert.IsNull(root.Q("prop-settings-" + pinKey).Q(className: "parts"));
                pin.GetComponentInChildren<Renderer>().enabled = false;
                preview.ReloadModel();
                yield return Panel();
                preview.ShowGarment(pinKey, true);
                Assert.False(Seen("Star"));
                root.Q("prop-settings-" + pinKey).Q(className: "parts").Q<Toggle>().value = true;
                yield return Panel();
                Assert.True(Seen("Star"));

                // Dropped on the props, a file that cannot be one says so and changes nothing.
                int outfits = twin.outfits.Count;
                type.GetMethod("AddModel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(window, new object[] { twin, "C:/model.vrm", GarmentKind.Prop });
                yield return Panel();
                Assert.AreEqual((outfits, false), (twin.outfits.Count, preview.Loading));
                Assert.True(root.Query<Label>().ToList().Any(l => l.text.StartsWith("VRM 檔無法作為道具")));
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.OpenGarment = originalGarment;
                AvatarPreview.LoadHair = originalHair;
                AvatarPreview.OpenMaterial = originalMaterial;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                foreach (var item in made) UnityEngine.Object.Destroy(item);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            yield return null;
        }
#endif
    }
}
