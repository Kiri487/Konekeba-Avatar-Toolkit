using System;

namespace Studio
{
    // Signed degrees in the avatar's bind frame. Positive pitch leans forward.
    public readonly struct TorsoAngles
    {
        public readonly float Pitch, Yaw, Roll;
        public TorsoAngles(float pitch, float yaw, float roll)
        {
            Pitch = pitch;
            Yaw = yaw;
            Roll = roll;
        }
    }

    public sealed class TorsoMotion
    {
        public readonly ShoulderMotion Upper = new ShoulderMotion();
        const double Degrees = 180 / Math.PI;
        public TorsoAngles Raw { get; private set; }
        public TorsoAngles Center { get; private set; }
        public TorsoAngles Target { get; private set; }
        public TorsoAngles Output { get; private set; }
        public bool Shoulders { get; private set; }
        public bool Hips { get; private set; }
        public bool Calibrated { get; private set; }
        public bool PitchCalibrated { get; private set; }
        public bool Calibrating { get; private set; }
        public bool Enabled { get; set; }
        public string Status { get; private set; } = "";

        double started, first, last;
        long sequence;
        int count, hipCount;
        float pitch, yaw, roll;

        public void Reset()
        {
            Upper.Reset();
            Raw = Center = Target = Output = default;
            Enabled = Shoulders = Hips = Calibrated = PitchCalibrated = Calibrating = false;
            Status = "";
        }

        public void Begin(double now)
        {
            started = now;
            Calibrating = true;
            count = hipCount = 0;
            sequence = 0;
            Status = "Sit still, facing forward";
        }

        public void Cancel()
        {
            Calibrating = false;
            Status = "Center unchanged";
        }

        // Image and metric axes are right/down/away. A front-facing performer's
        // right/up/forward axes are their negatives. Use differences, never root position.
        void Measure(BodyPose pose, double now)
        {
            Shoulders = Hips = false;
            Raw = default;
            if (!pose.Valid(BodyJoint.LeftShoulder, now) || !pose.Valid(BodyJoint.RightShoulder, now)) return;
            var l = pose.World(BodyJoint.LeftShoulder);
            var r = pose.World(BodyJoint.RightShoulder);
            double x = l.X - r.X, y = l.Y - r.Y, z = l.Z - r.Z;
            double horizontal = Math.Sqrt(x*x + z*z);
            if (!(x > .05 && horizontal > .12 && horizontal < .9 && Math.Abs(y) < horizontal)) return;
            double turn = Math.Atan2(-z, x);
            if (Math.Abs(turn * Degrees) > 70) return;
            Shoulders = true;
            double lean = 0, tilt = Math.Atan2(y, horizontal);
            if (pose.Valid(BodyJoint.LeftHip, now) && pose.Valid(BodyJoint.RightHip, now))
            {
                var a = pose.World(BodyJoint.LeftHip);
                var b = pose.World(BodyJoint.RightHip);
                double u = (a.X + b.X - l.X - r.X) * .5;
                double v = (a.Y + b.Y - l.Y - r.Y) * .5;
                double w = (a.Z + b.Z - l.Z - r.Z) * .5;
                // Forward = right x up. Extract Unity's Y-X-Z rotation without
                // interpreting a combined side bend and forward lean as extra yaw.
                double fx = y*w - z*v, fy = z*u - x*w, fz = x*v - y*u;
                double flat = Math.Sqrt(fx*fx + fz*fz);
                if (v > .12 && v < 1 && Math.Abs(u) < 1 && Math.Abs(w) < 1 &&
                    fz > .01 && Math.Abs(fy) < flat * 1.5 && Math.Abs(fx) < fz * 2.75)
                {
                    Hips = true;
                    turn = Math.Atan2(fx, fz);
                    lean = Math.Atan2(-fy, flat);
                    double length = Math.Sqrt(flat*flat + fy*fy);
                    tilt = Math.Atan2(y * length, fz*x - fx*z);
                }
            }
            Raw = new TorsoAngles((float)(lean * Degrees), (float)(turn * Degrees),
                (float)(tilt * Degrees));
        }

        void Collect(BodyPose pose, double now)
        {
            if (now - started >= 4)
            {
                Cancel();
                Status = "Retry center - no stable shoulders";
                return;
            }
            if (!Shoulders || pose.Time < started || pose.Sequence <= sequence) return;
            sequence = pose.Sequence;
            if (count == 0 || pose.Time - last > BodyPose.Lifetime ||
                Math.Abs(Raw.Yaw - yaw) > 7 || Math.Abs(Raw.Roll - roll) > 5)
            {
                count = hipCount = 0;
                first = pose.Time;
            }
            last = pose.Time;
            count++;
            yaw += (Raw.Yaw - yaw) / count;
            roll += (Raw.Roll - roll) / count;
            if (Hips)
            {
                if (hipCount > 0 && Math.Abs(Raw.Pitch - pitch) > 7) hipCount = 0;
                pitch += (Raw.Pitch - pitch) / ++hipCount;
            }
            Upper.Collect(pose, now, count, Hips);
            if (count < 6 || last - first < .75) return;
            PitchCalibrated = hipCount >= 5 && hipCount * 4 >= count * 3;
            Upper.Commit(PitchCalibrated);
            Center = new TorsoAngles(PitchCalibrated ? pitch : 0, yaw, roll);
            Calibrated = Enabled = true;
            Calibrating = false;
            Status = PitchCalibrated ? "Seated center set" : "Recenter with hips for pitch";
        }

        static float Limit(float value, float cap) =>
            Math.Sign(value) * Math.Min(cap, Math.Max(0, Math.Abs(value) - 1.5f));

        static float Smooth(float from, float to, float dt, bool live, bool stabilize = false)
        {
            double seconds = live ? .12 : .23;
            if (live && stabilize)
            {
                // Filter around any held pose, including off-centre turns. Keep
                // full response beyond 3 degrees and let small movements converge.
                double weight = Math.Max(0, Math.Min(1, (3 - Math.Abs(to-from)) / 2.0));
                seconds += .18 * weight;
            }
            float next = from + (to - from) * (1 - (float)Math.Exp(-dt / seconds));
            return Math.Abs(next - to) < .02f ? to : next;
        }

        public void Tick(BodyPose pose, double now, float dt, bool mirror, float aspect = 1)
        {
            Measure(pose, now);
            if (Calibrating) Collect(pose, now);
            dt = Math.Max(0, Math.Min(.1f, dt));
            float shrugRoll = Upper.Tick(pose, now, dt, Enabled && Calibrated, mirror, aspect);
            bool live = Enabled && Calibrated && Shoulders;
            bool depth = live && PitchCalibrated && Hips;
            float side = mirror ? -1 : 1;
            Target = live ? new TorsoAngles(depth ? Limit(Raw.Pitch - Center.Pitch, 25) : 0,
                side * Limit(Raw.Yaw - Center.Yaw, 40), side * Limit(Raw.Roll - Center.Roll - shrugRoll, 25)) : default;
            Output = new TorsoAngles(Smooth(Output.Pitch, Target.Pitch, dt, depth),
                Smooth(Output.Yaw, Target.Yaw, dt, live, stabilize: true),
                Smooth(Output.Roll, Target.Roll, dt, live, stabilize: true));
        }
    }
}
