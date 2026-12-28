using System;
using System.Collections.Generic;
using System.Linq;

namespace Studio
{
    // Statistics of one performer's held vowels. Contains no audio.
    [Serializable]
    public sealed class VowelProfile
    {
        [Serializable]
        public sealed class Template
        {
            public float[] mean, variance;
        }

        public string language, device;
        public Template[] vowels;
        [NonSerialized] float[] scale;

        public bool Valid(VowelSet set)
        {
            bool Good(float[] values, float min) => values?.Length == VowelTracker.Features &&
                values.All(v => v >= min && v <= 1e6f);
            return language == set.Id && device != null && device.Length <= 512 &&
                vowels?.Length == set.Count &&
                vowels.All(v => v != null && Good(v.mean, -1e6f) && Good(v.variance, 0));
        }

        // Shared weighting per feature. The spread between vowels keeps natural speech,
        // which varies more than held vowels, from being judged too strictly.
        void Prepare()
        {
            scale = new float[VowelTracker.Features];
            for (int i = 0; i < scale.Length; i++)
            {
                float center = vowels.Average(v => v.mean[i]);
                float between = vowels.Average(v => (v.mean[i] - center) * (v.mean[i] - center));
                scale[i] = 1 / (vowels.Average(v => v.variance[i]) + .15f * between + 1e-4f);
            }
        }

        // Fills one probability per vowel. Returns how familiar the sound is, 0..1.
        public float Classify(float[] feature, float[] result)
        {
            if (scale == null) Prepare();
            float nearest = float.MaxValue;
            for (int v = 0; v < vowels.Length; v++)
            {
                float sum = 0;
                for (int i = 0; i < scale.Length; i++)
                {
                    float d = feature[i] - vowels[v].mean[i];
                    sum += d * d * scale[i];
                }
                result[v] = sum / scale.Length;
                nearest = Math.Min(nearest, result[v]);
            }
            float total = 0;
            for (int v = 0; v < vowels.Length; v++)
                total += result[v] = (float)Math.Exp(-3 * (result[v] - nearest));
            for (int v = 0; v < vowels.Length; v++) result[v] /= total;
            return Math.Max(0, Math.Min(1, (20 - nearest) / 14));
        }
    }

    // Guided recording of one held vowel at a time. A pause separates the vowels.
    public sealed class VowelCapture
    {
        const int Lead = 15, Needed = 100;
        const float MinimumAccuracy = .75f;
        public readonly VowelSet Set;
        readonly List<float[]>[] frames;
        int lead;

        public int Index { get; private set; }
        public bool Paused { get; private set; } = true;
        public bool Done => Index == Set.Count;
        public float Progress => Done ? 1 : (float)frames[Index].Count / Needed;

        public VowelCapture(VowelSet set)
        {
            Set = set;
            frames = Enumerable.Range(0, set.Count).Select(_ => new List<float[]>()).ToArray();
        }

        // Called for every analysed instant. A null feature means silence.
        public void Add(float[] feature)
        {
            if (Done) return;
            if (feature == null)
            {
                Paused = false;
                lead = 0;
                return;
            }
            // Skip the onset, where the mouth is still moving.
            if (Paused || ++lead <= Lead) return;
            frames[Index].Add((float[])feature.Clone());
            if (frames[Index].Count < Needed) return;
            Index++;
            Paused = true;
            lead = 0;
        }

        // Null when two vowels cannot be told apart. "a" and "b" name the pair.
        public VowelProfile Build(string device, out int a, out int b)
        {
            a = b = -1;
            if (!Done) throw new InvalidOperationException();
            var profile = new VowelProfile
            {
                language = Set.Id, device = device ?? "", vowels = frames.Select(Summarize).ToArray()
            };
            if (!profile.Valid(Set)) return null;
            var result = new float[Set.Count];
            float worst = MinimumAccuracy;
            for (int v = 0; v < Set.Count; v++)
            {
                var votes = new int[Set.Count];
                foreach (var frame in frames[v])
                {
                    profile.Classify(frame, result);
                    votes[Array.IndexOf(result, result.Max())]++;
                }
                float accuracy = (float)votes[v] / frames[v].Count;
                if (accuracy >= worst) continue;
                worst = accuracy;
                votes[v] = -1;
                a = v;
                b = Array.IndexOf(votes, votes.Max());
            }
            return a < 0 ? profile : null;
        }

        static VowelProfile.Template Summarize(List<float[]> list)
        {
            float[] Mean(List<float[]> set) => Enumerable.Range(0, VowelTracker.Features)
                .Select(i => set.Average(f => f[i])).ToArray();
            var mean = Mean(list);
            // Drop the least typical fifth, such as a wavering ending.
            var kept = list.OrderBy(f => f.Select((x, i) => (x - mean[i]) * (x - mean[i])).Sum())
                .Take(list.Count * 4 / 5).ToList();
            mean = Mean(kept);
            return new VowelProfile.Template
            {
                mean = mean,
                variance = mean.Select((m, i) => kept.Average(f => (f[i] - m) * (f[i] - m))).ToArray()
            };
        }
    }
}
