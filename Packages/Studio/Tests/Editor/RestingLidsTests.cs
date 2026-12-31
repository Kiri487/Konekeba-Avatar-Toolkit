using NUnit.Framework;
using UnityEngine;
using Studio.Validation;
using C = Studio.FaceChannel;

namespace Studio.Tests
{
    public sealed class RestingLidsTests
    {
        GameObject root;
        SkinnedMeshRenderer skin;
        Mesh mesh;
        BodyShapes shapes;
        FaceMap map;
        float[] output;

        // One vertex for each lid, and one for the brows.
        void Shape(string name, float left, float right, float aside = 0) => mesh.AddBlendShapeFrame(name, 100,
            new[] { new Vector3(aside, -left), new Vector3(aside, -right), new Vector3(aside, 0) }, null, null);

        [SetUp] public void Setup()
        {
            root = new GameObject("Synthetic");
            var child = new GameObject("Face");
            child.transform.SetParent(root.transform);
            skin = child.AddComponent<SkinnedMeshRenderer>();
            mesh = new Mesh { vertices = new Vector3[3] };
            Shape("eyeBlinkLeft", 1, 0);
            Shape("eyeBlinkRight", 0, 1);
            Shape("blink", 1, 1);
            Shape("jawOpen", 0, 0, 1);
            Shape("eye_half", .6f, .6f);
            Shape("eye_half_left", .6f, 0);
            Shape("eye_half_right", 0, .6f);
            Shape("eye_single", .6f, .6f);
            Shape("eye_slant", .1f, .1f, 1);
            Shape("eye_round", -.4f, -.4f);
            skin.sharedMesh = mesh;
            var found = ExpressionBinding.Scan(root.transform);
            map = new FaceMap(found, ExpressionBinding.Map(found, null), new FaceProfile(), false, false, false);
            shapes = new BodyShapes(new ModelParts(root.transform));
            output = new float[FaceMotion.Size];
        }

        [TearDown] public void Cleanup()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }

        float Weight(string name) => skin.GetBlendShapeWeight(mesh.GetBlendShapeIndex(name));

        void Rest(string name, float value) => shapes.ApplyFace(new[] { new ShapeState { key = name, value = value } }, map);

        void Blink(float left, float right)
        {
            output[(int)C.EyeBlinkLeft] = left;
            output[(int)C.EyeBlinkRight] = right;
            map.Apply(output);
            shapes.YieldToBlink();
        }

        [Test] public void HalfClosedEyesGiveWayToTheBlinkAndReturn()
        {
            Rest("eye_half", 80);
            Blink(0, 0);
            Assert.AreEqual(80, Weight("eye_half"));
            Blink(.5f, .5f);
            Assert.AreEqual(40, Weight("eye_half"), .01f);
            Blink(1, 1);
            Assert.AreEqual(0, Weight("eye_half"));
            Blink(0, 0);
            Assert.AreEqual(80, Weight("eye_half"));
        }

        [Test] public void HalfClosedEyesGiveWayToAnExpression()
        {
            Rest("eye_half", 80);
            Blink(0, 0);
            shapes.YieldToBlink(1, 1);
            Assert.AreEqual(0, Weight("eye_half"));
            shapes.YieldToBlink();
            Assert.AreEqual(80, Weight("eye_half"));
        }

        [Test] public void AWinkLeavesTheOtherEyeAsItIs()
        {
            Rest("eye_half", 80);
            Blink(1, 0);
            Assert.AreEqual(0, Weight("eye_half") + Weight("eye_half_left"));
            Assert.AreEqual(80, Weight("eye_half_right"));
            // Taking the shape away in the middle of a wink leaves nothing behind.
            Rest("eye_slant", 50);
            shapes.YieldToBlink();
            Assert.AreEqual(0, Weight("eye_half") + Weight("eye_half_left") + Weight("eye_half_right"));
            Assert.AreEqual(50, Weight("eye_slant"));
        }

        [Test] public void OneSideOnlyAnswersToItsOwnEye()
        {
            Rest("eye_half_left", 80);
            Blink(0, 1);
            Assert.AreEqual(80, Weight("eye_half_left"));
            Blink(1, 0);
            Assert.AreEqual(0, Weight("eye_half_left"));
        }

        [Test] public void AShapeWithoutSidesMeetsAWinkInTheMiddle()
        {
            Rest("eye_single", 80);
            Blink(1, 0);
            Assert.AreEqual(40, Weight("eye_single"), .01f);
            Blink(1, 1);
            Assert.AreEqual(0, Weight("eye_single"));
        }

        [TestCase("eye_slant")]
        [TestCase("eye_round")]
        public void OtherEyeShapesStayWhileTheEyesClose(string name)
        {
            Rest(name, 80);
            Blink(1, 1);
            Assert.AreEqual(80, Weight(name));
        }
    }
}
