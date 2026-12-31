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
        public IEnumerator PicturesShowWhatWasDecidedOnWhateverTheModelIsDoing()
        {
            var originals = (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenMaterial, AvatarPreview.LoadHair);
            var dir = Path.Combine(Path.GetTempPath(), "StudioPictures-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic body");
            var host = new GameObject("Pictures");
            host.SetActive(false);
            // Without VRM the test scene is dark, and every color would look black.
            var light = new GameObject("Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(35, 155, 0);
            var avatar = AvatarPreviewTests.Skeleton(source, true, fullHands: true);
            var made = new List<UnityEngine.Object>();
            EditorWindow window = null;
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                Material white = null;
                // Something on every limb, so that any pose can be seen.
                foreach (var bone in source.GetComponentsInChildren<Transform>().Where(t => t.name.EndsWith("Hand") || t.name.EndsWith("Leg") || t.name == "Head").ToArray())
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = "Cube " + bone.name;
                    cube.transform.SetParent(bone, false);
                    cube.transform.localScale = Vector3.one * .1f;
                    white = cube.GetComponent<Renderer>().sharedMaterial;
                }
                var mesh = new Mesh { vertices = new[] { new Vector3(-.1f, 0, .1f), new Vector3(0, .15f, .1f), new Vector3(.1f, 0, .1f) }, triangles = new[] { 0, 1, 2, 0, 2, 1 } };
                made.Add(mesh);
                foreach (var name in new[] { "eyeBlinkLeft", "eyeBlinkRight", "mouthSmile", "vrc.v_aa" }) mesh.AddBlendShapeFrame(name, 100, new[] { Vector3.zero, Vector3.up * .1f, Vector3.zero }, null, null);
                var face = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                face.transform.SetParent(source.GetComponentsInChildren<Transform>().Single(t => t.name == "Head"), false);
                face.sharedMesh = mesh;
                face.sharedMaterial = white;
                var red = new Material(white) { name = "Red", color = Color.red };
                var blue = new Material(white) { name = "Blue", color = Color.blue };
                made.AddRange(new[] { red, blue });
                string guid = Guid.NewGuid().ToString("N"), redId = Guid.NewGuid().ToString("N") + ":2100000", blueId = Guid.NewGuid().ToString("N") + ":2100000";
                AvatarPreview.OpenModel = g => PrefabAdapter.Create(source, guid: g);
                AvatarPreview.OpenPrefab = () => PrefabAdapter.Create(source, guid: guid);
                AvatarPreview.OpenMaterial = key => key == redId ? red : key == blueId ? blue : null;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Wait(.3);
                Assert.IsNull(preview.FailedReason);
                var one = preview.WornOutfit;
                var two = preview.CopyOutfit(preview.WornCharacter, one);
                MaterialSlot Slot() => preview.Materials.Items[0];
                Vector3[] Pose() => preview.Hands.Left.Hand.GetComponentInParent<Animator>().GetComponentsInChildren<Transform>().Select(t => t.position).ToArray();
                byte[] plain = preview.Picture(one), portrait = preview.Portrait(preview.WornCharacter);
                Assert.NotNull(plain);

                // Trying colors takes none, however long it rests in between.
                int taken = preview.PictureVersion;
                Assert.True(preview.SetMaterial(Slot(), null, redId));
                yield return Wait(.8);
                Assert.True(preview.SetMaterial(Slot(), null, blueId));
                yield return Wait(.8);
                Assert.AreEqual(taken, preview.PictureVersion);
                CollectionAssert.AreEqual(plain, preview.Picture(one));
                // Sitting, with closed eyes and an open mouth, and back at the first color.
                preview.SetStance(Stance.SitUpright);
                yield return Wait(.3);
                Assert.True(preview.ResetMaterial(Slot(), null, MaterialAspect.Material));
                var lids = preview.TrackingFace.Rig.Shapes.Where(s => s.Name.StartsWith("eyeBlink") || s.Name == "vrc.v_aa").ToArray();
                foreach (var lid in lids) lid.Renderer.SetBlendShapeWeight(lid.Index, 80);
                preview.FinishLook();
                yield return null;
                yield return null;
                Assert.AreEqual(taken + 1, preview.PictureVersion);
                var mouth = lids.Single(s => s.Name == "vrc.v_aa");
                Assert.AreEqual(80, mouth.Renderer.GetBlendShapeWeight(mouth.Index), "The live mouth stays open");
                CollectionAssert.AreEqual(plain, preview.Picture(one), "As if it had just been loaded");
                CollectionAssert.AreEqual(portrait, preview.Portrait(preview.WornCharacter));
                yield return Wait(.8);
                preview.SetBreathing(0, 0);
                yield return Wait(.3);
                var pose = Pose();
                Assert.True(preview.SetMaterial(Slot(), null, redId));
                preview.FinishLook();
                yield return null;
                yield return null;
                Assert.AreEqual(taken + 2, preview.PictureVersion);
                Assert.Less(Pose().Zip(pose, Vector3.Distance).Max(), .002f, "The model itself stays as it was");
                var colored = preview.Picture(one);
                CollectionAssert.AreNotEqual(plain, colored);
                preview.FinishLook();
                yield return Wait(.2);
                Assert.AreEqual(taken + 2, preview.PictureVersion, "Nothing changed");

                // Another outfit ends it as well, and so does another page.
                Assert.True(preview.SetMaterial(Slot(), null, blueId));
                preview.Wear(preview.WornCharacter, two);
                yield return Wait(.2);
                CollectionAssert.AreNotEqual(colored, preview.Picture(one));
                window = (EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                yield return Wait(.5);
                void Press(string id)
                {
                    var button = window.rootVisualElement.Q<Button>(id);
                    Assert.True(button != null && button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                Press("tab-4");
                yield return Wait(.3);
                taken = preview.PictureVersion;
                Assert.True(preview.SetMaterial(Slot(), null, redId));
                yield return Wait(.7);
                Assert.AreEqual(taken, preview.PictureVersion);
                Press("tab-0");
                yield return Wait(.2);
                Assert.AreEqual(taken + 1, preview.PictureVersion);

                // A new expression has one at once. A change that was never finished gets its picture with the next load.
                var smile = preview.AddExpression("Smile");
                yield return Wait(.1);
                var empty = preview.Picture(smile);
                Assert.NotNull(empty);
                preview.Edit(smile, x => x.shapes.Add(new ShapeState { key = "mouthSmile", value = 100 }));
                yield return Wait(.8);
                CollectionAssert.AreEqual(empty, preview.Picture(smile));
                preview.ReloadModel();
                yield return Wait(.5);
                Assert.IsNull(preview.FailedReason);
                CollectionAssert.AreNotEqual(empty, preview.Picture(smile));
            }
            finally
            {
                if (window) window.Close();
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(light.gameObject);
                UnityEngine.Object.DestroyImmediate(avatar);
                foreach (var item in made) UnityEngine.Object.DestroyImmediate(item);
                (AvatarPreview.OpenPrefab, AvatarPreview.OpenModel, AvatarPreview.OpenMaterial, AvatarPreview.LoadHair) = originals;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
#endif
    }
}
