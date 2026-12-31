using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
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
        public IEnumerator AnFbxIsUsedAsAModelOnceItIsHumanoid()
        {
            var originals = (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenGarment, AvatarPreview.LoadHair);
            var windowType = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
            var export = Type.GetType("Studio.Validation.OutfitExport, Studio.Editor", true);
            var text = (string)Type.GetType("Studio.Validation.Tests.MotionTests, Studio.Editor.Tests", true).GetMethod("FbxModel").Invoke(null, null);
            var dir = Path.Combine(Path.GetTempPath(), "StudioFbxModel-" + Guid.NewGuid().ToString("N"));
            string folder = "Assets/StudioFbxModel-" + Guid.NewGuid().ToString("N"), file = folder + "/Model.fbx", exported = null;
            bool existed = AssetDatabase.IsValidFolder("Assets/Konekeba Outfits");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            var host = new GameObject("Fbx");
            host.SetActive(false);
            EditorWindow window = null;
            try
            {
                File.WriteAllText(file, text);
                AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceUpdate);
                var guid = AssetDatabase.AssetPathToGUID(file);
                bool Is(string question, bool onCharacter) => (bool)windowType.GetMethod(question).Invoke(null, new object[] { guid, onCharacter });
                GameObject Asset(string id) => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(id));

                var load = originals.LoadHair;
                Assert.NotNull(load);
                AvatarPreview.OpenPrefab = () => throw new NoModelException();
                AvatarPreview.OpenModel = id => PrefabAdapter.Create(Asset(id), guid: id, loadHair: (a, nodes, animator) => load(a, nodes, animator));
                AvatarPreview.OpenGarment = Asset;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                yield return null;
                yield return null;
                window = (EditorWindow)ScriptableObject.CreateInstance(windowType);
                window.Show();
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Panel();
                const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
                void Drop() => windowType.GetMethod("AddModel", Hidden).Invoke(window, new object[] { null, file, GarmentKind.Unset });
                string Hint() => ((Label)windowType.GetField("wardrobeHint", Hidden).GetValue(window)).text;

                // As imported by Unity it cannot be tracked. The panel says what to set and leaves the file alone.
                var found = string.Join(", ", Asset(guid).GetComponentsInChildren<Component>(true).Select(c => c.name + ":" + c.GetType().Name));
                Assert.True(Is("NeedsHumanoid", false), found);
                Assert.True(Is("NeedsHumanoid", true), found);
                var meta = File.ReadAllText(file + ".meta");
                Drop();
                yield return Panel();
                Assert.AreEqual(0, preview.Characters.Count);
                StringAssert.Contains("Rig", Hint());
                Assert.AreEqual(meta, File.ReadAllText(file + ".meta"));

                var importer = (ModelImporter)AssetImporter.GetAtPath(file);
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.SaveAndReimport();
                meta = File.ReadAllText(file + ".meta");
                Assert.False(Is("NeedsHumanoid", false) || Is("NeedsHumanoid", true));
                Assert.False(Is("IsGarment", false) || Is("IsGarment", true));
                Drop();
                yield return Panel();
                var limit = Time.realtimeSinceStartupAsDouble + 20;
                while (preview.Loading && Time.realtimeSinceStartupAsDouble < limit) yield return null;
                Assert.False(preview.Loading);
                yield return Panel();
                Assert.IsNull(preview.FailedReason);
                Assert.AreEqual(guid, preview.WornOutfit.guid);
                StringAssert.Contains("Prefab", Hint());
                Assert.NotNull(preview.Hair, "Chains are inferred from the names");
                Assert.True(preview.Hair.HasSource(MotionPart.Hair, true));
                var ui = window.rootVisualElement;
                var automatic = ui.Q<Toggle>("physics-auto");
                Assert.NotNull(automatic);
                Assert.True(automatic.value);
                StringAssert.Contains("自動", ui.Q<Foldout>("physics-Hair").text);
                var first = preview.WornOutfit;
                automatic.value = false;
                Assert.False(preview.Hair.HasActive(MotionPart.Hair));
                Assert.True(preview.Store.LoadWardrobe(out _).characters.Single().Current.physics.automaticOff);
                WearCopy(preview);
                Assert.True(preview.WornOutfit.physics.automaticOff);
                preview.ResetPhysics();
                Assert.True(preview.Hair.HasActive(MotionPart.Hair));
                preview.Wear(preview.WornCharacter, first);
                Assert.False(preview.Hair.HasActive(MotionPart.Hair));
                preview.SetAutomaticPhysics(true);
                Assert.True(preview.Hair.HasActive(MotionPart.Hair));

                exported = (string)export.GetMethod("Build").Invoke(null, new object[] { preview, null });
                var made = AssetDatabase.LoadAssetAtPath<GameObject>(exported);
                Assert.AreEqual(file, AssetDatabase.GetAssetPath(made.GetComponentInChildren<SkinnedMeshRenderer>(true).sharedMesh));
                Assert.True(made.GetComponentInChildren<Animator>(true).avatar.isHuman);
                Assert.AreEqual(text, File.ReadAllText(file));
                Assert.AreEqual(meta, File.ReadAllText(file + ".meta"));
            }
            finally
            {
                (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenGarment, AvatarPreview.LoadHair) = originals;
                if (window) window.Close();
                UnityEngine.Object.Destroy(host);
                if (exported != null) AssetDatabase.DeleteAsset(exported);
                if (!existed) AssetDatabase.DeleteAsset("Assets/Konekeba Outfits");
                AssetDatabase.DeleteAsset(folder);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            yield return null;
        }
#endif
    }
}
