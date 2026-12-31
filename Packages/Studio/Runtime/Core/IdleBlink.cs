using System;

namespace Studio
{
    // Blinks now and then while no face can be seen, never quite evenly, and sometimes twice in a row.
    public sealed class IdleBlink
    {
        public const float Least = 2.5f, Most = 6;
        const float CloseSeconds = .08f, ShutSeconds = .04f, OpenSeconds = .16f, Gap = .12f, Twice = .13f;
        const float Length = CloseSeconds + ShutSeconds + OpenSeconds;
        readonly Func<double> random;
        // Until the next blink, or not chosen yet. And since the start of this one, or none.
        float wait = -1, time = -1;
        bool again;

        public IdleBlink(Func<double> random = null) => this.random = random ?? new Random().NextDouble;

        // From 0, open, to 1, closed.
        public float Closed => time < 0 ? 0 : time < CloseSeconds ? Ease(time / CloseSeconds) :
            time < CloseSeconds + ShutSeconds ? 1 : 1 - Ease((time - CloseSeconds - ShutSeconds) / OpenSeconds);

        static float Ease(float t) => t * t * (3 - 2 * t);

        // One that has begun always ends. Afterwards, and whenever blinking is allowed again, the wait starts anew.
        public void Tick(float dt, bool allowed)
        {
            dt = Math.Max(0, Math.Min(.1f, dt));
            if (time >= 0)
            {
                time += dt;
                if (time < Length) return;
                time = -1;
                wait = again && allowed ? Gap : -1;
                again = false;
                return;
            }
            if (!allowed) { wait = -1; return; }
            if (wait < 0)
            {
                wait = Least + (Most - Least) * (float)random();
                again = random() < Twice;
            }
            wait -= dt;
            if (wait <= 0) time = dt;
        }
    }
}
