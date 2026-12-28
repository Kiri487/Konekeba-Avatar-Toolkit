using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        enum Action { Crown, Brow, Cheeks, Chin, Mouth, Together, Extend }

        // Authored landmarks and intended palm frames, independent of the tracked rig.
        // Coordinates relative to shoulder midpoint. Extend measures the wrist.
        static Vector3 Landmark(Action action, float side, Vector3 head, float radius, float width,
            float reach, float length, float depth, out Vector3 pad)
        {
            var inward = Vector3.left * side;
            pad = Vector3.up * length - Vector3.forward * depth;
            switch (action)
            {
                case Action.Crown:
                    pad = inward * length + Vector3.down * depth;
                    return head + Vector3.up * radius;
                case Action.Brow:
                    return head + new Vector3(0, .6f, .8f) * radius;
                case Action.Cheeks:
                    pad = Vector3.up * length + inward * depth;
                    return head + new Vector3(side * .8f, 0, .6f) * radius;
                case Action.Chin:
                    pad = Vector3.back * length + Vector3.up * depth;
                    return head + new Vector3(0, -.8f, .6f) * radius;
                case Action.Mouth:
                    return head + new Vector3(0, -.28f, .96f) * radius;
                case Action.Together:
                    pad = Vector3.up * length + inward * depth;
                    return new Vector3(0, -.04f, .28f);
                default:
                    pad = Vector3.zero;
                    return Vector3.right * (side * width) + new Vector3(side * .6f, 0, .8f) * reach;
            }
        }

        // One fixed performer for every avatar. Construct a feasible elbow on the
        // intersection circle of the two bone spheres without calling the solver.
        static void Sample(Action action, bool left, out Vector3 elbow, out Vector3 wrist)
        {
            float side = left ? -1 : 1;
            var point = Landmark(action, side, Vector3.up * .15f, .12f, .2f, .56f, .0672f, .01016f, out var pad);
            wrist = point - pad - Vector3.right * (side * .2f);
            var axis = wrist.normalized;
            float along = (.3f * .3f - .26f * .26f + wrist.sqrMagnitude) / (2 * wrist.magnitude);
            var bend = Vector3.ProjectOnPlane(Vector3.down + Vector3.right * side * .6f, axis).normalized;
            elbow = axis * along + bend * Mathf.Sqrt(Mathf.Max(0, .09f - along * along));
            Assert.AreEqual(.3f, elbow.magnitude, .00001f);
            Assert.AreEqual(.26f, (wrist - elbow).magnitude, .00001f);
        }

        [TestCase("A", .15f, .12f, .2f, .3f, .26f, 0, 0)]
        [TestCase("B", .22f, .18f, .2f, .3f, .26f, 0, 0)]
        [TestCase("C", .22f, .18f, .13f, .17f, .13f, 0, 0)]
        [TestCase("D", .22f, .18f, .13f, .17f, .13f, 18, 4)]
        public void ContactBaseline(string id, float height, float radius, float halfWidth,
            float upper, float lower, int lengthMm, int depthMm)
        {
            Bind(upper, lower, halfWidth, height);
            var center = (hands.Left.Upper.position + hands.Right.Upper.position) * .5f;
            var head = model.Animator.GetBoneTransform(HumanBodyBones.Head).position - center;
            Assert.AreEqual(height, head.y, .00001f);
            foreach (var arm in new[] { hands.Left, hands.Right })
            {
                arm.LengthMm = lengthMm;
                arm.DepthMm = depthMm;
            }

            foreach (Action action in System.Enum.GetValues(typeof(Action)))
            {
                hands.Select(HandPose.Reset);
                Sample(action, true, out var le, out var lw);
                Sample(action, false, out var re, out var rw);
                bool both = action == Action.Cheeks || action == Action.Together || action == Action.Extend;
                for (int i = 0; i < 150; i++)
                {
                    Frame();
                    if (both) Send(true, le, lw);
                    Send(false, re, rw);
                    Apply();
                }
                Assert.True(hands.Tracking && !hands.Manual);
                if (both) Measure(hands.Left, -1, lw);
                Measure(hands.Right, 1, rw);

                void Measure(HumanoidHands.Arm arm, int side, Vector3 input)
                {
                    Assert.AreEqual(ArmState.Live, arm.Motion.State);
                    Lengths(arm);
                    float reach = upper + lower;
                    var point = center + Landmark(action, side, head, radius, halfWidth, reach,
                        .0672f + lengthMm * .001f, .01016f + depthMm * .001f, out var pad);
                    var desired = point - pad;
                    float distance = Vector3.Distance(desired, arm.Upper.position);
                    float min = Mathf.Sqrt(upper*upper + lower*lower + 2*upper*lower*Mathf.Cos(155*Mathf.Deg2Rad));
                    bool reachable = distance >= min - .000001f && distance <= reach + .000001f;
                    var mapping = arm.WristTarget - desired;
                    var ik = arm.Hand.position - arm.WristTarget;
                    var actual = action == Action.Extend ? arm.Hand.position : arm.Palm;
                    var offset = actual - arm.Hand.position - pad;
                    var delta = actual - point;
                    // Numerical invariants only. The fixture never asks A3 to clamp its mapped goal.
                    Assert.False(arm.Limited);
                    Assert.Less((delta - mapping - ik - offset).magnitude, .000001f);
                    Assert.Less(ik.magnitude, .0005f);
                    if (id == "A" || action == Action.Extend) Assert.Less(mapping.magnitude, .00001f);
                    Assert.Less(Vector3.Angle(input, arm.WristTarget - arm.Upper.position), .05f);
                    var mm = delta * 1000;
                    string gap = "-";
                    if (action == Action.Together)
                    {
                        var separation = hands.Right.Palm - hands.Left.Palm;
                        Assert.AreEqual(hands.Gap, separation.magnitude, .000001f);
                        Assert.AreEqual(2 * Mathf.Abs(delta.x), hands.Gap, .00001f);
                        gap = (hands.Gap * 1000).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                    }
                    TestContext.Out.WriteLine(System.FormattableString.Invariant(
                        $"A41|{id}|{action}|{(side < 0 ? "L" : "R")}|{mm.x:F2}|{mm.y:F2}|{mm.z:F2}|{mm.magnitude:F2}|{mapping.magnitude*1000:F2}|{offset.magnitude*1000:F2}|{ik.magnitude*1000:F5}|{(reachable ? "Y" : "N")}|{gap}|"));
                }
            }
        }
    }
}
