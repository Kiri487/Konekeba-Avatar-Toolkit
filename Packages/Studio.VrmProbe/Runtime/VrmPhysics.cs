using System;
using System.Collections.Generic;
using UnityEngine;
using VRM;

namespace Studio.Validation
{
    // Only called on the instance created by the VRM 0.x loader.
    internal static class VrmPhysics
    {
        internal static HairMotion Build(GameObject model, Animator animator)
        {
            var motion = new HairMotion(model.transform);
            motion.Hands = MotionChains.GuessHands(animator) ?? motion.Hands;
            var humanoid = MotionChains.Humanoid(animator);
            var reserved = new HashSet<Transform>();
            var roots = new HashSet<Transform>();
            var springs = model.GetComponentsInChildren<VRMSpringBone>(true);
            foreach (var spring in springs)
                foreach (var root in spring.RootBones)
                    if (root && root.IsChildOf(model.transform)) roots.Add(root);

            foreach (var spring in springs)
            {
                // Stop UniVRM before the first LateUpdate, even for an empty group.
                bool enabled = spring.enabled && spring.gameObject.activeSelf;
                spring.enabled = false;
                if (spring.RootBones.Count == 0) continue;
                var obstacles = Barriers(spring.ColliderGroups);
                foreach (var root in spring.RootBones)
                {
                    if (!root || !roots.Contains(root)) continue;
                    MotionChains.Reserve(root, reserved);
                    if (!enabled) continue;
                    Add(root, spring, obstacles);
                }
            }
            MotionChains.Infer(model, animator, motion, humanoid, reserved);
            return motion.Count > 0 ? motion : null;

            void Add(Transform bone, VRMSpringBone spring, HairMotion.Barrier[] obstacles)
            {
                if (humanoid.Contains(bone) || bone == model.transform || !bone.gameObject.activeSelf) return;
                // Each declared root owns its branch. A nested root has its own settings.
                Vector3 end = Vector3.zero;
                foreach (Transform child in bone)
                {
                    if (humanoid.Contains(child)) continue;
                    if (end == Vector3.zero) end = child.localPosition;
                    if (!roots.Contains(child)) Add(child, spring, obstacles);
                }
                if (bone.childCount == 0)
                {
                    // A virtual tip lets a weighted terminal bone rotate without adding a Transform.
                    var offset = Vector3.ClampMagnitude(bone.position - bone.parent.position, .07f);
                    end = bone.InverseTransformVector(offset);
                }
                // Bound stiff presets and damp the rebound that accumulates along long chains.
                float stiffness = Mathf.Max(0, spring.m_stiffnessForce);
                float rebound = 1 - Mathf.Clamp01(spring.m_dragForce);
                float radius = Mathf.Max(0, spring.m_hitRadius);
                motion.Add(bone, end, new HairMotion.Parameters
                {
                    part = PrefabAdapter.ClassifyMotion(bone, model.transform),
                    pull = stiffness / (.75f + stiffness), spring = rebound * rebound,
                    gravity = spring.m_gravityDir == Vector3.zero ? 0 : Mathf.Clamp01(spring.m_gravityPower), gravityDirection = spring.m_gravityDir.normalized,
                    center = spring.m_center && !spring.m_center.IsChildOf(bone) ? spring.m_center : null,
                    radius = radius, rootRadius = radius, barriers = obstacles, hands = true
                });
            }
        }

        static HairMotion.Barrier[] Barriers(VRMSpringBoneColliderGroup[] groups)
        {
            if (groups == null) return Array.Empty<HairMotion.Barrier>();
            var shapes = new List<HairMotion.Barrier>();
            foreach (var group in groups)
            {
                if (!group || !group.enabled || group.Colliders == null) continue;
                foreach (var sphere in group.Colliders)
                {
                    if (sphere == null || !(sphere.Radius > 0)) continue;
                    shapes.Add(new HairMotion.Barrier
                    {
                        anchor = group.transform, center = sphere.Offset, rotation = Quaternion.identity,
                        radius = sphere.Radius, spheres = true
                    });
                }
            }
            return shapes.ToArray();
        }
    }
}
