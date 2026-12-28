using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Objects with the same path cannot be told apart later, so they form one part.
    public sealed class ModelPart
    {
        internal readonly List<Renderer> Renderers = new List<Renderer>();
        internal readonly List<bool> Original = new List<bool>();
        public string Key { get; internal set; }
        public string Name { get; internal set; }
        // Set for objects of clothes that were put on the model.
        public Garment Garment { get; internal set; }
        public bool Shown { get; internal set; }
        public bool ShownAtFirst => Original.Contains(true);
        public int Count => Renderers.Count;
        // A hidden object may use a shader that this project lacks.
        public bool Usable => Renderers.All(r => r.sharedMaterials.All(ModelParts.Usable));
    }

    // Everything visible on one live model, hidden objects included.
    // Only the visual copy changes, never the source asset.
    public sealed class ModelParts
    {
        readonly Transform top;
        readonly List<ModelPart> items = new List<ModelPart>();
        public IReadOnlyList<ModelPart> Items => items;
        // Saved entries this model no longer has.
        public IReadOnlyList<string> Missing { get; private set; } = Array.Empty<string>();

        // Names what cannot be shown, so that it can be found in the Prefab.
        internal static InvalidDataException Unusable(Renderer renderer)
        {
            var material = renderer.sharedMaterials.FirstOrDefault(m => !Usable(m));
            return new InvalidDataException("Missing or unsupported shader: " + renderer.name + (material ? " / " + material.name : ""));
        }

        internal static bool Usable(Material m) => m && m.shader && m.shader.isSupported && !m.shader.name.Contains("ErrorShader");

        public static bool CanShow(Material m) => Usable(m);

        // Paths start below the top object, so renaming the asset does not matter.
        public ModelParts(Transform top) : this(top, null) { }

        internal ModelParts(Transform top, IReadOnlyDictionary<Renderer, GarmentFit.Label> clothes)
        {
            this.top = top;
            var found = new Dictionary<string, ModelPart>();
            foreach (var renderer in top.GetComponentsInChildren<Renderer>(true))
            {
                bool mesh = renderer is SkinnedMeshRenderer skin ? skin.sharedMesh :
                    renderer.TryGetComponent(out MeshFilter filter) && filter.sharedMesh;
                if (!mesh) continue;
                GarmentFit.Label label = default;
                bool added = clothes != null && clothes.TryGetValue(renderer, out label);
                var names = new Stack<string>();
                for (var t = renderer.transform; t != top; t = t.parent) names.Push(t.name);
                var key = added ? label.Key : names.Count > 0 ? string.Join("/", names) : ".";
                if (!found.TryGetValue(key, out var part))
                {
                    found.Add(key, part = new ModelPart { Key = key, Name = added ? label.Name : renderer.name, Garment = label.Garment });
                    items.Add(part);
                }
                part.Renderers.Add(renderer);
                part.Original.Add(renderer.enabled && Active(renderer.transform));
            }
            foreach (var part in items) part.Shown = part.ShownAtFirst;

            // The model may stand below something inactive while it is exported.
            bool Active(Transform t)
            {
                for (; t.gameObject.activeSelf; t = t.parent) if (t == top) return true;
                return false;
            }
        }

        // Anything not listed returns to its original state. Clothes that are off hide all their objects.
        public void Apply(IReadOnlyList<PartState> changes, IEnumerable<string> off = null)
        {
            var hidden = new HashSet<string>(off ?? Array.Empty<string>());
            var wanted = changes.ToDictionary(c => c.key, c => c.shown);
            Missing = wanted.Keys.Where(k => !items.Exists(p => p.Key == k)).ToArray();
            var visible = new List<(Renderer renderer, bool shown)>();
            foreach (var part in items)
            {
                bool changed = wanted.TryGetValue(part.Key, out bool shown);
                part.Shown = changed ? shown : part.ShownAtFirst;
                for (int i = 0; i < part.Count; i++)
                    visible.Add((part.Renderers[i], (changed ? shown : part.Original[i]) &&
                        !(part.Garment != null && hidden.Contains(part.Garment.guid))));
            }
            // Opening a parent would also reveal its other children, so each renderer is then set by itself.
            foreach (var (renderer, shown) in visible)
            {
                if (!renderer) continue;
                renderer.enabled = shown;
                if (!shown) continue;
                for (var t = renderer.transform; t; t = t == top ? null : t.parent)
                    if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            }
        }

        // Other tools switch objects instead of renderers, so what is hidden here is switched off there.
        public void HideObjects()
        {
            foreach (var renderer in items.SelectMany(p => p.Renderers))
            {
                if (renderer.enabled || renderer.transform.childCount > 0) continue;
                renderer.enabled = true;
                renderer.gameObject.SetActive(false);
            }
        }

        public Renderer[] Visible => items.SelectMany(p => p.Renderers)
            .Where(r => r && r.enabled && r.gameObject.activeInHierarchy).ToArray();
    }

    public partial class AvatarPreview
    {
        PartMarker marker;
        double pictureDue;
        Bounds headArea;

        // The parts of the outfit that is worn. Null for models outside the wardrobe.
        public ModelParts Parts { get; private set; }
        // Marked in the Game View while set.
        // An object, a material (MaterialSlot) or a shape (BodyShape).
        public object Marked { get; set; }

        // The model below the preview object.
        static Transform Top(IAvatarBinding next)
        {
            var root = next.Root.transform;
            bool prefab = next.Identity?.StartsWith("prefab-", StringComparison.Ordinal) == true && root.childCount == 1;
            return prefab ? root.GetChild(0) : root;
        }

        public bool ShowPart(ModelPart part, bool shown)
        {
            if (reload || worn.Outfit == null || Parts?.Items.Contains(part) != true || (shown && !part.Usable)) return false;
            if (part.Shown == shown) return true;
            var changes = worn.Outfit.parts;
            changes.RemoveAll(c => c.key == part.Key);
            // Only differences are kept, so later edits of the Prefab still come through.
            if (shown != part.ShownAtFirst) changes.Add(new PartState { key = part.Key, shown = shown });
            ApplyParts(worn.Outfit);
            PictureLater();
            StoreWardrobe();
            return true;
        }

        static Outfit CopyOf(Character character, Outfit from, string name) => new Outfit
        {
            id = Guid.NewGuid().ToString("N"), guid = from.guid, path = from.path, identity = from.identity,
            name = Wardrobe.NewName(name, character.outfits.Select(o => o.name)),
            parts = from.parts.Select(p => new PartState { key = p.key, shown = p.shown }).ToList(),
            shapes = from.shapes.Select(s => new ShapeState { key = s.key, value = s.value }).ToList(),
            materials = MaterialChange.Copy(from.materials), ownMaterials = from.ownMaterials.ToList(),
            physics = from.physics?.Copy(), ownFace = from.ownFace, face = CopyFace(from.face),
            garments = from.garments.Select(g => new Garment { guid = g.guid, name = g.name, off = g.off }).ToList()
        };

        // A second set of parts on the same model, beside the first. What is worn stays.
        public Outfit CopyOutfit(Character character, Outfit from)
        {
            if (reload || !wardrobe.characters.Contains(character) || !character.outfits.Contains(from)) return null;
            var copy = CopyOf(character, from, from.name);
            CopyPictures(from, copy);
            character.outfits.Insert(character.outfits.IndexOf(from) + 1, copy);
            SaveWardrobe();
            return copy;
        }

        void CopyPictures(Outfit from, Outfit to)
        {
            // The last change may not be in the picture yet.
            if (from == worn.Outfit) TakePicture(true);
            var picture = store.LoadPicture(from.id);
            if (picture != null) store.SavePicture(to.id, picture);
            var face = store.LoadPicture(FaceStore.FaceOf(from));
            if (face != null) store.SavePicture(FaceStore.FaceOf(to), face);
        }

        // Same model and character: tracking, voice and output continue untouched.
        void ChangeParts(Character character, Outfit outfit)
        {
            TakePicture(true);
            // Two materials cannot be mixed on one object, so the last picture fades out instead.
            bool recolored = fadeOutfits && Materials.Items.Any(s => !ModelMaterials.SameLook(s, worn.Character, worn.Outfit, character, outfit));
            if (recolored) KeepPicture();
            ApplyParts(outfit);
            if (recolored) fade.BeginStills(() => true);
            LoadFailed = false;
            PictureLater();
            CommitOutfit(new Choice { Character = character, Outfit = outfit });
        }

        void PictureLater()
        {
            pictureDue = Time.unscaledTimeAsDouble + .5;
            RestingPictureLater();
        }

        // Waits for the last click, and for a neutral model.
        void TakePicture(bool now = false)
        {
            if (pictureDue == 0 || worn.Outfit == null || Parts == null || TrackingFace.Active || Hands?.Manual == true || mixer.Active ||
                (!now && Time.unscaledTimeAsDouble < pictureDue)) return;
            pictureDue = 0;
            try
            {
                var picture = PreviewCheck.Picture(Parts.Visible, Follow(bounds), front);
                if (picture == null) return;
                store.SavePicture(worn.Outfit.id, picture);
                store.SavePicture(FaceStore.FaceOf(worn.Outfit), PreviewCheck.Portrait(Parts.Visible, Follow(bounds), Follow(headArea), front));
                PictureVersion++;
            }
            catch (InvalidDataException) { }
        }

        void MarkPart()
        {
            bool here = Marked is ModelPart part ? Parts?.Items.Contains(part) == true :
                Marked is MaterialSlot slot ? Materials?.Items.Contains(slot) == true :
                Marked is BodyShape shape && Shapes?.Has(shape) == true;
            if (!here) Marked = null;
            if (Marked != null) marker ??= new PartMarker(body);
            marker?.Draw(Marked);
        }

        void ReleaseParts()
        {
            SaveShapes(true);
            (heldOn, heldFor) = (mixer.On, worn.Outfit);
            mixer.Forget();
            unpictured.Clear();
            (faceView, RestingPicture, restingDue) = (null, null, false);
            Parts = null;
            Shapes = null;
            Materials?.Dispose();
            Materials = null;
            faceMap = null;
            Marked = null;
            pictureDue = 0;
            marker?.Dispose();
            marker = null;
            fade?.Stop();
        }
    }
}
