using System.Collections.Generic;
using UnityEngine;

namespace Studio.Validation
{
    // Files with bones only do not say how the body looks at rest. Unity takes the first moment of the movement for it
    // and stretches the arms, but hands, fingers and shins stay as they were, and everything after is off by that much.
    // This puts the skeleton into a real T-pose, with the palms down and the fingers straight.
    internal static class MotionRest
    {
        const float Bent = .3f, Slack = 15;

        public static HumanDescription Straighten(Animator body, HumanDescription human)
        {
            Transform Bone(HumanBodyBones id) => body.GetBoneTransform(id);
            Transform Of(string side, string part) => Bone((HumanBodyBones)System.Enum.Parse(typeof(HumanBodyBones), side + part));
            Vector3 To(Transform a, Transform b) => (b.position - a.position).normalized;
            void Aim(Transform bone, Transform next, Vector3 to, float slack = 0)
            {
                if (!bone || !next) return;
                Quaternion.FromToRotation(To(bone, next), to).ToAngleAxis(out float angle, out var axis);
                if (angle > slack) bone.rotation = Quaternion.AngleAxis(angle - slack, axis) * bone.rotation;
            }
            // Turns a bone about its length until one of its directions points as given.
            void Roll(Transform bone, Vector3 length, Vector3 from, Vector3 to) =>
                bone.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(Vector3.ProjectOnPlane(from, length), Vector3.ProjectOnPlane(to, length), length), length) * bone.rotation;

            // Elbows and knees show how upper arms and thighs are turned, as long as they are bent.
            var hinges = new Dictionary<Transform, Vector3>();
            foreach (var side in new[] { "Left", "Right" })
                foreach (var (upper, lower, end) in new[] { ("UpperArm", "LowerArm", "Hand"), ("UpperLeg", "LowerLeg", "Foot") })
                {
                    Transform a = Of(side, upper), b = Of(side, lower);
                    var hinge = Vector3.Cross(To(a, b), To(b, Of(side, end)));
                    if (hinge.magnitude > Bent) hinges[a] = a.InverseTransformDirection(hinge);
                }

            var bones = new Dictionary<string, Transform>();
            foreach (var t in body.GetComponentsInChildren<Transform>()) if (!bones.ContainsKey(t.name)) bones.Add(t.name, t);
            foreach (var s in human.skeleton)
                if (bones.TryGetValue(s.name, out var t) && t != body.transform) (t.localPosition, t.localRotation, t.localScale) = (s.position, s.rotation, s.scale);

            // Upright, facing the front.
            var hips = Bone(HumanBodyBones.Hips);
            var right = Vector3.ProjectOnPlane(To(Of("Left", "UpperLeg"), Of("Right", "UpperLeg")), Vector3.up);
            hips.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(right, Vector3.right, Vector3.up), Vector3.up) * hips.rotation;
            var spine = new List<Transform>();
            foreach (var id in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck })
                if (Bone(id)) spine.Add(Bone(id));
            for (int i = 0; i + 1 < spine.Count; i++) Aim(spine[i], spine[i + 1], Vector3.up, Slack);

            foreach (var side in new[] { "Left", "Right" })
            {
                bool left = side == "Left";
                var along = left ? Vector3.left : Vector3.right;
                Transform upper = Of(side, "UpperArm"), lower = Of(side, "LowerArm"), hand = Of(side, "Hand");
                Aim(upper, lower, along);
                if (hinges.TryGetValue(upper, out var elbow)) Roll(upper, along, upper.TransformDirection(elbow), left ? Vector3.up : Vector3.down);
                Aim(lower, hand, along);
                Transform index = Of(side, "IndexProximal"), little = Of(side, "LittleProximal");
                if (index && little)
                {
                    var knuckles = new GameObject().transform;
                    knuckles.position = (index.position + little.position) / 2;
                    knuckles.SetParent(hand, true);
                    Aim(hand, knuckles, along);
                    Object.DestroyImmediate(knuckles.gameObject);
                    // The forearm turns the palm, as it does in the body.
                    Roll(lower, along, index.position - little.position, Vector3.forward);
                }
                foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    var to = finger == "Thumb" ? (along + Vector3.forward).normalized : along;
                    Transform a = Of(side, finger + "Proximal"), b = Of(side, finger + "Intermediate"), c = Of(side, finger + "Distal");
                    Aim(a, b, to);
                    Aim(b, c, to);
                    if (c && c.childCount > 0) Aim(c, c.GetChild(0), to);
                }

                Transform thigh = Of(side, "UpperLeg"), shin = Of(side, "LowerLeg"), foot = Of(side, "Foot"), toes = Of(side, "Toes");
                Aim(thigh, shin, Vector3.down);
                if (hinges.TryGetValue(thigh, out var knee)) Roll(thigh, Vector3.down, thigh.TransformDirection(knee), Vector3.right);
                Aim(shin, foot, Vector3.down);
                Aim(foot, toes, new Vector3(0, -.5f, .85f).normalized);
            }

            for (int i = 0; i < human.skeleton.Length; i++)
                if (bones.TryGetValue(human.skeleton[i].name, out var t) && t != body.transform) human.skeleton[i].rotation = t.localRotation;
            return human;
        }
    }
}
