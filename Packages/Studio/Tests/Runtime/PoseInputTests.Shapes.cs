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
        // The lines go around the object, the area of a material or what a shape moves, and nothing else.
        [UnityTest]
        public IEnumerator OutlinesFollowWhatIsMarked()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioMarks-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic marks");
            var host = new GameObject("Marks");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var made = new List<UnityEngine.Object>();
            RenderTexture view = null;
            Texture2D picture = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                // A strip of three squares. The lower two and the top one have a material each, and one shape moves the top.
                var corners = new Vector3[8];
                for (int i = 0; i < 8; i++) corners[i] = new Vector3(i % 2 * .5f - .25f, .2f + i / 2 * .5f);
                var mesh = new Mesh { vertices = corners, subMeshCount = 2 };
                made.Add(mesh);
                int[] Both(params int[] sides) => sides.Concat(sides.Reverse()).ToArray();
                mesh.SetTriangles(Both(0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5), 0);
                mesh.SetTriangles(Both(4, 6, 5, 5, 6, 7), 1);
                var moves = new Vector3[8];
                moves[6] = moves[7] = Vector3.down * .4f;
                // Too little to be seen.
                moves[0] = Vector3.down * .001f;
                mesh.AddBlendShapeFrame("Chest_OFF", 100, moves, null, null);
                var skin = new GameObject("Body_Base").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                var shader = Shader.Find("Standard");
                Material low = new Material(shader) { name = "Low" }, high = new Material(shader) { name = "High" };
                made.AddRange(new UnityEngine.Object[] { low, high });
                skin.sharedMaterials = new[] { low, high };
                CollectionAssert.AreEqual(Both(4, 6, 5, 5, 6, 7), BodyShapes.Area(mesh, 0));

                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                AvatarPreview.OpenModel = id => PrefabAdapter.Create(source, guid: id);
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                for (int i = 0; i < 3; i++) yield return null;
                view = new RenderTexture(512, 512, 24);
                picture = new Texture2D(512, 512, TextureFormat.RGBA32, false);
                float bottom = 0, top = 0;
                IEnumerator Mark(object what)
                {
                    // An open control window clears the mark once, when it finds this model.
                    for (int tries = 0; tries < 5; tries++)
                    {
                        preview.Marked = what;
                        yield return null;
                        yield return null;
                        if (preview.Marked == what) break;
                    }
                    (bottom, top) = (1, 0);
                    foreach (var camera in Camera.allCameras.Where(c => c.commandBufferCount > 0))
                    {
                        // Without the model only the lines are left.
                        var (target, mask, clear, color) = (camera.targetTexture, camera.cullingMask, camera.clearFlags, camera.backgroundColor);
                        (camera.targetTexture, camera.cullingMask, camera.clearFlags, camera.backgroundColor) = (view, 0, CameraClearFlags.SolidColor, Color.green);
                        camera.Render();
                        (camera.targetTexture, camera.cullingMask, camera.clearFlags, camera.backgroundColor) = (target, mask, clear, color);
                        var active = RenderTexture.active;
                        RenderTexture.active = view;
                        picture.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                        RenderTexture.active = active;
                        var pixels = picture.GetPixels32();
                        for (int i = 0; i < pixels.Length; i++)
                        {
                            if (pixels[i].g > 240 && pixels[i].r < 15) continue;
                            bottom = Mathf.Min(bottom, i / 512 / 512f);
                            top = Mathf.Max(top, i / 512 / 512f);
                        }
                    }
                }
                yield return Mark(preview.Parts.Items.Single());
                var (whole, head) = (bottom, top);
                float height = head - whole;
                Assert.Greater(height, .2f, "Something is drawn");
                yield return Mark(preview.Materials.Items.Single(s => s.Name == "High"));
                Assert.AreEqual(whole + height * 2 / 3, bottom, .03f, "Only what the material covers");
                Assert.AreEqual(head, top, .02f);
                yield return Mark(preview.Materials.Items.Single(s => s.Name == "Low"));
                Assert.AreEqual(whole, bottom, .02f);
                Assert.AreEqual(whole + height * 2 / 3, top, .03f);
                var shape = preview.Shapes.Items.Single();
                preview.SetShape(shape, 100);
                yield return Mark(shape);
                Assert.AreEqual(whole + height * 2 / 3, bottom, .03f, "Only what the shape moves");
                Assert.AreEqual(head, top, .02f, "Where it was before it shrank");
                var worn = host.GetComponentsInChildren<SkinnedMeshRenderer>(true).Concat(UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>())
                    .First(s => s.name == "Body_Base" && s != skin);
                Assert.AreEqual(100, worn.GetBlendShapeWeight(0), "Marking changes nothing");
                // After a shape, a whole object is drawn whole again.
                yield return Mark(preview.Parts.Items.Single());
                Assert.AreEqual(whole, bottom, .02f);
                yield return Mark(null);
                Assert.Less(top, bottom, "Nothing is left");
                yield return Mark(new BodyShape());
                Assert.IsNull(preview.Marked, "Not on this model");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(avatar);
                foreach (var item in made) UnityEngine.Object.DestroyImmediate(item);
                if (view) UnityEngine.Object.DestroyImmediate(view);
                if (picture) UnityEngine.Object.DestroyImmediate(picture);
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.LoadHair = originalHair;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator BodyShapesBelongToTheOutfitAndClothesFollow()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalGarment = AvatarPreview.OpenGarment;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioShapes-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic shapes");
            var host = new GameObject("Shapes");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var made = new List<UnityEngine.Object>();
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                SkinnedMeshRenderer Skin(Transform parent, string name, params string[] shapes)
                {
                    var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
                    var mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
                    made.Add(mesh);
                    // Eye shapes that move across the blink, so they stay while the eyes close.
                    var across = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
                    foreach (var shape in shapes) mesh.AddBlendShapeFrame(shape, shape == "Cuff_wide" ? 3000 : 100, shape.StartsWith("eye_") ? across : corners, null, null);
                    var skin = new GameObject(name).AddComponent<SkinnedMeshRenderer>();
                    skin.transform.SetParent(parent, false);
                    skin.sharedMesh = mesh;
                    skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                    return skin;
                }
                var body = Skin(source.transform, "Body_Base", "Chest_OFF", "Chest_OFF_left", "Chest_OFF_right",
                    "Knee_OFF_L", "Knee_OFF_R", "Leg_slim", "-----Other-----", "Hip_OFF");
                body.SetBlendShapeWeight(5, 60);
                // Its author shrinks it only halfway.
                body.SetBlendShapeWeight(4, 50);
                Skin(source.transform, "Face", "jawOpen", "eyeBlinkLeft", "eyeBlinkRight", "mouthSmile", "eye_OFF", "Waist_slim",
                    "-----EYE_SHAPE-----", "eye_tare", "eye_tare_left", "eye_tare_right", "eye_lone_left");
                Skin(source.transform, "Outfit_Shirt", "Chest_OFF", "Hem_long", "blink", "▼Other▼", "Leg_slim")
                    // Its author gave it less than the body.
                    .SetBlendShapeWeight(4, 20);
                Skin(source.transform, "Outfit_Vest");
                // A name that says nothing. Beside a known body it is not taken for one.
                Skin(source.transform, "Mesh", "Knee_OFF", "Cuff_wide", new string('x', 2100));
                var clothes = new GameObject("Pants");
                made.Add(clothes);
                var hips = new GameObject("Hips").transform;
                hips.SetParent(clothes.transform, false);
                hips.localPosition = Vector3.up;
                Skin(clothes.transform, "Pants", "Leg_slim", "Chest_OFF", "Hem_long");
                string guid = Guid.NewGuid().ToString("N"), pants = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                AvatarPreview.OpenModel = id => PrefabAdapter.Create(source, guid: id);
                AvatarPreview.OpenGarment = _ => clothes;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Frames() { for (int i = 0; i < 3; i++) yield return null; }
                yield return Frames();
                BodyShape Shape(string name) => preview.Shapes.Items.Single(s => s.Name == name);
                float Weight(string mesh, string shape)
                {
                    var skin = preview.Hands.Left.Hand.root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(s => s.name == mesh);
                    return skin.GetBlendShapeWeight(skin.sharedMesh.GetBlendShapeIndex(shape));
                }

                // Sides stay apart, as their author made them. Expressions and clothes are not listed.
                CollectionAssert.AreEqual(new[] { "Chest_OFF", "Chest_OFF_left", "Chest_OFF_right", "Knee_OFF_L", "Knee_OFF_R", "Leg_slim", "-----Other-----", "Hip_OFF", "Waist_slim" },
                    preview.Shapes.Items.Select(s => s.Name));
                Assert.AreEqual(60, Shape("Leg_slim").Value, "Starts from the model");
                Assert.AreEqual(20, Weight("Outfit_Shirt", "Leg_slim"));
                var plain = preview.WornOutfit;
                var character = preview.WornCharacter;
                preview.SetShape(Shape("Knee_OFF_L"), 100);
                Assert.AreEqual(100, Weight("Body_Base", "Knee_OFF_L"));
                Assert.AreEqual(50, Weight("Body_Base", "Knee_OFF_R"), "One side alone, for clothes that are not symmetric");
                preview.SetShape(Shape("Chest_OFF"), 100);
                Assert.AreEqual(0, Weight("Outfit_Shirt", "Chest_OFF"), "Only the body shrinks");
                Assert.AreEqual(2, plain.shapes.Count);
                preview.SetShape(Shape("Chest_OFF"), 0);
                Assert.AreEqual(1, plain.shapes.Count, "Only differences are kept");

                // Clothes and other objects keep theirs apart. Expressions are not among them.
                BodyShape Detail(string part, string name) => preview.Shapes.Details.Single(s => s.Part == part && s.Name == name);
                CollectionAssert.AreEqual(new[] { "-----Other-----", "Hip_OFF" }, preview.Shapes.Items.Where(s => s.Kind == ShapeKind.Shrink)
                    .Select(s => s.Name).Reverse().Take(2).Reverse(), "As its author wrote it, above what follows");
                CollectionAssert.AreEquivalent(new[] { "Outfit_Shirt:Chest_OFF", "Outfit_Shirt:Hem_long", "Outfit_Shirt:▼Other▼", "Mesh:Knee_OFF", "Mesh:Cuff_wide" }, preview.Shapes.Details.Select(s => s.Key));
                // More than can be saved is not offered.
                preview.SetShape(Detail("Mesh", "Cuff_wide"), 3000);
                Assert.AreEqual(1000, Weight("Mesh", "Cuff_wide"));
                WearCopy(preview);
                Assert.False(preview.WardrobeNotSaved);
                preview.Wear(character, plain);
                preview.ResetShapes(new[] { Detail("Mesh", "Cuff_wide") });
                preview.SetShape(Detail("Outfit_Shirt", "Hem_long"), 30);
                Assert.AreEqual(30, Weight("Outfit_Shirt", "Hem_long"));

                // Another outfit has its own shapes, without loading the model again.
                WearCopy(preview);
                var copy = preview.WornOutfit;
                Assert.AreEqual(100, Weight("Body_Base", "Knee_OFF_L"));
                preview.SetShape(Shape("Knee_OFF_L"), 0);
                preview.SetShape(Shape("Leg_slim"), 25);
                preview.SetShape(Detail("Outfit_Shirt", "Hem_long"), 70);
                preview.Wear(character, plain);
                Assert.AreEqual(30, Weight("Outfit_Shirt", "Hem_long"));
                Assert.AreEqual(100, Weight("Body_Base", "Knee_OFF_L"));
                Assert.AreEqual(60, Weight("Body_Base", "Leg_slim"));
                preview.Wear(character, copy);
                Assert.AreEqual(25, Weight("Body_Base", "Leg_slim"));

                // The same while the shape is being looked at. The end of that brings nothing old back.
                IEnumerator Looking(Action change, float expected)
                {
                    preview.TryShape(Shape("Leg_slim"));
                    yield return Frames();
                    Assert.AreEqual(Shape("Leg_slim").Max, Weight("Body_Base", "Leg_slim"));
                    change();
                    preview.TryShape(null);
                    yield return Frames();
                    Assert.AreEqual((expected, expected), (Weight("Body_Base", "Leg_slim"), Shape("Leg_slim").Value));
                }
                yield return Looking(() => preview.SetShape(Shape("Leg_slim"), 35), 35);
                yield return Looking(() => preview.Wear(character, plain), 60);
                yield return Looking(() => preview.Wear(character, copy), 35);
                yield return Looking(() => preview.SetShape(Shape("Leg_slim"), 25), 25);

                // Clothes start from the figure of their base and follow it, but keep their own cut.
                Assert.True(preview.Dress(character, copy, "Pants", pants, false));
                yield return Frames();
                Assert.AreEqual(25, Weight("Body_Base", "Leg_slim"));
                Assert.AreEqual(25, Weight("Pants_Pants", "Leg_slim"));
                Assert.AreEqual(25, Weight("Outfit_Shirt", "Leg_slim"));
                preview.SetShape(Shape("Leg_slim"), 80);
                preview.SetShape(Shape("Chest_OFF"), 100);
                Assert.AreEqual(80, Weight("Pants_Pants", "Leg_slim"));
                Assert.AreEqual(0, Weight("Pants_Pants", "Chest_OFF"));
                string legs = "garment-" + pants + "/Pants";
                CollectionAssert.AreEquivalent(new[] { "Chest_OFF", "Hem_long" }, preview.Shapes.Details.Where(s => s.Part == legs).Select(s => s.Name),
                    "A shape that follows the body has no control of its own");
                preview.SetShape(Detail(legs, "Hem_long"), 45);
                Assert.AreEqual(70, Weight("Outfit_Shirt", "Hem_long"), "The same name on other clothes is another shape");

                // The face belongs to the character. Shapes that expressions write are left to them.
                BodyShape Face(string name) => preview.Shapes.Face.Single(s => s.Name == name);
                CollectionAssert.AreEquivalent(new[] { "jawOpen", "eyeBlinkLeft", "eyeBlinkRight", "mouthSmile", "eye_OFF", "eye_tare",
                    "eye_tare_left", "eye_tare_right", "eye_lone_left" }, preview.Shapes.Face.Select(s => s.Name));
                Assert.True(Face("jawOpen").Driven && Face("eyeBlinkLeft").Driven);
                Assert.False(Face("eye_tare").Driven);
                Assert.AreEqual("EYE_SHAPE", Face("eye_tare").Heading);
                Assert.True(Face("eye_tare_left").Sided);
                Assert.False(Face("eye_lone_left").Sided, "Has no shape for both sides");
                preview.SetFace(Face("jawOpen"), 50);
                Assert.AreEqual(0, character.face.Count);
                preview.SetFace(Face("eye_tare"), 40);
                Assert.AreEqual(40, Weight("Face", "eye_tare"));
                var before = preview.WornOutfit;
                preview.Wear(character, plain);
                yield return Frames();
                Assert.AreEqual(40, Weight("Face", "eye_tare"), "Every outfit has the same face");
                preview.Wear(character, before);
                yield return Frames();
                Assert.AreEqual(40, Weight("Face", "eye_tare"));

                // An expression may take the shape over, and gives it back.
                var rig = preview.TrackingFace.Rig;
                var rule = preview.TrackingFace.Motion.Profile.rules[(int)FaceChannel.MouthFrownLeft];
                rule.key = rig.Shapes.Single(s => s.Name == "eye_tare").Key;
                rig.Bind(preview.TrackingFace.Motion.Profile);
                yield return Frames();
                Assert.True(Face("eye_tare").Driven);
                preview.SetFace(Face("eye_tare"), 90);
                Assert.AreEqual(40, character.face.Single().value);
                rule.key = "";
                rig.Bind(preview.TrackingFace.Motion.Profile);
                yield return Frames();
                Assert.False(Face("eye_tare").Driven);
                Assert.AreEqual(40, Weight("Face", "eye_tare"));

                // A change is written once it rests, and at the latest when the preview closes.
                var worn = preview.WornOutfit;
                preview.enabled = false;
                var stored = new FaceStore(dir).LoadWardrobe(out _).characters.Single(c => c.id == character.id);
                Assert.AreEqual(80, stored.outfits.Single(o => o.id == worn.id).shapes.Single(s => s.key.EndsWith(":Leg_slim")).value);
                Assert.AreEqual(40, stored.face.Single(f => f.key == "eye_tare").value);
                Assert.AreEqual(0, JsonUtility.FromJson<Character>("{\"name\":\"Old\"}").face.Count);
                preview.enabled = true;
                yield return Frames();
                Assert.AreEqual(80, Weight("Pants_Pants", "Leg_slim"));

                // The panel shows both groups closed and acts at once.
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
                Assert.False(root.Q<Foldout>("shrink").value || root.Q<Foldout>("figure").value);
                Assert.True(root.Q<Toggle>("shape-Chest_OFF").value);
                Assert.AreEqual("Chest_OFF", root.Q<Toggle>("shape-Chest_OFF").text);
                Assert.AreEqual(80, root.Q<Slider>("shape-Leg_slim").value);
                root.Q<Toggle>("shape-Chest_OFF").value = false;
                root.Q<Slider>("shape-Leg_slim").value = 40;
                yield return Panel();
                Assert.AreEqual(0, Weight("Body_Base", "Chest_OFF"));
                Assert.AreEqual(40, Weight("Body_Base", "Leg_slim"));
                void Press(string id)
                {
                    using (var submit = NavigationSubmitEvent.GetPooled())
                    {
                        submit.target = root.Q<Button>(id);
                        root.Q<Button>(id).SendEvent(submit);
                    }
                }

                // A switch goes back to what the author chose. When asked for, sliders take the place of all switches.
                Toggle knee = root.Q<Toggle>("shape-Knee_OFF_R"), chest = root.Q<Toggle>("shape-Chest_OFF");
                Slider tuneKnee = root.Q<Slider>("tune-Knee_OFF_R"), tuneChest = root.Q<Slider>("tune-Chest_OFF");
                bool Shown(VisualElement e) => e.style.display != DisplayStyle.None;
                Assert.NotNull(root.Q<Toggle>("shape------Other-----"));
                Assert.NotNull(root.Q<Slider>("tune------Other-----"));
                Assert.True(knee.value);
                Assert.False(Shown(tuneKnee) || Shown(root.Q("shrink-reset")) || Shown(root.Q("shrink-tune")), "Closed");
                knee.value = false;
                Assert.AreEqual(0, Weight("Body_Base", "Knee_OFF_R"));
                knee.value = true;
                Assert.AreEqual(50, Weight("Body_Base", "Knee_OFF_R"), "Not all the way");
                root.Q<Foldout>("shrink").value = true;
                root.Q<Foldout>("figure").value = true;
                yield return Panel();
                Assert.True(Shown(root.Q("shrink-tune")));
                Assert.False(Shown(tuneKnee) || Shown(tuneChest));
                void Point<T>(VisualElement at) where T : PointerEventBase<T>, new()
                {
                    using (var e = PointerEventBase<T>.GetPooled())
                    {
                        e.target = at;
                        at.SendEvent(e);
                    }
                }
                Point<PointerEnterEvent>(knee.parent);
                yield return null;
                Assert.AreSame(Shape("Knee_OFF_R"), preview.Marked);
                Point<PointerLeaveEvent>(knee.parent);
                yield return null;
                Assert.IsNull(preview.Marked);
                Point<PointerEnterEvent>(root.Q<Slider>("shape-Leg_slim"));
                yield return null;
                Assert.AreSame(Shape("Leg_slim"), preview.Marked);
                Press("shrink-tune");
                yield return Panel();
                Assert.True(Shown(tuneKnee) && Shown(tuneChest));
                Assert.False(Shown(root.Q("shrink-reset")), "As its author made it");
                Assert.False(Shown(knee) || Shown(chest));
                Assert.AreEqual(0, tuneChest.value);
                // Also in the narrowest window, name, slider and number share one line.
                window.GetType().GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) .Invoke(window, new object[] { 4 });
                window.position = new Rect(window.position.position, window.minSize);
                yield return Panel();
                Rect line = knee.parent.worldBound, name = tuneKnee.labelElement.worldBound, track = tuneKnee.Q(className: "unity-base-slider__drag-container").worldBound,
                    number = tuneKnee.Q<TextField>().worldBound;
                Assert.Greater(name.width, 50);
                Assert.Greater(track.width, 40);
                Assert.Greater(number.width, 24);
                Assert.True(name.xMax <= track.xMin + 1 && track.xMax <= number.xMin + 1 && number.xMax <= line.xMax + 1);
                Assert.Less(line.height, 32);
                Assert.AreEqual(50, tuneKnee.value);
                tuneKnee.value = 30;
                Assert.AreEqual(30, Weight("Body_Base", "Knee_OFF_R"));
                Assert.AreEqual(30, preview.WornOutfit.shapes.Single(s => s.key.EndsWith("Knee_OFF_R")).value);
                // Done: whatever is not zero is ticked.
                tuneChest.value = 15;
                Press("shrink-tune");
                Assert.True(Shown(knee) && Shown(chest) && knee.value && chest.value);
                Assert.False(Shown(tuneKnee) || Shown(tuneChest));
                yield return Panel();
                Assert.True(Shown(root.Q("shrink-reset")), "Changed");
                knee.value = false;
                knee.value = true;
                Assert.AreEqual(30, Weight("Body_Base", "Knee_OFF_R"), "Comparing does not lose the setting");
                Press("shrink-tune");
                Assert.AreEqual(30, tuneKnee.value);
                foreach (var slider in new[] { tuneKnee, tuneChest })
                    foreach (float value in new[] { 12, 1, 0 }) slider.value = value;
                Press("shrink-tune");
                Assert.False(knee.value || chest.value);
                Assert.AreEqual(0, Weight("Body_Base", "Knee_OFF_R"));
                // Ticked again it starts from the author's value, or all the way without one.
                knee.value = chest.value = true;
                Assert.AreEqual(50, Weight("Body_Base", "Knee_OFF_R"));
                Assert.AreEqual(100, Weight("Body_Base", "Chest_OFF"));
                Press("shrink-tune");
                Press("shrink-reset");
                Assert.AreEqual(100, Weight("Body_Base", "Chest_OFF"), "Asked first");
                Press("question-yes");
                yield return Panel();
                Assert.AreEqual(50, Weight("Body_Base", "Knee_OFF_R"));
                Assert.AreEqual(0, Weight("Body_Base", "Chest_OFF"));
                Assert.AreEqual(50, tuneKnee.value);
                Assert.False(preview.WornOutfit.shapes.Exists(s => s.key.Contains("_OFF") && s.key.StartsWith("Body_Base")));
                // Another outfit does not take over what was tried here.
                tuneKnee.value = 20;
                knee.value = false;
                var tried = preview.WornOutfit;
                WearCopy(preview);
                Assert.AreEqual(50, preview.Shapes.Items.Single(s => s.Name == "Knee_OFF_R").On);
                preview.Wear(character, tried);
                yield return Panel();
                Press("shrink-tune");
                Press("figure-reset");
                Press("question-yes");
                yield return Panel();
                Assert.False(Shown(root.Q("figure-reset")));
                Assert.AreEqual(60, Weight("Body_Base", "Leg_slim"));
                Assert.AreEqual(60, Weight("Pants_Pants", "Leg_slim"));
                Assert.AreEqual(20, Weight("Outfit_Shirt", "Leg_slim"), "As its author made it, like after loading");
                Assert.AreEqual(60, root.Q<Slider>("shape-Leg_slim").value);
                Assert.AreEqual(0, preview.WornOutfit.shapes.Count(s => s.key.EndsWith("slim")));

                // One object at a time shows its shapes. Only objects that have some and are shown can be chosen.
                Assert.IsNull(root.Q("adjust-Outfit_Shirt"), "No gears beside the switches");
                var details = root.Q<Foldout>("details");
                ModelPart Object(string key) => preview.Parts.Items.Single(p => p.Key == key);
                IEnumerable<string> Listed() => details.Query<Button>(className: "face-choice").ToList()
                    .Where(b => b.resolvedStyle.display != DisplayStyle.None).OrderBy(b => b.worldBound.y).Select(b => b.text);
                var order = details.parent.Children().Select(e => e.name).ToList();
                CollectionAssert.AreEqual(new[] { "shrink", "figure", "face", "details" }, order.Take(4));
                details.value = true;
                yield return Panel();
                CollectionAssert.AreEqual(new[] { "Pants ●", "Shirt ●", "Mesh" }, Listed(), "All in one list, adjusted ones are marked");
                Assert.IsNull(root.Q("details-title"), "None is open at first");
                Press("details-pick-Outfit_Shirt");
                yield return Panel();
                Assert.AreEqual(70, details.Q<Slider>("shape-Hem_long").value);
                Assert.AreEqual(0, details.Q<Slider>("shape-Chest_OFF").value, "Sliders only");
                Press("details-pick-" + legs);
                yield return Panel();
                Assert.AreEqual(45, details.Query<Slider>("shape-Hem_long").ToList().Single().value);
                var hem = details.Q<Slider>("shape-Hem_long");
                Point<PointerEnterEvent>(hem);
                yield return null;
                Assert.AreEqual("Hem_long", (preview.Marked as BodyShape)?.Name);
                hem.value = 90;
                Assert.AreEqual(90, Weight("Pants_Pants", "Hem_long"));
                yield return Panel();
                Assert.AreSame(hem, details.Q<Slider>("shape-Hem_long"), "Dragging goes on");
                Press("details-reset");
                yield return Panel();
                Assert.AreEqual(0, Weight("Pants_Pants", "Hem_long"));
                Assert.AreEqual(0, details.Q<Slider>("shape-Hem_long").value);
                Assert.AreEqual(70, Weight("Outfit_Shirt", "Hem_long"));
                CollectionAssert.AreEqual(new[] { "Pants", "Shirt ●", "Mesh" }, Listed());
                // The search finds objects by name and by what can be changed on them. The open one stays open.
                var search = root.Q<TextField>("details-search");
                search.value = "shirt";
                yield return Panel();
                CollectionAssert.AreEqual(new[] { "Shirt ●" }, Listed());
                Assert.NotNull(root.Q("details-title"));
                search.value = "knee";
                yield return Panel();
                CollectionAssert.AreEqual(new[] { "Mesh" }, Listed());
                search.value = "nothing";
                yield return Panel();
                Assert.False(Shown(root.Q("details-list")));
                search.value = "";
                // Hidden it leaves the list, and is open again when it returns.
                preview.ShowPart(Object(legs), false);
                yield return Panel();
                CollectionAssert.AreEqual(new[] { "Shirt ●", "Mesh" }, Listed());
                Assert.IsNull(root.Q("details-title"));
                preview.ShowGarment(pants, false);
                preview.ShowPart(Object(legs), true);
                yield return Panel();
                Assert.AreEqual(2, Listed().Count(), "Its clothes are off as a whole");
                preview.ShowGarment(pants, true);
                yield return Panel();
                Assert.NotNull(root.Q("details-title"));
                Press("details-pick-" + legs);
                yield return Panel();
                Assert.IsNull(root.Q("details-title"), "Pressed again it closes");

                // Only shapes in use are listed. Others are found by name. Rows are only made on a visible page.
                window.GetType().GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(window, new object[] { 4 });
                var fold = root.Q<Foldout>("face");
                Assert.False(fold.value);
                Assert.IsNull(root.Q("face-search"));
                fold.value = true;
                Press("face-find");
                yield return Panel();
                Assert.False(root.Q<Button>("face-add-eye_tare").enabledSelf);
                Assert.False(root.Q<Button>("face-add-jawOpen").enabledSelf);
                Assert.IsNull(root.Q("face-add-eye_tare_left"));
                root.Q<TextField>("face-search").value = "tare left";
                yield return Panel();
                Assert.IsNull(root.Q("face-add-jawOpen"));
                Press("face-add-eye_tare_left");
                yield return Panel();
                Assert.AreEqual("tare left", root.Q<TextField>("face-search").value, "The search stays open");
                root.Q<Slider>("shape-eye_tare_left").value = 25;
                Assert.AreEqual(25, Weight("Face", "eye_tare_left"));
                // Changed while it is being looked at, the new value stays afterwards.
                var looked = preview.Shapes.Face.Single(s => s.Name == "eye_tare_left");
                preview.TryShape(looked);
                yield return Frames();
                Assert.AreEqual(looked.Max, Weight("Face", "eye_tare_left"));
                root.Q<Slider>("shape-eye_tare_left").value = 40;
                yield return Frames();
                Assert.AreEqual(looked.Max, Weight("Face", "eye_tare_left"), "Still looked at");
                preview.TryShape(null);
                yield return Frames();
                Assert.AreEqual((40f, 40f), (Weight("Face", "eye_tare_left"), looked.Value));
                preview.TryShape(looked);
                yield return Frames();
                var kept = preview.RememberFace();
                root.Q<Slider>("shape-eye_tare_left").value = 60;
                yield return Frames();
                Assert.True(preview.RecallFace(kept));
                preview.TryShape(null);
                yield return Frames();
                Assert.AreEqual(40, Weight("Face", "eye_tare_left"), "The whole face at once, too");
                preview.TryShape(looked);
                yield return Frames();
                Press("face-remove-eye_tare_left");
                preview.TryShape(null);
                yield return Panel();
                Assert.AreEqual(0, Weight("Face", "eye_tare_left"));
                Assert.IsNull(root.Q("shape-eye_tare_left"));
                Assert.AreEqual(1, preview.WornCharacter.face.Count);

                // The whole face goes to every outfit, or stays in this one. Pressing the search button again closes it.
                Press("face-find");
                yield return Panel();
                Assert.IsNull(root.Q("face-search"));
                Toggle Others() => root.Q<Toggle>("face-share");
                // Opening the preview again read the wardrobe anew.
                var owner = preview.WornCharacter;
                var here = preview.WornOutfit;
                var other = owner.outfits.First(o => o != here);
                IEnumerator Go(Outfit outfit)
                {
                    preview.Wear(owner, outfit);
                    yield return Frames();
                    yield return Panel();
                }
                fold = root.Q<Foldout>("face");
                fold.value = false;
                fold.value = true;
                yield return Panel();
                Assert.True(Others().value);
                Assert.False(root.Q<Button>("face-last").enabledSelf);
                root.Q<Slider>("shape-eye_tare").value = 70;
                Assert.AreEqual(70, owner.face.Single().value);
                Others().value = false;
                Assert.AreEqual(40, owner.face.Single().value, "The others return");
                Assert.AreEqual(70, Weight("Face", "eye_tare"), "This one stays");
                yield return Go(other);
                Assert.AreEqual(40, Weight("Face", "eye_tare"));
                Assert.AreEqual(40, root.Q<Slider>("shape-eye_tare").value);
                Assert.False(Others().value, "One outfit has its own face");
                Press("face-restore");
                yield return Panel();
                Assert.AreEqual(0, Weight("Face", "eye_tare"));
                Assert.IsNull(root.Q("shape-eye_tare"));
                Assert.AreEqual(40, owner.face.Single().value, "Only the worn outfit changed");
                Others().value = true;
                Assert.True(owner.outfits.All(o => !o.ownFace && o.face.Count == 0) && owner.face.Count == 0);
                Press("face-last");
                yield return Panel();
                Assert.AreEqual(40, Weight("Face", "eye_tare"));
                Assert.False(Others().value);
                Assert.False(root.Q<Button>("face-last").enabledSelf);
                yield return Go(here);
                Assert.AreEqual(70, Weight("Face", "eye_tare"), "The last face returns in every outfit");
                WearCopy(preview);
                Assert.True(preview.WornOutfit.ownFace);
                Assert.AreNotSame(here.face[0], preview.WornOutfit.face[0]);
                var twin = preview.WornOutfit;
                Assert.True(JsonUtility.FromJson<Outfit>(JsonUtility.ToJson(twin)).ownFace);
                Assert.False(JsonUtility.FromJson<Outfit>("{\"name\":\"Old\"}").ownFace);
                yield return Go(here);
                owner.outfits.Remove(twin);
                Others().value = true;
                yield return Go(other);
                Assert.AreEqual(70, Weight("Face", "eye_tare"));
                yield return Go(here);
                Assert.AreEqual(70, owner.face.Single().value);

                // A new picture does not replace a slider that may be held.
                var held = root.Q<Slider>("shape-eye_tare");
                int pictures = preview.PictureVersion;
                held.value = 55;
                yield return Panel();
                yield return Panel();
                Assert.AreEqual(pictures, preview.PictureVersion, "Not while it is being changed");
                preview.FinishLook();
                yield return Panel();
                Assert.AreEqual(pictures + 1, preview.PictureVersion);
                Assert.AreSame(held, root.Q<Slider>("shape-eye_tare"));

                // Taking the clothes out forgets their shapes.
                preview.SetShape(Detail(legs, "Hem_long"), 45);
                preview.Undress(pants);
                yield return Frames();
                Assert.False(preview.WornOutfit.shapes.Any(s => s.key.StartsWith("garment-")));
                Assert.AreEqual(60, body.GetBlendShapeWeight(5), "The source stays untouched");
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
#endif
    }
}
