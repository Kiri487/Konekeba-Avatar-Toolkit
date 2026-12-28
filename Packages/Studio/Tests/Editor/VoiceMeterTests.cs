using System;
using NUnit.Framework;

namespace Studio.Validation.Tests
{
    public sealed class VoiceMeterTests
    {
        static float[] Tone(double seconds, float amplitude, int rate = 48000, int channels = 1, float offset = 0,
            double hz = 200)
        {
            var data = new float[(int)(seconds * rate) * channels];
            for (int i = 0; i < data.Length; i++)
                data[i] = offset + amplitude * (float)Math.Sin(2 * Math.PI * hz * (i / channels) / rate);
            return data;
        }

        static void Push(VoiceMeter m, float[] data, int rate = 48000, int channels = 1) =>
            m.Push(data, data.Length, channels, rate);

        [TestCase(16000, 1)]
        [TestCase(44100, 2)]
        [TestCase(48000, 1)]
        public void ReportsToneLevelAtEveryFormat(int rate, int channels)
        {
            var m = new VoiceMeter();
            Push(m, Tone(1, .1f, rate, channels, hz: 1000), rate, channels);
            // A 0.1 peak sine is -23 dBFS RMS.
            Assert.AreEqual(-23, m.Decibels, .5f);
            Assert.True(m.Speaking && m.Signal);
            Assert.AreEqual(rate, m.Samples);
        }

        [Test]
        public void SilenceAndConstantOffsetNeverOpen()
        {
            var m = new VoiceMeter();
            Push(m, new float[48000]);
            Assert.False(m.Speaking || m.Signal);
            Assert.AreEqual(VoiceMeter.Floor, m.Decibels);
            Push(m, Tone(1, 0, offset: .2f));
            Assert.True(m.Signal);
            Assert.False(m.Speaking);
            Assert.Zero(m.Level);
        }

        [Test]
        public void GateIgnoresClicksBridgesGapsAndCloses()
        {
            var m = new VoiceMeter();
            Push(m, Tone(.01, .5f));
            Push(m, new float[4800]);
            Assert.False(m.Speaking);
            Push(m, Tone(.3, .1f));
            Assert.True(m.Speaking);
            float open = m.Level;
            Assert.Greater(open, .5f);
            // A short gap between syllables lowers the mouth but keeps the gate.
            Push(m, new float[4800]);
            Assert.True(m.Speaking);
            Assert.Less(m.Level, open);
            Push(m, new float[48000]);
            Assert.False(m.Speaking);
            Assert.Zero(m.Level);
        }

        [Test]
        public void GateSelectsWhatCountsAsSpeech()
        {
            // About -43 dBFS, close to the default gate.
            var quiet = Tone(.5, .01f);
            var m = new VoiceMeter { Gate = -30 };
            Push(m, quiet);
            Assert.False(m.Speaking);
            m.Gate = -55;
            Push(m, quiet);
            Assert.True(m.Speaking);
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, 0, -90 }) m.Gate = bad;
            Assert.AreEqual(-55, m.Gate);
            m.Reset();
            Assert.AreEqual(-55, m.Gate);
            Assert.False(m.Speaking);
        }

        [Test]
        public void BufferSizeDoesNotChangeTheResult()
        {
            var data = Tone(.437, .05f);
            VoiceMeter a = new VoiceMeter(), b = new VoiceMeter();
            Push(a, data);
            for (int i = 0; i < data.Length;)
            {
                var part = new float[Math.Min(137, data.Length - i)];
                Array.Copy(data, i, part, 0, part.Length);
                Push(b, part);
                i += part.Length;
            }
            Assert.AreEqual(a.Decibels, b.Decibels);
            Assert.AreEqual(a.Level, b.Level);
        }

        [Test]
        public void InvalidSamplesAndFormatsAreContained()
        {
            var m = new VoiceMeter();
            var data = Tone(.5, .1f);
            for (int i = 0; i < data.Length; i += 50) data[i] = i % 100 == 0 ? float.NaN : float.NegativeInfinity;
            Push(m, data);
            Assert.False(float.IsNaN(m.Decibels) || float.IsNaN(m.Level));
            Assert.True(m.Speaking);
            Assert.Throws<ArgumentException>(() => m.Push(null, 0, 1, 48000));
            Assert.Throws<ArgumentException>(() => m.Push(data, 3, 2, 48000));
            Assert.Throws<ArgumentException>(() => m.Push(data, data.Length + 1, 1, 48000));
            Assert.Throws<ArgumentException>(() => m.Push(data, 10, 1, 0));
        }
    }
}
