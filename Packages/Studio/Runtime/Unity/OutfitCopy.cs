using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Studio.Validation
{
    public partial class AvatarPreview
    {
        // What stands beside the character is no part of it, nor is a prop that was put away or could not be loaded.
        public bool IsTaken(Garment garment) => !garment.IsBeside && Clothes?.Has(garment.Key) == true &&
            !(IsProp(garment) && (garment.off || PropProblem(garment) != null));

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
            var taken = worn.Outfit.garments.FindAll(IsTaken);
            var clothes = taken.Count > 0 ? new GarmentFit(Twin, copy, taken) : null;
            clothes?.Fill(fill, Clothes);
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
