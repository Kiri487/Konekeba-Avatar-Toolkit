using NUnit.Framework;
using UnityEngine;
using VRM;

namespace Studio.Validation.Tests
{
    public class BlinkTests
    {
        [Test]
        public void MoodsThatMoveShapesBecomeExpressions()
        {
            var root = new GameObject();
            var mesh = new Mesh { vertices = new[] {Vector3.zero} };
            var clips = new BlendShapeClip[3];
            try
            {
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                foreach (var name in new[] { "smile", "cheek" }) mesh.AddBlendShapeFrame(name, 100, new[] {Vector3.up}, null, null);
                renderer.sharedMesh = mesh;
                var presets = new[] {BlendShapePreset.Joy, BlendShapePreset.Angry, BlendShapePreset.A};
                for (int i = 0; i < 3; i++)
                {
                    clips[i] = ScriptableObject.CreateInstance<BlendShapeClip>();
                    clips[i].Preset = presets[i];
                    clips[i].Values = new[] { new BlendShapeBinding { Index = 0, Weight = 100 }, new BlendShapeBinding { Index = 1, Weight = 40 },
                        new BlendShapeBinding { Index = 9, Weight = 40 } };
                }
                clips[1].Values = new BlendShapeBinding[0];
                var faces = VrmBlink.Faces(root.transform, clips);
                Assert.AreEqual(1, faces.Length, "Neither an empty mood nor a vowel");
                CollectionAssert.AreEqual(new[] { "smile", "cheek" }, System.Linq.Enumerable.Select(faces[0].shapes, s => s.key));
                Assert.AreEqual(40, faces[0].shapes[1].value);
                Assert.AreEqual(0, VrmBlink.Faces(root.transform, new BlendShapeClip[0]).Length);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
                foreach (var clip in clips) Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void BaselineAndMissingPresets()
        {
            var root = new GameObject();
            var mesh = new Mesh { vertices = new[] {Vector3.zero} };
            var clips = new BlendShapeClip[3];
            try
            {
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                var presets = new[] {BlendShapePreset.Blink_L, BlendShapePreset.Blink_R, BlendShapePreset.Blink};
                for (int i = 0; i < 3; i++)
                {
                    mesh.AddBlendShapeFrame("shape" + i, 100, new[] {Vector3.up}, null, null);
                    var clip = clips[i] = ScriptableObject.CreateInstance<BlendShapeClip>();
                    clip.Preset = presets[i];
                    clip.Values = new[] { new BlendShapeBinding { Index = i, Weight = 100 } };
                }
                renderer.sharedMesh = mesh;
                renderer.SetBlendShapeWeight(0, 30);
                var blink = VrmBlink.Resolve(root.transform, clips);
                blink.Apply(.5f, 0);
                Assert.AreEqual(65, renderer.GetBlendShapeWeight(0));
                Assert.AreEqual(0, renderer.GetBlendShapeWeight(1));
                blink.Apply(0, 1);
                Assert.AreEqual(100, renderer.GetBlendShapeWeight(1));
                blink.Apply(1, 1);
                Assert.AreEqual(100, renderer.GetBlendShapeWeight(2));
                blink.Apply(0, 0);
                Assert.AreEqual(30, renderer.GetBlendShapeWeight(0));
                Assert.AreEqual(0, renderer.GetBlendShapeWeight(2));
                var missing = VrmBlink.Resolve(root.transform, new[] {clips[2]});
                Assert.False(missing.Separate);
                StringAssert.Contains("Blink_L", missing.Status);
                clips[0].Values = new[] {new BlendShapeBinding {Index = 99, Weight = 100}};
                Assert.False(VrmBlink.Resolve(root.transform, clips).HasLeft);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
                foreach (var clip in clips) Object.DestroyImmediate(clip);
            }
        }
    }
}
