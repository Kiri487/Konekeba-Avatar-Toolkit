using System;

namespace Studio
{
    // Clavicle angles in degrees, translation in avatar shoulder widths.
    public readonly struct ShoulderOutput
    {
        public readonly float Left, Right, X, Y;
        public ShoulderOutput(float left, float right, float x, float y)
        {
            Left = left;
            Right = right;
            X = x;
            Y = y;
        }
    }

    public sealed class ShoulderMotion
    {
        struct Reference
        {
            public int Count;
            public float Left, Right, X, Y;

            public void Add(float l, float r, float x, float y)
            {
                Count++;
                Left += (l - Left) / Count;
                Right += (r - Right) / Count;
                X += (x - X) / Count;
                Y += (y - Y) / Count;
            }
        }

        struct Center
        {
            public float Width, ImageWidth;
            public Reference Pelvis, Ears, Shoulders;
        }

        Center center, pending;
        public bool Follow { get; set; }
        public bool Shrug { get; set; } = true;
        float gain = 1, shrugGain = 1;
        static float ClampGain(float value) => float.IsNaN(value) ? 1 : Math.Max(0, Math.Min(2, value));
        public float Gain { get => gain; set => gain = ClampGain(value); }
        public float ShrugGain { get => shrugGain; set => shrugGain = ClampGain(value); }
        public bool CanFollow => center.ImageWidth > .04f;
        public float Width => center.Width;
        public bool HipAnchor => center.Pelvis.Count > 0;
        public bool CanShrug => HipAnchor || center.Ears.Count > 0;
        public bool PositionLive { get; private set; }
        public bool LeftLive { get; private set; }
        public bool RightLive { get; private set; }
        public ShoulderOutput Output { get; private set; }

        internal void Reset()
        {
            pending = center = default;
            Output = default;
            PositionLive = LeftLive = RightLive = false;
        }

        static float Distance(BodyPoint p, BodyPoint a, BodyPoint b)
        {
            float x = p.X - (a.X + b.X) * .5f;
            float y = p.Y - (a.Y + b.Y) * .5f;
            float z = p.Z - (a.Z + b.Z) * .5f;
            return (float)Math.Sqrt(x*x + y*y + z*z);
        }

        static bool Pair(BodyPose pose, double now, BodyJoint a, BodyJoint b) =>
            pose.Valid(a, now) && pose.Valid(b, now);

        static void Sample(ref Reference sample, BodyPose pose, BodyJoint a, BodyJoint b)
        {
            var l = pose.World(a);
            var r = pose.World(b);
            float left = Distance(pose.World(BodyJoint.LeftShoulder), l, r);
            float right = Distance(pose.World(BodyJoint.RightShoulder), l, r);
            if (!(left > .05f && left < 1.2f && right > .05f && right < 1.2f)) return;
            sample.Add(left, right, (pose.Image(a).X + pose.Image(b).X) * .5f,
                (pose.Image(a).Y + pose.Image(b).Y) * .5f);
        }

        // Share the torso's accepted calibration window. A failed retry never
        // replaces a working reference or switches position anchors mid-motion.
        internal void Collect(BodyPose pose, double now, int count, bool hips)
        {
            if (count == 1) pending = default;
            var l = pose.World(BodyJoint.LeftShoulder);
            var r = pose.World(BodyJoint.RightShoulder);
            pending.Width += (Distance(l, r, r) - pending.Width) / count;
            var a = pose.Image(BodyJoint.LeftShoulder);
            var b = pose.Image(BodyJoint.RightShoulder);
            pending.ImageWidth += (Math.Abs(a.X - b.X) - pending.ImageWidth) / count;
            pending.Shoulders.Add(0, 0, (a.X + b.X) * .5f, (a.Y + b.Y) * .5f);
            if (hips) Sample(ref pending.Pelvis, pose, BodyJoint.LeftHip, BodyJoint.RightHip);
            if (Pair(pose, now, BodyJoint.LeftEar, BodyJoint.RightEar))
                Sample(ref pending.Ears, pose, BodyJoint.LeftEar, BodyJoint.RightEar);
        }

        internal void Commit(bool hips)
        {
            center = pending;
            if (!hips || center.Pelvis.Count * 4 < center.Shoulders.Count * 3) center.Pelvis = default;
            if (center.Ears.Count * 4 < center.Shoulders.Count * 3) center.Ears = default;
        }

        static float Filter(float value, float goal, float dt, bool live)
        {
            float next = value + (goal - value) * (1 - (float)Math.Exp(-dt / (live ? .105 : .22)));
            return Math.Abs(next - goal) < .0005f ? goal : next;
        }

        static float Shift(float value, float gain, float cap) =>
            Math.Sign(value) * Math.Min(cap, Math.Max(0, Math.Abs(value) - .025f) * gain);

        // Small clavicle angle changes move the whole arm. Dampen them without
        // slowing a deliberate shrug, the final return to rest or torso translation.
        static float FilterLift(float value, float goal, float dt, bool live)
        {
            float error = Math.Abs(goal-value);
            if (live && error > .1f && error < 5)
                dt /= 1 + Math.Min(1, (5-error)/3.5f);
            return Filter(value, goal, dt, live);
        }

        // Distance from the pelvis is invariant under rigid torso rotation.
        // In tighter framing the ear midpoint provides a less precise inverse cue.
        float Lift(BodyPose pose, BodyJoint joint, float neutral, bool pelvis)
        {
            var a = pose.World(pelvis ? BodyJoint.LeftHip : BodyJoint.LeftEar);
            var b = pose.World(pelvis ? BodyJoint.RightHip : BodyJoint.RightEar);
            float d = Distance(pose.World(joint), a, b);
            if (!(d > .05f && d < 1.2f)) return 0;
            float rise = (d - neutral) * (pelvis ? 1.08f : -1.45f) / center.Width;
            return Math.Min(.22f, Math.Max(0, rise - .025f));
        }

        internal float Tick(BodyPose pose, double now, float dt, bool enabled, bool mirror, float aspect)
        {
            bool pelvis = HipAnchor && Pair(pose, now, BodyJoint.LeftHip, BodyJoint.RightHip);
            bool reference = pelvis || (center.Ears.Count > 0 && Pair(pose, now, BodyJoint.LeftEar, BodyJoint.RightEar));
            bool left = pose.Valid(BodyJoint.LeftShoulder, now);
            bool right = pose.Valid(BodyJoint.RightShoulder, now);
            LeftLive = enabled && left && reference;
            RightLive = enabled && right && reference;
            var neutral = pelvis ? center.Pelvis : center.Ears;
            float l = LeftLive ? Lift(pose, BodyJoint.LeftShoulder, neutral.Left, pelvis) : 0;
            float r = RightLive ? Lift(pose, BodyJoint.RightShoulder, neutral.Right, pelvis) : 0;

            float x = 0, y = 0;
            PositionLive = enabled && Follow && CanFollow && aspect > 0 && !float.IsInfinity(aspect)
                && (HipAnchor ? pelvis : left && right);
            if (PositionLive)
            {
                var anchor = HipAnchor ? center.Pelvis : center.Shoulders;
                var a = pose.Image(HipAnchor ? BodyJoint.LeftHip : BodyJoint.LeftShoulder);
                var b = pose.Image(HipAnchor ? BodyJoint.RightHip : BodyJoint.RightShoulder);
                float dx = (anchor.X - (a.X + b.X) * .5f) / center.ImageWidth;
                float dy = (anchor.Y - (a.Y + b.Y) * .5f) / (center.ImageWidth * aspect);
                if (!HipAnchor) dy -= (l + r) * .5f;
                x = Shift(mirror ? -dx : dx, Gain, .65f);
                y = Shift(dy, Gain, .35f);
            }
            float scale = Shrug ? 110 * ShrugGain : 0;
            Output = new ShoulderOutput(
                FilterLift(Output.Left, Math.Min(24, (mirror ? r : l) * scale), dt, mirror ? RightLive : LeftLive),
                FilterLift(Output.Right, Math.Min(24, (mirror ? l : r) * scale), dt, mirror ? LeftLive : RightLive),
                Filter(Output.X, x, dt, PositionLive), Filter(Output.Y, y, dt, PositionLive));
            return Shrug && LeftLive && RightLive ? (float)(Math.Atan(r - l) * 180 / Math.PI) : 0;
        }
    }
}
