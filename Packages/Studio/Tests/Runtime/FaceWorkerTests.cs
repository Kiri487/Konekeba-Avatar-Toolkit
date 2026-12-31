using System;
using System.Collections;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Studio.Validation.Tests
{
    public class FaceWorkerTests
    {
        sealed class Engine : IFaceEngine
        {
            public volatile bool Started, Allow, Closed;
            public byte[] LastPixels;
            public float[] LastValues;
            public bool EmitCheeks;
            public bool Detect(byte[] rgb, int width, int height, long time, float[] output)
            {
                LastPixels = rgb;
                LastValues = output;
                Started = true;
                for (int i = 0; i < 200 && !Allow; i++) Thread.Sleep(5);
                output[1] = rgb[0] / 255f;
                if (EmitCheeks)
                    for (int i = 0; i < FaceGeometry.Features; i++) output[FaceMotion.Size + i] = .01f * (i + 1);
                return true;
            }
            public void Dispose() => Closed = true;
        }

        sealed class Feed : ICameraFeed
        {
            public bool Closed;
            public Action OnClose;
            public bool Silent;
            public int Rotation => 0;
            public bool Flip => false;
            public bool Read(ref Color32[] pixels, out int width, out int height)
            {
                width = height = 2;
                pixels ??= new Color32[4];
                return !Silent;
            }
            public void Dispose()
            {
                Closed = true;
                OnClose?.Invoke();
            }
        }

        [Test]
        public void MissingFeedAndReentrantStopLeaveNoActiveDevice()
        {
            using var camera = new FaceCamera();
            camera.Start(() => null, () => new Engine(), 0);
            Assert.False(camera.Active);
            StringAssert.StartsWith("Start failed",camera.Status);

            int releases = 0;
            var feed = new Feed { OnClose = () =>
            {
                if (++releases == 1) camera.Stop();
            }};
            camera.Start(() => feed, () => new Engine(), 0);
            Assert.True(camera.Active);
            camera.Stop();
            camera.Stop();
            Assert.AreEqual(1,releases);
            Assert.False(camera.Active);
        }

        [Test]
        public void OnlyRefusedProgramsCountAsBlocked()
        {
            foreach (int code in new[] { 225, 1260, 4551, 4556 })
                Assert.True(BlockedProgramException.Caused(new InvalidOperationException("", new System.ComponentModel.Win32Exception(code))), code.ToString());
            foreach (int code in new[] { 2, 5, 193 })
                Assert.False(BlockedProgramException.Caused(new System.ComponentModel.Win32Exception(code)), code.ToString());
            var broken = new System.IO.EndOfStreamException();
            Assert.True(BlockedProgramException.Caused(broken, new[] { "DllNotFoundException: libmediapipe.dll (Exception from HRESULT: 0x800711C7)" }));
            Assert.False(BlockedProgramException.Caused(broken, new[] { "DllNotFoundException: libmediapipe.dll (Exception from HRESULT: 0x8007007E)" }));
        }

        [UnityTest]
        public IEnumerator ABlockedTrackerIsNamedAfterTheCameraStops()
        {
            using var camera = new FaceCamera();
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Face tracking stopped"));
            camera.Start(() => new Feed(), () => throw new BlockedProgramException(null), 0);
            Assert.False(camera.Blocked);
            var buffer = new float[FaceGeometry.SampleSize];
            yield return Wait(() => { camera.Tick(0, buffer, out _, out _, out _); return !camera.Active; });
            Assert.True(camera.Blocked, camera.Status);
            camera.Stop();
            Assert.False(camera.Blocked);
        }

        [UnityTest]
        public IEnumerator ABrokenTrackerIsNotTakenForTheCamera()
        {
            using var camera = new FaceCamera();
            var buffer = new float[FaceGeometry.SampleSize];
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Face tracking stopped"));
            camera.Start(() => new Feed(), () => throw new System.IO.EndOfStreamException(), 0);
            yield return Wait(() => { camera.Tick(0, buffer, out _, out _, out _); return !camera.Active; });
            Assert.AreEqual(TrackerFault.Stopped, camera.Fault, camera.Status);
            Assert.False(camera.Blocked);
            // A camera without a picture is something else, and a new start forgets the old reason.
            var engine = new Engine { Allow = true };
            camera.Start(() => new Feed { Silent = true }, () => engine, 0);
            Assert.AreEqual(TrackerFault.None, camera.Fault);
            camera.Tick(0, buffer, out _, out _, out _);
            camera.Tick(FaceCamera.FirstFrameTimeout, buffer, out _, out _, out _);
            Assert.False(camera.Active);
            Assert.AreEqual(TrackerFault.None, camera.Fault);
        }

        [Test]
        public void EachModeAsksForItsOwnFiles()
        {
            var bin = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StudioBin-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(bin);
            try
            {
                void Put(string file) => System.IO.File.WriteAllText(System.IO.Path.Combine(bin, file), "");
                Assert.AreEqual("StudioFace.exe", FaceCamera.MissingFile(bin, false, false));
                foreach (var file in new[] { "StudioFace.exe", "libmediapipe.dll", "face_landmarker.task" }) Put(file);
                Assert.IsNull(FaceCamera.MissingFile(bin, false, false));
                Assert.AreEqual("pose_landmarker_lite.task", FaceCamera.MissingFile(bin, true, true));
                Put("pose_landmarker_lite.task");
                Assert.IsNull(FaceCamera.MissingFile(bin, true, false));
                Assert.AreEqual("hand_landmarker.task", FaceCamera.MissingFile(bin, true, true));
                Put("hand_landmarker.task");
                Assert.IsNull(FaceCamera.MissingFile(bin, true, true));
            }
            finally { System.IO.Directory.Delete(bin, true); }
        }

        static IEnumerator Wait(Func<bool> condition)
        {
            var end = Time.realtimeSinceStartup + 4;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
            Assert.True(condition());
        }

        [UnityTest]
        public IEnumerator NativeLaneRecoversAfterFactoryFailure()
        {
            using var failed = new FaceWorker(() => throw new InvalidOperationException(), true);
            yield return Wait(() => failed.Exited);
            StringAssert.Contains(nameof(InvalidOperationException), failed.Error);
            var engine = new Engine { Allow = true };
            using var retry = new FaceWorker(() => engine, true);
            yield return Wait(() => retry.Ready);
            retry.Dispose();
            yield return Wait(() => retry.Exited);
            Assert.True(engine.Closed);
            Assert.IsNull(retry.Error);
        }

        [UnityTest]
        public IEnumerator NativeLaneReusesThreadAndSkipsCancelledSession()
        {
            var old = new Engine();
            var next = new Engine { Allow = true };
            Thread first = null, second = null;
            int cancelledOpens = 0;
            using var current = new FaceWorker(() => { first = Thread.CurrentThread; return old; }, true);
            var pixels = new Color32[1];
            current.Submit(ref pixels, 1, 1, 0, false, 0);
            yield return Wait(() => old.Started);
            using var cancelled = new FaceWorker(() =>
            {
                Interlocked.Increment(ref cancelledOpens);
                return new Engine();
            }, true);
            cancelled.Dispose();
            Assert.True(cancelled.Exited);
            bool previousClosed = false;
            using var replacement = new FaceWorker(() =>
            {
                previousClosed = old.Closed;
                second = Thread.CurrentThread;
                return next;
            }, true);
            pixels = new Color32[1];
            pixels[0].r = 123;
            replacement.Submit(ref pixels, 1, 1, 0, false, 1);
            current.Dispose();
            old.Allow = true;
            var output = new float[FaceMotion.Size];
            bool received = false;
            yield return Wait(() => received || (received = replacement.Poll(output, out _, out _, out _)));
            Assert.True(previousClosed && current.Exited);
            Assert.AreSame(first, second);
            Assert.Zero(cancelledOpens);
            Assert.AreEqual(123 / 255f, output[1]);
            Assert.False(current.Poll(output, out _, out _, out _));
            replacement.Dispose();
            yield return Wait(() => replacement.Exited);
            Assert.True(next.Closed);
            Assert.Zero(next.LastPixels[0]);
            Assert.Zero(next.LastValues[1]);
        }

        [UnityTest]
        public IEnumerator LatestPendingFrameWinsAndDisposalRejectsLateResults()
        {
            var engine = new Engine();
            using var worker = new FaceWorker(() => engine);
            var pixels = new Color32[1];
            worker.Submit(ref pixels, 1, 1, 0, false, 0);
            yield return Wait(() => engine.Started);
            for (int i = 1; i <= 10; i++)
            {
                pixels ??= new Color32[1];
                pixels[0].r = (byte)i;
                worker.Submit(ref pixels, 1, 1, 0, false, i / 30d);
            }
            Assert.AreEqual(9, worker.Dropped);
            engine.Allow = true;
            long id = 0;
            var values = new float[FaceMotion.Size];
            yield return Wait(() =>
            {
                if (id != 11) worker.Poll(values, out id, out _, out _);
                return id == 11;
            });
            Assert.AreEqual(10 / 255f, values[1]);
            worker.Dispose();
            yield return Wait(() => worker.Exited);
            Assert.True(engine.Closed);
            Assert.False(worker.Poll(values, out _, out _, out _));
        }

        [UnityTest]
        public IEnumerator CheekFeaturesTravelWithFrameAndClearWhenProviderOmitsThem()
        {
            var engine = new Engine { Allow = true, EmitCheeks = true };
            using var worker = new FaceWorker(() => engine);
            var values = new float[FaceGeometry.SampleSize];
            for (int pass = 0; pass < 2; pass++)
            {
                var pixels = new Color32[1];
                engine.EmitCheeks = pass == 0;
                worker.Submit(ref pixels, 1, 1, 0, false, pass);
                bool received = false;
                yield return Wait(() => received || (received = worker.Poll(values, out _, out _, out bool valid) && valid));
                for (int i = 0; i < FaceGeometry.Features; i++)
                    Assert.AreEqual(pass == 0 ? .01f * (i + 1) : 0, values[FaceMotion.Size + i], .00001f);
            }
            worker.Dispose();
            yield return Wait(() => worker.Exited);
        }

        [UnityTest]
        public IEnumerator SlowDeviceOpenAndDelayedFirstFrameUseSeparateDeadline()
        {
            using var camera = new FaceCamera();
            var buffer = new float[FaceMotion.Size];
            var feed = new Feed { Silent = true };
            var engine = new Engine { Allow = true };
            camera.Start(() => feed, () => engine, 0);
            // Simulate Play() blocking for longer than both timeout windows.
            camera.Tick(20, buffer, out _, out _, out _);
            Assert.True(camera.Active);
            Assert.AreEqual(0, camera.WaitSeconds);
            camera.Tick(27, buffer, out _, out _, out _);
            Assert.True(camera.Active);
            Assert.AreEqual(0, camera.Frames);
            feed.Silent = false;
            camera.Tick(28, buffer, out _, out _, out _);
            Assert.AreEqual(28, camera.FirstFrameSeconds);
            Assert.AreEqual(1, camera.Frames);
            feed.Silent = true;
            camera.Tick(31.9, buffer, out _, out _, out _);
            Assert.True(camera.Active);
            camera.Tick(32, buffer, out _, out _, out _);
            Assert.False(camera.Active);
            Assert.True(feed.Closed);
            StringAssert.Contains("stalled", camera.InputStatus);
            yield return Wait(() => engine.Closed);
        }

        [UnityTest]
        public IEnumerator MissingFirstFrameReleasesDeviceAndAllowsManualRetry()
        {
            using var camera = new FaceCamera();
            var buffer = new float[FaceMotion.Size];
            var feed = new Feed { Silent = true };
            var engine = new Engine { Allow = true };
            camera.Start(() => feed, () => engine, 0);
            camera.Tick(3, buffer, out _, out _, out _);
            camera.Tick(3 + FaceCamera.FirstFrameTimeout, buffer, out _, out _, out _);
            Assert.True(feed.Closed);
            Assert.False(camera.Active);
            StringAssert.Contains("No first frame", camera.InputStatus);
            yield return Wait(() => engine.Closed);
            var retry = new Feed();
            var next = new Engine { Allow = true };
            camera.Start(() => retry, () => next, 30);
            camera.Tick(30.1, buffer, out _, out _, out _);
            Assert.True(camera.Active);
            Assert.AreEqual(1, camera.Frames);
            StringAssert.Contains("First frame in", camera.InputStatus);
            camera.Stop();
            Assert.True(retry.Closed);
            yield return Wait(() => next.Closed);
        }

        [UnityTest]
        public IEnumerator TenStartsStopAndDisconnectWithoutHardware()
        {
            using var camera = new FaceCamera();
            var buffer = new float[FaceMotion.Size];
            Assert.False(camera.Active);
            for (int i = 0; i < 10; i++)
            {
                var feed = new Feed();
                var engine = new Engine { Allow = true };
                camera.Start(() => feed, () => engine, 0);
                Assert.True(camera.Active);
                camera.Tick(.1, buffer, out _, out _, out _);
                if (i % 2 == 0)
                {
                    feed.Silent = true;
                    camera.Tick(5, buffer, out _, out _, out _);
                }
                else camera.Stop("Paused");
                Assert.True(feed.Closed);
                Assert.False(camera.Active);
                yield return Wait(() => engine.Closed);
            }
        }
    }
}
