using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        void Calibrate()
        {
            var root = Path.Combine(Application.temporaryCachePath,System.Guid.NewGuid().ToString());
            try
            {
                hands.BindSpace(new FaceStore(root),"fixture");
                var guide = hands.Space;
                guide.Begin();
                for (int step=0; step<5; step++)
                {
                    guide.Capture(step,now);
                    var action = step == 3 ? Action.Crown : step == 4 ? Action.Together : Action.Cheeks;
                    Sample(action,true,out var le,out var lw);
                    Sample(action,false,out var re,out var rw);
                    if (step == 1)
                    {
                        le = re = Vector3.forward*.3f;
                        lw = rw = le+Vector3.up*.26f;
                    }
                    HandSample Palm(bool left)
                    {
                        var inside = left ? Vector3.right : Vector3.left;
                        return Shape(left, step == 3 ? Quaternion.LookRotation(inside,Vector3.down) :
                            Quaternion.LookRotation(Vector3.up,step == 1 ? Vector3.forward : inside),0,0,0,0);
                    }
                    for (int i=0;i<22;i++)
                    {
                        Frame();
                        Send(true,le,lw);
                        Send(false,re,rw);
                        input.Face(pose.Sequence,now,true,now);
                        input.Push(pose.Sequence,now,now,Palm(true),Palm(false));
                        hands.Track(pose,now,torso,false,settings,.02f,input,tuning);
                    }
                    Assert.False(guide.Taking,$"Step {step} got {guide.Progress}");
                }
                Assert.True(guide.Save());
                Assert.AreEqual(31,guide.Current.mask);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root,true);
            }
        }

        [TestCase(.30f, .26f, .17f)]
        [TestCase(.12f, .16f, .105f)]
        public void VisibleWristKeepsCalibrationAcrossShortDropouts(float upper, float lower, float half)
        {
            Bind(upper,lower,half,fullHands:true);
            CheckElbowDropouts();
        }

        void CheckElbowDropouts()
        {
            Calibrate();
            foreach (var action in new[] { Action.Together, Action.Cheeks })
            {
                hands.Select(HandPose.Reset);
                Sample(action,true,out var le,out var lw);
                Sample(action,false,out var re,out var rw);
                var palm = Shape(true, Quaternion.LookRotation(Vector3.up,Vector3.right),0,0,0,0);
                Vector3 previous = default, previousHand = default;
                float jump = 0, travel = 0;
                for (int i=0; i<180; i++)
                {
                    if (i%4 == 0)
                    {
                        Frame(1f/15);
                        bool hidden = i>=120 && i%8 == 0;
                        Send(true,le,lw,hidden);
                        Send(false,re,rw);
                        // Alternate an occluded palm and a missing elbow independently.
                        input.Push(pose.Sequence,now,now,i>=144 && !hidden ? null : palm,null);
                    }
                    double time = now + i%4/60d;
                    input.Tick(time);
                    hands.Track(pose,time,torso,false,settings,1f/60,input,tuning);
                    var arm = hands.Left;
                    if (i>=120)
                    {
                        Assert.AreEqual(i%8<4 ? ArmState.Estimated : ArmState.Live,arm.Motion.State);
                        jump = Mathf.Max(jump,Vector3.Distance(previous,arm.WristTarget));
                        travel = Mathf.Max(travel,Vector3.Distance(previousHand,arm.Hand.position));
                    }
                    previous = arm.WristTarget;
                    previousHand = arm.Hand.position;
                }
                Assert.Less(jump,.001f, $"{action} target {jump*1000:F2} mm, hand {travel*1000:F2} mm");
                Assert.Less(travel,.001f);
                hands.Track(pose,now+.05,torso,false,settings,1f/60,input,tuning,basicHands:true);
                var w = hands.Left.Motion.Wrist;
                var baseline = hands.Left.Upper.position + new Vector3(w.X,w.Y,w.Z)*hands.Left.Reach;
                Assert.Less(Vector3.Distance(baseline,hands.Left.WristTarget),.0001f);
                Assert.AreEqual(SpatialMode.Auto,hands.Space.Current.mode);
            }
        }

        [TestCase("A", .15f, .12f, .2f, .3f, .26f, 0, 0)]
        [TestCase("B", .22f, .18f, .2f, .3f, .26f, 0, 0)]
        [TestCase("C", .22f, .18f, .13f, .17f, .13f, 0, 0)]
        [TestCase("D", .22f, .18f, .13f, .17f, .13f, 18, 4)]
        public void SpatialComparison(string id,float height,float radius,float halfWidth,
            float upper,float lower,int lengthMm,int depthMm)
        {
            Bind(upper,lower,halfWidth,height);
            Calibrate();
            var center = (hands.Left.Upper.position+hands.Right.Upper.position)*.5f;
            foreach (var arm in new[] { hands.Left,hands.Right })
            {
                arm.LengthMm = lengthMm;
                arm.DepthMm = depthMm;
            }
            float before = 0, after = 0;
            foreach (Action action in System.Enum.GetValues(typeof(Action)))
            {
                Sample(action,true,out var le,out var lw);
                Sample(action,false,out var re,out var rw);
                bool both = action == Action.Cheeks || action == Action.Together || action == Action.Extend;
                HandSample Direction(bool left)
                {
                    var inward = left ? Vector3.right : Vector3.left;
                    var frame = Quaternion.LookRotation(Vector3.up, Vector3.back);
                    if (action == Action.Crown) frame = Quaternion.LookRotation(inward,Vector3.down);
                    if (action == Action.Chin) frame = Quaternion.LookRotation(Vector3.back,Vector3.up);
                    if (action == Action.Cheeks || action == Action.Together)
                        frame = Quaternion.LookRotation(Vector3.up,inward);
                    return Shape(left,frame,0,0,0,0);
                }
                var leftHand = both ? Direction(true) : null;
                var rightHand = Direction(false);
                void Run(SpatialMode mode, bool measured = false)
                {
                    hands.Space.Current.mode = mode;
                    hands.Select(HandPose.Reset);
                    for (int i=0;i<150;i++)
                    {
                        Frame();
                        if (both) Send(true,le,lw);
                        Send(false,re,rw);
                        if (!measured) Apply();
                        else
                        {
                            input.Push(pose.Sequence,now,now,leftHand,rightHand);
                            hands.Track(pose,now,torso,false,settings,.02f,input,tuning);
                        }
                    }
                }
                Vector3 Actual(HumanoidHands.Arm arm) => action == Action.Extend ? arm.Hand.position : arm.Palm;
                Run(SpatialMode.Off);
                var l = Actual(hands.Left);
                var r = Actual(hands.Right);
                Run(SpatialMode.Auto);
                if (both) Compare(hands.Left,-1,l);
                Compare(hands.Right,1,r);
                if (action != Action.Extend)
                {
                    Run(SpatialMode.Off,true);
                    var ml = hands.Left.Palm;
                    var mr = hands.Right.Palm;
                    Run(SpatialMode.Auto,true);
                    if (both) WithHand(hands.Left,-1,ml);
                    WithHand(hands.Right,1,mr);
                }

                void WithHand(HumanoidHands.Arm arm,int side,Vector3 original)
                {
                    Lengths(arm);
                    Assert.AreEqual(now,arm.Fingers.LastMeasurement);
                    var point = center + Landmark(action,side,Vector3.up*height,radius,halfWidth,upper+lower,
                        .0672f+lengthMm*.001f,.01016f+depthMm*.001f,out _);
                    float a = Vector3.Distance(original,point)*1000, b = Vector3.Distance(arm.Palm,point)*1000;
                    // Below a millimetre both are on the point and their order says nothing.
                    Assert.Less(b,Mathf.Max(a,1),action.ToString());
                    TestContext.Out.WriteLine(System.FormattableString.Invariant(
                        $"Hand44|{id}|{action}|{(side<0?"L":"R")}|{a:F2}|{b:F2}|"));
                }

                void Compare(HumanoidHands.Arm arm,int side,Vector3 original)
                {
                    Lengths(arm);
                    Assert.AreEqual(ArmState.Live,arm.Motion.State);
                    var point = center + Landmark(action,side,Vector3.up*height,radius,halfWidth,upper+lower,
                        .0672f+lengthMm*.001f,.01016f+depthMm*.001f,out var pad);
                    float d = Vector3.Distance(point-pad,arm.Upper.position);
                    float min = Mathf.Sqrt(upper*upper+lower*lower+2*upper*lower*Mathf.Cos(155*Mathf.Deg2Rad));
                    float residual = Mathf.Abs(d-Mathf.Clamp(d,min,upper+lower))*1000;
                    float actualDistance = Vector3.Distance(point-(Actual(arm)-arm.Hand.position),arm.Upper.position);
                    float actualMin = Mathf.Abs(actualDistance-Mathf.Clamp(actualDistance,min,upper+lower))*1000;
                    var a = (original-point)*1000;
                    var b = (Actual(arm)-point)*1000;
                    before += a.magnitude;
                    after += b.magnitude;
                    TestContext.Out.WriteLine(System.FormattableString.Invariant(
                        $"A44|{id}|{action}|{(side<0?"L":"R")}|{a.x:F2}|{a.y:F2}|{a.z:F2}|{a.magnitude:F2}|{b.x:F2}|{b.y:F2}|{b.z:F2}|{b.magnitude:F2}|{residual:F2}|{actualMin:F2}|"));
                    Assert.GreaterOrEqual(b.magnitude+.01f,actualMin);
                    Assert.LessOrEqual(b.magnitude,a.magnitude+.5f,action.ToString());
                    if (action == Action.Extend) Assert.Less((a-b).magnitude,.001f);
                }
            }
            Assert.Less(after,before);
        }

        public static string CheckSpatial(AvatarPreview preview)
        {
            var target = preview.Hands;
            var t = new ArmTrackingTests { hands = target };
            t.PreparePose();
            try
            {
                target.Select(HandPose.Reset);
                t.Calibrate();
                Sample(Action.Cheeks,true,out var le,out var lw);
                Sample(Action.Cheeks,false,out var re,out var rw);
                for (int i=0;i<120;i++)
                {
                    t.Frame();
                    t.Send(true,le,lw);
                    t.Send(false,re,rw);
                    t.Apply();
                }
                Lengths(target.Left);
                Lengths(target.Right);
                var distance = target.Gap;
                target.Select(HandPose.Together);
                for (int i=0;i<200;i++) target.Tick(.02f);
                Assert.True(target.Contact);
                return $"steps={target.Space.Current.mask} cheeksMm={distance*1000:F1} manualMm={target.Gap*1000:F2}";
            }
            finally
            {
                target.Select(HandPose.Reset);
                preview.TrackingFace.BindSpace(target);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SpatialUnseenPointFollowsTurnAndTilt(bool mirror)
        {
            Bind(.29f,.235f,.18f,.195f,true);
            Calibrate();
            hands.Select(HandPose.Reset);
            var arm = mirror ? hands.Left : hands.Right;
            var other = mirror ? hands.Right : hands.Left;
            var head = model.Animator.GetBoneTransform(HumanBodyBones.Head);
            var turn = Quaternion.Euler(-6,18,11);
            var chest = Quaternion.Euler(0,12,0);
            float sign = mirror ? -1 : 1;
            hands.PerformerHead = Quaternion.Euler(-6,18*sign,11*sign);
            var local = new Vector3(.48f,.34f,.81f).normalized;
            var rotation = turn*Quaternion.LookRotation(Vector3.up,Vector3.back);
            var hand = Shape(false,rotation,Victory,.5f,5,0);
            var shoulder = chest * Vector3.right*.2f;
            var wrist = chest * Vector3.up*.15f + turn*local*.12f -
                rotation*new Vector3(0,.010668f,.0672f);
            var origin = new Vector3(.08f,.54f,-.04f);
            var moved = wrist-shoulder;
            var elbow = Vector3.ProjectOnPlane(new Vector3(.3f,-1,0),moved).normalized*.23f + moved*.5f;
            for (int i=0;i<130;i++)
            {
                Frame();
                Add(BodyJoint.LeftShoulder,origin-shoulder);
                Add(BodyJoint.RightShoulder,origin+shoulder);
                Add(BodyJoint.RightElbow,origin+shoulder+elbow);
                Add(BodyJoint.RightWrist,origin+wrist);
                torso.Tick(pose,now,.02f,mirror);
                input.Push(pose.Sequence,now,now,null,hand);
                face[(int)FaceChannel.Pitch] = -8;
                face[(int)FaceChannel.Yaw] = 26*sign;
                face[(int)FaceChannel.Roll] = 14*sign;
                rig.Apply(face,torso.Output,new ShoulderOutput(0,0,.2f,.1f));
                hands.Track(pose,now,torso,mirror,settings,.02f,input,tuning);
            }
            Assert.AreEqual(ArmState.Rest,other.Motion.State);
            Assert.AreEqual(ArmState.Live,arm.Motion.State);
            Assert.AreEqual(now,arm.Fingers.LastMeasurement);
            local.x *= sign;
            var expected = head.position + rig.Head.Actual*local*.156f;
            Assert.Less(Vector3.Distance(expected,arm.Palm),.006f);
            Lengths(arm);
            // Rapid exit needs no release event or second hand.
            for (int i=0;i<45;i++)
            {
                Frame();
                Send(false,Vector3.right*.3f,Vector3.right*.56f);
                input.Push(pose.Sequence,now,now,null,hand);
                hands.Track(pose,now,torso,mirror,settings,.02f,input,tuning);
                Assert.Less(Vector3.Distance(arm.WristTarget,arm.Upper.position+Vector3.right*sign*arm.Reach),.001f);
            }
        }

        [Test]
        public void SpatialPartialStrengthIsReversibleAndModelSpecific()
        {
            Bind(.28f,.23f,.145f,.2f);
            Calibrate();
            var space = hands.Space;
            var root = Path.Combine(Application.temporaryCachePath,System.Guid.NewGuid().ToString());
            try
            {
                var store = new FaceStore(root);
                hands.BindSpace(store,"first");
                var saved = hands.Space;
                saved.Begin();
                saved.Draft.mask = 1<<2;
                saved.Draft.samples[2] = space.Current.samples[2];
                Assert.True(saved.Save());
                hands.BindSpace(store,"second");
                Assert.Zero(hands.Space.Current.mask);
                hands.BindSpace(store,"first");
                Assert.AreEqual(4,hands.Space.Current.mask);
                Sample(Action.Cheeks,false,out var e,out var w);
                float Error(SpatialMode mode,float strength)
                {
                    hands.Space.Current.mode = mode;
                    hands.Space.Current.strength = strength;
                    for (int i=0;i<140;i++)
                    {
                        Frame();
                        Send(false,e,w);
                        Apply();
                    }
                    var target = model.Animator.GetBoneTransform(HumanBodyBones.Head).position +
                        new Vector3(.8f,0,.6f)*.16f;
                    return Vector3.Distance(target,hands.Right.Palm);
                }
                float original = Error(SpatialMode.Off,1);
                float partial = Error(SpatialMode.Manual,.5f);
                Assert.Less(partial,original);
                Assert.Less(Error(SpatialMode.Auto,1),partial);
                Assert.AreEqual(original,Error(SpatialMode.Manual,0),.0005f);
                hands.BindSpace(store,"first");
                Assert.AreEqual(SpatialMode.Auto,hands.Space.Current.mode);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root,true);
            }
        }

        [Test]
        public void SpatialLossAndIndependentPass()
        {
            Bind(.27f,.215f,.159f,.191f,true);
            Calibrate();
            hands.Select(HandPose.Reset);
            var arm = hands.Right;
            var guide = hands.Space;
            guide.Begin();
            guide.Capture(2,now);
            Sample(Action.Cheeks,true,out var le,out var lw);
            Sample(Action.Cheeks,false,out var re,out var rw);
            for (int i=0;i<25;i++)
            {
                Frame();
                Send(true,le,lw);
                Send(false,re,rw);
                input.Push(pose.Sequence,now,now,null,null);
                hands.Track(pose,now,torso,false,settings,.02f,input,tuning);
            }
            Assert.Zero(guide.Progress);
            Assert.AreEqual(HandState.Missing,input.Right.State);
            guide.Cancel();
            for (int i=0;i<180;i++)
            {
                Frame();
                float t = Mathf.Clamp01(i/100f);
                var turn = Quaternion.Euler(0,25*t,-15*t);
                hands.PerformerHead = turn;
                face[(int)FaceChannel.Yaw] = 32*t;
                face[(int)FaceChannel.Roll] = -18*t;
                rig.Apply(face,new TorsoAngles(3*t,10*t,0),new ShoulderOutput(0,0,.2f*t,.12f*t));
                var wrist = Vector3.Lerp(rw+Vector3.right*.24f,rw-Vector3.right*.2f,t);
                if (i<110) Send(false,re,wrist);
                if (i>=135) Send(false,Vector3.right*.3f,Vector3.right*.56f);
                var previous = Offset(arm);
                var bend = arm.Bend;
                Apply();
                Lengths(arm);
                Assert.Less((Offset(arm)-previous).magnitude,.14f);
                Assert.Less(Vector3.Angle(arm.Bend,bend),22);
                if (i==115) Assert.AreEqual(ArmState.Holding,arm.Motion.State);
                if (i==130) Assert.AreEqual(ArmState.Returning,arm.Motion.State);
            }
            Assert.AreEqual(ArmState.Live,arm.Motion.State);
            Assert.AreEqual(ArmState.Rest,hands.Left.Motion.State);
            Assert.Less(Vector3.Distance(arm.WristTarget,arm.Upper.position+Vector3.right*arm.Reach),.001f);
            hands.Select(HandPose.Together);
            for (int i=0;i<180;i++) hands.Tick(.02f);
            Assert.True(hands.Manual && hands.Contact);
        }
    }
}
