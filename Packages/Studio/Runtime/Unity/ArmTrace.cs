using System;
using System.IO;
using UnityEngine;

namespace Studio.Validation
{
    // Local diagnostic input, not an animation export. Times are relative to
    // the clip; a one-second offset keeps pre-roll sensor timestamps positive.
    public static class ArmTrace
    {
        const int Magic = 0x41535401;
        const int ContactMagic = 0x41535402;
        public const int MaxBytes = 8*1024*1024;
        const int MaxFrames = 12000;
        public const int Seconds = 10;

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid arm trace");
        }

        public sealed class Writer
        {
            readonly MemoryStream bytes = new MemoryStream(512*1024);
            readonly BinaryWriter output;
            readonly double start;
            readonly bool contact;
            long poseId, handId;
            int frames;
            double previous = -1;

            public Writer(double start, int exercise, bool mirror, float aspect, float width, TorsoAngles center,
                bool contact = false, float smooth = .085f, float neckShare = .23f)
            {
                this.start = start;
                output = new BinaryWriter(bytes);
                this.contact = contact;
                output.Write(contact ? ContactMagic : Magic);
                output.Write(exercise);
                output.Write(mirror);
                output.Write(aspect);
                output.Write(width);
                Angles(center);
                if (contact) { output.Write(smooth); output.Write(neckShare); }
            }

            void Angles(TorsoAngles a) { output.Write(a.Pitch); output.Write(a.Yaw); output.Write(a.Roll); }
            void Point(BodyPoint p)
            {
                output.Write(p.X); output.Write(p.Y); output.Write(p.Z);
                output.Write(p.Visibility); output.Write(p.Presence);
            }

            void Sample(HandSample hand)
            {
                output.Write(hand != null);
                if (hand == null) return;
                output.Write((int)hand.Label);
                output.Write(hand.LabelScore);
                for (int i=0;i<HandSample.Count;i++) { Point(hand.Image[i]); Point(hand.World[i]); }
            }

            public void Add(double now, float dt, BodyPose pose, HandTracking hands, TorsoAngles target,
                TorsoAngles torso, ShoulderOutput shoulders, HumanoidHands rig, Quaternion head = default)
            {
                double elapsed = now-start;
                if (elapsed <= previous) return;
                Require(elapsed >= 0 && elapsed <= Seconds && ++frames <= MaxFrames && bytes.Length < MaxBytes-4096);
                previous = elapsed;
                output.Write(elapsed);
                output.Write(Mathf.Clamp(dt,0,.04f));
                Angles(target);
                Angles(torso);
                output.Write(shoulders.Left); output.Write(shoulders.Right);
                output.Write(shoulders.X); output.Write(shoulders.Y);
                if (contact)
                {
                    output.Write(head.x); output.Write(head.y); output.Write(head.z); output.Write(head.w);
                }
                // Preserve arrival order independently of each worker's capture time.
                bool body = pose.Sequence > poseId && pose.Time >= start-BodyPose.Lifetime;
                output.Write(body);
                if (body)
                {
                    output.Write(poseId = pose.Sequence);
                    output.Write(1+(pose.Time-start));
                    output.Write(pose.Detected);
                    for (int i=0;i<(contact ? 19 : 8);i++)
                    {
                        Point(pose.Image((BodyJoint)i));
                        Point(pose.World((BodyJoint)i));
                    }
                }
                bool hand = hands.Sequence > handId && hands.Time >= start-BodyPose.Lifetime;
                output.Write(hand);
                if (hand)
                {
                    output.Write(handId = hands.Sequence);
                    output.Write(1+(hands.Time-start));
                    Sample(hands.First);
                    Sample(hands.Second);
                }
                // Independent reference for comparing solvers. Never used as IK input.
                void Position(Vector3 v) { output.Write(v.x); output.Write(v.y); output.Write(v.z); }
                void Arm(HumanoidHands.Arm arm)
                {
                    Position(arm.Upper.position); Position(arm.Lower.position); Position(arm.Hand.position);
                }
                Arm(rig.Left); Arm(rig.Right);
            }

            public byte[] Finish()
            {
                Require(previous >= Seconds-.5 && poseId > 0 && handId > 0);
                output.Write(-1d);
                return bytes.ToArray();
            }
        }

        public sealed class Reader
        {
            readonly BinaryReader input;
            readonly HandSample first = new HandSample(), second = new HandSample();
            public readonly BodyPose Pose = new BodyPose();
            public readonly HandTracking Hands = new HandTracking();
            public readonly Vector3[] Original = new Vector3[6];
            public readonly int Exercise;
            public readonly bool Mirror;
            public readonly bool Contact;
            public readonly float Smooth, NeckShare;
            public Quaternion Head { get; private set; } = Quaternion.identity;
            public readonly float Aspect, Width;
            public readonly TorsoAngles Center;
            public TorsoAngles Target { get; private set; }
            public TorsoAngles Torso { get; private set; }
            public ShoulderOutput Shoulders { get; private set; }
            public double Time { get; private set; }
            public float Delta { get; private set; }
            public bool Done => next == -1;
            double next;
            int frames;

            public Reader(byte[] bytes)
            {
                Require(bytes != null && bytes.Length <= MaxBytes);
                input = new BinaryReader(new MemoryStream(bytes,false));
                int version = input.ReadInt32();
                Contact = version == ContactMagic;
                Require(Contact || version == Magic);
                Exercise = input.ReadInt32();
                Require((uint)Exercise < 5);
                Mirror = Flag();
                Aspect = Number(.01f,100);
                Width = Number(.12f,1);
                Center = Angles();
                if (Contact) { Smooth = Number(0,.5f); NeckShare = Number(0,1); }
                next = input.ReadDouble();
                Require(next >= 0 && next < .5);
            }

            bool Flag()
            {
                byte value = input.ReadByte();
                Require(value <= 1);
                return value == 1;
            }

            float Number(float min, float max)
            {
                float value = input.ReadSingle();
                Require(value >= min && value <= max);
                return value;
            }

            float Score()
            {
                float value = input.ReadSingle();
                Require(float.IsNaN(value) || value >= 0 && value <= 1);
                return value;
            }

            TorsoAngles Angles() => new TorsoAngles(Number(-180,180),Number(-180,180),Number(-180,180));
            BodyPoint Point() => new BodyPoint(Number(-20,20),Number(-20,20),Number(-20,20),Score(),Score());

            HandSample Sample(HandSample sample)
            {
                if (!Flag()) return null;
                sample.Label = (HandSide)input.ReadInt32();
                sample.LabelScore = Score();
                for (int i=0;i<HandSample.Count;i++) { sample.Image[i] = Point(); sample.World[i] = Point(); }
                Require(sample.Valid());
                return sample;
            }

            public bool ReadDue(double elapsed)
            {
                if (Done || next > elapsed) return false;
                Require(++frames <= MaxFrames);
                double current = next;
                Time = 1+current;
                Delta = Number(0,.04f);
                Target = Angles();
                Torso = Angles();
                Shoulders = new ShoulderOutput(Number(0,24),Number(0,24),Number(-.65f,.65f),Number(-.35f,.35f));
                if (Contact)
                {
                    var q = new Quaternion(Number(-1.01f,1.01f),Number(-1.01f,1.01f),Number(-1.01f,1.01f),Number(-1.01f,1.01f));
                    Require(Mathf.Abs(Quaternion.Dot(q,q)-1)<.01f);
                    Head = q.normalized;
                }
                if (Flag())
                {
                    long id = input.ReadInt64();
                    double stamp = input.ReadDouble();
                    Require(stamp <= Time && Pose.Begin(id,stamp,Flag()));
                    for (int i=0;i<(Contact ? 19 : 8);i++) Pose.Set((BodyJoint)i,Point(),Point());
                    Hands.Body(Pose,Time);
                }
                if (Flag())
                {
                    long id = input.ReadInt64();
                    double stamp = input.ReadDouble();
                    var a = Sample(first);
                    var b = Sample(second);
                    Require(Hands.Push(id,stamp,Time,a,b));
                }
                else Hands.Tick(Time);
                for (int i=0;i<Original.Length;i++)
                    Original[i] = new Vector3(Number(-10000,10000),Number(-10000,10000),Number(-10000,10000));
                next = input.ReadDouble();
                if (Done) Require(current >= Seconds-.5 && Pose.Sequence > 0 && Hands.Sequence > 0 &&
                    input.BaseStream.Position == input.BaseStream.Length);
                else Require(next > current && next <= Seconds);
                return true;
            }
        }
    }
}
