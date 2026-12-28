using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Studio.Validation
{
    public interface IFaceEngine : IFrameEngine { }

    public interface IFrameEngine : IDisposable
    {
        bool Detect(byte[] rgb, int width, int height, long timeMs, float[] values);
    }

    // Optional provider measurement. End-to-end delay is measured separately.
    public interface IInferenceTiming
    {
        float InferenceMs { get; }
    }

    public sealed class FaceWorker : IDisposable
    {
        // Each native lane owns one blocking I/O thread for the lifetime of the domain.
        // Only sessions are queued. Frame buffers and engines never cross sessions.
        internal sealed class Channel
        {
            public readonly string Name;
            public readonly int ResultSize;
            readonly LinkedList<FaceWorker> waiting = new LinkedList<FaceWorker>();
            bool started;

            public Channel(string name, int resultSize)
            {
                Name = name;
                ResultSize = resultSize;
            }

            public void Schedule(FaceWorker worker)
            {
                lock (waiting)
                {
                    if (!started)
                    {
                        var thread = new Thread(Dispatch) { IsBackground = true, Name = "Studio " + Name.ToLowerInvariant() };
                        thread.Start();
                        started = true;
                    }
                    waiting.AddLast(worker);
                    Monitor.Pulse(waiting);
                }
            }

            public bool Cancel(FaceWorker worker)
            {
                lock (waiting) return waiting.Remove(worker);
            }

            FaceWorker Take()
            {
                lock (waiting)
                {
                    while (waiting.Count == 0) Monitor.Wait(waiting);
                    var session = waiting.First.Value;
                    waiting.RemoveFirst();
                    return session;
                }
            }

            void Dispatch()
            {
                while (true) Take().Run();
            }
        }

        static readonly Channel Face = new Channel("Face", FaceGeometry.SampleSize);
        readonly Channel channel;
        readonly bool native;

        internal sealed class Frame
        {
            public Color32[] Pixels;
            public int Width, Height, Rotation;
            public bool Flip;
            public long Id;
            public double Time;
            public long Milliseconds;
            public int Readers;

            public void Release() => Interlocked.Decrement(ref Readers);
        }

        readonly object gate = new object();
        volatile bool exited;
        Func<IFrameEngine> create;
        int total;
        float inference;
        public int Total { get { lock (gate) return total; } }
        Frame pending;
        Frame[] singleSource;
        bool queued, stopping, completed, found;
        long id, resultId, lastMs = -1;
        double resultTime;
        readonly float[] result;
        public volatile string Error;
        public volatile bool Ready;
        public int Dropped { get; private set; }
        public bool Exited => exited;

        public FaceWorker(Func<IFaceEngine> factory, bool native = false) : this(factory, native, Face) { }

        internal FaceWorker(Func<IFrameEngine> factory, bool native, Channel channel)
        {
            create = factory;
            this.native = native;
            this.channel = channel;
            result = new float[channel.ResultSize];
            if (native) channel.Schedule(this);
            // Independent test providers may overlap, including blocked and replacement sessions.
            else if (!ThreadPool.QueueUserWorkItem(_ => Run()))
                throw new InvalidOperationException("Could not schedule tracking worker");
        }

        // Exchange buffer ownership. Capture may immediately recycle the displaced buffer.
        public void Submit(ref Color32[] buffer, int width, int height, int rotation, bool flip, double time)
        {
            if (width <= 0 || height <= 0 || buffer == null || (long)width * height != buffer.Length ||
                rotation % 90 != 0 || rotation < 0 || rotation > 270) throw new ArgumentException();
            lock (gate)
            {
                if (stopping) return;
                singleSource ??= new[] { new Frame(), new Frame(), new Frame() };
                foreach (var frame in singleSource)
                {
                    if (Volatile.Read(ref frame.Readers) != 0) continue;
                    (frame.Pixels, buffer) = (buffer, frame.Pixels);
                    frame.Width = width;
                    frame.Height = height;
                    frame.Rotation = rotation;
                    frame.Flip = flip;
                    frame.Time = time;
                    frame.Milliseconds = lastMs = Math.Max(lastMs + 1, (long)(time * 1000));
                    frame.Id = ++id;
                    Submit(frame);
                    return;
                }
            }
        }

        // Shared frames stay immutable until every scheduled pack has finished.
        internal void Submit(Frame frame)
        {
            lock (gate)
            {
                if (stopping) return;
                if (queued)
                {
                    pending.Release();
                    Dropped++;
                }
                Interlocked.Increment(ref frame.Readers);
                pending = frame;
                queued = true;
                Monitor.Pulse(gate);
            }
        }

        public static void Pack(Color32[] pixels, int w, int h, int rotation, bool flip,
            ref byte[] rgb, out int width, out int height)
        {
            bool portrait = rotation == 90 || rotation == 270;
            float scale = Mathf.Min(1, 640f / Mathf.Max(w, h));
            int sw = Math.Max(1, (int)(w * scale)), sh = Math.Max(1, (int)(h * scale));
            width = portrait ? sh : sw;
            height = portrait ? sw : sh;
            if (rgb == null || rgb.Length != width * height * 3) rgb = new byte[width * height * 3];
            // Native-size upright frames only need row ordering and removal of alpha.
            if (rotation == 0 && sw == w && sh == h)
            {
                int dest = 0;
                for (int y = 0; y < h; y++)
                {
                    int src = (flip ? y : h - 1 - y) * w;
                    int end = src + w;
                    while (src < end)
                    {
                        var pixel = pixels[src++];
                        rgb[dest++] = pixel.r;
                        rgb[dest++] = pixel.g;
                        rgb[dest++] = pixel.b;
                    }
                }
                return;
            }
            for (int y = 0; y < sh; y++)
            {
                int row = y * h / sh;
                int start = (flip ? row : h - 1 - row) * w;
                for (int x = 0; x < sw; x++)
                {
                    var pixel = pixels[start + x * w / sw];
                    int dest = rotation == 90 ? x * sh + sh - 1 - y :
                        rotation == 180 ? (sh - y) * sw - 1 - x :
                        rotation == 270 ? (sw - 1 - x) * sh + y : y * sw + x;
                    int k = dest * 3;
                    rgb[k] = pixel.r;
                    rgb[k + 1] = pixel.g;
                    rgb[k + 2] = pixel.b;
                }
            }
        }

        // Only the running session owns scratch buffers and the inference engine.
        sealed class Session : IDisposable
        {
            IFrameEngine engine;
            public float[] Values { get; private set; }
            byte[] rgb;

            public Session(Func<IFrameEngine> factory, int size)
            {
                Values = new float[size];
                engine = factory();
            }

            public bool Detect(Frame frame, bool face, out float elapsed)
            {
                long stamp = frame.Milliseconds;
                int w, h;
                try
                {
                    Pack(frame.Pixels, frame.Width, frame.Height, frame.Rotation, frame.Flip,
                        ref rgb, out w, out h);
                }
                finally { frame.Release(); }
                if (face) Array.Clear(Values, FaceMotion.Size, FaceGeometry.Features);
                bool valid = engine.Detect(rgb, w, h, stamp, Values);
                elapsed = (engine as IInferenceTiming)?.InferenceMs ?? float.NaN;
                return valid;
            }

            public void Dispose()
            {
                var previous = engine;
                engine = null;
                try { previous?.Dispose(); }
                finally
                {
                    if (rgb != null) Array.Clear(rgb, 0, rgb.Length);
                    if (Values != null) Array.Clear(Values, 0, Values.Length);
                    rgb = null;
                    Values = null;
                }
            }
        }

        void Run()
        {
            try
            {
                if (native)
                {
                    lock (gate) if (stopping) return;
                }
                using var session = new Session(create, result.Length);
                Ready = true;
                while (true)
                {
                    Frame active;
                    lock (gate)
                    {
                        while (!queued && !stopping) Monitor.Wait(gate);
                        if (stopping) break;
                        active = pending;
                        pending = null;
                        queued = false;
                    }
                    long frameId = active.Id;
                    double frameTime = active.Time;
                    bool valid = session.Detect(active, channel == Face, out float elapsed);
                    active = null;
                    lock (gate)
                    {
                        if (stopping) return;
                        resultId = frameId;
                        resultTime = frameTime;
                        total++;
                        inference = elapsed;
                        found = valid;
                        if (valid) Array.Copy(session.Values, result, result.Length);
                        completed = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Error = (channel == Face ? "Face worker: " : channel.Name + ": ") + ex.GetType().Name;
                Debug.LogWarning(channel.Name + " tracking stopped: " + ex);
            }
            finally
            {
                lock (gate)
                {
                    stopping = true;
                    Ready = false;
                    ClearPending();
                    Finish();
                }
            }
        }

        // Under gate, after the engine closed or a queued session was cancelled.
        void Finish()
        {
            create = null;
            singleSource = null;
            Array.Clear(result, 0, result.Length);
            exited = true;
        }

        void ClearPending()
        {
            if (queued) pending.Release();
            queued = false;
            pending = null;
        }

        public bool Poll(float[] values, out long sequence, out double stamp, out bool valid) =>
            Poll(values, out sequence, out stamp, out valid, out _);

        internal bool Poll(float[] values, out long sequence, out double stamp, out bool valid, out float ms)
        {
            lock (gate)
            {
                ms = inference;
                sequence = resultId;
                stamp = resultTime;
                valid = found;
                if (!completed || stopping) return false;
                completed = false;
                if (valid) Array.Copy(result, values, Math.Min(values.Length, result.Length));
                return true;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                stopping = true;
                ClearPending();
                if (native && !exited && channel.Cancel(this)) Finish();
                Monitor.Pulse(gate);
            }
        }
    }
}
