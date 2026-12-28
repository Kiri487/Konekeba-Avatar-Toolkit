using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        GameObject source;
        Avatar avatar;
        IAvatarBinding model;
        HumanoidHands hands;
        FaceRig rig;
        BodyPose pose;
        TorsoMotion torso;
        ArmSettings settings;
        double now;
        readonly float[] face = new float[FaceMotion.Size];

        void Bind(float a = .3f, float b = .26f, float halfWidth = .17f, float headHeight = .15f,
            bool fullHands = false, float boneRoll = 0, bool omitIndex = false, float eyeSpan = 0,
            System.Action setupSurface = null)
        {
            source = new GameObject("Arm test");
            avatar = AvatarPreviewTests.Skeleton(source, true, a, b, halfWidth, headHeight, fullHands, boneRoll, omitIndex, eyeSpan);
            source.AddComponent<Animator>().avatar = avatar;
            model = PrefabAdapter.Create(source);
            setupSurface?.Invoke();
            // Individual fixtures opt into the solver under test.
            hands = new HumanoidHands(model.Animator) { UnifiedXY = false, UnifiedPalms = false };
            hands.Bind(1.6f,model.Root);
            rig = new FaceRig(model, Vector3.forward);
            rig.Bind(new FaceProfile());
            PreparePose();
        }

        void PreparePose()
        {
            input = new HandTracking();
            tuning = new HandSettings();
            settings = new ArmSettings { enabled = true };
            pose = new BodyPose();
            torso = new TorsoMotion();
            now = 0;
            torso.Begin(now);
            for (int i = 0; i < 10; i++)
            {
                Frame(.1f);
                torso.Tick(pose, now, .1f, false);
            }
            Assert.True(torso.Calibrated);
        }

        [TearDown]
        public void Cleanup()
        {
            model?.Dispose();
            Object.Destroy(source);
            Object.Destroy(avatar);
        }

        void Add(BodyJoint id, Vector3 value, float confidence = 1)
        {
            pose.Set(id, new BodyPoint(.5f, .5f, 0, confidence, 1),
                new BodyPoint(-value.x, -value.y, -value.z, 1, 1));
        }

        static Vector3 Shoulder(bool left) => new Vector3(left ? -.2f : .2f, .5f, 0);

        void Frame(float dt = .02f)
        {
            now += dt;
            pose.Begin(pose.Sequence + 1, now, true);
            Add(BodyJoint.LeftShoulder, Shoulder(true));
            Add(BodyJoint.RightShoulder, Shoulder(false));
        }

        void Send(bool left, Vector3 elbow, Vector3 wrist, bool hiddenElbow = false)
        {
            Add(left ? BodyJoint.LeftElbow : BodyJoint.RightElbow, Shoulder(left) + elbow, hiddenElbow ? .1f : 1);
            Add(left ? BodyJoint.LeftWrist : BodyJoint.RightWrist, Shoulder(left) + wrist);
        }

        void Apply(bool mirror = false) => hands.Track(pose, now, torso, mirror, settings, .02f);
        static Vector3 Offset(HumanoidHands.Arm arm) => arm.Hand.position - arm.Upper.position;

        static void Lengths(HumanoidHands.Arm arm)
        {
            Assert.AreEqual(arm.A, Vector3.Distance(arm.Upper.position, arm.Lower.position), .0001f);
            Assert.AreEqual(arm.B, Vector3.Distance(arm.Lower.position, arm.Hand.position), .0001f);
        }

        [TestCase(.3f, .26f, .17f)]
        [TestCase(.12f, .16f, .105f)]
        [TestCase(.19f, .11f, .12f)]
        public void RaisedBentArmFollowsCurrentShoulderWithoutDoubleTurn(float a, float b, float halfWidth)
        {
            Bind(a, b, halfWidth);
            var arm = hands.Left;
            var wrist = arm.Hand.localRotation;
            var turn = Quaternion.Euler(0, 32, 0);
            var elbow = turn * Vector3.forward * .3f;
            var delta = elbow + Vector3.up * .26f;
            for (int i = 0; i < 90; i++)
            {
                Frame();
                Send(true, elbow, delta);
                rig.Apply(face, new TorsoAngles(0, 32, 0), new ShoulderOutput(14, 0, .3f, .1f));
                Apply();
            }
            Assert.Less(Vector3.Angle(delta, Offset(arm)), .2f);
            Assert.AreEqual(Mathf.Sqrt(a*a + b*b), Offset(arm).magnitude, .0005f);
            Assert.Less(Vector3.Distance(arm.WristTarget, arm.Hand.position), .0005f);
            Assert.Greater(Vector3.Dot(arm.Bend, Vector3.ProjectOnPlane(elbow, delta).normalized), .999f);
            Assert.Less(Quaternion.Angle(wrist, arm.Hand.localRotation), .05f);
            Assert.AreEqual(ArmState.Rest, hands.Right.Motion.State);
            Assert.AreEqual(2*halfWidth, hands.Width, .0001f);
            Lengths(arm);
            Assert.AreEqual(Vector3.zero, source.transform.position);
        }

        [Test]
        public void SmallArmNoiseAndIntentionalReach()
        {
            Bind();
            var result = MeasureArmNoise();
            Assert.Less(result.x,.0035f,"Elbow noise as a fraction of reach");
            Assert.Less(result.y,.0035f,"Wrist noise as a fraction of reach");
            Assert.Greater(result.z,.6f);
        }

        // Peak-to-peak movement relative to reach, then fraction of a large
        // intentional wrist step completed in 100 ms. Pose 15 Hz, rig 60 Hz.
        Vector3 MeasureArmNoise()
        {
            var arm = hands.Left;
            Bounds elbows = default, wrists = default;
            var goal = new Vector3(.08f,-.09f,.31f);
            var elbow = new Vector3(-.03f,-.25f,.14f);
            void Step(int i, float noise, float move)
            {
                if (i%4 == 0)
                {
                    Frame(1f/15);
                    Send(true,elbow+Vector3.right*noise,goal+Vector3.up*(move+noise));
                }
                hands.Track(pose,now+i%4/60d,torso,false,settings,1f/60,basicHands:true);
                Lengths(arm);
            }
            for (int i=0;i<240;i++)
            {
                Step(i,i%8<4 ? .006f : -.006f,0);
                if (i==160)
                {
                    elbows = new Bounds(arm.Lower.position,Vector3.zero);
                    wrists = new Bounds(arm.Hand.position,Vector3.zero);
                }
                if (i<160) continue;
                elbows.Encapsulate(arm.Lower.position);
                wrists.Encapsulate(arm.Hand.position);
            }
            var start = arm.Hand.position;
            for (int i=0;i<6;i++) Step(i,0,.18f);
            float response = 1-Vector3.Distance(arm.Hand.position,arm.WristTarget) /
                Vector3.Distance(start,arm.WristTarget);
            for (int i=0;i<120;i++) Step(i,0,.18f);
            var still = arm.Hand.position;
            for (int i=0;i<120;i++) Step(i,0,.185f);
            Assert.Greater(Vector3.Distance(still,arm.Hand.position),arm.Reach*.004f);
            Assert.Less(Vector3.Distance(arm.WristTarget,arm.Hand.position),.0005f);
            return new Vector3(elbows.size.magnitude/arm.Reach, wrists.size.magnitude/arm.Reach, response);
        }

        [Test]
        public void CrossMirrorAndManualContactAreExclusive()
        {
            Bind();
            hands.Left.DepthMm = 2;
            for (int i = 0; i < 180; i++)
            {
                Frame();
                Send(true, Vector3.right * .3f, new Vector3(.55f, .1f, 0));
                Send(false, Vector3.left * .3f, new Vector3(-.55f, -.1f, 0));
                Apply(i >= 90);
                if (i == 89 || i == 179)
                {
                    Assert.Greater(hands.Left.Hand.position.x, hands.Right.Hand.position.x);
                    Assert.AreEqual(i == 89, Offset(hands.Left).y > 0);
                    Assert.AreEqual(i != 89, Offset(hands.Right).y > 0);
                    Assert.False(hands.Contact);
                }
            }
            hands.Select(HandPose.Together);
            for (int i = 0; i < 180; i++) Apply();
            Assert.True(hands.Contact);
            Assert.False(hands.Tracking);
            hands.Select(HandPose.Reset);
            Apply();
            Assert.True(hands.Tracking);
            Assert.False(hands.Contact);
            Assert.AreEqual(2, hands.Left.DepthMm);
            settings.enabled = false;
            Apply();
            Assert.False(hands.Tracking);
            Assert.Less(Vector3.Angle(Vector3.left, Offset(hands.Left)), .1f);
        }

        [Test]
        public void PoleLossHoldDeskReturnAndReacquireKeepOtherSideLive()
        {
            Bind();
            var arm = hands.Left;
            Vector3 bend = default, held = default;
            for (int i = 0; i < 245; i++)
            {
                Frame();
                if (i < 95 || i >= 165)
                    Send(true, Vector3.forward * .3f, new Vector3(0, .26f, .3f), i >= 75 && i < 95);
                Send(false, Vector3.up * .3f, Vector3.up * .56f);
                var previous = Offset(arm);
                Apply();
                Assert.AreEqual(ArmState.Live, hands.Right.Motion.State);
                if (i == 74) bend = arm.Bend;
                if (i == 94)
                {
                    Assert.AreEqual(ArmState.Estimated, arm.Motion.State);
                    Assert.Greater(Vector3.Dot(bend, arm.Bend), .999f);
                    held = Offset(arm);
                }
                if (i == 104)
                {
                    Assert.AreEqual(ArmState.Holding, arm.Motion.State);
                    Assert.Less(Vector3.Distance(held, Offset(arm)), .0001f);
                }
                if (i == 123) Assert.AreEqual(ArmState.Returning, arm.Motion.State);
                if (i == 164)
                {
                    Assert.AreEqual(ArmState.Rest, arm.Motion.State);
                    Assert.AreEqual(HumanoidHands.Arm.LeastSpread, Vector3.Angle(Vector3.down, arm.Lower.position - arm.Upper.position), .2f);
                    Assert.Greater(Offset(arm).z, .03f);
                }
                if (i == 165) Assert.Less(Vector3.Distance(previous, Offset(arm)), .12f);
                Lengths(arm);
            }
            Assert.AreEqual(ArmState.Live, arm.Motion.State);
            Assert.Less(Vector3.Distance(held, Offset(arm)), .001f);
            Assert.Less(Vector3.Distance(Vector3.up * .56f, Offset(hands.Right)), .001f);
        }

        [Test]
        public void UnreachableTargetsAndStraightArmNoisePreserveLengths()
        {
            Bind(.17f, .12f, .12f);
            var arm = hands.Right;
            for (int i = 0; i < 240; i++)
            {
                Frame();
                float noise = (i % 2 == 0 ? 1 : -1) * .002f;
                Send(false, new Vector3(noise, 0, .3f), Vector3.forward *
                    (i < 80 ? .56f : i < 160 ? .95f : .02f), i >= 80);
                var previous = arm.Bend;
                Apply();
                Lengths(arm);
                if (i > 40) Assert.Greater(Vector3.Dot(previous, arm.Bend), .99f);
                if (i == 159)
                {
                    Assert.True(arm.Limited);
                    Assert.AreEqual(arm.Reach, Offset(arm).magnitude, .0001f);
                }
            }
            Assert.True(arm.Limited);
            Assert.Greater(Offset(arm).magnitude, Mathf.Abs(arm.A - arm.B) + .01f);
        }
    }
}
