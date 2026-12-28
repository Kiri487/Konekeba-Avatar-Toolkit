using NUnit.Framework;
using UnityEngine;
using Region = Studio.Validation.HumanoidHands.ProjectionRegion;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        // Frontal orthographic reference. The recorded screen position is
        // independent of both the estimated wrist depth and the avatar's IK.
        void PointFrame(Vector2 tip, bool mirror, float aspect, bool open = false,
            bool present = true, bool basic = false, float handDepth = 0, bool ears = true,
            bool unreliable = false, float solverStep = .02f, float wristShift = 0)
        {
            Frame();
            Sample(Action.Cheeks,false,out var elbow,out var wrist);
            Send(false,elbow,wrist+Vector3.right*wristShift);
            var sample = Shape(false,Quaternion.LookRotation(Vector3.up,Vector3.back),open ? 0 : 28,1,0,0);
            BodyPoint Image(Vector2 position) => new BodyPoint(.5f-position.x,.5f-position.y*aspect,0,1,1);
            void Set(BodyJoint joint, Vector2 position) => pose.Set(joint,Image(position),pose.World(joint));
            Set(BodyJoint.LeftShoulder,new Vector2(-.2f,0));
            Set(BodyJoint.RightShoulder,new Vector2(.2f,0));
            if (ears)
            {
                HeadPoints();
                Set(BodyJoint.Nose,new Vector2(0,.15f));
                Set(BodyJoint.LeftEar,new Vector2(-.08f,.15f));
                Set(BodyJoint.RightEar,new Vector2(.08f,.15f));
            }
            var end = sample.World[8];
            for (int j=0;j<HandSample.Count;j++)
            {
                var p = sample.World[j];
                sample.Image[j] = Image(tip + new Vector2(end.X-p.X,end.Y-p.Y));
                sample.World[j] = new BodyPoint(p.X,p.Y,p.Z+handDepth,1,1);
            }
            pose.Set(BodyJoint.RightWrist,sample.Image[0],pose.World(BodyJoint.RightWrist));
            if (unreliable)
            {
                var p = sample.Image[5];
                sample.Image[5] = new BodyPoint(p.X,p.Y,p.Z,.1f,1);
            }
            input.Body(pose,now);
            input.Push(pose.Sequence,now,now,present ? sample : null,null);
            hands.Track(pose,now,torso,mirror,settings,solverStep,input,tuning,true,aspect,basic,
                nearHeadXY:true,indexProjection:true);
        }

        [TestCase(false, 1f, false)]
        [TestCase(true, 1.77f, false)]
        [TestCase(false, 1.77f, true)]
        [TestCase(true, 1f, true)]
        public void IndexFollowsProjectedGapOnDifferentRigs(bool mirror, float aspect, bool small)
        {
            Bind(small ? .17f : .3f,small ? .13f : .26f,small ? .13f : .2f,.22f,true);
            var arm = mirror ? hands.Left : hands.Right;
            var other = mirror ? hands.Right : hands.Left;
            var head = model.Animator.GetBoneTransform(HumanBodyBones.Head);
            float sign = mirror ? -1 : 1;
            void Check(Vector2 point, Vector2 desired, Region region)
            {
                for (int i=0;i<130;i++)
                {
                    PointFrame(point,mirror,aspect,handDepth:i%2==0 ? .1f : -.1f);
                    Assert.AreEqual(BaseGoal(arm,mirror).z,arm.WristTarget.z,.000001f);
                    Assert.Zero(other.IndexWeight);
                    Lengths(arm);
                }
                Assert.AreEqual(region,arm.IndexRegion);
                Assert.True(arm.Fingers.TryIndexTip(out var tip));
                Assert.Less(Vector2.Distance(tip,desired),.008f,region.ToString());
            }
            // 3/4 of a projected half-ear span to the side, 1/8 down.
            Check(new Vector2(.06f,.14f),(Vector2)head.position + new Vector2(sign*.75f,-.125f)*.176f,Region.Face);
            // Preserve the deliberate gap beside the opposite shoulder.
            Check(new Vector2(-.15f,-.024f),(Vector2)other.Upper.position + new Vector2(sign*.125f,-.06f)*hands.Width,
                mirror ? Region.RightShoulder : Region.LeftShoulder);
            PointFrame(new Vector2(-.15f,-.024f),mirror,aspect,basic:true);
            Assert.Zero(arm.IndexWeight);
            Assert.Less(Vector3.Distance(BaseGoal(arm,mirror),arm.WristTarget),.00001f);
        }

        [Test]
        public void IndexRejectsOpenHandCrossingsAndStaleSamples()
        {
            Bind(.17f,.13f,.13f,.22f,true);
            var arm = hands.Right;
            var point = new Vector2(.06f,.14f);
            for (int i=0;i<30;i++)
            {
                PointFrame(point,false,1,open:true);
                Assert.Zero(arm.IndexWeight);
            }
            for (int i=0;i<30;i++)
            {
                PointFrame(new Vector2(Mathf.PingPong(i,8)*.04f-.16f,.15f),false,1);
                Assert.Zero(arm.IndexWeight);
            }
            PointFrame(point,false,1);
            for (int i=0;i<15;i++)
                hands.Track(pose,now+i*.004,torso,false,settings,.02f,input,tuning,indexProjection:true);
            Assert.Zero(arm.IndexWeight);
            for (int i=0;i<40;i++) PointFrame(point,false,1);
            Assert.AreEqual(1,arm.IndexWeight);
            PointFrame(point,false,1,present:false);
            Assert.AreEqual(1,arm.IndexWeight);
            for (int i=0;i<20;i++) PointFrame(point,false,1,present:false);
            Assert.Zero(arm.IndexWeight);
            Assert.Less(Vector3.Distance(BaseGoal(arm),arm.WristTarget),.00001f);
            for (int i=0;i<30;i++) PointFrame(point,false,1,ears:false);
            Assert.Zero(arm.IndexWeight);
            for (int i=0;i<40;i++) PointFrame(point,false,1);
            Assert.AreEqual(1,arm.IndexWeight);
            hands.Select(HandPose.Together);
            Assert.Zero(arm.IndexWeight);
            Assert.True(hands.Manual);
        }

        [Test]
        public void IndexFallbackForUnboundFinger()
        {
            Bind(fullHands:false);
            for (int i=0;i<30;i++) PointFrame(new Vector2(.06f,.14f),false,1);
            Assert.False(hands.Right.Fingers.TryIndexTip(out _));
            Assert.Zero(hands.Right.IndexWeight);
            Assert.Less(Vector3.Distance(BaseGoal(hands.Right),hands.Right.WristTarget),.00001f);
        }
    }
}
