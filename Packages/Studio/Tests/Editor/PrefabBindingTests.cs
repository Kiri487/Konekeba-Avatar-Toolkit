using NUnit.Framework;
using Studio.Validation;
using UnityEngine;

namespace Studio.Tests
{
    public class PrefabBindingTests
    {
        GameObject root;
        Mesh mesh;

        [SetUp]
        public void Setup()
        {
            root = new GameObject("synthetic");
            mesh = new Mesh { vertices = new[] { Vector3.zero } };
            foreach (var name in new[] { "Smile", "eye_close_right", "eye_close_left" })
                mesh.AddBlendShapeFrame(name, 100, new[] { Vector3.up }, null, null);
        }

        SkinnedMeshRenderer Add(string name)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(root.transform);
            var skin = obj.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            skin.SetBlendShapeWeight(0, 47);
            skin.SetBlendShapeWeight(2, 30);
            return skin;
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void SameNamesOnTwoMeshesCloseTogetherUntilOneIsChosen()
        {
            var x = Add("First");
            var y = Add("Second");
            var shapes = ExpressionBinding.Scan(root.transform);
            var together = ExpressionBinding.Map(shapes, null);
            together.Apply(1, 0);
            Assert.AreEqual(100, y.GetBlendShapeWeight(2));
            together.Apply(0, 0);
            var eyes = ExpressionBinding.Map(shapes, new[] { "First | eye_close_left", "First | eye_close_right", "" });
            eyes.Apply(.5f, 0);
            Assert.AreEqual(65, x.GetBlendShapeWeight(2));
            Assert.AreEqual(30, y.GetBlendShapeWeight(2));
            eyes.Apply(0, 1);
            Assert.AreEqual(100, x.GetBlendShapeWeight(1));
            Assert.AreEqual(30, x.GetBlendShapeWeight(2));
            Assert.AreEqual(47, x.GetBlendShapeWeight(0));
            Assert.False(ExpressionBinding.Map(shapes, new[] {"Missing | eye_close_left"}).HasLeft);
        }

        [Test]
        public void ControllerCurvesCannotOwnBlinkOrJoints()
        {
            Add("Face");
            var eyes = ExpressionBinding.Map(ExpressionBinding.Scan(root.transform), null);
            var clip = new AnimationClip();
            try
            {
                var line = AnimationCurve.Linear(0, 0, 1, 100);
                clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile", line);
                Assert.True(PreviewAnimation.SafeClip(clip, eyes));
                clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.eye_close_left", line);
                Assert.False(PreviewAnimation.SafeClip(clip, eyes));
                clip.ClearCurves();
                clip.SetCurve("Hand", typeof(Transform), "localPosition.x", line);
                Assert.False(PreviewAnimation.SafeClip(clip, eyes));
            }
            finally { Object.DestroyImmediate(clip); }
        }

        [Test]
        public void InvalidSourceRejectedAndReleaseIsIdempotent()
        {
            Assert.Throws<System.IO.InvalidDataException>(() => PrefabAdapter.Create(root));
            int releases = 0;
            var binding = new AvatarBinding(root, null, null, () => releases++);
            binding.Dispose();
            binding.Dispose();
            Assert.AreEqual(1, releases);
        }
    }
}
