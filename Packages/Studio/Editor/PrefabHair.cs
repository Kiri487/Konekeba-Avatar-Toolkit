using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Studio.Validation
{
    // Turns the PhysBones of a Prefab into HairMotion chains.
    public static class PrefabHair
    {
        // Serialized enum values.
        const string On = "1", WorldMotion = "1";
        const string Capsule = "1", Plane = "2";
        const string FollowFirst = "1", FollowAverage = "2";
        const string NoCollision = "0", FilteredCollision = "2";

        public static HairMotion Load(GameObject asset, Dictionary<Transform, Transform> copies, Animator animator)
        {
            var path = AssetDatabase.GetAssetPath(asset);
            // An FBX holds no physics of its author, so its chains are always inferred.
            bool plain = path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
            if (!plain && !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
            try
            {
                var protectedBones = MotionChains.Humanoid(animator);
                var motion = new HairMotion(copies[asset.transform]);
                var nodes = new Dictionary<long, Transform>();
                foreach (var t in asset.GetComponentsInChildren<Transform>(true))
                {
                    if (!copies.TryGetValue(t, out var copy)) continue;
                    if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(t, out string _, out long id)) nodes[id] = copy;
                    if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(t.gameObject, out string _, out id)) nodes[id] = copy;
                }
                var blocks = plain ? PrefabBlocks.Parse("") : PrefabBlocks.Load(path);
                // Hands are needed first because chains check whether they sit on one.
                motion.Hands = PrefabHands.Read(blocks, nodes, animator) ?? PrefabHands.Guess(animator) ?? motion.Hands;
                // PreviewAnimation already isolates controllers that write transforms.
                var reserved = new HashSet<Transform>();
                Read(blocks, nodes, motion, protectedBones, reserved);
                MotionChains.Infer(asset, animator, motion, protectedBones, reserved, copies);
                return motion.Count > 0 ? motion : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("PhysBone preview skipped: " + e.GetType().Name + ": " + e.Message);
                return null;
            }
        }

        public static HairMotion Read(string yaml, Dictionary<long, Transform> nodes, Transform avatar,
            HashSet<Transform> protectedBones)
        {
            var motion = new HairMotion(avatar);
            Read(PrefabBlocks.Parse(yaml), nodes, motion, protectedBones);
            return motion.Count > 0 ? motion : null;
        }

        static void Read(IEnumerable<(long id, PrefabBlock block)> blocks, Dictionary<long, Transform> nodes,
            HairMotion motion, HashSet<Transform> protectedBones, HashSet<Transform> reserved = null)
        {
            int unreadable = 0;
            // One damaged component must not disable the others.
            void Attempt(Action read)
            {
                try { read(); }
                catch (Exception e) when (PrefabBlock.Damaged(e)) { unreadable++; }
            }
            var obstacles = new Dictionary<long, HairMotion.Barrier>();
            var chains = new List<PrefabBlock>();
            foreach (var (id, block) in blocks)
            {
                var script = block.Field("m_Script");
                if (reserved != null && script == PrefabBlocks.Chain)
                    Attempt(() =>
                    {
                        MotionChains.Reserve(block.Root(nodes) ?? block.Host(nodes), reserved);
                        foreach (var skip in block.References("ignoreTransforms"))
                            if (nodes.TryGetValue(skip, out var ignored)) MotionChains.Reserve(ignored, reserved);
                    });
                if (block.Field("m_Enabled") != On || block.Lost(nodes)) continue;
                if (script == PrefabBlocks.Chain) chains.Add(block);
                else if (script == PrefabBlocks.Collider) Attempt(() => AddObstacle(id, block, nodes, obstacles));
            }

            // Keep a single writer, giving the last declaration priority.
            chains.Reverse();
            foreach (var chain in chains) Attempt(() => AddChain(chain, nodes, obstacles, motion, protectedBones));
            if (unreadable > 0) Debug.LogWarning("PhysBones skipped: " + unreadable);
        }

        static void AddObstacle(long id, PrefabBlock b, Dictionary<long, Transform> nodes,
            Dictionary<long, HairMotion.Barrier> obstacles)
        {
            var anchor = b.Root(nodes);
            if (!anchor || !Active(b.Host(nodes))) return;
            var shape = b.Field("shapeType");
            obstacles[id] = new HairMotion.Barrier
            {
                anchor = anchor, center = b.Vector("position"), rotation = b.Rotation("rotation"),
                plane = shape == Plane, inside = b.Field("insideBounds") == On, spheres = b.Field("bonesAsSpheres") == On,
                radius = Mathf.Max(0, b.Get("radius")), height = shape == Capsule ? b.Get("height") : 0
            };
        }

        static void AddChain(PrefabBlock b, Dictionary<long, Transform> nodes, Dictionary<long, HairMotion.Barrier> obstacles,
            HairMotion motion, HashSet<Transform> protectedBones)
        {
            var root = b.Root(nodes);
            if (!root || !Active(b.Host(nodes))) return;
            var ignored = new HashSet<Transform>(b.References("ignoreTransforms").Where(nodes.ContainsKey).Select(id => nodes[id]));
            var end = b.Vector("endpointPosition");
            string branch = b.Field("multiChildType");
            Transform[] Children(Transform t) => t.Cast<Transform>()
                .Where(c => !ignored.Contains(c) && !protectedBones.Contains(c)).ToArray();
            int Depth(Transform t) => 1 + Children(t).Select(Depth).DefaultIfEmpty(0).Max();
            // Curves span the moving bones. A leaf only moves when it has an endpoint.
            var settings = Settings(b, Depth(root) - (end == Vector3.zero ? 2 : 1));
            var barriers = b.References("colliders").Where(obstacles.ContainsKey).Select(id => obstacles[id]).ToArray();
            // Accessories on a hand would touch it all the time.
            bool hands = AllowsOwnHands(b) && !motion.Hands.Any(h => h.anchor && root.IsChildOf(h.anchor));
            var part = PrefabAdapter.ClassifyMotion(root, root.root);
            Visit(root, 0);

            void Visit(Transform t, int level)
            {
                if (protectedBones.Contains(t)) return;
                var children = Children(t);
                // By default a branching bone stays still, First follows one child, Average their centre.
                if (children.Length <= 1 || branch == FollowFirst || branch == FollowAverage)
                {
                    var tip = children.Length == 0 ? end : branch != FollowAverage ? children[0].localPosition :
                        children.Aggregate(Vector3.zero, (sum, c) => sum + c.localPosition) / children.Length;
                    var p = settings(level);
                    p.part = part == MotionPart.Other ? PrefabAdapter.ClassifyMotion(t, root.parent) : part;
                    p.barriers = barriers;
                    p.hands = hands;
                    motion.Add(t, tip, p);
                }
                foreach (var child in children) Visit(child, level + 1);
            }
        }

        static bool AllowsOwnHands(PrefabBlock b)
        {
            var allow = b.Field("allowCollision");
            return allow != NoCollision &&
                (allow != FilteredCollision || b.Section("collisionFilter").Field("allowSelf") != "0");
        }

        // Reads all values at once, so a damaged component fails before any bone is added.
        // last is the level of the deepest moving bone. The result gives the values of a bone by its level.
        static Func<int, HairMotion.Parameters> Settings(PrefabBlock b, int last)
        {
            var pull = b.Parameter("pull");
            var spring = b.Parameter("spring");
            var stiffness = b.Parameter("stiffness");
            var gravity = b.Parameter("gravity");
            var falloff = b.Parameter("gravityFalloff");
            var immobile = b.Parameter("immobile");
            var radius = b.Parameter("radius");
            var pitch = b.Parameter("maxAngleX");
            var yaw = b.Parameter("maxAngleZ");
            var tilt = b.Field("limitRotation") == "" ? Vector3.zero : b.Vector("limitRotation");
            var tiltX = b.Curve("limitRotationX");
            var tiltY = b.Curve("limitRotationY");
            var tiltZ = b.Curve("limitRotationZ");
            bool world = b.Field("immobileType") == WorldMotion;
            // Enum values match the serialized limitType. Unknown values fall back to no limit.
            var limit = int.TryParse(b.Field("limitType"), out int type) && type > 0 && type < 4 ?
                (HairMotion.Limit)type : HairMotion.Limit.None;
            // The radius curve spans the joints instead, so a bone has one radius at its root and one at its tip.
            float Radius(int joint) => Mathf.Max(0, radius((float)joint / Math.Max(1, last + 1)));
            return level =>
            {
                float u = (float)level / Math.Max(1, last);
                return new HairMotion.Parameters
                {
                    pull = Mathf.Clamp01(pull(u)), spring = Mathf.Clamp01(spring(u)), stiffness = Mathf.Clamp01(stiffness(u)),
                    gravity = Mathf.Clamp(gravity(u), -1, 1), falloff = Mathf.Clamp01(falloff(u)), immobile = Mathf.Clamp01(immobile(u)),
                    world = world,
                    rootRadius = Radius(level), radius = Radius(level + 1),
                    limit = limit, angle = Mathf.Clamp(pitch(u), 0, 180), yaw = Mathf.Clamp(yaw(u), 0, 90),
                    limitRotation = Vector3.Scale(tilt, new Vector3(tiltX(u), tiltY(u), tiltZ(u)))
                };
            };
        }

        static bool Active(Transform t)
        {
            for (; t; t = t.parent)
            {
                // The copy is still assembled under an inactive preview root.
                if (!t.parent) return true;
                if (!t.gameObject.activeSelf) return false;
            }
            return true;
        }
    }
}
