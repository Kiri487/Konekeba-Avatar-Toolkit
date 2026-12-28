using System;
using UnityEngine;

namespace Studio.Validation
{
    public sealed class HandArticulation
    {
        struct Joint
        {
            public Transform Bone;
            public Quaternion Rest, Current, Target;
            public Quaternion ParentInPalm;
            public Vector3 Curl, Spread, AxisInPalm;
            public float BindFlex, BindYaw;
        }

        readonly HumanoidHands.Arm arm;
        readonly bool left;
        readonly Quaternion palmInHand, wristRest;
        readonly Joint[] joints = new Joint[15];
        readonly Vector3[] points = new Vector3[21];
        readonly Transform[] bones = new Transform[15];
        Quaternion baseLower, palmTarget, wrist = Quaternion.identity;
        Quaternion pendingPalm;
        double pendingTime = double.NegativeInfinity;
        const float TwistOverlap = 45;
        float roll, lastTwist;
        double last = double.NegativeInfinity, palmTime = double.NegativeInfinity;
        long sequence;
        bool applied;
        HandTrack source;
        public int BoneCount { get; private set; }
        internal Vector3 MeasuredPad { get; private set; }
        internal Vector3 MeasuredNormal => palmTarget * Vector3.up;
        public Quaternion PalmFrame => arm.Hand.rotation * palmInHand;
        public double LastMeasurement => last;

        // Humanoid has a distal joint but no mandatory fingertip. Bind an
        // optional end bone or extrapolate along the distal phalanx at rest.
        readonly Vector3[] ends = new Vector3[5];
        public bool TryIndexTip(out Vector3 position) => TryPoint(8,out position);

        internal bool TryPoint(int point, out Vector3 position)
        {
            position = default;
            int finger = (point-1)/4, joint = (point-1)%4;
            var bone = bones[3*finger+Mathf.Min(joint,2)];
            if (!bone || (joint == 3 && ends[finger] == Vector3.zero)) return false;
            position = joint == 3 ? bone.TransformPoint(ends[finger]) : bone.position;
            return true;
        }

        internal HandArticulation(HumanoidHands.Arm arm, bool left, Func<HumanBodyBones, Transform> lookup)
        {
            this.arm = arm;
            this.left = left;
            wristRest = arm.Hand.localRotation;
            palmInHand = Quaternion.Inverse(arm.Hand.rotation) * arm.RestFrame;
            int first = (int)(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            for (int i = 0; i < bones.Length; i++)
            {
                var t = lookup((HumanBodyBones)(first+i));
                if (t && t != arm.Hand && t.IsChildOf(arm.Hand)) bones[i] = t;
            }

            for (int i=0;i<bones.Length;i+=3)
            {
                var distal = bones[i+2];
                if (!bones[i] || !bones[i+1] || !distal || !bones[i+1].IsChildOf(bones[i]) ||
                    !distal.IsChildOf(bones[i+1])) continue;
                var segment = distal.position - bones[i+1].position;
                var offset = segment * .75f;
                if (distal.childCount == 1)
                {
                    var child = distal.GetChild(0).position - distal.position;
                    if (Vector3.Dot(child.normalized,segment.normalized) > .5f &&
                        child.magnitude > segment.magnitude*.3f && child.magnitude < segment.magnitude*1.6f)
                        offset = child;
                }
                ends[i/3] = distal.InverseTransformVector(offset);
            }

            // Express the hinges in each joint's actual parent space, including rotated bind axes.
            Vector3 normal = arm.RestFrame * Vector3.up, forward = arm.RestFrame * Vector3.forward;
            for (int i = 0; i < 15; i += 3)
            {
                Vector3 previous = forward;
                for (int j = 0; j < 3; j++)
                {
                    int k = i+j;
                    var t = bones[k];
                    if (!t) continue;
                    var tip = j < 2 ? bones[k+1] : null;
                    if (!tip && j == 2 && t.childCount == 1) tip = t.GetChild(0);
                    var axis = tip && tip.IsChildOf(t) ? (tip.position-t.position).normalized : previous;
                    if (axis == Vector3.zero) axis = previous;
                    var hinge = Vector3.Cross(axis, normal).normalized;
                    if (hinge == Vector3.zero) hinge = arm.RestFrame * Vector3.left;
                    var inverse = Quaternion.Inverse(t.parent.rotation);
                    var local = Quaternion.Inverse(arm.RestFrame) * axis;
                    joints[k] = new Joint {
                        Bone = t, Rest = t.localRotation, Current = Quaternion.identity, Target = Quaternion.identity,
                        ParentInPalm = Quaternion.Inverse(arm.RestFrame) * t.parent.rotation, AxisInPalm = local,
                        Curl = inverse * hinge, Spread = inverse * normal,
                        BindFlex = j == 0 ? Elevation(local) : Vector3.SignedAngle(previous, axis, hinge),
                        BindYaw = j == 0 ? Yaw(local) : 0
                    };
                    previous = axis;
                    BoneCount++;
                }
            }
        }

        static float Elevation(Vector3 v) => Mathf.Atan2(v.y, Mathf.Sqrt(v.x*v.x + v.z*v.z)) * Mathf.Rad2Deg;
        static float Yaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        void ReadThumb(Quaternion inverseFrame)
        {
            // Resolve each direction after the preceding joint. An unsigned inter-segment
            // angle loses the difference between extending away and curling across the palm.
            var inherited = Quaternion.identity;
            float side = left ? -1 : 1;
            for (int j = 0; j < 3; j++)
            {
                ref var joint = ref joints[j];
                if (!joint.Bone) continue;
                var axis = inverseFrame * (points[j+2]-points[j+1]);
                if (axis.sqrMagnitude < .000001f) return;
                axis.Normalize();
                if (j == 0)
                {
                    float yaw = Mathf.Clamp(side * Yaw(axis), -55, 100) * side;
                    float pitch = Mathf.Clamp(Elevation(axis), -20, 65);
                    axis = Quaternion.Euler(-pitch, yaw, 0) * Vector3.forward;
                }
                var desired = Quaternion.Inverse(inherited) * axis;
                if (Vector3.Dot(joint.AxisInPalm, desired) < -.95f) return;
                var delta = Quaternion.FromToRotation(joint.AxisInPalm, desired);
                delta = Quaternion.RotateTowards(Quaternion.identity, delta, j == 0 ? 110 : j == 1 ? 65 : 80);
                joint.Target = Quaternion.Inverse(joint.ParentInPalm) * delta * joint.ParentInPalm;
                inherited *= delta;
            }
        }

        bool Read(HandSample sample, Quaternion basis, bool mirror, double time, bool conflict)
        {
            if (!sample.Valid()) return false;
            for (int i = 0; i < points.Length; i++)
            {
                var p = sample.World[i];
                points[i] = new Vector3(mirror ? p.X : -p.X, -p.Y, -p.Z);
                if (!(points[i].sqrMagnitude < 1)) return false;
            }
            var forward = (points[5] + points[17]) * .5f - points[0];
            var radial = points[5] - points[17];
            var normal = Vector3.Cross(radial, forward) * (left ? 1 : -1);
            if (forward.magnitude < .008f || radial.magnitude < .008f ||
                normal.magnitude < .25f * radial.magnitude * forward.magnitude) return false;
            var frame = Quaternion.LookRotation(forward, normal);
            var candidate = basis * frame;
            bool turned = Quaternion.Angle(palmTarget,candidate) > 75;
            // A reversal on a frame labelled as the other hand is usually a wrong hand model.
            // Keep the palm and fingers briefly, while the wrist position remains usable.
            if (conflict && turned && time-palmTime <= BodyPose.Lifetime) return true;
            // A sudden palm reversal needs a second distinct measurement. Do not promote
            // the suspect frame to the hold timer or update finger angles in its bad basis.
            if (time-palmTime <= BodyPose.Lifetime && turned &&
                (time-pendingTime > BodyPose.Lifetime || Quaternion.Angle(pendingPalm,candidate) > 45))
            {
                pendingPalm = candidate;
                pendingTime = time;
                return false;
            }
            pendingTime = double.NegativeInfinity;
            palmTarget = candidate;
            palmTime = time;
            MeasuredPad = candidate * new Vector3(0, radial.magnitude * .254f, forward.magnitude * .84f);
            ReadFingers(Quaternion.Inverse(frame));
            return true;
        }

        void ReadFingers(Quaternion inv)
        {
            for (int j = 0; j < joints.Length; j++) joints[j].Target = Quaternion.identity;
            ReadThumb(inv);
            for (int finger = 1; finger < 5; finger++)
            {
                int start = 1 + finger*4;
                Vector3 previous = Vector3.forward, hinge = Vector3.left;
                for (int j = 0; j < 3; j++)
                {
                    var segment = inv * (points[start+j+1] - points[start+j]);
                    if (segment.sqrMagnitude < .000001f) break;
                    var axis = segment.normalized;
                    ref var joint = ref joints[finger*3+j];
                    float yaw = 0, flex;
                    if (j == 0)
                    {
                        float angle = Mathf.Clamp(Yaw(axis), -32, 32) * Mathf.Clamp01((1-Mathf.Abs(axis.y))*4);
                        yaw = Mathf.Clamp(Mathf.DeltaAngle(joint.BindYaw, angle), -35, 35);
                        flex = Mathf.Clamp(Elevation(axis), -15, 90);
                        hinge = Quaternion.AngleAxis(angle, Vector3.up) * Vector3.left;
                    }
                    else
                    {
                        var a = Vector3.ProjectOnPlane(previous, hinge);
                        var b = Vector3.ProjectOnPlane(axis, hinge);
                        if (a.sqrMagnitude < .01f || b.sqrMagnitude < .01f) break;
                        flex = Mathf.Clamp(Vector3.SignedAngle(a, b, hinge), -8, j == 1 ? 110 : 85);
                    }
                    if (joint.Bone)
                        joint.Target = Quaternion.AngleAxis(yaw, joint.Spread) *
                            Quaternion.AngleAxis(flex-joint.BindFlex, joint.Curl);
                    previous = axis;
                }
            }
        }

        readonly Quaternion[] bare = new Quaternion[15], kept = new Quaternion[15];
        bool posed;

        // The fingers of a stance, over whatever tracking left there. The points lie in the frame of the palm.
        internal void TakeStance(Vector3[] hand, float weight)
        {
            posed = true;
            for (int i = 0; i < joints.Length; i++) kept[i] = joints[i].Target;
            for (int i = 0; i < points.Length; i++) points[i] = hand[i];
            ReadFingers(Quaternion.identity);
            for (int i = 0; i < joints.Length; i++)
            {
                ref var joint = ref joints[i];
                if (joint.Bone)
                {
                    bare[i] = joint.Bone.localRotation;
                    joint.Bone.localRotation = Quaternion.Slerp(bare[i], joint.Target * joint.Rest, weight);
                }
                joint.Target = kept[i];
            }
        }

        internal void Read(Func<Transform, Transform> twin, Vector3 wrist, Quaternion palm, Vector3[] hand)
        {
            for (int i = 1; i < hand.Length; i++)
            {
                int finger = (i-1)/4, joint = (i-1)%4;
                var bone = bones[3*finger+Mathf.Min(joint,2)];
                if (!bone) { hand[i] = hand[i-1]; continue; }
                var place = joint == 3 ? twin(bone).TransformPoint(ends[finger]) : twin(bone).position;
                hand[i] = palm * (place-wrist) / arm.PadSize;
            }
        }

        internal void LeaveStance()
        {
            if (!posed) return;
            posed = false;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i].Bone) joints[i].Bone.localRotation = bare[i];
        }

        // Remove only our previous forearm roll before A3 solves or holds the chain.
        internal void BeforeArm()
        {
            if (applied) arm.Lower.localRotation = baseLower;
        }

        internal void Release()
        {
            if (!applied) return;
            BeforeArm();
            arm.Hand.localRotation = wristRest;
            for (int i = 0; i < joints.Length; i++)
            {
                ref var joint = ref joints[i];
                if (joint.Bone) joint.Bone.localRotation = joint.Rest;
                joint.Current = joint.Target = Quaternion.identity;
            }
            wrist = Quaternion.identity;
            roll = lastTwist = 0;
            sequence = 0;
            last = palmTime = double.NegativeInfinity;
            pendingTime = double.NegativeInfinity;
            source = null;
            applied = false;
        }

        internal void Measure(HandTrack track, double now, Quaternion basis, bool mirror)
        {
            if (source != track) { Release(); source = track; }
            if (track.State == HandState.Measured && track.Sequence > sequence && track.Time <= now &&
                now-track.Time <= HandTracking.Window)
            {
                sequence = track.Sequence;
                if (Read(track.Sample, basis, mirror, track.Time, track.LabelConflict)) last = track.Time;
            }
        }

        internal void Apply(HandTrack track, double now, HandSettings settings, float dt)
        {
            baseLower = arm.Lower.localRotation;
            if (double.IsNegativeInfinity(last)) return;
            float age = (float)(now-last);
            bool live = track.State == HandState.Measured && track.Time == last && age <= HandTracking.Window;
            float elapsed = live ? 0 : Mathf.Max(0, age-settings.hold);
            if (elapsed >= settings.fade) { Release(); return; }
            applied = true;
            float blend = settings.smooth == 0 ? 1 : 1-Mathf.Exp(-dt/settings.smooth);
            bool returning = elapsed > 0;
            // Return duration owns the fade. A low live speed must not leave a jump at its end.
            float step = returning ? 360 : settings.speed * dt;
            if (returning) blend = Mathf.Clamp01(dt/(settings.fade-elapsed+dt));
            else if (!live) blend = 0;

            // Split roll about the forearm from the remaining wrist swing. Work in the
            // neutral palm frame so a model's imported wrist axes do not set the limits.
            var neutral = arm.Hand.parent.rotation * wristRest * palmInHand;
            var relative = Quaternion.Inverse(neutral) * palmTarget;
            var direction = relative * Vector3.forward;
            // Palm pointing back through the elbow is outside the wrist's working range.
            // Hold the last safe swing instead of resolving a singular roll or yaw.
            bool plausible = direction.z > -.1f;
            if (live && plausible)
            {
                float twist = Mathf.Atan2(relative.z, relative.w)*2*Mathf.Rad2Deg;
                lastTwist += Mathf.DeltaAngle(lastTwist, twist);
                // Continue some way past half a turn so noise there cannot swing the forearm around.
                // Further on, the same palm is reached from the other side. Holding the limit instead
                // would leave the hand reversed until it happened to turn back the same way.
                if (Mathf.Abs(lastTwist) > 180 + TwistOverlap) lastTwist -= 360 * Mathf.Sign(lastTwist);
            }
            float bounded = Mathf.Clamp(lastTwist, -180, 180);
            float targetRoll = Mathf.Clamp(bounded, -85, 85);
            var remaining = Quaternion.AngleAxis(-bounded, Vector3.forward) * relative * Vector3.forward;
            float pitch = Mathf.Clamp(Elevation(remaining), -50, 55);
            float yaw = Mathf.Clamp(Yaw(remaining), -25, 25);
            var target = Quaternion.AngleAxis(Mathf.Clamp(bounded-targetRoll, -65, 65), Vector3.forward) *
                Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(-pitch, Vector3.right);
            // Independent Euler limits still permit an excessive combined wrist rotation.
            target = plausible ? Quaternion.RotateTowards(Quaternion.identity, target, 65) : wrist;
            Quaternion Advance(Quaternion from, Quaternion to) => Quaternion.RotateTowards(from,
                Quaternion.Slerp(from, returning ? Quaternion.identity : to, blend), step);
            // Share one speed budget between wrist and forearm, including reacquisition.
            float nextRoll = Mathf.Lerp(roll, returning ? 0 : targetRoll, blend);
            var nextWrist = Quaternion.Slerp(wrist, returning ? Quaternion.identity : target, blend);
            float travel = Mathf.Abs(nextRoll-roll) + Quaternion.Angle(wrist, nextWrist);
            float fraction = travel > step ? step / travel : 1;
            roll = Mathf.Lerp(roll, nextRoll, fraction);
            wrist = Quaternion.Slerp(wrist, nextWrist, fraction);
            arm.Lower.rotation = Quaternion.AngleAxis(roll, arm.Hand.position-arm.Lower.position) * arm.Lower.rotation;
            arm.Hand.localRotation = wristRest * palmInHand * wrist * Quaternion.Inverse(palmInHand);
            for (int i = 0; i < joints.Length; i++)
            {
                ref var joint = ref joints[i];
                if (!joint.Bone) continue;
                joint.Current = Advance(joint.Current, joint.Target);
                joint.Bone.localRotation = joint.Current * joint.Rest;
            }
        }
    }
}
