using System;

namespace Studio
{
    // Closes the eyes of a character whose performer has left, and opens them as soon as someone is back.
    public sealed class DozeMotion
    {
        public const float Delay = 3;
        const float CloseSeconds = 1, OpenSeconds = .2f;
        float gone, level;

        // From 0, open, to 1, closed.
        public float Closed => level * level * (3 - 2 * level);

        public void Tick(float dt, bool away)
        {
            dt = Math.Max(0, Math.Min(.1f, dt));
            gone = away ? Math.Min(Delay, gone + dt) : 0;
            level = gone >= Delay ? Math.Min(1, level + dt / CloseSeconds) : Math.Max(0, level - dt / OpenSeconds);
        }
    }
}
