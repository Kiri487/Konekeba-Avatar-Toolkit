using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // All renderer and index references are scoped to one live instance.
    public sealed class ExpressionBinding
    {
        public sealed class Shape
        {
            public readonly SkinnedMeshRenderer Renderer;
            public readonly int Index;
            public readonly string Name, Path;
            public readonly float Initial, Target;
            public string Key => Path + " | " + Name;
            public Shape(SkinnedMeshRenderer renderer, int index, float target, string path = "")
            {
                Renderer = renderer;
                Index = index;
                Name = renderer.sharedMesh.GetBlendShapeName(index);
                Path = path;
                Initial = renderer.GetBlendShapeWeight(index);
                Target = target;
            }
        }

        static readonly string[] Lids = { "eyeBlink", "eyeClose", "eyeClosed", "eyesClosed", "blink", "Fcl_EYE_Close" };
        readonly Shape[] left, right, both;
        internal Shape[] LeftShapes => left;
        internal Shape[] RightShapes => right;
        internal Shape[] BothShapes => both;
        readonly Dictionary<(SkinnedMeshRenderer, int), float> pending = new Dictionary<(SkinnedMeshRenderer, int), float>();
        public bool Separate => HasLeft && HasRight;
        public bool Combined => both.Length > 0;
        public bool HasLeft => left.Length > 0;
        public bool HasRight => right.Length > 0;
        public bool Owns(string name) => left.Concat(right).Concat(both).Any(x => x.Name == name);
        public string Status { get; }

        public ExpressionBinding(Shape[] l, Shape[] r, Shape[] b)
        {
            left = l ?? Array.Empty<Shape>();
            right = r ?? Array.Empty<Shape>();
            both = b ?? Array.Empty<Shape>();
            if (left.Any(x => right.Any(y => x.Renderer == y.Renderer && x.Index == y.Index)))
                left = right = Array.Empty<Shape>();
            Status = Separate && Combined ? "" : "Unavailable: " +
                (!HasLeft ? "Blink_L " : "") + (!HasRight ? "Blink_R " : "") + (!Combined ? "Blink" : "");
        }

        public void Apply(float l, float r)
        {
            void Set(Shape[] group, float value)
            {
                foreach (var s in group)
                    pending[(s.Renderer, s.Index)] = Mathf.Lerp(s.Initial, s.Target, value);
            }
            pending.Clear();
            Set(left, 0);
            Set(right, 0);
            Set(both, 0);
            if (Combined && l == r) Set(both, l);
            else { Set(left, l); Set(right, r); }
            foreach (var pair in pending)
                pair.Key.Item1.SetBlendShapeWeight(pair.Key.Item2, pair.Value);
        }

        public static Shape[] Scan(Transform root)
        {
            var shapes = new List<Shape>();
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = skin.sharedMesh;
                if (!mesh) continue;
                var names = new Stack<string>();
                for (var t = skin.transform; t != root; t = t.parent) names.Push(t.name);
                string path = string.Join("/", names);
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    int n = mesh.GetBlendShapeFrameCount(i);
                    if (n > 0) shapes.Add(new Shape(skin, i, mesh.GetBlendShapeFrameWeight(i, n - 1), path));
                }
            }
            return shapes.ToArray();
        }

        // The same shape on several meshes, such as a face and its lashes, moves together. Two on one mesh are a question for the user.
        internal static bool OnePerMesh(Shape[] shapes) => shapes.Select(s => s.Renderer).Distinct().Count() == shapes.Length &&
            shapes.Select(s => ShapeNames.Sided(s.Name)).Distinct().Count() == 1;

        public static ExpressionBinding Map(Shape[] shapes, string[] overrides)
        {
            ILookup<string, Shape> sided = null;
            Shape[] Find(int side, string[] others, params string[][] priorities)
            {
                var chosen = overrides != null && side < overrides.Length ? overrides[side] : null;
                if (!string.IsNullOrEmpty(chosen))
                {
                    var matches = shapes.Where(s => s.Key == chosen).ToArray();
                    return matches.Length == 1 ? matches : null;
                }
                // After the usual names those of other standards, with the side written in any way.
                foreach (var found in priorities.Select(names => shapes.Where(s => names.Contains(s.Name, StringComparer.OrdinalIgnoreCase)))
                    .Concat(others.Select(name => (sided ??= shapes.ToLookup(s => ShapeNames.Sided(s.Name)))[ShapeNames.Sided(name)])))
                {
                    // Meshes that are switched off only count when there is nothing else.
                    var candidates = found.Where(s => s.Renderer.enabled && s.Renderer.gameObject.activeInHierarchy).DefaultIfEmpty().ToArray();
                    if (candidates[0] == null) candidates = found.ToArray();
                    if (candidates.Length != 0) return OnePerMesh(candidates) ? candidates : null;
                }
                return null;
            }
            return new ExpressionBinding(
                Find(0, Lids.Select(n => n + "Left").Append("ウィンク左").Append("まば左").ToArray(), new[]{"eye_close_left","eyeBlinkLeft","blink_l","blink.left","eye_blink_l"}, new[]{"ウィンク"}),
                Find(1, Lids.Select(n => n + "Right").Append("ウィンク右").Append("まば右").ToArray(), new[]{"eye_close_right","eyeBlinkRight","blink_r","blink.right","eye_blink_r"}, new[]{"ウィンク右"}),
                Find(2, Lids.Append("vrc.blink").ToArray(), new[]{"eye_close","blink","eyes_closed"}, new[]{"まばたき"}));
        }
    }
}
