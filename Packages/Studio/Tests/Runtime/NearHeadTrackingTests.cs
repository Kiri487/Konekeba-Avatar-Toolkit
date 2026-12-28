using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        void HeadPoints(float span = .16f, float confidence = 1)
        {
            var center = Vector3.up*.65f;
            Add(BodyJoint.LeftEar, center - Vector3.right*(span*.5f), confidence);
            Add(BodyJoint.RightEar, center + Vector3.right*(span*.5f));
            Add(BodyJoint.Nose, center + Vector3.forward*.12f);
        }

        static Vector3 BaseGoal(HumanoidHands.Arm arm, bool mirror = false)
        {
            var w = arm.Motion.Wrist;
            return arm.Upper.position + new Vector3(mirror ? -w.X : w.X, w.Y, w.Z)*arm.Reach;
        }

        [TestCase("A", .15f, .12f, .20f, .30f, .26f, 0, 0)]
        [TestCase("B", .22f, .18f, .20f, .30f, .26f, 0, 0)]
        [TestCase("C", .22f, .18f, .13f, .17f, .13f, 0, 0)]
        [TestCase("D", .22f, .18f, .13f, .17f, .13f, 18, 4)]
        public void NearHeadComparison(string id, float height, float radius, float halfWidth,
            float upper, float lower, int lengthMm, int depthMm)
        {
            Bind(upper,lower,halfWidth,height);
            foreach (var arm in new[] { hands.Left,hands.Right })
            {
                arm.LengthMm = lengthMm;
                arm.DepthMm = depthMm;
            }
            var center = (hands.Left.Upper.position + hands.Right.Upper.position)*.5f;
            float before = 0, after = 0;
            int count = 0;
            foreach (Action action in System.Enum.GetValues(typeof(Action)))
            {
                hands.Select(HandPose.Reset);
                Sample(action,true,out var le,out var lw);
                Sample(action,false,out var re,out var rw);
                bool both = action == Action.Cheeks || action == Action.Together || action == Action.Extend;
                for (int i=0;i<150;i++)
                {
                    Frame();
                    HeadPoints();
                    if (both) Send(true,le,lw);
                    Send(false,re,rw);
                    hands.Track(pose,now,torso,false,settings,.02f,nearHeadXY:true);
                }
                void Compare(HumanoidHands.Arm arm, int side)
                {
                    Lengths(arm);
                    var baseline = BaseGoal(arm);
                    var target = arm.WristTarget;
                    Assert.AreEqual(baseline.z,target.z,.000001f);
                    Assert.LessOrEqual((target-arm.Upper.position).magnitude, arm.Reach+.00001f);
                    Assert.Less(Vector3.Distance(arm.Hand.position,target),.0005f);
                    if (action == Action.Together || action == Action.Extend || id == "A")
                        Assert.Less(Vector3.Distance(baseline,target),.00001f);
                    if (action == Action.Together || action == Action.Extend) return;
                    var point = center + Landmark(action,side,Vector3.up*height,radius,halfWidth,upper+lower,
                        .0672f+lengthMm*.001f,.01016f+depthMm*.001f,out var pad);
                    Vector2 desired = point-pad;
                    float x = Vector2.Distance(baseline,desired), y = Vector2.Distance(target,desired);
                    before += x;
                    after += y;
                    count++;
                    Assert.LessOrEqual(y,x+.001f,action.ToString());
                }
                Compare(hands.Right,1);
                if (both) Compare(hands.Left,-1);
            }
            Assert.AreEqual(6,count);
            if (id != "A") Assert.Less(after,before*.7f);
            TestContext.Out.WriteLine($"NearHead {id} · {before*1000/count:F2} → {after*1000/count:F2} mm");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NearHeadRejectsPassesAndRequiresFreshObservations(bool mirror)
        {
            Bind(.3f,.26f,.2f,.22f);
            var arm = mirror ? hands.Left : hands.Right;
            Sample(Action.Cheeks,false,out var elbow,out var wrist);
            float Step(Vector3 shift, float confidence = 1, float span = .16f)
            {
                Frame(1f/15);
                HeadPoints(span,confidence);
                Send(false,elbow,wrist+shift);
                for (int i=0;i<4;i++)
                    hands.Track(pose,now+i/60d,torso,mirror,settings,1f/60,nearHeadXY:true);
                var baseline = BaseGoal(arm,mirror);
                Assert.AreEqual(baseline.z,arm.WristTarget.z,.000001f);
                return Vector3.Distance(baseline,arm.WristTarget);
            }
            for (int i=0;i<25;i++)
                Assert.Zero(Step(Vector3.right*(Mathf.PingPong(i,8)*.06f-.34f)));
            for (int i=0;i<25;i++)
                Assert.Zero(Step(Vector3.right*(i*.02f-.34f)));
            for (int i=0;i<10;i++)
                Assert.Zero(Step(Vector3.forward*.28f));
            Assert.Zero(Step(Vector3.zero));
            Assert.Zero(Step(Vector3.zero));
            for (int i=0;i<12;i++) Step(Vector3.zero);
            Assert.Greater(Step(Vector3.zero),.04f);
            Assert.AreEqual(mirror,arm.WristTarget.x<0);
            Assert.Greater(Step(Vector3.right*.02f),.04f);
            Assert.Greater(Step(Vector3.zero),.04f);
            Assert.True(hands.HeadReferenceReady);
            Assert.Zero(Step(Vector3.zero,.2f));
            Assert.False(hands.HeadReferenceReady);
            Assert.Zero(Step(Vector3.zero,1,.001f));
            Assert.Zero(Step(Vector3.zero));
            Assert.False(pose.Begin(pose.Sequence-1,now-.01,true));
            for (int i=0;i<10;i++)
                hands.Track(pose,now+.1,torso,mirror,settings,.01f,nearHeadXY:true);
            Assert.Zero(Vector3.Distance(arm.WristTarget,BaseGoal(arm,mirror)));
            hands.Track(pose,now+.4,torso,mirror,settings,.02f,nearHeadXY:true);
            Assert.AreEqual(ArmState.Returning,arm.Motion.State);
            now += .4;
            Assert.Zero(Step(Vector3.zero));
            for (int i=0;i<10;i++) Step(Vector3.zero);
            Assert.Greater(Step(Vector3.zero),.04f);
            Assert.Zero(Step(Vector3.right*.34f));
            for (int i=0;i<10;i++) Step(Vector3.zero);
            Assert.Greater(Step(Vector3.zero),.04f);
            hands.Track(pose,now+.05,torso,mirror,settings,.02f,basicHands:true,nearHeadXY:true);
            Assert.Zero(Vector3.Distance(arm.WristTarget,BaseGoal(arm,mirror)));
            Assert.False(hands.HeadReferenceReady);
            Lengths(arm);
        }

        [Test]
        public void NearHeadReleasesWithoutJumpAndResetsOnMirrorAndManualControl()
        {
            Bind(.17f,.13f,.13f,.22f);
            Sample(Action.Crown,false,out var elbow,out var wrist);
            float Step(bool visible, bool mirror = false, float span = .16f)
            {
                Frame(.01f);
                if (visible) HeadPoints(span);
                Send(false,elbow,wrist);
                hands.Track(pose,now,torso,mirror,settings,.01f,nearHeadXY:true);
                var arm = mirror ? hands.Left : hands.Right;
                Lengths(arm);
                var original = BaseGoal(arm,mirror);
                Assert.AreEqual(original.z,arm.WristTarget.z,.000001f);
                return Vector3.Distance(arm.WristTarget,original);
            }
            for (int i=0;i<50;i++) Step(true);
            float previous = Step(true);
            Assert.Greater(previous,.05f);
            Assert.AreEqual(previous,Step(true,span:.2f),.002f);
            for (int i=0;i<18;i++)
            {
                float current = Step(false);
                Assert.LessOrEqual(current,previous+.00001f);
                Assert.LessOrEqual(previous-current,.0121f);
                previous = current;
            }
            Assert.Zero(previous);
            Assert.Zero(Step(true));
            for (int i=0;i<50;i++) Step(true);
            Assert.Greater(Step(true),.05f);
            Assert.Zero(Step(true,true));
            for (int i=0;i<50;i++) Step(true,true);
            Assert.Greater(Step(true,true),.05f);
            hands.Select(HandPose.Together);
            Assert.False(hands.HeadReferenceReady);
            Assert.True(hands.Manual);
            hands.Select(HandPose.Reset);
            Assert.Zero(Step(true,true));
        }

        [Test]
        public void NearHeadBypassesSavedTogetherRegionAndDraft()
        {
            Bind(.17f,.13f,.13f,.22f);
            Calibrate();
            var profile = hands.Space.Current;
            Sample(Action.Together,false,out var elbow,out var wrist);
            var arm = hands.Right;
            for (int i=0;i<35;i++)
            {
                Frame();
                HeadPoints();
                Send(false,elbow,wrist);
                hands.Track(pose,now,torso,false,settings,.02f,nearHeadXY:true);
                Assert.Zero(Vector3.Distance(arm.WristTarget,BaseGoal(arm)));
            }
            Apply();
            Assert.Greater(Vector3.Distance(arm.WristTarget,BaseGoal(arm)),.01f);
            hands.Space.Begin();
            Sample(Action.Cheeks,false,out elbow,out wrist);
            for (int i=0;i<35;i++)
            {
                Frame();
                HeadPoints();
                Send(false,elbow,wrist);
                hands.Track(pose,now,torso,false,settings,.02f,nearHeadXY:true);
                Assert.Zero(Vector3.Distance(arm.WristTarget,BaseGoal(arm)));
            }
            hands.Space.Cancel();
            Assert.AreSame(profile,hands.Space.Current);
            Assert.AreEqual(31,profile.mask);
        }
    }
}
