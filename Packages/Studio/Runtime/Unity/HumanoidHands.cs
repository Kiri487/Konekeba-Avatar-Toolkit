using System;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    public enum HandPose { Reset, Together, Apart, Cross, Raise, Far }

    public sealed partial class HumanoidHands
    {
        // Upright image coordinates in image-width units, shared by all projection modes.
        static Vector2 ScreenPoint(BodyPoint p, bool mirror, float aspect) =>
            new Vector2(mirror ? p.X : -p.X, -p.Y / aspect);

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
            bodyBind = Left.Shoulder.parent.rotation;
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head)
            {
                headBind = head.rotation;
                float rise = Mathf.Abs(head.position.y - (l.position.y+r.position.y)*.5f);
                headRadius = Mathf.Max(.035f, rise*.8f);
                var le = animator.GetBoneTransform(HumanBodyBones.LeftEye);
                var re = animator.GetBoneTransform(HumanBodyBones.RightEye);
                if (le && re)
                {
                    float spacing = Vector3.Distance(le.position,re.position);
                    var eyes = (le.position+re.position)*.5f;
                    if (spacing > .015f && spacing < .25f)
                    {
                        headRadius = Mathf.Clamp(spacing*1.55f, headRadius*.65f, headRadius*1.8f);
                        headCenter = head.InverseTransformPoint(eyes-front*(headRadius*.72f)-Vector3.up*(headRadius*.08f));
                    }
                }
            }
            scale = Mathf.Min(Left.Reach, Right.Reach);
        }

        public SurfaceLandmarks Surface { get; private set; } = new SurfaceLandmarks();
        public bool UseSurface { get; set; }
        public bool ProjectHand { get; set; }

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

        public void Select(HandPose pose)
        {
            Left.LeaveStance();
            Right.LeaveStance();
            ResetUnified();
            ResetContinuous();
            palmShift = default;
            plane = default;
            Left.indexProjection = Right.indexProjection = default;
            Left.Fingers.Release();
            Right.Fingers.Release();
            Tracking = false;
            Left.Motion.Reset();
            Right.Motion.Reset();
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
            HandTracking hands = null, HandSettings fingers = null, bool relativeWrists = false, float aspect = 4f/3,
            bool basicHands = false, bool nearHeadXY = false, bool indexProjection = false)
        {
            if (!settings.Active || !torso.Calibrated || !torso.Enabled)
            {
                Tick(dt);
                return;
            }
            TrackFrame(pose, now, torso.Center, torso.Target, torso.Upper.Width, mirror, settings, dt,
                hands, fingers, relativeWrists, aspect, basicHands, nearHeadXY:nearHeadXY, indexProjection:indexProjection);
        }

        internal void TrackFrame(BodyPose pose, double now, TorsoAngles center, TorsoAngles torsoTarget,
            float width, bool mirror, ArmSettings settings, float dt, HandTracking hands, HandSettings fingers,
            bool relativeWrists, float aspect, bool basicHands, bool replay = false, bool nearHeadXY = false,
            bool indexProjection = false)
        {
            if (active ||
                animator.runtimeAnimatorController != approved || !Left.Target || !Right.Target)
            {
                Tick(dt);
                return;
            }
            Left.LeaveStance();
            Right.LeaveStance();
            if (mirrored != mirror)
            {
                ResetUnified();
                ResetContinuous();
                palmShift = default;
                plane = default;
                Left.indexProjection = Right.indexProjection = default;
                Left.Fingers.Release();
                Right.Fingers.Release();
                mirrored = mirror;
                Left.padWeight = Right.padWeight = 0;
                Left.Motion.Reset();
                Right.Motion.Reset();
            }
            Tracking = true;
            Contact = false;
            // Pose vectors already include the performer's turn. Only remove seated camera bias.
            float sign = mirror ? -1 : 1;
            var basis = Quaternion.LookRotation(front) *
                Quaternion.Inverse(Quaternion.Euler(center.Pitch, center.Yaw * sign, center.Roll * sign));
            dt = Mathf.Clamp(dt,0,.04f);
            var frame = new SpaceFrame(pose, now, Quaternion.Inverse(axes)*basis, mirror, torsoTarget);
            bool mapping = (UnifiedEnabled || ContinuousEnabled) && !basicHands && Space?.Draft == null;
            bool usePlane = !mapping && nearHeadXY && !indexProjection && !basicHands && head && Space?.Draft == null;
            bool useCalibration = !mapping && !basicHands && !nearHeadXY && !indexProjection;
            if (usePlane) plane.Observe(frame, pose, now, width);
            else plane = default;
            bool drive = hands != null && fingers != null && fingers.Valid;
            bool unified = mapping && UnifiedEnabled && drive;
            bool continuous = mapping && !unified && drive;
            if (!unified) ResetUnified();
            if (!continuous) ResetContinuous();
            bool useIndex = !mapping && indexProjection && !basicHands && drive && Space?.Draft == null;
            var l = drive ? (mirror ? hands.Right : hands.Left) : null;
            var r = drive ? (mirror ? hands.Left : hands.Right) : null;
            bool pair = Surface.PalmsReady && (continuous ? ContinuousPalms : useIndex && UseSurface && ProjectPalms);
            bool whole = useIndex && UseSurface && ProjectHand;
            void Measure(Arm arm, bool left, HandTrack track)
            {
                arm.Motion.Tick(pose, now, left != mirror, width, arm.A / arm.Reach, settings);
                if (drive) arm.Fingers.Measure(track,now,basis,mirror);
                else arm.Fingers.Release();
            }
            Measure(Left,true,l);
            Measure(Right,false,r);
            bool measuredPair = pair && l.Sequence == hands.Sequence && r.Sequence == hands.Sequence &&
                Measured(Left,l,pose,now) && Measured(Right,r,pose,now);
            // A pair moving past the face must not acquire two independent anchors.
            float pairWeight = 0;
            var separation = measuredPair ? PalmSeparation(l.Sample,r.Sample,aspect,basis,out pairWeight) : Vector3.zero;
            if (pairWeight > 0 || (!measuredPair && pair && palmShift != Vector3.zero)) whole = false;
            Vector3 Prepare(Arm arm, bool left, HandTrack track, out Vector3 target)
            {
                var modelPad = arm.Palm - arm.Hand.position;
                if (!useIndex) arm.indexProjection = default;
                var w = arm.Motion.Wrist;
                var goal = basis * new Vector3(sign*w.X,w.Y,w.Z) * arm.Reach;
                var correction = Vector3.zero;
                if (useCalibration)
                    correction = Correction(frame, pose, arm, left, track, now, goal, modelPad, dt,
                        drive ? fingers.hold : 0);
                else
                {
                    arm.padWeight = 0;
                    if (usePlane) correction = PlanarCorrection(arm, left, goal, dt);
                    if (useIndex) correction = IndexCorrection(arm, left, track, pose, now, aspect,
                        goal, whole && Surface.HandReady(left), dt);
                }
                target = arm.Upper.position + goal + correction;
                return correction;
            }
            float palmWeight = 0;
            void Apply(Arm arm, HandTrack track, Vector3 correction)
            {
                float blend = unified ? ((arm == Left ? unifiedLeft : unifiedRight).Mapped ? 1 : 0) : palmWeight;
                arm.Track(dt, settings, basis, front, mirror, correction, blend);
                if (drive) arm.Fingers.Apply(track, now, fingers, dt);
                arm.TakeStance(dt);
                arm.FollowPalm();
            }
            // Prepare both calibrated targets before either IK chain writes to the rig.
            // Capture all articulated offsets before removing the previous forearm roll.
            var pads = pair ? (Surface.Palm(false)-Right.Hand.position) -
                (Surface.Palm(true)-Left.Hand.position) : Vector3.zero;
            var lc = Prepare(Left, true, l, out var a);
            var rc = Prepare(Right, false, r, out var b);
            var shift = Vector3.zero;
            if (unified)
            {
                palmShift = default;
                SolveUnified(pose,now,aspect,l,r,hands.Sequence,a,b,fingers.hold,out lc,out rc);
            }
            else if (continuous)
            {
                palmShift = default;
                SolveContinuous(pose,now,aspect,l,r,a,b,pads,separation,pairWeight,measuredPair,fingers.hold,dt,
                    out lc,out rc,out palmWeight);
            }
            else if (pair && Left.IndexWeight == 0 && Right.IndexWeight == 0 && HasWrist(Left) && HasWrist(Right))
            {
                if (measuredPair)
                {
                    lastPalmPair = l.Time;
                    palmWeight = pairWeight;
                    var error = Vector3.ProjectOnPlane(b-a+pads,front)-separation;
                    var desired = Vector3.ClampMagnitude(error*.5f,scale*.25f)*palmWeight;
                    palmShift = Vector3.MoveTowards(palmShift,desired,dt*scale*4);
                }
                // Bridge a dropped packet with the previous displacement only.
                // Both wrists still follow Pose and no sample is reclassified.
                else if (now < lastPalmPair || now-lastPalmPair > Mathf.Min(fingers.hold,.16f))
                    palmShift = Vector3.MoveTowards(palmShift,Vector3.zero,dt*scale*2);
                float reach = Mathf.Min(PalmReach(Left,a,palmShift),PalmReach(Right,b,-palmShift));
                shift = palmShift * reach;
                palmWeight *= reach;
            }
            else palmShift = default;
            if (useCalibration && relativeWrists && drive && Space?.Draft == null && frame.Valid &&
                l.Sequence == hands.Sequence && r.Sequence == hands.Sequence &&
                Measured(Left,l,pose,now) && Measured(Right,r,pose,now))
            {
                var depth = pose.World(mirror ? BodyJoint.RightWrist : BodyJoint.LeftWrist).Z -
                            pose.World(mirror ? BodyJoint.LeftWrist : BodyJoint.RightWrist).Z;
                float extension = Mathf.Max((a-Left.Upper.position).magnitude / Left.Reach,
                    (b-Right.Upper.position).magnitude / Right.Reach);
                shift = basis * WristSpacing.LeftShift(l.Sample, r.Sample, aspect, mirror,
                    Quaternion.Inverse(basis) * (b-a), depth, (Left.PadSize+Right.PadSize)*.5f, scale)
                    * Falloff(extension, .85f, .98f);
            }
            if (drive)
            {
                Left.Fingers.BeforeArm();
                Right.Fingers.BeforeArm();
            }
            Apply(Left, l, lc + shift);
            Apply(Right, r, rc - shift);
            if (!replay) Collect(frame, pose, hands, now);
        }

        public void Tick(float dt)
        {
            if (animator.runtimeAnimatorController != approved || !Left.Target || !Right.Target) return;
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
