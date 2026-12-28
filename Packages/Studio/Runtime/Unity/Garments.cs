using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Clothes from a Prefab of their own, made for the same body as the model.
    [Serializable]
    public sealed class Garment
    {
        public string guid = "", name = "";
        // Taken off as a whole. The switches of its objects stay as they were.
        public bool off;

        // Starts the keys of all its objects and shapes. It uses the asset, so renaming the clothes does not matter.
        public static string Prefix(string guid) => "garment-" + guid + "/";

        internal bool Valid() => Wardrobe.ValidId(guid) && Wardrobe.ValidName(name);
    }

    // Puts clothes on the visual copy of a model. Neither source asset is changed.
    // Bones come first, while the model still has its original pose. The meshes follow once the model
    // has been measured, so clothes never influence hands or expressions.
    sealed class GarmentFit
    {
        internal struct Label
        {
            public Garment Garment;
            public string Key, Name;
        }

        sealed class Item
        {
            public Garment Garment;
            public GameObject Asset;
            public readonly Dictionary<Transform, Transform> Nodes = new Dictionary<Transform, Transform>();
        }

        readonly List<Item> items = new List<Item>();
        readonly Transform top;
        readonly Dictionary<string, Transform> body = new Dictionary<string, Transform>();
        readonly float span;
        // The skeleton of some clothes lies clearly beside that of the model.
        public bool Loose { get; private set; }
        public readonly Dictionary<Renderer, Label> Labels = new Dictionary<Renderer, Label>();

        public GarmentFit(IAvatarBinding model, Transform top, IEnumerable<Garment> garments) :
            this(model.Animator.GetBoneTransform, top, garments, (guid, asset, nodes) =>
            {
                var motion = AvatarPreview.LoadHair?.Invoke(asset, nodes, model.Animator);
                motion?.ForGarment(guid);
                (model as AvatarBinding)?.AddHair(motion);
            }) { }

        // joined receives the clothes and where each of their objects went.
        public GarmentFit(Func<HumanBodyBones, Transform> human, Transform top, IEnumerable<Garment> garments,
            Action<string, GameObject, Dictionary<Transform, Transform>> joined = null)
        {
            this.top = top;
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var bone = human((HumanBodyBones)i);
                if (bone && !body.ContainsKey(bone.name)) body.Add(bone.name, bone);
            }
            span = Vector3.Distance(human(HumanBodyBones.Hips).position, human(HumanBodyBones.Head).position);
            foreach (var garment in garments)
            {
                var asset = AvatarPreview.OpenGarment?.Invoke(garment.guid);
                if (!asset) throw new InvalidDataException("Missing clothes file");
                var item = new Item { Garment = garment, Asset = asset };
                Join(item);
                items.Add(item);
                // Physics treats the model itself as the owner of the chains.
                var nodes = new Dictionary<Transform, Transform>(item.Nodes) { [asset.transform] = top };
                joined?.Invoke(garment.guid, asset, nodes);
            }
        }

        static bool Drawn(Transform t) => t.TryGetComponent<Renderer>(out _);

        // Some clothes add the same text to every bone name.
        (string before, string after) Affix(GameObject asset)
        {
            var found = new Dictionary<(string, string), int> { [("", "")] = 0 };
            foreach (var t in asset.GetComponentsInChildren<Transform>(true))
            {
                if (Drawn(t)) continue;
                foreach (var name in body.Keys)
                {
                    int at = t.name.IndexOf(name, StringComparison.Ordinal);
                    if (at < 0) continue;
                    var affix = (t.name.Substring(0, at), t.name.Substring(at + name.Length));
                    found[affix] = found.TryGetValue(affix, out int n) ? n + 1 : 1;
                }
            }
            // Plain names win a draw.
            return found.OrderByDescending(f => f.Value).ThenBy(f => f.Key.Item1.Length + f.Key.Item2.Length).First().Key;
        }

        void Join(Item item)
        {
            var asset = item.Asset.transform;
            var (before, after) = Affix(item.Asset);
            var used = new HashSet<Transform>();
            var place = top.localToWorldMatrix * Matrix4x4.Scale(asset.localScale) * asset.worldToLocalMatrix;
            var root = Node("", asset, top);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            // Off in the asset only means it was hidden there.
            root.gameObject.SetActive(true);
            item.Nodes.Add(asset, root);
            foreach (Transform child in asset) Visit(child, root, top);
            if (used.Count == 0) throw new InvalidDataException("No matching bones");

            Transform Node(string prefix, Transform source, Transform parent)
            {
                var node = new GameObject(prefix + source.name).transform;
                node.gameObject.SetActive(source.gameObject.activeSelf);
                node.SetParent(parent, false);
                node.localPosition = source.localPosition;
                node.localRotation = source.localRotation;
                node.localScale = source.localScale;
                return node;
            }

            // joint is the bone of the model that the parent was merged with, if any.
            void Visit(Transform source, Transform parent, Transform joint)
            {
                var target = place * source.localToWorldMatrix;
                var bone = Drawn(source) ? null : Match(source, joint, target);
                Transform node;
                if (!bone) node = Node(item.Garment.name + "_", source, parent);
                else
                {
                    var offset = bone.worldToLocalMatrix * target;
                    if (Same(offset)) node = bone;
                    else
                    {
                        // Keeps the shape the clothes were made in when the two bones differ.
                        node = Node(item.Garment.name + "_", source, bone);
                        node.gameObject.SetActive(true);
                        node.localPosition = offset.GetColumn(3);
                        node.localRotation = offset.rotation;
                        node.localScale = offset.lossyScale;
                    }
                }
                item.Nodes.Add(source, node);
                foreach (Transform child in source) Visit(child, node, bone);
            }

            // Bones of the body merge by name. Others may only share a name by chance, so they also
            // need the same parent and place.
            Transform Match(Transform source, Transform joint, Matrix4x4 target)
            {
                var name = source.name;
                if (name.Length > before.Length + after.Length && name.StartsWith(before, StringComparison.Ordinal) &&
                    name.EndsWith(after, StringComparison.Ordinal))
                    name = name.Substring(before.Length, name.Length - before.Length - after.Length);
                Vector3 position = target.GetColumn(3);
                if (body.TryGetValue(name, out var bone) && used.Add(bone))
                {
                    if (Vector3.Distance(position, bone.position) > span * .05f) Loose = true;
                    return bone;
                }
                if (!joint) return null;
                foreach (Transform child in joint)
                    if (child.name == name && !Drawn(child) && !body.ContainsValue(child) &&
                        Vector3.Distance(position, child.position) < span * .02f && Quaternion.Angle(target.rotation, child.rotation) < 5)
                        return child;
                return null;
            }

            bool Same(Matrix4x4 offset)
            {
                for (int i = 0; i < 16; i++)
                    if (Mathf.Abs(offset[i] - Matrix4x4.identity[i]) > (i >= 12 ? span * .0005f : .001f)) return false;
                return true;
            }
        }

        void Mark(Item item, Renderer source, Renderer copy)
        {
            var names = new Stack<string>();
            for (var t = source.transform; t != item.Asset.transform; t = t.parent) names.Push(t.name);
            Labels.Add(copy, new Label
            {
                Garment = item.Garment, Name = source.name,
                Key = Garment.Prefix(item.Garment.guid) + string.Join("/", names)
            });
        }

        // Someone else copies the components, all of them instead of only what the preview shows.
        public void Fill(Action<GameObject, IReadOnlyDictionary<Transform, Transform>> copy)
        {
            foreach (var item in items)
            {
                copy(item.Asset, item.Nodes);
                foreach (var source in item.Asset.GetComponentsInChildren<Renderer>(true))
                    if (item.Nodes[source.transform].TryGetComponent<Renderer>(out var made) && !Labels.ContainsKey(made)) Mark(item, source, made);
            }
        }

        public void Show()
        {
            foreach (var item in items)
            {
                PrefabAdapter.CopyRenderers(item.Nodes, (source, copy) =>
                {
                    if (copy.enabled && copy.gameObject.activeInHierarchy && !copy.sharedMaterials.All(ModelParts.Usable))
                        throw ModelParts.Unusable(source);
                    Mark(item, source, copy);
                });
                if (!Labels.Values.Any(l => l.Garment == item.Garment)) throw new InvalidDataException("No renderers");
            }
        }
    }

    public partial class AvatarPreview
    {
        // Set by the Editor. Finds the Prefab of some clothes, and reads its physics.
        public static Func<string, GameObject> OpenGarment;
        public static Func<GameObject, Dictionary<Transform, Transform>, Animator, HairMotion> LoadHair;

        // Clothes that are worn may be made for another body.
        public bool LooseFit { get; private set; }

        // Puts clothes on top of an outfit and wears the result, as a new outfit or in place of the old one.
        // Nothing changes when the clothes do not fit.
        public bool Dress(Character character, Outfit on, string name, string guid, bool replace)
        {
            if (!UsesWardrobe || reload || on == null || !wardrobe.characters.Contains(character) ||
                !character.outfits.Contains(on) || on.garments.Exists(g => g.guid == guid)) return false;
            var outfit = replace ? Revision(character, on) : CopyOf(character, on, name);
            var garment = new Garment { guid = guid ?? "", name = Wardrobe.NewName(name, outfit.garments.Select(g => g.name)) };
            outfit.garments.Add(garment);
            if (!outfit.Valid()) return false;
            Request(character, outfit);
            return true;
        }

        // Takes clothes out of the worn outfit for good.
        public void Undress(string guid)
        {
            if (reload || worn.Outfit?.garments.Exists(g => g.guid == guid) != true) return;
            var outfit = Revision(worn.Character, worn.Outfit);
            outfit.garments.RemoveAll(g => g.guid == guid);
            outfit.parts.RemoveAll(p => p.key.StartsWith(Garment.Prefix(guid), StringComparison.Ordinal));
            outfit.shapes.RemoveAll(s => s.key.StartsWith(Garment.Prefix(guid), StringComparison.Ordinal));
            // Materials that nothing else uses go with the clothes.
            foreach (var slot in Materials.Items.Where(s => s.Users.All(p => p.Garment?.guid == guid)))
            {
                outfit.materials.RemoveAll(m => m.key == slot.Key);
                outfit.ownMaterials.Remove(slot.Key);
            }
            outfit.materials.RemoveAll(m => m.part.StartsWith(Garment.Prefix(guid), StringComparison.Ordinal));
            Request(worn.Character, outfit);
        }

        // Takes the place of the outfit with the same id once it has loaded.
        static Outfit Revision(Character character, Outfit outfit)
        {
            var next = CopyOf(character, outfit, outfit.name);
            next.id = outfit.id;
            next.name = outfit.name;
            return next;
        }

        // Puts clothes on or takes them off as a whole.
        public void ShowGarment(string guid, bool shown)
        {
            var garment = reload || Parts == null ? null : worn.Outfit?.garments.Find(g => g.guid == guid);
            if (garment == null || garment.off == !shown) return;
            garment.off = !shown;
            Hair?.ShowGarments(worn.Outfit);
            ApplyParts(worn.Outfit);
            PictureLater();
            StoreWardrobe();
        }
    }
}
