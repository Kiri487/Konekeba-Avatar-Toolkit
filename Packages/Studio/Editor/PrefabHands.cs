using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Palm and finger capsules that may push PhysBone chains.
    public static class PrefabHands
    {
        // The shapes saved with the avatar. Parts without saved values are sized from the bones.
        // Null means the text holds no avatar.
        public static HairMotion.Barrier[] Read(string yaml, Dictionary<long, Transform> nodes, Animator animator) =>
            Read(PrefabBlocks.Parse(yaml), nodes, animator);

        internal static HairMotion.Barrier[] Read(IEnumerable<(long id, PrefabBlock block)> blocks,
            Dictionary<long, Transform> nodes, Animator animator)
        {
            var avatar = blocks.Select(b => b.block).FirstOrDefault(b => b.Field("m_Script") == PrefabBlocks.Descriptor);
            return avatar == null ? null : Collect(avatar, nodes, animator);
        }

        // Sizes every part from the bones. Null means there are no humanoid hands.
        public static HairMotion.Barrier[] Guess(Animator animator) =>
            MotionChains.GuessHands(animator);

        static HairMotion.Barrier[] Collect(PrefabBlock avatar, Dictionary<long, Transform> nodes, Animator animator)
        {
            var shapes = new List<HairMotion.Barrier>();
            foreach (var side in new[] { "L", "R" })
            {
                int offset = side == "L" ? 0 : HumanBodyBones.RightThumbProximal - HumanBodyBones.LeftThumbProximal;
                Part("collider_hand" + side, Bone(side == "L" ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand),
                    Bone(HumanBodyBones.LeftMiddleProximal + offset), false);
                var tip = HumanBodyBones.LeftIndexDistal + offset;
                foreach (var name in new[] { "Index", "Middle", "Ring", "Little" })
                {
                    Part("collider_finger" + name + side, Bone(tip), null, true);
                    // Each finger has three bones.
                    tip += 3;
                }
            }
            return shapes.ToArray();

            Transform Bone(HumanBodyBones b) => animator && animator.isHuman ? animator.GetBoneTransform(b) : null;

            void Part(string key, Transform bone, Transform next, bool isFinger)
            {
                // One damaged part must not disable the others.
                try
                {
                    var saved = avatar?.Section(key);
                    if (saved?.Field("state") == Disabled) return;
                    var at = saved?.Link("transform", nodes);
                    if (at && saved.Get("radius") > 0) Saved(saved, at, isFinger);
                    else if (bone) Sized(bone, next, isFinger);
                }
                catch (Exception e) when (PrefabBlock.Damaged(e)) { }
            }
            void Saved(PrefabBlock saved, Transform at, bool isFinger)
            {
                float size = Mathf.Max(Mathf.Abs(at.lossyScale.x), Mathf.Abs(at.lossyScale.y), Mathf.Abs(at.lossyScale.z));
                float radius = saved.Get("radius") * size, height = saved.Get("height") * size;
                if (isFinger) Finger(at, radius, height);
                else Shape(at, at.TransformPoint(saved.Vector("position")), at.rotation * saved.Rotation("rotation"), radius, height);
            }
            void Sized(Transform bone, Transform next, bool isFinger)
            {
                if (isFinger)
                {
                    float length = Vector3.Distance(bone.position, bone.parent.position);
                    Finger(bone, length * .4f, length * 1.4f);
                    return;
                }
                // Without finger bones the palm is guessed from the forearm.
                var along = next ? next.position - bone.position : (bone.position - bone.parent.position) * .35f;
                Shape(bone, bone.position + along * .5f, Quaternion.FromToRotation(Vector3.up, along), along.magnitude * .3f, along.magnitude);
            }
            // A finger capsule starts at the joint before its Transform and points towards it.
            void Finger(Transform tip, float radius, float height)
            {
                var start = tip.parent.position;
                var along = (tip.position - start).normalized;
                Shape(tip.parent, start + along * height * .5f, Quaternion.FromToRotation(Vector3.up, along), radius, height);
            }
            void Shape(Transform anchor, Vector3 centre, Quaternion rotation, float radius, float height)
            {
                float scale = Mathf.Abs(anchor.lossyScale.y);
                if (!(radius > 0) || !(scale > 1e-6f)) return;
                shapes.Add(new HairMotion.Barrier { anchor = anchor, center = anchor.InverseTransformPoint(centre),
                    rotation = Quaternion.Inverse(anchor.rotation) * rotation, radius = radius / scale, height = height / scale });
            }
        }

        const string Disabled = "2";
    }
}
