using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Studio
{
    public interface IClock { double Now { get; } }

    public sealed class LiveClock : IClock
    {
        readonly Stopwatch timer = Stopwatch.StartNew();
        public double Now => timer.Elapsed.TotalSeconds;
    }

    public sealed class FixedClock : IClock
    {
        public double Now { get; private set; }
        public void Advance(double seconds)
        {
            if (!(seconds >= 0) || double.IsInfinity(Now + seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            Now += seconds;
        }
    }

    public readonly struct Sample
    {
        public readonly long Sequence;
        public readonly double Time;
        public readonly float? Left;
        public Sample(long sequence, double time, float? left)
        {
            Sequence = sequence;
            Time = time;
            Left = left;
        }
    }

    public interface ISource { bool Read(double elapsed, out Sample sample); }

    public sealed class Synthetic : ISource
    {
        static readonly float[] Values = { 0, .5f, 1, 0 };
        int index;
        public bool Read(double elapsed, out Sample sample)
        {
            sample = default;
            if (index == Values.Length || elapsed < index * .125) return false;
            sample = new Sample(index, index * .125, Values[index]);
            index++;
            return true;
        }
    }

    public sealed class Replay : ISource
    {
        readonly Sample[] data;
        int index;
        public Replay(IEnumerable<Sample> samples) => data = new List<Sample>(samples).ToArray();
        public bool Read(double elapsed, out Sample sample)
        {
            sample = default;
            if (index == data.Length || (!double.IsInfinity(data[index].Time) && data[index].Time > elapsed)) return false;
            sample = data[index++];
            return true;
        }
    }

    // Independent watermark per provider channel, relative to its session start.
    public sealed class SampleOrder
    {
        long sequence = -1;
        double time = -1;
        public double Time => time;
        public bool Advance(Sample sample, double received)
        {
            if (sequence >= sample.Sequence || !(sample.Time >= 0 && sample.Time > time &&
                sample.Time <= received && !double.IsInfinity(received))) return false;
            sequence = sample.Sequence;
            time = sample.Time;
            return true;
        }
    }

    // Main thread. Callbacks carry the generation captured at dispatch.
    public sealed class Tracking
    {
        readonly IClock clock;
        readonly List<Sample> memory = new List<Sample>();
        ISource source;
        static long nextGeneration;
        long generation;
        double start;
        SampleOrder order;
        public float Left { get; private set; } = .3f;
        public IReadOnlyList<Sample> Memory => memory;
        public Tracking(IClock clock) => this.clock = clock;

        public long Start(ISource next)
        {
            Stop();
            source = next ?? throw new ArgumentNullException(nameof(next));
            start = clock.Now;
            order = new SampleOrder();
            memory.Clear();
            return generation;
        }

        public void Stop()
        {
            generation = System.Threading.Interlocked.Increment(ref nextGeneration);
            source = null;
            Left = .3f;
        }

        public void Tick()
        {
            double elapsed = clock.Now - start;
            while (source != null && source.Read(elapsed, out var sample))
                Accept(generation, sample);
            if (source == null || elapsed - order.Time > .25) Left = .3f;
        }

        public bool Accept(long session, Sample sample)
        {
            double received = clock.Now - start;
            if (source == null || session != generation || !order.Advance(sample, received)) return false;
            double age = received - sample.Time;
            memory.Add(sample);
            float value = sample.Left ?? float.NaN;
            bool valid = age <= .25 && value >= 0 && value <= 1;
            Left = valid ? Eye.Close(.3f, value) : .3f;
            return valid;
        }
    }

    public static class Orientation
    {
        // Inverse of crop, clockwise rotation and horizontal reflection (Y up).
        public static (float x, float y) Restore(float x, float y, bool mirror, bool rotated,
            float originX, float originY, float width, float height)
        {
            if (mirror) x = 1 - x;
            if (rotated) (x, y) = (1 - y, x);
            return (originX + width * x, originY + height * y);
        }
    }
}
