using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Runs on a preview instance. Prefabs and clothing supply their source-to-instance map.
    public static class MotionChains
    {
        public static HashSet<Transform> Humanoid(Animator animator)
        {
            var bones = new HashSet<Transform>();
            if (animator && animator.isHuman)
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                {
                    var bone = animator.GetBoneTransform((HumanBodyBones)i);
                    if (bone) bones.Add(bone);
                }
            return bones;
        }

        // Keep a whole declared subtree out of inference, including ignored or disabled branches.
        public static void Reserve(Transform root, HashSet<Transform> reserved)
        {
            if (!root || !reserved.Add(root)) return;
            foreach (Transform child in root) Reserve(child, reserved);
        }

        public static void Infer(GameObject asset, Animator animator, HairMotion motion, HashSet<Transform> humanoid,
            HashSet<Transform> reserved, Dictionary<Transform, Transform> copies = null)
        {
            Transform Map(Transform source) => copies == null ? source :
                copies.TryGetValue(source, out var target) ? target : null;
            var skin = new HashSet<Transform>(asset.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(r => r.bones));
            var shoulders = new List<HairMotion.Barrier>();
            var legs = new List<HairMotion.Barrier>();
            void Capsule(List<HairMotion.Barrier> list, HumanBodyBones a, HumanBodyBones b, float width)
            {
                if (!animator || !animator.isHuman) return;
                var origin = animator.GetBoneTransform(a);
                var end = animator.GetBoneTransform(b);
                if (!origin || !end) return;
                var delta = origin.InverseTransformPoint(end.position);
                if (delta.sqrMagnitude < 1e-8f) return;
                list.Add(new HairMotion.Barrier { anchor = origin, center = delta * .5f,
                    rotation = Quaternion.FromToRotation(Vector3.up, delta), radius = delta.magnitude * width,
                    height = delta.magnitude * (1 + width * 2), spheres = true });
            }
            Capsule(shoulders, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, .2f);
            Capsule(legs, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, .16f);
            Capsule(legs, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, .16f);
            var shoulderShapes = shoulders.ToArray();
            var legShapes = legs.ToArray();
            foreach (var src in skin)
            {
                if (!src || src.childCount != 1) continue;
                var bone = Map(src);
                var end = Map(src.GetChild(0));
                if (!bone || !end || end.parent != bone || humanoid.Contains(bone) || humanoid.Contains(end) ||
                    reserved.Contains(bone) || reserved.Contains(end)) continue;
                var part = PrefabAdapter.ClassifyMotion(src, asset.transform);
                if (part == MotionPart.Other) continue;
                bool ear = part == MotionPart.Ears;
                motion.Add(bone, end.localPosition, new HairMotion.Parameters
                {
                    automatic = true, part = part, pull = ear ? .65f : part == MotionPart.Hair ? .45f : .32f,
                    spring = ear ? .55f : .35f, hands = true,
                    limit = HairMotion.Limit.Angle, angle = ear ? 18 : part == MotionPart.Tail ? 55 : 32,
                    radius = end.localPosition.magnitude * .12f,
                    barriers = part == MotionPart.Skirt ? legShapes : part == MotionPart.Hair ? shoulderShapes : null
                });
            }
        }

        public static HairMotion.Barrier[] GuessHands(Animator animator)
        {
            if (!animator || !animator.isHuman) return null;
            var hands = new List<HairMotion.Barrier>();
            foreach (bool left in new[] { true, false })
            {
                var palm = animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                if (!palm) continue;
                var middle = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                var reach = middle ? middle.position - palm.position : (palm.position - palm.parent.position) * .35f;
                Add(palm, reach, .3f);
                var tip = left ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal;
                for (int i = 0; i < 4; i++, tip += 3)
                {
                    var finger = animator.GetBoneTransform(tip);
                    if (finger && finger.parent) Add(finger.parent, (finger.position - finger.parent.position) * 1.4f, .4f / 1.4f);
                }
            }
            return hands.ToArray();

            void Add(Transform anchor, Vector3 reach, float width)
            {
                float scale = Mathf.Abs(anchor.lossyScale.y);
                if (scale < 1e-6f || reach.sqrMagnitude < 1e-10f) return;
                float height = reach.magnitude / scale;
                hands.Add(new HairMotion.Barrier { anchor = anchor, center = anchor.InverseTransformVector(reach * .5f),
                    rotation = Quaternion.Inverse(anchor.rotation) * Quaternion.FromToRotation(Vector3.up, reach),
                    height = height, radius = height * width });
            }
        }
    }
}
