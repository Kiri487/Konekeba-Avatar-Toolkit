using NUnit.Framework;
using UnityEngine;

namespace Studio.Tests
{
    public class ShoulderMotionTests
    {
        BodyPose pose;
        TorsoMotion torso;
        ShoulderMotion upper => torso.Upper;
        double now;

        [SetUp]
        public void Create()
        {
            pose = new BodyPose();
            torso = new TorsoMotion();
            now = 0;
            torso.Begin(now);
        }

        void Frame(float left = 0, float right = 0, float dx = 0, float dy = 0,
            bool hips = true, bool ears = true, bool mirror = false, bool loseLeft = false, float roll = 0)
        {
            now += .08;
            pose.Begin(pose.Sequence + 1, now, true);
            var q = Quaternion.Euler(0, 0, roll);
            void Add(BodyJoint joint, float x, float y)
            {
                var p = q * new Vector3(x, y, 0);
                pose.Set(joint, new BodyPoint(.5f - p.x * .5f + dx, .8f - p.y + dy, 0, 1, 1),
                    new BodyPoint(-p.x, -p.y, 0, 1, 1));
            }
            if (!loseLeft) Add(BodyJoint.LeftShoulder, -.2f, .45f + left);
            Add(BodyJoint.RightShoulder, .2f, .45f + right);
            if (hips)
            {
                Add(BodyJoint.LeftHip, -.12f, 0);
                Add(BodyJoint.RightHip, .12f, 0);
            }
            if (ears)
            {
                Add(BodyJoint.LeftEar, -.08f, .66f);
                Add(BodyJoint.RightEar, .08f, .66f);
            }
            torso.Tick(pose, now, .08f, mirror, 2);
        }

        void Center(bool hips = true, bool ears = true)
        {
            for (int i = 0; i < 12; i++) Frame(hips: hips, ears: ears);
            Assert.True(torso.Calibrated);
            Assert.AreEqual(hips, upper.HipAnchor);
        }

        [Test]
        public void RejectSmallLiftNoiseButRespondImmediatelyToShrug()
        {
            Center();
            float low = 24, high = 0;
            for (int i=0;i<40;i++)
            {
                Frame(left:i%2==0 ? .013f : .019f);
                if (i<20) continue;
                low = Mathf.Min(low,upper.Output.Left);
                high = Mathf.Max(high,upper.Output.Left);
            }
            Assert.Less(high-low,.35f);
            Frame(left:.07f);
            Assert.Greater(upper.Output.Left,7);
            Assert.Zero(upper.Output.Right);
        }

        [Test]
        public void ShrugSeparatesSidesAndDoesNotDoubleCountRoll()
        {
            Center();
            for (int i = 0; i < 14; i++) Frame(left: .06f);
            Assert.Greater(upper.Output.Left, 10);
            Assert.Zero(upper.Output.Right);
            Assert.Less(Mathf.Abs(torso.Target.Roll), 1);
            for (int i = 0; i < 18; i++) Frame(left: .06f, mirror: true);
            Assert.Greater(upper.Output.Right, 10);
            Assert.Zero(upper.Output.Left);
            for (int i = 0; i < 18; i++) Frame(roll: 20);
            Assert.Zero(upper.Output.Left);
            Assert.Zero(upper.Output.Right);
            Assert.Greater(torso.Target.Roll, 17);
            for (int i = 0; i < 14; i++) Frame(.06f, .06f);
            Assert.Greater(upper.Output.Left, 10);
            Assert.Greater(upper.Output.Right, 10);
            for (int i = 0; i < 32; i++) Frame(right: .06f, loseLeft: true);
            Assert.Zero(upper.Output.Left);
            Assert.Greater(upper.Output.Right, 10);
            upper.Shrug = false;
            for (int i = 0; i < 20; i++) Frame(right: .06f);
            Assert.Zero(upper.Output.Right);
        }

        [Test]
        public void HipFollowUsesImageAspectGainMirrorAndAbsoluteCenter()
        {
            Center();
            Frame(dx: -.05f, dy: -.1f);
            Assert.Zero(upper.Output.X);
            Assert.Zero(upper.Output.Y);
            upper.Follow = true;
            for (int i = 0; i < 15; i++) Frame(dx: -.05f, dy: -.1f);
            Assert.AreEqual(.225f, upper.Output.X, .001);
            Assert.AreEqual(upper.Output.X, upper.Output.Y, .001);
            upper.Gain = 2;
            for (int i = 0; i < 15; i++) Frame(dx: -.05f, dy: -.1f, mirror: true);
            Assert.AreEqual(-.45f, upper.Output.X, .001);
            Assert.AreEqual(.35f, upper.Output.Y, .001);
            upper.Follow = false;
            for (int i = 0; i < 30; i++) Frame(dx: -.05f);
            Assert.Zero(upper.Output.X);
            upper.Follow = true;
            Frame(dx: -.12f);
            float x = upper.Output.X;
            Frame(dx: -.12f, hips: false);
            Assert.That(upper.Output.X, Is.InRange(.001f, x - .001f));
            Assert.False(upper.PositionLive);
            for (int i = 0; i < 30; i++) torso.Tick(pose, now += .08, .08f, false, 2);
            Assert.Zero(upper.Output.X);
        }

        [Test]
        public void ShoulderAnchorAndEarsWorkWithoutHips()
        {
            Center(false);
            upper.Follow = true;
            for (int i = 0; i < 15; i++) Frame(left: .06f, hips: false, dx: .04f);
            Assert.Greater(upper.Output.Left, 8);
            Assert.Less(upper.Output.X, -.15f);
            Assert.Less(Mathf.Abs(upper.Output.Y), .025f);
            torso.Begin(now);
            Frame();
            torso.Cancel();
            Assert.False(upper.HipAnchor);
            torso.Reset();
            Assert.Zero(upper.Output.X);
            Assert.Zero(upper.Output.Left);
            Assert.False(upper.CanShrug);
        }

        [Test]
        public void InvalidAspectAndGainCannotPoisonFollowingFrames()
        {
            Center();
            upper.Gain = float.NaN;
            upper.ShrugGain = float.PositiveInfinity;
            upper.Follow = true;
            torso.Tick(pose, now, .08f, false, 0);
            Assert.False(upper.PositionLive);
            Assert.Zero(upper.Output.Y);
            Frame(left: .08f, dx: -.1f);
            Assert.Greater(upper.Output.X, 0);
            Assert.That(upper.Output.Left, Is.InRange(1f, 24f));
            Assert.AreEqual(1, upper.Gain);
            Assert.AreEqual(2, upper.ShrugGain);
        }

        [Test]
        public void MissingReferencesDoNotInventLifts()
        {
            Center(false, false);
            Frame(left: .08f);
            Assert.False(upper.CanShrug);
            Assert.Zero(upper.Output.Left);
            Assert.AreEqual(0, upper.Output.Right);
        }
    }
}
