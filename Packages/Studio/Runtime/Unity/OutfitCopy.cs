using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Studio.Validation
{
    public partial class AvatarPreview
    {
        // Puts the worn outfit on a plain copy of the same Prefab, by the same rules as the preview.
        // fill copies the components of the clothes, given where each of their objects went.
        // save turns a material that was made for the preview into a file.
        public void DressCopy(Transform copy, Action<GameObject, IReadOnlyDictionary<Transform, Transform>> fill,
            Func<string, Material, Material> save)
        {
            if (reload || worn.Outfit == null || worn.Outfit.guid.Length == 0) throw new InvalidDataException("No outfit");
            var live = Top(model);
            // The preview only added objects behind those of the Prefab, so positions still match.
            Transform Twin(HumanBodyBones id)
            {
                var way = new Stack<int>();
                var t = model.Animator.GetBoneTransform(id);
                if (!t) return null;
                for (; t != live; t = t.parent) way.Push(t.GetSiblingIndex());
                var twin = copy;
                foreach (int i in way) twin = twin.GetChild(i);
                return twin;
            }
            var clothes = worn.Outfit.garments.Count > 0 ? new GarmentFit(Twin, copy, worn.Outfit.garments) : null;
            clothes?.Fill(fill);
            var parts = new ModelParts(copy, clothes?.Labels);
            parts.Apply(worn.Outfit.parts, worn.Outfit.Off);
            var shapes = new BodyShapes(parts);
            shapes.Apply(worn.Outfit.shapes);
            foreach (var state in FaceIn(worn.Character, worn.Outfit))
            {
                bool Same(BodyShape s) => s.Key == state.key;
                foreach (var shape in shapes.Face)
                    // Expressions own some shapes, which rest at the value of the model.
                    if (Same(shape) && !System.Linq.Enumerable.Any(Shapes.Face, s => Same(s) && s.Driven)) shapes.Set(shape, state.value);
            }
            using (var materials = new ModelMaterials(parts))
            {
                materials.Apply(worn.Character, worn.Outfit);
                materials.Store(save);
            }
            parts.HideObjects();
        }
    }
}
