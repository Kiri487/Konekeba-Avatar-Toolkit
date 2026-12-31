using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Clothes from a Prefab of their own, made for the same body as the model, or a single thing at a place of its own.
    [Serializable]
    public sealed class Garment
    {
        public string guid = "", name = "";
        // Taken off as a whole. The switches of its objects stay as they were.
        public bool off;
        // Tells several of the same asset apart. Older files and the first one have none.
        public string id = "";
        // Empty follows the skeleton by the names of its bones. Otherwise a human bone, or beside the character.
        public string at = "";
        public const string Beside = "Beside";
        // Moved from where it would be, along the axes of the model at rest. Zero stands for the usual size.
        public Vector3 position, angles;
        public float scale;
        // The fingers of the hand that holds it. How tight, and by how much single fingers differ from that.
        public GripKind grip;
        public float tight = UsualTight, thumb, index, others;
        public const float UsualTight = .6f, MostApart = .5f;
        // The other outfits of the character that have it follow every change.
        public bool shared;
        public GarmentKind kind;

        public string Key => string.IsNullOrEmpty(id) ? guid : id;
        public bool Placed => !string.IsNullOrEmpty(at);
        public bool IsBeside => at == Beside;
        public bool InHand => at == nameof(HumanBodyBones.LeftHand) || at == nameof(HumanBodyBones.RightHand);
        public float Size => scale > 0 ? scale : 1;
        public bool Moved => position != Vector3.zero || angles != Vector3.zero || !Mathf.Approximately(Size, 1);
        public const float Smallest = .05f, Largest = 20, Farthest = 100;

        // Starts the keys of all its objects and shapes. It uses the asset, so renaming the clothes does not matter.
        public static string Prefix(string key) => Start + key + "/";
        const string Start = "garment-";
        // Whether it is the key of such an object. A model may use a similar name, but without an id.
        internal static bool IsInside(string key) => key.StartsWith(Start, StringComparison.Ordinal) &&
            key.IndexOf('/') is int end && end > Start.Length && Wardrobe.ValidId(key.Substring(Start.Length, end - Start.Length));

        public HandGrip Grip => new HandGrip { Kind = InHand && !off ? grip : GripKind.None,
            Thumb = Mathf.Clamp01(tight + thumb), Index = Mathf.Clamp01(tight + index), Others = Mathf.Clamp01(tight + others) };

        internal void GripLike(Garment other) =>
            (grip, tight, thumb, index, others) = (other.grip, other.tight, other.thumb, other.index, other.others);

        public bool ValidGrip() => (uint)grip <= (uint)GripKind.Pinch && tight >= 0 && tight <= 1 &&
            Mathf.Abs(thumb) <= MostApart && Mathf.Abs(index) <= MostApart && Mathf.Abs(others) <= MostApart;

        public Garment Copy() => (Garment)MemberwiseClone();

        internal void PlaceLike(Garment other)
        {
            (at, position, angles, scale, shared) = (other.at, other.position, other.angles, other.scale, other.shared);
            GripLike(other);
        }

        internal static bool ValidPlace(string at) => string.IsNullOrEmpty(at) || at == Beside ||
            Enum.TryParse(at, out HumanBodyBones bone) && bone >= 0 && bone < HumanBodyBones.LastBone && bone.ToString() == at;

        // Written so that a value that is no number fails too.
        internal bool ValidPlace() => ValidPlace(at) && ValidGrip() && position.sqrMagnitude <= Farthest * Farthest &&
            angles.sqrMagnitude <= 1e6f && (scale == 0 || (scale >= Smallest && scale <= Largest));

        internal bool Valid() => Wardrobe.ValidId(guid) && Wardrobe.ValidName(name) &&
            (string.IsNullOrEmpty(id) || Wardrobe.ValidId(id)) && ValidPlace();
    }

    // Puts clothes on the visual copy of a model. Neither source asset is changed.
    // Bones come first, while the model still has its original pose. The meshes follow once the model
    // has been measured, so clothes never influence hands or expressions.
    sealed partial class GarmentFit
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
            public readonly List<Joint> Joints = new List<Joint>();
            // Its middle, where that belongs, and how it is turned there at first. All in the model at rest.
            public Vector3 Pivot, Anchor;
            public Quaternion Turn = Quaternion.identity;
            public Vector3[] Points = Array.Empty<Vector3>();
            public bool Apart;
            public bool? HeadOnly;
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
            this.human = human;
            headRest = Rest(human(HumanBodyBones.Head));
            foreach (var garment in garments)
            {
                var asset = AvatarPreview.OpenGarment?.Invoke(garment.guid);
                if (!asset) throw new InvalidDataException(AvatarPreview.MissingFile);
                var item = new Item { Garment = garment, Asset = asset };
                if (garment.Placed) Attach(item);
                else Join(item);
                items.Add(item);
                // Physics treats the model itself as the owner of the chains.
                var nodes = new Dictionary<Transform, Transform>(item.Nodes) { [asset.transform] = top };
                joined?.Invoke(garment.Key, asset, nodes);
            }
        }

        static bool Drawn(Transform t) => t.TryGetComponent<Renderer>(out _);

        // The root only holds the clothes, whatever its name.
        static BoneNames Names(GameObject asset, IEnumerable<string> body) =>
            new BoneNames(asset.GetComponentsInChildren<Transform>(true).Where(t => t != asset.transform && !Drawn(t)).Select(t => t.name), body);

        void Join(Item item)
        {
            var asset = item.Asset.transform;
            var names = Names(item.Asset, body.Keys);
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
                    item.Joints.Add(new Joint { Bone = bone, Node = node, Name = source.name, Rest = Rest(bone), Target = top.worldToLocalMatrix * target });
                }
                item.Nodes.Add(source, node);
                foreach (Transform child in source) Visit(child, node, bone);
            }

            // Bones of the body merge by name. Others may only share a name by chance, so they also
            // need the same parent and place.
            Transform Match(Transform source, Transform joint, Matrix4x4 target)
            {
                var name = names.Plain(source.name);
                Vector3 position = target.GetColumn(3);
                if (names.Find(source.name) is string own && body.TryGetValue(own, out var bone) && used.Add(bone))
                {
                    if (Vector3.Distance(position, bone.position) > span * .05f) Loose = true;
                    return bone;
                }
                if (!joint) return null;
                foreach (Transform child in joint)
                    if (string.Equals(child.name, name, StringComparison.OrdinalIgnoreCase) && !Drawn(child) && !body.ContainsValue(child) &&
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

        static Transform Node(string prefix, Transform source, Transform parent)
        {
            var node = new GameObject(prefix + source.name).transform;
            node.gameObject.SetActive(source.gameObject.activeSelf);
            node.SetParent(parent, false);
            node.localPosition = source.localPosition;
            node.localRotation = source.localRotation;
            node.localScale = source.localScale;
            return node;
        }

        void Mark(Item item, Renderer source, Renderer copy)
        {
            var names = new Stack<string>();
            for (var t = source.transform; t != item.Asset.transform; t = t.parent) names.Push(t.name);
            Labels.Add(copy, new Label
            {
                Garment = item.Garment, Name = source.name,
                Key = Garment.Prefix(item.Garment.Key) + string.Join("/", names)
            });
        }

        // Someone else copies the components, all of them instead of only what the preview shows.
        // live is the one in the preview, which has measured the same clothes already.
        public void Fill(Action<GameObject, IReadOnlyDictionary<Transform, Transform>> copy, GarmentFit live)
        {
            foreach (var item in items)
            {
                var measured = live.Find(item.Garment.Key);
                (item.Pivot, item.Anchor, item.Turn) = (measured.Pivot, measured.Anchor, measured.Turn);
                // The components have to find the bones where they end up.
                Arrange(item);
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
                Measure(item);
                Arrange(item);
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
        // Without a place, clothes follow the skeleton, which only makes sense once for each of them.
        public bool Dress(Character character, Outfit on, string name, string guid, bool replace, string at = "",
            bool align = false, bool hideHair = false, GarmentKind kind = GarmentKind.Unset)
        {
            if (!UsesWardrobe || reload || on == null || !wardrobe.characters.Contains(character) ||
                !character.outfits.Contains(on) || (string.IsNullOrEmpty(at) && on.garments.Exists(g => g.guid == guid && !g.Placed))) return false;
            // The outfit may be another one than the worn one, where a prop was moved a moment ago.
            PassOn();
            var outfit = replace ? Revision(character, on) : CopyOf(character, on, name);
            var garment = new Garment { guid = guid ?? "", id = kind == GarmentKind.Prop ? Guid.NewGuid().ToString("N") : NewId(outfit, guid), kind = kind, at = at ?? "", name = Wardrobe.NewName(name, outfit.garments.Select(g => g.name)) };
            outfit.garments.Add(garment);
            if (!outfit.Valid()) return false;
            fitting = (outfit, garment.Key, align, hideHair);
            // The props were passed on above, before the copy was made.
            Choose(character, outfit);
            return true;
        }

        // Takes clothes out of the worn outfit for good.
        public void Undress(string key)
        {
            if (reload || worn.Outfit?.garments.Exists(g => g.Key == key) != true) return;
            var outfit = Revision(worn.Character, worn.Outfit);
            if (IsProp(outfit.garments.Find(g => g.Key == key))) leaving = (outfit, key);
            // Materials that nothing else uses go with the clothes.
            TakeOut(outfit, key);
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
        public void ShowGarment(string key, bool shown)
        {
            var garment = reload || Parts == null ? null : worn.Outfit?.garments.Find(g => g.Key == key);
            if (garment == null || garment.off == !shown) return;
            garment.off = !shown;
            Hair?.ShowGarments(worn.Outfit);
            ApplyParts(worn.Outfit);
            PictureLater();
            StoreWardrobe();
        }
    }
}
