using System;
using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        public sealed partial class Arm
        {
            public readonly Transform Shoulder, Upper, Lower, Hand;
            public Transform Target { get; private set; }
            Vector3 idleTarget;
            // Root translation also sets Transform.hasChanged. Only an edit
            // relative to the avatar should activate manual IK.
            public bool TargetMoved => Target.localPosition != idleTarget;

            public void FollowPalm()
            {
                if (Error > .000001f) Target.position = Palm;
                idleTarget = Target.localPosition;
                Target.hasChanged = false;
            }
            public readonly float A, B;
            public float Reach => A + B;
            const float MaxFlexion = 155 * Mathf.Deg2Rad;
            internal float MinimumReachSquared => A*A + B*B + 2*A*B*Mathf.Cos(MaxFlexion);
            public float DepthMm, LengthMm;
            public float Error => Vector3.Distance(Palm, Target.position);
            public Vector3 Palm => Hand.position + Frame * Offset;
            public Vector3 Normal => Frame * Vector3.up;
            public bool Limited { get; private set; }
            public Vector3 Bend { get; private set; }
            public Quaternion Aim;
            readonly Quaternion upperRest, lowerRest, handRest, frameInHand;
            readonly Quaternion upperInPlane, lowerInPalm;
            readonly Vector3 lowerAxis, upperAxis;
            public readonly Quaternion RestFrame;
            readonly Vector3 side, ahead;
            readonly Quaternion parentBind, torsoBind;
            readonly Vector3 bindBend;
            Quaternion previousParent;
            public readonly ArmMotion Motion = new ArmMotion();
            public readonly HandArticulation Fingers;
            internal IndexConstraint indexProjection;
            internal readonly HandProjection projection = new HandProjection();
            public bool ProjectingHand => indexProjection.Whole && IndexRegion != ProjectionRegion.None;
            public ProjectionRegion IndexRegion => indexProjection.Active;
            public float IndexWeight => indexProjection.Weight;
            public Vector3 WristTarget { get; private set; }
            const float PalmShare = .84f;
            readonly float palmLength, halfThickness;
            internal float PadSize => palmLength;
            Quaternion Frame => Hand.rotation * frameInHand;
            Vector3 Offset => new Vector3(0, halfThickness + DepthMm * .001f, palmLength + LengthMm * .001f);
            Vector3 axis;
            internal float padWeight;
            internal Vector3 lastPad;

            public Arm(Func<HumanBodyBones, Transform> lookup, bool left, Vector3 right)
            {
                Transform Bone(HumanBodyBones l, HumanBodyBones r)
                {
                    var t = lookup(left ? l : r);
                    if (!t) throw new InvalidOperationException("Missing " + (left ? l : r));
                    return t;
                }
                Shoulder = Bone(HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder);
                Upper = Bone(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm);
                Lower = Bone(HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm);
                Hand = Bone(HumanBodyBones.LeftHand, HumanBodyBones.RightHand);
                Transform Optional(HumanBodyBones id)
                {
                    try { return lookup(id); }
                    catch (System.Collections.Generic.KeyNotFoundException) { return null; }
                }
                // Keep P04's exact references where possible. With incomplete hands use
                // the outermost remaining pair instead of dropping both arm chains.
                Transform index = null, little = null;
                int first = (int)(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                int low = 0, high = 0;
                for (int i = 0; i < 4; i++)
                {
                    var bone = Optional((HumanBodyBones)(first+3*i));
                    if (!bone || !bone.IsChildOf(Hand)) continue;
                    if (!index) { index = bone; low = i; }
                    little = bone;
                    high = i;
                }
                if (!Shoulder.parent || !Upper.IsChildOf(Shoulder) || !Lower.IsChildOf(Upper) || !Hand.IsChildOf(Lower))
                    throw new InvalidOperationException("Invalid arm chain");
                A = Vector3.Distance(Upper.position, Lower.position);
                B = Vector3.Distance(Lower.position, Hand.position);
                var across = high > low ? (index.position-little.position) * (3f/(high-low)) :
                    Vector3.Cross(right, Vector3.up).normalized * B * .15f;
                var fingers = high > low ? (index.position + little.position)*.5f - Hand.position +
                    across * ((low+high-3)/6f) : (Hand.position-Lower.position)*.3f;
                var normal = Vector3.Cross(across, fingers) * (left ? 1 : -1);
                if (A < .001f || B < .001f || normal.sqrMagnitude < 1e-12f)
                    throw new InvalidOperationException("Invalid arm dimensions");
                frameInHand = Quaternion.Inverse(Hand.rotation) * Quaternion.LookRotation(fingers, normal);
                // Estimate the distal palm pad from skeletal proportions alone. Clothing
                // may be skinned to the same hand and finger bones as the body.
                palmLength = fingers.magnitude * PalmShare;
                halfThickness = across.magnitude * .254f;
                side = left ? -right : right;
                ahead = Vector3.Cross(right, Vector3.up);
                upperRest = Upper.localRotation;
                lowerRest = Lower.localRotation;
                handRest = Hand.localRotation;
                parentBind = Upper.parent.rotation;
                torsoBind = Shoulder.parent.rotation;
                var restWrist = Hand.position;
                var bindAxis = (restWrist - Upper.position).normalized;
                if (bindAxis == Vector3.zero) throw new InvalidOperationException("Invalid wrist origin");
                bindBend = Vector3.ProjectOnPlane(Mathf.Abs(bindAxis.y) > .99f ? side : Vector3.down, bindAxis).normalized;
                var plane = Vector3.Cross(bindAxis, bindBend);
                upperInPlane = Quaternion.Inverse(Quaternion.LookRotation(Lower.position - Upper.position, plane)) * Upper.rotation;
                RestFrame = Frame;
                lowerInPalm = Quaternion.Inverse(RestFrame) * Lower.rotation;
                upperAxis = Quaternion.Inverse(Upper.rotation) * (Lower.position - Upper.position).normalized;
                lowerAxis = Quaternion.Inverse(Lower.rotation) * (restWrist - Lower.position).normalized;
                Fingers = new HandArticulation(this, left, Optional);
            }

            public void AimTogether()
            {
                Aim = Quaternion.LookRotation(Vector3.up, -side);
            }

            public void Bind(Transform parent, string name)
            {
                Target = new GameObject(name).transform;
                Target.SetParent(parent, false);
                Reset();
            }

            public void Reset()
            {
                LeaveStance();
                settled = 1;
                Fingers.Release();
                Upper.localRotation = upperRest;
                Lower.localRotation = lowerRest;
                Hand.localRotation = handRest;
                Motion.Reset();
                padWeight = 0;
                previousParent = Upper.parent.rotation;
                axis = (Hand.position - Upper.position).normalized;
                Bend = previousParent * Quaternion.Inverse(parentBind) * bindBend;
                if (Idle) LowerToIdle();
                WristTarget = Hand.position;
                Aim = Frame;
                Target.position = Palm;
                idleTarget = Target.localPosition;
                Target.hasChanged = false;
                Limited = false;
            }

            // Whether the arm hangs down while nothing moves it. Otherwise it keeps the bind pose.
            internal bool Idle;

            void LowerToIdle()
            {
                var goal = IdleGoal(ahead, out var pole);
                // One long step completes every limited turn at once.
                AimForearm(SolveChain(goal.normalized, goal.magnitude, pole, 1, 1));
            }

            Vector3 IdleGoal(Vector3 front, out Vector3 pole)
            {
                var chest = Shoulder.parent.rotation * Quaternion.Inverse(torsoBind);
                var down = chest * Vector3.RotateTowards(Vector3.down, side, Spread * Mathf.Deg2Rad, 0);
                const float bend = IdleBend * Mathf.Deg2Rad;
                var goal = down * A + (down * Mathf.Cos(bend) + chest * front * Mathf.Sin(bend)) * B;
                pole = Vector3.ProjectOnPlane(down, goal).normalized;
                return StanceWeight > 0 ? StanceGoal(goal, ref pole) : goal;
            }

            void AimForearm(Vector3 direction)
            {
                var rest = Lower.parent.rotation * lowerRest;
                Lower.rotation = Quaternion.FromToRotation(rest * lowerAxis, direction) * rest;
            }

            public bool CanReach(Vector3 point)
            {
                float d = (point - Aim * Offset - Upper.position).magnitude;
                return d >= Mathf.Abs(A - B) && d <= Reach;
            }

            public void Solve(Vector3 target, float dt)
            {
                Limited = !CanReach(target);
                var frame = Quaternion.RotateTowards(Frame, Aim, 420 * dt);
                var origin = Upper.position;
                float extension = (Hand.position - origin).magnitude / Reach;
                float speed = Mathf.Lerp(3, .24f, Mathf.InverseLerp(.90f, 1, extension));
                var destination = origin + Vector3.ClampMagnitude(target - frame * Offset - origin, Reach);
                var goal = Vector3.MoveTowards(Hand.position, destination, Reach * speed * dt);
                var delta = goal - origin;
                var next = delta.sqrMagnitude < 1e-10f ? axis : delta.normalized;
                if (Vector3.Dot(axis, next) < Mathf.Min(.99999f, Mathf.Cos(8 * dt)))
                    next = Vector3.RotateTowards(axis, next, 8 * dt, 0).normalized;
                var direction = SolveChain(next, delta.magnitude, Vector3.down + side * .8f, dt, 1);
                // Let the forearm carry pronation. Both rotations point the bone at the
                // wrist, so limiting roll speed never changes the solved endpoint.
                var aligned = Quaternion.FromToRotation(Lower.rotation * lowerAxis, direction) * Lower.rotation;
                var preferred = frame * lowerInPalm;
                preferred = Quaternion.FromToRotation(preferred * lowerAxis, direction) * preferred;
                var rest = Lower.parent.rotation * lowerRest;
                var swing = Quaternion.FromToRotation(rest * lowerAxis, direction) * rest;
                preferred = Quaternion.RotateTowards(swing, preferred, 80f);
                Lower.rotation = Quaternion.RotateTowards(aligned, preferred, 540 * dt);
                Hand.rotation = frame * Quaternion.Inverse(frameInHand);
            }

            // Increase the time constant only near the current pose. No dead
            // zone: a small sustained movement still reaches its target.
            static float MotionBlend(float dt, float smooth, float error, float small, float large)
            {
                if (smooth == 0) return 1;
                float extra = Mathf.Min(smooth * 2.5f, .32f) * Falloff(error, small, large);
                return 1 - Mathf.Exp(-dt / (smooth + extra));
            }

            Vector3 SolveChain(Vector3 next, float distance, Vector3 hint, float dt, float blend, float poleSmooth = 0)
            {
                // Carry the previous bend through pole singularities, then turn toward the hint.
                var carried = Quaternion.FromToRotation(axis, next) * Bend;
                carried = Vector3.ProjectOnPlane(carried, next).normalized;
                hint = Vector3.ProjectOnPlane(hint, next);
                float turn = hint.sqrMagnitude < .0025f ? 0 : Vector3.SignedAngle(carried, hint, next);
                // The elbow can swivel even when the wrist is stationary.
                if (poleSmooth > 0) blend = MotionBlend(dt, poleSmooth, Mathf.Abs(turn), 3, 10);
                Bend = Quaternion.AngleAxis(Mathf.Clamp(turn * blend, -300 * dt, 300 * dt), next) * carried;
                axis = next;
                var origin = Upper.position;
                PalmRig.SolveTwoBone(origin, origin + axis * Mathf.Max(distance, .00001f),
                    A, B, Bend, out var elbow, out var wrist);
                // Reconstruct from bind frames so repeated pose cycles cannot accumulate roll.
                Upper.rotation = Quaternion.LookRotation(elbow - origin, Vector3.Cross(axis, Bend)) * upperInPlane;
                return (wrist - elbow).normalized;
            }

            float Flexion(float distance) => Mathf.Acos(Mathf.Clamp(
                (distance * distance - A*A - B*B) / (2*A*B), -1, 1));

            public void Track(float dt, ArmSettings settings, Quaternion basis, Vector3 front, bool mirror,
                Vector3 correction = default, float palmWeight = 0)
            {
                var inherited = Upper.parent.rotation * Quaternion.Inverse(previousParent);
                previousParent = Upper.parent.rotation;
                axis = inherited * axis;
                Bend = inherited * Bend;
                var origin = Upper.position;
                if (Motion.State == ArmState.Holding)
                {
                    Limited = false;
                    WristTarget = Hand.position;
                    return;
                }

                Vector3 Map(System.Numerics.Vector3 v) => basis * new Vector3(mirror ? -v.X : v.X, v.Y, v.Z);
                bool live = Motion.State == ArmState.Live || Motion.State == ArmState.Estimated;
                var chest = Shoulder.parent.rotation * Quaternion.Inverse(torsoBind);
                Vector3 goal, pole;
                if (live)
                {
                    goal = Map(Motion.Wrist) * Reach + correction;
                    pole = Map(Motion.Pole);
                    if (!Motion.HasPole) pole = chest * (Vector3.down + side * .65f - front * .5f);
                }
                else
                    goal = IdleGoal(front, out pole);
                WristTarget = origin + goal;
                // Limit flexion as well as reach. Even equal segments must never fold onto the shoulder.
                float angle = Flexion(goal.magnitude);
                Limited = goal.magnitude > Reach * 1.0001f || angle > MaxFlexion;
                float blend = live ? MotionBlend(dt, settings.smooth,
                    (WristTarget-Hand.position).magnitude/Reach, .02f, .06f) :
                    dt / Mathf.Max(.00001f, dt + settings.fade * (1 - Motion.Return));
                // Avoid filtering the observed separation a second time with
                // the long stationary-arm time constant. Keep elbow damping.
                if (live && palmWeight > 0 && settings.smooth > 0)
                    blend = Mathf.Lerp(blend,1-Mathf.Exp(-dt/Mathf.Min(.065f,settings.smooth)),palmWeight);
                // RotateTowards loses small angular steps near alignment. Finish in vector space.
                var targetAxis = goal.normalized;
                var difference = (targetAxis - axis).magnitude;
                var next = difference < .05f
                    ? Vector3.Lerp(axis, targetAxis, Mathf.Min(blend, 9 * dt / Mathf.Max(.00001f, difference))).normalized
                    : Vector3.RotateTowards(axis, targetAxis,
                        Mathf.Min(9 * dt, Vector3.Angle(axis, goal) * Mathf.Deg2Rad * blend), 0).normalized;
                float current = Flexion((Hand.position - origin).magnitude);
                float flex = Mathf.MoveTowards(current, Mathf.Lerp(current, Mathf.Min(angle, MaxFlexion), blend), 9 * dt);
                float distance = Mathf.Sqrt(A*A + B*B + 2*A*B*Mathf.Cos(flex));
                AimForearm(SolveChain(next, distance, pole, dt, blend, live ? settings.smooth : 0));
            }
        }
    }
}
