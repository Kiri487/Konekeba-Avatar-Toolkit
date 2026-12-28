using NUnit.Framework;

namespace Studio.Tests
{
    public class BodyPoseTests
    {
        static BodyPoint Point(float x = .75f, float v = .9f, float p = .9f) =>
            new BodyPoint(x, .3f, -.2f, v, p);

        [Test]
        public void PartialLossDoesNotSwapSidesOrPromoteHiddenHips()
        {
            var pose = new BodyPose();
            Assert.True(pose.Begin(1, 1, true));
            pose.Set(BodyJoint.LeftWrist, Point(), Point(2));
            pose.Set(BodyJoint.RightWrist, Point(.25f, .2f), Point());
            pose.Set(BodyJoint.LeftHip, Point(1.1f), Point());
            pose.Set(BodyJoint.RightHip, Point(p: .3f), Point());
            pose.Set(BodyJoint.LeftElbow, Point(), Point(float.NaN));
            pose.Set(BodyJoint.RightElbow, Point(v: float.NaN), Point());
            Assert.True(pose.Valid(BodyJoint.LeftWrist, 1.25));
            Assert.AreEqual(2, pose.World(BodyJoint.LeftWrist).X);
            Assert.False(pose.Valid(BodyJoint.LeftWrist, 1.251));
            foreach (var joint in new[] { BodyJoint.RightWrist, BodyJoint.LeftHip, BodyJoint.RightHip,
                BodyJoint.LeftElbow, BodyJoint.RightElbow, BodyJoint.LeftShoulder })
                Assert.False(pose.Valid(joint, 1));
        }

        [Test]
        public void RejectOldFramesClearMissingPointsAndRecover()
        {
            var pose = new BodyPose();
            Assert.True(pose.Begin(2, 2, true));
            pose.Set(BodyJoint.LeftShoulder, Point(), Point());
            Assert.False(pose.Begin(1, 3, true));
            Assert.False(pose.Begin(3, 1, true));
            Assert.False(pose.Begin(3, double.NaN, true));
            Assert.True(pose.Valid(BodyJoint.LeftShoulder, 2.1));
            Assert.True(pose.Begin(3, 3, false));
            Assert.False(pose.Fresh(3));
            Assert.True(pose.Begin(4, 4, true));
            Assert.False(pose.Valid(BodyJoint.LeftShoulder, 4));
            pose.Set(BodyJoint.LeftShoulder, Point(p: float.NaN), Point());
            Assert.True(pose.Valid(BodyJoint.LeftShoulder, 4));
        }
    }
}
