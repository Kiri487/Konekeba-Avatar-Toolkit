using UnityEngine;

namespace Studio.Validation
{
    // Stands or sits the model down in another way. It owns the hips and legs.
    public sealed class LegChain
    {
        sealed class Limb
        {
            public Transform Upper, Lower, Foot;
            public Quaternion UpperRest, LowerRest, FootRest, UpperBind, LowerBind, FootBind;
            public Vector3 Hip, Knee, Ankle, Pole;
            public float A, B;
            public float Length => Vector3.Distance(Hip, Ankle);
        }

        readonly Transform root, hips;
        readonly FaceRig.TorsoChain torso;
        readonly Quaternion body;
        // The hips turn about the middle between both legs.
        readonly Vector3 hipsPlace, pivot;
        readonly Quaternion hipsBind, hipsLocal, chestBind;
        readonly Vector3 hipsLocalPlace;
        readonly Limb left, right;
        readonly float length;
        readonly StancePose.Blend blend = new StancePose.Blend();
        public bool Usable { get; }
        public Stance Stance => blend.Stance;
        // What the arms take their part from.
        public StancePose Pose => blend.Now;

        public LegChain(IAvatarBinding binding, Quaternion basis, FaceRig.TorsoChain torso)
        {
            this.torso = torso;
            root = binding.Root.transform;
            body = Quaternion.Inverse(root.rotation) * basis;
            var animator = binding.Animator;
            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            left = Bind(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            right = Bind(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            // Without a spine to turn back, the head would leave with the hips.
            if (!hips || left == null || right == null || torso.Count == 0 || animator.runtimeAnimatorController) return;
            Usable = true;
            hipsPlace = Place(hips);
            hipsBind = Turn(hips);
            chestBind = Turn(torso.Top);
            hipsLocal = hips.localRotation;
            hipsLocalPlace = hips.localPosition;
            pivot = (left.Hip + right.Hip) * .5f;
            length = (left.Length + right.Length) * .5f;
            Size = LegSize.Usual;
        }

        Vector3 Place(Transform t) => Quaternion.Inverse(body) * root.InverseTransformPoint(t.position);
        Quaternion Turn(Transform t) => Quaternion.Inverse(root.rotation * body) * t.rotation;

        Limb Bind(Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones foot)
        {
            var limb = new Limb
            {
                Upper = animator.GetBoneTransform(upper), Lower = animator.GetBoneTransform(lower), Foot = animator.GetBoneTransform(foot)
            };
            if (!hips || !limb.Upper || !limb.Lower || !limb.Foot || !limb.Upper.IsChildOf(hips) ||
                !limb.Lower.IsChildOf(limb.Upper) || !limb.Foot.IsChildOf(limb.Lower)) return null;
            (limb.Hip, limb.Knee, limb.Ankle) = (Place(limb.Upper), Place(limb.Lower), Place(limb.Foot));
            limb.A = Vector3.Distance(limb.Hip, limb.Knee);
            limb.B = Vector3.Distance(limb.Knee, limb.Ankle);
            // Legs that do not hang down are not the ones of a standing model.
            if (limb.A < .001f || limb.B < .001f || limb.Hip.y - limb.Ankle.y < .8f * (limb.A + limb.B)) return null;
            (limb.UpperBind, limb.LowerBind, limb.FootBind) = (Turn(limb.Upper), Turn(limb.Lower), Turn(limb.Foot));
            (limb.UpperRest, limb.LowerRest, limb.FootRest) = (limb.Upper.localRotation, limb.Lower.localRotation, limb.Foot.localRotation);
            var knee = Vector3.ProjectOnPlane(limb.Knee - limb.Hip, limb.Ankle - limb.Hip);
            // A straight knee gives no direction, and none may bend backwards.
            limb.Pole = knee.z > 0 && knee.magnitude > .005f * limb.Length ? knee.normalized : Vector3.forward;
            return limb;
        }

        // Breath runs from 0, out, to 1, in.
        public void Tick(Stance stance, float breath, float dt, StancePose movement = null, int run = 0)
        {
            if (!Usable || !blend.Tick(stance, breath, dt, movement, run) && !resized) return;
            resized = false;
            Apply(blend.Now);
        }

        void Apply(StancePose pose)
        {
            torso.Stand(pose.Hips, pose.Chest);
            if (pose.Arms == 0)
            {
                // Exactly the model as it was.
                hips.localPosition = hipsLocalPlace;
                hips.localRotation = hipsLocal;
                Lowered = 0;
                foreach (var limb in new[] { left, right })
                    (limb.Upper.localRotation, limb.Lower.localRotation, limb.Foot.localRotation) = (limb.UpperRest, limb.LowerRest, limb.FootRest);
                return;
            }
            // Standing: the feet have their places on the floor, the hips follow.
            var shift = new Vector3(pose.Shift.x, 0, pose.Shift.z) * length;
            Vector3 Turned(Vector3 place) => pivot + pose.Hips * (place - pivot);
            Vector3 Ankle(Limb limb, StancePose.Leg leg) => limb.Ankle + new Vector3(leg.X, 0, leg.Z) * length;
            // Sink at least until both feet reach the floor without stretching a leg.
            float Sink(Limb limb, StancePose.Leg leg)
            {
                var line = Turned(limb.Hip) + shift - Ankle(limb, leg);
                return line.y - Mathf.Sqrt(Mathf.Max(0, limb.Length * limb.Length - line.x * line.x - line.z * line.z));
            }
            shift.y = -Mathf.Max(-pose.Shift.y * length, Sink(left, pose.LeftLeg), Sink(right, pose.RightLeg));

            // Sitting: the hips stay above the same spot, and the folded legs decide how high.
            var seat = pose.Seated;
            Folded l = Fold(left, 0), r = Fold(right, 1);
            // A leg that lies on the other one does not reach the floor.
            r.Drop = Mathf.Lerp(r.Drop, l.Drop, seat.Crossed);
            float drop = pose.Sit * (l.Drop + r.Drop) * .5f;
            shift = Vector3.Lerp(shift, Vector3.zero, pose.Sit);
            shift.y -= drop;
            Lowered = (pose.Free * pose.Level * length - drop) * root.lossyScale.y;

            var frame = root.rotation * body;
            hips.position = root.TransformPoint(body * Vector3.Lerp(Turned(hipsPlace) + shift, hipsPlace + pose.Place * length, pose.Free));
            hips.rotation = frame * pose.Hips * hipsBind;
            Solve(left, pose.LeftLeg, l, -1);
            Solve(right, pose.RightLeg, r, 1);
            if (pose.Free > 0)
            {
                Release(left, 0);
                Release(right, 3);
            }

            void Release(Limb limb, int first)
            {
                foreach (var bone in new[] { limb.Upper, limb.Lower, limb.Foot })
                    bone.rotation = Quaternion.Slerp(bone.rotation, frame * pose.Limbs[first++], pose.Free);
            }

            Folded Fold(Limb limb, int side)
            {
                var hip = Turned(limb.Hip);
                var way = fold.At(side, seat);
                var ankle = hip + way.Thigh * limb.A + way.Shin * limb.B;
                return new Folded { Way = way, Ankle = ankle, Drop = ankle.y - limb.Ankle.y };
            }

            void Solve(Limb limb, StancePose.Leg leg, Folded folded, float side)
            {
                var hip = Turned(limb.Hip) + shift;
                var goal = Vector3.Lerp(Ankle(limb, leg), folded.Ankle + Vector3.down * folded.Drop, pose.Sit);
                var knee = Quaternion.AngleAxis(Mathf.LerpAngle(leg.Knee, Mathf.Atan2(folded.Way.Thigh.x, folded.Way.Thigh.z) * Mathf.Rad2Deg, pose.Sit), Vector3.up);
                var pole = Vector3.Lerp(Quaternion.AngleAxis(leg.Knee, Vector3.up) * limb.Pole, folded.Way.Thigh, pose.Sit);
                PalmRig.SolveTwoBone(hip, goal, limb.A, limb.B, pole, out var bend, out var ankle);
                Quaternion Follow(Vector3 bind, Vector3 to, Quaternion rest) => Quaternion.FromToRotation(knee * bind, to) * knee * rest;
                limb.Upper.rotation = frame * Follow(limb.Knee - limb.Hip, bend - hip, limb.UpperBind);
                limb.Lower.rotation = frame * Follow(limb.Ankle - limb.Knee, ankle - bend, limb.LowerBind);
                var foot = Quaternion.AngleAxis(Mathf.LerpAngle(leg.Foot, side * seat.Toes, pose.Sit), Vector3.up);
                // The toes of a foot in the air sink.
                if (side > 0) foot = Quaternion.Slerp(foot, Quaternion.FromToRotation(Vector3.down, folded.Way.Shin) *
                    Quaternion.Euler(30, -10, 0), seat.Crossed * pose.Sit);
                limb.Foot.rotation = frame * foot * limb.FootBind;
            }
        }

        // Takes the pose of a copy of the skeleton, whose root stands upright in the origin.
        internal void Read(System.Func<Transform, Transform> twin, StancePose into)
        {
            var back = Quaternion.Inverse(body);
            into.Hips = back * twin(hips).rotation * Quaternion.Inverse(hipsBind);
            into.Chest = back * twin(torso.Top).rotation * Quaternion.Inverse(chestBind);
            into.Place = (back * twin(hips).position - hipsPlace) / length;
            int i = 0;
            foreach (var limb in new[] { left, right })
            {
                into.Limbs[i++] = back * twin(limb.Upper).rotation;
                into.Limbs[i++] = back * twin(limb.Lower).rotation;
                into.Limbs[i++] = back * twin(limb.Foot).rotation;
            }
        }

        // How far the lower foot of the copy is above the floor, in lengths of the leg.
        internal float Lift(System.Func<Transform, Transform> twin) =>
            Mathf.Min(twin(left.Foot).position.y - left.Ankle.y, twin(right.Foot).position.y - right.Ankle.y) / length;

        struct Folded
        {
            public LegFold.Way Way;
            public Vector3 Ankle;
            public float Drop;
        }

        // How far sitting takes the body down, negative and in metres. The camera goes along.
        public float Lowered { get; private set; }

        LegFold fold;
        LegSize size;
        bool resized;

        // Set again once the model was measured.
        public LegSize Size
        {
            get => size;
            set
            {
                size = value;
                if (!Usable) return;
                fold = new LegFold(new[] { left.Hip, right.Hip }, new[] { left.A, right.A }, new[] { left.B, right.B }, size);
                resized = true;
            }
        }

        // A place for the hand on the thigh, as far forward as the arm reaches. With crossed legs the left hand lies on
        // the upper one, and the right hand on the left. Thickness is half the hand, palm its length up to the fingers.
        internal void Lap(bool isLeft, Vector3 shoulder, Vector3 other, float reach, float thickness, float palm, out Vector3 wrist, out Quaternion turn)
        {
            var frame = root.rotation * body;
            float side = isLeft ? -1 : 1, crossed = blend.Now.Seated.Crossed;
            var above = Above(isLeft ? left : right, out var hip, out var thigh);
            var start = hip + above * thickness;
            wrist = start + thigh * Mathf.Clamp(Along(start, shoulder), .15f, .55f);
            turn = Quaternion.LookRotation(Quaternion.AngleAxis(-15 * side, above) * thigh, -above);
            if (crossed == 0) return;

            above = Above(right, out hip, out thigh);
            Vector3 mine = Stacked(side, out var fingers), its = Stacked(-side, out _);
            // One hand goes no further than the other can.
            float along = Mathf.Clamp(Mathf.Min(Along(mine, shoulder), Along(its, other)), .15f, .8f);
            wrist = Vector3.Lerp(wrist, mine + thigh * along, crossed);
            turn = Quaternion.Slerp(turn, Quaternion.LookRotation(fingers - above * (isLeft ? .05f : .15f), -above), crossed);

            // The upper hand lies over the fingers of the lower one, clear of its sleeve.
            Vector3 Stacked(float hand, out Vector3 towards)
            {
                Vector3 Pointing(float degrees) =>
                    Vector3.ProjectOnPlane(frame * Quaternion.AngleAxis(degrees, Vector3.up) * Vector3.forward, above).normalized;
                towards = Pointing(-35 * hand);
                var place = hip - towards * (palm * .6f);
                return hand < 0 ? place + above * (thickness * 1.45f) : place + above * (thickness * 3.65f) + Pointing(75) * (palm * .65f);
            }

            // The upper side of a thigh.
            Vector3 Above(Limb limb, out Vector3 from, out Vector3 line)
            {
                line = limb.Lower.position - limb.Upper.position;
                var up = Vector3.ProjectOnPlane(frame * Vector3.up, line).normalized;
                from = limb.Upper.position + up * (size.Front * (limb.A + limb.B) * root.lossyScale.y);
                return up;
            }

            // How far along the thigh an arm still reaches.
            float Along(Vector3 from, Vector3 arm)
            {
                from -= arm;
                float a = thigh.sqrMagnitude, b = Vector3.Dot(from, thigh), c = from.sqrMagnitude - reach * reach;
                return (-b + Mathf.Sqrt(Mathf.Max(0, b * b - a * c))) / a;
            }
        }
    }
}
