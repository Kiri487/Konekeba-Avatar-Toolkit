using System;
using UnityEngine;

namespace Studio
{
    // Positions in metres, fixed palm orientation. The offset is wrist to contact surface in world space.
    public sealed class PalmRig : MonoBehaviour
    {
        // Both the procedural test chain and the Humanoid adapter use this geometry.
        public static void SolveTwoBone(Vector3 origin, Vector3 goal, float upper, float lower,
            Vector3 pole, out Vector3 elbow, out Vector3 wrist)
        {
            Vector3 delta = goal - origin;
            float length = delta.magnitude;
            Vector3 axis = length > 1e-6f ? delta / length : Vector3.forward;
            float d = Mathf.Clamp(length, Mathf.Abs(upper - lower), upper + lower);
            Vector3 bend = Vector3.ProjectOnPlane(pole, axis);
            if (bend.sqrMagnitude < 1e-8f)
                bend = Vector3.Cross(axis, Mathf.Abs(axis.x) < .9f ? Vector3.right : Vector3.up);
            float along = d == 0 ? 0 : (upper*upper - lower*lower + d*d) / (2*d);
            float height = Mathf.Sqrt(Mathf.Max(0, upper*upper - along*along));
            elbow = origin + axis * along + bend.normalized * height;
            wrist = origin + axis * d;
        }

        public static bool CanContact(Vector3 left, Vector3 right, Vector3 bodyRight,
            bool intent, float threshold) =>
            intent && Vector3.Dot(right - left, bodyRight) >= 0 &&
            (left - right).sqrMagnitude <= threshold * threshold;

        public sealed class Arm
        {
            public readonly Transform Shoulder, Elbow, Wrist, Palm;
            public readonly float Upper, Lower;
            public readonly Vector3 Offset;
            public bool Reachable { get; private set; }

            public Arm(Transform parent, string side, Vector3 shoulder, float upper, float lower, Vector3 offset)
            {
                if (!(upper > 0 && lower > 0)) throw new ArgumentOutOfRangeException();
                Upper = upper;
                Lower = lower;
                Offset = offset;
                Shoulder = Joint(parent, side);
                Shoulder.position = shoulder;
                Elbow = Joint(Shoulder, "Elbow");
                Wrist = Joint(Elbow, "Wrist");
                Palm = Joint(Wrist, "Palm");
            }

            static Transform Joint(Transform parent, string name)
            {
                var joint = new GameObject(name).transform;
                joint.SetParent(parent, false);
                return joint;
            }

            public bool CanReach(Vector3 target)
            {
                float distance = (target - Offset - Shoulder.position).magnitude;
                return distance <= Upper + Lower && distance >= Mathf.Abs(Upper - Lower);
            }

            internal void Solve(Vector3 target, Vector3 pole)
            {
                Reachable = CanReach(target);
                SolveTwoBone(Shoulder.position, target - Offset, Upper, Lower, pole,
                    out var elbow, out var wrist);
                Elbow.position = elbow;
                Wrist.position = wrist;
                Palm.position = Wrist.position + Offset;
            }
        }

        public Arm Left, Right;
        public bool Contact { get; private set; }
        public int TargetFrame { get; private set; } = -1;
        public int AppliedFrame { get; private set; } = -1;
        Vector3 left, right;

        public void Prepare(Vector3 l, Vector3 r, bool intent)
        {
            if (GetComponentInParent<Animator>())
                throw new NotSupportedException("Procedural rig requires exclusive ownership without Animator.");
            var midpoint = (l + r) * .5f;
            Contact = CanContact(l, r, Vector3.right, intent, .04f) &&
                      Left.CanReach(midpoint) && Right.CanReach(midpoint);
            left = Contact ? midpoint : l;
            right = Contact ? midpoint : r;
            TargetFrame = Time.frameCount;
        }

        void LateUpdate()
        {
            if (TargetFrame != Time.frameCount || AppliedFrame == TargetFrame) return;
            Left.Solve(left, Vector3.down + Vector3.left);
            Right.Solve(right, Vector3.down + Vector3.right);
            AppliedFrame = TargetFrame;
        }
    }
}
