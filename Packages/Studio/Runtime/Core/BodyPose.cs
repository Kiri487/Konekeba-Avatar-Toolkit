using System;

namespace Studio
{
    // Anatomical sides. Preview mirroring never changes joint identity.
    public enum BodyJoint
    {
        LeftShoulder, RightShoulder, LeftElbow, RightElbow, LeftWrist, RightWrist,
        LeftHip, RightHip, Nose, LeftEyeInner, LeftEye, LeftEyeOuter, RightEyeInner,
        RightEye, RightEyeOuter, LeftEar, RightEar, MouthLeft, MouthRight,
        LeftLittle, RightLittle, LeftIndex, RightIndex, LeftThumb, RightThumb,
        LeftKnee, RightKnee, LeftAnkle, RightAnkle, LeftHeel, RightHeel, LeftToe, RightToe
    }

    public readonly struct BodyPoint
    {
        public readonly float X, Y, Z, Visibility, Presence;
        public BodyPoint(float x, float y, float z, float visibility, float presence)
        {
            X = x;
            Y = y;
            Z = z;
            Visibility = visibility;
            Presence = presence;
        }

        // Missing confidence is NaN. Require evidence of visibility even if presence is high.
        internal bool HasFiniteSum => !float.IsNaN(X + Y + Z) && !float.IsInfinity(X + Y + Z);
        public bool Reliable => HasFiniteSum
            && Visibility >= .6f && Visibility <= 1
            && (float.IsNaN(Presence) || Presence >= .6f && Presence <= 1);
    }

    public sealed class BodyPose
    {
        public const double Lifetime = .25;
        public long Sequence { get; private set; }
        public double Time { get; private set; }
        public bool Detected { get; private set; }
        readonly BodyPoint[] normalized = new BodyPoint[Enum.GetValues(typeof(BodyJoint)).Length];
        readonly BodyPoint[] world = new BodyPoint[Enum.GetValues(typeof(BodyJoint)).Length];

        public BodyPoint Image(BodyJoint joint) => normalized[(int)joint];
        // Hip-relative estimate in metres, never a character transform.
        public BodyPoint World(BodyJoint joint) => world[(int)joint];
        public bool Fresh(double now) => Detected && now >= Time && now - Time <= Lifetime;

        public bool Valid(BodyJoint joint, double now)
        {
            var p = Image(joint);
            return Fresh(now) && p.Reliable && World(joint).Reliable &&
                p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1;
        }

        public bool Begin(long sequence, double time, bool detected)
        {
            if (sequence <= Sequence || !(time >= Time) || double.IsInfinity(time)) return false;
            Sequence = sequence;
            Time = time;
            Detected = detected;
            Array.Clear(normalized, 0, normalized.Length);
            Array.Clear(world, 0, world.Length);
            return true;
        }

        public void Set(BodyJoint joint, BodyPoint imagePoint, BodyPoint worldPoint)
        {
            normalized[(int)joint] = imagePoint;
            world[(int)joint] = worldPoint;
        }
    }
}
