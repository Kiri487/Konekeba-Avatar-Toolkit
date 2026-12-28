using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class FaceViewTests
    {
        [Test]
        public void TheViewStaysInFrontOfATurnedHead()
        {
            var root = new GameObject("Face view");
            var camera = new GameObject("Camera").transform;
            Mesh mesh = null;
            try
            {
                var head = new GameObject("Head").transform;
                head.SetParent(root.transform, false);
                head.position = new Vector3(0, 1.4f, 0);
                // The first four points are the face, the others hair far above it.
                var points = new[] { new Vector3(-.05f, 0, .1f), new Vector3(.05f, 0, .1f), new Vector3(-.05f, .1f, .1f), new Vector3(.05f, .1f, .1f),
                    new Vector3(-.3f, .5f, 0), new Vector3(.3f, .5f, 0), new Vector3(0, .6f, 0) };
                mesh = new Mesh { vertices = points, triangles = new[] { 0, 1, 2, 1, 3, 2, 4, 5, 6 } };
                var moves = new Vector3[points.Length];
                for (int i = 0; i < 4; i++) moves[i] = Vector3.down * .01f;
                // A soft edge does not count.
                moves[4] = Vector3.down * .001f;
                foreach (var name in new[] { "eyeBlinkLeft", "eyeBlinkRight", "jawOpen" }) mesh.AddBlendShapeFrame(name, 100, moves, null, null);
                var skin = new GameObject("Face").AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(head, false);
                skin.sharedMesh = mesh;
                var shapes = new BodyShapes(new ModelParts(root.transform));
                var found = ExpressionBinding.Scan(root.transform);
                shapes.ApplyFace(new List<ShapeState>(),
                    new FaceMap(found, ExpressionBinding.Map(found, null), new FaceProfile(), false, false, false));
                var area = new Bounds(head.position + Vector3.up * .05f, Vector3.one * .3f);
                var view = FaceView.Find(head, Vector3.forward, shapes, area);
                float size = view.Place(camera, 2);
                Assert.That(size, Is.InRange(.05f, .07f), "Only what moves with the face");
                Assert.Less(Vector3.Distance(new Vector3(0, 1.45f, 2.1f), camera.position), .001f);
                Assert.Less(Vector3.Angle(Vector3.back, camera.forward), .1f);

                head.rotation = Quaternion.Euler(20, 50, 10);
                view.Place(camera, 2);
                Assert.Less(Vector3.Angle(-head.forward, camera.forward), .1f);
                Assert.Less(Vector3.Angle(head.up, camera.up), .1f);
                Assert.Less(Vector3.Distance(head.TransformPoint(new Vector3(0, .05f, 2.1f)), camera.position), .001f);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
