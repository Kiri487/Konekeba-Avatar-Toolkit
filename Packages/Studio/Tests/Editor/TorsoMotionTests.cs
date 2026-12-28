using NUnit.Framework;
using UnityEngine;

namespace Studio.Tests
{
    public class TorsoMotionTests
    {
        readonly BodyPose pose = new BodyPose();
        TorsoMotion motion;
        double now;
        long id;

        [SetUp]
        public void Create()
        {
            motion = new TorsoMotion();
            now = pose.Time + 1;
            motion.Begin(now);
        }

        void Send(float pitch = 0, float yaw = 0, float roll = 0, bool hips = true,
            bool shoulders = true, bool mirror = false, float interval = .1f, int ticks = 1)
        {
            now += interval;
            Assert.True(pose.Begin(++id, now, true));
            void Add(BodyJoint joint, Vector3 p, float v = .95f)
            {
                pose.Set(joint, new BodyPoint(.5f, .5f, 0, v, v),
                    new BodyPoint(-p.x, -p.y, -p.z, v, v));
            }
            var q = Quaternion.Euler(pitch, yaw, roll);
            Add(BodyJoint.LeftShoulder, q * new Vector3(-.2f, .5f, 0));
            Add(BodyJoint.RightShoulder, q * new Vector3(.2f, .5f, 0), shoulders ? 1 : .1f);
            Add(BodyJoint.LeftHip, Vector3.left * .12f, hips ? 1 : .1f);
            Add(BodyJoint.RightHip, Vector3.right * .12f);
            float dt = interval/ticks;
            for (int i=0; i<ticks; i++) motion.Tick(pose, now+i*dt, dt, mirror);
        }

        void Center(bool hips = true)
        {
            for (int i = 0; i < 10; i++) Send(hips: hips);
            Assert.True(motion.Calibrated);
            Assert.AreEqual(hips, motion.PitchCalibrated);
        }

        [TestCase(18, -32, 21)]
        [TestCase(20, 0, 0)]
        [TestCase(-20, 0, 0)]
        [TestCase(0, 30, 0)]
        [TestCase(0, 0, -22)]
        public void MeasuredAnglesAndMirror(float pitch, float yaw, float roll)
        {
            Center();
            Send(pitch, yaw, roll);
            Assert.AreEqual(pitch, motion.Raw.Pitch, .01);
            Assert.AreEqual(yaw, motion.Raw.Yaw, .01);
            Assert.AreEqual(roll, motion.Raw.Roll, .01);
            var target = motion.Target;
            Send(pitch, yaw, roll, mirror: true);
            Assert.AreEqual(target.Pitch, motion.Target.Pitch, .01);
            Assert.AreEqual(-target.Yaw, motion.Target.Yaw, .01);
            Assert.AreEqual(-target.Roll, motion.Target.Roll, .01);
        }

        [Test]
        public void SteadyTurnAndTiltRejectNoiseWithoutBlockingSlowMovement()
        {
            Center(false);
            // A non-neutral pose keeps both axes outside the existing centre dead zone.
            float minYaw = 40, maxYaw = -40, minRoll = 25, maxRoll = -25;
            for (int i=0; i<90; i++)
            {
                float noise = i%4 < 2 ? .65f : -.65f;
                Send(yaw: 4+noise, roll: -3+noise, hips: false, interval: 1f/15, ticks: 4);
                if (i<45) continue;
                minYaw = Mathf.Min(minYaw,motion.Output.Yaw);
                maxYaw = Mathf.Max(maxYaw,motion.Output.Yaw);
                minRoll = Mathf.Min(minRoll,motion.Output.Roll);
                maxRoll = Mathf.Max(maxRoll,motion.Output.Roll);
            }
            TestContext.WriteLine($"Peak-to-peak yaw {maxYaw-minYaw:F3}, roll {maxRoll-minRoll:F3}");
            Assert.Less(maxYaw-minYaw,.32f);
            Assert.Less(maxRoll-minRoll,.32f);
            for (int i=0;i<30;i++) Send(yaw:4.5f,roll:-3.5f,hips:false,interval:1f/15,ticks:4);
            Assert.AreEqual(3,motion.Output.Yaw,.02f);
            Assert.AreEqual(-2,motion.Output.Roll,.02f);
        }

        [Test]
        public void DeliberateTurnAndTiltKeepOriginalResponse()
        {
            Center();
            Send(pitch:10,yaw:25,roll:-15,ticks:6);
            float fraction = 1-Mathf.Exp(-.1f/.12f);
            Assert.AreEqual(motion.Target.Pitch*fraction,motion.Output.Pitch,.001f);
            Assert.AreEqual(motion.Target.Yaw*fraction,motion.Output.Yaw,.001f);
            Assert.AreEqual(motion.Target.Roll*fraction,motion.Output.Roll,.001f);
        }

        [Test]
        public void PartialLossExpiryAndRecovery()
        {
            Center();
            for (int i = 0; i < 10; i++) Send(20, 30);
            float pitch = motion.Output.Pitch;
            Send(20, 30, hips: false);
            Assert.Greater(motion.Output.Pitch, 0);
            Assert.Less(motion.Output.Pitch, pitch);
            Assert.Zero(motion.Target.Pitch);
            Assert.Greater(motion.Target.Yaw, 25);
            motion.Tick(pose, now + .3, .05f, false);
            Assert.False(motion.Shoulders);
            Assert.Greater(motion.Output.Yaw, 0);
            now += .3;
            for (int i = 0; i < 25; i++) Send(shoulders: false);
            Assert.Zero(motion.Output.Yaw);
            Send(40, 55);
            Assert.AreEqual(25, motion.Target.Pitch);
            Assert.AreEqual(40, motion.Target.Yaw);
            Assert.That(motion.Output.Yaw, Is.InRange(1f, 39f));
            motion.Enabled = false;
            Send(40, 55);
            Assert.Zero(motion.Target.Yaw);
            motion.Reset();
            Assert.False(motion.Calibrated);
            Assert.Zero(motion.Output.Yaw);
        }

        [Test]
        public void MissingHipCenterRequiresExplicitRecenterForPitch()
        {
            Center(false);
            Send(15, 20);
            Assert.Zero(motion.Target.Pitch);
            Assert.Greater(motion.Target.Yaw, 0);
            motion.Begin(now);
            for (int i = 0; i < 10; i++) Send(12, 14);
            Assert.True(motion.PitchCalibrated);
            Assert.Zero(motion.Target.Pitch);
            Assert.Zero(motion.Target.Yaw);
            Send(0, 0);
            Assert.Less(motion.Target.Pitch, -8);
            Assert.Less(motion.Target.Yaw, -10);
        }

        [Test]
        public void RejectJitterRepeatedFramesTimeoutAndCancelKeepLastCenter()
        {
            Center();
            motion.Begin(now);
            for (int i = 0; i < 20; i++) Send(yaw: i % 2 == 0 ? 25 : -25);
            Assert.True(motion.Calibrating);
            for (int i = 0; i < 20; i++) motion.Tick(pose, now, .01f, false);
            Assert.True(motion.Calibrating);
            now += 2.1;
            motion.Tick(pose, now, .1f, false);
            Assert.False(motion.Calibrating);
            Assert.True(motion.Calibrated);
            Assert.Zero(motion.Center.Yaw);
            motion.Begin(now);
            Send(yaw: 20);
            motion.Cancel();
            Assert.True(motion.Enabled);
            Assert.Zero(motion.Center.Yaw);
        }
    }
}
