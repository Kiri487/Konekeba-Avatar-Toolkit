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
    }
}
