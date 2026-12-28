using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        public sealed partial class Arm
        {
            const float SettleSeconds = .5f, ForearmRadius = .03f;
            internal StancePose.Arm Stance;
            internal float StanceWeight;
            // 1 while the arm hangs in its stance, 0 while the performer moves it.
            float settled = 1;
            bool posed, rolling;
            Quaternion bareUpper, bareLower, bareHand;
            float upperRoll, lowerRoll, palmRoll;
            Turnover shoulderTurn, forearmTurn;
            const float ForearmRoll = 85, ShoulderRoll = 60, SeatedShare = .5f, RollOverlap = 5, MovingRollOverlap = 45;

            // An angle that turns over to the other side and does not jump there.
            struct Turnover
            {
                const float Jump = 15, Speed = 400;
                float goal, shift;

                internal float Ease(float to, bool first, float dt)
                {
                    if (first) shift = 0;
                    else if (Mathf.Abs(to - goal) > Jump) shift += goal - to;
                    goal = to;
                    shift = Mathf.MoveTowards(shift, 0, Speed * dt);
                    return to + shift;
                }
            }

            Quaternion Chest => Shoulder.parent.rotation * Quaternion.Inverse(torsoBind);
            Quaternion ChestFrame => Chest * Quaternion.LookRotation(ahead);

            float Outward => Vector3.Dot(side, Vector3.Cross(Vector3.up, ahead)) < 0 ? -1 : 1;

            // The same directions as in the stance. Hands in front of the body also keep their distance from its
            // middle, so folded arms meet on narrow and wide shoulders alike.
            Vector3 StanceWrist(out float inside)
            {
                var goal = Stance.Upper * A + Stance.Lower * B;
                float outward = Outward, scale = Reach / (Stance.Source.y + Stance.Source.z);
                float reached = Stance.Source.x + outward * (Stance.Upper.x * Stance.Source.y + Stance.Lower.x * Stance.Source.z);
                // Hands that move and meet, as in clapping, do so at any width. That starts well before the middle.
                inside = Mathf.Clamp01((1 - reached / Stance.Source.x) * (1 + Stance.Free));
                goal.x -= outward * inside * (HalfWidth - scale * Stance.Source.x);
                return goal;
            }

            // How far the wrist has to come forward for the forearm to lie on the chest and its clothes, not in them.
            // It presses in a little. Near the elbow the arm passes the side of the chest anyway.
            internal float Crowding()
            {
                if (Surface == null || StanceWeight == 0) return 0;
                var wrist = StanceWrist(out float inside);
                if (inside == 0) return 0;
                var elbow = Stance.Upper * A;
                float most = 0;
                for (float along = .55f; along < 1.01f; along += .15f)
                {
                    var p = Vector3.Lerp(elbow, wrist, along);
                    if (Surface.TryChest(Outward * HalfWidth + p.x, -p.y, out float front))
                        most = Mathf.Max(most, (front + Reach * ForearmRadius - p.z) / along);
                }
                return inside * Mathf.Min(most, Reach * .35f);
            }

            // Hands far apart move in lengths of the arm. Close to each other their own size counts, or small hands would
            // never touch and large ones reach through each other. Palms that face each other that close are touching.
            const float Touching = .9f, Leaving = 2, Together = 1, Apart = 3.5f;
            Vector3 meeting;

            internal static void Meet(Arm left, Arm right)
            {
                left.meeting = right.meeting = Vector3.zero;
                float free = Mathf.Min(left.Stance.Free, right.Stance.Free), hand = left.Stance.Source.w;
                if (free == 0 || hand <= 0) return;
                var source = right.SourcePalm - left.SourcePalm;
                float near = free * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Together, Apart, source.magnitude / hand)));
                if (near == 0) return;
                Vector3 l = left.Stance.Palm * Vector3.up, r = right.Stance.Palm * Vector3.up, normal = (l - r).normalized;
                float own = (left.palmLength + right.palmLength) / (2 * PalmShare), off = Vector3.Dot(source, normal) / hand;
                var goal = (source / hand - normal * off) * own;
                float touch = (left.halfThickness + right.halfThickness) / own;
                float facing = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.2f, -.6f, Vector3.Dot(l, r)));
                goal += normal * (Mathf.Lerp(off, Mathf.Lerp(touch, off, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Touching, Leaving, off))), facing) * own);
                var step = (goal - (right.StancePalm - left.StancePalm)) * (near / 2);
                (left.meeting, right.meeting) = (-step, step);
            }

            // Both palms seen from the middle of the shoulders, there and here.
            Vector3 SourcePalm => new Vector3(Outward * Stance.Source.x, 0, 0) + Stance.Upper * Stance.Source.y + Stance.Lower * Stance.Source.z +
                Stance.Palm * Vector3.forward * (Stance.Source.w * PalmShare);

            Vector3 StancePalm
            {
                get
                {
                    var wrist = StanceWrist(out float inside);
                    return new Vector3(Outward * HalfWidth, 0, inside * Forward) + wrist + Stance.Palm * Vector3.forward * palmLength;
                }
            }

            Vector3 StanceGoal(Vector3 hanging, ref Vector3 pole)
            {
                var goal = StanceWrist(out float inside);
                goal.z += inside * Forward;
                goal += meeting;
                // A hand at the side rests against the clothes, not inside them. Its knuckles arrive there first.
                float outward = Outward;
                // One that moves in front of the body is not at the side.
                float beside = (1 - inside) * (1 - Stance.Free * Mathf.Clamp01(Mathf.Abs(goal.z) / (Reach * .3f)));
                if (beside > 0 && Surface != null && Surface.TryFlank(outward < 0, -goal.y / Reach, out float flank))
                {
                    float knuckles = Mathf.Max(.4f, -outward * (Stance.Palm * Vector3.forward).x) * palmLength / PalmShare;
                    float missing = flank * Reach + knuckles - outward * goal.x;
                    goal.x += outward * beside * Mathf.Clamp(missing, 0, Reach * .35f);
                }
                var frame = ChestFrame;
                if (lap > 0) goal = Vector3.Lerp(goal, Quaternion.Inverse(frame) * (lapWrist - Upper.position), lap);
                goal = Vector3.ClampMagnitude(goal, Reach * .999f);
                var elbow = Vector3.ProjectOnPlane(Stance.Upper, goal).normalized;
                pole = Vector3.Slerp(pole, frame * elbow, StanceWeight);
                goal = Vector3.Slerp(hanging, frame * goal, StanceWeight);
                pole = Vector3.ProjectOnPlane(pole, goal).normalized;
                return goal;
            }

            internal void Read(System.Func<Transform, Transform> twin, StancePose.Arm into)
            {
                var chest = Quaternion.Inverse(twin(Shoulder.parent).rotation * Quaternion.Inverse(torsoBind) * Quaternion.LookRotation(ahead));
                Vector3 upper = twin(Upper).position, lower = twin(Lower).position, hand = twin(Hand).position;
                into.Upper = chest * (lower - upper).normalized;
                into.Lower = chest * (hand - lower).normalized;
                var palm = twin(Hand).rotation * frameInHand;
                into.Palm = chest * palm;
                Fingers.Read(twin, hand, Quaternion.Inverse(palm), into.Hand);
            }

            // The hanging arm in degrees: how far it stands off the body, and the bend of its elbow.
            public const float LeastSpread = 8, MostSpread = 35, IdleBend = 10;
            internal float Spread = LeastSpread;

            // As close as the arm hangs without reaching into the body and its clothes.
            internal float FreeSpread()
            {
                for (float spread = LeastSpread; spread < MostSpread; spread++)
                {
                    float angle = spread * Mathf.Deg2Rad;
                    bool free = true;
                    // From above the wrist to the knuckles. Sleeves may touch the body further up.
                    for (float along = A + B * .5f; along <= Reach + palmLength && free; along += Reach * .05f)
                        free = !Surface.TryFlank(Outward < 0, along * Mathf.Cos(angle) / Reach, out float flank) ||
                            along * Mathf.Sin(angle) - halfThickness * 1.5f >= flank * Reach;
                    if (free) return spread;
                }
                return MostSpread;
            }

            // While sitting the hands lie on the thighs, wherever this model has them.
            Vector3 lapWrist;
            Quaternion lapPalm = Quaternion.identity;
            float lap;

            internal void Rest(LegChain legs, Arm other)
            {
                lap = legs.Pose.Sit;
                if (lap > 0) legs.Lap(Outward < 0, Upper.position, other.Upper.position, Reach * .97f, halfThickness, palmLength, out lapWrist, out lapPalm);
            }

            // Both arms come forward together, so the upper one stays on the lower one.
            internal float Forward;
            internal float HalfWidth;
            internal SurfaceLandmarks Surface;

            // An arm nothing moves.
            internal void Rest(float dt)
            {
                if (!Idle) return;
                LeaveStance();
                previousParent = Upper.parent.rotation;
                LowerToIdle();
                TakeStance(dt);
            }

            // Takes away what TakeStance added, so tracking continues from its own result.
            internal void LeaveStance()
            {
                if (!posed) return;
                posed = false;
                Upper.localRotation = bareUpper;
                Lower.localRotation = bareLower;
                Hand.localRotation = bareHand;
                Fingers.LeaveStance();
            }

            // How far one rotation lies from another about an axis they share. Close to half a turn the sign is
            // arbitrary. Going on from the last frame keeps the sleeve from flipping.
            static float Roll(float last, bool first, Quaternion from, Quaternion to, Vector3 axis)
            {
                (to * Quaternion.Inverse(from)).ToAngleAxis(out float angle, out var about);
                if (Vector3.Dot(about, axis) < 0) angle = -angle;
                return first ? Mathf.DeltaAngle(0, angle) : last + Mathf.DeltaAngle(last, angle);
            }

            // How far the forearm has to turn from here for this palm.
            float Twist(Quaternion palm)
            {
                var relative = Quaternion.Inverse(Hand.parent.rotation * handRest * frameInHand) * palm;
                return Mathf.Atan2(relative.z, relative.w) * 2 * Mathf.Rad2Deg;
            }

            // Turns arm and hand about their own length, and bends the fingers. Elbow and wrist are in place already.
            internal void TakeStance(float dt)
            {
                bool moved = Motion.State != ArmState.Rest && Motion.State != ArmState.Returning;
                settled = Mathf.MoveTowards(settled, moved ? 0 : 1, dt / SettleSeconds);
                float weight = Mathf.SmoothStep(0, 1, settled) * (Idle ? 1 : StanceWeight);
                if (weight <= 0) { rolling = false; return; }
                bool first = !rolling;
                posed = true;
                // An arm that was only put in place has nothing to go on from.
                rolling = dt > 0;
                (bareUpper, bareLower, bareHand) = (Upper.localRotation, Lower.localRotation, Hand.localRotation);
                Quaternion upper = Upper.rotation, lower = Lower.rotation;
                Vector3 along = Lower.position - Upper.position, forearm = (Hand.position - Lower.position).normalized;

                // The solver turns the hinge of the elbow into the plane of the bend, which wrings the shoulder and
                // pulls the clothes off it. Here the shoulder only swings, and the forearm carries the roll.
                var rest = Upper.parent.rotation * upperRest;
                var swing = Quaternion.FromToRotation(rest * upperAxis, along) * rest;
                Upper.rotation = swing;
                AimForearm(forearm);
                // The palm of a hanging hand faces the thigh and a little back.
                var neutral = Hand.parent.rotation * handRest * frameInHand;
                var inward = Chest * Vector3.RotateTowards(-side, -ahead, 10 * Mathf.Deg2Rad, 0);
                var palm = Quaternion.AngleAxis(Vector3.SignedAngle(Vector3.ProjectOnPlane(neutral * Vector3.up, forearm),
                    Vector3.ProjectOnPlane(inward, forearm), forearm), forearm) * neutral;
                if (StanceWeight > 0) palm = Quaternion.Slerp(palm, Quaternion.Slerp(ChestFrame * Stance.Palm, lapPalm, lap), StanceWeight);
                float twist = Twist(palm);
                palmRoll = first ? Mathf.DeltaAngle(0, twist) : palmRoll + Mathf.DeltaAngle(palmRoll, twist);
                // On the way between two stances the palm can pass half a turn. The same palm is then closer from
                // the other side. Going on would hold the forearm at the wrong limit and wring the elbow.
                if (Mathf.Abs(palmRoll) > 180 + Mathf.Lerp(RollOverlap, MovingRollOverlap, Stance?.Free ?? 0))
                    palmRoll = Mathf.DeltaAngle(0, palmRoll);
                // Palms down on the thighs are far from how the arm hangs. The shoulder then shares the turn with the elbow.
                float shoulder = shoulderTurn.Ease(Mathf.Clamp(palmRoll * SeatedShare * lap, -ShoulderRoll, ShoulderRoll), first, dt);
                float left = palmRoll - shoulder;
                if (shoulder != 0)
                {
                    Upper.rotation = swing = Quaternion.AngleAxis(shoulder, along) * swing;
                    AimForearm(forearm);
                    left += Mathf.DeltaAngle(left, Twist(palm));
                }
                float carried = Mathf.Clamp(forearmTurn.Ease(Mathf.Clamp(left, -ForearmRoll, ForearmRoll), first, dt), -ForearmRoll, ForearmRoll);
                var turned = Quaternion.AngleAxis(carried, forearm) * Lower.rotation;
                Lower.rotation = turned;
                var straight = Hand.parent.rotation * handRest;
                var hand = Quaternion.Inverse(Hand.parent.rotation) *
                    Quaternion.RotateTowards(straight, palm * Quaternion.Inverse(frameInHand), 70);

                // Whole turns gathered while the stance has the arm must not unwind when tracking takes it.
                first |= weight == 1;
                upperRoll = Roll(upperRoll, first, swing, upper, along);
                lowerRoll = Roll(lowerRoll, first, turned, lower, forearm);
                Upper.rotation = Quaternion.AngleAxis(upperRoll * (1 - weight), along) * swing;
                Lower.rotation = Quaternion.AngleAxis(lowerRoll * (1 - weight), forearm) * turned;
                Hand.localRotation = Quaternion.Slerp(bareHand, hand, weight);
                if (StanceWeight > 0) Fingers.TakeStance(Stance.Hand, weight * (Idle ? StanceWeight : 1));
            }
        }
    }
}
