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
        public IEnumerator MaterialsAndPicturesChangeTogetherOrOneObjectAtATime()
        {
            var originals = (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenGarment, AvatarPreview.LoadHair);
            var export = Type.GetType("Studio.Validation.OutfitExport, Studio.Editor", true);
            var windowType = Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true);
            var choose = windowType.GetField("ChooseImage");
            var originalChoice = choose.GetValue(null);
            const string images = "Assets/Konekeba Images", outfits = "Assets/Konekeba Outfits";
            bool hadImages = AssetDatabase.IsValidFolder(images), hadOutfits = AssetDatabase.IsValidFolder(outfits);
            var dir = Path.Combine(Path.GetTempPath(), "StudioMaterials-" + Guid.NewGuid().ToString("N"));
            string folder = "Assets/StudioMaterials-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(dir);
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            var host = new GameObject("Materials");
            host.SetActive(false);
            EditorWindow window = null;
            var imported = new List<string>();
            try
            {
                byte[] Png(Color color)
                {
                    var texture = new Texture2D(8, 8);
                    texture.SetPixels(Enumerable.Repeat(color, 64).ToArray());
                    var png = texture.EncodeToPNG();
                    UnityEngine.Object.Destroy(texture);
                    return png;
                }
                Texture2D Picture(string name, Color color)
                {
                    File.WriteAllBytes(folder + "/" + name + ".png", Png(color));
                    AssetDatabase.ImportAsset(folder + "/" + name + ".png");
                    return AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/" + name + ".png");
                }
                Material Stored(string name, Texture2D picture)
                {
                    var material = new Material(Shader.Find("Standard")) { mainTexture = picture };
                    AssetDatabase.CreateAsset(material, folder + "/" + name + ".mat");
                    return material;
                }
                var gray = Picture("Gray", Color.gray);
                var importer = (TextureImporter)AssetImporter.GetAtPath(folder + "/Gray.png");
                importer.maxTextureSize = 512;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
                gray = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/Gray.png");
                var mask = Picture("Mask", Color.white);
                Material hair = Stored("Test_Hair", gray), cloth = Stored("Test_Set", gray), night = Stored("Night_Set", mask);
                cloth.SetTexture("_EmissionMap", gray);
                cloth.SetTexture("_OcclusionMap", mask);
                AssetDatabase.SaveAssetIfDirty(cloth);

                var body = new GameObject("Model");
                var avatar = AvatarPreviewTests.Skeleton(body, true);
                AssetDatabase.CreateAsset(avatar, folder + "/Avatar.asset");
                body.AddComponent<Animator>().avatar = avatar;
                void Cube(string name, params Material[] materials)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = name;
                    cube.GetComponent<Renderer>().sharedMaterials = materials;
                    cube.transform.SetParent(body.transform, false);
                }
                Cube("Hair_Front", hair);
                Cube("Shirt", cloth);
                Cube("Shorts", cloth, hair);
                var file = folder + "/Model.prefab";
                PrefabUtility.SaveAsPrefabAsset(body, file);
                UnityEngine.Object.Destroy(body);
                string guid = AssetDatabase.AssetPathToGUID(file);
                // Unity may have read the files again meanwhile.
                Material Loaded(string name) => AssetDatabase.LoadAssetAtPath<Material>(folder + "/" + name + ".mat");
                (hair, cloth, night) = (Loaded("Test_Hair"), Loaded("Test_Set"), Loaded("Night_Set"));
                mask = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/Mask.png");
                var worn = AssetDatabase.LoadAssetAtPath<GameObject>(file).transform.Find("Shorts").GetComponent<Renderer>().sharedMaterials;
                (cloth, hair) = (worn[0], worn[1]);
                var sources = Directory.GetFiles(folder).Where(f => !f.EndsWith(".asset")).ToDictionary(f => f, File.ReadAllBytes);

                int loads = 0;
                AvatarPreview.OpenModel = g =>
                {
                    loads++;
                    return PrefabAdapter.Create(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)), guid: g);
                };
                AvatarPreview.OpenPrefab = () => AvatarPreview.OpenModel(guid);
                AvatarPreview.OpenGarment = _ => null;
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
                Assert.IsNull(preview.FailedReason);
                MaterialSlot Slot(string name) => preview.Materials.Items.Single(s => s.Name == name);
                ModelPart Part(string name) => preview.Parts.Items.Single(p => p.Name == name);
                Material On(string name, int index = 0) => preview.Hands.Left.Hand.root.GetComponentsInChildren<Renderer>(true)
                    .Single(r => r.name == name).sharedMaterials[index];
                Assert.AreEqual(2, preview.Materials.Items.Count);
                Assert.True(Slot("Test_Hair").Personal);
                Assert.False(Slot("Test_Set").Personal);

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
                    Assert.NotNull(button, id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                void Import(string name, byte[] data, string id)
                {
                    var outside = Path.Combine(dir, name);
                    File.WriteAllBytes(outside, data);
                    choose.SetValue(null, (Func<string>)(() => outside));
                    Click(id);
                    // The original may go once it was imported.
                    File.Delete(outside);
                }
                // Opens a panel, unless it is open, for all objects or one of them.
                void Show(string kind, string key, string part = "")
                {
                    if (!window.rootVisualElement.Q<Button>("material-" + kind + "-" + key).ClassListContains("live")) Click("material-" + kind + "-" + key);
                    if (window.rootVisualElement.Q("material-place-") != null) Click("material-place-" + part);
                }
                void Load(string name, Color color, string key, string part = "")
                {
                    Show("image", key, part);
                    Import(name, Png(color), "image-pick");
                }
                void Restore(string kind, string key, string part = "")
                {
                    Show(kind, key, part);
                    Click("material-restore");
                }
                Toggle Others() => window.rootVisualElement.Q<Toggle>("material-share");
                yield return Panel();
                Click("tab-4");
                var fold = window.rootVisualElement.Q<Foldout>("materials");
                Assert.False(fold.value);
                fold.value = true;
                yield return Panel();
                string set = Slot("Test_Set").Key, hairKey = Slot("Test_Hair").Key;

                // A picture on the whole material reaches every object and every use of the old picture, but no mask.
                Load("Blue.png", Color.blue, set);
                Assert.AreEqual("Blue", On("Shirt").mainTexture.name);
                imported.Add(AssetDatabase.GetAssetPath(On("Shirt").mainTexture));
                StringAssert.StartsWith(images + "/", imported[0]);
                Assert.AreSame(On("Shirt"), On("Shorts"));
                Assert.AreSame(On("Shirt").mainTexture, On("Shirt").GetTexture("_EmissionMap"));
                Assert.AreSame(mask, On("Shirt").GetTexture("_OcclusionMap"));
                Assert.AreSame(hair, On("Shorts", 1));
                var settings = (TextureImporter)AssetImporter.GetAtPath(imported[0]);
                Assert.AreEqual((512, TextureWrapMode.Clamp), (settings.maxTextureSize, settings.wrapMode));

                // One object by itself wins over the rest, until all of them are changed.
                yield return Panel();
                Load("Red.png", Color.red, set, "Shorts");
                imported.Add(AssetDatabase.GetAssetPath(On("Shorts").mainTexture));
                Assert.AreEqual(("Blue", "Red"), (On("Shirt").mainTexture.name, On("Shorts").mainTexture.name));
                Load("Again.png", Color.red, set);
                Assert.AreEqual("Red", On("Shirt").mainTexture.name, "The same picture is not copied twice");
                Assert.IsNull(preview.ChosenMaterial(Slot("Test_Set"), Part("Shorts")), "Nothing of its own is left");
                Load("Blue.png", Color.blue, set, "Shorts");
                Load("Again.png", Color.red, set);
                Assert.AreSame(On("Shirt"), On("Shorts"), "All means all");

                // A material of its own stays below a new picture and new colors, a picture below new colors.
                var turned = new Recolor { on = true, hue = 120 };
                Assert.True(preview.SetMaterial(Slot("Test_Set"), Part("Shorts"), AvatarPreview.MaterialKey(hair)));
                Assert.True(preview.SetColor(Slot("Test_Set"), Part("Shorts"), new Recolor { hue = 60 }));
                Load("Blue.png", Color.blue, set);
                var own = preview.ChosenMaterial(Slot("Test_Set"), Part("Shorts"));
                Assert.AreEqual((AvatarPreview.MaterialKey(hair), "", "Blue"), (own.material, own.color.Id, On("Shorts").mainTexture.name));
                Load("Red.png", Color.red, set, "Shorts");
                Assert.True(preview.SetColor(Slot("Test_Set"), null, turned));
                own = preview.ChosenMaterial(Slot("Test_Set"), Part("Shorts"));
                Assert.AreEqual((AvatarPreview.MaterialKey(hair), AssetDatabase.AssetPathToGUID(imported[1]), turned.Id), (own.material, own.image, own.color.Id));
                Assert.AreEqual(turned.Id, preview.ColorOf(Slot("Test_Set"), null).Id);
                // Back to no colors reaches it too.
                Assert.True(preview.SetColor(Slot("Test_Set"), null, new Recolor()));
                Assert.AreEqual("", preview.ColorOf(Slot("Test_Set"), Part("Shorts")).Id);
                Assert.AreEqual(("Blue", "Red"), (On("Shirt").mainTexture.name, On("Shorts").mainTexture.name));
                // Only colors of its own, while the others have none.
                Assert.True(preview.SetMaterial(Slot("Test_Set"), null, Slot("Test_Set").Source));
                Assert.True(preview.SetColor(Slot("Test_Set"), Part("Shorts"), turned));
                Assert.True(preview.SetColor(Slot("Test_Set"), null, new Recolor()));
                Assert.IsNull(preview.ChosenMaterial(Slot("Test_Set"), Part("Shorts")));

                Assert.True(preview.SetMaterial(Slot("Test_Set"), Part("Shorts"), AvatarPreview.MaterialKey(hair)));
                Assert.True(preview.SetMaterial(Slot("Test_Set"), null, AvatarPreview.MaterialKey(night)));
                Assert.AreSame(night, On("Shirt"));
                Assert.AreSame(night, On("Shorts"));
                Assert.True(preview.SetMaterial(Slot("Test_Set"), Part("Shorts"), AvatarPreview.MaterialKey(hair)));
                Assert.True(preview.SetMaterial(Slot("Test_Set"), null, Slot("Test_Set").Source));
                Assert.AreSame(cloth, On("Shirt"));
                Assert.AreSame(cloth, On("Shorts"), "Also with the original");
                Assert.True(preview.SetMaterial(Slot("Test_Set"), null, AvatarPreview.MaterialKey(night)));
                Show("image", set);
                Import("Broken.png", new byte[] { 1, 2, 3 }, "image-pick");
                Assert.AreSame(night, On("Shirt"));
                Assert.NotNull(window.rootVisualElement.Q<Label>("materials-hint"));

                // The last look is the one from when the panel was opened, the original that of the model.
                Click("material-last");
                Assert.AreSame(cloth, On("Shirt"));
                Assert.AreSame(cloth, On("Shorts"));
                Assert.False(window.rootVisualElement.Q<Button>("material-last").enabledSelf);
                Load("Red.png", Color.red, set, "Shorts");
                Load("Blue.png", Color.blue, set);
                Restore("image", set, "Shorts");
                Assert.AreSame(cloth, On("Shorts"), "One object keeps the original while the others changed");
                Assert.AreEqual("Blue", On("Shirt").mainTexture.name);
                Load("Red.png", Color.red, set, "Shorts");
                Restore("image", set);
                Assert.AreSame(cloth, On("Shirt"));
                Assert.AreSame(cloth, On("Shorts"), "All means all");
                Load("Red.png", Color.red, set, "Shorts");
                Assert.AreSame(cloth, On("Shirt"));

                yield return Panel();

                // Materials of the project can be picked. Names in common come first.
                Show("choose", set);
                yield return Panel();
                Assert.Greater(window.rootVisualElement.Q("material-panel").resolvedStyle.borderLeftWidth, 1, "Set apart from the rows");
                // Resting on one shows it on the model. Nothing is chosen, kept or taken a picture of.
                void Point<T>(VisualElement at) where T : PointerEventBase<T>, new()
                {
                    using var e = PointerEventBase<T>.GetPooled();
                    e.target = at;
                    at.SendEvent(e);
                }
                VisualElement Night() => window.rootVisualElement.Q("material-pick-" + AvatarPreview.MaterialKey(night));
                var shorts = On("Shorts");
                yield return Panel();
                yield return Panel();
                int pictures = preview.PictureVersion;
                Point<PointerOverEvent>(Night().Q<Image>());
                Assert.AreSame(cloth, On("Shirt"), "Not while passing over it");
                yield return Panel();
                Assert.AreSame(night, On("Shirt"));
                Assert.AreSame(night, On("Shorts"), "Also what was changed by itself");
                Assert.AreSame(hair, On("Shorts", 1));
                Assert.IsNull(preview.ChosenMaterial(Slot("Test_Set")));
                Assert.AreSame(cloth, preview.Materials.Shown(Slot("Test_Set")));
                Assert.False(Night().ClassListContains("live"));
                yield return Panel();
                Assert.AreEqual(pictures, preview.PictureVersion);
                Point<PointerLeaveEvent>(window.rootVisualElement.Q("material-list"));
                Assert.AreSame(cloth, On("Shirt"));
                Assert.AreSame(shorts, On("Shorts"));
                Point<PointerOverEvent>(Night());
                Point<PointerLeaveEvent>(window.rootVisualElement.Q("material-list"));
                yield return Panel();
                Assert.AreSame(cloth, On("Shirt"), "Left again before it was shown");
                Click("material-place-Shorts");
                yield return Panel();
                Point<PointerOverEvent>(Night());
                yield return Panel();
                Assert.AreSame(night, On("Shorts"));
                Assert.AreSame(cloth, On("Shirt"), "Only the chosen object");
                Click("material-place-");
                yield return Panel();
                Assert.AreSame(shorts, On("Shorts"), "Closing the list ends it");
                Point<PointerOverEvent>(Night());
                yield return Panel();
                StringAssert.EndsWith("•", window.rootVisualElement.Q<Button>("material-place-Shorts").text);
                Click("material-pick-" + AvatarPreview.MaterialKey(night));
                Assert.AreSame(night, On("Shirt"));
                Assert.AreSame(night, On("Shorts"), "As it was shown");
                StringAssert.DoesNotContain("•", window.rootVisualElement.Q<Button>("material-place-Shorts").text);
                // What was replaced is not lost as long as the panel is open.
                Click("material-last");
                Assert.AreSame(cloth, On("Shirt"));
                Assert.AreEqual("Red", On("Shorts").mainTexture.name);
                yield return Panel();
                yield return Panel();
                Click("material-pick-" + AvatarPreview.MaterialKey(night));
                yield return null;
                Load("Red.png", Color.red, set, "Shorts");

                // Clothes belong to one outfit and never offer the others. Hair starts with all of them.
                Load("Pink.png", Color.magenta, hairKey);
                imported.Add(AssetDatabase.GetAssetPath(On("Hair_Front").mainTexture));
                Assert.IsNull(Others(), "There is only one outfit");
                var character = preview.WornCharacter;
                Assert.AreEqual(1, character.materials.Count);
                var first = preview.WornOutfit;
                WearCopy(preview);
                var second = preview.WornOutfit;
                Assert.AreSame(night, On("Shirt"));
                yield return Panel();
                Assert.IsNull(window.rootVisualElement.Q("material-panel"), "Another outfit has its own look");
                Restore("choose", set);
                Assert.IsNull(Others());
                Restore("image", set);
                Assert.AreSame(cloth, On("Shorts"));
                Assert.AreEqual("Pink", On("Hair_Front").mainTexture.name);
                preview.Wear(character, first);
                Assert.AreSame(night, On("Shirt"));
                Assert.AreEqual(("Red", "Pink"), (On("Shorts").mainTexture.name, On("Shorts", 1).mainTexture.name));
                Assert.AreEqual(1, loads);
                yield return Panel();

                // Without the others, only this outfit changes. They return to what they had.
                Show("image", hairKey);
                Assert.True(Others().value);
                Click("material-restore");
                Assert.AreEqual(0, character.materials.Count);
                Assert.True(preview.SetColor(Slot("Test_Hair"), null, new Recolor { blend = DyeBlend.Screen }));
                Assert.False(preview.WornOutfit.ownMaterials.Contains(hairKey), "Colors that change nothing part no outfit from the others");
                Others().value = false;
                Assert.AreSame(hair, On("Hair_Front"));
                Assert.AreEqual(1, character.materials.Count);
                preview.Wear(character, second);
                Assert.AreEqual("Pink", On("Hair_Front").mainTexture.name);
                WearCopy(preview);
                var third = preview.WornOutfit;
                Assert.AreEqual("Pink", On("Hair_Front").mainTexture.name);
                preview.Wear(character, first);
                Assert.AreSame(hair, On("Hair_Front"), "Its own way, even without a change");
                WearCopy(preview);
                Assert.AreSame(hair, On("Hair_Front"), "A copy keeps the look");
                character.outfits.Remove(preview.WornOutfit);

                // One that already differs is not replaced by accident.
                preview.Wear(character, third);
                yield return Panel();
                Load("Hair_Red.png", Color.red, hairKey);
                Assert.False(Others().value);
                Assert.AreEqual("Red", On("Hair_Front").mainTexture.name);
                Others().value = true;
                Assert.True(character.outfits.All(o => o.ownMaterials.Count == 0));
                Click("material-last");
                Assert.AreEqual("Pink", On("Hair_Front").mainTexture.name);
                Assert.False(Others().value);
                preview.Wear(character, first);
                Assert.AreSame(hair, On("Hair_Front"), "The last look returns in every outfit");
                yield return Panel();
                Load("Hair_Pink.png", Color.magenta, hairKey);
                yield return Panel();
                Show("image", hairKey);
                Others().value = true;
                Assert.AreEqual(1, character.materials.Count);
                preview.Wear(character, third);
                Assert.AreEqual("Pink", On("Hair_Front").mainTexture.name);
                preview.Wear(character, first);
                character.outfits.Remove(third);

                // Once an object is hidden, the open panel no longer changes it.
                yield return Panel();
                Show("color", set, "Shirt");
                var scope = windowType.GetField("openPart", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.AreSame(Part("Shirt"), scope.GetValue(window));
                Assert.True(preview.ShowPart(Part("Shirt"), false));
                yield return Panel();
                Assert.IsNull(scope.GetValue(window));
                Assert.True(preview.ShowPart(Part("Shirt"), true));
                yield return Panel();

                // One object gets other colors. Its picture and the others stay.
                void Pixel(Color expected, Texture picture, string about)
                {
                    var small = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(picture, small);
                    RenderTexture.active = small;
                    var read = new Texture2D(1, 1);
                    read.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    RenderTexture.active = null;
                    RenderTexture.ReleaseTemporary(small);
                    var color = read.GetPixel(0, 0);
                    UnityEngine.Object.Destroy(read);
                    Assert.Less(Mathf.Abs(color.r - expected.r) + Mathf.Abs(color.g - expected.g) + Mathf.Abs(color.b - expected.b), .1f, about + " " + color);
                }
                UnityEngine.UIElements.Slider Level(string id) => window.rootVisualElement.Q<UnityEngine.UIElements.Slider>(id);
                yield return Panel();
                Show("color", set, "Shorts");
                Level("color-hue").value = 60;
                var slider = Level("color-hue");
                slider.value = 120;
                yield return Panel();
                Assert.AreSame(slider, Level("color-hue"), "A change does not rebuild its own slider");
                Pixel(Color.green, On("Shorts").mainTexture, "Red turned");
                Assert.AreSame(night, On("Shirt"));
                Click("material-restore");
                Pixel(Color.red, On("Shorts").mainTexture, "Original colors");
                Assert.AreEqual(0, Level("color-hue").value);
                Level("color-hue").value = 120;

                // Picking a dye shows it at once, and in every outfit.
                Show("color", hairKey);
                Assert.True(Others().value);
                window.rootVisualElement.Q<UnityEditor.UIElements.ColorField>("color-dye").value = Color.cyan;
                Assert.AreEqual(100, Level("color-strength").value);
                Pixel(Color.blue, On("Hair_Front").mainTexture, "Multiply");
                var blend = window.rootVisualElement.Q<DropdownField>("color-blend");
                foreach (var (name, color) in new[] { ("濾色", Color.white), ("覆蓋", Color.magenta), ("線性光源", Color.cyan), ("正常", Color.cyan), ("色彩增值", Color.blue) })
                {
                    blend.value = name;
                    Pixel(color, On("Hair_Front").mainTexture, name);
                }
                yield return Panel();
                preview.Wear(character, second);
                Pixel(Color.blue, On("Hair_Front").mainTexture, "Every outfit");
                preview.Wear(character, first);

                // A copied character starts the same and then goes its own way.
                var before = preview.WornCharacter;
                Assert.True(BeCopy(preview));
                yield return Frames();
                Assert.AreNotSame(before, preview.WornCharacter);
                Assert.AreEqual(("Pink", "Red"), (On("Hair_Front").mainTexture.name, On("Shorts").mainTexture.name));
                preview.ResetMaterial(Slot("Test_Hair"), null, MaterialAspect.Image);
                Assert.AreEqual(1, before.materials.Count);
                preview.Wear(before, first);
                yield return Frames();

                // Everything is back after a restart, and the picture on the card is a new one.
                preview.enabled = false;
                preview.enabled = true;
                yield return Frames();
                Assert.AreSame(night, On("Shirt"));
                Assert.AreEqual(("Red", "Pink"), (On("Shorts").mainTexture.name, On("Hair_Front").mainTexture.name));
                Assert.Zero(preview.Materials.Missing);
                Pixel(Color.green, On("Shorts").mainTexture, "Restarted");
                Pixel(Color.blue, On("Hair_Front").mainTexture, "Restarted");

                // An export brings the changed materials along as files.
                var report = export.GetMethod("Check").Invoke(null, new object[] { preview });
                Assert.NotNull(report);
                var arguments = new object[] { preview, null };
                var path = (string)export.GetMethod("Build").Invoke(null, arguments);
                var materialFolder = (string)export.GetMethod("Materials").Invoke(null, new object[] { path });
                try
                {
                    Material Made(string name, int index = 0) => AssetDatabase.LoadAssetAtPath<GameObject>(path)
                        .GetComponentsInChildren<Renderer>(true).Single(r => r.name == name).sharedMaterials[index];
                    Assert.AreEqual(folder + "/Night_Set.mat", AssetDatabase.GetAssetPath(Made("Shirt")));
                    StringAssert.StartsWith(materialFolder + "/", AssetDatabase.GetAssetPath(Made("Shorts")));
                    Assert.AreEqual(("Red", "Pink"), (Made("Shorts").mainTexture.name, Made("Shorts", 1).mainTexture.name));
                    Assert.AreEqual("Pink", Made("Hair_Front").mainTexture.name);
                    foreach (var name in new[] { "Shorts", "Hair_Front" })
                        StringAssert.StartsWith(materialFolder + "/", AssetDatabase.GetAssetPath(Made(name).mainTexture));
                    Pixel(Color.green, Made("Shorts").mainTexture, "Exported");
                    Pixel(Color.blue, Made("Hair_Front").mainTexture, "Exported");
                }
                finally
                {
                    AssetDatabase.DeleteAsset(path);
                    AssetDatabase.DeleteAsset(materialFolder);
                    if (!hadOutfits) AssetDatabase.DeleteAsset(outfits);
                }
                var package = Path.Combine(dir, "Materials.unitypackage");
                export.GetMethod("Write").Invoke(null, new object[] { preview, package });
                Assert.True(File.Exists(package));
                Assert.AreEqual(hadOutfits, AssetDatabase.IsValidFolder(outfits));

                // A picture that is gone shows the original and says so. The choice stays.
                AssetDatabase.DeleteAsset(imported[2]);
                preview.ReloadModel();
                yield return Frames();
                Assert.AreEqual("Gray", On("Hair_Front").mainTexture.name);
                Assert.AreEqual(1, preview.Materials.Missing);
                Assert.AreEqual(1, before.materials.Count);
                foreach (var source in sources) CollectionAssert.AreEqual(source.Value, File.ReadAllBytes(source.Key), source.Key);
            }
            finally
            {
                if (window) window.Close();
                choose.SetValue(null, originalChoice);
                (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenGarment, AvatarPreview.LoadHair) = originals;
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                AssetDatabase.DeleteAsset(folder);
                foreach (var path in imported) AssetDatabase.DeleteAsset(path);
                if (!hadImages) AssetDatabase.DeleteAsset(images);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
