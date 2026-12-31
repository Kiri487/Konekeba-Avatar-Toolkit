using System;
using System.Collections;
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
        [TestCase("")]
        [TestCase(",\"physics\":{\"parts\":[]}")]
        public void MissingOrDamagedPhysicsDoesNotDiscardTheOutfit(string extension)
        {
            var dir = Path.Combine(Path.GetTempPath(), "PhysicsStore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var id = Guid.NewGuid().ToString("N");
                var character = new Character { name = "Test", id = Guid.NewGuid().ToString("N"), outfit = id };
                character.outfits.Add(new Outfit { id = id, name = "Test", guid = Guid.NewGuid().ToString("N") });
                var wardrobe = new Wardrobe { character = character.id };
                wardrobe.characters.Add(character);
                var json = JsonUtility.ToJson(wardrobe);
                var start = json.IndexOf(",\"physics\":", StringComparison.Ordinal);
                if (start >= 0) json = json.Remove(start, json.IndexOf(",\"ownFace\":", StringComparison.Ordinal) - start);
                json = json.Replace(",\"ownFace\":", extension + ",\"ownFace\":");
                var file = FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes("wardrobe")) + ".json";
                File.WriteAllText(Path.Combine(dir, file), json);
                var store = new FaceStore(dir);
                var loaded = store.LoadWardrobe(out bool writable);
                Assert.True(writable);
                var current = loaded.characters.Single().Current;
                Assert.AreEqual(id, current.id);
                Assert.IsNull(current.physics);
                current.physics = OutfitPhysics.Defaults();
                Assert.True(store.SaveWardrobe(loaded));
                current.physics.parts[0].angle = -1;
                Assert.False(store.SaveWardrobe(loaded));
                Assert.AreEqual(1, store.LoadWardrobe(out _).characters.Single().Current.physics.parts[0].angle);
            }
            finally { Directory.Delete(dir, true); }
        }

        [UnityTest]
        public IEnumerator PartsSwitchWithoutReloadingAndStayWithTheirOutfit()
        {
            var originalModel = AvatarPreview.OpenModel;
            var originalPrefab = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioParts-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic parts");
            var host = new GameObject("Parts");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            UnityEditor.EditorWindow window = null;
            Mesh mesh = null;
            Material bad = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject Cube(string name, Transform parent, bool active = true)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = name;
                    cube.transform.SetParent(parent, false);
                    cube.SetActive(active);
                    return cube;
                }
                Cube("Body", source.transform);
                Cube("Outfit_Vest", source.transform);
                // Both children are hidden by their parent only.
                var closed = new GameObject("Closed");
                closed.transform.SetParent(source.transform, false);
                closed.SetActive(false);
                Cube("Item_Glasses", closed.transform);
                Cube("Item_Bag", closed.transform);
                Cube("Twin", source.transform);
                Cube("Twin", source.transform, false);
                bad = new Material(Shader.Find("Hidden/InternalErrorShader"));
                Cube("Broken", source.transform, false).GetComponent<Renderer>().sharedMaterial = bad;
                // A hidden mask carries the same shape name as the visible face.
                mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
                mesh.AddBlendShapeFrame("jawOpen", 100, new[] { Vector3.up, Vector3.up, Vector3.up }, null, null);
                foreach (var name in new[] { "Face", "Mask" })
                {
                    var obj = new GameObject(name);
                    obj.transform.SetParent(source.transform, false);
                    var skin = obj.AddComponent<SkinnedMeshRenderer>();
                    skin.sharedMesh = mesh;
                    skin.sharedMaterial = source.transform.Find("Body").GetComponent<Renderer>().sharedMaterial;
                    obj.SetActive(name == "Face");
                }
                string guid = Guid.NewGuid().ToString("N");
                int loads = 0;
                IAvatarBinding Open()
                {
                    loads++;
                    return PrefabAdapter.Create(source, guid: guid);
                }
                AvatarPreview.OpenPrefab = Open;
                AvatarPreview.OpenModel = _ => Open();
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                var legacy = preview.Store.LoadDaily();
                legacy.hairOff = legacy.hairHands = true;
                Assert.True(preview.Store.SaveDaily(legacy));
                preview.Wardrobe = true;
                preview.Open = (s, name) =>
                {
                    feed = new Feed();
                    return s.StartInput(() => feed, () => new Engine(), () => new Engine(), () => new Engine(), name);
                };
                host.SetActive(true);
                yield return null;
                yield return null;
                ModelPart Part(string key) => preview.Parts.Items.Single(p => p.Key == key);
                bool[] Seen(string name) => preview.Hands.Left.Hand.root.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r.name == name).Select(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
                var original = source.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject.activeSelf).ToArray();

                Assert.False(preview.WornOutfit.physics.automaticOff);
                Assert.False(preview.HairEnabled);
                Assert.True(preview.HairHands);
                preview.ResetPhysics();
                Assert.True(preview.Store.LoadDaily().hairOff);
                Assert.False(preview.Store.LoadWardrobe(out _).characters.Single().Current.physics.off);
                var invalid = Sway.Default;
                invalid.amount = float.NaN;
                preview.TunePhysics(MotionPart.Hair, invalid);
                Assert.AreEqual(1, preview.WornOutfit.physics.parts[0].amount);

                // The first state follows the model.
                Assert.AreEqual(8, preview.Parts.Items.Count);
                Assert.True(Part("Outfit_Vest").Shown && Part("Twin").Shown);
                Assert.False(Part("Closed/Item_Glasses").Shown || Part("Mask").Shown);
                Assert.AreEqual(2, Part("Twin").Count);
                CollectionAssert.AreEquivalent(new[] { true, false }, Seen("Twin"));

                // Switches act at once, one object at a time, while tracking runs.
                Assert.True(preview.StartTracking("mock", TrackingMode.Face));
                var session = preview.TrackingFace;
                var jaw = session.Rig.Map.Labels[(int)FaceChannel.JawOpen];
                Assert.AreEqual("jawOpen", jaw.Name);
                Assert.True(preview.ShowPart(Part("Closed/Item_Glasses"), true));
                Assert.True(preview.ShowPart(Part("Outfit_Vest"), false));
                Assert.True(preview.ShowPart(Part("Mask"), true));
                Assert.False(preview.ShowPart(Part("Broken"), true), "An unusable shader must not appear");
                Assert.True(Seen("Item_Glasses")[0]);
                Assert.False(Seen("Item_Bag")[0], "Opening the parent must not reveal the rest");
                Assert.False(Seen("Outfit_Vest")[0]);
                session.Rig.Bind(session.Motion.Profile);
                Assert.AreEqual(jaw, session.Rig.Map.Labels[(int)FaceChannel.JawOpen], "Clothes must not change expressions");
                var casual = preview.WornOutfit;
                Assert.AreEqual(3, casual.parts.Count);
                preview.ShowPart(Part("Mask"), false);
                Assert.AreEqual(2, casual.parts.Count, "Only differences are kept");
                preview.ShowPart(Part("Twin"), false);
                CollectionAssert.AreEqual(new[] { false, false }, Seen("Twin"));
                preview.ShowPart(Part("Twin"), true);
                CollectionAssert.AreEquivalent(new[] { true, false }, Seen("Twin"));

                // A copy starts the same and is then independent. The camera stays open throughout.
                WearCopy(preview);
                var other = preview.WornOutfit;
                Assert.AreNotSame(casual, other);
                Assert.AreEqual(casual.name + " 2", other.name);
                Assert.False(Seen("Outfit_Vest")[0]);
                preview.ShowPart(Part("Outfit_Vest"), true);
                preview.ShowPart(Part("Closed/Item_Bag"), true);
                preview.Wear(preview.WornCharacter, casual);
                Assert.False(Seen("Outfit_Vest")[0] || Seen("Item_Bag")[0]);
                preview.Wear(preview.WornCharacter, other);
                Assert.True(Seen("Outfit_Vest")[0] && Seen("Item_Bag")[0]);
                yield return null;
                yield return null;
                Assert.AreEqual(1, loads);
                Assert.AreSame(session, preview.TrackingFace);
                Assert.True(session.Camera.Active);
                Assert.False(feed.Closed);
                session.Reset();

                // The panel shows the same switches.
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(
                    Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                var root = window.rootVisualElement;
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Panel();
                Assert.True(root.Q<Toggle>("part-Outfit_Vest").value);
                Assert.AreEqual("Vest", root.Q<Toggle>("part-Outfit_Vest").text);
                Assert.False(root.Q<Toggle>("part-Broken").enabledSelf);
                Assert.True(root.Q<Foldout>("parts-0").value);
                Assert.False(root.Q<Foldout>("parts-4").value, "The body starts closed");
                root.Q<Toggle>("part-Outfit_Vest").value = false;
                Assert.False(Seen("Outfit_Vest")[0]);
                yield return Panel();
                preview.Marked = Part("Closed/Item_Glasses");
                yield return null;
                yield return null;
                preview.Marked = null;

                // Everything returns after a restart, and the source stays untouched.
                var pending = Sway.Default;
                pending.speed = 1.5f;
                preview.TunePhysics(MotionPart.Hair, pending);
                preview.enabled = false;
                CollectionAssert.AreEqual(original,
                    source.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject.activeSelf));
                preview.enabled = true;
                yield return null;
                yield return null;
                Assert.AreEqual(other.id, preview.WornOutfit.id);
                Assert.AreEqual(1.5f, preview.WornOutfit.physics.parts[(int)MotionPart.Hair].speed);
                Assert.True(Seen("Item_Bag")[0] && Seen("Item_Glasses")[0]);
                Assert.False(Seen("Outfit_Vest")[0]);
                Assert.AreEqual(jaw, preview.TrackingFace.Rig.Map.Labels[(int)FaceChannel.JawOpen]);

                // A renamed object is reported and never matched to something else.
                source.transform.Find("Outfit_Vest").name = "Outfit_Vest2";
                preview.ReloadModel();
                yield return null;
                yield return null;
                CollectionAssert.AreEqual(new[] { "Outfit_Vest" }, preview.Parts.Missing);
                Assert.True(Seen("Outfit_Vest2")[0]);
                yield return Panel();
                StringAssert.Contains("Outfit_Vest", root.Q<Label>("parts-missing").text);
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.OpenPrefab = originalPrefab;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                UnityEngine.Object.Destroy(mesh);
                UnityEngine.Object.Destroy(bad);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
