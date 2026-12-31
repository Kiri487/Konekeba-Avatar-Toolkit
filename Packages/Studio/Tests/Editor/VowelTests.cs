using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using C = Studio.FaceChannel;

namespace Studio.Validation.Tests
{
    public sealed class VowelTests
    {
        static readonly VowelSet Set = VowelSet.Mandarin;
        // Approximate adult formants, in set order. Synthetic, not recorded from anyone.
        static readonly float[][] Formants =
        {
            new[] { 850f, 1300, 2800 }, new[] { 520f, 850, 2700 }, new[] { 480f, 1250, 2600 },
            new[] { 600f, 2000, 2800 }, new[] { 290f, 2400, 3200 }, new[] { 330f, 700, 2500 },
            new[] { 290f, 2000, 2450 }
        };
        static readonly float[][] Japanese =
        {
            new[] { 800f, 1300, 2800 }, new[] { 300f, 2400, 3200 }, new[] { 350f, 1350, 2500 },
            new[] { 500f, 2000, 2700 }, new[] { 480f, 850, 2700 }
        };
        static readonly float[][] English =
        {
            new[] { 820f, 1200, 2700 }, new[] { 300f, 2500, 3200 }, new[] { 330f, 900, 2500 },
            new[] { 620f, 1950, 2800 }, new[] { 500f, 850, 2600 }, new[] { 640f, 1400, 2700 }
        };

        // Harmonic source with one resonance per formant.
        sealed class Speaker
        {
            public int Rate = 48000, Channels = 1;
            public float[][] Voice = Formants;
            public float Pitch = 200, Gain = .1f, Noise = .0005f, Stretch = 1;
            readonly System.Random random = new System.Random(7);
            long time;

            public float[] Say(int vowel, float seconds)
            {
                int n = (int)(Rate * seconds);
                var data = new float[n * Channels];
                int harmonics = vowel < 0 ? 0 : (int)(5500 / Pitch);
                var amplitude = new double[harmonics + 1];
                double power = 1e-9;
                for (int h = 1; h <= harmonics; h++)
                {
                    double f = h * Pitch, gain = 1;
                    foreach (float formant in Voice[vowel])
                    {
                        double center = formant * Stretch, width = 60 + center * .04;
                        gain *= center * center / Math.Sqrt(Math.Pow(center * center - f * f, 2) + Math.Pow(width * f, 2));
                    }
                    amplitude[h] = gain / h;
                    power += amplitude[h] * amplitude[h] / 2;
                }
                double scale = Gain / Math.Sqrt(power);
                for (int i = 0; i < n; i++, time++)
                {
                    double v = Noise * (random.NextDouble() * 2 - 1);
                    for (int h = 1; h <= harmonics; h++)
                        v += scale * amplitude[h] * Math.Sin(2 * Math.PI * h * Pitch * time / Rate + h * h);
                    for (int c = 0; c < Channels; c++) data[i * Channels + c] = (float)v;
                }
                return data;
            }
        }

        static void Hear(VowelTracker tracker, VoiceMeter meter, Speaker speaker, int vowel, float seconds)
        {
            var data = speaker.Say(vowel, seconds);
            var part = new float[256 * speaker.Channels];
            for (int i = 0; i + part.Length <= data.Length; i += part.Length)
            {
                Array.Copy(data, i, part, 0, part.Length);
                meter.Push(part, part.Length, speaker.Channels, speaker.Rate);
                tracker.Push(part, part.Length, speaker.Channels, speaker.Rate, meter.Speaking);
            }
        }

        static VowelCapture Record(VowelTracker tracker, Func<int, int> say = null, float[][] voice = null)
        {
            var meter = new VoiceMeter();
            var speaker = new Speaker { Voice = voice ?? Formants };
            tracker.StartCapture();
            Hear(tracker, meter, speaker, -1, .3f);
            for (int v = 0; v < tracker.Set.Count; v++)
            {
                Assert.AreEqual(v, tracker.Capture.Index);
                Hear(tracker, meter, speaker, say?.Invoke(v) ?? v, 1.5f);
                Hear(tracker, meter, speaker, -1, .4f);
            }
            return tracker.Capture;
        }

        static VowelProfile profile;

        static VowelTracker Calibrated()
        {
            var tracker = new VowelTracker();
            profile ??= Record(tracker).Build("fake", out _, out _);
            Assert.NotNull(profile);
            tracker.EndCapture();
            tracker.Use(profile);
            return tracker;
        }

        [TestCase(48000, 1, 200, .1f, 1)]
        [TestCase(44100, 2, 230, .03f, 1)]
        [TestCase(16000, 1, 170, .2f, 1.03f)]
        [TestCase(48000, 1, 110, .1f, 1)]
        [TestCase(48000, 1, 300, .1f, 1)]
        public void RecognisesEveryVowelAcrossRatePitchAndLoudness(int rate, int channels, float pitch, float gain, float stretch)
        {
            var tracker = Calibrated();
            for (int v = 0; v < Set.Count; v++)
            {
                var speaker = new Speaker { Rate = rate, Channels = channels, Pitch = pitch, Gain = gain, Stretch = stretch };
                Hear(tracker, new VoiceMeter(), speaker, v, .4f);
                Assert.AreEqual(v, tracker.Current, Set.Symbols[v]);
            }
        }

        [Test]
        public void EachLanguageKeepsItsOwnCalibration()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioVowels-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var tracker = Calibrated();
                Assert.True(store.SaveVowels(Set, profile));
                foreach (var (set, voice) in new[] { (VowelSet.Japanese, Japanese), (VowelSet.English, English) })
                {
                    tracker.StartCapture();
                    Assert.IsNull(store.LoadVowels(set));
                    tracker.Use(set, null);
                    Assert.IsNull(tracker.Capture);
                    Assert.AreEqual(VowelShape.Open, tracker.Shape);
                    var made = Record(tracker, voice: voice).Build("fake", out int a, out int b);
                    Assert.NotNull(made, $"{set.Id} {a} {b}");
                    Assert.True(store.SaveVowels(set, made));
                    Assert.Throws<ArgumentException>(() => tracker.Use(Set, made));
                    tracker.Use(set, store.LoadVowels(set));
                    foreach (float pitch in new[] { 140f, 200, 260 })
                        for (int v = 0; v < set.Count; v++)
                        {
                            Hear(tracker, new VoiceMeter(), new Speaker { Voice = voice, Pitch = pitch }, v, .4f);
                            Assert.AreEqual(v, tracker.Current, $"{set.Symbols[v]} {pitch}");
                        }
                }
                CollectionAssert.AreEqual(profile.vowels[0].mean, store.LoadVowels(Set).vowels[0].mean);
                Assert.AreSame(Set, VowelSet.Find("future"));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void ShapeFollowsAVowelChangeWithinAnEighthOfASecond()
        {
            var tracker = Calibrated();
            var meter = new VoiceMeter();
            var speaker = new Speaker();
            Hear(tracker, meter, speaker, 0, .4f);
            Assert.Greater(tracker.Shape.Jaw, .8f);
            Hear(tracker, meter, speaker, 5, .125f);
            Assert.Greater(tracker.Shape.Pucker, .6f);
            Assert.Less(tracker.Shape.Jaw, .4f);
            Hear(tracker, meter, speaker, -1, .4f);
            Assert.AreEqual(-1, tracker.Current);
            // Hiss is speech for the meter, but must not look like a vowel.
            speaker.Noise = .2f;
            Hear(tracker, meter, speaker, -1, .4f);
            Assert.True(meter.Speaking);
            Assert.AreEqual(-1, tracker.Current);
            Assert.AreEqual(VowelShape.Neutral.Jaw, tracker.Shape.Jaw, .05f);
        }

        [Test]
        public void CaptureNeedsPausesAndRejectsRepeatedVowels()
        {
            var tracker = new VowelTracker();
            tracker.StartCapture();
            var meter = new VoiceMeter();
            var speaker = new Speaker();
            // Speech already in progress is not taken as the first vowel.
            meter.Push(speaker.Say(0, .2f), 9600, 1, 48000);
            Hear(tracker, meter, speaker, 0, 1);
            Assert.Zero(tracker.Capture.Progress);
            Hear(tracker, meter, speaker, -1, .4f);
            Hear(tracker, meter, speaker, 0, 4);
            Assert.AreEqual(1, tracker.Capture.Index);
            Assert.Throws<InvalidOperationException>(() => tracker.Capture.Build("fake", out _, out _));

            var repeated = Record(new VowelTracker(), v => v == 6 ? 4 : v);
            Assert.True(repeated.Done);
            Assert.IsNull(repeated.Build("fake", out int a, out int b));
            CollectionAssert.AreEquivalent(new[] { 4, 6 }, new[] { a, b });
        }

        [Test]
        public void ResetEndsCaptureAndSilenceIsSafe()
        {
            var tracker = Calibrated();
            tracker.StartCapture();
            tracker.Reset();
            Assert.IsNull(tracker.Capture);
            Assert.NotNull(tracker.Profile);
            tracker.Push(new float[9600], 9600, 1, 48000, true);
            tracker.Push(new[] { float.NaN, float.PositiveInfinity, 9, -9 }, 4, 1, 48000, true);
            tracker.Push(new float[9600], 9600, 1, 48000, true);
            Assert.False(float.IsNaN(tracker.Shape.Jaw + tracker.Shape.Pucker + tracker.Shape.Stretch));
            // Too narrow for vowels. Opening by loudness still works.
            tracker.Push(new float[800], 800, 1, 8000, true);
        }

        [Test]
        public void ProfileSurvivesStorageAndRejectsDamage()
        {
            Calibrated();
            string dir = Path.Combine(Path.GetTempPath(), "StudioVowels-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                Assert.IsNull(store.LoadVowels(Set));
                Assert.True(store.SaveVowels(Set, profile));
                var loaded = store.LoadVowels(Set);
                Assert.AreEqual("fake", loaded.device);
                for (int v = 0; v < Set.Count; v++)
                    CollectionAssert.AreEqual(profile.vowels[v].mean, loaded.vowels[v].mean);
                loaded.vowels[2].mean[0] = float.NaN;
                Assert.False(store.SaveVowels(Set, loaded));
                loaded.vowels = new VowelProfile.Template[2];
                Assert.False(store.SaveVowels(Set, loaded));
                foreach (var file in Directory.GetFiles(dir)) File.WriteAllText(file, "{}");
                Assert.IsNull(store.LoadVowels(Set));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void MixerShapesLipsWithinModelLimits()
        {
            var face = new float[FaceMotion.Size];
            face[(int)C.MouthSmileLeft] = .7f;
            face[(int)C.MouthStretchLeft] = 1;
            var rules = new FaceProfile().rules;
            rules[(int)C.MouthPucker].limit = .5f;
            var mouth = new MouthMixer { Mode = MouthMode.Voice };
            var u = Set.Shapes[5];
            void Run(bool mic, int steps, float level = 1)
            {
                for (int i = 0; i < steps; i++) mouth.Tick(face, true, level, mic, 1, .02f, u, rules);
            }
            Run(true, 100);
            Assert.AreEqual(.5f, mouth.Output[(int)C.MouthPucker], .001f);
            Assert.AreEqual(u.Jaw, mouth.Output[(int)C.JawOpen], .001f);
            Assert.AreEqual(0, mouth.Output[(int)C.MouthStretchLeft], .001f);
            Assert.AreEqual(.7f, mouth.Output[(int)C.MouthSmileLeft]);
            mouth.Mode = MouthMode.Hybrid;
            Run(true, 100);
            Assert.AreEqual(1 - MouthMixer.DefaultMix, mouth.Output[(int)C.MouthStretchLeft], .01f);
            // Silence and a lost microphone both return to the camera.
            Run(true, 100, 0);
            CollectionAssert.AreEqual(face, mouth.Output);
            Run(true, 100);
            Run(false, 100, 0);
            CollectionAssert.AreEqual(face, mouth.Output);
        }

        [Test]
        public void AmountsOfTheVowelsAlsoCountForVoice()
        {
            float Heard(int vowel, C channel, float gain, bool hasE = false)
            {
                var rules = new FaceProfile().rules;
                rules[(int)channel].gain = gain;
                var mouth = new MouthMixer { Mode = MouthMode.Voice };
                for (int i = 0; i < 100; i++) mouth.Tick(new float[FaceMotion.Size], true, 1, true, 1, .02f, Set.Shapes[vowel], rules, hasE);
                return mouth.Output[(int)channel];
            }
            int Most(Func<VowelShape, float> of) => Enumerable.Range(0, Set.Count).OrderByDescending(v => of(Set.Shapes[v])).First();
            foreach (var (vowel, channel) in new[] { (Most(s => s.Jaw), C.JawOpen), (Most(s => s.Pucker), C.MouthPucker),
                (Most(s => s.Funnel), C.MouthFunnel), (Most(s => s.Stretch - s.Mid), C.MouthStretchLeft) })
            {
                float full = Heard(vowel, channel, 1);
                Assert.Greater(full, .2f, channel.ToString());
                Assert.Zero(Heard(vowel, channel, 0), channel.ToString());
                Assert.AreEqual(full / 2, Heard(vowel, channel, .5f), .001f, channel.ToString());
            }
            // An E with a shape of its own has its own amount, so that of I leaves it alone.
            int e = Most(s => s.Mid);
            Assert.Zero(Heard(e, C.MouthStretchLeft, 0));
            Assert.AreEqual(Set.Shapes[e].Mid, Heard(e, C.MouthStretchLeft, 0, true), .01f);
        }

        [Test]
        public void AnalysisIsFastEnough()
        {
            var tracker = Calibrated();
            var data = new Speaker().Say(0, 2);
            tracker.Push(data, data.Length, 1, 48000, true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            tracker.Push(data, data.Length, 1, 48000, true);
            double share = watch.Elapsed.TotalSeconds / 2;
            Debug.Log($"Vowel analysis uses {share:P2} of real time");
            Assert.Less(share, .1);
        }
    }
}
