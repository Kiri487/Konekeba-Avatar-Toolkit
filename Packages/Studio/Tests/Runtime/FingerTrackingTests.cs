using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        HandSettings tuning;
        HandTracking input;
        const int Fist = 31, Victory = 25, Pinch = 3;

        static HandSample Shape(bool left, Quaternion frame, int mask, float strength, float spread, float roll)
        {
            var sample = new HandSample();
            frame *= Quaternion.AngleAxis(roll, Vector3.forward);
            void Point(int i, Vector3 p)
            {
                var w = -(frame*p);
                sample.World[i] = new BodyPoint(w.x,w.y,w.z,float.NaN,float.NaN);
                sample.Image[i] = new BodyPoint(left ? .8f : .2f,.5f,0,float.NaN,float.NaN);
            }
            Point(0, Vector3.zero);
            float side = left ? -1 : 1;
            for (int i = 0; i < 5; i++)
            {
                float bend = (mask & (1<<i)) == 0 ? 0 : strength;
                int start = 1 + i*4;
                var p = new Vector3(side * (.035f-.014f*i), 0, i == 0 ? .033f : .08f);
                Point(start, p);
                float yaw = i == 0 ? -side*45*bend : side*(2.5f-i)*spread;
                float pitch = 0;
                for (int j = 0; j < 3; j++)
                {
                    pitch += bend*(i == 0 ? 35 : j == 1 ? 85 : 60);
                    p += Quaternion.Euler(-pitch, yaw, 0) * Vector3.forward * (.035f-.006f*j);
                    Point(start+j+1, p);
                }
            }
            if (mask == Pinch)
            {
                // Thumb and index tips coincide in the input. No output constraint is used.
                Point(2, new Vector3(side*.036f,.022f,.065f));
                Point(3, new Vector3(side*.03f,.042f,.076f));
                Point(4, new Vector3(side*.021f,.052f,.093f));
                Point(6, new Vector3(side*.021f,.017f,.111f));
                Point(7, new Vector3(side*.021f,.043f,.111f));
                Point(8, new Vector3(side*.021f,.052f,.093f));
            }
            return sample;
        }

        void Drive(HandSample l, HandSample r, int steps = 40, bool mirror = false, bool enabled = true)
        {
            for (int i = 0; i < steps; i++)
            {
                Frame();
                Send(true, Vector3.left*.3f, Vector3.left*.56f);
                Send(false, Vector3.right*.3f, Vector3.right*.56f);
                input.Push(pose.Sequence, now, now, l, r);
                hands.Track(pose, now, torso, mirror, settings, .02f, enabled ? input : null, tuning);
            }
        }

        [TestCase(.30f, .26f, .17f)]
        [TestCase(.12f, .16f, .105f)]
        public void RelativeWristsRespectMidpointAndDropAmbiguousPairs(float upper, float lower, float half)
        {
            Bind(upper, lower, half, fullHands:true);
            CheckWristPair();
        }

        void CheckWristPair()
        {
            HandSample Project(bool left, float x)
            {
                var s = Shape(left, Quaternion.Euler(-90,0,0), 0, 0, 0, 0);
                for (int i=0; i<HandSample.Count; i++)
                {
                    var p = s.World[i];
                    s.Image[i] = new BodyPoint(x+p.X, .5f+p.Y, p.Z, 1, 1);
                }
                return s;
            }
            var a = Project(true,.54f);
            var b = Project(false,.46f);
            float Step(bool enabled, HandSample other, bool straight = false, bool nearHeadXY = false)
            {
                Frame();
                var elbow = straight ? Vector3.left*.30f : new Vector3(-.03f,-.25f,.14f);
                var wrist = straight ? Vector3.left*.56f : new Vector3(.08f,-.09f,.31f);
                Send(true,elbow,wrist);
                Send(false,Vector3.Reflect(elbow,Vector3.right),Vector3.Reflect(wrist,Vector3.right));
                pose.Set(BodyJoint.LeftWrist, a.Image[0], pose.World(BodyJoint.LeftWrist));
                pose.Set(BodyJoint.RightWrist, b.Image[0], pose.World(BodyJoint.RightWrist));
                input.Body(pose, now);
                input.Push(pose.Sequence, now, now, a, other);
                hands.Track(pose,now,torso,false,settings,.02f,input,tuning,enabled,1,nearHeadXY:nearHeadXY);
                return Vector3.Distance(hands.Left.WristTarget,hands.Right.WristTarget);
            }
            var original = Step(false,b);
            var sum = hands.Left.WristTarget + hands.Right.WristTarget;
            var corrected = Step(true,b);
            Assert.Less(corrected, original-.005f);
            Assert.Less((hands.Left.WristTarget+hands.Right.WristTarget-sum).magnitude,.00001f);
            for (int i=0; i<80; i++) Step(true,b);
            Assert.AreEqual(corrected,Vector3.Distance(hands.Left.Hand.position,hands.Right.Hand.position),.001f);
            Lengths(hands.Left);
            Lengths(hands.Right);
            Assert.AreEqual(original,Step(true,Project(false,.535f)),.0001f);
            Assert.AreEqual(original,Step(true,null),.0001f);
            Assert.AreEqual(corrected,Step(true,b),.0001f);
            Assert.AreEqual(original,Step(true,b,nearHeadXY:true),.0001f);
            Assert.AreEqual(original,Step(false,b),.0001f);
            Assert.AreEqual(Step(false,b,true),Step(true,b,true),.0001f);
        }

        static Transform Bone(HumanoidHands.Arm arm, int index)
        {
            var first = arm.Upper == arm.Shoulder.GetComponentInParent<Animator>().GetBoneTransform(HumanBodyBones.LeftUpperArm)
                ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
            return arm.Shoulder.GetComponentInParent<Animator>().GetBoneTransform((HumanBodyBones)((int)first + index));
        }

        [TestCase(0f)]
        [TestCase(83f)]
        public void IndependentJointsContinuousFlexAndSpread(float boneRoll)
        {
            Bind(fullHands:true, boneRoll:boneRoll);
            var arm = hands.Left;
            var rest = new Quaternion[15];
            Assert.AreEqual(15, arm.Fingers.BoneCount);
            for (int i = 0; i < 15; i++) rest[i] = Bone(arm,i).localRotation;
            float Angle(int i) => Quaternion.Angle(rest[i], Bone(arm,i).localRotation);
            void Set(int mask, float bend = 1, float spread = 0) =>
                Drive(Shape(true, arm.RestFrame, mask, bend, spread, 0), null);
            foreach (int mask in new[] { 0, 1, 2, 4, 8, 16, Victory, Pinch, Fist })
            {
                Set(mask);
                for (int i = 0; i < 15; i++)
                    Assert.AreEqual((mask & (1 << (i/3))) != 0, Angle(i) > 5, $"mask {mask} joint {i} angle {Angle(i)}");
            }
            var opposition = Quaternion.Inverse(arm.Fingers.PalmFrame) *
                (Bone(arm,1).position-Bone(arm,0).position).normalized;
            Assert.Greater(opposition.x,.4f);
            Assert.Greater(opposition.y,.4f);
            Set(Victory,1,12);
            Assert.Greater(Vector3.Angle(Bone(arm,4).position-Bone(arm,3).position,
                Bone(arm,7).position-Bone(arm,6).position),10);
            Set(Fist, .5f);
            Assert.AreEqual(30, Angle(3), .2f);
            Assert.AreEqual(42.5f, Angle(4), .2f);
            var axis = (Bone(arm,4).position-Bone(arm,3).position).normalized;
            Assert.Greater(Vector3.Dot(axis, arm.Normal), .45f);
            Set(Fist, .52f);
            Assert.AreEqual(31.2f, Angle(3), .2f);
            Set(0, 0, 12);
            Assert.AreEqual(18, Angle(3), .2f);
            Assert.AreEqual(18, Angle(12), .2f);
            Assert.Less(Angle(4), .2f);
        }

        [Test]
        public void MissingIndexAndMirrorSwapOnlyAnatomicalSource()
        {
            Bind(fullHands:true, omitIndex:true);
            Assert.AreEqual(12, hands.Left.Fingers.BoneCount);
            Assert.AreEqual(15, hands.Right.Fingers.BoneCount);
            var a = Bone(hands.Left, 7);
            var b = Bone(hands.Right, 7);
            var ar = a.localRotation;
            var br = b.localRotation;
            var sample = Shape(true, hands.Left.RestFrame, Fist, 1, 0, 65);
            Drive(sample, null);
            Assert.Greater(Quaternion.Angle(ar,a.localRotation), 70);
            Assert.Less(Quaternion.Angle(br,b.localRotation), .1f);
            Drive(sample, null, mirror:true);
            Assert.Less(Quaternion.Angle(ar,a.localRotation), .1f);
            Assert.Greater(Quaternion.Angle(br,b.localRotation), 70);
            Assert.Less(Quaternion.Angle(hands.Right.RestFrame * Quaternion.AngleAxis(-65,Vector3.forward),
                hands.Right.Fingers.PalmFrame), 2);
        }

        [Test]
        public void HeldDoesNotExtendLossOrBlockTheOtherHand()
        {
            Bind(fullHands:true);
            tuning.hold = .15f;
            tuning.fade = .3f;
            var a = Bone(hands.Left, 4);
            var b = Bone(hands.Right, 4);
            var ar = a.localRotation;
            var br = b.localRotation;
            var wristRest = hands.Right.Hand.localRotation;
            var l = Shape(true,hands.Left.RestFrame,Fist,1,0,70);
            var r = Shape(false,hands.Right.RestFrame,Fist,1,0,-70);
            Drive(l,null);
            double last = hands.Left.Fingers.LastMeasurement;
            Drive(null,r,6);
            Assert.AreEqual(HandState.Held,input.Left.State);
            Assert.AreEqual(last,hands.Left.Fingers.LastMeasurement);
            Assert.AreEqual(85,Quaternion.Angle(ar,a.localRotation),.2f);
            Drive(null,r,9);
            Assert.That(Quaternion.Angle(ar,a.localRotation), Is.InRange(30f,55f));
            Drive(null,r,10);
            Assert.Less(Quaternion.Angle(ar,a.localRotation),.1f);
            Assert.Greater(Quaternion.Angle(br,b.localRotation),80);
            Drive(l,r,1);
            Assert.That(Quaternion.Angle(ar,a.localRotation), Is.InRange(1f,15f));
            l.World[5] = new BodyPoint(float.PositiveInfinity,0,0,1,1);
            Drive(l,r,30);
            Assert.Less(Quaternion.Angle(ar,a.localRotation),.1f);
            Drive(null,r,1,enabled:false);
            Assert.Less(Quaternion.Angle(br,b.localRotation),.1f);
            Assert.Less(Quaternion.Angle(hands.Right.Hand.localRotation,wristRest),.1f);
        }

        [Test]
        public void ZeroHoldWithLatencyAndSlowLiveSpeedStillFadesContinuously()
        {
            Bind(fullHands:true);
            tuning.hold = 0;
            tuning.fade = .2f;
            tuning.speed = 90;
            var finger = Bone(hands.Left,4);
            var rest = finger.localRotation;
            var sample = Shape(true,hands.Left.RestFrame,Fist,1,0,85);
            for (int i = 0; i < 60; i++)
            {
                Frame();
                Send(true, Vector3.left*.3f, Vector3.left*.56f);
                input.Push(pose.Sequence, now-.02, now, sample, null);
                hands.Track(pose, now, torso, false, settings, .02f, input, tuning);
            }
            Assert.Greater(Quaternion.Angle(rest,finger.localRotation),80);
            for (int i = 0; i < 10; i++)
            {
                var before = finger.localRotation;
                Drive(null,null,1);
                Assert.Less(Quaternion.Angle(before,finger.localRotation),12);
            }
            Assert.Less(Quaternion.Angle(rest,finger.localRotation),.1f);
        }

        [Test]
        public void PalmRollIsBoundedAcrossWrapAndManualOverrideRestoresFingers()
        {
            Bind(fullHands:true);
            var arm = hands.Left;
            var index = Bone(arm,3);
            var rest = index.localRotation;
            Drive(null,null);
            var start = arm.Hand.position;
            var neutral = arm.Fingers.PalmFrame;
            for (int i = 0; i <= 100; i++)
            {
                var before = arm.Fingers.PalmFrame;
                Drive(Shape(true,neutral,Fist,1,0,i < 90 ? 2*i : i%2 == 0 ? 179 : -179),null,1);
                Assert.Less(Quaternion.Angle(before,arm.Fingers.PalmFrame),16);
                Assert.Less(Vector3.Distance(start,arm.Hand.position),.0005f);
                Lengths(arm);
            }
            Assert.That(Quaternion.Angle(neutral,arm.Fingers.PalmFrame), Is.InRange(145f,151f));
            hands.Select(HandPose.Together);
            Assert.Less(Quaternion.Angle(rest,index.localRotation),.1f);
            Drive(null,null,200);
            Assert.True(hands.Contact);
        }

        // A wrong reading can turn the palm almost half a turn. The true palm may then be nearer
        // from the other side, and must still be reached.
        [TestCase(true,170,-20)]
        [TestCase(true,-170,20)]
        [TestCase(false,170,-60)]
        [TestCase(false,-150,70)]
        public void ReversedPalmRecoversFromEitherSide(bool left, float wrong, float real)
        {
            Bind(fullHands:true);
            var arm = left ? hands.Left : hands.Right;
            Drive(null,null);
            var neutral = arm.Fingers.PalmFrame;
            void Turn(float roll)
            {
                var sample = Shape(left,neutral,0,0,0,roll);
                for (int i = 0; i < 60; i++)
                {
                    var before = arm.Fingers.PalmFrame;
                    Drive(left ? sample : null,left ? null : sample,1);
                    Assert.Less(Quaternion.Angle(before,arm.Fingers.PalmFrame),16);
                }
            }
            Turn(wrong);
            Turn(real);
            Assert.Less(Quaternion.Angle(neutral*Quaternion.AngleAxis(real,Vector3.forward),arm.Fingers.PalmFrame),2);
            Lengths(arm);
        }

        static HandSample ThumbUp(bool left, Quaternion frame)
        {
            var s = Shape(left, frame, Fist & ~1, 1, 0, 0);
            float side = left ? -1 : 1;
            Vector3 p = new Vector3(.035f*side, 0, .033f);
            for (int i = 0; i < 3; i++)
            {
                p += Quaternion.Euler(-6, side*(i == 0 ? 55 : i == 1 ? 79 : 85), 0)
                    * Vector3.forward * (.035f-.006f*i);
                var w = -(frame*p);
                s.World[i+2] = new BodyPoint(w.x,w.y,w.z,float.NaN,float.NaN);
            }
            return s;
        }

        static float ThumbError(HumanoidHands.Arm arm, bool left)
        {
            var axis = Bone(arm,2).position - Bone(arm,1).position;
            var expected = Quaternion.Euler(-6, left ? -79 : 79, 0) * Vector3.forward;
            return Vector3.Angle(Quaternion.Inverse(arm.Fingers.PalmFrame)*axis, expected);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExtendedThumbKeepsDirectionWithFourCurledFingers(bool mirror)
        {
            Bind(fullHands:true, boneRoll:73);
            var l = hands.Left;
            var r = hands.Right;
            var rest = Bone(l,4).localRotation;
            Drive(ThumbUp(true,l.RestFrame), ThumbUp(false,r.RestFrame),60,mirror);
            Assert.Greater(Quaternion.Angle(rest,Bone(l,4).localRotation),75);
            Assert.Less(ThumbError(l,true),1);
            Assert.Less(ThumbError(r,false),1);
        }

        [Test]
        public void IsolatedPalmFlipCannotTwistWristOrRefreshHold()
        {
            Bind(fullHands:true);
            var arm = hands.Left;
            var frame = arm.RestFrame;
            Drive(Shape(true,frame,0,0,0,0),null);
            var before = arm.Fingers.PalmFrame;
            double stamp = arm.Fingers.LastMeasurement;
            Drive(Shape(true,frame,0,0,0,160),null,1);
            Assert.Less(Quaternion.Angle(before,arm.Fingers.PalmFrame),.2f);
            Assert.AreEqual(stamp,arm.Fingers.LastMeasurement);
            Drive(Shape(true,frame,0,0,0,120),null,40);
            Assert.Less(Quaternion.Angle(frame*Quaternion.AngleAxis(120,Vector3.forward),arm.Fingers.PalmFrame),2);
        }

        [Test]
        public void ContradictingLabelHoldsPalmBrieflyWithoutLosingPosition()
        {
            Bind(fullHands:true);
            var arm = hands.Left;
            var frame = arm.RestFrame;
            Drive(Shape(true,frame,0,0,0,0),null);
            var before = arm.Fingers.PalmFrame;
            var flipped = Shape(true,frame,Fist,1,0,120);
            flipped.Label = HandSide.Right;
            flipped.LabelScore = .95f;
            Drive(flipped,null,8);
            Assert.True(input.Left.LabelConflict);
            Assert.Less(Quaternion.Angle(before,arm.Fingers.PalmFrame),.2f);
            Assert.AreEqual(now,arm.Fingers.LastMeasurement);
            // A persistent label error must not freeze a genuine turn.
            Drive(flipped,null,40);
            Assert.Less(Quaternion.Angle(frame*Quaternion.AngleAxis(120,Vector3.forward),arm.Fingers.PalmFrame),2);
            // Small movements remain live despite the wrong label.
            var near = Shape(true,frame,0,0,0,80);
            near.Label = HandSide.Right;
            Drive(near,null,40);
            Assert.Less(Quaternion.Angle(frame*Quaternion.AngleAxis(80,Vector3.forward),arm.Fingers.PalmFrame),2);
        }

        [Test]
        public void CompoundWristBendStaysBoundedAtFullRoll()
        {
            Bind(fullHands:true);
            Drive(null,null);
            var arm = hands.Right;
            var pos = arm.Hand.position;
            var rest = arm.Hand.localRotation;
            var frame = arm.Fingers.PalmFrame * Quaternion.AngleAxis(145,Vector3.forward) *
                Quaternion.AngleAxis(-78,Vector3.right);
            Drive(null,Shape(false,frame,0,0,0,0),70);
            Assert.Less(Quaternion.Angle(rest,arm.Hand.localRotation),66);
            Assert.Less(Vector3.Distance(pos,arm.Hand.position),.0005f);
        }

        // Play-only probe for the currently loaded copy. Never starts a session or touches source assets.
        public static string CheckPreview(HumanoidHands target)
        {
            var t = new ArmTrackingTests { hands = target };
            t.PreparePose();
            try
            {
                target.Select(HandPose.Reset);
                var l = target.Left;
                var r = target.Right;
                var initial = new Quaternion[30];
                Transform Joint(int i) => Bone(i < 15 ? l : r,i%15);
                for (int i = 0; i < 30; i++) if (Joint(i)) initial[i] = Joint(i).localRotation;
                t.Drive(null,null);
                var startL = l.Hand.position;
                var startR = r.Hand.position;
                var left = l.Fingers.PalmFrame;
                var right = r.Fingers.PalmFrame;
                t.Drive(Shape(true,left,Fist,1,0,85),Shape(false,right,Fist,1,0,-85),60);
                int moved = 0;
                for (int i = 0; i < 30; i++)
                    if (Joint(i) && Quaternion.Angle(initial[i],Joint(i).localRotation)>5) moved++;
                float drift = 1000*Mathf.Max(Vector3.Distance(startL,l.Hand.position),Vector3.Distance(startR,r.Hand.position));
                float turnL = Quaternion.Angle(left,l.Fingers.PalmFrame), turnR = Quaternion.Angle(right,r.Fingers.PalmFrame);
                t.Drive(ThumbUp(true,left),ThumbUp(false,right),60);
                float error = Mathf.Max(ThumbError(l,true),ThumbError(r,false));
                var before = l.Fingers.PalmFrame;
                t.Drive(Shape(true,left,0,0,0,160),ThumbUp(false,right),1);
                float spike = Quaternion.Angle(before,l.Fingers.PalmFrame);
                t.Drive(null,null,1,enabled:false);
                float reset = 0;
                for (int i = 0; i < 30; i++)
                    if (Joint(i)) reset = Mathf.Max(reset,Quaternion.Angle(initial[i],Joint(i).localRotation));
                return $"bones={l.Fingers.BoneCount}+{r.Fingers.BoneCount} moved={moved} roll={turnL:F1}/{turnR:F1} driftMm={drift:F4} reset={reset:F3} thumbErr={error:F2} spike={spike:F2}";
            }
            finally { target.Select(HandPose.Reset); }
        }
    }
}
