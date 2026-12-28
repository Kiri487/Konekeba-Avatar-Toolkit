using System;

namespace Studio.Validation
{
    public sealed class TrackerStats
    {
        double start = -1, next, stamp;
        int previous, previousLimit;
        bool found;
        public int Skipped { get; private set; }
        public int Dropped { get; private set; }
        public double Fps { get; private set; }
        public double DelayMs { get; private set; }
        public float InferenceMs { get; private set; }
        public long Sequence { get; private set; }
        public string Error { get; private set; }
        public bool Ready { get; private set; }
        public bool Tracking(double now) => Error == null && found && now >= stamp && now - stamp <= BodyPose.Lifetime;

        internal bool Due(double now, int limit)
        {
            if (limit != previousLimit)
            {
                previousLimit = limit;
                next = now;
            }
            if (limit <= 0) return true;
            double step = 1d / limit;
            if (now + .000001 < next) { Skipped++; return false; }
            next = (now - next >= step ? now : next) + step;
            return true;
        }

        internal bool Poll(FaceWorker worker, double now, float[] data, out long id, out double time, out bool valid)
        {
            Error = worker.Error;
            Ready = worker.Ready;
            Dropped = worker.Dropped;
            if (start < 0) start = now;
            if (now - start >= 1)
            {
                int count = worker.Total;
                Fps = (count - previous) / (now - start);
                start = now;
                previous = count;
            }
            if (!worker.Poll(data, out id, out time, out valid, out float ms)) return false;
            stamp = time;
            found = valid;
            Sequence = id;
            DelayMs = (now - stamp) * 1000;
            InferenceMs = ms;
            return true;
        }
    }
}
