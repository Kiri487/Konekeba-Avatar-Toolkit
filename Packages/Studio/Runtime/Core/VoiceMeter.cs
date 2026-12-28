using System;

namespace Studio
{
    // Loudness and speech gate for one microphone session. Time is counted in
    // samples, so results do not depend on how a feed splits its buffers.
    public sealed class VoiceMeter
    {
        public const float Floor = -80, MinGate = -70, MaxGate = -20, DefaultGate = -45;
        const float Range = 30, Hysteresis = 6;
        // Knocks and key clicks ring for about 20 ms.
        const int OpenHops = 3, CloseHops = 15;

        float gate = DefaultGate;
        // Quietest level treated as speech, in dBFS.
        public float Gate
        {
            get => gate;
            set { if (value >= MinGate && value <= MaxGate) gate = value; }
        }
        public float Decibels { get; private set; } = Floor;
        public bool Speaking { get; private set; }
        // Opening strength 0..1. Zero while the gate is closed.
        public float Level { get; private set; }
        // False when the device has only delivered digital silence.
        public bool Signal { get; private set; }
        public long Samples { get; private set; }

        int rate, count, above, below;
        double energy;
        float highPass, previous, pass;

        public void Reset()
        {
            Decibels = Floor;
            Speaking = Signal = false;
            Level = 0;
            Samples = 0;
            rate = 0;
            Restart();
        }

        void Restart()
        {
            count = above = below = 0;
            energy = 0;
            previous = pass = 0;
        }

        // Interleaved samples. Length is the number of values, not frames.
        public void Push(float[] data, int length, int channels, int sampleRate)
        {
            if (data == null || channels < 1 || sampleRate < 8000 || length < 0 || length > data.Length ||
                length % channels != 0) throw new ArgumentException();
            if (sampleRate != rate)
            {
                rate = sampleRate;
                Restart();
                // Remove DC and rumble below speech, about 80 Hz.
                highPass = (float)Math.Exp(-2 * Math.PI * 80 / rate);
            }
            int hop = rate / 100;
            for (int i = 0; i < length; i += channels)
            {
                float mono = 0;
                for (int c = 0; c < channels; c++)
                {
                    float v = data[i+c];
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    mono += Math.Max(-1, Math.Min(1, v));
                }
                mono /= channels;
                Signal |= mono != 0;
                pass = highPass * (pass + mono - previous);
                previous = mono;
                energy += pass * pass;
                Samples++;
                if (++count < hop) continue;
                Hop(energy / count);
                energy = 0;
                count = 0;
            }
        }

        void Hop(double power)
        {
            float db = (float)Math.Max(Floor, Math.Min(0, 10 * Math.Log10(power + 1e-12)));
            // Follow rises at once and let the readout fall over about 80 ms.
            Decibels = db > Decibels ? db : Decibels + .12f * (db - Decibels);
            above = db >= gate ? above + 1 : 0;
            below = db < gate - Hysteresis ? below + 1 : 0;
            if (above >= OpenHops) Speaking = true;
            else if (below >= CloseHops) Speaking = false;
            float target = Speaking ? Math.Max(0, Math.Min(1, (db - gate + Hysteresis) / Range)) : 0;
            Level += (target > Level ? .35f : .12f) * (target - Level);
            if (Level < .001f) Level = 0;
        }
    }
}
