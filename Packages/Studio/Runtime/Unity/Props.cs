using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Clothes, hair and accessories belong to an outfit. The number is the one in saved files.
    public enum GarmentKind { Unset, Prop = 3 }

    // Props are in every outfit of a character. Each outfit still lists all it wears, so nothing else needs to know.
    // What is worn passes its state on whenever the wardrobe is stored.
    public partial class AvatarPreview
    {
        // A prop that is being taken out of every outfit, once the worn one has loaded without it.
        (Outfit outfit, string key) leaving;

        readonly Dictionary<string, byte[]> propPictures = new Dictionary<string, byte[]>();

        // Taken once, when it is first asked for. Null when there is nothing to see.
        public byte[] PropPicture(Garment prop)
        {
            if (propPictures.TryGetValue(prop.guid, out var picture)) return picture;
            try
            {
                var asset = OpenGarment?.Invoke(prop.guid);
                if (!asset) return null;
                picture = PreviewCheck.Thing(asset);
            }
            catch (InvalidDataException) { }
            return propPictures[prop.guid] = picture;
        }

        // Why a prop cannot be shown, in the words of a failed load. Null while nothing is wrong with it.
        public static string PropProblem(Garment prop)
        {
            var asset = OpenGarment?.Invoke(prop.guid);
            if (!asset) return MissingFile;
            var drawn = asset.GetComponentsInChildren<Renderer>(true);
            var lost = Array.Find(drawn, r => r is SkinnedMeshRenderer skin && !skin.sharedMesh);
            if (lost) return "Missing skin mesh: " + lost.name;
            if (!Array.Exists(drawn, r => r is SkinnedMeshRenderer || r is MeshRenderer && r.TryGetComponent(out MeshFilter f) && f.sharedMesh))
                return "No renderers";
            var bad = Array.Find(drawn, r => (r is SkinnedMeshRenderer || r is MeshRenderer) && r.enabled && Active(r.transform) &&
                !r.sharedMaterials.All(ModelParts.Usable));
            return bad ? ModelParts.Unusable(bad).Message : null;

            // Nothing in an asset is active in a scene.
            bool Active(Transform t)
            {
                for (; t != asset.transform; t = t.parent)
                    if (!t.gameObject.activeSelf) return false;
                return true;
            }
        }

        public const string MissingFile = "Missing clothes file";

        // Props are in every outfit, so a broken one is left out. Otherwise nothing could be worn any more.
        // Only while it is being added, it has to work.
        List<Garment> Wearable(Outfit outfit) => outfit.garments.FindAll(g =>
        {
            var problem = IsProp(g) ? PropProblem(g) : null;
            if (problem != null && fitting.outfit == outfit && fitting.key == g.Key) throw new InvalidDataException(problem);
            return problem == null;
        });

        public static bool IsProp(Garment garment) => garment.kind == GarmentKind.Prop;

        IEnumerable<Outfit> OtherOutfits => worn.Character?.outfits.Where(o => o.id != worn.Outfit.id) ?? Enumerable.Empty<Outfit>();

        public void RenameGarment(string key, string name)
        {
            var garment = Own(key);
            if (garment == null || string.IsNullOrWhiteSpace(name)) return;
            garment.name = Wardrobe.NewName(name, worn.Outfit.garments.Where(g => g != garment).Select(g => g.name));
            SaveWardrobe();
        }

        // A new outfit has the props too.
        void BringProps(Character character, Outfit outfit)
        {
            var from = character == worn.Character ? worn.Outfit : character?.Current;
            if (from == null) return;
            foreach (var prop in from.garments.Where(IsProp)) Put(from, outfit, prop);
        }

        void PassOn()
        {
            var from = worn.Outfit;
            if (from == null || worn.Character?.outfits.Contains(from) != true) return;
            foreach (var prop in from.garments.Where(IsProp))
                foreach (var other in OtherOutfits) Put(from, other, prop);
        }

        // With its place, its switches, its shapes and its materials.
        void Put(Outfit from, Outfit to, Garment garment)
        {
            if (!garment.Placed && !from.SameBase(to)) return;
            int at = to.garments.FindIndex(g => g.Key == garment.Key);
            // Behind the same prop as here. The order decides which one a hand holds.
            var before = from.garments.TakeWhile(g => g != garment).LastOrDefault(IsProp);
            int after = before == null ? -1 : to.garments.FindIndex(g => g.Key == before.Key);
            if (at < 0) to.garments.Insert(after < 0 ? to.garments.Count : after + 1, garment.Copy());
            else to.garments[at] = garment.Copy();
            PutObjects(from, to, garment.Key);
            string prefix = Garment.Prefix(garment.Key);
            bool Inside(string key) => key.StartsWith(prefix, StringComparison.Ordinal);
            to.materials.RemoveAll(m => Inside(m.key));
            to.materials.AddRange(MaterialChange.Copy(from.materials.Where(m => Inside(m.key))));
        }

        // The switches and shapes of its objects.
        static void PutObjects(Outfit from, Outfit to, string key)
        {
            string prefix = Garment.Prefix(key);
            bool Inside(string name) => name.StartsWith(prefix, StringComparison.Ordinal);
            to.parts.RemoveAll(p => Inside(p.key));
            to.parts.AddRange(from.parts.Where(p => Inside(p.key)).Select(p => new PartState { key = p.key, shown = p.shown }));
            to.shapes.RemoveAll(s => Inside(s.key));
            to.shapes.AddRange(from.shapes.Where(s => Inside(s.key)).Select(s => new ShapeState { key = s.key, value = s.value }));
        }

        // Materials that nothing else on the worn model uses.
        HashSet<string> OnlyOn(string key) => new HashSet<string>(Materials?.Items.Where(s => s.Users.All(p => p.Garment?.Key == key))
            .Select(s => s.Key) ?? Enumerable.Empty<string>());

        void TakeOut(Outfit outfit, string key)
        {
            string prefix = Garment.Prefix(key);
            bool Inside(string name) => name.StartsWith(prefix, StringComparison.Ordinal);
            var alone = OnlyOn(key);
            outfit.garments.RemoveAll(g => g.Key == key);
            outfit.parts.RemoveAll(p => Inside(p.key));
            outfit.shapes.RemoveAll(s => Inside(s.key));
            outfit.materials.RemoveAll(m => alone.Contains(m.key) || Inside(m.key) || Inside(m.part));
            outfit.ownMaterials.RemoveAll(alone.Contains);
        }

        // Clothes with the hair or skin material of the model can have a look that all outfits share.
        // It goes with the last outfit that has them. True if there was any.
        static bool ForgetUnworn(Character character)
        {
            var kept = new HashSet<string>(character.outfits.SelectMany(o => o.garments).Select(g => Garment.Prefix(g.Key)));
            return character.materials.RemoveAll(m => Garment.IsInside(m.part) && !kept.Any(p => m.part.StartsWith(p, StringComparison.Ordinal))) > 0;
        }
    }
}
