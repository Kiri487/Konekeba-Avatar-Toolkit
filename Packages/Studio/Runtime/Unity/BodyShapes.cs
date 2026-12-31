using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    [Serializable]
    public sealed class ShapeState
    {
        public string key = "";
        public float value;
    }

    // Shrink shapes hide a part of the body below clothes. Figure shapes change its proportions.
    // Details belong to clothes, hair and other objects, and are named by whoever made them.
    // Face shapes set how a face looks at rest, and belong to the character.
    public enum ShapeKind { None, Shrink, Figure, Detail, Face }

    public sealed class BodyShape
    {
        internal readonly List<(SkinnedMeshRenderer skin, int index)> Targets = new List<(SkinnedMeshRenderer, int)>();
        // Clothes with the same shape.
        internal readonly List<(SkinnedMeshRenderer skin, int index)> Followers = new List<(SkinnedMeshRenderer, int)>();
        // What followers of the model itself have while the shape is at its original value. Added clothes have none.
        internal readonly Dictionary<(SkinnedMeshRenderer skin, int index), float> Own = new Dictionary<(SkinnedMeshRenderer, int), float>();
        internal string Base = "";
        public bool Sided { get; internal set; }
        // The heading above it in the list of its author, if any.
        public string Heading { get; internal set; } = "";
        // Written by expressions on every frame, so it cannot rest at a value of its own.
        public bool Driven { get; internal set; }
        // The object it belongs to.
        public string Part { get; internal set; }
        public string Key { get; internal set; }
        // As the author wrote it, also on screen. Sides stay apart, since clothes may differ on both.
        public string Name { get; internal set; }
        public ShapeKind Kind { get; internal set; }
        public float Original { get; internal set; }
        public float Value { get; internal set; }
        // Without tracking and expressions.
        internal float Rest => Driven ? Original : Value;
        public float Max { get; internal set; }
        // What it had when its switch turned it off, so comparing does not lose a setting.
        public float Used { get; set; }
        // What a switch turns on. Authors often shrink a part only halfway, and more would come out of the clothes.
        public float On => Used > 0 ? Used : Original > 0 ? Original : Max;
    }

    // Finds the shapes of a live model by their names. Expressions are only listed as shapes of the face.
    public sealed partial class BodyShapes
    {
        readonly List<BodyShape> items = new List<BodyShape>();
        public IReadOnlyList<BodyShape> Items => items;
        readonly List<BodyShape> details = new List<BodyShape>();
        // Shapes of everything except the body and the face.
        public IReadOnlyList<BodyShape> Details => details;
        internal bool Has(BodyShape shape) => items.Contains(shape) || details.Contains(shape);

        public BodyShapes(ModelParts parts)
        {
            FindBody(parts, PartGroup.Body);
            // Some models give the body another name. Beside a known body, such objects are clothes.
            if (items.Count == 0) FindBody(parts, PartGroup.Other);
            MergeRepeated();
            foreach (var part in parts.Items) FindFollowers(part);
            foreach (var part in parts.Items) FindDetails(part);
            FindFace(parts);
        }

        void FindBody(ModelParts parts, PartGroup group)
        {
            foreach (var part in parts.Items.Where(p => p.Garment == null && PartGroups.Of(p.Name, out _) == group))
            {
                var own = new Dictionary<string, BodyShape>();
                foreach (var skin in Skins(part))
                {
                    // A mesh with only the body has nothing else to offer. Elsewhere the name must mention the body.
                    bool pure = group == PartGroup.Body && !ShapeNames.Face(skin.sharedMesh);
                    for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                    {
                        // What its author wrote between the shapes stays where it was, above the next one.
                        int next = i;
                        while (next + 1 < skin.sharedMesh.blendShapeCount && ShapeNames.Heading(skin.sharedMesh.GetBlendShapeName(next))) next++;
                        var kind = ShapeNames.KindOf(skin.sharedMesh.GetBlendShapeName(next), pure);
                        if (kind != ShapeKind.None) Add(own, part, skin, i, kind);
                    }
                }
                items.AddRange(own.Values);
            }
        }

        // A body made of several meshes repeats its shapes. They have to move together.
        void MergeRepeated()
        {
            foreach (var same in items.GroupBy(s => (s.Kind, s.Name, s.Original, s.Max)).ToArray())
                foreach (var shape in same.Skip(1))
                {
                    same.First().Targets.AddRange(shape.Targets);
                    items.Remove(shape);
                }
        }

        void FindFollowers(ModelPart part)
        {
            foreach (var skin in Skins(part))
                foreach (var shape in items.Where(s => s.Kind == ShapeKind.Figure &&
                    !items.Exists(o => o.Name == s.Name && o.Targets.Exists(t => t.skin == skin))))
                {
                    int index = skin.sharedMesh.GetBlendShapeIndex(shape.Name);
                    if (index < 0) continue;
                    shape.Followers.Add((skin, index));
                    // The model was made to fit itself. Added clothes have to catch up.
                    if (part.Garment != null) skin.SetBlendShapeWeight(index, shape.Value);
                    else shape.Own[(skin, index)] = skin.GetBlendShapeWeight(index);
                }
        }

        void FindDetails(ModelPart part)
        {
            var own = new Dictionary<string, BodyShape>();
            foreach (var skin in Skins(part).Where(s => !ShapeNames.Face(s.sharedMesh)))
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                {
                    int index = i;
                    var name = skin.sharedMesh.GetBlendShapeName(i);
                    // Those of a body belong to its own lists.
                    if (ShapeNames.Expression(name) ||
                        ShapeNames.Heading(name) && items.Exists(s => s.Targets.Exists(t => t.skin == skin)) ||
                        items.Exists(s => s.Targets.Concat(s.Followers).Contains((skin, index)))) continue;
                    Add(own, part, skin, i, ShapeKind.Detail);
                }
            details.AddRange(own.Values);
        }

        static IEnumerable<SkinnedMeshRenderer> Skins(ModelPart part) => part.Renderers.OfType<SkinnedMeshRenderer>();

        // Meshes of one object share the shapes of the same name.
        static void Add(Dictionary<string, BodyShape> own, ModelPart part, SkinnedMeshRenderer skin, int index, ShapeKind kind)
        {
            var mesh = skin.sharedMesh;
            var name = mesh.GetBlendShapeName(index);
            int frames = mesh.GetBlendShapeFrameCount(index);
            float max = frames > 0 ? mesh.GetBlendShapeFrameWeight(index, frames - 1) : 0;
            // The wardrobe cannot keep more, and one such value would stop everything else from being saved.
            max = Mathf.Min(max, Wardrobe.MaxShape);
            if (!(max > 0) || part.Key.Length + 1 + name.Length > Wardrobe.MaxKey) return;
            if (!own.TryGetValue(name, out var shape))
            {
                own.Add(name, shape = new BodyShape { Key = part.Key + ":" + name, Name = name, Part = part.Key,
                    Kind = kind, Max = max });
                shape.Original = shape.Value = Mathf.Clamp(skin.GetBlendShapeWeight(index), 0, max);
                shape.Base = ShapeNames.Bare(name, out bool sided);
                shape.Sided = sided;
            }
            shape.Targets.Add((skin, index));
        }

        // The triangles a shape clearly moves. Most shapes of a body also move everything else by a hair.
        public static int[] Area(Mesh mesh, int index)
        {
            if (!mesh.isReadable) return Array.Empty<int>();
            var moves = new Vector3[mesh.vertexCount];
            mesh.GetBlendShapeFrameVertices(index, mesh.GetBlendShapeFrameCount(index) - 1, moves, null, null);
            float most = moves.Length > 0 ? moves.Max(m => m.magnitude) : 0;
            if (most == 0) return Array.Empty<int>();
            var moved = moves.Select(m => m.magnitude > most * .1f).ToArray();
            var area = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                var corners = mesh.GetTriangles(s);
                for (int i = 0; i < corners.Length; i += 3)
                    if (moved[corners[i]] || moved[corners[i + 1]] || moved[corners[i + 2]])
                        area.AddRange(new[] { corners[i], corners[i + 1], corners[i + 2] });
            }
            return area.ToArray();
        }

        // Anything not listed returns to its original value.
        public void Apply(IEnumerable<ShapeState> changes)
        {
            var wanted = changes.ToDictionary(c => c.key, c => c.value);
            foreach (var shape in items.Concat(details))
            {
                shape.Used = 0;
                Set(shape, wanted.TryGetValue(shape.Key, out float value) ? value : shape.Original);
            }
        }

        internal void Set(BodyShape shape, float value)
        {
            value = Mathf.Clamp(value, 0, shape.Max);
            if (value == shape.Value) return;
            if (shape.Kind == ShapeKind.Face && shape.Value > 0 != value > 0) lids = null;
            shape.Value = value;
            Write(shape);
        }

        static void Write(BodyShape shape) => Write(shape, shape.Value);

        static void Write(BodyShape shape, float weight)
        {
            if (!shape.Driven) Force(shape, weight);
        }

        // Also writes shapes that tracking uses. Only for expressions, which come after it.
        internal static void Force(BodyShape shape, float weight)
        {
            foreach (var target in shape.Targets.Concat(shape.Followers))
                if (target.skin) target.skin.SetBlendShapeWeight(target.index,
                    weight == shape.Original && shape.Own.TryGetValue(target, out float own) ? own : weight);
        }
    }

    public partial class AvatarPreview
    {
        double shapesDue;

        // Body shapes of the model that is worn. Null for models outside the wardrobe.
        public BodyShapes Shapes { get; private set; }

        public void SetShape(BodyShape shape, float value)
        {
            if (shape?.Kind == ShapeKind.Face) { SetFace(shape, value); return; }
            if (reload || worn.Outfit == null || Shapes?.Has(shape) != true || float.IsNaN(value)) return;
            float before = shape.Value;
            // Otherwise the end of a preview would bring back the old value.
            UncoverShapes();
            Shapes.Set(shape, value);
            if (shape.Value == before) return;
            var changes = worn.Outfit.shapes;
            changes.RemoveAll(c => c.key == shape.Key);
            // Only differences are kept, so later edits of the Prefab still come through.
            if (shape.Value != shape.Original) changes.Add(new ShapeState { key = shape.Key, value = shape.Value });
            ShapesLater();
        }

        void ShapesLater()
        {
            PictureLater();
            SaveLater();
        }

        void SaveLater()
        {
            shapesDue = Time.unscaledTimeAsDouble + .5;
        }

        public void ResetShapes(IEnumerable<BodyShape> shapes)
        {
            foreach (var shape in shapes)
            {
                SetShape(shape, shape.Original);
                shape.Used = 0;
            }
        }

        // Written once a slider rests, not on every step.
        void SaveShapes(bool now = false)
        {
            if (shapesDue == 0 || (!now && Time.unscaledTimeAsDouble < shapesDue)) return;
            shapesDue = 0;
            StoreWardrobe();
            if (dailyDue) PreferencesNotSaved = !store.SaveDaily(daily);
            dailyDue = false;
            if (!voiceDue) return;
            RememberVoice();
            voiceDue = PreferencesNotSaved && !now;
            if (voiceDue) shapesDue = Time.unscaledTimeAsDouble + RetryInterval;
        }
    }
}
