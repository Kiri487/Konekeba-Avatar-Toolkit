using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        HeadPlane plane;
        public bool HeadReferenceReady => plane.Radius > 0;

        // This history belongs to one rig. Only new Pose samples can establish
        // proximity, even if the renderer visits the same pose many times.
        struct HeadPlane
        {
            public struct Wrist
            {
                public Vector3 Relative, Change;
                public float Weight;
                float dwell;
                bool seen;

                public void Observe(Vector3 offset, Vector3 nose, float radius, float elapsed)
                {
                    float speed = seen && elapsed > 0
                        ? (offset - Relative).magnitude / (radius * elapsed) : float.PositiveInfinity;
                    Relative = offset;
                    seen = true;
                    // A wrist crossing the face in projection is insufficient.
                    // Depth only rejects distant passes and never drives the target.
                    float near = Falloff(offset.magnitude / radius, 1.5f, 2f) *
                        Falloff((offset - nose).magnitude / radius, 1.75f, 2.2f);
                    // Require a slowdown to enter, then allow small adjustments
                    // without repeatedly releasing and acquiring the same wrist.
                    float speedLimit = dwell > .12f ? 4f : 1.5f;
                    if (near == 0 || speed > speedLimit) dwell = 0;
                    else dwell = Mathf.Min(.26f, dwell + Mathf.Min(elapsed,.1f));
                    Weight = near * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.12f, .26f, dwell));
                }
            }

            public Wrist Left, Right;
            public float Radius;
            double last;
            long sequence;

            void LoseReference()
            {
                // Keep only the current displacement for a bounded release.
                // Reacquisition needs fresh evidence of a slow, nearby wrist.
                Radius = 0;
                Left = new Wrist { Change = Left.Change };
                Right = new Wrist { Change = Right.Change };
            }

            public void Observe(SpaceFrame frame, BodyPose pose, double now, float width)
            {
                if (pose.Sequence < sequence || pose.Time-last > BodyPose.Lifetime || !pose.Fresh(now))
                    this = default;
                if (!frame.Valid || !pose.Valid(BodyJoint.Nose, now) ||
                    !pose.Valid(BodyJoint.LeftEar, now) || !pose.Valid(BodyJoint.RightEar, now) ||
                    !(width > .12f && width < 1))
                {
                    LoseReference();
                    return;
                }
                if (pose.Sequence == sequence) return;
                if (pose.Time <= last) LoseReference();

                var a = frame.Offset(BodyJoint.LeftEar);
                var b = frame.Offset(BodyJoint.RightEar);
                var center = (a+b)*.5f;
                var nose = frame.Torso * (frame.Offset(BodyJoint.Nose) - center);
                // Approximate a head radius from ear span, normalized to the
                // seated shoulder width. Reject degenerate landmarks and outliers.
                float ratio = .75f * (a-b).magnitude / frame.Width;
                float sample = ratio * width;
                if (!(ratio >= .17f && ratio <= .48f && center.y > 0 && center.magnitude < frame.Width &&
                    nose.magnitude > .2f*sample && nose.magnitude < 1.65f*sample))
                {
                    LoseReference();
                    return;
                }
                float elapsed = Radius == 0 ? 0 : (float)(pose.Time-last);
                Radius = Radius == 0 ? sample : Mathf.Lerp(Radius, sample, elapsed/(.6f+elapsed));
                sequence = pose.Sequence;
                last = pose.Time;
                Update(ref Left, true, frame, pose, now, center, nose, elapsed);
                Update(ref Right, false, frame, pose, now, center, nose, elapsed);
            }

            void Update(ref Wrist wrist, bool left, SpaceFrame frame, BodyPose pose, double now,
                Vector3 center, Vector3 nose, float elapsed)
            {
                if (!pose.Valid(frame.WristJoint(left), now)) wrist = default;
                else wrist.Observe(frame.Torso * (frame.Wrist(left)-center), nose, Radius, elapsed);
            }
        }

        Vector3 PlanarCorrection(Arm arm, bool left, Vector3 goal, float dt)
        {
            ref var wrist = ref (left ? ref plane.Left : ref plane.Right);
            if (!HasWrist(arm))
            {
                wrist = default;
                return Vector3.zero;
            }
            var desired = Vector3.zero;
            if (wrist.Weight > 0)
            {
                float scale = Mathf.Clamp(headRadius/plane.Radius, .55f, 2.2f);
                var target = head.TransformPoint(headCenter) + axes * (wrist.Relative * scale);
                desired = Vector3.ProjectOnPlane(target - arm.Upper.position - goal, front);
                desired = Vector3.ClampMagnitude(desired, arm.Reach*.6f) * wrist.Weight;
            }
            // Ease only the extra displacement. The original arm motion has
            // no additional filter, including while the hand leaves the face.
            wrist.Change = Vector3.MoveTowards(wrist.Change, desired, dt*arm.Reach*4);
            return LimitPlanar(arm,goal,wrist.Change);
        }

        Vector3 LimitPlanar(Arm arm, Vector3 goal, Vector3 change)
        {
            if (change == Vector3.zero) return Vector3.zero;
            float extension = Falloff(goal.magnitude/arm.Reach, .88f, .99f);
            if (extension == 0) return Vector3.zero;
            // Intersect the reach sphere with the unchanged depth plane.
            float z = Vector3.Dot(goal, front);
            float limit = Mathf.Sqrt(Mathf.Max(0, arm.Reach*arm.Reach - z*z));
            var xy = goal - front*z;
            var adjusted = xy + change;
            float band = Mathf.Min(limit*.04f, Mathf.Max(0, limit-xy.magnitude));
            float excess = adjusted.magnitude - (limit-band);
            if (excess > 0)
                adjusted = adjusted.normalized * (limit-band + band*excess/(band+excess));
            return (adjusted - xy) * extension;
        }
    }
}
