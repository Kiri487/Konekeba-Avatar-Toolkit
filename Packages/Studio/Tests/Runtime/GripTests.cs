using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    // Holding something must never add up from one frame to the next.
    public partial class ArmTrackingTests
    {
        static readonly HandGrip Tight = new HandGrip { Kind = GripKind.Hold, Thumb = 1, Index = 1, Others = 1 };

        Transform[] FingerBones(bool left) => Enumerable.Range(0, 15)
            .Select(i => model.Animator.GetBoneTransform((left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal) + i)).ToArray();

        static Quaternion[] Turns(Transform[] bones) => bones.Select(b => b.localRotation).ToArray();

        static void Same(Quaternion[] expected, Quaternion[] now, float most, string what)
        {
            for (int i = 0; i < now.Length; i++) Assert.Less(Quaternion.Angle(expected[i], now[i]), most, what + " " + i);
        }

        [TestCase(0f)]
        [TestCase(37f)]
        public void HoldingForLongNeverAddsUp(float roll)
        {
            Bind(fullHands: true, boneRoll: roll);
            hands.Relax();
            var bones = FingerBones(false);
            var rest = Turns(bones);
            var others = FingerBones(true);
            for (int i = 0; i < 60; i++) hands.Tick(.02f);
            Quaternion[] free = Turns(bones), left = Turns(others);
            hands.Hold(false, Tight);
            for (int i = 0; i < 40; i++) hands.Tick(.02f);
            var held = Turns(bones);
            Assert.Greater(Quaternion.Angle(free[3], held[3]), 30, "The index finger closes");
            for (int i = 0; i < 3000; i++) hands.Tick(.02f);
            Same(held, Turns(bones), .05f, "Still the same after a minute");
            for (int i = 0; i < bones.Length; i++) Assert.Less(Quaternion.Angle(rest[i], held[i]), 115, "Within what a joint can do " + i);
            Same(left, Turns(others), .05f, "The other hand is free");
            hands.Hold(false, default);
            for (int i = 0; i < 40; i++) hands.Tick(.02f);
            Same(free, Turns(bones), .05f, "Back as before");
        }

        [Test]
        public void GripsStancesAndTrackingTakeTurnsWithoutLeavingAnything()
        {
            Bind(fullHands: true);
            hands.Relax();
            var bones = FingerBones(false);
            var rest = Turns(bones);
            var sample = Shape(false, Quaternion.Euler(-90, 0, 0), Victory, 1, 2, 0);
            var other = Shape(true, Quaternion.Euler(-90, 0, 0), 0, 0, 0, 0);
            void Rest(int steps) { for (int i = 0; i < steps; i++) hands.Tick(.02f); }
            Drive(other, sample, 120);
            var tracked = Turns(bones);
            Rest(150);
            var idle = Turns(bones);
            var random = new System.Random(7);
            for (int round = 0; round < 60; round++)
            {
                // Often changed again before the last change is done.
                hands.Hold(false, random.Next(3) == 0 ? default : new HandGrip { Kind = (GripKind)random.Next(1, 3),
                    Thumb = (float)random.NextDouble(), Index = (float)random.NextDouble(), Others = (float)random.NextDouble() });
                int steps = random.Next(1, 25);
                if (random.Next(2) == 0) Drive(other, sample, steps);
                else for (int i = 0; i < steps; i++)
                {
                    var before = Turns(bones);
                    hands.Tick(.02f);
                    // The first frame without tracking drops its fingers, with or without a grip.
                    if (i > 0) Same(before, Turns(bones), 30, "No jump");
                }
                if (random.Next(8) == 0) hands.Select(HandPose.Reset);
                for (int i = 0; i < bones.Length; i++)
                    Assert.Less(Quaternion.Angle(rest[i], bones[i].localRotation), 125, $"Broken finger {i} in round {round}");
            }
            hands.Hold(false, default);
            Drive(other, sample, 200);
            Same(tracked, Turns(bones), .5f, "Tracking has the fingers back");
            Rest(150);
            Same(idle, Turns(bones), .05f, "So has the hanging hand");
        }

        [Test]
        public void TheArmFollowsTheCameraWhileTheFingersHold()
        {
            Bind(fullHands: true);
            var bones = FingerBones(false);
            var open = Shape(false, Quaternion.Euler(-90, 0, 0), 0, 0, 0, 0);
            var fist = Shape(false, Quaternion.Euler(-90, 0, 0), Fist, 1, 0, 0);
            var other = Shape(true, Quaternion.Euler(-90, 0, 0), 0, 0, 0, 0);
            Drive(other, open, 80);
            var hand = hands.Right.Hand;
            var (position, turn) = (hand.position, hand.rotation);
            hands.Hold(false, new HandGrip { Kind = GripKind.Pinch, Thumb = .6f, Index = .6f, Others = .6f });
            Drive(other, open, 80);
            Assert.Less(Vector3.Distance(position, hand.position), .0005f);
            Assert.Less(Quaternion.Angle(turn, hand.rotation), .1f);
            var held = Turns(bones);
            Drive(other, fist, 80);
            Same(held, Turns(bones), .05f, "Whatever the camera sees");
        }

        [Test]
        public void OlderAccessoriesHoldNothingAndOnesInTheHandKeepTheirGrip()
        {
            var old = JsonUtility.FromJson<Garment>("{\"guid\":\"a\",\"name\":\"Cup\",\"at\":\"RightHand\"}");
            Assert.AreEqual(GripKind.None, old.grip);
            Assert.AreEqual(Garment.UsualTight, old.tight);
            old.grip = GripKind.Hold;
            Assert.AreEqual(GripKind.Hold, old.Grip.Kind);
            old.off = true;
            Assert.AreEqual(GripKind.None, old.Grip.Kind, "Taken off");
            old.off = false;
            old.at = "Head";
            Assert.AreEqual(GripKind.None, old.Grip.Kind, "Only in a hand");
            old.thumb = float.NaN;
            Assert.False(old.ValidGrip());
        }
    }
}
