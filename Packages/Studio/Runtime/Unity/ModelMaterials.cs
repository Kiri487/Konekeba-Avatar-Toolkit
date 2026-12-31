using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // One material of the model that looks different. The material itself is never changed.
    [Serializable]
    public sealed class MaterialChange
    {
        // The material of the model, and the only object it is changed on. No object means all of them.
        public string key = "", part = "";
        // Another material, another picture on it, or both.
        public string material = "", image = "";
        // Other colors on top. Older files have none.
        public Recolor color = new Recolor();

        internal bool Empty => material == "" && image == "" && !color.on;

        internal MaterialChange Copy() => new MaterialChange { key = key, part = part, material = material, image = image, color = color.Copy() };

        internal static List<MaterialChange> Copy(IEnumerable<MaterialChange> from) => from.Select(m => m.Copy()).ToList();

        // What an object shows when all of them were changed and it was changed alone as well. Null when neither was.
        internal static MaterialChange Over(MaterialChange whole, MaterialChange own)
        {
            if (whole == null || own == null) return (own ?? whole)?.Copy();
            var result = own.Copy();
            if (own.material == "") result.material = whole.material;
            if (own.material == "" && own.image == "") result.image = whole.image;
            return result;
        }

        internal static bool Same(List<MaterialChange> a, List<MaterialChange> b) => a.Count == b.Count &&
            a.All(m => b.Exists(o => (o.key, o.part, o.material, o.image, o.color.on, o.color.Id) == (m.key, m.part, m.material, m.image, m.color.on, m.color.Id)));

        internal static bool Valid(List<MaterialChange> changes)
        {
            var seen = new HashSet<(string, string)>();
            return changes != null && changes.All(m => m != null && !string.IsNullOrEmpty(m.key) && m.key.Length <= 2048 &&
                m.part != null && m.part.Length <= 2048 && m.material != null && m.material.Length <= 128 &&
                (m.image == "" || Wardrobe.ValidId(m.image)) && m.color?.Valid() == true &&
                (m.material.Length + m.image.Length > 0 || m.color.on) && seen.Add((m.key, m.part)));
        }
    }

    public enum MaterialAspect { Color, Image, Material }

    // The state of one material in all outfits of a character at some moment.
    public sealed class MaterialMemory
    {
        internal MaterialSlot Slot;
        internal Character Character;
        internal List<MaterialChange> Shared;
        internal bool? Place;
        internal List<(Outfit outfit, List<MaterialChange> changes, bool own)> Outfits;
    }

    // One material of the live model and every place that uses it.
    public sealed class MaterialSlot
    {
        internal readonly List<(ModelPart part, Renderer renderer, int index)> Places = new List<(ModelPart, Renderer, int)>();
        internal readonly List<ModelPart> Users = new List<ModelPart>();
        // Props have materials of their own, so the key says which prop it is. The source is the material without that.
        public string Key { get; internal set; }
        public string Source { get; internal set; }
        public string Name => Original.name;
        public Material Original { get; internal set; }
        public IReadOnlyList<ModelPart> Parts => Users;
        // Hair, eyes and skin stay with a character in all outfits, as far as names tell.
        public bool Personal { get; internal set; }
    }

    // Replaces materials and their pictures on the visual copy of a model. Assets are only read.
    public sealed class ModelMaterials : IDisposable
    {
        static readonly string[] MainNames = { "_MainTex", "_BaseMap", "_BaseColorMap" };
        readonly List<MaterialSlot> items = new List<MaterialSlot>();
        // Materials made here, because a picture was replaced or got other colors.
        Dictionary<string, Material> made = new Dictionary<string, Material>();
        readonly Dictionary<Material, RenderTexture> painted = new Dictionary<Material, RenderTexture>();
        readonly Dictionary<(MaterialSlot, ModelPart), Material> shown = new Dictionary<(MaterialSlot, ModelPart), Material>();
        public IReadOnlyList<MaterialSlot> Items => items;
        // Changes whose material or picture is gone. The model shows its own instead.
        public int Missing { get; private set; }

        public ModelMaterials(ModelParts parts)
        {
            var found = new Dictionary<(Material, string), MaterialSlot>();
            var keys = new HashSet<string>();
            foreach (var part in parts.Items)
            {
                string prop = part.Garment != null && AvatarPreview.IsProp(part.Garment) ? Garment.Prefix(part.Garment.Key) : "";
                foreach (var renderer in part.Renderers)
                {
                    var materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        var material = materials[i];
                        if (!material) continue;
                        if (!found.TryGetValue((material, prop), out var slot))
                        {
                            // Materials inside a VRM have no file of their own, only a name.
                            var key = AvatarPreview.MaterialKey?.Invoke(material);
                            if (string.IsNullOrEmpty(key)) key = "name:" + material.name;
                            var plain = key = prop + key;
                            for (int n = 2; !keys.Add(key); n++) key = plain + "#" + n;
                            found.Add((material, prop), slot = new MaterialSlot { Key = key, Source = key.Substring(prop.Length), Original = material });
                            items.Add(slot);
                        }
                        slot.Places.Add((part, renderer, i));
                        if (!slot.Users.Contains(part)) slot.Users.Add(part);
                    }
                }
            }
            foreach (var slot in items) slot.Personal = IsPersonal(slot);
        }

        static bool IsPersonal(MaterialSlot slot)
        {
            var own = slot.Users.Where(p => p.Garment == null).ToArray();
            if (own.Length == 0) return false;
            bool Person(PartGroup g) => g == PartGroup.Hair || g == PartGroup.Body;
            var group = PartGroups.Of(slot.Name, out _);
            return group != PartGroup.Other ? Person(group) : own.Count(p => Person(PartGroups.Of(p.Name, out _))) * 2 > own.Length;
        }

        // An outfit may go its own way. Then what was decided comes first, then what is already changed, then the names.
        internal static bool OfCharacter(MaterialSlot slot, Character character, Outfit outfit) => !outfit.ownMaterials.Contains(slot.Key) &&
            (character.places.Find(p => p.key == slot.Key)?.shown ?? (character.materials.Exists(m => m.key == slot.Key) || slot.Personal));

        internal static List<MaterialChange> ListOf(MaterialSlot slot, Character character, Outfit outfit) =>
            OfCharacter(slot, character, outfit) ? character.materials : outfit.materials;

        internal static bool SameLook(MaterialSlot slot, Character character, Outfit outfit, Character otherCharacter, Outfit other)
        {
            List<MaterialChange> Look(Character c, Outfit o) => ListOf(slot, c, o).Where(m => m.key == slot.Key).ToList();
            return MaterialChange.Same(Look(character, outfit), Look(otherCharacter, other));
        }

        public Material Shown(MaterialSlot slot, ModelPart part = null) =>
            shown.TryGetValue((slot, part), out var material) && material ? material : slot.Original;

        // The property with the picture that people know. Null for shaders without one.
        public static string MainPicture(Material material)
        {
            if (!material) return null;
            var shader = material.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (Flat(shader, i) && (shader.GetPropertyFlags(i) & UnityEngine.Rendering.ShaderPropertyFlags.MainTexture) != 0)
                    return shader.GetPropertyName(i);
            return MainNames.FirstOrDefault(n => shader.FindPropertyIndex(n) is int i && i >= 0 && Flat(shader, i));
        }

        static bool Flat(Shader shader, int i) => shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Texture &&
            shader.GetPropertyTextureDimension(i) == UnityEngine.Rendering.TextureDimension.Tex2D;

        // Shaders often use the same picture twice, for example to let the eyes glow. All of them follow.
        static Material WithPicture(Material from, Texture picture)
        {
            var result = new Material(from) { name = from.name + " " + picture.name, hideFlags = HideFlags.HideAndDontSave };
            var main = MainPicture(from);
            var old = from.GetTexture(main);
            result.SetTexture(main, picture);
            if (!old) return result;
            var shader = from.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (Flat(shader, i) && from.GetTexture(shader.GetPropertyName(i)) == old) result.SetTexture(shader.GetPropertyName(i), picture);
            return result;
        }

        // What the renderers had before a material was only looked at.
        readonly Dictionary<Renderer, Material[]> covered = new Dictionary<Renderer, Material[]>();

        // Lies on top until the next one, and changes nothing that is kept.
        internal void Try(MaterialSlot slot, Func<ModelPart, bool> here, Material material)
        {
            Uncover();
            foreach (var places in slot.Places.Where(p => p.renderer && here(p.part)).GroupBy(p => p.renderer))
            {
                var materials = places.Key.sharedMaterials;
                covered.Add(places.Key, (Material[])materials.Clone());
                foreach (var place in places)
                    if (place.index < materials.Length) materials[place.index] = material;
                places.Key.sharedMaterials = materials;
            }
        }

        internal void Uncover()
        {
            foreach (var pair in covered)
                if (pair.Key) pair.Key.sharedMaterials = pair.Value;
            covered.Clear();
        }

        // Anything not listed returns to the material of the model.
        internal void Apply(Character character, Outfit outfit)
        {
            Uncover();
            Missing = 0;
            shown.Clear();
            var next = new Dictionary<string, Material>();
            var lost = new HashSet<MaterialChange>();
            var slots = new Dictionary<Renderer, Material[]>();
            foreach (var slot in items)
            {
                var changes = ListOf(slot, character, outfit).Where(m => m.key == slot.Key).ToArray();
                var whole = Array.Find(changes, m => m.part == "");
                shown[(slot, null)] = Resolve(slot, whole, null);
                foreach (var part in slot.Users)
                    shown[(slot, part)] = Resolve(slot, whole, Array.Find(changes, m => m.part == part.Key));
                foreach (var (part, renderer, index) in slot.Places)
                {
                    if (!renderer) continue;
                    if (!slots.TryGetValue(renderer, out var materials)) slots.Add(renderer, materials = renderer.sharedMaterials);
                    if (index < materials.Length) materials[index] = shown[(slot, part)];
                }
            }
            foreach (var pair in slots)
                if (!pair.Key.sharedMaterials.SequenceEqual(pair.Value)) pair.Key.sharedMaterials = pair.Value;
            foreach (var pair in made)
                if (!next.ContainsKey(pair.Key)) Remove(pair.Value);
            made = next;
            Missing = lost.Count;

            // An object with its own picture still follows the material of the others.
            Material Resolve(MaterialSlot slot, MaterialChange whole, MaterialChange own)
            {
                var (material, id) = (slot.Original, slot.Key);
                foreach (var change in new[] { whole, own })
                {
                    if (change == null || change.material == "") continue;
                    var other = change.material == slot.Source ? slot.Original : AvatarPreview.OpenMaterial?.Invoke(change.material);
                    if (ModelParts.Usable(other)) (material, id) = (other, change.material);
                    else lost.Add(change);
                }
                var main = MainPicture(material);
                var source = own != null && (own.image != "" || own.material != "") ? own : whole;
                Texture picture = null;
                if (source != null && source.image != "")
                {
                    picture = AvatarPreview.OpenImage?.Invoke(source.image);
                    if (picture && main != null) id += "|" + source.image;
                    else
                    {
                        lost.Add(source);
                        picture = null;
                    }
                }
                // What was chosen for one object wins, also when it has the original colors.
                var color = (own ?? whole)?.color;
                var colors = color?.Id ?? "";
                var below = picture ? picture : main == null ? null : material.GetTexture(main);
                if (!below) colors = "";
                if (!picture && colors == "") return material;
                if (colors != "") id += "|" + colors;
                if (next.TryGetValue(id, out var result)) return result;
                if (!made.TryGetValue(id, out result) || !result)
                {
                    var paint = colors == "" ? null : color.Paint(below);
                    if (!paint && !picture) return material;
                    result = WithPicture(material, paint ? paint : picture);
                    if (paint) painted.Add(result, paint);
                }
                next.Add(id, result);
                return result;
            }
        }

        void Remove(Material material)
        {
            if (painted.TryGetValue(material, out var paint)) Recolor.Release(paint);
            painted.Remove(material);
            UnityEngine.Object.Destroy(material);
        }

        // Another project needs the materials made here as files.
        internal void Store(Func<string, Material, Material> save)
        {
            Uncover();
            var files = made.ToDictionary(p => p.Value, p => save(p.Key, p.Value));
            foreach (var renderer in items.SelectMany(s => s.Places).Select(p => p.renderer).Distinct())
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m => m && files.TryGetValue(m, out var file) ? file : m).ToArray();
        }

        public void Dispose()
        {
            foreach (var material in made.Values) Remove(material);
            made.Clear();
            shown.Clear();
        }
    }

    public partial class AvatarPreview
    {
        // Set by the Editor. Materials and pictures are files of the project.
        public static Func<Material, string> MaterialKey;
        public static Func<string, Material> OpenMaterial;
        public static Func<string, Texture> OpenImage;

        // The materials of the outfit that is worn. Null for models outside the wardrobe.
        public ModelMaterials Materials { get; private set; }

        bool Has(MaterialSlot slot, ModelPart part) => !reload && worn.Outfit != null && slot != null &&
            Materials?.Items.Contains(slot) == true && (part == null || slot.Users.Contains(part));

        // What was chosen for all objects, or for one of them. Null while nothing was.
        public MaterialChange ChosenMaterial(MaterialSlot slot, ModelPart part = null) => !Has(slot, part) ? null :
            ModelMaterials.ListOf(slot, worn.Character, worn.Outfit).Find(m => m.key == slot.Key && m.part == (part?.Key ?? ""));

        // For all objects, those that were changed alone get it as well.
        // A chosen material brings its own picture, so an earlier one goes.
        public bool SetMaterial(MaterialSlot slot, ModelPart part, string material)
        {
            if (!Has(slot, part) || string.IsNullOrEmpty(material)) return false;
            if (material != slot.Source && !ModelParts.Usable(OpenMaterial?.Invoke(material))) return false;
            if (part == null)
            {
                OwnList(slot).RemoveAll(m => m.key == slot.Key);
                if (material == slot.Source)
                {
                    MaterialsChanged();
                    return true;
                }
            }
            return Change(slot, part, change => (change.material, change.image, change.color) = (material, "", new Recolor()));
        }

        // Shows a material where choosing it would put it, only to look at it. Without one, everything is back.
        public void TryMaterial(MaterialSlot slot = null, ModelPart part = null, string material = null)
        {
            if (Materials == null) return;
            var other = string.IsNullOrEmpty(material) || !Has(slot, part) ? null :
                material == slot.Source ? slot.Original : OpenMaterial?.Invoke(material);
            if (!other || !ModelParts.Usable(other)) { Materials.Uncover(); return; }
            Materials.Try(slot, p => part == null || p == part, other);
        }

        public bool SetImage(MaterialSlot slot, ModelPart part, string image)
        {
            if (!Has(slot, part) || !Wardrobe.ValidId(image) || !OpenImage?.Invoke(image) ||
                ModelMaterials.MainPicture(Materials.Shown(slot, part)) == null) return false;
            void Write(MaterialChange change) => (change.image, change.color) = (image, new Recolor());
            if (part == null) ChangeAlone(slot, own =>
            {
                // A material that shows no picture stays as it is.
                var user = slot.Users.FirstOrDefault(p => p.Key == own.part);
                if (user != null && ModelMaterials.MainPicture(Materials.Shown(slot, user)) != null) Write(own);
            }, own => own.material == "");
            return Change(slot, part, Write);
        }

        // What was chosen for single objects, before the same goes to all of them. Without anything of its own left, one follows the others.
        void ChangeAlone(MaterialSlot slot, Action<MaterialChange> write, Func<MaterialChange, bool> follows)
        {
            var list = OwnList(slot);
            bool Alone(MaterialChange m) => m.key == slot.Key && m.part != "";
            list.RemoveAll(m => Alone(m) && follows(m));
            foreach (var own in list.Where(Alone)) write(own);
        }

        public bool CanRecolor(MaterialSlot slot, ModelPart part)
        {
            if (!Has(slot, part)) return false;
            var shown = Materials.Shown(slot, part);
            return ModelMaterials.MainPicture(shown) is string main && shown.GetTexture(main);
        }

        // The colors that are visible now. A copy, to be changed and set.
        public Recolor ColorOf(MaterialSlot slot, ModelPart part) =>
            ((ChosenMaterial(slot, part) ?? ChosenMaterial(slot))?.color ?? new Recolor()).Copy();

        // Follows a slider, so the file is written once it rests.
        public bool SetColor(MaterialSlot slot, ModelPart part, Recolor color)
        {
            if (color?.Valid() != true || !CanRecolor(slot, part)) return false;
            color = color.Copy();
            color.on = !color.Plain || part != null && ChosenMaterial(slot)?.color.Id.Length > 0;
            // Only looks. Asking for the list of this outfit alone would already part it from the others.
            bool alone = part == null && ModelMaterials.ListOf(slot, worn.Character, worn.Outfit).Exists(m => m.key == slot.Key && m.part != "");
            if (alone) ChangeAlone(slot, own => own.color = color.Copy(), own => own.material == "" && own.image == "");
            if (!color.on && !alone && ChosenMaterial(slot, part) == null) return true;
            return Change(slot, part, change => change.color = color, true);
        }

        // Back to the model. For all objects, those that were changed alone return as well.
        public bool ResetMaterial(MaterialSlot slot, ModelPart part, MaterialAspect aspect)
        {
            if (!Has(slot, part)) return false;
            var list = OwnList(slot);
            var whole = part == null ? null : ChosenMaterial(slot);
            foreach (var change in list.Where(m => m.key == slot.Key && (part == null || m.part == part.Key)).ToArray())
                Clear(change);
            // One object only has to say so when all the others look different.
            if (whole != null)
            {
                bool differs = aspect == MaterialAspect.Color ? whole.color.Id != "" :
                    aspect == MaterialAspect.Image ? whole.image != "" : whole.material != "";
                var own = ChosenMaterial(slot, part);
                if (differs)
                {
                    if (own == null) list.Add(own = new MaterialChange { key = slot.Key, part = part.Key, color = whole.color.Copy() });
                    if (aspect == MaterialAspect.Color) own.color = new Recolor { on = true };
                    else if (aspect == MaterialAspect.Material) own.material = slot.Source;
                    else if (own.material == "") own.material = whole.material != "" ? whole.material : slot.Source;
                }
            }
            list.RemoveAll(m => m.key == slot.Key && m.Empty);
            MaterialsChanged();
            return true;

            void Clear(MaterialChange change)
            {
                if (aspect == MaterialAspect.Color) change.color = new Recolor();
                else if (aspect == MaterialAspect.Image) change.image = "";
                else change.material = "";
            }
        }

        bool Change(MaterialSlot slot, ModelPart part, Action<MaterialChange> write, bool later = false)
        {
            var list = OwnList(slot);
            var change = ChosenMaterial(slot, part);
            if (change == null)
            {
                change = new MaterialChange { key = slot.Key, part = part?.Key ?? "" };
                list.Add(change);
            }
            write(change);
            if (change.Empty) list.Remove(change);
            MaterialsChanged(later);
            return true;
        }

        // Hair, eyes and skin: whether another outfit looks different there. For anything else nobody has to ask.
        public bool OthersDiffer(MaterialSlot slot) => Has(slot, null) && slot.Personal && worn.Character.outfits.Exists(o =>
            o != worn.Outfit && !ModelMaterials.SameLook(slot, worn.Character, worn.Outfit, worn.Character, o));

        // Hair, eyes and skin only. Every outfit gets the look of the worn one, and so do outfits that are added later.
        public void ShareMaterial(MaterialSlot slot, bool later = false)
        {
            if (!Has(slot, null)) return;
            bool Same(MaterialChange m) => m.key == slot.Key;
            var character = worn.Character;
            var changes = ModelMaterials.ListOf(slot, character, worn.Outfit).Where(Same).ToArray();
            character.materials.RemoveAll(Same);
            character.materials.AddRange(changes);
            foreach (var outfit in character.outfits)
            {
                outfit.materials.RemoveAll(Same);
                outfit.ownMaterials.Remove(slot.Key);
            }
            character.places.RemoveAll(p => p.key == slot.Key);
            MaterialsChanged(later);
        }

        // How a material looks in every outfit, to return to it later.
        public MaterialMemory Remember(MaterialSlot slot)
        {
            if (!Has(slot, null)) return null;
            var character = worn.Character;
            List<MaterialChange> Of(List<MaterialChange> from) => MaterialChange.Copy(from.Where(m => m.key == slot.Key));
            var place = character.places.Find(x => x.key == slot.Key);
            return new MaterialMemory
            {
                Slot = slot, Character = character, Shared = Of(character.materials), Place = place?.shown,
                Outfits = character.outfits.Select(o => (o, Of(o.materials), o.ownMaterials.Contains(slot.Key))).ToList()
            };
        }

        public bool Recall(MaterialMemory memory, bool keepWorn = false)
        {
            if (memory == null || memory.Character != worn.Character || !Has(memory.Slot, null)) return false;
            var slot = memory.Slot;
            var character = worn.Character;
            var look = MaterialChange.Copy(ModelMaterials.ListOf(slot, character, worn.Outfit).Where(m => m.key == slot.Key));
            Put(character.materials, memory.Shared);
            character.places.RemoveAll(x => x.key == slot.Key);
            if (memory.Place is bool shown) character.places.Add(new PartState { key = slot.Key, shown = shown });
            // Other outfits only change together with this one for hair, eyes and skin. Something else may have
            // been put on them meanwhile, with a look of its own.
            foreach (var (outfit, changes, own) in memory.Outfits.Where(o => slot.Personal || o.outfit == worn.Outfit))
            {
                Put(outfit.materials, changes);
                outfit.ownMaterials.Remove(slot.Key);
                if (own) outfit.ownMaterials.Add(slot.Key);
            }
            if (keepWorn) Put(OwnList(slot), look);
            MaterialsChanged();
            return true;

            void Put(List<MaterialChange> list, List<MaterialChange> changes)
            {
                list.RemoveAll(m => m.key == slot.Key);
                list.AddRange(MaterialChange.Copy(changes));
            }
        }

        // A change is for the worn outfit alone, which starts from the look all of them share.
        List<MaterialChange> OwnList(MaterialSlot slot)
        {
            var outfit = worn.Outfit;
            if (!ModelMaterials.OfCharacter(slot, worn.Character, outfit)) return outfit.materials;
            outfit.materials.RemoveAll(m => m.key == slot.Key);
            outfit.materials.AddRange(MaterialChange.Copy(worn.Character.materials.Where(m => m.key == slot.Key)));
            outfit.ownMaterials.Add(slot.Key);
            return outfit.materials;
        }

        void MaterialsChanged(bool later = false)
        {
            Materials.Apply(worn.Character, worn.Outfit);
            PictureLater();
            if (later) shapesDue = Time.unscaledTimeAsDouble + .5;
            else StoreWardrobe();
        }
    }
}
