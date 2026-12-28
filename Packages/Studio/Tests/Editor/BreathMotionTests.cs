using System;
using NUnit.Framework;

namespace Studio.Tests
{
    public class BreathMotionTests
    {
        const float Step = 1 / 60f;

        [Test]
        public void ChestRisesAndFallsSmoothlyAtTheChosenRate()
        {
            foreach (float rate in new[] { 6f, 15f, 30f })
            {
                var breath = new BreathMotion();
                var settings = new Breathing { depth = 100, rate = rate };
                for (int i = 0; i < 70; i++) breath.Tick(Step, settings, false);
                float last = breath.Over(default(TorsoAngles)).Pitch, low = 0, high = -9, jump = 0;
                int breaths = 0;
                bool full = false;
                for (int i = 0; i < 3600; i++)
                {
                    breath.Tick(Step, settings, false);
                    float pitch = breath.Over(default(TorsoAngles)).Pitch;
                    jump = Math.Max(jump, Math.Abs(pitch - last));
                    low = Math.Min(low, last = pitch);
                    high = Math.Max(high, pitch);
                    if (breath.Level > .9f && !full) breaths++;
                    full = breath.Level > .9f || (full && breath.Level > .1f);
                }
                Assert.AreEqual(rate, breaths, 1);
                Assert.AreEqual(-3, low, .01f);
                Assert.AreEqual(0, high, .01f);
                Assert.Less(jump, .25f);
            }
        }

        [Test]
        public void LiesOnTopOfTrackingAndSettlesWhilePaused()
        {
            var breath = new BreathMotion();
            var settings = new Breathing { depth = 100 };
            while (breath.Level < .99f || breath.Over(default(TorsoAngles)).Pitch > -2.9f) breath.Tick(Step, settings, false);
            var torso = breath.Over(new TorsoAngles(5, 6, 7));
            Assert.AreEqual(2, torso.Pitch, .1f);
            Assert.AreEqual(6, torso.Yaw);
            Assert.AreEqual(7, torso.Roll);
            var shoulders = breath.Over(new ShoulderOutput(1, 2, .3f, .4f));
            Assert.AreEqual(4, shoulders.Left, .1f);
            Assert.AreEqual(5, shoulders.Right, .1f);
            Assert.AreEqual(.3f, shoulders.X);
            Assert.AreEqual(.4f, shoulders.Y);

            float before = breath.Over(default(TorsoAngles)).Pitch;
            breath.Tick(Step, settings, true);
            Assert.AreEqual(before, breath.Over(default(TorsoAngles)).Pitch, .25f);
            for (int i = 0; i < 70; i++) breath.Tick(Step, settings, true);
            Assert.AreEqual(0, breath.Over(default(TorsoAngles)).Pitch);
            settings.depth = 0;
            for (int i = 0; i < 300; i++)
            {
                breath.Tick(Step, settings, false);
                Assert.AreEqual(0, breath.Over(default(TorsoAngles)).Pitch);
            }
        }
    }
}
