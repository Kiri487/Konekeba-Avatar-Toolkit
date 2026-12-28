using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Studio.Validation
{
    // Outlines one part in the Game View only. The commands belong to that camera, so OBS never sees them.
    sealed class PartMarker : IDisposable
    {
        // After the outfit fade, which would cover the lines.
        const CameraEvent When = CameraEvent.BeforeImageEffects;
        const int Directions = 12;
        static readonly int Shift = Shader.PropertyToID("_Shift");
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly Dictionary<(Mesh, int), int[]> areas = new Dictionary<(Mesh, int), int[]>();
        readonly Camera camera;
        readonly CommandBuffer commands = new CommandBuffer { name = "Part outline" };
        readonly Material material;

        public PartMarker(Camera camera)
        {
            this.camera = camera;
            var shader = Shader.Find("Hidden/Konekeba/PartOutline");
            if (!shader || !shader.isSupported) return;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            camera.AddCommandBuffer(When, commands);
        }

        // An object, what a material covers, or what a slider moves.
        public void Draw(object marked)
        {
            commands.Clear();
            if (marked == null || !material) return;
            var shapes = new List<(Mesh mesh, Matrix4x4 place, int submesh)>();
            int baked = 0;
            if (marked is ModelPart part)
                foreach (var renderer in part.Renderers) Take(renderer);
            else if (marked is MaterialSlot slot)
                foreach (var places in slot.Places.Where(p => p.renderer && p.renderer.enabled && p.renderer.gameObject.activeInHierarchy)
                    .GroupBy(p => p.renderer)) Take(places.Key, places.Select(p => p.index).ToArray());
            else if (marked is BodyShape shape)
                foreach (var (skin, index) in shape.Targets) TakeShape(shape, skin, index);
            // The whole area is marked before any line is drawn, so lines never cross the part itself.
            Add(0);
            for (int i = 0; i < Directions; i++)
            {
                float angle = i * 2 * Mathf.PI / Directions;
                commands.SetGlobalVector(Shift, new Vector4(Mathf.Cos(angle), Mathf.Sin(angle)));
                Add(1);
            }

            void Add(int pass)
            {
                foreach (var (mesh, place, submesh) in shapes) commands.DrawMesh(mesh, place, material, submesh, pass);
            }

            Mesh Bake(SkinnedMeshRenderer skin)
            {
                if (meshes.Count <= baked) meshes.Add(new Mesh { hideFlags = HideFlags.HideAndDontSave });
                var mesh = meshes[baked++];
                skin.BakeMesh(mesh, true);
                return mesh;
            }

            void Take(Renderer renderer, int[] only = null)
            {
                if (!renderer) return;
                var mesh = renderer is SkinnedMeshRenderer skin ? Bake(skin) : renderer.GetComponent<MeshFilter>().sharedMesh;
                if (!mesh) return;
                // Unity draws materials beyond the last submesh on that one again.
                var chosen = only?.Select(i => Mathf.Min(i, mesh.subMeshCount - 1)).Distinct() ?? Enumerable.Range(0, mesh.subMeshCount);
                foreach (int s in chosen) shapes.Add((mesh, renderer.transform.localToWorldMatrix, s));
            }

            void TakeShape(BodyShape shape, SkinnedMeshRenderer skin, int index)
            {
                if (!skin) return;
                if (!areas.TryGetValue((skin.sharedMesh, index), out var area))
                    areas.Add((skin.sharedMesh, index), area = BodyShapes.Area(skin.sharedMesh, index));
                if (area.Length == 0) return;
                // What is already shrunk is shown where it was, as there is little left to see.
                float now = skin.GetBlendShapeWeight(index);
                if (shape.Kind == ShapeKind.Shrink) skin.SetBlendShapeWeight(index, 0);
                var mesh = Bake(skin);
                if (shape.Kind == ShapeKind.Shrink) skin.SetBlendShapeWeight(index, now);
                mesh.subMeshCount = 1;
                mesh.SetTriangles(area, 0);
                shapes.Add((mesh, skin.transform.localToWorldMatrix, 0));
            }
        }

        public void Dispose()
        {
            if (camera) camera.RemoveCommandBuffer(When, commands);
            commands.Release();
            foreach (var mesh in meshes) UnityEngine.Object.Destroy(mesh);
            meshes.Clear();
            if (material) UnityEngine.Object.Destroy(material);
        }
    }
}
