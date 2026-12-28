using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Studio.Validation
{
    // A camera place straight in front of the eyes, brows and mouth. It turns with the head, so tracking and idle
    // motion do not show in a picture. Hair, hats and ears do not count, since they would make the face small.
    public sealed class FaceView
    {
        readonly Transform head;
        // Seen from the head.
        readonly Vector3 center, front, up;
        readonly float size;

        FaceView(Transform head, Vector3 center, Vector3 front, float size)
        {
            this.head = head;
            this.center = head.InverseTransformPoint(center);
            this.front = head.InverseTransformDirection(front);
            up = head.InverseTransformDirection(Vector3.up);
            this.size = size;
        }

        // To be called while the head still looks to the front.
        public static FaceView Find(Transform head, Vector3 front, BodyShapes shapes, Bounds headArea)
        {
            var turn = Quaternion.Inverse(Quaternion.LookRotation(front, Vector3.up));
            Bounds? moved = null;
            var baked = new Mesh();
            try
            {
                // What tracking moves is the face, whatever the author called it.
                foreach (var group in shapes.Face.Where(s => s.Driven).SelectMany(s => s.Targets).GroupBy(t => t.skin))
                {
                    var mesh = group.Key ? group.Key.sharedMesh : null;
                    if (!mesh || !mesh.isReadable) continue;
                    group.Key.BakeMesh(baked, true);
                    var points = baked.vertices;
                    var matrix = group.Key.transform.localToWorldMatrix;
                    var moves = new Vector3[mesh.vertexCount];
                    var used = new HashSet<int>();
                    foreach (var (_, index) in group)
                    {
                        mesh.GetBlendShapeFrameVertices(index, mesh.GetBlendShapeFrameCount(index) - 1, moves, null, null);
                        // The soft edge of a shape reaches far over the cheeks.
                        float least = moves.Max(m => m.sqrMagnitude) * .1f;
                        for (int i = 0; i < moves.Length; i++)
                            if (least > 0 && moves[i].sqrMagnitude > least) used.Add(i);
                    }
                    foreach (int i in used)
                    {
                        var point = turn * matrix.MultiplyPoint3x4(points[i]);
                        var next = moved ?? new Bounds(point, Vector3.zero);
                        next.Encapsulate(point);
                        moved = next;
                    }
                }
            }
            finally { Object.Destroy(baked); }
            float whole = Mathf.Max(headArea.extents.x, Mathf.Max(headArea.extents.y, headArea.extents.z));
            if (moved is Bounds area)
            {
                float size = Mathf.Max(area.extents.x, area.extents.y) * 1.15f;
                // Anything else would be a stray point or a shape that moves more than the face.
                if (size > whole * .2f && size < whole * 1.2f)
                    return new FaceView(head, Quaternion.Inverse(turn) * area.center, front, size);
            }
            return new FaceView(head, headArea.center, front, whole);
        }

        // Returns half of the visible height.
        public float Place(Transform camera, float distance)
        {
            var forward = head.TransformDirection(front);
            camera.SetPositionAndRotation(head.TransformPoint(center) + forward * distance,
                Quaternion.LookRotation(-forward, head.TransformDirection(up)));
            return size;
        }
    }
}
