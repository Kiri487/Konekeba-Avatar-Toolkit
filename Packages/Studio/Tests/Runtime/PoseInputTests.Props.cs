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
        public IEnumerator PropsStayInEveryOutfitBesideWhatBelongsToIt()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalGarment = AvatarPreview.OpenGarment;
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
                preview.Rename(character, preview.WornOutfit, "One");
                preview.Rename(character, preview.CopyOutfit(character, preview.WornOutfit), "Two");
                preview.Rename(character, preview.CopyOutfit(character, preview.WornOutfit), "Three");

                // A prop is in every outfit, with its place, its grip and its switches.
                Assert.True(Put("Cup", cupId, "RightHand", GarmentKind.Prop));
                yield return Frames();
                Assert.IsNull(preview.FailedReason);
                Assert.True(character.outfits.All(o => In(o, cupId)?.kind == GarmentKind.Prop));
                string cupKey = In(preview.WornOutfit, cupId).Key;
                Assert.True(preview.PlaceGarment(cupKey, Vector3.up * .1f, Vector3.zero, 1));
                Assert.True(preview.GripGarment(cupKey, GripKind.Hold, .7f, 0, 0, 0));
                // Right away, before anything was written.
                preview.Wear(character, Named("Two"));
                yield return Frames();
                Assert.AreEqual("Two", preview.WornOutfit.name);
                Assert.AreEqual((.1f, GripKind.Hold, .7f), (In(preview.WornOutfit, cupId).position.y, In(preview.WornOutfit, cupId).grip, In(preview.WornOutfit, cupId).tight));
                Assert.True(Seen("Glass"));
                preview.ShowGarment(cupKey, false);
                preview.Wear(character, Named("One"));
                yield return Frames();
                Assert.False(Seen("Glass"), "Put away in every outfit");
                preview.ShowGarment(cupKey, true);
                Assert.True(character.outfits.All(o => !In(o, cupId).off));
                // Moved a moment before something is added to another outfit.
                Assert.True(preview.PlaceGarment(cupKey, Vector3.up * .15f, Vector3.zero, 1));
                Assert.True(preview.Dress(character, Named("Three"), "Wig", wigId, true, "Head"));
                yield return Frames();
                Assert.AreEqual("Three", preview.WornOutfit.name);
                Assert.True(character.outfits.All(o => Mathf.Approximately(In(o, cupId).position.y, .15f)), "Not back at the old place");
                preview.Undress(wigId);
                yield return Frames();
                preview.Wear(character, Named("One"));
                yield return Frames();

                // Hair belongs to its outfit, and can be shared like any other thing in it.
                Assert.True(Put("Wig", wigId, "Head"));
                yield return Frames();
                Assert.False(AvatarPreview.IsProp(In(preview.WornOutfit, wigId)));
                Assert.IsNull(In(Named("Two"), wigId));
                Assert.True(preview.ShareGarment(wigId, true));
                Assert.True(preview.PlaceGarment(wigId, Vector3.up * .05f, Vector3.zero, 1));
                Assert.True(preview.PlaceGarment(cupKey, Vector3.up * .3f, Vector3.zero, 1));
                foreach (var name in new[] { "Two", "Three" })
                    Assert.AreEqual(.05f, In(Named(name), wigId).position.y, .0001f, name);
                Assert.True(preview.ShareGarment(wigId, false));
                Assert.True(preview.PlaceGarment(wigId, Vector3.up * .2f, Vector3.zero, 1));
                Assert.AreEqual(.05f, In(Named("Two"), wigId).position.y, .0001f, "Adjusted for one outfit");
                preview.Undress(wigId);
                yield return Frames();
                Assert.NotNull(In(Named("Two"), wigId), "Only taken off here");
                Assert.AreEqual(.3f, In(Named("Two"), cupId).position.y, .0001f, "Props follow");

                // New outfits of any model bring the props, but neither a second character nor a second outfit appears for them.
                preview.AddOutfit(character, "Other model", Id(), "");
                yield return Frames();
                Assert.AreEqual(("Other model", 4), (preview.WornOutfit.name, character.outfits.Count));
                Assert.AreEqual(.3f, In(preview.WornOutfit, cupId).position.y, .0001f);
                Assert.True(Seen("Glass"));
                preview.AddOutfit(character, "Again", body, "");
                yield return Frames();
                Assert.AreEqual(4, character.outfits.Count);
                Assert.AreEqual(1, preview.Characters.Count);

                preview.Wear(character, Named("One"));
                yield return Frames();

                var type = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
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
                void Drop(string name, string guid, GarmentKind kind = GarmentKind.Unset) => type.GetMethod("Dress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(window, new object[] { character, name, guid, kind });
                Press("tab-4");
                yield return Panel();
                // One card for each prop. It switches the prop, and the gear changes what is below.
                bool Lit(string id) => root.Q(id).ClassListContains("live");
                bool Below(string id) => root.Q(id).resolvedStyle.display != DisplayStyle.None;
                Assert.NotNull(preview.PropPicture(In(preview.WornOutfit, cupId)));
                Assert.NotNull(root.Q("prop-" + cupKey).Q<Image>().image);
                Assert.True(Lit("prop-" + cupKey) && Below("outfit-content") && !Below("prop-settings-" + cupKey));
                // The title is only the name. Clothes are added in the row of outfits.
                Assert.AreEqual(preview.WornOutfit.name, root.Q<Foldout>("outfit-content").text);
                Assert.IsNull(root.Q("garment-add"));
                Press("prop-" + cupKey);
                Assert.True(character.outfits.All(o => In(o, cupId).off));
                Assert.True(!Lit("prop-" + cupKey) && Below("outfit-content"), "Only switched");
                Press("prop-" + cupKey);
                Assert.True(Lit("prop-" + cupKey) && Seen("Glass"));
                Press("garment-adjust-" + cupKey);
                yield return Panel();
                Assert.True(Lit("garment-adjust-" + cupKey) && Below("prop-settings-" + cupKey) && Below("outfit-content") && Below("outfit-export"));
                Assert.Less(root.Q("prop-settings-" + cupKey).worldBound.yMax, root.Q("outfit-content").worldBound.y + 1);
                Assert.True(Below("accessory-" + cupKey));
                foreach (var id in new[] { "align", "show", "more" }) Assert.IsNull(root.Q("accessory-" + id + "-" + cupKey), id);
                Assert.True(Below("accessory-reset-" + cupKey));
                Press("garment-adjust-" + cupKey);
                yield return Panel();
                Assert.True(!Lit("garment-adjust-" + cupKey) && Below("outfit-content") && Below("outfit-export") && !Below("prop-settings-" + cupKey));
                Press("prop-copy-" + cupKey);
                yield return Panel();
                Assert.True(character.outfits.All(o => o.garments.Count(g => g.guid == cupId && g.kind == GarmentKind.Prop) == 2), "In every outfit");
                string second = preview.WornOutfit.garments.Last(g => g.guid == cupId).Key;
                Assert.AreNotEqual(cupKey, second);
                Press("garment-remove-" + second);
                Press("question-yes");
                yield return Panel();
                Assert.True(character.outfits.All(o => In(o, cupId)?.Key == cupKey));
                Press("prop-name-" + cupKey);
                root.Q<TextField>("prop-name-" + cupKey + "-field").value = "Mug";
                using (var enter = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None))
                {
                    enter.target = root.Q<TextField>("prop-name-" + cupKey + "-field");
                    root.Q<TextField>("prop-name-" + cupKey + "-field").SendEvent(enter);
                }
                yield return Panel();
                Assert.AreEqual("Mug", root.Q<Button>("prop-name-" + cupKey).text);
                Assert.True(character.outfits.All(o => In(o, cupId).name == "Mug"), "The same name in every outfit");
                Assert.False(root.Q("prop-name-" + cupKey).worldBound.Overlaps(root.Q("garment-adjust-" + cupKey).worldBound));
                Press("garment-adjust-" + cupKey);
                Press("outfit-" + character.outfits.IndexOf(preview.WornOutfit));
                yield return Panel();
                Assert.True(Below("prop-settings-" + cupKey), "Stays open while outfits are tried");
                Press("garment-adjust-" + cupKey);
                Assert.NotNull(root.Q("own-parts").Q<Foldout>("parts-3"));
                Drop("Wig", wigId);
                yield return Panel();
                bool Asked(string id) => root.Q(id).style.display.value != DisplayStyle.None;
                Assert.True(Asked("dressing-base") && Asked("dressing-new"));
                root.Q<DropdownField>("dressing-place").value = root.Q<DropdownField>("dressing-place").choices[0];
                yield return Panel();
                Assert.True(Asked("dressing-align"));
                root.Q<Foldout>("outfit-content").value = false;
                Press("dress-add");
                yield return Panel();
                Assert.True(root.Q<Foldout>("outfit-content").value, "Unfolded to adjust what was added");
                Assert.NotNull(root.Q("wardrobe-items").Q("garment-" + wigId));
                // The hair is open since it was added. A prop can be open beside it.
                Press("garment-adjust-" + cupKey);
                yield return Panel();
                Assert.True(Below("accessory-" + wigId) && Below("prop-settings-" + cupKey), "Both together");
                Press("garment-adjust-" + cupKey);
                Assert.True(Below("accessory-" + wigId));

                // What is dropped on the props is one, and goes everywhere.
                Drop("Pin", pinId, GarmentKind.Prop);
                yield return Panel();
                Assert.False(Asked("dressing-base") || Asked("dressing-new"));
                root.Q<DropdownField>("dressing-place").value = root.Q<DropdownField>("dressing-place").choices[0];
                yield return Panel();
                Assert.False(Asked("dressing-align") || Asked("dressing-hide"), "Not for a prop");
                Press("dress-add");
                yield return Panel();
                string pinKey = In(preview.WornOutfit, pinId).Key;
                Assert.True(Below("prop-settings-" + pinKey), "Ready to be adjusted");
                Assert.True(character.outfits.All(o => In(o, pinId) != null));
                Press("garment-remove-" + cupKey);
                Press("question-yes");
                yield return Panel();
                Assert.True(character.outfits.All(o => In(o, cupId) == null));

                var stored = new FaceStore(dir).LoadWardrobe(out bool writable).characters.Single();
                Assert.True(writable);
                Assert.AreEqual(4, stored.outfits.Count(o => In(o, pinId)?.kind == GarmentKind.Prop));
                Assert.AreEqual(3, stored.outfits.Count(o => In(o, wigId)?.kind == GarmentKind.Unset));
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
            yield return null;
        }
#endif
    }
}
