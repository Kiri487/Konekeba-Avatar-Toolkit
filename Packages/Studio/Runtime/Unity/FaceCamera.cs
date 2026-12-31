using System;
using System.Threading;
using UnityEngine;

namespace Studio.Validation
{
    public interface ICameraFeed : IDisposable
    {
        int Rotation { get; }
        bool Flip { get; }
        bool Read(ref Color32[] pixels, out int width, out int height);
    }

    // Why the camera is off, when it was not the camera.
    public enum TrackerFault { None, Missing, Stopped }

    public sealed partial class FaceCamera : IDisposable
    {
        public const int FirstFrameTimeout = 15;
        public const int StallTimeout = 4;
        // Three readers packing, three pending and one capture. Pixel arrays are lazy.
        readonly FaceWorker.Frame[] pool = new FaceWorker.Frame[7];
        bool nativeWorkers;
        long milliseconds = -1;

        public int CaptureDrops { get; private set; }
        public float Aspect { get; private set; } = 4f / 3;
        public int FaceLimit;
        public TrackerStats FaceStats { get; private set; } = new TrackerStats();

        ICameraFeed camera;
        FaceWorker worker;
        Color32[] pixels;
        double requestedAt, firstPoll, lastFrame, window;
        int count, reportedWidth, reportedHeight;
        public int Frames { get; private set; }
        public double WaitSeconds { get; private set; }
        public double FirstFrameSeconds { get; private set; }
        public string InputStatus { get; private set; } = "";
        public bool Active => camera != null;
        public string Status { get; private set; } = "Camera off";
        public TrackerFault Fault { get; private set; }
        public bool Blocked => BlockedProgramException.Named(Status) || BlockedProgramException.Named(PoseStats.Error) ||
            BlockedProgramException.Named(HandStats.Error);
        public int Drops => worker?.Dropped ?? 0;
        public float Fps { get; private set; }
        public string Size { get; private set; } = "-";

        public void Start(Func<ICameraFeed> create, Func<IFaceEngine> engine, double now, bool native = false,
            Func<IFrameEngine> pose = null, Func<IFrameEngine> hand = null)
        {
            Stop();
            try
            {
                camera = create() ?? throw new InvalidOperationException("Missing camera feed");
                worker = new FaceWorker(engine, native);
                poseFactory = pose;
                handFactory = hand;
                nativeWorkers = native;
                if (PoseEnabled) EnablePose(true);
                if (HandsEnabled) EnableHands(true);
                requestedAt = now;
                firstPoll = -1;
                Status = "Waiting for camera";
            }
            catch (Exception e)
            {
                Stop("Start failed: " + e.GetType().Name);
                Debug.LogWarning("Camera not started: " + e);
            }
        }

        public bool Tick(double now, float[] buffer, out long sequence, out double time, out bool valid)
        {
            sequence = 0;
            time = 0;
            valid = false;
            if (!Active) return false;
            try
            {
                if (worker.Error != null) { Stop(worker.Error); Fault = TrackerFault.Stopped; return false; }
                // Device enumeration and Play() can block. Start the first-frame
                // deadline only when Unity can actually poll the texture.
                if (firstPoll < 0) firstPoll = window = now;
                if (camera.Read(ref pixels, out var w, out var h))
                {
                    if (Frames == 0)
                    {
                        FirstFrameSeconds = now - requestedAt;
                        InputStatus = $"First frame in {FirstFrameSeconds:F2}s";
                        window = now;
                    }
                    if (count == 0 && (reportedWidth != w || reportedHeight != h))
                    {
                        Size = w + "x" + h;
                        reportedWidth = w;
                        reportedHeight = h;
                    }
                    Frames++;
                    count++;
                    lastFrame = now;
                    Dispatch(w, h, now);
                }
                if (Frames == 0)
                {
                    WaitSeconds = now - firstPoll;
                    if (WaitSeconds >= FirstFrameTimeout)
                    {
                        string detail = $"No first frame ({w}x{h}). Try device defaults or 640x480 / 30.";
                        Stop("Camera start timed out");
                        InputStatus = detail;
                    }
                    return false;
                }
                if (now - lastFrame >= StallTimeout)
                {
                    string detail = $"Stream stalled after {Frames} frames at {Size}.";
                    Stop("No frames - reconnect");
                    InputStatus = detail;
                    return false;
                }
                if (now - window >= 1)
                {
                    Fps = (float)(count / (now - window));
                    count = 0;
                    window = now;
                }
                Status = worker.Ready ? "Camera ON" : "Camera ON - loading tracker";
                PollPose(now);
                bool updated = FaceStats.Poll(worker, now, buffer, out sequence, out time, out valid);
                if (handWorker != null)
                    PollHands(now);
                return updated;
            }
            catch (Exception ex)
            {
                Stop("Camera fault: " + ex.GetType().Name);
                Debug.LogWarning("Camera stopped: " + ex);
                return false;
            }
        }

        // A blocked main thread is not a stalled camera.
        public void Skip(double seconds)
        {
            if (firstPoll < 0) return;
            firstPoll += seconds;
            lastFrame += seconds;
            window += seconds;
        }

        void Dispatch(int w, int h, double now)
        {
            int rotation = camera.Rotation;
            if (w <= 0 || h <= 0 || pixels == null || (long)w*h != pixels.Length ||
                rotation % 90 != 0 || rotation < 0 || rotation > 270) throw new ArgumentException();
            Aspect = rotation % 180 == 0 ? (float)w/h : (float)h/w;
            milliseconds = Math.Max(milliseconds + 1, (long)(now * 1000));
            bool face = FaceStats.Due(now, FaceLimit);
            bool body = poseWorker != null && poseWorker.Error == null && PoseStats.Due(now, PoseLimit);
            bool hand = handWorker != null && handWorker.Error == null && HandStats.Due(now, HandLimit);
            if (!face && !body && !hand) return;
            for (int i = 0; i < pool.Length; i++)
            {
                var frame = pool[i] ??= new FaceWorker.Frame();
                if (Volatile.Read(ref frame.Readers) != 0) continue;
                (frame.Pixels, pixels) = (pixels, frame.Pixels);
                frame.Width = w;
                frame.Height = h;
                frame.Rotation = rotation;
                frame.Flip = camera.Flip;
                frame.Id = Frames;
                frame.Time = now;
                frame.Milliseconds = milliseconds;
                if (face) worker.Submit(frame);
                if (body) poseWorker.Submit(frame);
                if (hand) handWorker.Submit(frame);
                return;
            }
            CaptureDrops++;
        }

        static void ReleaseWorker(ref FaceWorker lane)
        {
            var previous = lane;
            lane = null;
            previous?.Dispose();
        }

        public void Stop(string status = "Camera off")
        {
            StopPose();
            StopHands();
            handFactory = null;
            poseFactory = null;
            FaceStats = new TrackerStats();
            CaptureDrops = 0;
            milliseconds = -1;
            Array.Clear(pool, 0, pool.Length);
            ReleaseWorker(ref worker);
            pixels = null;
            Status = status;
            Fault = TrackerFault.None;
            var previous = camera;
            camera = null;
            count = 0;
            Frames = 0;
            WaitSeconds = FirstFrameSeconds = 0;
            InputStatus = "";
            reportedWidth = reportedHeight = 0;
            Size = "-";
            Fps = 0;
            try { previous?.Dispose(); }
            catch (Exception) { Status = "Camera release error"; }
        }
        public void Dispose() => Stop();
    }
}
