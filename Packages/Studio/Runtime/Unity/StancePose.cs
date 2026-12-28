using System;
using UnityEngine;

namespace Studio.Validation
{
    // Saved by number, so new ones go to the end.
    public enum Stance { Flat, Natural, HandOnHip, ArmsFolded, SitUpright, SitOpen, SitCrossed, SitKneesIn }

    // One way to stand, for any body. Seen from the character: right, up and forward.
    public sealed class StancePose
    {
        // The foot against where the model has it, in leg lengths. Turns are in degrees.
        public struct Leg
        {
            public float X, Z, Foot, Knee;
            public static Leg Lerp(Leg a, Leg b, float t) => new Leg
            {
                X = Mathf.Lerp(a.X, b.X, t), Z = Mathf.Lerp(a.Z, b.Z, t),
                Foot = Mathf.LerpAngle(a.Foot, b.Foot, t), Knee = Mathf.LerpAngle(a.Knee, b.Knee, t)
            };
        }

        // How far knees and toes point outwards while sitting, in degrees.
        public struct Seat
        {
            public float Open, Toes;
            // 1 with the right leg over the left one, and with the knees touching.
            public float Crossed, Together;
            public static Seat Lerp(Seat a, Seat b, float t) => new Seat
            {
                Open = Mathf.Lerp(a.Open, b.Open, t), Toes = Mathf.Lerp(a.Toes, b.Toes, t),
                Crossed = Mathf.Lerp(a.Crossed, b.Crossed, t), Together = Mathf.Lerp(a.Together, b.Together, t)
            };
        }

        // Seen from the chest. The points of the hand lie in the frame of its palm.
        public sealed class Arm
        {
            public Vector3 Upper, Lower;
            public Quaternion Palm = Quaternion.identity;
            public readonly Vector3[] Hand = new Vector3[21];
            // The body it was taken from: half the width of the shoulders, the lengths of the arm, and the hand up to the knuckles.
            internal Vector4 Source = new Vector4(SourceShoulder, SourceUpper, SourceLower);
            // 1 for a movement, whose hands go anywhere around the body.
            internal float Free;

            internal void Lerp(Arm a, Arm b, float t)
            {
                Upper = Vector3.Slerp(a.Upper, b.Upper, t);
                Lower = Vector3.Slerp(a.Lower, b.Lower, t);
                Palm = Quaternion.Slerp(a.Palm, b.Palm, t);
                Source = Vector4.Lerp(a.Source, b.Source, t);
                Free = Mathf.Lerp(a.Free, b.Free, t);
                for (int i = 0; i < Hand.Length; i++) Hand[i] = Vector3.Lerp(a.Hand[i], b.Hand[i], t);
            }
        }

        // Shoulders and arms of the body the numbers were taken from.
        internal const float SourceShoulder = .174f, SourceUpper = .297f, SourceLower = .28f;

        public Vector3 Shift;
        public Quaternion Hips = Quaternion.identity, Chest = Quaternion.identity;
        public Leg LeftLeg, RightLeg;
        public readonly Arm LeftArm = new Arm(), RightArm = new Arm();
        // Without any, the arms hang down as set for lost hands.
        public float Arms { get; private set; }
        // 1 while sitting. The legs are folded and the hands lie on the thighs.
        public float Sit { get; private set; }
        public Seat Seated { get; private set; }

        // 1 in a movement from a file, which has places of its own for hips and legs. In lengths of the leg from where
        // the model stands, and as turns of the bones, first the left leg.
        public float Free { get; private set; }
        internal Vector3 Place;
        internal readonly Quaternion[] Limbs = new Quaternion[6];
        // How far the movement as a whole lies below standing.
        internal float Level;

        internal static StancePose Moving() => new StancePose { Arms = 1, Free = 1 };

        StancePose() { }

        StancePose(float[] n, Seat seat) : this(n)
        {
            (Sit, Seated) = (1, seat);
            if (seat.Crossed == 0) return;
            // Hands on a round knee bend over it, like the one that hangs relaxed.
            var relaxed = new StancePose(StanceData.NaturalOut).RightArm.Hand;
            for (int i = 0; i < relaxed.Length; i++)
            {
                RightArm.Hand[i] = relaxed[i];
                LeftArm.Hand[i] = Vector3.Scale(relaxed[i], new Vector3(-1, 1, 1));
            }
        }

        StancePose(float[] n)
        {
            int i = 0;
            Vector3 V() => new Vector3(n[i++], n[i++], n[i++]);
            Quaternion Q() => new Quaternion(n[i++], n[i++], n[i++], n[i++]).normalized;
            Leg L() => new Leg { X = n[i++], Z = n[i++], Foot = n[i++], Knee = n[i++] };
            Shift = V();
            Hips = Q();
            Chest = Q();
            LeftLeg = L();
            RightLeg = L();
            foreach (var arm in new[] { LeftArm, RightArm })
            {
                arm.Upper = V();
                arm.Lower = V();
                arm.Palm = Q();
                for (int p = 1; p < arm.Hand.Length; p++) arm.Hand[p] = V();
            }
            if (i != n.Length) throw new InvalidOperationException("Stance data");
            Arms = 1;
        }

        void Lerp(StancePose a, StancePose b, float t)
        {
            Shift = Vector3.Lerp(a.Shift, b.Shift, t);
            Hips = Quaternion.Slerp(a.Hips, b.Hips, t);
            Chest = Quaternion.Slerp(a.Chest, b.Chest, t);
            LeftLeg = Leg.Lerp(a.LeftLeg, b.LeftLeg, t);
            RightLeg = Leg.Lerp(a.RightLeg, b.RightLeg, t);
            // Arms that hang down have no pose of their own to come from.
            float arms = a.Arms == 0 ? 1 : b.Arms == 0 ? 0 : t;
            LeftArm.Lerp(a.LeftArm, b.LeftArm, arms);
            RightArm.Lerp(a.RightArm, b.RightArm, arms);
            Arms = Mathf.Lerp(a.Arms, b.Arms, t);
            // Neither do legs that stand.
            Seated = Seat.Lerp(a.Seated, b.Seated, a.Sit == 0 ? 1 : b.Sit == 0 ? 0 : t);
            Sit = Mathf.Lerp(a.Sit, b.Sit, t);
            float free = a.Free == 0 ? 1 : b.Free == 0 ? 0 : t;
            if (a.Free > 0 || b.Free > 0)
            {
                Place = Vector3.Lerp(a.Place, b.Place, free);
                Level = Mathf.Lerp(a.Level, b.Level, free);
                for (int i = 0; i < Limbs.Length; i++) Limbs[i] = Quaternion.Slerp(a.Free == 0 ? b.Limbs[i] : a.Limbs[i], b.Free == 0 ? a.Limbs[i] : b.Limbs[i], free);
            }
            Free = Mathf.Lerp(a.Free, b.Free, t);
        }

        static readonly StancePose flat = new StancePose();
        static readonly Seat upright = new Seat { Open = 3, Toes = 4 }, open = new Seat { Open = 14, Toes = 16 },
            crossed = new Seat { Crossed = 1 }, kneesIn = new Seat { Together = 1, Toes = -14 };
        static readonly StancePose[] breathedOut =
        {
            flat, new StancePose(StanceData.NaturalOut), new StancePose(StanceData.HandOnHipOut), new StancePose(StanceData.ArmsFoldedOut),
            new StancePose(StanceData.SeatedOut, upright), new StancePose(StanceData.SeatedOut, open),
            new StancePose(StanceData.SeatedOut, crossed), new StancePose(StanceData.SeatedOut, kneesIn)
        };
        static readonly StancePose[] breathedIn =
        {
            flat, new StancePose(StanceData.NaturalIn), new StancePose(StanceData.HandOnHipIn), new StancePose(StanceData.ArmsFoldedIn),
            new StancePose(StanceData.SeatedIn, upright), new StancePose(StanceData.SeatedIn, open),
            new StancePose(StanceData.SeatedIn, crossed), new StancePose(StanceData.SeatedIn, kneesIn)
        };

        // Goes from one stance to another, and through every breath.
        public sealed class Blend
        {
            const float Seconds = .6f;
            readonly StancePose from = new StancePose(), goal = new StancePose();
            float progress = 1, breath = -1;
            bool started;
            int run;
            public readonly StancePose Now = new StancePose();
            public Stance Stance { get; private set; }

            // At once on a new model. Returns whether anything moved.
            // A movement takes the place of the stance, and its run counts up whenever it starts anew.
            public bool Tick(Stance stance, float level, float dt, StancePose movement = null, int movementRun = 0)
            {
                if (movement == null) movementRun = 0;
                bool changed = stance != Stance || movementRun != run;
                if (changed)
                {
                    from.Lerp(Now, Now, 0);
                    progress = started ? 0 : 1;
                    Stance = stance;
                    run = movementRun;
                }
                started = true;
                if (!changed && movement == null && progress == 1 && (level == breath || stance == Stance.Flat)) return false;
                breath = level;
                if (!changed) progress = Mathf.Min(1, progress + Mathf.Clamp(dt, 0, .1f) / Seconds);
                if (movement != null) goal.Lerp(movement, movement, 0);
                else goal.Lerp(breathedOut[(int)stance], breathedIn[(int)stance], level);
                if (progress == 1) Now.Lerp(goal, goal, 0);
                else Now.Lerp(from, goal, Mathf.SmoothStep(0, 1, progress));
                return true;
            }
        }
    }
}
