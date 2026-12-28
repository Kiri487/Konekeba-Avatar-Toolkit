using System;

namespace Studio
{
    // How a character breathes. Depth in percent, rate in breaths per minute.
    [Serializable]
    public sealed class Breathing
    {
        public const float MaxDepth = 100, MinRate = 6, MaxRate = 30;
        public float depth = 50, rate = 15;

        public bool Valid() => depth >= 0 && depth <= MaxDepth && rate >= MinRate && rate <= MaxRate;
        public Breathing Copy() => new Breathing { depth = depth, rate = rate };
    }

    // Lies on top of the tracked chest and shoulders. It never writes to the model itself.
    public sealed class BreathMotion
    {
        // At full depth, in degrees.
        const float Chest = 3, Shoulder = 3;
        const float In = .4f, Out = .92f, FadeSeconds = 1;
        double phase;
        float weight, share;

        // From 0, empty, to 1, full.
        public float Level { get; private set; }

        // The same with the chosen depth, and 0 while paused.
        public float Share => share;

        // A quick breath in, a slower one out and a short rest. The speed is zero wherever two parts meet.
        internal static float Shape(double phase)
        {
            double turn = phase < In ? phase / In : phase < Out ? 1 + (phase - In) / (Out - In) : 2;
            return (float)(.5 - .5 * Math.Cos(Math.PI * turn));
        }

        // While paused, the chest settles instead of stopping halfway.
        public void Tick(float dt, Breathing settings, bool paused)
        {
            dt = Math.Max(0, Math.Min(.1f, dt));
            // Only the phase moves on, so another rate never makes the chest jump.
            phase = (phase + dt * settings.rate / 60) % 1;
            weight = paused ? Math.Max(0, weight - dt / FadeSeconds) : Math.Min(1, weight + dt / FadeSeconds);
            Level = Shape(phase);
            share = Level * weight * weight * (3 - 2 * weight) * settings.depth / Breathing.MaxDepth;
        }

        public TorsoAngles Over(TorsoAngles torso) => new TorsoAngles(torso.Pitch - Chest * share, torso.Yaw, torso.Roll);

        public ShoulderOutput Over(ShoulderOutput shoulders) =>
            new ShoulderOutput(shoulders.Left + Shoulder * share, shoulders.Right + Shoulder * share, shoulders.X, shoulders.Y);
    }
}
