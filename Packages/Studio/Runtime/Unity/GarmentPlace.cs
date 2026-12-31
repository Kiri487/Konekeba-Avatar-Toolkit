using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Where clothes and accessories are. Everything is worked out in the model at rest and handed to the bones,
    // so it can change at any time, whatever pose the model is in.
    sealed partial class GarmentFit
    {
        sealed class Joint
        {
            public Transform Bone, Node;
            public string Name;
            // From the model at rest to the bone, and where the node belongs before it is moved.
            public Matrix4x4 Rest, Target;
        }

        readonly Func<HumanBodyBones, Transform> human;
        readonly Matrix4x4 headRest;

        Matrix4x4 Rest(Transform bone) => bone.worldToLocalMatrix * top.localToWorldMatrix;
        static Vector3 Place(Matrix4x4 rest) => rest.inverse.GetColumn(3);

        // Where something was put, and not a part of the model itself.
        public bool IsPlace(Transform node) => items.Exists(i => i.Joints.Exists(j => j.Node == node && j.Node != j.Bone));

        public bool Has(string key) => Find(key) != null;

        // Asked in every frame.
        Item Find(string key)
        {
            foreach (var item in items)
                if (item.Garment.Key == key) return item;
            return null;
        }

        // Whether the skeleton of some clothes has names in common with that of the model.
        public static bool Follows(Dictionary<HumanBodyBones, string> body, GameObject asset) => Names(asset, body.Values).Count > 0;

        public static Dictionary<HumanBodyBones, string> BodyNames(Func<HumanBodyBones, Transform> human)
        {
            var names = new Dictionary<HumanBodyBones, string>();
            for (var id = HumanBodyBones.Hips; id < HumanBodyBones.LastBone; id++)
                if (human(id) is Transform bone && bone) names.Add(id, bone.name);
            return names;
        }

        // The same for a model that is not loaded. Null when its file does not tell.
        public static Dictionary<HumanBodyBones, string> BodyNames(Avatar avatar)
        {
            if (!avatar || !avatar.isHuman) return null;
            var names = new Dictionary<HumanBodyBones, string>();
            foreach (var bone in avatar.humanDescription.human ?? Array.Empty<HumanBone>())
                if (Array.IndexOf(HumanTrait.BoneName, bone.humanName) is int id && id >= 0 && !string.IsNullOrEmpty(bone.boneName))
                    names[(HumanBodyBones)id] = bone.boneName;
            return names.ContainsKey(HumanBodyBones.Head) ? names : null;
        }

        // Goes by what the meshes really follow. Hair often comes with a skeleton down to the feet.
        public static bool HeadOnly(Dictionary<HumanBodyBones, string> body, GameObject asset)
        {
            var names = Names(asset, body.Values);
            if (names.Count == 0) return false;
            var allowed = new HashSet<string>(new[] { HumanBodyBones.Head, HumanBodyBones.Neck }.Where(body.ContainsKey).Select(b => body[b]));
            var used = new HashSet<Transform>();
            foreach (var renderer in asset.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is SkinnedMeshRenderer skin) || !skin.sharedMesh || skin.bones.Length == 0) { used.Add(renderer.transform); continue; }
                if (!skin.sharedMesh.isReadable) { used.UnionWith(skin.bones.Where(b => b)); continue; }
                // Every read of the bones is a copy of all of them.
                var bones = skin.bones;
                foreach (var weight in skin.sharedMesh.GetAllBoneWeights())
                    if (weight.weight > .01f && weight.boneIndex < bones.Length && bones[weight.boneIndex]) used.Add(bones[weight.boneIndex]);
            }
            return used.Count > 0 && used.All(t =>
            {
                for (; t && t != asset.transform; t = t.parent) if (names.Find(t.name) is string own) return allowed.Contains(own);
                return false;
            });
        }

        // Not every model has a chest or shoulders. The next bone towards the hips takes their place.
        Transform Nearest(HumanBodyBones id)
        {
            for (int i = (int)id; i >= 0; i = HumanTrait.GetParentBone(i))
                if (human((HumanBodyBones)i) is Transform bone && bone) return bone;
            return human(HumanBodyBones.Hips);
        }

        // As one piece below a single bone, or below the model itself.
        void Attach(Item item)
        {
            var asset = item.Asset.transform;
            var id = item.Garment.IsBeside ? HumanBodyBones.LastBone : (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), item.Garment.at);
            var bone = item.Garment.IsBeside ? top : Nearest(id);
            var root = Node(item.Garment.name + "_", asset, bone);
            root.gameObject.SetActive(true);
            item.Nodes.Add(asset, root);
            foreach (Transform child in asset) Copy(child, root);
            var joint = new Joint
            {
                Bone = bone, Node = root, Name = asset.name, Rest = Rest(bone),
                Target = Matrix4x4.TRS(Vector3.zero, asset.localRotation, asset.localScale)
            };
            item.Joints.Add(joint);
            item.Apart = true;
            Set(joint, joint.Target);
            item.Anchor = Place(joint.Rest);
            if (!item.Garment.InHand) return;
            // In the palm. At rest the thumb points forward, which is up once the hand holds something.
            var finger = human(id == HumanBodyBones.LeftHand ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            if (finger) item.Anchor = (item.Anchor + Place(Rest(finger))) / 2;
            item.Turn = Quaternion.Euler(90, 0, 0);

            void Copy(Transform source, Transform parent)
            {
                var node = Node(item.Garment.name + "_", source, parent);
                item.Nodes.Add(source, node);
                foreach (Transform child in source) Copy(child, node);
            }
        }

        static void Set(Joint joint, Matrix4x4 target)
        {
            var local = joint.Rest * target;
            joint.Node.localPosition = local.GetColumn(3);
            joint.Node.localRotation = local.rotation;
            joint.Node.localScale = local.lossyScale;
        }

        // The bone that all of it follows most, for clothes with several.
        Joint Main(Item item)
        {
            var head = human(HumanBodyBones.Head);
            return item.Joints.Find(j => j.Bone == head) ?? item.Joints[0];
        }

        // From the model at rest to where that part of it is now.
        static Matrix4x4 Frame(Joint joint) => joint.Bone.localToWorldMatrix * joint.Rest;

        // While nothing has been moved yet.
        void Measure(Item item)
        {
            item.Points = Points(Labels.Where(l => l.Value.Garment == item.Garment).Select(l => l.Key), Frame(Main(item)).inverse);
            var area = new Bounds(item.Points.FirstOrDefault(), Vector3.zero);
            foreach (var point in item.Points) area.Encapsulate(point);
            item.Pivot = area.center;
            if (!item.Garment.Placed) item.Anchor = area.center;
            else if (item.Garment.IsBeside)
                item.Anchor = new Vector3(span * 1.5f + area.extents.x, Place(Rest(human(HumanBodyBones.Spine))).y, 0);
        }

        static Vector3[] Points(IEnumerable<Renderer> renderers, Matrix4x4 into)
        {
            var points = new List<Vector3>();
            var baked = new Mesh();
            try
            {
                foreach (var renderer in renderers)
                {
                    if (!renderer) continue;
                    var place = into * renderer.transform.localToWorldMatrix;
                    var mesh = renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                    if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh)
                    {
                        skin.BakeMesh(baked, true);
                        mesh = baked;
                    }
                    if (!mesh) continue;
                    if (mesh.isReadable) { foreach (var vertex in mesh.vertices) points.Add(place.MultiplyPoint3x4(vertex)); continue; }
                    var box = mesh.bounds;
                    for (int i = 0; i < 8; i++)
                        points.Add(place.MultiplyPoint3x4(box.center + Vector3.Scale(box.extents,
                            new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
            return points.ToArray();
        }

        // Other outfits of the same model may have the same clothes elsewhere.
        public void Arrange(IReadOnlyList<Garment> garments)
        {
            foreach (var garment in garments)
            {
                var item = Find(garment.Key);
                if (item == null) continue;
                item.Garment = garment;
                Arrange(item);
            }
        }

        void Arrange(Item item)
        {
            var garment = item.Garment;
            if (!item.Apart)
            {
                // Clothes that nobody moved stay one with the bones of the body.
                if (!garment.Moved) return;
                TakeApart(item);
            }
            var moved = Matrix4x4.TRS(item.Anchor + garment.position, Quaternion.Euler(garment.angles) * item.Turn, Vector3.one * garment.Size) *
                Matrix4x4.Translate(-item.Pivot);
            foreach (var joint in item.Joints) Set(joint, moved * joint.Target);
        }

        // Gives the clothes bones of their own below those of the body they had shared.
        void TakeApart(Item item)
        {
            item.Apart = true;
            var own = new Dictionary<Transform, Transform>();
            foreach (var joint in item.Joints.Where(j => j.Node == j.Bone))
            {
                if (!own.TryGetValue(joint.Bone, out var node))
                {
                    node = new GameObject(item.Garment.name + "_" + joint.Name).transform;
                    node.SetParent(joint.Bone, false);
                    own.Add(joint.Bone, node);
                }
                joint.Node = node;
            }
            var joints = new HashSet<Transform>(item.Joints.Select(j => j.Node));
            foreach (var source in item.Nodes.Keys.ToArray())
            {
                var node = item.Nodes[source];
                if (own.TryGetValue(node, out var apart)) item.Nodes[source] = apart;
                else if (!joints.Contains(node) && own.TryGetValue(node.parent, out apart)) node.SetParent(apart, false);
            }
            Transform Own(Transform bone) => bone && own.TryGetValue(bone, out var apart) ? apart : bone;
            foreach (var pair in Labels.Where(l => l.Value.Garment.Key == item.Garment.Key))
            {
                pair.Key.probeAnchor = Own(pair.Key.probeAnchor);
                if (!(pair.Key is SkinnedMeshRenderer skin)) continue;
                skin.bones = skin.bones.Select(Own).ToArray();
                skin.rootBone = Own(skin.rootBone);
            }
        }

        // Handles in the Scene View work in the model at rest, seen from where the part is now.
        public bool Handle(string key, out Matrix4x4 frame, out Vector3 anchor)
        {
            var item = Find(key);
            (frame, anchor) = (Matrix4x4.identity, item?.Anchor ?? Vector3.zero);
            if (item == null || !Main(item).Bone) return false;
            frame = Frame(Main(item));
            return true;
        }

        // Only what sits on the head can be compared with the hair of the model.
        public bool OnHead(string key)
        {
            var item = Find(key);
            if (item == null) return false;
            var head = human(HumanBodyBones.Head);
            if (item.Garment.Placed) return item.Joints[0].Bone == head;
            return item.HeadOnly ??= HeadOnly(BodyNames(human), item.Asset);
        }

        // Finds the place and size at which hair covers the head like the hair of the model does.
        public bool Align(string key, ModelParts parts, out Vector3 position, out float size)
        {
            (position, size) = (Vector3.zero, 1);
            if (!OnHead(key)) return false;
            var item = Find(key);
            var into = (human(HumanBodyBones.Head).localToWorldMatrix * headRest).inverse;
            var own = parts.Items.Where(p => p.Garment == null).ToArray();
            var middle = Place(headRest);
            float room = 1;
            var model = Points(own.Where(p => HairShape.IsHair(p.Name)).SelectMany(p => p.Renderers), into);
            if (!HairShape.Read(model, middle.x, out var there))
            {
                // No hair to go by. It has to lie a little outside of the head then.
                room = 1.08f;
                var head = Points(own.Where(p => PartGroups.Of(p.Name, out _) == PartGroup.Body).SelectMany(p => p.Renderers), into)
                    .Where(p => p.y > middle.y).ToArray();
                if (!HairShape.Read(head, middle.x, out there)) return false;
            }
            var turn = Quaternion.Euler(item.Garment.angles) * item.Turn;
            var points = item.Points.Select(p => turn * (p - item.Pivot)).ToArray();
            // Hair is made around the middle of its file. A dense bun on one side would pull any average away from it.
            float line = (turn * new Vector3(-item.Pivot.x, 0, 0)).x;
            int left = points.Count(p => p.x < line);
            bool centered = left > points.Length / 5 && left < points.Length * 4 / 5;
            if (!HairShape.Read(points, centered ? line : (float?)null, out var here)) return false;
            size = Mathf.Clamp(HairShape.Ratio(there, here) * room, Garment.Smallest, Garment.Largest);
            var crown = there.Crown + Vector3.up * (there.Depth * (room - 1) / 2);
            position = crown - here.Crown * size - item.Anchor;
            return true;
        }
    }
}
