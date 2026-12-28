using System;
using System.Numerics;

namespace Studio
{
    [Serializable]
    public sealed class ArmSettings
    {
        public bool enabled;
        // A daily tracking preset can drive the arms without editing the saved preference.
        [NonSerialized] public bool modeEnabled;
        public bool Active => enabled || modeEnabled;
        public float smooth = .085f, hold = .3f, fade = .65f;

        public bool Valid() => smooth >= 0 && smooth <= .5f && hold >= 0 && hold <= 2 &&
            fade >= .1f && fade <= 3;
    }

    public enum ArmState { Rest, Live, Estimated, Holding, Returning }

    // One history per anatomical arm. Distances are fractions of avatar reach.
    public sealed class ArmMotion
    {
        public ArmState State { get; private set; }
        public Vector3 Wrist { get; private set; }
        public Vector3 Pole { get; private set; }
        public float Return { get; private set; } = 1;
        public bool HasPole { get; private set; }
        double last = -1;
        float reachWidths;
        long sequence, accepted;

        public void Reset()
        {
            State = ArmState.Rest;
            HasPole = false;
            Wrist = Pole = default;
            Return = 1;
            last = -1;
            sequence = accepted = 0;
            reachWidths = 0;
        }

        static Vector3 Point(BodyPoint p) => new Vector3(-p.X, -p.Y, -p.Z);

        bool Measure(BodyPose pose, double now, bool left, float width, float upperShare)
        {
            var shoulder = left ? BodyJoint.LeftShoulder : BodyJoint.RightShoulder;
            var elbow = left ? BodyJoint.LeftElbow : BodyJoint.RightElbow;
            var wrist = left ? BodyJoint.LeftWrist : BodyJoint.RightWrist;
            if (!pose.Valid(shoulder, now) || !pose.Valid(wrist, now) || !(width > .12f && width < 1)) return false;
            var start = Point(pose.World(shoulder));
            var delta = (Point(pose.World(wrist)) - start) / width;
            float d = delta.Length();
            if (!(d > .025f && d < 3.5f)) return false;

            if (pose.Valid(elbow, now))
            {
                var upper = (Point(pose.World(elbow)) - start) / width;
                var lower = delta - upper;
                float a = upper.Length(), b = lower.Length();
                if (a > .25f && a < 1.6f && b > .25f && b < 1.6f && a > .45f*b && b > .45f*a)
                {
                    // Keep wrist direction and elbow flexion even for unequal segment ratios.
                    // The rig reconstructs the actual elbow from this plane and its own lengths.
                    var axis = delta / d;
                    var direction = upper / a;
                    float extension = (direction * upperShare + lower / b * (1 - upperShare)).Length();
                    Wrist = axis * extension;
                    // Straight elbows carry no stable plane. Preserve the rig's prior bend.
                    var projected = direction - axis * Vector3.Dot(direction, axis);
                    Pole = projected.LengthSquared() < .012f ? default : Vector3.Normalize(projected);
                    HasPole |= Pole != Vector3.Zero;
                    float reach = a + b;
                    reachWidths = reachWidths == 0 ? reach : reachWidths + .15f * (reach - reachWidths);
                    State = ArmState.Live;
                    return true;
                }
            }
            // No reliable elbow yet: use a seated adult estimate until both segments are seen.
            Wrist = delta / (reachWidths > 0 ? reachWidths : 1.5f);
            Pole = default;
            State = ArmState.Estimated;
            return true;
        }

        public void Tick(BodyPose pose, double now, bool left, float width, float upperShare, ArmSettings settings)
        {
            if (pose.Sequence > sequence && now >= pose.Time)
            {
                sequence = pose.Sequence;
                if (Measure(pose, now, left, width, upperShare))
                {
                    last = pose.Time;
                    accepted = sequence;
                    Return = 0;
                    return;
                }
            }
            if (last < 0) return;
            if (pose.Sequence == accepted && pose.Fresh(now) && last == pose.Time) return;
            double elapsed = now - last - settings.hold;
            Return = (float)Math.Max(0, Math.Min(1, elapsed / settings.fade));
            State = Return == 0 ? ArmState.Holding : Return < 1 ? ArmState.Returning : ArmState.Rest;
        }
    }
}
