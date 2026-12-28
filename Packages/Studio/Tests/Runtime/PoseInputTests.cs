using System;
using System.Collections;
using System.IO;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        sealed class Feed : ICameraFeed
        {
            public int Rotation => 0;
            public bool Flip => false;
            public byte Next;
            public int Releases;
            public bool Closed => Releases > 0;
            public bool Read(ref Color32[] pixels, out int w, out int h)
            {
                w = h = 32;
                if (Next == 0) return false;
                pixels ??= new Color32[w*h];
                pixels[w*(h-1)].r = Next;
                Next = 0;
                return true;
            }
            public void Dispose() => Releases++;
        }

        class Engine : IFaceEngine
        {
            public volatile bool Block, Started, Closed, Fail, Timeout;
            public long Stamp;
            public byte Red;
            public bool Changed;
            public bool Detect(byte[] rgb, int w, int h, long time, float[] data)
            {
                Stamp = time;
                Red = rgb[0];
                Started = true;
                for (int i = 0; Block && i < 1000; i++) Thread.Sleep(5);
                Changed |= rgb[0] != Red;
                if (Timeout) throw new TimeoutException();
                if (Fail) throw new IOException();
                if (data.Length == 425)
                {
                    data[0] = 2;
                    data[1] = -1;
                    data[2] = .91f;
                    data[3] = .25f;
                    data[213] = 1;
                    data[214] = .93f;
                    data[215] = .75f;
                    data[420] = .123f;
                }
                if (data.Length == 330)
                {
                    for (int i = 0; i < 66; i++)
                    {
                        data[i*5] = i < 33 ? .75f : 2;
                        data[i*5+3] = data[i*5+4] = .9f;
                    }
                    data[11*5] = .75f;
                    data[12*5] = .35f;
                    data[23*5] = data[24*5] = rgb[0] == 100 ? .45f : .55f;
                    data[165 + 11*5] = .2f;
                    data[165 + 12*5] = -.2f;
                    data[165 + 11*5+1] = data[165 + 12*5+1] = -.5f;
                    data[165 + 23*5] = .12f;
                    data[165 + 24*5] = -.12f;
                    data[165 + 11*5+2] = rgb[0] == 100 ? -.1f : 0;
                    data[165 + 12*5+2] = rgb[0] == 100 ? .1f : 0;
                    data[165 + 13*5] = data[165 + 15*5] = .2f;
                    data[165 + 13*5+1] = -.5f;
                    data[165 + 15*5+1] = -.75f;
                    data[165 + 13*5+2] = data[165 + 15*5+2] = -.3f;
                    data[16*5] = .25f;
                    data[16*5+3] = .1f;
                }
                return true;
            }
            public void Dispose() => Closed = true;
        }

        sealed class TimedEngine : Engine, IInferenceTiming
        {
            public float InferenceMs { get; set; }
        }

        readonly float[] values = new float[FaceGeometry.SampleSize];
        Feed feed;
        Engine face, body, hand;
        FaceCamera camera;

        [SetUp]
        public void Open()
        {
            feed = new Feed();
            face = new Engine();
            body = new Engine();
            hand = new Engine();
            camera = new FaceCamera();
        }

        void Tick(double now, byte red = 0)
        {
            feed.Next = red;
            camera.Tick(now, values, out _, out _, out _);
        }

        IEnumerator Until(double now, Func<bool> condition)
        {
            double end = Time.realtimeSinceStartupAsDouble + 6;
            while (!condition() && Time.realtimeSinceStartupAsDouble < end)
            {
                Tick(now);
                yield return null;
            }
            Assert.True(condition(), camera.Status + " " + camera.PoseStats.Error);
        }

        [TearDown]
        public void Close()
        {
            body.Block = false;
            camera.Dispose();
            hand.Block = false;
        }

        [Test]
        public void RepeatedStopReleasesEachFeedOnceAndResetsSize()
        {
            camera.Start(() => feed, () => face, 0);
            Tick(1, 1);
            var size = camera.Size;
            Assert.AreEqual("32x32", size);
            Tick(2, 2);
            Tick(2.1, 3);
            Assert.AreSame(size, camera.Size);
            camera.Stop();
            camera.Dispose();
            Assert.AreEqual(1, feed.Releases);
            Assert.AreEqual("-", camera.Size);
            var next = new Feed { Next = 1 };
            camera.Start(() => next, () => new Engine(), 3);
            camera.Tick(4, values, out _, out _, out _);
            Assert.AreEqual("32x32", camera.Size);
            camera.Dispose();
            Assert.AreEqual(1, next.Releases);
        }

        [UnityTest]
        public IEnumerator ProviderTimingIsOptionalAndFollowsItsOwnFrame()
        {
            var poseEngine = new TimedEngine { InferenceMs = 8.5f };
            var handEngine = new TimedEngine { InferenceMs = 12.25f };
            body = poseEngine;
            hand = handEngine;
            camera.EnablePose(true);
            camera.EnableHands(true);
            // Exercise the three independent process slots with in-memory factories.
            camera.Start(() => feed, () => face, 0, true, () => body, () => hand);
            Tick(1, 1);
            yield return Until(1, () => camera.FaceStats.Sequence == 1 &&
                camera.PoseStats.Sequence == 1 && camera.HandStats.Sequence == 1);
            Assert.True(float.IsNaN(camera.FaceStats.InferenceMs));
            Assert.AreEqual(8.5f,camera.PoseStats.InferenceMs);
            Assert.AreEqual(12.25f,camera.HandStats.InferenceMs);
            poseEngine.InferenceMs = 4;
            camera.EnableHands(false);
            Tick(1.2, 2);
            yield return Until(1.2, () => camera.PoseStats.Sequence == 2 && hand.Closed);
            Assert.AreEqual(4,camera.PoseStats.InferenceMs);
            Assert.Zero(camera.HandStats.Sequence);
            Assert.True(camera.Active);
        }

        [UnityTest]
        public IEnumerator RepeatedBurstsRetireAllThreeWorkersBeforeRestart()
        {
            camera.EnablePose(true);
            camera.EnableHands(true);
            camera.HandLimit = camera.PoseLimit = 0;
            const int frames = 128;
            for (int cycle = 0; cycle < 12; cycle++)
            {
                feed = new Feed();
                face = new Engine();
                body = new Engine();
                hand = new Engine { Block = true };
                camera.Start(() => feed, () => face, 0, pose: () => body, hand: () => hand);
                Tick(.01, 1);
                yield return Until(.01, () => hand.Started && face.Started && body.Started);
                for (int i = 2; i <= frames; i++) Tick(i * .01, (byte)i);
                hand.Block = false;
                yield return Until(1.3, () => camera.FaceStats.Sequence == frames &&
                    camera.PoseStats.Sequence == frames && camera.HandStats.Sequence == frames);
                Assert.AreEqual(frames, hand.Red);
                Assert.False(face.Changed || body.Changed || hand.Changed);
                Assert.Greater(camera.HandStats.Dropped, 0);
                Assert.Zero(camera.CaptureDrops);
                camera.Stop();
                Assert.AreEqual(1, feed.Releases);
                Assert.Zero(camera.Hands.Sequence);
                Assert.Zero(camera.Pose.Sequence);
                Assert.Zero(camera.FaceStats.Sequence);
                yield return Until(1.4, () => face.Closed && body.Closed && hand.Closed);
            }
        }

        [UnityTest]
        public IEnumerator ThreeLanesKeepLatestAndIsolateHandTimeout()
        {
            camera.Start(() => feed, () => face, 0, pose: () => body, hand: () => hand);
            Assert.False(camera.HandsEnabled);
            camera.EnablePose(true);
            camera.EnableHands(true);
            hand.Block = true;
            Tick(1, 1);
            yield return Until(1, () => hand.Started && camera.Pose.Sequence == 1 && camera.FaceStats.Sequence == 1);
            Assert.AreEqual(face.Stamp, hand.Stamp);
            Assert.AreEqual(body.Red, hand.Red);
            for (byte i = 2; i <= 20; i++) Tick(1+i*.02, i);
            Tick(1.5, 21);
            yield return Until(1.5, () => camera.Pose.Sequence == 21 && camera.FaceStats.Sequence == 21);
            Assert.Greater(camera.HandStats.Dropped, 0);
            Assert.Greater(camera.HandStats.Skipped, 0);
            Assert.AreEqual(0, camera.CaptureDrops);
            hand.Block = false;
            yield return Until(1.5, () => camera.Hands.Sequence == 21);
            Assert.False(hand.Changed);
            Assert.AreEqual(21, hand.Red);
            Assert.AreEqual(21, camera.Hands.FacePair.Sequence);
            Assert.AreEqual(21, camera.Hands.PosePair.Sequence);
            Assert.AreEqual(.123f, camera.Hands.Left.Sample.World[20].X);
            Assert.AreEqual(.91f, camera.Hands.Right.Sample.LabelScore);
            Assert.True(float.IsNaN(camera.Hands.Right.Sample.DetectionConfidence));
            hand.Timeout = true;
            Tick(1.6, 22);
            yield return Until(1.6, () => hand.Closed && camera.HandStats.Error != null);
            Tick(1.9, 23);
            yield return Until(1.9, () => camera.Pose.Sequence == 23 && camera.FaceStats.Sequence == 23);
            Assert.AreEqual(HandState.Missing, camera.Hands.Left.State);
            camera.EnableHands(false);
            Assert.AreEqual(0, camera.Hands.Sequence);
            Assert.True(camera.Active);
        }

        [UnityTest]
        public IEnumerator LateHandResultCannotEnterNewSession()
        {
            camera.EnableHands(true);
            hand.Block = true;
            camera.Start(() => feed, () => face, 0, hand: () => hand);
            Tick(1, 1);
            yield return Until(1, () => hand.Started);
            var next = new Engine();
            camera.Start(() => new Feed(), () => new Engine(), 2, hand: () => next);
            hand.Block = false;
            yield return Until(2, () => hand.Closed);
            Assert.AreEqual(0, camera.Hands.Sequence);
            camera.Stop();
            yield return Until(2, () => next.Closed);
        }

        [UnityTest]
        public IEnumerator SharedCaptureIndependentLimitsAndAnatomicalSides()
        {
            int opens = 0;
            camera.Start(() => { opens++; return feed; }, () => face, 0, pose: () => body);
            Assert.False(camera.PoseEnabled);
            camera.EnablePose(true);
            Tick(1, 77);
            yield return Until(1, () => camera.FaceStats.Sequence == 1 && camera.Pose.Sequence == 1);
            Assert.AreEqual(77, face.Red);
            Assert.AreEqual(face.Red, body.Red);
            Assert.AreEqual(1000, face.Stamp);
            Assert.AreEqual(face.Stamp, body.Stamp);
            Assert.AreEqual(1, camera.Pose.Time);
            Assert.True(camera.Pose.Valid(BodyJoint.LeftWrist, 1));
            Assert.AreEqual(.75f, camera.Pose.Image(BodyJoint.LeftWrist).X);
            Assert.AreEqual(.25f, camera.Pose.Image(BodyJoint.RightWrist).X);
            Assert.False(camera.Pose.Valid(BodyJoint.RightWrist, 1));
            Tick(1.02, 88);
            yield return Until(1.02, () => camera.FaceStats.Sequence == 2);
            Assert.AreEqual(1, camera.PoseStats.Skipped);
            camera.FaceLimit = 10;
            Tick(1.05, 89);
            Tick(1.08, 90);
            yield return Until(1.08, () => camera.Pose.Sequence == 4);
            Assert.AreEqual(1, camera.FaceStats.Skipped);
            camera.EnablePose(false);
            yield return Until(1.1, () => body.Closed);
            Assert.AreEqual(1, opens);
            Assert.False(feed.Closed);
            Assert.False(camera.Pose.Detected);
        }

        [Test]
        public void ADialogDoesNotEndTheCameraButALostStreamDoes()
        {
            var source = new GameObject("Dialog");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                using var model = PrefabAdapter.Create(source);
                var clock = new FixedClock();
                using var session = new FaceSession(model, Vector3.forward, clock,
                    new FaceStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
                void Step(double seconds, byte frame)
                {
                    feed.Next = frame;
                    clock.Advance(seconds);
                    session.Tick(.03f);
                }
                session.Open();
                session.SelectSource(true);
                session.Camera.Start(() => feed, () => face, clock.Now);
                for (int i = 0; i < 100; i++) Step(.03, 1);
                // The first frame after a dialog comes before the next picture of the camera.
                Step(10, 0);
                Assert.True(session.Camera.Active);
                Step(.03, 1);
                Assert.True(session.Camera.Active);
                for (int i = 0; i < 130; i++) Step(.03, 0);
                Assert.True(session.Camera.Active);
                for (int i = 0; i < 10; i++) Step(.03, 0);
                Assert.False(session.Camera.Active, "A lost stream still ends after four seconds");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(avatar);
            }
        }

        [UnityTest]
        public IEnumerator SharedFramesDriveSeatedCopyUntilSourceSwitch()
        {
            var source = new GameObject("Test torso");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                using var model = PrefabAdapter.Create(source);
                var clock = new FixedClock();
                var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
                using var session = new FaceSession(model, Vector3.forward, clock, new FaceStore(path));
                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.6f);
                session.BindSpace(hands);
                hands.Relax();
                var rest = hands.Left.Upper.localRotation;
                session.Motion.Profile.arms.enabled = true;
                session.Open();
                session.SelectSource(true);
                session.Motion.MirrorMotion = false;
                session.Camera.EnablePose(true);
                session.Camera.Start(() => feed, () => face, clock.Now, pose: () => body);
                session.Torso.Upper.Follow = true;
                session.Torso.Begin(clock.Now);
                for (int i = 1; i <= 13; i++)
                {
                    feed.Next = i <= 10 ? (byte)1 : (byte)100;
                    clock.Advance(.1);
                    session.Tick(.1f);
                    double end = Time.realtimeSinceStartupAsDouble + 2;
                    while (session.Camera.Pose.Sequence < i && Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        session.Tick(0);
                    }
                    Assert.AreEqual(i, session.Camera.Pose.Sequence);
                    session.Rig.Apply(session.Motion.Output, session.Torso.Output, session.Torso.Upper.Output);
                    session.ApplyHands(hands, .04f);
                }
                Assert.True(hands.Tracking);
                Assert.AreEqual(ArmState.Live, hands.Left.Motion.State);
                Assert.AreEqual(ArmState.Rest, hands.Right.Motion.State);
                Assert.Greater(Quaternion.Angle(rest, hands.Left.Upper.localRotation), 5);
                Assert.Greater(session.Torso.Upper.Output.X, .1f);
                Assert.True(session.Rig.Shoulders.Moving);
                Assert.True(session.Torso.PitchCalibrated);
                Assert.Greater(session.Torso.Output.Yaw, 15);
                Assert.Less(Quaternion.Angle(Quaternion.identity, session.Rig.Head.Actual), .1f);
                hands.Space.Begin();
                hands.Space.Capture(2,clock.Now);
                var draft = hands.Space.Draft;
                session.SelectSource(false);
                Assert.False(hands.Space.Taking);
                Assert.AreSame(draft,hands.Space.Draft);
                session.Rig.Apply(session.Motion.Output, session.Torso.Output, session.Torso.Upper.Output);
                session.ApplyHands(hands, .02f);
                Assert.False(hands.Tracking);
                Assert.Less(Quaternion.Angle(rest, hands.Left.Upper.localRotation), .1f);
                Assert.False(session.Rig.Shoulders.Moving);
                Assert.Zero(session.Torso.Upper.Output.X);
                Assert.True(feed.Closed);
                Assert.False(session.Torso.Calibrated);
                Assert.False(session.Rig.Torso.Driving);
                Assert.Less(Quaternion.Angle(Quaternion.identity, session.Rig.Head.Inherited), .1f);
            }
            finally
            {
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
            }
        }

        [UnityTest]
        public IEnumerator SlowPoseExpiresDropsPendingAndCannotCrossRestart()
        {
            camera.EnablePose(true);
            camera.Start(() => feed, () => face, 0, pose: () => body);
            Tick(1, 1);
            yield return Until(1, () => camera.Pose.Sequence == 1);
            body.Started = false;
            body.Block = true;
            Tick(1.1, 2);
            yield return Until(1.1, () => body.Started);
            for (byte i = 3; i <= 10; i++) Tick(.9 + i*.1, i);
            yield return Until(2, () => camera.FaceStats.Sequence == 10);
            Assert.False(camera.Pose.Fresh(2));
            Assert.AreEqual(7, camera.PoseStats.Dropped);
            Assert.AreEqual(10, face.Red);
            camera.Stop();
            Assert.True(feed.Closed);
            camera.Start(() => new Feed(), () => new Engine(), 2, pose: () => new Engine());
            body.Block = false;
            yield return Until(2.1, () => body.Closed);
            Assert.False(body.Changed);
            Assert.AreEqual(0, camera.Pose.Sequence);
        }

        [UnityTest]
        public IEnumerator PoseTimeoutRevokesPriorDetectionWithoutStoppingFace()
        {
            camera.EnablePose(true);
            camera.Start(() => feed, () => face, 0, pose: () => body);
            Tick(1, 1);
            yield return Until(1, () => camera.Pose.Detected);
            body.Timeout = true;
            Tick(1.1, 2);
            yield return Until(1.1, () => camera.PoseStats.Error != null);
            StringAssert.Contains("Timeout", camera.PoseStats.Error);
            Assert.False(camera.Pose.Detected);
            Tick(1.2, 3);
            yield return Until(1.2, () => camera.FaceStats.Sequence == 3);
            Assert.True(camera.FaceStats.Tracking(1.2));
        }

        [UnityTest]
        public IEnumerator PoseFailureIsLocalAndCanRetry()
        {
            body.Fail = true;
            camera.EnablePose(true);
            camera.Start(() => feed, () => face, 0, pose: () => body.Closed ? new Engine() : body);
            Tick(1, 1);
            yield return Until(1, () => camera.PoseStats.Error != null && body.Closed);
            Tick(1.1, 2);
            yield return Until(1.1, () => camera.FaceStats.Sequence == 2);
            Assert.True(camera.Active);
            camera.EnablePose(false);
            camera.EnablePose(true);
            Tick(1.2, 3);
            yield return Until(1.2, () => camera.Pose.Sequence == 3);
        }

#if UNITY_EDITOR_WIN
        [UnityTest]
        public IEnumerator OptionalThirdWorkerSharesBlankAndStopsIndependently()
        {
            string bin = Path.Combine(FaceStore.Local, "bin");
            if (!File.Exists(Path.Combine(bin, "hand_landmarker.task")) ||
                !File.Exists(Path.Combine(bin, "pose_landmarker_lite.task"))) Assert.Ignore("Optional Hand and Pose");
            camera.EnablePose(true);
            camera.EnableHands(true);
            camera.Start(() => feed, () => new LocalLandmarker(bin), 0, true,
                () => new LocalLandmarker(bin, true), () => new LocalLandmarker(bin, hand: true));
            Tick(1, 1);
            yield return Until(1.1, () => camera.Hands.Sequence == 1 &&
                camera.Hands.PosePair.Sequence == 1 && camera.Hands.FacePair.Sequence == 1);
            Assert.IsNull(camera.Hands.First);
            Assert.False(camera.Hands.PosePair.Detected);
            Assert.False(camera.Hands.FacePair.Detected);
            Assert.Greater(camera.HandStats.InferenceMs, 0);
            camera.EnableHands(false);
            Tick(1.2, 2);
            yield return Until(1.2, () => camera.Pose.Sequence == 2 && camera.FaceStats.Sequence == 2);
            Assert.AreEqual(0, camera.HandStats.Sequence);
        }

        [UnityTest]
        public IEnumerator OptionalLocalWorkersAcceptBlankFrame()
        {
            string bin = Path.Combine(FaceStore.Local, "bin");
            if (!File.Exists(Path.Combine(bin, "pose_landmarker_lite.task"))) Assert.Ignore("Optional Pose Lite");
            camera.EnablePose(true);
            camera.Start(() => feed, () => new LocalLandmarker(bin), 0, true, () => new LocalLandmarker(bin, true));
            Tick(1, 1);
            yield return Until(1.1, () => camera.FaceStats.Sequence == 1 && camera.Pose.Sequence == 1);
            Assert.False(camera.Pose.Detected);
            Assert.Greater(camera.PoseStats.InferenceMs, 0);
            Assert.Greater(camera.FaceStats.InferenceMs, 0);
        }
#endif
    }
}
