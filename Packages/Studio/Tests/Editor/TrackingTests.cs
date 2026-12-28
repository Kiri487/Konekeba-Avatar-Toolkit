using NUnit.Framework;

namespace Studio.Tests
{
    public class TrackingTests
    {
        [Test]
        public void SessionOrderLossAndRecovery()
        {
            var clock = new FixedClock();
            var t = new Tracking(clock);
            var old = t.Start(new Synthetic());
            var id = t.Start(new Replay(new Sample[0]));
            Assert.False(t.Accept(old, new Sample(10, 0, 1)));
            Assert.True(t.Accept(id, new Sample(3, 0, 1)));
            clock.Advance(.125);
            Assert.False(t.Accept(id, new Sample(4, 0, 0)));
            Assert.False(t.Accept(id, new Sample(2, .1, 0)));
            Assert.AreEqual(1, t.Left);
            Assert.False(t.Accept(id, new Sample(4, .125, null)));
            Assert.AreEqual(.3f, t.Left);
            clock.Advance(.125);
            Assert.False(t.Accept(id, new Sample(5, .25, float.NaN)));
            clock.Advance(.125);
            Assert.True(t.Accept(id, new Sample(6, .375, 1)));
            clock.Advance(.5);
            t.Tick();
            Assert.AreEqual(.3f, t.Left);
            Assert.True(t.Accept(id, new Sample(7, .875, 0)));
            t.Stop();
            Assert.False(t.Accept(id, new Sample(8, .9, 1)));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => clock.Advance(-1));
        }

        [Test]
        public void ThreeReadersNoResult()
        {
            var slow = new FrameLane();
            var reject = new FrameLane();
            var fast = new FrameLane();
            int[] returns = new int[9];
            for (int i = 0; i < 3; i++)
            {
                int n = i * 3;
                slow.Offer(new FrameLane.Lease(i, () => returns[n]++));
                reject.Offer(new FrameLane.Lease(i, () => returns[n+1]++), false);
                fast.Offer(new FrameLane.Lease(i, () => returns[n+2]++));
                fast.ReadFinished(fast.Active);
            }
            var first = slow.Active;
            Assert.AreEqual(0, first.Value);
            Assert.AreEqual(1, returns[3]);
            slow.Stop();
            slow.Stop();
            Assert.True(slow.Quarantined);
            Assert.AreEqual(0, returns[0]);
            slow.ReadFinished(first);
            slow.ReadFinished(first);
            Assert.That(returns, Is.All.EqualTo(1));
        }

        [Test]
        public void IndependentChannelsAndMalformedReplay()
        {
            var head = new SampleOrder();
            var hand = new SampleOrder();
            Assert.True(head.Advance(new Sample(5, .4, .2f), .5));
            Assert.True(hand.Advance(new Sample(1, .1, 1), .5));
            Assert.False(head.Advance(new Sample(6, .2, 0), .6));
            Assert.True(hand.Advance(new Sample(2, .2, 0), .6));
            var clock = new FixedClock();
            var tracking = new Tracking(clock);
            tracking.Start(new Replay(new[] { new Sample(0, double.PositiveInfinity, null),
                new Sample(1, double.NaN, 0), new Sample(2, 0, 1) }));
            tracking.Tick();
            Assert.AreEqual(1, tracking.Left);
            Assert.AreEqual(1, tracking.Memory.Count);
        }

        [Test]
        public void PerformerDirections()
        {
            foreach (bool mirror in new[] { true, false })
            foreach (bool turn in new[] { true, false })
            foreach (var point in new[] { (.25f,.5f), (.75f,1f), (.625f,.5f) })
            {
                float x = turn ? point.Item2 : point.Item1;
                float y = turn ? 1 - point.Item1 : point.Item2;
                var p = Orientation.Restore(mirror ? 1-x : x, y, mirror, turn, .25f,.25f,.5f,.5f);
                Assert.AreEqual((.25f + .5f*point.Item1, .25f + .5f*point.Item2), p);
            }
        }
    }
}
