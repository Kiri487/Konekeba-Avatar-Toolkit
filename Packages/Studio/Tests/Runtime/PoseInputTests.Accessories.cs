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
        public IEnumerator AccessoriesGoWhereTheyArePutAndFollowThatPlace()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalGarment = AvatarPreview.OpenGarment;
            var originalMaterial = AvatarPreview.OpenMaterial;
            var originalImage = AvatarPreview.OpenImage;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioAccessories-" + Guid.NewGuid().ToString("N"));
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
                // Hair for a larger head, far from where it belongs, below a bone that the model lacks.
                var wig = new GameObject("Wig");
                made.Add(wig);
                wig.transform.localScale = Vector3.one * 1.5f;
                var wigRoot = new GameObject("Root").transform;
                wigRoot.SetParent(wig.transform, false);
                Ball("Strands", wigRoot, new Vector3(0, .4f, .3f), .3f);
                // Of its own, so that changing it leaves the model alone.
                var strandsLook = new Material(material) { name = "Wig" };
                made.Add(strandsLook);
                wig.GetComponentInChildren<Renderer>().sharedMaterial = strandsLook;
                // Clothes with the skeleton of the body.
                var shirt = new GameObject("Shirt");
                made.Add(shirt);
                var hips = UnityEngine.Object.Instantiate(Find(source.transform, "Hips").gameObject, shirt.transform, false);
                foreach (var drawn in hips.GetComponentsInChildren<Renderer>(true)) UnityEngine.Object.DestroyImmediate(drawn.gameObject);
                hips.name = "Hips";
                var chest = Find(shirt.transform, "Chest");
                var lace = new GameObject("Lace").transform;
                lace.SetParent(chest, false);
                lace.localPosition = Vector3.up * .05f;
                var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f }, triangles = new[] { 0, 1, 2 } };
                made.Add(mesh);
                mesh.boneWeights = new[] { 0, 0, 1 }.Select(i => new BoneWeight { boneIndex0 = i, weight0 = 1 }).ToArray();
                mesh.bindposes = new[] { chest.worldToLocalMatrix, lace.worldToLocalMatrix };
                var cloth = new GameObject("Cloth").AddComponent<SkinnedMeshRenderer>();
                cloth.transform.SetParent(shirt.transform, false);
                (cloth.sharedMesh, cloth.sharedMaterial, cloth.bones) = (mesh, material, new[] { chest, lace });

                string Id() => Guid.NewGuid().ToString("N");
                string body = Id(), cupId = Id(), wigId = Id(), shirtId = Id();
                var closet = new Dictionary<string, GameObject> { [cupId] = cup, [wigId] = wig, [shirtId] = shirt };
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
                Animator Rig() => preview.Hands.Left.Hand.GetComponentInParent<Animator>();
                Transform Bone(HumanBodyBones id) => Rig().GetBoneTransform(id);
                Transform[] Seen(string name) => Rig().GetComponentsInChildren<Renderer>(true).Where(r => r.name.EndsWith("_" + name)).Select(r => r.transform).ToArray();
                Vector3 At(string name) => Seen(name).Single().position;
                Garment Worn(string name) => preview.WornOutfit.garments.Single(g => g.name == name);
                bool Put(string name, string guid, string at) => preview.Dress(preview.WornCharacter, preview.WornOutfit, name, guid, true, at);
                void Near(Vector3 expected, Vector3 actual, string why) => Assert.Less(Vector3.Distance(expected, actual), .002f, why + " " + expected.ToString("F3") + " " + actual.ToString("F3"));

                Assert.True(preview.Follows(shirtId));
                Assert.False(preview.Follows(cupId) || preview.Follows(wigId));
                // The name of the root is no bone, so a place is asked for.
                var cap = new GameObject("head");
                made.Add(cap);
                Ball("Cap", cap.transform, Vector3.zero, .1f);
                string capId = Id();
                closet[capId] = cap;
                Assert.False(preview.Follows(capId));

                // In the middle of the head, whatever origin the file has. It turns with the head, and so do its own directions.
                Assert.True(Put("Cup", cupId, "Head"));
                yield return Frames();
                Assert.IsNull(preview.FailedReason);
                Assert.False(preview.LooseFit);
                var head = Bone(HumanBodyBones.Head);
                Near(head.position, At("Glass"), "Middle");
                Assert.AreEqual(.1f, Seen("Glass").Single().lossyScale.x, .001f);
                var glass = Seen("Glass").Single();
                Assert.True(preview.PlaceGarment(cupId, new Vector3(.1f, .2f, .3f), Vector3.zero, 2));
                Assert.AreSame(glass, Seen("Glass").Single(), "Nothing loads again");
                Near(new Vector3(.1f, .2f, .3f), Quaternion.Inverse(Rig().transform.rotation) * (glass.position - head.position), "Moved");
                Assert.AreEqual(.2f, glass.lossyScale.x, .001f);
                var turned = head.InverseTransformPoint(glass.position);
                head.localRotation = Quaternion.Euler(20, 40, 0) * head.localRotation;
                Near(turned, head.InverseTransformPoint(glass.position), "Follows");
                yield return Frames();
                Assert.False(preview.PlaceGarment(cupId, new Vector3(float.NaN, 0, 0), Vector3.zero, 1));
                Assert.False(preview.PlaceGarment("nothing", Vector3.zero, Vector3.zero, 1));
                Assert.False(preview.AttachGarment(cupId, ""), "It has no skeleton to follow");
                Assert.False(preview.AttachGarment(cupId, "Nowhere"));

                // Beside the character it stays where it is, whatever the body does.
                Assert.True(preview.AttachGarment(cupId, Garment.Beside));
                yield return Frames();
                Assert.False(Worn("Cup").Moved, "The numbers meant something else before");
                Assert.AreSame(Rig().transform, Seen("Glass").Single().parent.parent);
                Assert.Greater(Mathf.Abs(At("Glass").x - Rig().transform.position.x), .2f);
                var still = At("Glass");
                Bone(HumanBodyBones.Hips).localRotation *= Quaternion.Euler(0, 50, 0);
                Near(still, At("Glass"), "Stays");
                yield return Frames();

                // In the hand, up is where the thumb points.
                Assert.True(preview.AttachGarment(cupId, "RightHand"));
                yield return Frames();
                var hand = Bone(HumanBodyBones.RightHand);
                Assert.True(Seen("Glass").Single().IsChildOf(hand));
                Assert.Less(Vector3.Distance(hand.position, At("Glass")), .2f);

                // A second one of the same file is moved, hidden and removed by itself.
                Assert.True(preview.CopyGarment(cupId));
                yield return Frames();
                var both = preview.WornOutfit.garments.ToArray();
                Assert.AreEqual(2, both.Length);
                Assert.AreEqual((cupId, cupId, "RightHand"), (both[0].Key, both[1].guid, both[1].at));
                Assert.AreNotEqual(cupId, both[1].Key);
                Assert.AreEqual(2, Seen("Glass").Length);
                Assert.True(preview.PlaceGarment(both[1].Key, Vector3.up * .3f, Vector3.zero, 1));
                Assert.False(Worn("Cup").Moved);
                preview.ShowGarment(both[1].Key, false);
                Assert.AreEqual(1, Seen("Glass").Count(t => t.GetComponent<Renderer>().enabled));
                preview.Undress(both[1].Key);
                yield return Frames();
                Assert.AreEqual(1, Seen("Glass").Length);
                Assert.True(Seen("Glass").Single().GetComponent<Renderer>().enabled);

                // Hair of another head is refused as clothes and can be put on the head. Aligning only fills in the numbers.
                Assert.True(Put("Wig", wigId, ""));
                yield return Frames();
                Assert.AreEqual("No matching bones", preview.FailedReason);
                Assert.True(Put("Wig", wigId, "Head"));
                yield return Frames();
                Assert.IsNull(preview.FailedReason);
                Assert.True(preview.CanAlign(wigId));
                Assert.False(preview.CanAlign(cupId), "Not on the head");
                Assert.False(Worn("Wig").Moved, "Nothing moves by itself");
                Assert.True(preview.AlignGarment(wigId));
                var hair = Rig().GetComponentsInChildren<Renderer>(true).Single(r => r.name == "Hair");
                var strands = Seen("Strands").Single().GetComponent<Renderer>();
                Assert.Less(Vector3.Distance(hair.bounds.center, strands.bounds.center), .01f);
                Assert.AreEqual(hair.bounds.size.x, strands.bounds.size.x, .01f);
                Assert.AreEqual(.2f / .45f, Worn("Wig").Size, .02f);
                var aligned = Worn("Wig").position;
                Assert.True(preview.PlaceGarment(wigId, aligned + Vector3.up * .05f, Vector3.zero, Worn("Wig").Size));
                Assert.Less(Vector3.Distance(hair.bounds.center + Vector3.up * .05f, strands.bounds.center), .012f);
                Assert.True(preview.AlignGarment(wigId));
                Near(aligned, Worn("Wig").position, "The same from anywhere");

                // Clothes share the bones of the body until someone moves them. Then all of their own bones come along.
                Assert.True(Put("Shirt", shirtId, ""));
                yield return Frames();
                Assert.IsNull(preview.FailedReason);
                Assert.False(preview.CanAlign(shirtId) || preview.HeadOnly(shirtId), "Clothes are no hair");
                var skin = Seen("Cloth").Single().GetComponent<SkinnedMeshRenderer>();
                Assert.AreSame(Bone(HumanBodyBones.Chest), skin.bones[0]);
                Vector3[] Shape()
                {
                    var baked = new Mesh();
                    skin.BakeMesh(baked, true);
                    var points = baked.vertices.Select(v => Rig().transform.InverseTransformPoint(skin.transform.TransformPoint(v))).ToArray();
                    UnityEngine.Object.DestroyImmediate(baked);
                    return points;
                }
                var first = Shape();
                Assert.True(preview.PlaceGarment(shirtId, new Vector3(.1f, 0, 0), Vector3.zero, 1));
                Assert.AreNotSame(Bone(HumanBodyBones.Chest), skin.bones[0]);
                var second = Shape();
                for (int i = 0; i < 3; i++) Near(first[i] + Vector3.right * .1f, second[i], "Point " + i);
                Assert.True(preview.PlaceGarment(shirtId, Vector3.zero, Vector3.zero, 2));
                second = Shape();
                Assert.AreEqual(2 * Vector3.Distance(first[0], first[2]), Vector3.Distance(second[0], second[2]), .002f);
                Assert.True(preview.PlaceGarment(shirtId, Vector3.zero, Vector3.zero, 1));
                second = Shape();
                for (int i = 0; i < 3; i++) Near(first[i], second[i], "Back " + i);
                Assert.True(preview.PlaceGarment(shirtId, Vector3.up * .1f, Vector3.zero, 1));

                // Another outfit of the same model has its own places. Shared things are the same everywhere.
                var one = preview.WornOutfit;
                var two = preview.CopyOutfit(character, one);
                Assert.True(preview.PlaceGarment(shirtId, Vector3.up * .2f, Vector3.zero, 1));
                Assert.AreEqual(.1f, two.garments.Single(g => g.guid == shirtId).position.y, .0001f);
                var before = Shape();
                preview.Wear(character, two);
                Assert.AreSame(two, preview.WornOutfit, "Without loading");
                Near(before[0] - Vector3.up * .1f, Shape()[0], "Its own place");
                preview.Undress(cupId);
                yield return Frames();
                two = preview.WornOutfit;
                Assert.AreEqual(2, two.garments.Count);
                preview.Wear(character, one);
                yield return Frames();
                Assert.True(preview.CanShare(cupId));
                Assert.True(preview.ShareGarment(cupId, true));
                Assert.AreEqual(3, two.garments.Count);
                Assert.True(preview.PlaceGarment(cupId, Vector3.forward * .2f, Vector3.zero, 1.5f));
                Garment Other() => two.garments.Single(g => g.Key == cupId);
                Assert.AreEqual((Vector3.forward * .2f, 1.5f, "RightHand"), (Other().position, Other().Size, Other().at));
                Assert.True(preview.ShareGarment(cupId, false));
                Assert.True(preview.PlaceGarment(cupId, Vector3.zero, Vector3.zero, 1));
                Assert.AreEqual(1.5f, Other().Size);

                // Back on the skeleton it is no longer shared, and each outfit keeps its own from then on.
                Garment Shirt(string id) => character.outfits.Single(o => o.id == id).garments.Single(g => g.Key == shirtId);
                Assert.True(preview.AttachGarment(shirtId, "Chest"));
                yield return Frames();
                Assert.True(preview.ShareGarment(shirtId, true));
                Assert.AreEqual(("Chest", true), (Shirt(two.id).at, Shirt(two.id).shared));
                Assert.True(preview.AttachGarment(shirtId, ""));
                yield return Frames();
                Assert.AreEqual(("Chest", false), (Shirt(two.id).at, Shirt(two.id).shared));
                preview.Wear(character, character.outfits.Single(o => o.id == two.id));
                yield return Frames();
                Assert.True(preview.PlaceGarment(shirtId, Vector3.up * .1f, Vector3.zero, 1));
                Assert.AreEqual(("", false, Vector3.zero), (Shirt(one.id).at, Shirt(one.id).shared, Shirt(one.id).position));
                Assert.True(preview.AttachGarment(shirtId, ""));
                yield return Frames();
                preview.Wear(character, character.outfits.Single(o => o.id == one.id));
                yield return Frames();
                Assert.True(preview.PlaceGarment(shirtId, Vector3.up * .2f, Vector3.zero, 1));

                // An export has what is on the body in the same places, and nothing beside it.
                Assert.True(preview.AttachGarment(cupId, Garment.Beside));
                yield return Frames();
                var copy = UnityEngine.Object.Instantiate(source);
                made.Add(copy);
                var filled = new List<string>();
                preview.DressCopy(copy.transform, (asset, nodes) =>
                {
                    filled.Add(asset.name);
                    foreach (var pair in nodes)
                    {
                        if (pair.Key.TryGetComponent(out MeshFilter filter))
                        {
                            pair.Value.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                            pair.Value.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
                        }
                        if (!pair.Key.TryGetComponent(out SkinnedMeshRenderer from)) continue;
                        var to = pair.Value.gameObject.AddComponent<SkinnedMeshRenderer>();
                        (to.sharedMesh, to.sharedMaterial, to.bones) = (from.sharedMesh, material, from.bones.Select(b => nodes[b]).ToArray());
                    }
                }, (id, m) => m);
                CollectionAssert.AreEquivalent(new[] { "Wig", "Shirt" }, filled);
                Transform Copied(string name) => copy.GetComponentsInChildren<Transform>(true).Single(t => t.name.EndsWith(name));
                Vector3 FromHead(Transform t, Transform h) => h.InverseTransformPoint(t.position);
                Near(FromHead(Seen("Strands").Single(), Bone(HumanBodyBones.Head)), FromHead(Copied("_Strands"), Find(copy.transform, "Head")), "Exported hair");
                var sewn = Copied("_Cloth").GetComponent<SkinnedMeshRenderer>();
                Near(Bone(HumanBodyBones.Chest).InverseTransformPoint(Seen("Cloth").Single().GetComponent<SkinnedMeshRenderer>().bones[1].position),
                    Find(copy.transform, "Chest").InverseTransformPoint(sewn.bones[1].position), "Exported clothes");

                // The panel shows the same numbers. A new accessory needs a place before it can be added.
                var type = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
                window = (EditorWindow)ScriptableObject.CreateInstance(type);
                window.Show();
                yield return Panel();
                var root = window.rootVisualElement;
                bool Offered(string id) => root.Q(id).style.display.value != DisplayStyle.None;
                void Press(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.True(button != null && button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                Press("tab-4");
                bool Open(string key) => root.Q("accessory-" + key).style.display.value != DisplayStyle.None;
                Assert.False(Open(wigId) || Open(shirtId));
                // The whole line folds, but not beside its buttons.
                yield return Panel();
                var line = root.Q<Foldout>("garment-" + wigId);
                line.GetFirstAncestorOfType<ScrollView>().ScrollTo(line);
                yield return Panel();
                // From the middle of the gear. What was pressed before may have moved it.
                IEnumerator Tap(float right, string id = "garment-adjust-")
                {
                    var at = root.Q(id + wigId).worldBound.center + Vector2.right * right;
                    foreach (var type in new[] { EventType.MouseDown, EventType.MouseUp })
                        window.SendEvent(new Event { type = type, mousePosition = at, button = 0, clickCount = 1 });
                    yield return Panel();
                }
                Assert.True(line.value);
                yield return Tap(-50);
                Assert.False(line.value, "The empty middle folds");
                yield return Tap(-50);
                Assert.True(line.value);
                yield return Tap(-14);
                yield return Tap(14);
                Assert.True(line.value && !Open(wigId), "A near miss does nothing");
                yield return Tap(0);
                Assert.True(line.value, "The gear does not fold");
                Assert.True(Open(wigId), "The gear opens");
                Assert.Less(root.Q("accessory-" + wigId).worldBound.yMin - root.Q("garment-worn-" + wigId).worldBound.yMax, 20, "Right below the name");
                var gear = root.Q("garment-adjust-" + wigId);
                Assert.Greater(gear.resolvedStyle.backgroundColor.b, .6f, "Lit below the pointer as well");
                Assert.AreNotSame(gear, root.focusController.focusedElement, "Nothing stays lit after a click");
                yield return Tap(0, "garment-worn-");
                Assert.True(line.value && Worn("Wig").off, "The tick only hides");
                yield return Tap(0, "garment-worn-");
                Assert.False(Worn("Wig").off);
                Press("garment-adjust-" + wigId);
                Assert.False(Open(wigId));
                Press("garment-adjust-" + shirtId);
                Press("garment-adjust-" + wigId);
                Assert.True(Open(wigId) && !Open(shirtId), "One at a time");
                yield return Panel();
                Slider Number(string id) => root.Q<Slider>("accessory-" + id + "-" + wigId);
                // No name is cut off, in any language and in the narrowest window. The hand has names of its own.
                void Fits(Label name, string chinese, float room, Language language) => Assert.LessOrEqual(name.MeasureTextSize(chinese == "拇指" || chinese == "食指" || chinese == "其他三指" ?
                        Words.In(language, "{0}（%）").Replace("{0}", Words.In(language, chinese)) : Words.In(language, chinese), 0,
                    VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x, room, language + " " + chinese);
                var sample = Number("move-y").labelElement;
                Assert.AreEqual(96, sample.resolvedStyle.width, 1);
                foreach (Language language in Enum.GetValues(typeof(Language)))
                    foreach (var name in new[] { "左右", "上下", "前後", "前後傾", "左右轉", "側傾", "手指方向", "手背方向", "拇指方向", "繞手指", "繞手背", "繞拇指", "大小（%）", "握法", "鬆緊（%）", "拇指", "食指", "其他三指" })
                        Fits(sample, name, (language == Language.Chinese ? 96 : 114) - 4, language);
                Assert.AreEqual(Worn("Wig").position.y * 100, Number("move-y").value, .06f);
                Assert.AreEqual(Worn("Wig").Size * 100, Number("size").value, .1f);
                Number("move-y").value = 4;
                Assert.AreEqual(.04f, Worn("Wig").position.y, .0001f);
                Press("accessory-align-" + wigId);
                yield return Panel();
                Near(aligned, Worn("Wig").position, "Aligned by the button");
                Assert.AreEqual(aligned.y * 100, Number("move-y").value, .1f);
                Assert.True(Offered("accessory-reset-" + wigId));
                Press("accessory-reset-" + wigId);
                Assert.False(Worn("Wig").Moved);
                yield return Panel();
                Assert.False(Offered("accessory-reset-" + wigId), "Nothing to restore");
                // Three sliders, three more, and one.
                foreach (var (tab, id) in new[] { (1, "turn-x"), (2, "size"), (0, "move-x") })
                {
                    Press("accessory-tab-" + tab + "-" + wigId);
                    yield return Panel();
                    foreach (var name in new[] { "turn-x", "size", "move-x" })
                        Assert.AreEqual(name == id, Number(name).worldBound.height > 0 && Number(name).parent.resolvedStyle.display != DisplayStyle.None, name);
                }

                // What is in a hand can be held. The fingers close, and open again once it is taken off.
                Assert.IsNull(root.Q("accessory-tab-3-" + wigId), "Only in a hand");
                Assert.False(preview.GripGarment(wigId, GripKind.Hold, .5f, 0, 0, 0));
                Assert.True(preview.AttachGarment(cupId, "RightHand"));
                yield return Panel();
                Press("garment-adjust-" + cupId);
                StringAssert.Contains("握法", root.Q("accessory-place-" + cupId).tooltip);
                StringAssert.DoesNotContain("握法", root.Q("accessory-place-" + wigId).tooltip, "Only in a hand");
                Press("accessory-tab-3-" + cupId);
                yield return Panel();
                // All four tabs can be read in the narrowest window.
                var area = window.position;
                var use = Type.GetType("Studio.Validation.PanelLanguage, Studio.Editor", true).GetMethod("Use");
                foreach (var language in new[] { Language.English, Language.Japanese, Language.Chinese })
                {
                    use.Invoke(null, new object[] { language });
                    window.position = new Rect(area.position, new Vector2(window.minSize.x, area.height));
                    yield return Panel();
                    yield return Panel();
                    for (int i = 0; i < 4; i++)
                    {
                        var tab = root.Q<Button>("accessory-tab-" + i + "-" + cupId);
                        float needed = tab.MeasureTextSize(tab.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                        Assert.GreaterOrEqual(tab.contentRect.width, needed - 1.5f, tab.text);
                    }
                }
                window.position = area;
                yield return Panel();
                Quaternion Finger() => preview.Hands.Right.Hand.GetComponentsInChildren<Transform>().First(t => t.name.Contains("Index") && t.childCount > 0).localRotation;
                var free = Finger();
                Slider Grip(string id) => root.Q<Slider>("grip-" + id + "-" + cupId);
                Assert.AreEqual(DisplayStyle.None, Grip("tight").parent.resolvedStyle.display);
                var kind = root.Q<DropdownField>("grip-kind-" + cupId);
                kind.value = kind.choices[1];
                Grip("tight").value = 80;
                Grip("thumb").value = -20;
                yield return Panel();
                Garment held = preview.WornOutfit.garments.Single(g => g.Key == cupId);
                Assert.AreEqual((GripKind.Hold, .8f, -.2f), (held.grip, held.tight, held.thumb));
                Assert.AreEqual(DisplayStyle.Flex, Grip("tight").parent.resolvedStyle.display);
                for (double end = Time.realtimeSinceStartupAsDouble + .8; Time.realtimeSinceStartupAsDouble < end;) yield return null;
                Assert.Greater(Quaternion.Angle(free, Finger()), 30);
                Assert.True(preview.AttachGarment(cupId, "LeftHand"));
                yield return Panel();
                held = preview.WornOutfit.garments.Single(g => g.Key == cupId);
                Assert.AreEqual((GripKind.Hold, .8f), (held.grip, held.tight), "The other hand holds it the same way");
                for (double end = Time.realtimeSinceStartupAsDouble + .8; Time.realtimeSinceStartupAsDouble < end;) yield return null;
                Assert.Less(Quaternion.Angle(free, Finger()), 1);
                Assert.True(preview.AttachGarment(cupId, Garment.Beside));
                yield return Panel();
                Assert.AreEqual(GripKind.None, preview.WornOutfit.garments.Single(g => g.Key == cupId).grip);

                type.GetMethod("Dress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(window, new object[] { character, "Cup", cupId, GarmentKind.Unset });
                yield return Panel();
                Assert.False(root.Q<Button>("dress-add").enabledSelf, "No place yet");
                var place = root.Q<DropdownField>("dressing-place");
                Assert.True(string.IsNullOrEmpty(place.value), "Nothing is guessed");
                // In sight wherever the page was scrolled to, and nothing behind it can be pressed.
                var box = root.Q("question").Q(className: "question-box").worldBound;
                Assert.True(root.worldBound.Contains(box.min) && root.worldBound.Contains(box.max - Vector2.one));
                Assert.False(root.Q<Button>("tab-0").enabledInHierarchy);
                Assert.AreEqual(60, place.labelElement.resolvedStyle.width, 1);
                foreach (Language language in Enum.GetValues(typeof(Language)))
                    foreach (var name in new[] { "放置部位", "加入至" }) Fits(place.labelElement, name, language == Language.Chinese ? 58 : 76, language);
                Assert.False(root.Q<Toggle>("dressing-new").value, "A single thing joins the outfit");
                place.value = place.choices[0];
                yield return Panel();
                bool Asked(string id) => root.Q<Toggle>(id).style.display.value != DisplayStyle.None;
                Assert.True(Asked("dressing-align") && Asked("dressing-hide"));
                Assert.False(root.Q<Toggle>("dressing-align").value || root.Q<Toggle>("dressing-hide").value, "A cup is no hair");
                place.value = place.choices[1];
                yield return Panel();
                Assert.False(Asked("dressing-align") || Asked("dressing-hide"), "Only on the head");
                place.value = place.choices[0];
                yield return Panel();
                Press("dress-add");
                yield return Panel();
                Assert.AreEqual(2, preview.WornOutfit.garments.Count(g => g.guid == cupId));
                Assert.AreEqual("Head", preview.WornOutfit.garments.Last().at);
                Assert.False(preview.WornOutfit.garments.Last().Moved, "Not asked for");
                ModelPart Own() => preview.Parts.Items.Single(p => p.Name == "Hair" && p.Garment == null);
                Assert.True(Own().Shown);

                // With both answers, it fits at once, the old hair is gone, and the panel says where to go on.
                type.GetMethod("Dress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(window, new object[] { character, "Second", wigId, GarmentKind.Unset });
                place = root.Q<DropdownField>("dressing-place");
                place.value = place.choices[0];
                root.Q<Toggle>("dressing-align").value = root.Q<Toggle>("dressing-hide").value = true;
                yield return Panel();
                Press("dress-add");
                yield return Panel();
                var newest = preview.WornOutfit.garments.Last();
                Assert.AreEqual(.2f / .45f, newest.Size, .02f);
                Near(aligned, newest.position, "Aligned when it was added");
                Assert.False(Own().Shown);
                StringAssert.Contains("Second", root.Q<Label>("wardrobe-hint").text);
                Assert.True(Open(newest.Key), "Ready to be adjusted");
                var panel = root.Q("accessory-" + newest.Key);
                Assert.True(panel.GetFirstAncestorOfType<ScrollView>().contentViewport.worldBound.Overlaps(panel.worldBound), "In sight");
                Press("garment-adjust-" + newest.Key);
                Assert.False(Open(newest.Key));
                yield return Panel();
                StringAssert.DoesNotContain("Second", root.Q<Label>("wardrobe-hint").text);
                Assert.False(preview.WornOutfit.garments.Find(g => g.Key == wigId).Moved, "The others stay");

                // An outfit on another model is asked about that model: other bones, and no hair to hide.
                var other = UnityEngine.Object.Instantiate(source);
                made.Add(other);
                foreach (var drawn in other.GetComponentsInChildren<Renderer>(true)) UnityEngine.Object.DestroyImmediate(drawn.gameObject);
                foreach (var t in other.GetComponentsInChildren<Transform>(true)) t.name = "Other" + t.name;
                var about = avatar.humanDescription;
                about.human = about.human.Select(b => { b.boneName = "Other" + b.boneName; return b; }).ToArray();
                about.skeleton = other.GetComponentsInChildren<Transform>(true).Select(t => new SkeletonBone
                    { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
                var otherAvatar = AvatarBuilder.BuildHumanAvatar(other, about);
                made.Add(otherAvatar);
                Assert.True(otherAvatar.isValid && otherAvatar.isHuman);
                other.GetComponent<Animator>().avatar = otherAvatar;
                var elsewhere = new Outfit { id = Id(), name = "Elsewhere", guid = Id() };
                closet[elsewhere.guid] = other;
                character.outfits.Add(elsewhere);
                type.GetMethod("Dress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(window, new object[] { character, "Coat", shirtId, GarmentKind.Unset });
                yield return Panel();
                place = root.Q<DropdownField>("dressing-place");
                var bases = root.Q<DropdownField>("dressing-base");
                var wornName = bases.value;
                int places = place.choices.Count;
                Assert.AreEqual(place.choices[0], place.value, "Follows the skeleton");
                bases.value = elsewhere.name;
                yield return Panel();
                Assert.AreEqual(places - 1, place.choices.Count, "No matching bones there");
                Assert.True(string.IsNullOrEmpty(place.value));
                Assert.False(root.Q<Button>("dress-add").enabledSelf);
                bases.value = wornName;
                yield return Panel();
                Assert.AreEqual((places, place.choices[0]), (place.choices.Count, place.value));
                bases.value = elsewhere.name;
                place.value = place.choices[0];
                yield return Panel();
                Assert.True(Asked("dressing-align"));
                Assert.False(Asked("dressing-hide"), "No hair there");
                var byHand = place.value;
                bases.value = wornName;
                yield return Panel();
                Assert.AreEqual(byHand, place.value, "Chosen by hand");
                Assert.True(Asked("dressing-hide"));
                Press("dress-cancel");
                character.outfits.Remove(elsewhere);
                yield return Panel();

                // Everything returns after a restart.
                yield return new WaitForSecondsRealtime(.6f);
                yield return null;
                var stored = new FaceStore(dir).LoadWardrobe(out bool writable).characters.Single(c => c.id == character.id).Current;
                Assert.True(writable);
                CollectionAssert.AreEqual(preview.WornOutfit.garments.Select(g => (g.Key, g.at, g.position, g.Size)),
                    stored.garments.Select(g => (g.Key, g.at, g.position, g.Size)));

                // Taken off and put on again, it starts anew.
                Press("garment-remove-" + wigId);
                Press("question-yes");
                yield return Panel();
                Assert.True(Put("Wig", wigId, "Head"));
                yield return Panel();
                Assert.False(Offered("accessory-reset-" + wigId));

                // The angle is no part of an alignment.
                var tilt = Vector3.forward * 30;
                Assert.True(preview.PlaceGarment(wigId, Vector3.up * .07f, tilt, 1.1f));
                Press("accessory-align-" + wigId);
                yield return Panel();
                Assert.AreNotEqual(1.1f, Worn("Wig").Size);
                Assert.AreEqual(tilt, Worn("Wig").angles);

                // An outfit that did not have it yet gets it as it looks here. Afterwards each keeps its own look.
                var plain = preview.CopyOutfit(character, preview.WornOutfit);
                plain.garments.RemoveAll(g => g.Key == wigId);
                var paint = new Material(material) { name = "Paint" };
                made.Add(paint);
                AvatarPreview.OpenMaterial = key => key == "paint" ? paint : null;
                var hairpiece = preview.Parts.Items.Single(p => p.Garment?.Key == wigId);
                var wigSlot = preview.Materials.Items.Single(s => s.Parts.Contains(hairpiece));
                Assert.AreEqual(2, wigSlot.Parts.Count, "The second wig has the same material");
                Assert.True(preview.SetMaterial(wigSlot, null, "paint"));
                // This one alone has another picture on that material.
                var pattern = new Texture2D(2, 2) { name = "Pattern" };
                made.Add(pattern);
                string patternId = Id();
                AvatarPreview.OpenImage = id => id == patternId ? pattern : null;
                Assert.True(preview.SetImage(wigSlot, hairpiece, patternId));
                Assert.AreEqual("Paint Pattern", preview.Materials.Shown(wigSlot, hairpiece).name);
                Assert.True(preview.ShowPart(hairpiece, false));
                // What the open panel goes back to is from before the others had it. They keep what they got.
                var opened = preview.Remember(wigSlot);
                Assert.True(preview.ShareGarment(wigId, true));
                Assert.True(preview.SetMaterial(wigSlot, hairpiece, wigSlot.Source));
                Assert.True(preview.Recall(opened));
                Assert.AreEqual("Paint Pattern", preview.Materials.Shown(wigSlot, hairpiece).name);
                Assert.True(preview.ShareGarment(wigId, false));
                Assert.True(preview.ShowPart(hairpiece, true));
                Assert.True(preview.ResetMaterial(wigSlot, null, MaterialAspect.Material));
                Assert.True(preview.ResetMaterial(wigSlot, null, MaterialAspect.Image));
                Assert.True(preview.ShareGarment(wigId, true));
                var usual = preview.WornOutfit.id;
                Assert.AreSame(strandsLook, preview.Materials.Shown(wigSlot, hairpiece));
                preview.Wear(character, plain);
                yield return Frames();
                Assert.AreEqual(plain.id, preview.WornOutfit.id);
                hairpiece = preview.Parts.Items.Single(p => p.Garment?.Key == wigId);
                wigSlot = preview.Materials.Items.Single(s => s.Parts.Contains(hairpiece));
                Assert.False(hairpiece.Shown);
                Assert.AreEqual("Paint Pattern", preview.Materials.Shown(wigSlot, hairpiece).name);
                Assert.AreSame(pattern, preview.Materials.Shown(wigSlot, hairpiece).mainTexture);
                Assert.AreSame(strandsLook, preview.Materials.Shown(wigSlot, wigSlot.Parts.Single(p => p != hairpiece)), "What was there already stays");
                Assert.True(new FaceStore(dir).LoadWardrobe(out _).characters.Exists(c => c.id == character.id), "Still a valid file");
                preview.Wear(character, character.outfits.Find(o => o.id == usual));
                yield return Frames();
                yield return Panel();

                // With the material of the model, its look can count in all outfits. That is forgotten with the last of them.
                ModelPart Of(string key) => preview.Parts.Items.Single(p => p.Garment?.Key == key);
                MaterialSlot Look(string key) => preview.Materials.Items.Single(s => s.Parts.Contains(Of(key)));
                int Kept() => character.materials.Count(m => m.part != "");
                var cupKey = preview.WornOutfit.garments.First(g => g.guid == cupId).Key;
                Assert.True(Look(cupKey).Personal);
                Assert.True(preview.SetMaterial(Look(cupKey), Of(cupKey), "paint"));
                preview.ShareMaterial(Look(cupKey));
                Assert.AreEqual(1, Kept());
                var keys = preview.WornOutfit.garments.Select(g => g.Key).ToArray();
                Assert.True(preview.CopyGarment(cupKey));
                yield return Frames();
                Assert.AreEqual(2, Kept());
                preview.Undress(preview.WornOutfit.garments.Select(g => g.Key).Except(keys).Single());
                yield return Frames();
                Assert.AreEqual(1, Kept(), "Gone with the copy");
                foreach (var outfit in character.outfits.Where(o => o != preview.WornOutfit)) outfit.garments.RemoveAll(g => g.Key == cupKey);
                var spare = preview.CopyOutfit(character, preview.WornOutfit);
                preview.Undress(cupKey);
                yield return Frames();
                Assert.AreEqual(1, Kept(), "One outfit still has it");
                Assert.True(preview.Remove(character, spare));
                Assert.Zero(Kept());
                Assert.Zero(new FaceStore(dir).LoadWardrobe(out _).characters.Single(c => c.id == character.id).materials.Count(m => m.part != ""));
                Assert.True(Put("Cup", cupId, "Head"));
                yield return Frames();
                Assert.AreSame(material, preview.Materials.Shown(Look(cupId), Of(cupId)), "As it was made");

                // What outfits share goes to another place in all of them.
                var home = preview.WornOutfit.id;
                var twin = preview.CopyOutfit(character, preview.WornOutfit).id;
                Assert.True(preview.ShareGarment(wigId, true));
                IEnumerator Change(string id)
                {
                    preview.Wear(character, character.outfits.Find(o => o.id == id));
                    yield return Frames();
                    yield return Panel();
                    Assert.AreEqual(id, preview.WornOutfit.id);
                }
                yield return Change(twin);
                Assert.True(preview.AttachGarment(wigId, "Chest"));
                yield return Frames();
                yield return Change(home);
                Assert.AreEqual("Chest", Worn("Wig").at);

                // Shared with several outfits, another place counts everywhere, but only once it has loaded.
                preview.AttachGarment(cupId, "Chest");
                yield return Frames();
                preview.CopyOutfit(character, preview.WornOutfit);
                Assert.True(preview.ShareGarment(cupId, true));
                Garment[] Rest() => character.outfits.Where(o => o != preview.WornOutfit).Select(o => o.garments.Single(g => g.Key == cupId)).ToArray();
                Assert.Greater(Rest().Length, 1);
                closet.Remove(cupId);
                Assert.True(preview.AttachGarment(cupId, "LeftHand"));
                yield return Frames();
                Assert.NotNull(preview.FailedReason);
                Assert.True(Rest().All(g => g.shared && g.at == "Chest"));
                closet[cupId] = cup;
                Assert.True(preview.AttachGarment(cupId, "LeftHand"));
                yield return Frames();
                Assert.True(Rest().All(g => g.shared && g.at == "LeftHand"));
                // Put on here again, it says nothing about the others.
                preview.Undress(cupId);
                yield return Frames();
                Assert.True(Put("Cup", cupId, "Head"));
                yield return Frames();
                Assert.False(preview.WornOutfit.garments.Single(g => g.Key == cupId).shared);
                Assert.True(Rest().All(g => g.shared && g.at == "LeftHand"));
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.OpenGarment = originalGarment;
                AvatarPreview.OpenMaterial = originalMaterial;
                AvatarPreview.OpenImage = originalImage;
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
