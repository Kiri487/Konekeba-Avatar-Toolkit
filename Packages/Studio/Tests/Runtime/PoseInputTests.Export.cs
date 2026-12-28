using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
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
        public IEnumerator AnOutfitIsExportedWithItsClothesOnAndItsMissingScriptsKept()
        {
            var originals = (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenGarment, AvatarPreview.LoadHair);
            var export = Type.GetType("Studio.Validation.OutfitExport, Studio.Editor", true);
            var windowType = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
            var choose = windowType.GetField("ChooseExport");
            var originalChoice = choose.GetValue(null);
            var dir = Path.Combine(Path.GetTempPath(), "StudioExport-" + Guid.NewGuid().ToString("N"));
            string folder = "Assets/StudioExport-" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            var host = new GameObject("Export");
            host.SetActive(false);
            EditorWindow window = null;
            try
            {
                string script = Guid.NewGuid().ToString("N"), gone = Guid.NewGuid().ToString("N");
                Transform Find(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
                long Number(UnityEngine.Object o)
                {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string _, out long id);
                    return id;
                }
                // Stores a component whose script does not exist, as Unity would.
                void Attach(string file, string on, long id, string fields)
                {
                    var text = File.ReadAllText(file).Replace("\r", "");
                    long target = Number(Find(AssetDatabase.LoadAssetAtPath<GameObject>(file).transform, on).gameObject);
                    int at = text.IndexOf("--- !u!1 &" + target + "\n", StringComparison.Ordinal);
                    at = text.IndexOf("  - component: ", at, StringComparison.Ordinal);
                    text = text.Insert(text.IndexOf('\n', at) + 1, "  - component: {fileID: " + id + "}\n");
                    File.WriteAllText(file, text.TrimEnd('\n') + "\n--- !u!114 &" + id + "\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n" +
                        "  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n" +
                        "  m_GameObject: {fileID: " + target + "}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n" +
                        "  m_Script: {fileID: 11500000, guid: " + script + ", type: 3}\n  m_Name: \n  m_EditorClassIdentifier: \n" + fields);
                    AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceUpdate);
                }

                var body = new GameObject("Body model");
                var avatar = AvatarPreviewTests.Skeleton(body, true);
                AssetDatabase.CreateAsset(avatar, folder + "/Avatar.asset");
                body.AddComponent<Animator>().avatar = avatar;
                var material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, folder + "/Cloth.mat");
                foreach (var name in new[] { "Bag", "Hat" })
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = name;
                    cube.GetComponent<Renderer>().sharedMaterial = material;
                    cube.transform.SetParent(body.transform, false);
                }
                var clothes = new GameObject("Shirt");
                var skeleton = UnityEngine.Object.Instantiate(Find(body.transform, "Hips").gameObject, clothes.transform, false).transform;
                skeleton.name = "Hips";
                var chest = Find(skeleton, "Chest");
                var lace = new GameObject("Lace").transform;
                lace.SetParent(chest, false);
                lace.localPosition = Vector3.right * .1f;
                var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f }, triangles = new[] { 0, 1, 2 } };
                mesh.boneWeights = new[] { 0, 1, 1 }.Select(i => new BoneWeight { boneIndex0 = i, weight0 = 1 }).ToArray();
                mesh.bindposes = new[] { chest, lace }.Select(b => b.worldToLocalMatrix).ToArray();
                AssetDatabase.CreateAsset(mesh, folder + "/Shirt.asset");
                var skin = new GameObject("Front").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(clothes.transform, false);
                skin.sharedMesh = mesh;
                skin.bones = new[] { chest, lace };
                skin.sharedMaterial = material;
#if STUDIO_PARTICLES
                var sparks = new GameObject("Sparks").AddComponent<ParticleSystem>();
                sparks.transform.SetParent(lace, false);
                sparks.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
#endif
                var follow = new GameObject("Follow").AddComponent<UnityEngine.Animations.PositionConstraint>();
                follow.transform.SetParent(clothes.transform, false);
                follow.AddSource(new UnityEngine.Animations.ConstraintSource { sourceTransform = chest, weight = 1 });

                string bodyFile = folder + "/Body.prefab", baseFile = folder + "/Base.prefab", clothesFile = folder + "/Shirt.prefab";
                PrefabUtility.SaveAsPrefabAsset(body, bodyFile);
                PrefabUtility.SaveAsPrefabAsset(clothes, baseFile);
                UnityEngine.Object.Destroy(body);
                UnityEngine.Object.Destroy(clothes);
                // The body refers to one of its bones, and to a file that is not here.
                Attach(bodyFile, "Bag", 111, "  rootTransform: {fileID: " +
                    Number(Find(AssetDatabase.LoadAssetAtPath<GameObject>(bodyFile).transform, "Chest")) + "}\n  menu: {fileID: 11400000, guid: " + gone + ", type: 2}\n  blueprintId: avtr_someone\n");
                var shirt = AssetDatabase.LoadAssetAtPath<GameObject>(baseFile).transform;
                long Bone(string name) => Number(Find(shirt, name));
                Attach(baseFile, "Lace", 222, "  rootTransform: {fileID: " + Bone("Lace") + "}\n  ignoreTransforms:\n  - {fileID: " + Bone("Chest") + "}\n" +
                    "  colliders: []\n  pull: 0.2\n  endpointPosition: {x: 0, y: 0, z: 0}\n  pullCurve:\n    serializedVersion: 2\n    m_Curve:\n" +
                    "    - serializedVersion: 3\n      time: 0\n      value: 1\n    - serializedVersion: 3\n      time: 1\n      value: 1\n  spring: 0.5\n");
                // The clothes that are worn are a variant that changes some of these values.
                string basis = AssetDatabase.AssetPathToGUID(baseFile);
                string Change(string path, string value, string link = "{fileID: 0}") => "    - target: {fileID: 222, guid: " + basis + ", type: 3}\n" +
                    "      propertyPath: " + path + "\n      value: " + value + "\n      objectReference: " + link + "\n";
                File.WriteAllText(clothesFile, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!1001 &4203679329106527332\nPrefabInstance:\n" +
                    "  m_ObjectHideFlags: 0\n  serializedVersion: 2\n  m_Modification:\n    serializedVersion: 3\n    m_TransformParent: {fileID: 0}\n    m_Modifications:\n" +
                    Change("pull", "0.7") + Change("endpointPosition.y", "0.3") + Change("pullCurve.m_Curve.Array.data[1].value", "0.4") +
                    Change("ignoreTransforms.Array.size", "2") + Change("ignoreTransforms.Array.data[1]", "", "{fileID: 0}") + Change("unknown.field", "1") +
                    "    m_RemovedComponents: []\n    m_RemovedGameObjects: []\n    m_AddedGameObjects: []\n    m_AddedComponents: []\n" +
                    "  m_SourcePrefab: {fileID: 100100000, guid: " + basis + ", type: 3}\n");
                AssetDatabase.ImportAsset(clothesFile, ImportAssetOptions.ForceUpdate);
                var before = new[] { bodyFile, baseFile, clothesFile }.Select(File.ReadAllText).ToArray();
                string bodyGuid = AssetDatabase.AssetPathToGUID(bodyFile), clothesGuid = AssetDatabase.AssetPathToGUID(clothesFile);

                GameObject Asset(string guid) => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                AvatarPreview.OpenModel = guid => PrefabAdapter.Create(Asset(guid), guid: guid);
                AvatarPreview.OpenPrefab = () => AvatarPreview.OpenModel(bodyGuid);
                AvatarPreview.OpenGarment = Asset;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Frames()
                {
                    yield return null;
                    yield return null;
                }
                yield return Frames();
                Assert.True(preview.Dress(preview.WornCharacter, preview.WornOutfit, "Dressed", clothesGuid, false));
                yield return Frames();
                Assert.IsNull(preview.FailedReason);
                Assert.True(preview.ShowPart(preview.Parts.Items.First(p => p.Name == "Hat"), false));
                var session = preview.TrackingFace;

                bool existed = AssetDatabase.IsValidFolder("Assets/Konekeba Outfits");
                var arguments = new object[] { preview, null };
                var path = (string)export.GetMethod("Build").Invoke(null, arguments);
                try
                {
                    Assert.AreEqual(preview.WornOutfit.id, AssetDatabase.AssetPathToGUID(path), "A later export updates the same Prefab");
                    var made = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    Assert.AreEqual(PrefabAssetType.Regular, PrefabUtility.GetPrefabAssetType(made));
                    Assert.AreEqual(Path.GetFileNameWithoutExtension(path), made.name);
                    var front = Find(made.transform, "Front").GetComponent<SkinnedMeshRenderer>();
                    var joint = made.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Chest");
                    Assert.AreSame(joint, front.bones[0], "The clothes hang on the body");
                    Assert.AreSame(joint, front.bones[1].parent);
                    Assert.AreSame(joint, made.GetComponentInChildren<UnityEngine.Animations.PositionConstraint>(true).GetSource(0).sourceTransform);
#if STUDIO_PARTICLES
                    Assert.AreEqual(1, made.GetComponentsInChildren<ParticleSystem>(true).Length);
                    Assert.AreEqual(folder + "/Cloth.mat", AssetDatabase.GetAssetPath(made.GetComponentInChildren<ParticleSystemRenderer>(true).sharedMaterial));
#endif
                    Assert.False(Find(made.transform, "Hat").gameObject.activeSelf);
                    Assert.True(Find(made.transform, "Hat").GetComponent<Renderer>().enabled);
                    Assert.True(Find(made.transform, "Bag").gameObject.activeSelf);
                    Assert.AreEqual(2, made.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)));
                    Assert.AreEqual(1, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(front.bones[1].gameObject));

                    var blocks = Regex.Matches(File.ReadAllText(path), @"(?ms)^--- !u!114 &\d+\n.*?(?=^--- |\z)").Cast<Match>().Select(m => m.Value).ToArray();
                    var bag = blocks.Single(b => b.Contains("menu:"));
                    StringAssert.Contains("rootTransform: {fileID: " + Number(joint) + "}", bag);
                    StringAssert.Contains(gone, bag);
                    StringAssert.Contains("  blueprintId: \n", bag, "The uploaded avatar stays with its owner");
                    var chain = blocks.Single(b => b.Contains("pull:"));
                    StringAssert.Contains("rootTransform: {fileID: " + Number(front.bones[1]) + "}", chain);
                    StringAssert.Contains("  ignoreTransforms:\n  - {fileID: " + Number(joint) + "}\n  - {fileID: 0}\n  colliders: []\n", chain);
                    StringAssert.Contains("  pull: 0.7\n  endpointPosition: {x: 0, y: 0.3, z: 0}\n", chain);
                    StringAssert.Contains("      time: 0\n      value: 1\n    - serializedVersion: 3\n      time: 1\n      value: 0.4\n  spring: 0.5\n", chain);
                }
                finally
                {
                    AssetDatabase.DeleteAsset(path);
                    if (!existed) AssetDatabase.DeleteAsset("Assets/Konekeba Outfits");
                }

                // The button asks first, writes one file and leaves nothing behind.
                window = (EditorWindow)ScriptableObject.CreateInstance(windowType);
                window.Show();
                IEnumerator Panel()
                {
                    var end = Time.realtimeSinceStartupAsDouble + .5;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                void Click(string id)
                {
                    var button = window.rootVisualElement.Q<Button>(id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                yield return Panel();
                Click("tab-4");
                var file = Path.Combine(dir, "Synthetic.unitypackage");
                choose.SetValue(null, (Func<string, string>)(_ => ""));
                Click("outfit-export");
                string question = string.Join("\n", window.rootVisualElement.Q("question").Query<UnityEngine.UIElements.Label>().ToList().Select(l => l.text));
                Click("question-yes");
                Assert.False(File.Exists(file));
                StringAssert.Contains("1 個檔案不在", question);
                StringAssert.Contains("1 項元件設定", question);
                choose.SetValue(null, (Func<string, string>)(_ => file));
                Click("outfit-export");
                Click("question-yes");
                yield return Panel();
                using (var zip = new System.IO.Compression.GZipStream(File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress))
                using (var all = new MemoryStream())
                {
                    zip.CopyTo(all);
                    Assert.Zero(all.Length % 512);
                    long time = Convert.ToInt64(System.Text.Encoding.ASCII.GetString(all.ToArray(), 136, 11), 8);
                    Assert.Less(Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - time), 60, "A second import would not be noticed");
                    var text = System.Text.Encoding.UTF8.GetString(all.ToArray());
                    foreach (var part in new[] { preview.WornOutfit.id + "/asset.meta", "Assets/Konekeba Outfits/", folder + "/Cloth.mat",
                        folder + "/Shirt.asset", folder + "/Avatar.asset" }) StringAssert.Contains(part, text);
                    StringAssert.DoesNotContain(clothesFile, text, "The clothes are part of the new Prefab");
                }
                StringAssert.Contains("已匯出", window.rootVisualElement.Q<Label>("wardrobe-hint").text);
                Assert.AreEqual(existed, AssetDatabase.IsValidFolder("Assets/Konekeba Outfits"));
                CollectionAssert.AreEqual(before, new[] { bodyFile, baseFile, clothesFile }.Select(File.ReadAllText));
                Assert.AreSame(session, preview.TrackingFace, "The preview keeps running");

                // A file of the user under the same name stays, also when Unity cannot read it.
                Directory.CreateDirectory("Assets/Konekeba Outfits");
                LogAssert.ignoreFailingMessages = true;
                File.WriteAllText(path, "mine");
                var write = export.GetMethod("Write");
                try
                {
                    write.Invoke(null, new object[] { preview, file });
                    Assert.AreEqual("mine", File.ReadAllText(path));
                    CollectionAssert.AreEqual(new[] { path.Replace('\\', '/') }, Directory.GetFiles("Assets/Konekeba Outfits")
                        .Select(f => f.Replace('\\', '/')).Where(f => !f.EndsWith(".meta")), "Nothing else is left");
                }
                finally
                {
                    if (!AssetDatabase.DeleteAsset(path)) File.Delete(path);
                    if (!existed && !AssetDatabase.DeleteAsset("Assets/Konekeba Outfits")) Directory.Delete("Assets/Konekeba Outfits", true);
                    LogAssert.ignoreFailingMessages = false;
                }
                // An export that cannot be finished leaves the last one as it was.
                var last = File.ReadAllBytes(file);
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.Throws<System.Reflection.TargetInvocationException>(() => write.Invoke(null, new object[] { preview, file }));
                CollectionAssert.AreEqual(last, File.ReadAllBytes(file));
                Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"));
                // Nor is a file removed that has the name of the folder.
                if (!existed)
                {
                    File.WriteAllText("Assets/Konekeba Outfits", "mine");
                    AssetDatabase.ImportAsset("Assets/Konekeba Outfits");
                    LogAssert.ignoreFailingMessages = true;
                    try
                    {
                        Assert.Throws<System.Reflection.TargetInvocationException>(() => write.Invoke(null, new object[] { preview, file }));
                        Assert.AreEqual("mine", File.ReadAllText("Assets/Konekeba Outfits"));
                    }
                    finally
                    {
                        AssetDatabase.DeleteAsset("Assets/Konekeba Outfits");
                        LogAssert.ignoreFailingMessages = false;
                    }
                }
            }
            finally
            {
                (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenGarment, AvatarPreview.LoadHair) = originals;
                choose.SetValue(null, originalChoice);
                if (window) window.Close();
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                AssetDatabase.DeleteAsset(folder);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
