using System;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    public enum HandPose { Reset, Together, Apart, Cross, Raise, Far }

    public sealed partial class HumanoidHands
    {
        // Upright image coordinates in image-width units.
        static Vector2 ScreenPoint(BodyPoint p, bool mirror, float aspect) =>
            new Vector2(mirror ? p.X : -p.X, -p.Y / aspect);

        static float Falloff(float distance, float inner, float outer) =>
            Mathf.SmoothStep(1, 0, Mathf.InverseLerp(inner, outer, distance));

        public readonly Arm Left, Right;
        public readonly float Width;
        public float Height { get; private set; }
        public bool DebugDraw = true;
        public bool Contact { get; private set; }
        public bool Tracking { get; private set; }
        public bool Manual => active;
        // From the first sight of either hand until both hang down again. A short gap does not end it.
        public bool Raised => active || (Tracking && (Left.Motion.Return < 1 || Right.Motion.Return < 1));
        bool mirrored;
        public float Gap => Vector3.Distance(Left.Palm, Right.Palm);
        public HandPose Pose { get; private set; }
        readonly Vector3 center, right, front;
        readonly Quaternion axes;
        readonly float scale;
        readonly Animator animator;
        readonly RuntimeAnimatorController approved;
        bool active;

        public HumanoidHands(Animator animator, RuntimeAnimatorController approved = null)
        {
            this.animator = animator;
            this.approved = approved;
            var l = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var r = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (!l || !r) throw new InvalidOperationException("Missing upper arm");
            center = animator.transform.InverseTransformPoint((l.position + r.position) * .5f);
            Width = Vector3.Distance(l.position, r.position);
            right = Vector3.ProjectOnPlane(r.position - l.position, Vector3.up).normalized;
            if (right == Vector3.zero) throw new InvalidOperationException("Invalid shoulder axis");
            front = Vector3.Cross(right, Vector3.up);
            Left = new Arm(animator.GetBoneTransform, true, right);
            Right = new Arm(animator.GetBoneTransform, false, right);
            Left.HalfWidth = Right.HalfWidth = Width * .5f;
            axes = Quaternion.LookRotation(front);
            scale = Mathf.Min(Left.Reach, Right.Reach);
        }

        public SurfaceLandmarks Surface { get; private set; } = new SurfaceLandmarks();

        public void Bind(float height, GameObject visualRoot = null)
        {
            Height = height;
            Left.Bind(animator.transform, "IK Left Target");
            Right.Bind(animator.transform, "IK Right Target");
            Left.Surface = Right.Surface = null;
            Left.Spread = Right.Spread = Arm.LeastSpread;
            if (visualRoot)
            {
                try
                {
                    Surface.Measure(visualRoot,animator,this,axes);
                    Left.Surface = Right.Surface = Surface;
                    // Both sides alike, as wide as the wider one needs.
                    Left.Spread = Right.Spread = Mathf.Max(Left.FreeSpread(), Right.FreeSpread());
                }
                catch (Exception e) when (e is UnityException || e is ArgumentException || e is InvalidOperationException)
                {
                    Surface = new SurfaceLandmarks();
                    Debug.LogWarning(T("無法分析模型表面，沿用骨架對位。")+e.GetType().Name);
                }
            }
        }

        // Arms hang down while nothing moves them, the same way as after tracking is lost.
        public void Relax()
        {
            if (Left.Idle) return;
            Left.Idle = Right.Idle = true;
            if (active || Tracking || !Left.Target || !Right.Target || Left.TargetMoved || Right.TargetMoved) return;
            Left.Reset();
            Right.Reset();
            Left.Rest(0);
            Right.Rest(0);
        }

        // Hands that nothing moves take their place in the stance.
        public void Stand(LegChain legs)
        {
            var pose = legs.Pose;
            Left.Stance = pose.LeftArm;
            Right.Stance = pose.RightArm;
            Left.StanceWeight = Right.StanceWeight = pose.Arms;
            Left.Rest(legs, Right);
            Right.Rest(legs, Left);
            Left.Forward = Right.Forward = Mathf.Max(Left.Crowding(), Right.Crowding());
            Arm.Meet(Left, Right);
        }

        // What the arms of a copy of the skeleton do, seen from its chest.
        internal void Read(System.Func<Transform, Transform> twin, StancePose into)
        {
            Left.Read(twin, into.LeftArm);
            Right.Read(twin, into.RightArm);
        }

        // What was measured so far no longer fits.
        void ForgetMotion()
        {
            ResetUnified();
            Left.Fingers.Release();
            Right.Fingers.Release();
            Left.Motion.Reset();
            Right.Motion.Reset();
        }

        public void Select(HandPose pose)
        {
            Left.LeaveStance();
            Right.LeaveStance();
            ForgetMotion();
            Tracking = false;
            Pose = pose;
            Contact = false;
            active = pose != HandPose.Reset;
            if (!active) { Left.Reset(); Right.Reset(); return; }
            var mid = animator.transform.TransformPoint(center) + (front * .62f - Vector3.up * .12f) * scale;
            var spread = right * (Width * .5f + scale * .33f);
            Left.Aim = Quaternion.LookRotation(Vector3.up, right);
            Right.Aim = Quaternion.LookRotation(Vector3.up, -right);
            Left.Target.position = mid - spread;
            Right.Target.position = mid + spread;
            switch (pose)
            {
                case HandPose.Together:
                    Left.AimTogether();
                    Right.AimTogether();
                    mid += Vector3.up * (.1f * scale);
                    Left.Target.position = Right.Target.position = mid;
                    break;
                case HandPose.Apart:
                    Left.Aim = Quaternion.LookRotation(front + Vector3.up * .6f, right);
                    Right.Aim = Quaternion.LookRotation(front + Vector3.up * .6f, -right);
                    break;
                case HandPose.Cross:
                    Left.Target.position = mid + (right * .26f + front * .12f) * scale;
                    Right.Target.position = mid - (right * .26f + front * .12f) * scale;
                    Left.Aim = Quaternion.LookRotation(right + front * .55f, -front);
                    Right.Aim = Quaternion.LookRotation(-right + front * .55f, -front);
                    break;
                case HandPose.Raise:
                    Left.Aim = Quaternion.LookRotation(Vector3.up, front - right * .36f);
                    Left.Target.position = Left.Upper.position + (Vector3.up * .86f - right * .43f + front * .22f) * scale;
                    Right.Aim = Quaternion.LookRotation(front + Vector3.up * .6f, -right);
                    break;
                case HandPose.Far:
                    Left.Aim = Left.RestFrame;
                    Right.Aim = Right.RestFrame;
                    Left.Target.position = Left.Upper.position - right * Left.Reach * 1.45f;
                    Right.Target.position = Right.Upper.position + right * Right.Reach * 1.45f;
                    break;
            }
            Left.Target.hasChanged = Right.Target.hasChanged = false;
        }

        public void Track(BodyPose pose, double now, TorsoMotion torso, bool mirror, ArmSettings settings, float dt,
            HandTracking hands = null, HandSettings fingers = null, float aspect = 4f/3)
        {
            if (!settings.Active || !torso.Calibrated || !torso.Enabled)
            {
                Tick(dt);
                return;
            }
            TrackFrame(pose, now, torso.Center, torso.Upper.Width, mirror, settings, dt, hands, fingers, aspect);
        }

        internal void TrackFrame(BodyPose pose, double now, TorsoAngles center, float width, bool mirror,
            ArmSettings settings, float dt, HandTracking hands, HandSettings fingers, float aspect)
        {
            if (active ||
                animator.runtimeAnimatorController != approved || !Left.Target || !Right.Target)
            {
                Tick(dt);
                return;
            }
            LeaveGrips();
            Left.LeaveStance();
            Right.LeaveStance();
            if (mirrored != mirror)
            {
                ForgetMotion();
                mirrored = mirror;
            }
            Tracking = true;
            Contact = false;
            // Pose vectors already include the performer's turn. Only remove seated camera bias.
            float sign = mirror ? -1 : 1;
            var basis = Quaternion.LookRotation(front) *
                Quaternion.Inverse(Quaternion.Euler(center.Pitch, center.Yaw * sign, center.Roll * sign));
            dt = Mathf.Clamp(dt,0,.04f);
            bool drive = hands != null && fingers != null && fingers.Valid;
            if (!drive) ResetUnified();
            var l = drive ? (mirror ? hands.Right : hands.Left) : null;
            var r = drive ? (mirror ? hands.Left : hands.Right) : null;
            void Measure(Arm arm, bool left, HandTrack track)
            {
                arm.Motion.Tick(pose, now, left != mirror, width, arm.A / arm.Reach, settings);
                if (drive) arm.Fingers.Measure(track,now,basis,mirror);
                else arm.Fingers.Release();
            }
            Measure(Left,true,l);
            Measure(Right,false,r);
            Vector3 Goal(Arm arm)
            {
                var w = arm.Motion.Wrist;
                return arm.Upper.position + basis * new Vector3(sign*w.X,w.Y,w.Z) * arm.Reach;
            }
            void Apply(Arm arm, HandTrack track, Vector3 correction, bool mapped)
            {
                arm.Track(dt, settings, basis, front, mirror, correction, mapped ? 1 : 0);
                if (drive) arm.Fingers.Apply(track, now, fingers, dt);
                arm.TakeStance(dt);
                arm.FollowPalm();
            }
            // Find both corrections before either arm moves the rig.
            var lc = Vector3.zero;
            var rc = Vector3.zero;
            if (drive)
            {
                SolveUnified(pose,now,aspect,l,r,hands.Sequence,Goal(Left),Goal(Right),fingers.hold,out lc,out rc);
                Left.Fingers.BeforeArm();
                Right.Fingers.BeforeArm();
            }
            Apply(Left, l, lc, unifiedLeft.Mapped);
            Apply(Right, r, rc, unifiedRight.Mapped);
            TakeGrips(dt);
        }

        // Fingers around something in the hand, over tracking and stances. The arms stay free.
        public void Hold(bool left, HandGrip grip) => (left ? Left : Right).Fingers.Hold(grip);

        // Nothing may read or move the fingers before the grip is off again.
        void LeaveGrips()
        {
            Left.Fingers.LeaveGrip();
            Right.Fingers.LeaveGrip();
        }

        void TakeGrips(float dt)
        {
            Left.Fingers.TakeGrip(dt);
            Right.Fingers.TakeGrip(dt);
        }

        public void Tick(float dt)
        {
            if (animator.runtimeAnimatorController != approved || !Left.Target || !Right.Target) return;
            LeaveGrips();
            MoveArms(dt);
            TakeGrips(dt);
        }

        void MoveArms(float dt)
        {
            if (Tracking) Select(HandPose.Reset);
            if (!active && !Left.TargetMoved && !Right.TargetMoved)
            {
                Left.Rest(dt);
                Right.Rest(dt);
                Left.FollowPalm();
                Right.FollowPalm();
                return;
            }
            active = true;
            Left.LeaveStance();
            Right.LeaveStance();
            var l = Left.Target.position;
            var r = Right.Target.position;
            var mid = (l + r) * .5f;
            bool join = PalmRig.CanContact(l, r, right, Pose == HandPose.Together, scale * .04f)
                && Left.CanReach(mid) && Right.CanReach(mid);
            dt = Mathf.Clamp(dt, 0, .04f);
            Left.Solve(join ? mid : l, dt);
            Right.Solve(join ? mid : r, dt);
            Contact = join && Gap < .001f && Vector3.Dot(Left.Normal, right) > .999f &&
                Vector3.Dot(Right.Normal, -right) > .999f;
        }
    }
}
