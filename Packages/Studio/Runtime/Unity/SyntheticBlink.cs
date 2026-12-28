using UnityEngine;

namespace Studio.Validation
{
    public sealed class SyntheticBlink
    {
        readonly Tracking tracking;
        readonly IClock clock;
        double restart;
        public SyntheticBlink(IClock clock)
        {
            this.clock = clock;
            tracking = new Tracking(clock);
        }

        public float Tick()
        {
            if (clock.Now >= restart)
            {
                tracking.Start(new Synthetic());
                restart = clock.Now + 2;
            }
            tracking.Tick();
            // Remove the Phase 0 neutral before applying the model-specific baseline.
            return Mathf.InverseLerp(.3f, 1f, tracking.Left);
        }
    }
}
