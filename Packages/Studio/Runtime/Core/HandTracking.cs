using System;

namespace Studio
{
    [Serializable]
    public sealed class HandSettings
    {
        public float smooth = .065f, speed = 720, hold = .3f, fade = .65f;
        public bool Valid => smooth >= 0 && smooth <= .5f && speed >= 90 && speed <= 1440 &&
            hold >= 0 && hold <= 2 && fade >= .1f && fade <= 3;
    }

    public enum HandSide { Left = -1, Unknown = 0, Right = 1 }
    public enum HandState { Missing, Measured, Held }

    // Image: upright input, x right/y down, z relative to wrist in image-width units.
    // World: metres relative to this hand's centre, never relative to the hips.
    public sealed class HandSample
    {
        public const int Count = 21;
        public HandSide Label;
        public float LabelScore = float.NaN, DetectionConfidence = float.NaN;
        public readonly BodyPoint[] Image = new BodyPoint[Count], World = new BodyPoint[Count];

        static bool Score(float v) => float.IsNaN(v) || v >= 0 && v <= 1;
        static bool Valid(BodyPoint p) => p.HasFiniteSum
            && Score(p.Visibility) && Score(p.Presence);

        public bool Valid()
        {
            if ((int)Label < -1 || (int)Label > 1 || !Score(LabelScore) || !Score(DetectionConfidence)) return false;
            var wrist = Image[0];
            if (!(wrist.X >= 0 && wrist.X <= 1 && wrist.Y >= 0 && wrist.Y <= 1)) return false;
            for (int i = 0; i < Count; i++)
                if (!Valid(Image[i]) || !Valid(World[i])) return false;
            return true;
        }

        internal void Copy(HandSample other)
        {
            Label = other.Label;
            LabelScore = other.LabelScore;
            DetectionConfidence = other.DetectionConfidence;
            Array.Copy(other.Image, Image, Count);
            Array.Copy(other.World, World, Count);
        }
    }

    public readonly struct HandPair
    {
        public readonly long Sequence;
        public readonly double Time;
        public readonly bool Detected;
        public readonly BodyPoint Left, Right;
        internal HandPair(long id, double time, bool found, BodyPoint left = default, BodyPoint right = default)
        {
            Sequence = id;
            Time = time;
            Detected = found;
            Left = left;
            Right = right;
        }
    }

    public sealed class HandTrack
    {
        public readonly HandSample Sample = new HandSample();
        public HandState State { get; private set; }
        public long Sequence { get; private set; }
        public double Time { get; private set; }
        // The provider's side disagrees with this track. Its palm geometry is suspect.
        public bool LabelConflict { get; private set; }
        float vx, vy;

        internal void Age(double now, bool missed)
        {
            if (State == HandState.Missing) return;
            if (now - Time > BodyPose.Lifetime) State = HandState.Missing;
            else if (missed || now - Time > HandTracking.Window) State = HandState.Held;
        }

        internal void Take(HandSample sample, long id, double time, bool conflict)
        {
            double dt = time - Time;
            float scale = State != HandState.Missing && dt > .001 ? (float)(1/dt) : 0;
            vx = (sample.Image[0].X - Sample.Image[0].X) * scale;
            vy = (sample.Image[0].Y - Sample.Image[0].Y) * scale;
            Sample.Copy(sample);
            Sequence = id;
            Time = time;
            LabelConflict = conflict;
            State = HandState.Measured;
        }

        internal double Cost(HandSample sample, BodyPoint anchor, double time, double skew, bool left, bool mirrored,
            double absent, bool useLabel)
        {
            var p = sample.Image[0];
            double Distance(double x, double y) => Math.Sqrt((x-p.X)*(x-p.X) + (y-p.Y)*(y-p.Y));
            // Neutral cost for an absent reference. Pose and labels are anatomical on unmirrored input.
            double weight = Math.Max(0, 1 - skew / HandTracking.Window);
            double pose = anchor.Reliable ? .22 + weight * (Distance(anchor.X, anchor.Y) - .22) : .22;
            double dt = Math.Min(.1, time - Time);
            var old = Sample.Image[0];
            double history = State == HandState.Missing ? absent :
                Distance(old.X + Math.Max(-.2, Math.Min(.2, vx*dt)), old.Y + Math.Max(-.2, Math.Min(.2, vy*dt)));
            double prior = (left != mirrored ? 1-p.X : p.X) * .07;
            if (useLabel && Conflicts(sample, left, mirrored)) prior += .03 * Confidence(sample);
            return pose + history + prior;
        }

        internal static bool Conflicts(HandSample sample, bool left, bool mirrored) =>
            sample.Label != HandSide.Unknown && (sample.Label == HandSide.Left) != (left != mirrored);

        // Scores near one half carry no side information.
        static double Confidence(HandSample sample) => float.IsNaN(sample.LabelScore) ? 0 :
            Math.Max(0, Math.Min(1, (sample.LabelScore - .6) / .35));
    }

    // Bounded capture-time history. Never wait for another worker on the capture thread.
    public sealed class HandTracking
    {
        public const double Window = .08;
        sealed class History
        {
            readonly HandPair[] ring = new HandPair[32];
            int next;
            public void Add(HandPair p, double now)
            {
                var last = ring[(next + ring.Length - 1) % ring.Length];
                if (p.Sequence <= last.Sequence || !(p.Time >= last.Time && p.Time <= now &&
                    now - p.Time <= BodyPose.Lifetime)) return;
                ring[next] = p;
                next = (next + 1) % ring.Length;
            }
            public HandPair Nearest(double time, double now)
            {
                HandPair best = default;
                double distance = Window;
                foreach (var p in ring)
                {
                    double d = Math.Abs(p.Time - time);
                    if (p.Sequence == 0 || now - p.Time > BodyPose.Lifetime || d > distance ||
                        d == distance && p.Sequence < best.Sequence) continue;
                    distance = d;
                    best = p;
                }
                return best;
            }
        }

        readonly History faces = new History();
        History poses = new History();
        public HandPair FacePair { get; private set; }
        public HandPair PosePair { get; private set; }
        public readonly HandTrack Left = new HandTrack(), Right = new HandTrack();
        // Latest unassigned detections retain the provider's order even at ambiguous crossings.
        // Samples are borrowed until the next Push, not immutable frame snapshots.
        readonly HandSample first = new HandSample(), second = new HandSample();
        public HandSample First { get; private set; }
        public HandSample Second { get; private set; }
        public bool Fresh(double now) => Sequence > 0 && now >= Time && now-Time <= BodyPose.Lifetime;
        public long Sequence { get; private set; }
        public double Time { get; private set; }
        public void ClearPose() { poses = new History(); PosePair = default; }
        public void Face(long id, double time, bool found, double now) =>
            faces.Add(new HandPair(id, time, found), now);
        public void Body(BodyPose pose, double now)
        {
            BodyPoint Wrist(BodyJoint joint)
            {
                var p = pose.Image(joint);
                return pose.Detected && p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1 ? p : default;
            }
            poses.Add(new HandPair(pose.Sequence, pose.Time, pose.Detected,
                Wrist(BodyJoint.LeftWrist), Wrist(BodyJoint.RightWrist)), now);
        }

        public void Tick(double now)
        {
            Left.Age(now, false);
            Right.Age(now, false);
            bool fresh = Fresh(now);
            if (!fresh) First = Second = null;
            FacePair = fresh ? faces.Nearest(Time, now) : default;
            PosePair = fresh ? poses.Nearest(Time, now) : default;
        }

        // Both Pose and Hand must refer to the same image orientation. A preview flip is irrelevant.
        public bool Push(long id, double time, double now, HandSample a, HandSample b, bool mirroredInput = false)
        {
            Tick(now);
            if (id <= Sequence || !(time >= Time && time <= now && now-time <= BodyPose.Lifetime) ||
                Sequence > 0 && time == Time) return false;
            Sequence = id;
            Time = time;
            Tick(now);
            if (a != null && !a.Valid()) a = null;
            if (b != null && !b.Valid()) b = null;
            if (a != null) first.Copy(a);
            if (b != null) second.Copy(b);
            First = a == null ? null : first;
            Second = b == null ? null : second;
            if (a == null) { a = b; b = null; }
            double skew = Math.Abs(time - PosePair.Time);
            // With both body wrists visible, a wrongly held track must not keep attracting the
            // other hand. Without them, continuity remains the best evidence.
            bool body = PosePair.Left.Reliable && PosePair.Right.Reliable && skew < .05;
            double absent = body ? .1 : .22;
            // A label supports other evidence but never establishes a side alone.
            bool useLabel = body || Left.State != HandState.Missing || Right.State != HandState.Missing;
            double Cost(HandSample s, bool left) => s == null ? 0 :
                (left ? Left : Right).Cost(s, left ? PosePair.Left : PosePair.Right, time,
                    skew, left, mirroredInput, absent, useLabel);
            if (a != null)
            {
                double difference = Cost(a, true) + Cost(b, false) - Cost(a, false) - Cost(b, true);
                // A label by itself cannot resolve a crossing. Keep the last reliable assignment.
                if (Math.Abs(difference) < .012 || (b != null &&
                    Math.Abs(a.Image[0].X-b.Image[0].X) + Math.Abs(a.Image[0].Y-b.Image[0].Y) < .025))
                    a = b = null;
                else if (difference > 0) (a, b) = (b, a);
            }
            if (a != null) Left.Take(a, id, time, HandTrack.Conflicts(a, true, mirroredInput));
            if (b != null) Right.Take(b, id, time, HandTrack.Conflicts(b, false, mirroredInput));
            Left.Age(now, a == null);
            Right.Age(now, b == null);
            return true;
        }
    }
}
