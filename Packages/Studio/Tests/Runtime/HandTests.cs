using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class HandTests
    {
        [TestCase(.001f, .02f)]
        [TestCase(.14f, .14f)]
        [TestCase(.6f, .28f)]
        public void ClampPreservesBothBones(float target, float expected)
        {
            var origin = new Vector3(1, 2, 3);
            PalmRig.SolveTwoBone(origin, origin + Vector3.up * target, .15f, .13f,
                Vector3.up, out var elbow, out var wrist);
            Assert.AreEqual(expected, Vector3.Distance(origin, wrist), .00001f);
            Assert.AreEqual(.15f, Vector3.Distance(origin, elbow), .00001f);
            Assert.AreEqual(.13f, Vector3.Distance(elbow, wrist), .00001f);
        }

        [Test]
        public void ContactUsesBodyAxisAndIntent()
        {
            var r = Vector3.back * .005f;
            Assert.True(PalmRig.CanContact(-r, r, Vector3.back, true, .02f));
            Assert.False(PalmRig.CanContact(r, -r, Vector3.back, true, .02f));
            Assert.False(PalmRig.CanContact(-r, r, Vector3.back, false, .02f));
        }

        [Test]
        public void RepeatedPosesDoNotAccumulateRoll()
        {
            var root = new GameObject("Synthetic arm");
            try
            {
                var bones = new System.Collections.Generic.Dictionary<HumanBodyBones, Transform>();
                Transform Joint(HumanBodyBones bone, Transform parent, float x, float z = 0)
                {
                    var node = new GameObject().transform;
                    node.SetParent(parent, false);
                    node.position = new Vector3(x, 0, z);
                    bones.Add(bone, node);
                    return node;
                }
                var shoulder = Joint(HumanBodyBones.LeftShoulder, root.transform, .02f);
                var upper = Joint(HumanBodyBones.LeftUpperArm, shoulder, 0);
                var lower = Joint(HumanBodyBones.LeftLowerArm, upper, -.15f);
                var wrist = Joint(HumanBodyBones.LeftHand, lower, -.28f);
                Joint(HumanBodyBones.LeftIndexProximal, wrist, -.31f, .015f);
                Joint(HumanBodyBones.LeftLittleProximal, wrist, -.31f, -.015f);
                var arm = new HumanoidHands.Arm(b => bones[b], true, Vector3.right);
                arm.Bind(root.transform, "Target");
                var rest = wrist.position;
                var a = Quaternion.identity;
                var b = Quaternion.identity;
                for (int i = 0; i < 10; i++)
                {
                    foreach (var target in new[] {new Vector3(-.1f,.18f,.07f),
                        new Vector3(.08f,-.05f,.1f), Vector3.forward * .16f})
                    {
                        for (int j = 0; j < 90; j++) arm.Solve(target, 1f / 60);
                        Assert.Less(Vector3.Distance(arm.Palm, target), .0001f);
                    }
                    if (i == 0) { a = upper.rotation; b = lower.rotation; }
                    Assert.Less(Quaternion.Angle(a, upper.rotation), .1f);
                    Assert.Less(Quaternion.Angle(b, lower.rotation), .1f);
                }
                arm.Reset();
                Assert.Less(Vector3.Distance(wrist.position, rest), .00001f);

                arm.AimTogether();
                var goal = Vector3.forward * .16f;
                for (int i = 0; i < 120; i++) arm.Solve(goal, 1f / 60);
                Assert.Less(Vector3.Distance(arm.Palm, goal), .0001f);
                Assert.Greater(Vector3.Dot(arm.Normal, Vector3.right), .9999f);
                var handAxis = bones[HumanBodyBones.LeftIndexProximal].position +
                    bones[HumanBodyBones.LeftLittleProximal].position - 2 * wrist.position;
                Assert.Greater(Vector3.Dot(handAxis.normalized, Vector3.up), .9999f);
                arm.Reset();
                arm.Aim = Quaternion.LookRotation(Vector3.up, Vector3.forward - Vector3.right * .36f);
                for (int i = 0; i < 120; i++)
                    arm.Solve(new Vector3(-.12f,.24f,.06f), 1f / 60);
                Assert.Less(Quaternion.Angle(Quaternion.identity, lower.localRotation), 100f);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
