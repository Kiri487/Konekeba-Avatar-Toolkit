using System;

namespace Studio
{
    // Estimates the current vowel from the spectral envelope (mel cepstrum) every 10 ms.
    // Filters are defined in Hz, so a profile stays valid when the sample rate changes.
    public sealed class VowelTracker
    {
        public const int Features = 8, MinRate = 12000;
        const int Bands = 24;
        const float Low = 100, High = 6000, Smoothing = .25f, Width = 400;

        VowelProfile profile;
        VowelSet set = VowelSet.Mandarin;
        float[] probability, weights;
        float familiar;
        bool fresh = true;

        public VowelSet Set => set;
        public VowelProfile Profile => profile;
        public VowelCapture Capture { get; private set; }
        // Most likely vowel, or -1 without a profile or a familiar sound.
        public int Current { get; private set; } = -1;
        public VowelShape Shape { get; private set; } = VowelShape.Open;

        int rate, size, hop, head, count, filled;
        float[] ring, window, re, im;
        (int first, float[] weights)[] bank;
        readonly float[] bands = new float[Bands], feature = new float[Features];

        public void Use(VowelProfile value) => Use(set, value);

        // Switching language ends a capture that belongs to the previous one.
        public void Use(VowelSet language, VowelProfile value)
        {
            if (value != null && !value.Valid(language)) throw new ArgumentException();
            if (language != set) Capture = null;
            set = language;
            profile = value;
            probability = new float[set.Count];
            weights = new float[set.Count];
            fresh = true;
            Current = -1;
            Shape = VowelShape.Open;
        }

        public void StartCapture() => Capture = new VowelCapture(set);
        public void EndCapture() => Capture = null;

        public void Reset()
        {
            rate = 0;
            fresh = true;
            Current = -1;
            Shape = profile == null ? VowelShape.Open : VowelShape.Neutral;
            Capture = null;
            if (ring != null) Array.Clear(ring, 0, ring.Length);
        }

        void Configure(int sampleRate)
        {
            rate = sampleRate;
            hop = rate / 100;
            int length = rate * 32 / 1000;
            for (size = 512; size < length; size *= 2) { }
            ring = new float[length];
            window = new float[length];
            for (int i = 0; i < length; i++)
                window[i] = (float)(.5 - .5 * Math.Cos(2 * Math.PI * (i + .5) / length));
            re = new float[size];
            im = new float[size];
            head = count = filled = 0;
            double Mel(double hz) => 1127 * Math.Log(1 + hz / 700);
            double Hz(double mel) => 700 * (Math.Exp(mel / 1127) - 1);
            double low = Mel(Low), step = (Mel(High) - low) / (Bands + 1), bin = (double)rate / size;
            bank = new (int, float[])[Bands];
            for (int b = 0; b < Bands; b++)
            {
                double mid = Hz(low + (b + 1) * step);
                // Wide enough to span neighbouring harmonics, so pitch does not look like a vowel change.
                double from = Math.Max(0, Math.Min(Hz(low + b * step), mid - Width));
                double to = Math.Max(Hz(low + (b + 2) * step), mid + Width);
                int first = (int)Math.Ceiling(from / bin), last = Math.Min(size / 2, (int)(to / bin));
                var w = new float[Math.Max(1, last - first + 1)];
                float sum = 0;
                for (int i = 0; i < w.Length; i++)
                {
                    double f = (first + i) * bin;
                    sum += w[i] = (float)Math.Max(1e-6, Math.Min((f - from) / (mid - from), (to - f) / (to - mid)));
                }
                for (int i = 0; i < w.Length; i++) w[i] /= sum;
                bank[b] = (first, w);
            }
        }

        // Same buffer as the meter, which has already validated it.
        public void Push(float[] data, int length, int channels, int sampleRate, bool speaking)
        {
            if (sampleRate < MinRate) return;
            if (sampleRate != rate) Configure(sampleRate);
            for (int i = 0; i + channels <= length; i += channels)
            {
                float mono = 0;
                for (int c = 0; c < channels; c++)
                {
                    float v = data[i + c];
                    if (v >= -1 && v <= 1) mono += v;
                    else if (v > 1) mono += 1;
                    else if (v < -1) mono -= 1;
                }
                ring[head] = mono / channels;
                head = (head + 1) % ring.Length;
                if (filled < ring.Length) filled++;
                if (++count < hop) continue;
                count = 0;
                if (filled == ring.Length) Hop(speaking);
            }
        }

        void Hop(bool speaking)
        {
            if (!speaking)
            {
                Capture?.Add(null);
                fresh = true;
                Current = -1;
                return;
            }
            if (profile == null && Capture == null) return;
            Analyse();
            Capture?.Add(feature);
            if (profile == null) return;
            float match = profile.Classify(feature, probability);
            float blend = fresh ? 1 : Smoothing;
            fresh = false;
            familiar += blend * (match - familiar);
            int best = 0;
            var shape = new VowelShape();
            for (int v = 0; v < weights.Length; v++)
            {
                weights[v] += blend * (probability[v] - weights[v]);
                if (weights[v] > weights[best]) best = v;
                shape.Add(set.Shapes[v], weights[v] * familiar);
            }
            shape.Add(VowelShape.Neutral, 1 - familiar);
            Shape = shape;
            Current = familiar > .3f ? best : -1;
        }

        void Analyse()
        {
            Array.Clear(re, 0, size);
            Array.Clear(im, 0, size);
            for (int i = 0; i < ring.Length; i++) re[i] = ring[(head + i) % ring.Length] * window[i];
            Transform(re, im);
            float peak = 0;
            for (int b = 0; b < Bands; b++)
            {
                var (first, w) = bank[b];
                float sum = 0;
                for (int i = 0; i < w.Length; i++)
                {
                    int k = first + i;
                    sum += w[i] * (re[k] * re[k] + im[k] * im[k]);
                }
                bands[b] = sum;
                peak = Math.Max(peak, sum);
            }
            // Ignore detail more than 50 dB below the peak. It is mostly room noise.
            float floor = peak * 1e-5f + 1e-20f;
            for (int b = 0; b < Bands; b++) bands[b] = (float)Math.Log(bands[b] + floor);
            // The zeroth coefficient is loudness and is left out on purpose.
            for (int c = 0; c < Features; c++)
            {
                double sum = 0;
                for (int b = 0; b < Bands; b++) sum += bands[b] * Math.Cos(Math.PI * (c + 1) * (b + .5) / Bands);
                feature[c] = (float)(sum * 2 / Bands);
            }
        }

        // In-place radix-2 FFT. Length must be a power of two.
        static void Transform(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) (re[i], re[j]) = (re[j], re[i]);
            }
            for (int half = 1; half < n; half *= 2)
            {
                double angle = -Math.PI / half;
                for (int k = 0; k < half; k++)
                {
                    float c = (float)Math.Cos(angle * k), s = (float)Math.Sin(angle * k);
                    for (int i = k; i < n; i += 2 * half)
                    {
                        int j = i + half;
                        float x = re[j] * c - im[j] * s, y = re[j] * s + im[j] * c;
                        re[j] = re[i] - x;
                        im[j] = im[i] - y;
                        re[i] += x;
                        im[i] += y;
                    }
                }
            }
        }
    }
}
