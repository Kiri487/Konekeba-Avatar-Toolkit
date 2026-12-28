using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRM;
using static Studio.Words;

namespace Studio.Validation
{
    // Reads the presets for blinking and for moods, once per runtime instance.
    public static class VrmBlink
    {
        static readonly (BlendShapePreset preset, string name)[] Moods =
        {
            (BlendShapePreset.Joy, "開心"), (BlendShapePreset.Angry, "生氣"), (BlendShapePreset.Sorrow, "難過"), (BlendShapePreset.Fun, "愉快")
        };

        // Moods that move no shape, for example because they only change colors, are left out.
        public static Expression[] Faces(Transform root, IEnumerable<BlendShapeClip> clips)
        {
            var faces = new List<Expression>();
            foreach (var (preset, name) in Moods)
            {
                var clip = clips.FirstOrDefault(c => c && c.Preset == preset);
                if (clip?.Values == null) continue;
                var face = new Expression { name = T(name) };
                foreach (var bind in clip.Values)
                {
                    var node = string.IsNullOrEmpty(bind.RelativePath) ? root : root.Find(bind.RelativePath);
                    if (!node || !node.TryGetComponent(out SkinnedMeshRenderer r) || !r.sharedMesh || bind.Index < 0 ||
                        bind.Index >= r.sharedMesh.blendShapeCount || !(bind.Weight > 0 && bind.Weight <= 100)) continue;
                    var key = r.sharedMesh.GetBlendShapeName(bind.Index);
                    if (!face.shapes.Exists(s => s.key == key)) face.shapes.Add(new ShapeState { key = key, value = bind.Weight });
                }
                if (face.shapes.Count > 0) faces.Add(face);
            }
            return faces.ToArray();
        }

        public static ExpressionBinding Resolve(Transform root, IEnumerable<BlendShapeClip> clips)
        {
            ExpressionBinding.Shape[] Group(BlendShapePreset preset)
            {
                var matches = clips.Where(c => c && c.Preset == preset).ToArray();
                if (matches.Length != 1) return null;
                var clip = matches[0];
                if (clip.Values == null || clip.Values.Length == 0 || clip.MaterialValues?.Length > 0) return null;
                var result = new List<ExpressionBinding.Shape>();
                foreach (var bind in clip.Values)
                {
                    var node = string.IsNullOrEmpty(bind.RelativePath) ? root : root.Find(bind.RelativePath);
                    if (!node || !node.TryGetComponent(out SkinnedMeshRenderer r) || !r.sharedMesh ||
                        bind.Index < 0 || bind.Index >= r.sharedMesh.blendShapeCount ||
                        !(bind.Weight > 0 && bind.Weight <= 100)) return null;
                    result.Add(new ExpressionBinding.Shape(r, bind.Index, bind.Weight));
                }
                return result.ToArray();
            }

            return new ExpressionBinding(Group(BlendShapePreset.Blink_L),
                Group(BlendShapePreset.Blink_R), Group(BlendShapePreset.Blink));
        }
    }
}
