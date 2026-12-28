using NUnit.Framework;
using UnityEngine;

namespace Studio.Tests
{
    public class EyeTests
    {
        [Test]
        public void SyntheticThenReplay()
        {
            var go = new GameObject();
            try
            {
                var view = go.AddComponent<EyeView>();
                view.Left = new GameObject("Left").transform;
                view.Right = new GameObject("Right").transform;
                view.Left.parent = view.Right.parent = go.transform;
                var clock = new FixedClock();
                var tracking = new Tracking(clock);
                ISource source = new Synthetic();
                foreach (int steps in new[] { 1, 4 })
                {
                    tracking.Start(source);
                    foreach (float expected in new[] { .3f, .65f, 1f, .3f })
                    {
                        tracking.Tick();
                        view.Apply(tracking);
                        Assert.Less(Mathf.Abs(1-view.Left.localScale.y-expected), .001f);
                        Assert.AreEqual(Vector3.one, view.Right.localScale);
                        for (int i = 0; i < steps; i++)
                        {
                            clock.Advance(.125 / steps);
                            tracking.Tick();
                        }
                    }
                    Assert.AreEqual(4, tracking.Memory.Count);
                    source = new Replay(tracking.Memory);
                    tracking.Stop();
                }
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
