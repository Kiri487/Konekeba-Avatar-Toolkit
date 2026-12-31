using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class BodyShapes
    {
        readonly List<BodyShape> face = new List<BodyShape>();
        readonly Dictionary<string, BodyShape> byKey = new Dictionary<string, BodyShape>();
        // Everything on the meshes that carry the expressions, in the order of their author.
        public IReadOnlyList<BodyShape> Face => face;
        // Shapes for speech and blinking that are in no list, but may be tracked, and how the model has them at rest.
        internal readonly List<(SkinnedMeshRenderer skin, int index, float rest)> Visemes = new List<(SkinnedMeshRenderer, int, float)>();

        internal BodyShape FindFace(string key) => byKey.TryGetValue(key, out var shape) ? shape : null;

        internal static float Now(BodyShape shape)
        {
            foreach (var (skin, index) in shape.Targets)
                if (skin) return skin.GetBlendShapeWeight(index);
            return shape.Rest;
        }

        void FindFace(ModelParts parts)
        {
            // Names alone are the keys, so they still match on another model of the same character.
            var own = new Dictionary<string, BodyShape>();
            foreach (var part in parts.Items.Where(p => p.Garment == null))
                foreach (var skin in Skins(part).Where(s => ShapeNames.Face(s.sharedMesh)))
                {
                    var heading = "";
                    for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                    {
                        int index = i;
                        var name = skin.sharedMesh.GetBlendShapeName(i);
                        if (ShapeNames.Heading(name)) heading = ShapeNames.Title(name);
                        if (ShapeNames.Viseme(name)) Visemes.Add((skin, i, skin.GetBlendShapeWeight(i)));
                        if (ShapeNames.Heading(name) || ShapeNames.Viseme(name) ||
                            items.Exists(s => s.Targets.Concat(s.Followers).Contains((skin, index)))) continue;
                        Add(own, part, skin, i, ShapeKind.Face);
                        if (!own.TryGetValue(name, out var shape) || face.Contains(shape)) continue;
                        shape.Key = name;
                        shape.Heading = heading;
                        face.Add(shape);
                        byKey[name] = shape;
                    }
                }
            // Only a side with a shape for both beside it can be left out of a list.
            var both = new HashSet<string>(face.Where(s => !s.Sided).Select(s => s.Base));
            foreach (var shape in face) shape.Sided &= both.Contains(shape.Base);
        }

        // Expressions keep the shapes they use. All others rest at the value of the character.
        public void ApplyFace(IEnumerable<ShapeState> changes, FaceMap map)
        {
            var wanted = changes.ToDictionary(c => c.key, c => c.value);
            faceMap = map;
            lids = null;
            foreach (var shape in face)
            {
                shape.Driven = shape.Targets.Any(t => map.Owns(t.skin, t.index));
                bool changed = wanted.TryGetValue(shape.Key, out float value);
                Set(shape, changed ? value : shape.Original);
                // A shape that expressions just released was put back by them.
                if (changed) Write(shape);
            }
        }
    }

    // The faces of all outfits at one time, to return to them later.
    public sealed class FaceMemory
    {
        internal Character Character;
        internal List<ShapeState> Shared;
        internal List<(Outfit outfit, bool own, List<ShapeState> face)> Outfits;
    }

    public partial class AvatarPreview
    {
        FaceMap faceMap;

        static List<ShapeState> FaceIn(Character character, Outfit outfit) => outfit?.ownFace == true ? outfit.face : character.face;

        List<ShapeState> WornFace => FaceIn(worn.Character, worn.Outfit);

        ShapeState ChosenFace(BodyShape shape) => worn.Character == null ? null : WornFace.Find(f => f.key == shape.Key);

        // Chosen for this face, even while it still has its original value.
        public bool HasFace(BodyShape shape) => ChosenFace(shape) != null;

        public void SetFace(BodyShape shape, float value)
        {
            if (reload || worn.Character == null || shape.Driven || Shapes?.Face.Contains(shape) != true || float.IsNaN(value)) return;
            var state = ChosenFace(shape);
            if (state == null) WornFace.Add(state = new ShapeState { key = shape.Key });
            else if (value == shape.Value) return;
            UncoverShapes();
            Shapes.Set(shape, value);
            state.value = shape.Value;
            ShapesLater();
        }

        // Back to the original value, and out of the list.
        public void RemoveFace(BodyShape shape)
        {
            if (reload || ChosenFace(shape) == null || Shapes?.Face.Contains(shape) != true) return;
            WornFace.RemoveAll(f => f.key == shape.Key);
            UncoverShapes();
            Shapes.Set(shape, shape.Original);
            ShapesLater();
        }

        // Another mapping of the expressions may use other shapes.
        void FollowFaceMap()
        {
            if (Shapes == null || TrackingFace.Rig.Map == faceMap) return;
            faceMap = TrackingFace.Rig.Map;
            ShowFace();
        }

        // What is only being looked at goes first. Otherwise the weight from before it would come back over the new one.
        void ShowFace()
        {
            UncoverShapes();
            Shapes?.ApplyFace(WornFace, TrackingFace.Rig.Map);
        }

        // Everything back to the model itself.
        public void ResetFace()
        {
            if (reload || worn.Character == null || Shapes == null) return;
            WornFace.Clear();
            FaceChanged();
        }

        // Whether any outfit has a face of its own.
        public bool FacesDiffer => worn.Character?.outfits.Exists(o => o.ownFace) == true;

        // Every outfit gets the worn face, and so do outfits that are added later.
        public void ShareFace()
        {
            if (reload || !FacesDiffer) return;
            worn.Character.face = CopyFace(WornFace);
            foreach (var outfit in worn.Character.outfits)
            {
                outfit.ownFace = false;
                outfit.face.Clear();
            }
            ShapesLater();
        }

        // From here on, changes stay in the worn outfit.
        public void SplitFace()
        {
            if (reload || worn.Outfit == null || worn.Outfit.ownFace) return;
            worn.Outfit.face = CopyFace(worn.Character.face);
            worn.Outfit.ownFace = true;
            ShapesLater();
        }

        public FaceMemory RememberFace() => worn.Character == null ? null : new FaceMemory
        {
            Character = worn.Character, Shared = CopyFace(worn.Character.face),
            Outfits = worn.Character.outfits.Select(o => (o, o.ownFace, CopyFace(o.face))).ToList()
        };

        // The worn face can stay while the others return.
        public bool RecallFace(FaceMemory memory, bool keepWorn = false)
        {
            if (reload || memory == null || memory.Character != worn.Character || Shapes == null) return false;
            var look = CopyFace(WornFace);
            worn.Character.face = CopyFace(memory.Shared);
            foreach (var (outfit, own, face) in memory.Outfits)
            {
                outfit.ownFace = own;
                outfit.face = CopyFace(face);
            }
            if (keepWorn)
            {
                worn.Outfit.ownFace = true;
                worn.Outfit.face = look;
            }
            FaceChanged();
            return true;
        }

        void FaceChanged()
        {
            ShowFace();
            ShapesLater();
        }

        static List<ShapeState> CopyFace(List<ShapeState> from) =>
            from.Select(f => new ShapeState { key = f.key, value = f.value }).ToList();

        void BorrowFace(Character from)
        {
            // Other outfits with a face of their own keep it.
            var face = CopyFace(FaceIn(from, from.Current));
            WornFace.Clear();
            WornFace.AddRange(face);
            ShowFace();
            PictureLater();
            FinishLook();
        }
    }
}
