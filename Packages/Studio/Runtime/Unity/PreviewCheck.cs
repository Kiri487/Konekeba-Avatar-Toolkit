using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Studio.Validation
{
    static class PreviewCheck
    {
        // Fills the height, so arms held out to the side may be cut off.
        public static byte[] Picture(Renderer[] renderers, Bounds bounds, Vector3 front) =>
            renderers.Length == 0 ? null : Isolate(renderers, bounds, front, camera => Take(camera, 144, 192, bounds.extents.y * 1.04f));

        // A square around the head, with room for hair and ears.
        public static byte[] Portrait(Renderer[] renderers, Bounds bounds, Bounds head, Vector3 front) =>
            renderers.Length == 0 ? null : Isolate(renderers, bounds, front, camera =>
            {
                float size = Mathf.Max(head.extents.y, Mathf.Max(head.extents.x, head.extents.z)) * 1.5f;
                camera.transform.position = head.center + Vector3.up * (size * .08f) + front * (bounds.extents.magnitude + 2);
                return Take(camera, 192, 192, size);
            });

        // Only the face, straight from the front.
        public static byte[] Face(Renderer[] renderers, Bounds bounds, FaceView view, Vector3 front) =>
            renderers.Length == 0 ? null : Isolate(renderers, bounds, front, camera =>
                Take(camera, 192, 192, view.Place(camera.transform, bounds.extents.magnitude + 2)));

        // Something by itself, as it was made, straight from its front.
        public static byte[] Thing(GameObject asset)
        {
            var host = new GameObject("Prop picture");
            try
            {
                var nodes = new Dictionary<Transform, Transform>();
                Transform Copy(Transform source, Transform parent)
                {
                    var node = new GameObject(source.name).transform;
                    node.gameObject.SetActive(source == asset.transform || source.gameObject.activeSelf);
                    node.SetParent(parent, false);
                    node.localPosition = source.localPosition;
                    node.localRotation = source.localRotation;
                    node.localScale = source.localScale;
                    nodes.Add(source, node);
                    foreach (Transform child in source) Copy(child, node);
                    return node;
                }
                Copy(asset.transform, host.transform);
                PrefabAdapter.CopyRenderers(nodes);
                var drawn = host.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
                if (drawn.Length == 0) return null;
                var bounds = drawn[0].bounds;
                foreach (var renderer in drawn) bounds.Encapsulate(renderer.bounds);
                return Isolate(drawn, bounds, Vector3.forward, camera =>
                    Take(camera, 192, 192, Mathf.Max(bounds.extents.x, bounds.extents.y, .001f) * 1.1f));
            }
            finally
            {
                // Gone at the end of the frame, and out of the stream until then.
                host.SetActive(false);
                Object.Destroy(host);
            }
        }

        // Where the head is. The face says it best, since hair, hats and ears differ too much.
        public static Bounds HeadArea(Animator animator, Vector3 eyes, float height)
        {
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            Bounds? area = null;
            var baked = new Mesh();
            try
            {
                foreach (var skin in animator.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    var mesh = skin.sharedMesh;
                    if (!skin.enabled || !mesh || !mesh.isReadable || !ShapeNames.Face(mesh)) continue;
                    var bones = skin.bones;
                    var weights = mesh.boneWeights;
                    if (weights.Length != mesh.vertexCount) continue;
                    var moves = bones.Select(b => b && b.IsChildOf(head)).ToArray();
                    skin.BakeMesh(baked, true);
                    var vertices = baked.vertices;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        // The face may be one mesh with the whole body.
                        if (weights[i].weight0 < .5f || !moves[weights[i].boneIndex0]) continue;
                        var point = skin.transform.localToWorldMatrix.MultiplyPoint3x4(vertices[i]);
                        var next = area ?? new Bounds(point, Vector3.zero);
                        next.Encapsulate(point);
                        area = next;
                    }
                }
            }
            finally { Object.Destroy(baked); }
            // Unusual models still get a picture around the eyes.
            return area is Bounds found && found.size.y > height * .02f ? found :
                new Bounds(eyes, Vector3.one * Mathf.Max(height * .16f, Vector3.Distance(eyes, head.position) * 3));
        }

        static byte[] Take(Camera camera, int width, int height, float size)
        {
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Default, 4);
            var read = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = rt;
                camera.backgroundColor = new Color(.23f, .26f, .30f);
                camera.orthographicSize = size;
                camera.Render();
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                return read.EncodeToPNG();
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(read);
            }
        }

        // Validate a candidate before releasing the previous instance. Nothing goes to disk.
        public static void Validate(Renderer[] renderers, Bounds bounds, Vector3 front) =>
            Isolate(renderers, bounds, front, camera =>
            {
                RenderTexture rt = null;
                Texture2D read = null;
                try
                {
                    rt = RenderTexture.GetTemporary(96, 96, 24, RenderTextureFormat.ARGB32);
                    read = new Texture2D(96, 96, TextureFormat.RGBA32, false);
                    camera.targetTexture = rt;
                    camera.Render();
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, 96, 96), 0, 0);
                    if (!read.GetPixels32().Any(c => c.a != 0 || c.r != 0 || c.g != 0 || c.b != 0))
                        throw new InvalidDataException("Empty preview frame");
                    return true;
                }
                finally
                {
                    camera.targetTexture = null;
                    RenderTexture.active = null;
                    if (rt) RenderTexture.ReleaseTemporary(rt);
                    if (read) Object.Destroy(read);
                }
            });

        // A camera that sees only these renderers. Layers and the active texture are restored.
        static T Isolate<T>(Renderer[] renderers, Bounds bounds, Vector3 front, Func<Camera, T> use)
        {
            var nodes = renderers.Select(r => r.gameObject).Distinct().ToArray();
            var layers = nodes.Select(n => n.layer).ToArray();
            var occupied = Object.FindObjectsOfType<Renderer>().Select(x => x.gameObject.layer).Distinct().ToArray();
            int layer = Enumerable.Range(8, 24).FirstOrDefault(i => !occupied.Contains(i));
            if (layer == 0) throw new InvalidDataException("No free preview layer");
            var old = RenderTexture.active;
            var host = new GameObject("Candidate check");
            try
            {
                var camera = host.AddComponent<Camera>();
                camera.enabled = false;
                foreach (var node in nodes) node.layer = layer;
                camera.cullingMask = 1 << layer;
                camera.transform.SetPositionAndRotation(bounds.center + front * (bounds.extents.magnitude + 2),
                    Quaternion.LookRotation(-front));
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.orthographic = true;
                camera.orthographicSize = bounds.extents.magnitude;
                return use(camera);
            }
            finally
            {
                RenderTexture.active = old;
                Object.Destroy(host);
                for (int i = 0; i < nodes.Length; i++)
                    if (nodes[i]) nodes[i].layer = layers[i];
            }
        }
    }
}
