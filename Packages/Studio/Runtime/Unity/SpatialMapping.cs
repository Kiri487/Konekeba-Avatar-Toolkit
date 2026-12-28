using System;
using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        public SpatialCalibration Space { get; private set; }
        readonly Transform head;
        readonly Quaternion headBind, bodyBind, axes;
        readonly float headRadius;
        readonly Vector3 headCenter;
        public Quaternion PerformerHead = Quaternion.identity;

        public void BindSpace(FaceStore store, string identity, string previous = null)
        {
            // A Prefab GUID can survive a skeleton replacement.
            var shape = FormattableString.Invariant(
                $"{Width:F4}/{Left.A:F4}/{Left.B:F4}/{Right.A:F4}/{Right.B:F4}/{headRadius:F4}/{Left.PadSize:F4}/{Right.PadSize:F4}");
            // A re-exported VRM keeps its calibration while its proportions stay the same.
            if (store != null && !string.IsNullOrEmpty(identity) && !string.IsNullOrEmpty(previous) &&
                identity != previous && store.LoadSpace(identity + "/" + shape) == null &&
                store.LoadSpace(previous + "/" + shape) is SpatialProfile kept)
                store.SaveSpace(identity + "/" + shape, kept);
            Space = new SpatialCalibration(store, string.IsNullOrEmpty(identity) ? null : identity + "/" + shape);
        }

        static float Falloff(float distance, float inner, float outer) =>
            Mathf.SmoothStep(1, 0, Mathf.InverseLerp(inner, outer, distance));

        // Pose supplies translation, Hand supplies only a wrist-relative displacement.
        // Both are expressed in seated torso axes before measuring any distances.
        readonly struct SpaceFrame
        {
            readonly BodyPose pose;
            readonly Quaternion local;
            readonly Vector3 mid;
            readonly float sign;
            public readonly float Width;
            public readonly bool Valid;
            public readonly Quaternion Torso;
            readonly bool mirror;

            Vector3 Point(BodyJoint joint)
            {
                var p = pose.World(joint);
                return local * new Vector3(-sign*p.X, -p.Y, -p.Z);
            }

            public SpaceFrame(BodyPose pose, double now, Quaternion basis, bool mirror, TorsoAngles t)
            {
                this = default;
                this.pose = pose;
                this.mirror = mirror;
                sign = mirror ? -1 : 1;
                Torso = Quaternion.Euler(t.Pitch,t.Yaw,t.Roll);
                local = Quaternion.Inverse(Torso) * basis;
                if (!pose.Valid(BodyJoint.LeftShoulder,now) || !pose.Valid(BodyJoint.RightShoulder,now)) return;
                var a = Point(BodyJoint.LeftShoulder);
                var b = Point(BodyJoint.RightShoulder);
                Width = (a-b).magnitude;
                mid = (a+b)*.5f;
                Valid = Width > .12f && Width < 1;
            }

            public Vector3 Offset(BodyJoint joint) => Point(joint) - mid;
            public BodyJoint WristJoint(bool left) => left != mirror ? BodyJoint.LeftWrist : BodyJoint.RightWrist;
            public Vector3 Wrist(bool left) => Offset(WristJoint(left));
        }

        // Estimated means the elbow is unreliable. The shoulder and wrist still
        // passed ArmMotion's current-pose checks, so wrist mapping remains valid.
        static bool HasWrist(Arm arm) =>
            arm.Motion.State == ArmState.Live || arm.Motion.State == ArmState.Estimated;

        static bool Measured(Arm arm, HandTrack track, BodyPose pose, double now) =>
            HasWrist(arm) && track?.State == HandState.Measured &&
            arm.Fingers.MeasuredPad.magnitude > .015f && arm.Fingers.MeasuredPad.magnitude < .17f &&
            track.Time == arm.Fingers.LastMeasurement && now-track.Time <= HandTracking.Window &&
            Math.Abs(track.Time-pose.Time) <= HandTracking.Window;

        void Collect(SpaceFrame frame, BodyPose pose, HandTracking input, double now)
        {
            if (Space?.Taking != true || !frame.Valid || input == null) return;
            var sample = new SpatialSample { width = frame.Width };
            if (Space.Step == 0)
            {
                var face = input.FacePair;
                if (!face.Detected || Math.Abs(face.Time-pose.Time) > HandTracking.Window) return;
                Space.Observe(sample, pose.Sequence, face.Sequence, Math.Min(face.Time,pose.Time));
                return;
            }
            var l = mirrored ? input.Right : input.Left;
            var r = mirrored ? input.Left : input.Right;
            if (l.Sequence != input.Sequence || r.Sequence != input.Sequence) return;
            if (Left.Motion.State != ArmState.Live || Right.Motion.State != ArmState.Live) return;
            if (!Measured(Left,l,pose,now) || !Measured(Right,r,pose,now)) return;
            var relative = Quaternion.Inverse(axes * frame.Torso);
            if (Space.Step == 1 && ((relative * Left.Fingers.MeasuredNormal).z < .4f ||
                (relative * Right.Fingers.MeasuredNormal).z < .4f)) return;
            sample.left = frame.Wrist(true);
            sample.right = frame.Wrist(false);
            sample.leftPad = relative * Left.Fingers.MeasuredPad;
            sample.rightPad = relative * Right.Fingers.MeasuredPad;
            Space.Observe(sample, pose.Sequence, l.Sequence, Math.Min(l.Time,pose.Time));
        }

        // Estimate a missing palm direction from nearby calibration observations.
        // Distances are continuous, including where two neighbourhoods overlap.
        static Vector3 Estimate(SpatialProfile p, Vector3 wrist, bool left, float width, out float support)
        {
            Vector3 Pad(int i) => left ? p.samples[i].leftPad : p.samples[i].rightPad;
            float length = p.Has(1) ? Pad(1).magnitude : width*.17f;
            var fallback = new Vector3(0,1,-.15f).normalized * length;
            float total = 0;
            var sum = Vector3.zero;
            for (int i=2; i<=4; i++)
            {
                if (!p.Has(i)) continue;
                var s = p.samples[i];
                float w = Falloff((wrist - (left ? s.left : s.right)).magnitude, 0, width*.24f);
                total += w;
                sum += Pad(i)*w;
            }
            support = Mathf.Clamp01(total);
            return (sum + fallback*Mathf.Max(0,1-total))/Mathf.Max(1,total);
        }

        Vector3 Correction(SpaceFrame frame, BodyPose pose, Arm arm, bool left, HandTrack track,
            double now, Vector3 goal, Vector3 modelPad, float dt, float handHold)
        {
            var p = Space?.Current;
            if (p == null || (p.mask & 28) == 0 || p.mode == SpatialMode.Off || !frame.Valid ||
                !HasWrist(arm) || !head)
            {
                arm.padWeight = 0;
                return Vector3.zero;
            }
            var samples = p.samples;
            float width = p.Has(0) ? samples[0].width : samples[p.Has(2) ? 2 : p.Has(3) ? 3 : 4].width;
            var wrist = frame.Wrist(left);
            var estimate = Estimate(p,wrist,left,width,out float support);
            bool measured = Measured(arm,track,pose,now);
            if (measured) arm.lastPad = Quaternion.Inverse(axes * frame.Torso) * arm.Fingers.MeasuredPad;
            // Bridge one missed 15 Hz hand sample without freezing wrist motion or
            // extending the source timestamp. Never reuse it as a new measurement.
            if (measured || track == null || now-arm.Fingers.LastMeasurement > Math.Min(handHold, 2*HandTracking.Window))
                arm.padWeight = Mathf.MoveTowards(arm.padWeight, measured ? 1 : 0, dt*(measured ? 12 : 6));
            var pad = Vector3.Lerp(estimate,arm.lastPad,arm.padWeight);
            var point = wrist + pad;
            var body = Left.Shoulder.parent.rotation * Quaternion.Inverse(bodyBind) * axes;
            var mid = (Left.Upper.position + Right.Upper.position)*.5f;
            var expected = arm.Upper.position + goal + modelPad;
            var change = Vector3.zero;
            float weight = 0;
            if (p.Has(2) || p.Has(3))
            {
                float radius = p.Has(2) ? samples[2].Radius : width*.3f;
                if (p.Has(2) && p.Has(3))
                    radius = Mathf.Lerp(radius, samples[3].Center.y-samples[2].Center.y, .5f);
                radius = Mathf.Clamp(radius, width*.18f, width*.52f);
                var center = p.Has(2) ? samples[2].Center - Vector3.forward*(radius*.6f)
                    : samples[3].Center - Vector3.up*radius;
                var v = point-center;
                var rotation = head.rotation * Quaternion.Inverse(headBind) * axes *
                    Quaternion.Inverse(PerformerHead) * frame.Torso;
                float scale = Mathf.Clamp(headRadius/radius, .55f, 2.2f);
                var target = head.TransformPoint(headCenter) + rotation * (v*scale);
                float influence = Falloff(v.magnitude, radius*1.12f, radius*1.95f);
                // Below the head, nearly identical wrists can have opposing palm directions.
                // Restrict extrapolation of the upright prior to wrists within one palm of centre height.
                float upright = Falloff(Mathf.Max(0,center.y-wrist.y),0,estimate.magnitude);
                influence *= Mathf.Lerp(Mathf.Max(support,upright),1,arm.padWeight);
                change += influence * (target-expected);
                weight += influence;
            }
            if (p.Has(4))
            {
                var s = samples[4];
                var offset = point - (left ? s.left+s.leftPad : s.right+s.rightPad);
                float influence = Falloff(offset.magnitude, 0, width*.46f);
                // A local translation field, independent of the other hand's live position.
                var target = mid + body * (s.Center + offset);
                influence *= Mathf.Lerp(support,1,arm.padWeight);
                change += influence * (target-expected);
                weight += influence;
            }
            float strength = p.mode == SpatialMode.Manual ? p.strength : 1;
            // Full extension belongs to the original arm mapping even on a short rig.
            strength *= Falloff(goal.magnitude/arm.Reach,.92f,1);
            var delta = Vector3.ClampMagnitude(change/Mathf.Max(1,weight)*strength, arm.Reach*.85f);
            // Ease into the reach boundary. Existing angular speed and flexion limits still apply.
            var adjusted = goal+delta;
            float d = adjusted.magnitude, band = arm.Reach*.04f;
            if (d > arm.Reach-band && weight > 0)
            {
                float excess = d-(arm.Reach-band);
                float soft = arm.Reach-band + band*excess/(band+excess);
                delta += adjusted.normalized * ((soft-d)*Mathf.Clamp01(weight*strength));
            }
            return delta;
        }
    }
}
