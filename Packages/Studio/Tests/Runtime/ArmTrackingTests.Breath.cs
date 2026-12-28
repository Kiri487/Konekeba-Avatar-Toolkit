using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        // Hanging, both hands clasped and moving with a short gap, then hanging again.
        const int Raise = 200, Gap = 400, Seen = 410, Lower = 600, End = 1000;

        readonly List<Quaternion> turns = new List<Quaternion>(), sleeves = new List<Quaternion>();

        List<Vector3[]> Clasp(float depth, Stance stance = Stance.Flat, bool relaxed = false)
        {
            Bind();
            if (relaxed) hands.Relax();
            var breath = new BreathMotion();
            var breathing = new Breathing { depth = depth, rate = 30 };
            var path = new List<Vector3[]>();
            turns.Clear();
            sleeves.Clear();
            for (int i = 0; i < End; i++)
            {
                Frame(1 / 60f);
                if (i >= Raise && i < Lower && (i < Gap || i >= Seen))
                {
                    var side = Vector3.right * (.06f * Mathf.Sin(i * .1f));
                    Send(true, new Vector3(-.03f, -.25f, .14f), new Vector3(.17f, -.15f, .3f) + side);
                    Send(false, new Vector3(.03f, -.25f, .14f), new Vector3(-.17f, -.15f, .3f) + side);
                }
                breath.Tick(1 / 60f, breathing, hands.Raised);
                rig.Legs.Tick(stance, breath.Share, 1 / 60f);
                hands.Stand(rig.Legs);
                rig.Apply(face, breath.Over(default(TorsoAngles)), breath.Over(default(ShoulderOutput)));
                hands.Track(pose, now, torso, false, settings, 1 / 60f);
                if (i > Raise && i < Lower) Assert.True(hands.Raised, "Frame " + i);
                turns.Add(hands.Right.Hand.rotation);
                sleeves.Add(hands.Right.Upper.localRotation);
                path.Add(new[] { hands.Left.Hand.position, hands.Right.Hand.position, hands.Left.Lower.position,
                    hands.Right.Lower.position, hands.Left.Upper.position, hands.Right.Upper.position });
            }
            Assert.False(hands.Raised);
            return path;
        }

        [Test]
        public void BreathStopsWhileAnyHandIsRaised()
        {
            var still = Clasp(0);
            Cleanup();
            var breathing = Clasp(100);
            float Apart(int from, int to)
            {
                float most = 0;
                for (int i = from; i < to; i++)
                    for (int j = 0; j < still[i].Length; j++)
                        most = Mathf.Max(most, Vector3.Distance(still[i][j], breathing[i][j]));
                return most;
            }
            float before = Apart(60, Raise), raised = Apart(Raise + 90, Lower), after = Apart(End - 130, End);
            TestContext.WriteLine($"mm: before {before * 1000:F1} raised {raised * 1000:F4} after {after * 1000:F1}");
            Assert.Greater(before, .003f, "Hanging arms move with the body");
            Assert.Less(raised, .0001f, "Hands, elbows and shoulders are the same as without breath");
            Assert.Greater(after, .003f);
        }

        [TestCase(Stance.Flat)]
        [TestCase(Stance.HandOnHip)]
        [TestCase(Stance.ArmsFolded)]
        [TestCase(Stance.SitUpright)]
        [TestCase(Stance.SitCrossed)]
        public void RaisedHandsLeaveTheStanceAndReturnToIt(Stance stance)
        {
            var flat = Clasp(50);
            Cleanup();
            var posed = Clasp(50, stance, true);
            Assert.True(rig.Legs.Usable);
            Assert.AreEqual(stance, rig.Legs.Stance);
            float apart = 0, step = 0, usual = 0, turn = 0, sleeve = 0, resting = 0;
            for (int i = 60; i < End; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    step = Mathf.Max(step, Vector3.Distance(posed[i][j], posed[i - 1][j]));
                    usual = Mathf.Max(usual, Vector3.Distance(flat[i][j], flat[i - 1][j]));
                }
                turn = Mathf.Max(turn, Quaternion.Angle(turns[i], turns[i - 1]));
                sleeve = Mathf.Max(sleeve, Quaternion.Angle(sleeves[i], sleeves[i - 1]));
                if (i < Raise) resting = Mathf.Max(resting, Quaternion.Angle(sleeves[i], sleeves[i - 1]));
                // The clasp looks the same from the shoulders, however the body stands.
                if (i < Raise + 90 || i >= Lower) continue;
                for (int side = 0; side < 2; side++)
                    apart = Mathf.Max(apart, Vector3.Distance(posed[i][side] - posed[i][4 + side], flat[i][side] - flat[i][4 + side]));
            }
            float back = Vector3.Distance(posed[Raise - 1][1] - posed[Raise - 1][5], posed[End - 1][1] - posed[End - 1][5]);
            float away = Vector3.Distance(posed[Raise - 1][1] - posed[Raise - 1][5], posed[Lower - 1][1] - posed[Lower - 1][5]);
            TestContext.WriteLine($"{stance} mm: clasp {apart * 1000:F2} step {step * 1000:F1} (flat {usual * 1000:F1}) back {back * 1000:F2} away {away * 1000:F0} turn {turn:F1} sleeve {sleeve:F1} resting {resting:F2}");
            Assert.Less(apart, .002f);
            Assert.Less(step, Mathf.Max(.05f, usual * 1.5f), "No jump");
            Assert.Less(turn, 20, "No jump");
            Assert.Less(sleeve, 30, "No jump");
            Assert.Less(resting, 1, "Breathing never flips the sleeve");
            Assert.Less(back, .01f);
            Assert.Greater(away, .05f, "The hand follows the performer");
        }

        [Test]
        public void OneRaisedHandIsEnough()
        {
            Bind();
            for (int i = 0; i < 10; i++)
            {
                Frame();
                Send(false, new Vector3(.03f, -.25f, .14f), new Vector3(-.1f, -.1f, .3f));
                Apply();
            }
            Assert.AreEqual(ArmState.Rest, hands.Left.Motion.State);
            Assert.True(hands.Raised);
            hands.Select(HandPose.Reset);
            Assert.False(hands.Raised);
        }
    }
}
