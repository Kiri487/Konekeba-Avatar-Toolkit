#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        [UnityTest]
        public IEnumerator TheKnownIrisHasOneStrengthOnAllMeshes()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioIris-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic iris");
            var host = new GameObject("Iris");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
            var mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                foreach (var shape in new[] { "eyeBlinkLeft", "eyeBlinkRight", "eyeWideLeft", "eyeWideRight", "EyeConstrict" })
                    mesh.AddBlendShapeFrame(shape, 100, corners, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                UnityEngine.Object.Instantiate(skin, source.transform).name = "Lashes";
                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                yield return null;
                yield return null;
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Wait(.5);
                var root = window.rootVisualElement;
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = root.Q<Button>("tab-5");
                    submit.target.SendEvent(submit);
                }
                root.Q<Foldout>("live-expressions").value = true;
                yield return Wait(.3);
                var sliders = root.Q("jelly-Wide").Query<Slider>().ToList();
                Assert.AreEqual(2, sliders.Count);
                sliders[0].value = 20;
                yield return Wait(.3);
                Assert.AreEqual(20, sliders[1].value, .01f);
                var profile = preview.TrackingFace.Motion.Profile;
                Assert.False(profile.wideShapes.chosen);
                Assert.AreEqual(.2f, profile.wideIrisAmount, .001f);
            }
            finally
            {
                if (window) window.Close();
                AvatarPreview.OpenPrefab = originalPrefab;
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(avatar);
                UnityEngine.Object.DestroyImmediate(mesh);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator ShapesAreTriedByPointingAndAddingKeepsTheListInPlace()
        {
            var original = AvatarPreview.OpenPrefab;
            var dir = Path.Combine(Path.GetTempPath(), "StudioList-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic live");
            var host = new GameObject("Live");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            var corners = new[] { Vector3.zero, Vector3.right * .1f, Vector3.up * .1f };
            var mesh = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
            var twin = new Mesh { vertices = corners, triangles = new[] { 0, 1, 2 } };
            twin.AddBlendShapeFrame("mouth_f9", 100, corners, null, null);
            UnityEditor.EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                foreach (var shape in Enumerable.Range(0, 60).Select(i => "mouth_" + (char)('a' + i / 10) + i % 10).Prepend("jawOpen"))
                    mesh.AddBlendShapeFrame(shape, 100, corners, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(source.transform, false);
                skin.sharedMesh = mesh;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                skin.sharedMaterial = cube.GetComponent<Renderer>().sharedMaterial;
                var second = UnityEngine.Object.Instantiate(skin, source.transform);
                second.name = "Lashes";
                second.sharedMesh = twin;
                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                yield return null;
                yield return null;
                Assert.NotNull(preview.TrackingFace, preview.Status);
                preview.ExpressionFade = 0;
                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                window.position = new Rect(80, 80, 384, 680);
                var root = window.rootVisualElement;
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                void Press(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.NotNull(button, id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                void Point<T>(VisualElement at) where T : PointerEventBase<T>, new()
                {
                    using var e = PointerEventBase<T>.GetPooled();
                    e.target = at;
                    at.SendEvent(e);
                }
                float Weight(string name)
                {
                    var live = preview.TrackingFace.Rig.Shapes.Single(s => s.Name == name);
                    return live.Renderer.GetBlendShapeWeight(live.Index);
                }
                // The same for the shapes of an expression and those of the face at rest.
                IEnumerator Check(string id, string page, string slider, float added)
                {
                    var list = root.Q<ListView>(id + "-list");
                    Assert.NotNull(list);
                    // The page is scrolled as well, so it can follow.
                    root.Q<ScrollView>(page).ScrollTo(list);
                    yield return Wait(.3);
                    list.ScrollToItem(40);
                    yield return Wait(.3);
                    var inside = list.Q<ScrollView>();
                    float offset = inside.scrollOffset.y, place = list.worldBound.y;
                    Assert.Greater(offset, 200);
                    var rows = list.Query<Button>(className: "face-choice").ToList()
                        .Where(b => b.enabledSelf && b.worldBound.yMin > list.worldBound.yMin && b.worldBound.yMax < list.worldBound.yMax)
                        .OrderBy(b => b.worldBound.y).Take(3).Select(b => b.name).ToArray();
                    Assert.AreEqual(3, rows.Length);
                    string Name(int i) => rows[i].Substring((id + "-add-").Length);
                    int kept = preview.WornCharacter.face.Count + preview.Expressions.Sum(x => x.shapes.Count);
                    Point<PointerOverEvent>(root.Q(rows[0]));
                    yield return Wait(.1);
                    Assert.AreEqual(100, Weight(Name(0)));
                    Point<PointerOverEvent>(root.Q(rows[1]));
                    yield return Wait(.1);
                    Assert.AreEqual(0, Weight(Name(0)));
                    Assert.AreEqual(100, Weight(Name(1)));
                    Assert.AreEqual(kept, preview.WornCharacter.face.Count + preview.Expressions.Sum(x => x.shapes.Count), "Only looked at");
                    for (int i = 0; i < 2; i++)
                    {
                        Press(rows[i]);
                        yield return Wait(.4);
                        Assert.AreSame(list, root.Q(id + "-list"));
                        Assert.AreEqual(offset, inside.scrollOffset.y, .5f, "The list stays where it was");
                        Assert.AreEqual(place, list.worldBound.y, 1, "Also below a new slider");
                        Assert.False(root.Q<Button>(rows[i]).enabledSelf);
                        Assert.NotNull(root.Q<Slider>(slider + Name(i)));
                    }
                    // No picture is taken while a shape is only being looked at.
                    int pictures = preview.PictureVersion;
                    yield return Wait(.8);
                    Assert.AreEqual(pictures, preview.PictureVersion);
                    Point<PointerOverEvent>(root.Q(rows[2]));
                    yield return Wait(.1);
                    Assert.AreEqual(100, Weight(Name(2)));
                    Point<PointerLeaveEvent>(list);
                    yield return Wait(.1);
                    Assert.AreEqual(0, Weight(Name(2)));
                    Assert.AreEqual(added, Weight(Name(0)));
                    Assert.AreEqual(added, Weight(Name(1)));
                    // Taken out again it can be chosen again, and closing the list ends the preview.
                    Press((id == "face" ? "face-remove-" : "expression-drop-") + Name(1));
                    yield return Wait(.3);
                    Assert.AreSame(list, root.Q(id + "-list"));
                    Assert.True(root.Q<Button>(rows[1]).enabledSelf);
                    Assert.IsNull(root.Q(slider + Name(1)));
                    Point<PointerOverEvent>(root.Q(rows[2]));
                    yield return Wait(.1);
                    Press(id + "-find");
                    yield return Wait(.3);
                    Assert.IsNull(root.Q(id + "-list"));
                    Assert.AreEqual(0, Weight(Name(2)));
                }
                yield return Wait(.5);
                Press("tab-5");
                yield return Wait(.3);
                Press("expression-new");
                yield return Wait(.5);
                yield return Check("expression", "page-5", "expression-shape-", 100);
                preview.ClearExpressions();
                Press("tab-4");
                yield return Wait(.3);
                root.Q<Foldout>("face").value = true;
                yield return Wait(.3);
                Press("face-find");
                yield return Wait(.3);
                yield return Check("face", "page-4", "shape-", 0);

                // The list of the live expressions also follows when only the rows move below the pointer.
                Press("tab-5");
                root.Q<Foldout>("speech").value = true;
                yield return Wait(.3);
                Press("live-JawOpen-pick");
                yield return Wait(.3);
                root.Q<TextField>("live-search").value = "mouth";
                yield return Wait(.3);
                var choices = root.Q<ListView>("live-list");
                var row = choices.Query<Button>(className: "face-choice").ToList().First(b => b.name == "live-choice-mouth_a2");
                Point<PointerOverEvent>(row);
                yield return Wait(.1);
                Assert.AreEqual(100, Weight("mouth_a2"));
                choices.ScrollToItem(55);
                yield return Wait(.3);
                Assert.AreNotEqual("live-choice-mouth_a2", row.name);
                Assert.AreEqual(100, Weight(row.name.Substring("live-choice-".Length)));
                Assert.AreEqual(0, Weight("mouth_a2"));
                // The jelly eyes take shapes from the same list, several at once.
                root.Q<Foldout>("jelly-eyes").value = true;
                yield return Wait(.3);
                var eyes = preview.TrackingFace.Motion.Profile.rebound;
                IEnumerator Take(string shape, string part = "Bigger")
                {
                    Press("jelly-add-" + part);
                    yield return Wait(.3);
                    root.Q<TextField>("live-search").value = shape.Split(' ')[0];
                    yield return Wait(.3);
                    Press("live-choice-" + shape);
                    yield return Wait(.4);
                }
                Assert.False(eyes.bigger.chosen);
                yield return Take("mouth_a2");
                Assert.True(root.Q("jelly-remove-mouth_a2") != null && root.Q("jelly-amount-mouth_a2") == null, "Alone, the strength of the part is enough");
                yield return Take("mouth_a3");
                Assert.NotNull(root.Q("jelly-amount-mouth_a2"));
                Assert.IsNull(root.Q("live-picker"), "Closed after choosing");
                CollectionAssert.AreEqual(new[] { "mouth_a2", "mouth_a3" }, preview.TrackingFace.Rig.Map.Rebounders(ReboundPart.Bigger).Select(r => r.Left.Name));
                var map = preview.TrackingFace.Rig.Map;
                root.Q<Slider>("jelly-amount-mouth_a3").value = 40;
                yield return Wait(.3);
                Assert.AreEqual(.4f, eyes.bigger.shapes[1].amount, .001f);
                Assert.AreSame(map, preview.TrackingFace.Rig.Map, "Dragging binds nothing again");
                Press("jelly-remove-mouth_a2");
                yield return Wait(.4);
                Assert.AreEqual(.4f, eyes.bigger.shapes.Single().amount, .001f);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("reset-EyeRebound").style.display.value);
                // Two meshes with the same name can be told apart.
                yield return Take("mouth_f9 (Face)");
                yield return Take("mouth_f9 (Lashes)");
                Assert.AreEqual(3, eyes.bigger.shapes.Length);
                Assert.True(root.Q("jelly-amount-mouth_f9 (Face)") != null && root.Q("jelly-amount-mouth_f9 (Lashes)") != null);
                // As many as fit. Taking one out makes room again.
                foreach (var i in new[] { 4, 5, 6, 7, 8 }) yield return Take("mouth_a" + i);
                Assert.AreEqual(ReboundShapes.MaxShapes, eyes.bigger.shapes.Length);
                Assert.False(root.Q("jelly-add-Bigger").enabledSelf);
                StringAssert.Contains("8", root.Q<Label>("jelly-state-Bigger").text);
                Press("jelly-remove-mouth_a8");
                yield return Wait(.4);
                Assert.True(root.Q("jelly-add-Bigger").enabledSelf);
                Press("jelly-add-Bigger");
                yield return Wait(.3);
                Press("live-choice-auto");
                yield return Wait(.4);
                Assert.False(eyes.bigger.chosen);
                // The iris of wide eyes works the same, and is reset with the other live expressions.
                var profile = preview.TrackingFace.Motion.Profile;
                root.Q<Foldout>("live-expressions").value = true;
                yield return Wait(.3);
                yield return Take("mouth_a2", "Wide");
                Assert.AreEqual(("mouth_a2", .7f), (preview.TrackingFace.Rig.Map.Rebounders(ReboundPart.Wide).Single().Left.Name, profile.wideShapes.shapes.Single().amount));
                root.Q("jelly-Wide").Q<Slider>("jelly-amount-mouth_a2").value = 40;
                yield return Wait(.3);
                Assert.AreEqual(.4f, profile.wideShapes.shapes.Single().amount, .001f);
                root.Q<Toggle>("live-iris").value = false;
                yield return Wait(.3);
                Assert.AreEqual(DisplayStyle.None, root.Q("jelly-Wide").parent.style.display.value);
                Press("live-reset");
                yield return Wait(.3);
                Press("question-yes");
                yield return Wait(.4);
                Assert.True(profile.wideIris && !profile.wideShapes.chosen);
                Assert.IsEmpty(preview.TrackingFace.Rig.Map.Rebounders(ReboundPart.Wide));
                Press("tab-0");
                yield return Wait(.1);
            }
            finally
            {
                if (window) window.Close();
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(avatar);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(twin);
                AvatarPreview.OpenPrefab = original;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
#endif
