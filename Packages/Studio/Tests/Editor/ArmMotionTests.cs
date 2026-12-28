using System;
using System.IO;
using NUnit.Framework;
using Studio.Validation;
using Vector3 = System.Numerics.Vector3;

namespace Studio.Tests
{
    public class ArmMotionTests
    {
        readonly ArmSettings settings = new ArmSettings { enabled = true, hold = .3f, fade = .5f };

        static BodyPose Sample(float scale = 1)
        {
            var pose = new BodyPose();
            pose.Begin(1, 1, true);
            var image = new BodyPoint(.6f, .4f, 0, 1, 1);
            pose.Set(BodyJoint.LeftShoulder, image, new BodyPoint(.2f * scale, 0, 0, 1, 1));
            pose.Set(BodyJoint.LeftElbow, image, new BodyPoint(.2f * scale, 0, -.3f * scale, 1, 1));
            pose.Set(BodyJoint.LeftWrist, image, new BodyPoint(.2f * scale, -.24f * scale, -.3f * scale, 1, 1));
            return pose;
        }

        [TestCase(.65f, .4f)]
        [TestCase(1.3f, .65f)]
        public void ShoulderWidthsCancelScaleAndRetainFlexion(float scale, float share)
        {
            var arm = new ArmMotion();
            arm.Tick(Sample(scale), 1, true, .4f * scale, share, settings);
            Assert.AreEqual(ArmState.Live, arm.State);
            Assert.AreEqual(.8f, arm.Wrist.Y / arm.Wrist.Z, .0001f);
            Assert.AreEqual(share*share + (1-share)*(1-share), arm.Wrist.LengthSquared(), .0001f);
            Assert.True(arm.HasPole);
            Assert.Greater(arm.Pole.Z, 0);
            Assert.AreEqual(0, Vector3.Dot(arm.Pole, arm.Wrist), .0001f);
        }

        [Test]
        public void RejectInvalidAndExpiredWristAndRecover()
        {
            var p = Sample();
            var arm = new ArmMotion();
            void Tick(double time) => arm.Tick(p, time, true, .4f, .5f, settings);
            Tick(1);
            var target = arm.Wrist;
            Assert.False(p.Begin(1, 1.1, true));
            Tick(1.26);
            Assert.AreEqual(ArmState.Holding, arm.State);
            var shoulder = p.World(BodyJoint.LeftShoulder);
            var wrist = p.World(BodyJoint.LeftWrist);
            var valid = p.Image(BodyJoint.LeftWrist);
            p.Begin(2, 1.27, true);
            p.Set(BodyJoint.LeftShoulder, valid, shoulder);
            p.Set(BodyJoint.LeftWrist, new BodyPoint(1.01f, .5f, 0, 1, 1), wrist);
            Tick(1.27);
            Assert.AreEqual(ArmState.Holding, arm.State);
            p.Begin(3, 1.55, true);
            p.Set(BodyJoint.LeftShoulder, valid, shoulder);
            p.Set(BodyJoint.LeftWrist, valid, new BodyPoint(.2f, -.5f, 0, .2f, 1));
            Tick(1.55);
            Assert.AreEqual(ArmState.Returning, arm.State);
            Assert.AreEqual(.5f, arm.Return, .0001f);
            Assert.AreEqual(target, arm.Wrist);
            Tick(2);
            Assert.AreEqual(ArmState.Rest, arm.State);
            p.Begin(4, 2, true);
            p.Set(BodyJoint.LeftShoulder, valid, shoulder);
            p.Set(BodyJoint.LeftWrist, valid, wrist);
            Tick(2);
            Assert.AreEqual(ArmState.Estimated, arm.State);
            Assert.AreEqual(Vector3.Zero, arm.Pole);
            Assert.AreEqual(wrist.Z / -.54f, arm.Wrist.Z, .0001f);
            arm.Reset();
            Assert.AreEqual(ArmState.Rest, arm.State);
        }

        [Test]
        public void ModelV7RestoresFingersAndUpgradesV6OnlyInMemory()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioFingers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var motion = new FaceMotion();
                const string id = "avatar-test";
                motion.Profile.arms.fade = .66f;
                motion.Profile.arms.modeEnabled = true;
                motion.Profile.fingers.speed = 950;
                Assert.AreEqual(FaceStore.Saved, store.Save(id, motion));
                string file = Directory.GetFiles(dir, "*.json")[0];
                string json = File.ReadAllText(file);
                StringAssert.Contains("\"version\":8", json);
                StringAssert.DoesNotContain("modeEnabled", json);
                int index = json.IndexOf(",\"fingers\"", StringComparison.Ordinal);
                Assert.Positive(index);
                string legacy = json.Substring(0, index).Replace("\"version\":8", "\"version\":6") + "}}";
                File.WriteAllText(file, legacy);
                Assert.AreEqual("Loaded", store.Load(id, motion));
                Assert.AreEqual(legacy, File.ReadAllText(file));
                Assert.AreEqual(.66f, motion.Profile.arms.fade);
                Assert.False(motion.Profile.arms.Active);
                Assert.AreEqual(720, motion.Profile.fingers.speed);
                motion.Profile.fingers = new HandSettings { smooth = .12f, hold = .7f, fade = 1.1f, speed = 915 };
                Assert.AreEqual(FaceStore.Saved, store.Save(id, motion));
                motion.Profile.fingers.speed = 1500;
                Assert.AreNotEqual(FaceStore.Saved, store.Save(id, motion));
                Assert.AreEqual("Loaded", store.Load(id, motion));
                var read = motion.Profile.fingers;
                Assert.AreEqual(.12f, read.smooth);
                Assert.AreEqual(.7f, read.hold);
                Assert.AreEqual(1.1f, read.fade);
                Assert.AreEqual(915, read.speed);
                File.WriteAllText(file, "{}");
                Assert.AreEqual("Recovered backup", store.Load(id, motion));
                Assert.AreEqual(720, motion.Profile.fingers.speed);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void LegacyModelDefaultsRoundTripAndBackup()
        {
            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var motion = new FaceMotion();
                var arms = motion.Profile.arms;
                Assert.False(arms.enabled);
                const string id = "avatar-test";
                Assert.AreEqual(FaceStore.Saved, store.Save(id, motion));
                var file = Directory.GetFiles(dir, "*.json")[0];
                var json = File.ReadAllText(file);
                File.WriteAllText(file, json.Substring(0, json.IndexOf(",\"arms\"", StringComparison.Ordinal))
                    .Replace("\"version\":8", "\"version\":5") + "}}");
                Assert.AreEqual("Loaded", store.Load(id, motion));
                Assert.False(motion.Profile.arms.enabled);
                Assert.AreEqual(.3f, motion.Profile.arms.hold);
                motion.Profile.arms = new ArmSettings { enabled = true, smooth = .2f, hold = .55f,
                    fade = 1.2f };
                Assert.AreEqual(FaceStore.Saved, store.Save(id, motion));
                motion.Profile.arms.fade = 0;
                Assert.AreNotEqual(FaceStore.Saved, store.Save(id, motion));
                Assert.AreEqual("Loaded", store.Load(id, motion));
                arms = motion.Profile.arms;
                Assert.True(arms.enabled);
                Assert.AreEqual(.2f, arms.smooth);
                Assert.AreEqual(.55f, arms.hold);
                Assert.AreEqual(1.2f, arms.fade);
                File.WriteAllText(file, "{}");
                Assert.AreEqual("Recovered backup", store.Load(id, motion));
                Assert.False(motion.Profile.arms.enabled);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
