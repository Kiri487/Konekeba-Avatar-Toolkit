using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Moves what was put on the model. All of it can be done while tracking.
    public partial class AvatarPreview
    {
        internal GarmentFit Clothes { get; private set; }

        Garment Own(string key) => reload || Clothes == null ? null : worn.Outfit?.garments.Find(g => g.Key == key);

        static string NewId(Outfit outfit, string guid) =>
            outfit.garments.Exists(g => g.Key == guid) ? Guid.NewGuid().ToString("N") : "";

        // What was asked for when something new was put on. Done once, as soon as it is on the model.
        (Outfit outfit, string key, bool align, bool hideHair) fitting;
        // Which one is being added, until it has loaded.
        public string Fitting => fitting.key;

        void FitNew(Outfit outfit, GarmentFit clothes, ModelParts parts)
        {
            var wish = fitting;
            fitting = default;
            if (wish.outfit != outfit || clothes == null) return;
            var garment = outfit.garments.Find(g => g.Key == wish.key);
            if (wish.align && garment != null && clothes.Align(wish.key, parts, out var position, out float size))
            {
                (garment.position, garment.scale) = (position, size);
                if (!garment.ValidPlace()) (garment.position, garment.scale) = (Vector3.zero, 0);
                clothes.Arrange(outfit.garments);
            }
            if (!wish.hideHair) return;
            foreach (var part in parts.Items.Where(p => p.Garment == null && HairShape.IsHair(p.Name)))
            {
                outfit.parts.RemoveAll(p => p.key == part.Key);
                if (part.ShownAtFirst) outfit.parts.Add(new PartState { key = part.Key, shown = false });
            }
        }

        // Something for the head alone, such as hair or a hat, even when it brings a whole skeleton.
        public bool HeadOnly(string guid, Outfit on = null)
        {
            var asset = model == null ? null : OpenGarment?.Invoke(guid);
            return asset && GarmentFit.HeadOnly(Body(on), asset);
        }

        public bool HasHair(Outfit on = null) => OtherModel(on) is GameObject other ?
            other.GetComponentsInChildren<Renderer>(true).Any(r => HairShape.IsHair(r.name)) :
            Parts?.Items.Any(p => p.Garment == null && HairShape.IsHair(p.Name)) == true;

        // The file of an outfit on another model than the worn one. Null when the worn model has to do.
        GameObject OtherModel(Outfit on)
        {
            if (on == null || worn.Outfit == null || on.SameBase(worn.Outfit)) return null;
            var file = OpenGarment?.Invoke(on.guid);
            return file && GarmentFit.BodyNames(AvatarOf(file)) != null ? file : null;
        }

        static Avatar AvatarOf(GameObject file) => file.GetComponentsInChildren<Animator>(true).FirstOrDefault()?.avatar;

        Dictionary<HumanBodyBones, string> Body(Outfit on) => OtherModel(on) is GameObject other ?
            GarmentFit.BodyNames(AvatarOf(other)) : GarmentFit.BodyNames(model.Animator.GetBoneTransform);

        // Whether clothes have a skeleton like that of the model. Others need a place.
        public bool Follows(string guid, Outfit on = null)
        {
            var asset = model == null ? null : OpenGarment?.Invoke(guid);
            return asset && GarmentFit.Follows(Body(on), asset);
        }

        // Follows a slider or a handle, and is written once that rests.
        public bool PlaceGarment(string key, Vector3 position, Vector3 angles, float size)
        {
            var garment = Own(key);
            if (garment == null) return false;
            var next = garment.Copy();
            (next.position, next.angles, next.scale) = (Vector3.ClampMagnitude(position, Garment.Farthest), angles,
                Mathf.Approximately(size, 1) ? 0 : Mathf.Clamp(size, Garment.Smallest, Garment.Largest));
            if (!next.ValidPlace()) return false;
            garment.PlaceLike(next);
            Clothes.Arrange(worn.Outfit.garments);
            Spread(garment);
            ShapesLater();
            return true;
        }

        // Tight is 0 to 1. The others say how much more or less the thumb, the index finger and the rest close.
        public bool GripGarment(string key, GripKind kind, float tight, float thumb, float index, float others)
        {
            var garment = Own(key);
            if (garment?.InHand != true) return false;
            var next = garment.Copy();
            (next.grip, next.tight, next.thumb, next.index, next.others) = (kind, tight, thumb, index, others);
            if (!next.ValidGrip()) return false;
            garment.GripLike(next);
            Spread(garment);
            ShapesLater();
            return true;
        }

        public bool HasFingers(bool left) => Hands != null && (left ? Hands.Left : Hands.Right).Fingers.BoneCount > 0;

        // The last one put into a hand decides, if there are several.
        void HoldAccessories()
        {
            if (Hands == null) return;
            HandGrip l = default, r = default;
            var garments = Clothes == null ? null : worn.Outfit?.garments;
            for (int i = 0; i < garments?.Count; i++)
            {
                var grip = garments[i].Grip;
                if (grip.Kind == GripKind.None || !Clothes.Has(garments[i].Key)) continue;
                if (garments[i].at == nameof(HumanBodyBones.LeftHand)) l = grip;
                else r = grip;
            }
            Hands.Hold(true, l);
            Hands.Hold(false, r);
        }

        // Another part of the body, beside it, or back to the skeleton. The numbers meant something else there.
        public bool AttachGarment(string key, string at)
        {
            var garment = Own(key);
            at ??= "";
            if (garment == null || (garment.at ?? "") == at || !Garment.ValidPlace(at) || (at == "" && !Follows(garment.guid))) return false;
            if (at == "" && worn.Outfit.garments.Exists(g => g != garment && g.guid == garment.guid && !g.Placed)) return false;
            var outfit = Revision(worn.Character, worn.Outfit);
            var next = outfit.garments.Find(g => g.Key == key);
            var place = new Garment { at = at, shared = garment.shared && at != "" };
            // The other hand holds it the same way.
            if (garment.InHand && place.InHand) place.GripLike(garment);
            next.PlaceLike(place);
            Request(worn.Character, outfit);
            return true;
        }

        // Beside the first one, so that both can be seen. Only for what has a place of its own.
        public bool CopyGarment(string key)
        {
            var garment = Own(key);
            if (garment?.Placed != true) return false;
            var outfit = Revision(worn.Character, worn.Outfit);
            var copy = garment.Copy();
            copy.id = Guid.NewGuid().ToString("N");
            copy.shared = false;
            copy.name = Wardrobe.NewName(garment.name, outfit.garments.Select(g => g.name));
            copy.position += Vector3.right * bounds.size.y * .08f;
            outfit.garments.Insert(outfit.garments.FindIndex(g => g.Key == key) + 1, copy);
            // The copy looks like the first one, also where single objects were changed.
            string from = Garment.Prefix(key), to = Garment.Prefix(copy.id);
            bool Inside(string name) => name.StartsWith(from, StringComparison.Ordinal);
            string Moved(string name) => Inside(name) ? to + name.Substring(from.Length) : name;
            outfit.shapes.AddRange(outfit.shapes.Where(s => Inside(s.key))
                .Select(s => new ShapeState { key = Moved(s.key), value = s.value }).ToArray());
            foreach (var list in new[] { outfit.materials, worn.Character.materials })
            {
                var changes = MaterialChange.Copy(list.Where(m => Inside(m.part) || Inside(m.key)));
                foreach (var change in changes) (change.key, change.part) = (Moved(change.key), Moved(change.part));
                list.AddRange(changes);
            }
            outfit.parts.AddRange(outfit.parts.Where(p => Inside(p.key))
                .Select(p => new PartState { key = Moved(p.key), shown = p.shown }).ToArray());
            Request(worn.Character, outfit);
            return true;
        }

        public float ModelHeight => model == null ? 1 : bounds.size.y;

        public bool CanAlign(string key) => Own(key) != null && Clothes.OnHead(key);

        // Only fills in the place and size, which can be changed by hand afterwards.
        public bool AlignGarment(string key)
        {
            var garment = Own(key);
            return garment != null && Clothes.Align(key, Parts, out var position, out float size) &&
                PlaceGarment(key, position, garment.angles, size);
        }

        // Clothes that follow the skeleton may not fit the model of another outfit.
        public bool CanShare(string key) => Own(key) is Garment garment && worn.Character.outfits.Count > 1 &&
            (garment.Placed || worn.Character.outfits.All(o => o.SameBase(worn.Outfit)));

        // Puts it on in every outfit of the character. Without it, the others keep theirs and go their own way.
        public bool ShareGarment(string key, bool on)
        {
            var garment = Own(key);
            if (garment == null || (on && !CanShare(key))) return false;
            garment.shared = on;
            foreach (var outfit in worn.Character.outfits.Where(o => o != worn.Outfit))
            {
                var other = outfit.garments.Find(g => g.Key == key);
                if (other != null) other.shared = on;
                else if (on && (garment.Placed || !outfit.garments.Exists(g => g.guid == garment.guid && !g.Placed)))
                {
                    other = garment.Copy();
                    other.name = Wardrobe.NewName(garment.name, outfit.garments.Select(g => g.name));
                    outfit.garments.Add(other);
                    PutLook(outfit, key);
                }
            }
            if (on) Spread(garment);
            StoreWardrobe();
            return true;
        }

        // How it looks in the worn outfit, for an outfit that did not have it yet. Written for its objects alone,
        // because other clothes there may use the same materials.
        void PutLook(Outfit to, string key)
        {
            PutObjects(worn.Outfit, to, key);
            string prefix = Garment.Prefix(key);
            to.materials.RemoveAll(m => m.part.StartsWith(prefix, StringComparison.Ordinal));
            foreach (var slot in Materials.Items.Where(s => !ModelMaterials.OfCharacter(s, worn.Character, to)))
                foreach (var part in slot.Users.Where(p => p.Garment?.Key == key))
                {
                    var look = MaterialChange.Over(ChosenMaterial(slot), ChosenMaterial(slot, part));
                    if (look == null) continue;
                    look.part = part.Key;
                    to.materials.Add(look);
                }
        }

        void Spread(Garment garment)
        {
            if (!garment.shared) return;
            foreach (var other in worn.Character.outfits.Where(o => o != worn.Outfit).SelectMany(o => o.garments))
                if (other.Key == garment.Key && other.shared) other.PlaceLike(garment);
        }

        public bool GarmentHandle(string key, out Matrix4x4 frame, out Vector3 anchor)
        {
            (frame, anchor) = (Matrix4x4.identity, Vector3.zero);
            return Own(key) != null && Clothes.Handle(key, out frame, out anchor);
        }
    }
}
