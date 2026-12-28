using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class HairMotionTests
    {
        Transform head, bone;
        HairMotion motion;
        [SetUp]
        public void Setup()
        {
            head = new GameObject("head").transform;
            bone = new GameObject("strand").transform;
            bone.SetParent(head, false);
            motion = new HairMotion(head);
        }

        [TestCase(30)]
        [TestCase(144)]
        [TestCase(240)]
        public void LongHairSettlesAfterRepeatedTurns(int fps)
        {
            var link = bone;
            for (int i = 0; i < 10; i++)
            {
                motion.Add(link, Vector3.down * .06f, new HairMotion.Parameters
                    { pull = .28f, spring = .52f, part = MotionPart.Hair, limit = HairMotion.Limit.Angle, angle = 40 });
                var child = new GameObject("link").transform;
                child.SetParent(link, false);
                child.localPosition = Vector3.down * .06f;
                link = child;
            }
            for (int i = 0; i < fps * 6; i++)
            {
                float seconds = (float)i / fps;
                head.rotation = Quaternion.Euler(0, 0, seconds < 2 ? 45 * Mathf.Sin(seconds * Mathf.PI * 2) : 0);
                motion.Tick(1f / fps);
                Assert.LessOrEqual(link.position.magnitude, .601f);
            }
            Assert.Less(Vector3.Distance(link.position, Vector3.down * .6f), .005f);
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(head.gameObject);

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void TurnSettlesAndTeleportClearsVelocity(int fps)
        {
            var p = new HairMotion.Parameters { limit = HairMotion.Limit.Angle, angle = 35, spring = .6f, pull = .35f, immobile = .8f };
            motion.Add(bone, Vector3.down * .12f, p);
            motion.Add(bone, Vector3.forward, p);
            motion.Add(head, Vector3.down, p);
            var tiny = new GameObject("tiny").transform;
            tiny.SetParent(head, false);
            motion.Add(tiny, Vector3.down * .0004f, p);
            Assert.AreEqual(1, motion.Count);
            float dt = 1f / fps;
            motion.Tick(dt);
            head.rotation = Quaternion.Euler(0, 0, 30);
            motion.Tick(dt);
            motion.Tick(dt);
            float swing = Quaternion.Angle(Quaternion.identity, bone.localRotation);
            Assert.That(swing, Is.InRange(.5f, 35.01f));
            for (int i = 0; i < fps * 3; i++) motion.Tick(dt);
            Assert.Less(Quaternion.Angle(Quaternion.identity, bone.localRotation), .1f);
            head.position += Vector3.right * 2;
            motion.Tick(dt);
            Assert.AreEqual(Quaternion.identity, bone.localRotation);
            head.position += Vector3.right * .1f;
            motion.Tick(.05f);
            motion.Tick(1.5f);
            Assert.AreEqual(Quaternion.identity, bone.localRotation);
        }

        [TestCase(.11f)]
        [TestCase(.5f)]
        [TestCase(1)]
        public void AShortStallGoesOnFromWhereItWas(float stall)
        {
            Quaternion After(float seconds)
            {
                head.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var hair = new HairMotion(head);
                hair.Add(bone, Vector3.down * .12f, new HairMotion.Parameters
                    { limit = HairMotion.Limit.Angle, angle = 35, spring = .6f, pull = .35f, immobile = .8f });
                hair.Tick(1f / 60);
                head.rotation = Quaternion.Euler(0, 0, 30);
                for (int i = 0; i < 4; i++) hair.Tick(1f / 60);
                Assert.Greater(Quaternion.Angle(Quaternion.identity, bone.localRotation), .5f);
                hair.Tick(seconds);
                var turned = bone.localRotation;
                head.position = Vector3.right * 2;
                hair.Tick(seconds);
                Assert.AreEqual(Quaternion.identity, bone.localRotation, "A teleport still starts again");
                hair.Reset();
                return turned;
            }
            var stalled = After(stall);
            Assert.Greater(Quaternion.Angle(Quaternion.identity, stalled), .5f);
            Assert.Less(Quaternion.Angle(After(1f / 120), stalled), .01f, "One small step");
        }

        [Test]
        public void WorldModeCancelsRootMovementButNotHeadTurns()
        {
            var root = new GameObject("root").transform;
            head.SetParent(root, false);
            try
            {
                float Swing(bool world, bool turn)
                {
                    root.position = Vector3.zero;
                    head.localRotation = Quaternion.identity;
                    var hair = new HairMotion(head);
                    hair.Add(bone, Vector3.down * .12f, new HairMotion.Parameters {
                        angle = 60, spring = .6f, pull = .3f, immobile = 1, world = world });
                    hair.Tick(1f / 60);
                    if (turn) head.localRotation = Quaternion.Euler(0, 0, 30);
                    else root.position = Vector3.right * .1f;
                    hair.Tick(1f / 60);
                    float angle = Quaternion.Angle(Quaternion.identity, bone.localRotation);
                    hair.Reset();
                    return angle;
                }
                Assert.Less(Swing(true, false), .1f);
                Assert.Greater(Swing(true, true), 15);
                Assert.Less(Swing(false, true), Swing(true, true) * .5f);
            }
            finally
            {
                head.SetParent(null, false);
                Object.DestroyImmediate(root.gameObject);
            }
        }

        [TestCase(.15f, .2f)]
        [TestCase(.7f, .8f)]
        public void IndependentChainsSettleFromParentMotion(float pull, float spring)
        {
            var child = new GameObject("child").transform;
            child.SetParent(bone, false);
            child.localPosition = Vector3.down * .1f;
            var p = new HairMotion.Parameters { pull = pull, spring = spring, part = MotionPart.Hair };
            motion.Add(child, Vector3.down * .1f, p);
            motion.Add(bone, child.localPosition, p);
            motion.Tick(.02f);
            head.rotation = Quaternion.Euler(0, 0, 35);
            motion.Tick(.02f);
            Assert.Greater(Quaternion.Angle(bone.localRotation, Quaternion.identity), 1);
            for (int i = 0; i < 240; i++) motion.Tick(1f / 60);
            Assert.Less(Quaternion.Angle(bone.localRotation, Quaternion.identity), .15f);
            Assert.Less(Quaternion.Angle(child.localRotation, Quaternion.identity), .15f);
            Assert.AreEqual(Vector3.down * .1f, child.localPosition);
        }

        [TestCase(HairMotion.Limit.Angle)]
        [TestCase(HairMotion.Limit.Hinge)]
        [TestCase(HairMotion.Limit.Polar)]
        public void PartSettingsLimitMotionAndResetWithoutReloading(HairMotion.Limit limit)
        {
            motion.Settings = OutfitPhysics.Defaults();
            motion.Add(bone, Vector3.down * .1f, new HairMotion.Parameters
                { part = MotionPart.Ears, limit = limit, angle = 30, yaw = 20 });
            motion.Settings.parts[(int)MotionPart.Ears].angle = .5f;
            motion.Tick(.02f);
            head.rotation = Quaternion.Euler(55, 0, 0);
            motion.Tick(.02f);
            Assert.That(Quaternion.Angle(bone.localRotation, Quaternion.identity), Is.InRange(1, 15.01f));
            motion.Settings.parts[(int)MotionPart.Hair].amount = 0;
            motion.Tick(.02f);
            Assert.Greater(Quaternion.Angle(bone.localRotation, Quaternion.identity), 1);
            motion.Settings.parts[(int)MotionPart.Ears].amount = 0;
            motion.Tick(.02f);
            Assert.AreEqual(Quaternion.identity, bone.localRotation);
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void ContactCanBeDisabledAndDoesNotAddEnergy(bool capsule, bool inside)
        {
            var barrier = new HairMotion.Barrier { anchor = head, rotation = Quaternion.identity,
                center = new Vector3(inside ? .06f : .02f, -.1f, 0), radius = .035f, height = capsule ? .12f : 0, inside = inside };
            motion.Settings = OutfitPhysics.Defaults();
            motion.Settings.collisionsOff = true;
            motion.Add(bone, Vector3.down * .1f, new HairMotion.Parameters { radius = .01f, barriers = new[] { barrier } });
            for (int i = 0; i < 10; i++) motion.Tick(.02f);
            Assert.AreEqual(Quaternion.identity, bone.localRotation);
            motion.Settings.collisionsOff = false;
            for (int i = 0; i < 120; i++) motion.Tick(.02f);
            Assert.Greater(Quaternion.Angle(bone.localRotation, Quaternion.identity), 1);
            var settled = bone.localRotation;
            for (int i = 0; i < 60; i++) motion.Tick(.02f);
            Assert.Less(Quaternion.Angle(settled, bone.localRotation), .1f);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void HandsPushOnlyAllowedBonesWhileEnabled(bool enabled, bool allowed)
        {
            var hand = new GameObject("hand").transform;
            hand.SetParent(head, false);
            hand.localPosition = new Vector3(.3f, -.08f, 0);
            motion.Add(bone, Vector3.down * .1f, new HairMotion.Parameters { pull = .3f, spring = .2f, world = true,
                radius = .01f, rootRadius = .01f, hands = allowed });
            Assert.False(motion.CanTouch);
            motion.Hands = new[] { new HairMotion.Barrier { anchor = hand, rotation = Quaternion.identity, radius = .03f, height = .08f } };
            Assert.AreEqual(allowed, motion.CanTouch);
            Assert.False(motion.HandContact, "Off until the user asks for it");
            motion.HandContact = enabled;
            float Angle(float x)
            {
                hand.localPosition = new Vector3(x, -.08f, 0);
                for (int i = 0; i < 60; i++) motion.Tick(1f / 60);
                return Quaternion.Angle(Quaternion.identity, bone.localRotation);
            }
            Assert.Less(Angle(.3f), .1f);
            Assert.That(Angle(.02f), enabled && allowed ? Is.GreaterThan(5f) : Is.LessThan(.1f));
            Assert.Less(Angle(.3f), .1f, "The bone returns once the hand leaves");
        }

        [Test]
        public void ZeroRootRadiusOnlyTouchesWithTheTip()
        {
            var barrier = new HairMotion.Barrier { anchor = head, rotation = Quaternion.identity, center = new Vector3(.02f, -.05f, 0), radius = .02f };
            var tip = Vector3.down * .1f;
            Assert.AreEqual(tip, barrier.Project(Vector3.zero, tip, 0, .02f));
            Assert.Less(barrier.Project(Vector3.zero, tip, .02f, .02f).x, -.01f);
        }

        [Test]
        public void AllMotionFollowsTheChainParentAndJumpsResetOnlyThatChain()
        {
            var arm = new GameObject("arm").transform;
            arm.SetParent(head, false);
            var sleeve = new GameObject("sleeve").transform;
            sleeve.SetParent(arm, false);
            var held = new HairMotion.Parameters { angle = 175, pull = .1f, spring = .2f, immobile = 1 };
            var free = held;
            free.world = true;
            motion.Add(sleeve, Vector3.down * .1f, held);
            motion.Add(bone, Vector3.down * .1f, free);
            motion.Tick(1f / 60);
            arm.localRotation = Quaternion.Euler(0, 0, 40);
            head.rotation = Quaternion.Euler(0, 0, 20);
            motion.Tick(1f / 60);
            Assert.Less(Quaternion.Angle(Quaternion.identity, sleeve.localRotation), .1f);
            Assert.Greater(Quaternion.Angle(Quaternion.identity, bone.localRotation), 10);
            arm.localRotation = Quaternion.Euler(0, 0, 140);
            motion.Tick(1f / 60);
            Assert.AreEqual(Quaternion.identity, sleeve.localRotation);
            Assert.Greater(Quaternion.Angle(Quaternion.identity, bone.localRotation), 10);
        }

        [Test]
        public void DisplayRateDoesNotChangeSpeed()
        {
            float After(int fps)
            {
                head.rotation = Quaternion.identity;
                var hair = new HairMotion(head);
                hair.Add(bone, Vector3.down * .1f, new HairMotion.Parameters {
                    angle = 175, pull = .1f, spring = .3f, world = true });
                hair.Tick(1f / fps);
                head.rotation = Quaternion.Euler(0, 0, 40);
                for (int i = 0; i < fps / 5; i++) hair.Tick(1f / fps);
                float angle = Vector3.Angle(Vector3.down, bone.rotation * Vector3.down);
                hair.Reset();
                return angle;
            }
            float baseline = After(60);
            Assert.That(baseline, Is.InRange(10f, 35f));
            foreach (int fps in new[] { 30, 90, 120, 240 }) Assert.AreEqual(baseline, After(fps), .5f);
        }

        [Test]
        public void GravityFalloffAppliesOnlyAwayFromBindDirection()
        {
            float Droop(float falloff, float tilt)
            {
                head.rotation = Quaternion.identity;
                var hair = new HairMotion(head);
                hair.Add(bone, Vector3.down * .12f, new HairMotion.Parameters {
                    angle = 60, spring = .2f, pull = .3f, gravity = .5f, falloff = falloff, world = true });
                hair.Tick(1f / 60);
                head.rotation = Quaternion.Euler(0, 0, tilt);
                for (int i = 0; i < 180; i++) hair.Tick(1f / 60);
                float angle = Quaternion.Angle(Quaternion.identity, bone.localRotation);
                hair.Reset();
                return angle;
            }
            Assert.Less(Droop(1, 0), .1f);
            Assert.Greater(Droop(0, 40), Droop(1, 40));
            Assert.That(Droop(1, 40), Is.InRange(1f, 10f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CollisionDeflectsTipAndResetRestores(bool plane)
        {
            var barrier = new HairMotion.Barrier { anchor = head, plane = plane,
                center = new Vector3(-.015f, -.1f, 0), rotation = Quaternion.Euler(0, 0, -90),
                radius = .03f, height = .1f };
            if (!plane) barrier.rotation = Quaternion.identity;
            var end = Vector3.down * .1f;
            motion.Add(bone, end, new HairMotion.Parameters { angle = 55, radius = .02f, rootRadius = .02f,
                barriers = new[] { barrier } });
            for (int i = 0; i < 60; i++) motion.Tick(1f / 60);
            var tip = bone.TransformPoint(end);
            Assert.Greater(tip.x, .004f);
            Assert.AreEqual(.1f, tip.magnitude, .0001f);
            Assert.Less(Vector3.Distance(tip, barrier.Project(Vector3.zero, tip, .02f, .02f)), .001f);
            motion.Reset();
            Assert.AreEqual(Quaternion.identity, bone.localRotation);
        }
    }
}
