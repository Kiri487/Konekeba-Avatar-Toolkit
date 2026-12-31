using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Studio.Validation.Tests
{
    public class IdleBlinkTests
    {
        const float Step = 1 / 60f;

        [Test]
        public void BlinksComeUnevenlyAndSometimesTwice()
        {
            var blink = new IdleBlink(new Random(7).NextDouble);
            var starts = new List<float>();
            float before = 0, most = 0;
            for (int i = 0; i < 60 * 60 * 20; i++)
            {
                blink.Tick(Step, true);
                if (before == 0 && blink.Closed > 0) { starts.Add(i * Step); most = 0; }
                most = Math.Max(most, blink.Closed);
                if (before > 0 && blink.Closed == 0) Assert.AreEqual(1, most, .001f, "Each one closes the eyes");
                before = blink.Closed;
            }
            var gaps = starts.Zip(starts.Skip(1), (a, b) => b - a).ToArray();
            var pairs = gaps.Where(g => g < 1).ToArray();
            var usual = gaps.Where(g => g >= 1).ToArray();
            Assert.That(starts[0], Is.InRange(IdleBlink.Least - .1f, IdleBlink.Most + .1f));
            Assert.That(usual.Min(), Is.InRange(IdleBlink.Least, IdleBlink.Least + .5f));
            Assert.That(usual.Max(), Is.InRange(IdleBlink.Most - .5f, IdleBlink.Most + .5f));
            Assert.That(pairs.Length / (float)starts.Count, Is.InRange(.05f, .2f));
            Assert.False(gaps.Zip(gaps.Skip(1), (a, b) => a < 1 && b < 1).Any(x => x), "Never three in a row");
        }

        [Test]
        public void OneThatHasBegunEndsAndTheWaitStartsAnew()
        {
            var blink = new IdleBlink(() => .5);
            while (blink.Closed == 0) blink.Tick(Step, true);
            int frames = 0;
            for (; blink.Closed > 0; frames++) blink.Tick(Step, false);
            Assert.That(frames * Step, Is.InRange(.2f, .35f));
            for (int i = 0; i < 600; i++) { blink.Tick(Step, false); Assert.Zero(blink.Closed); }
            for (float t = 0; t < IdleBlink.Least; t += Step) { blink.Tick(Step, true); Assert.Zero(blink.Closed); }
        }

        // Someone leaves, speaks, shows a hand and comes back at any moment. Both together behave like one pair of lids.
        [Test]
        public void EyesThatCloseForAnAbsenceAreNeverOpenedByABlink()
        {
            var random = new Random(11);
            var blink = new IdleBlink(random.NextDouble);
            var doze = new DozeMotion();
            bool seen = false, away = false;
            float left = 0, lid = 0;
            int shut = 0, during = 0;
            for (int i = 0; i < 60 * 60 * 30; i++)
            {
                if ((left -= Step) <= 0)
                {
                    left = .1f + 9 * (float)random.NextDouble();
                    seen = random.Next(3) == 0;
                    away = !seen && random.Next(3) > 0;
                }
                float dozed = doze.Closed, blinked = blink.Closed;
                doze.Tick(Step, away);
                blink.Tick(Step, !seen && doze.Closed == 0);
                if (doze.Closed > 0 && blinked == 0) Assert.Zero(blink.Closed, "None starts while they close or are closed");
                if (doze.Closed > 0 && blinked > 0) during++;
                float now = Math.Max(doze.Closed, blink.Closed);
                Assert.GreaterOrEqual(now, doze.Closed);
                // A blink closes in less than a tenth of a second. Nothing is faster than that.
                Assert.Less(Math.Abs(now - lid), .35f, "No jump");
                if (dozed == 1 && doze.Closed == 1) { Assert.AreEqual(1, now); shut++; }
                lid = now;
            }
            Assert.Greater(shut, 1000);
            Assert.Greater(during, 0, "A blink was under way at least once");
        }
    }
}
