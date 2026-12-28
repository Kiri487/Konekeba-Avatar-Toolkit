using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class StanceTests
    {
        static readonly HumanBodyBones[] Legs =
        {
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot
        };

        // Turned, moved and scaled, so nothing may depend on world axes.
        [TestCase(0, 1)]
        [TestCase(130, .7f)]
        public void TheWholeBodyStandsWithBothFeetOnTheFloor(float turn, float scale)
        {
            var source = new GameObject("Stance");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            source.AddComponent<Animator>().avatar = avatar;
            var model = PrefabAdapter.Create(source);
            try
            {
                var top = model.Root.transform;
                top.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, turn, 0));
                top.localScale = Vector3.one * scale;
                var forward = top.forward;
                var rig = new FaceRig(model, forward);
                rig.Bind(new FaceProfile());
                Transform Bone(HumanBodyBones id) => model.Animator.GetBoneTransform(id);
                Vector3 At(HumanBodyBones id) => top.InverseTransformPoint(Bone(id).position);
                Quaternion chest = Bone(HumanBodyBones.Chest).rotation, head = Bone(HumanBodyBones.Head).rotation;
                var place = Legs.Select(At).ToArray();
                var locals = Legs.Append(HumanBodyBones.Hips).Select(b => Bone(b).localRotation).ToArray();
                var headPlace = At(HumanBodyBones.Head);
                float hipHeight = At(HumanBodyBones.Hips).y;

                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.5f);
                hands.Relax();
                var hanging = Hang();
                Quaternion[] Hang() => new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                    HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand }.Select(b => Bone(b).localRotation).ToArray();
                var right = top.right;
                Assert.Greater(Vector3.Dot(hands.Left.Normal, right), .95f, "Hanging palms face the body");
                Assert.Greater(Vector3.Dot(hands.Right.Normal, -right), .95f, "Hanging palms face the body");
                Swings(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm);
                Swings(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm);
                float breath = 0;

                // The shoulder only swings. Turning about its own length would wring the clothes.
                void Swings(HumanBodyBones id, HumanBodyBones next)
                {
                    var reach = Bone(next).localPosition.normalized;
                    var least = Quaternion.FromToRotation(reach, Bone(id).localRotation * reach);
                    Assert.Less(Quaternion.Angle(least, Bone(id).localRotation), .5f);
                }

                void Hold(Stance stance, int frames = 50)
                {
                    for (int i = 0; i < frames; i++)
                    {
                        Vector3 before = At(HumanBodyBones.LeftFoot), palm = At(HumanBodyBones.RightHand);
                        rig.Legs.Tick(stance, breath, 1 / 60f);
                        rig.Rest(default, default);
                        hands.Stand(rig.Legs);
                        hands.Tick(1 / 60f);
                        Assert.False(hands.Manual, "Not mistaken for a moved target");
                        if (i > 0) Assert.Less(Vector3.Distance(palm, At(HumanBodyBones.RightHand)), .08f, "No jump");
                        if (i > 0) Assert.Less(Vector3.Distance(before, At(HumanBodyBones.LeftFoot)), .03f, "No jump");
                        Assert.AreEqual(place[2].y, At(HumanBodyBones.LeftFoot).y, .0005f);
                        Assert.AreEqual(place[5].y, At(HumanBodyBones.RightFoot).y, .0005f);
                        Assert.Less(Quaternion.Angle(head, Bone(HumanBodyBones.Head).rotation), .1f, "Looks ahead");
                        Assert.AreEqual(.44f, Vector3.Distance(At(HumanBodyBones.LeftUpperLeg), At(HumanBodyBones.LeftLowerLeg)), .0005f);
                    }
                }

                Hold(Stance.Flat, 2);
                foreach (var stance in new[] { Stance.Natural, Stance.HandOnHip, Stance.ArmsFolded })
                {
                    Hold(stance);
                    Assert.Greater(At(HumanBodyBones.LeftLowerLeg).z, place[1].z + .01f, "Knees bend forward");
                    Assert.Less(At(HumanBodyBones.Hips).y, hipHeight);
                    Assert.AreEqual(headPlace.x, At(HumanBodyBones.Head).x, .1f);
                    // Breathing moves the body, never the feet.
                    Vector3 hand = At(HumanBodyBones.RightHand), foot = At(HumanBodyBones.LeftFoot);
                    breath = 1;
                    Hold(stance, 2);
                    Assert.Greater(Vector3.Distance(hand, At(HumanBodyBones.RightHand)), .001f);
                    Assert.Less(Vector3.Distance(foot, At(HumanBodyBones.LeftFoot)), .0002f);
                    breath = 0;
                    Hold(stance, 2);
                }
                Vector3 l = At(HumanBodyBones.LeftHand), r = At(HumanBodyBones.RightHand);
                Assert.Greater(l.x, r.x, "Folded arms cross");
                Hold(Stance.HandOnHip);
                r = At(HumanBodyBones.RightHand);
                Assert.Greater(At(HumanBodyBones.RightLowerArm).x, r.x + .05f, "The elbow points away");
                Assert.Greater(r.y, At(HumanBodyBones.LeftHand).y + .1f);
                Swings(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm);

                // Tracking still turns the body from there.
                var standing = Bone(HumanBodyBones.Chest).rotation;
                rig.Rest(new TorsoAngles(0, 20, 0), default);
                Assert.AreEqual(20, Quaternion.Angle(standing, Bone(HumanBodyBones.Chest).rotation), .3f);
                rig.Rest(default, default);

                // Changing one's mind halfway, then back to exactly the model.
                Hold(Stance.Natural, 10);
                Hold(Stance.Flat);
                int n = 0;
                foreach (var bone in Legs.Append(HumanBodyBones.Hips)) Assert.True(locals[n++].Equals(Bone(bone).localRotation), bone.ToString());
                Assert.Less(Vector3.Distance(headPlace, At(HumanBodyBones.Head)), .0001f);
                Assert.Less(Quaternion.Angle(chest, Bone(HumanBodyBones.Chest).rotation), .1f);
                n = 0;
                foreach (var rotation in Hang()) Assert.Less(Quaternion.Angle(hanging[n++], rotation), .1f);

                // On a new model the saved stance is there at once.
                var fresh = new LegChain(model, Quaternion.LookRotation(forward), rig.Torso);
                fresh.Tick(Stance.ArmsFolded, 0, 0);
                Assert.AreEqual(1, fresh.Pose.Arms);
                Assert.Greater(At(HumanBodyBones.RightFoot).x, place[5].x + .01f);
            }
            finally
            {
                model.Dispose();
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(avatar);
            }
        }

        // Models come with level or lowered arms, and with palms that face down or a little to either side.
        // On the way from folded arms to the lap a forearm passes half a turn and must not end wrung.
        [Test]
        public void ArmsEndTheSameWhicheverStanceCameBefore([Values(0, 50)] float lowered, [Values(-30, 0, 30)] float turned)
        {
            var source = new GameObject("Order");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            source.AddComponent<Animator>().avatar = avatar;
            var arms = new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand };
            var wrong = new System.Collections.Generic.List<string>();
            float fastest = 0;

            // One character that takes these stances in turn, and how its arms are after each.
            Quaternion[][] Take(params (Stance Stance, int Frames)[] order)
            {
                var model = PrefabAdapter.Create(source);
                try
                {
                    Transform Bone(HumanBodyBones id) => model.Animator.GetBoneTransform(id);
                    for (int side = 0; side < 2; side++)
                    {
                        float sign = side == 0 ? 1 : -1;
                        Transform lower = Bone(HumanBodyBones.LeftLowerArm + side);
                        Bone(HumanBodyBones.LeftUpperArm + side).Rotate(model.Root.transform.forward, sign * lowered, Space.World);
                        lower.Rotate(Bone(HumanBodyBones.LeftHand + side).position - lower.position, sign * turned, Space.World);
                    }
                    var rig = new FaceRig(model, model.Root.transform.forward);
                    rig.Bind(new FaceProfile());
                    var hands = new HumanoidHands(model.Animator);
                    hands.Bind(1.5f);
                    hands.Relax();
                    bool started = false;
                    return order.Select(step =>
                    {
                        for (int i = 0; i < step.Frames; i++)
                        {
                            Quaternion left = Bone(arms[1]).localRotation, right = Bone(arms[4]).localRotation;
                            rig.Legs.Tick(step.Stance, 0, 1 / 60f);
                            rig.Rest(default, default);
                            hands.Stand(rig.Legs);
                            hands.Tick(1 / 60f);
                            if (started) fastest = Mathf.Max(fastest, Quaternion.Angle(left, Bone(arms[1]).localRotation),
                                Quaternion.Angle(right, Bone(arms[4]).localRotation));
                            started = true;
                        }
                        return arms.Select(b => Bone(b).localRotation).ToArray();
                    }).ToArray();
                }
                finally { model.Dispose(); }
            }

            try
            {
                var stances = (Stance[])System.Enum.GetValues(typeof(Stance));
                // A new character takes its stance at once.
                var expected = stances.Select(s => Take((s, 2))[0]).ToArray();
                foreach (var before in stances)
                    foreach (int frames in new[] { 90, 15 })
                    {
                        var order = stances.SelectMany(s => new[] { (before, frames), (s, 90) }).ToArray();
                        var result = Take(order);
                        for (int s = 0; s < stances.Length; s++)
                            for (int i = 0; i < arms.Length; i++)
                            {
                                float off = Quaternion.Angle(expected[s][i], result[2 * s + 1][i]);
                                if (off > 1) wrong.Add($"{before} {frames} > {stances[s]}: {arms[i]} {off:F0}");
                            }
                    }
                Assert.IsEmpty(wrong, string.Join("\n", wrong));
                Assert.Less(fastest, 25, "The forearm turns, it does not jump");
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(avatar);
            }
        }

        [TestCase(Stance.SitUpright, 0, 1)]
        [TestCase(Stance.SitOpen, 130, .7f)]
        public void SittingFoldsTheLegsAndPutsTheHandsOnThem(Stance stance, float turn, float scale)
        {
            var source = new GameObject("Sitting");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            source.AddComponent<Animator>().avatar = avatar;
            var model = PrefabAdapter.Create(source);
            try
            {
                var top = model.Root.transform;
                top.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, turn, 0));
                top.localScale = Vector3.one * scale;
                var rig = new FaceRig(model, top.forward);
                rig.Bind(new FaceProfile());
                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.5f);
                hands.Relax();
                Vector3 At(HumanBodyBones id) => top.InverseTransformPoint(model.Animator.GetBoneTransform(id).position);
                Vector3 head = At(HumanBodyBones.Head), hips = At(HumanBodyBones.Hips), foot = At(HumanBodyBones.LeftFoot);
                var facing = model.Animator.GetBoneTransform(HumanBodyBones.Head).rotation;
                void Hold(Stance next)
                {
                    for (int i = 0; i < 50; i++)
                    {
                        Vector3 before = At(HumanBodyBones.LeftFoot), hand = At(HumanBodyBones.LeftHand);
                        rig.Legs.Tick(next, 0, 1 / 60f);
                        rig.Rest(default, default);
                        hands.Stand(rig.Legs);
                        hands.Tick(1 / 60f);
                        if (i == 0) continue;
                        Assert.Less(Vector3.Distance(before, At(HumanBodyBones.LeftFoot)), .05f, "No jump");
                        Assert.Less(Vector3.Distance(hand, At(HumanBodyBones.LeftHand)), .1f, "No jump");
                        Assert.AreEqual(.44f, Vector3.Distance(At(HumanBodyBones.LeftUpperLeg), At(HumanBodyBones.LeftLowerLeg)), .0005f);
                    }
                }
                Hold(Stance.Flat);
                Hold(stance);
                float drop = hips.y - At(HumanBodyBones.Hips).y;
                Assert.Greater(drop, .3f);
                Assert.AreEqual(-drop * scale, rig.Legs.Lowered, .001f);
                Assert.AreEqual(drop, head.y - At(HumanBodyBones.Head).y, .03f, "The back stays upright");
                Assert.Less(Quaternion.Angle(facing, model.Animator.GetBoneTransform(HumanBodyBones.Head).rotation), .1f);
                foreach (bool left in new[] { true, false })
                {
                    int side = left ? 0 : 1;
                    Vector3 hip = At(HumanBodyBones.LeftUpperLeg + side), knee = At(HumanBodyBones.LeftLowerLeg + side), ankle = At(HumanBodyBones.LeftFoot + side);
                    Assert.AreEqual(foot.y, ankle.y, .0005f, "Feet on the floor");
                    Assert.AreEqual(hip.y, knee.y, .03f, "Level thighs");
                    Assert.Greater(knee.z, hip.z + .4f);
                    Assert.AreEqual(knee.x, ankle.x, .001f);
                    float outward = (knee.x - hip.x) * (left ? -1 : 1);
                    Assert.AreEqual(stance == Stance.SitOpen, outward > .08f);
                    var hand = At(HumanBodyBones.LeftHand + side);
                    float along = Mathf.InverseLerp(hip.z, knee.z, hand.z);
                    Assert.That(along, Is.InRange(.1f, .6f));
                    Assert.AreEqual(Mathf.Lerp(hip.x, knee.x, along), hand.x, .02f);
                    Assert.That(hand.y - Mathf.Lerp(hip.y, knee.y, along), Is.InRange(.05f, .15f), "On the thigh");
                }
                // Shoulder and elbow share the turn that brings the palm down.
                foreach (bool left in new[] { true, false })
                {
                    int side = left ? 0 : 1;
                    float shoulder = Turned(HumanBodyBones.LeftUpperArm + side, HumanBodyBones.LeftLowerArm + side);
                    float elbow = Turned(HumanBodyBones.LeftLowerArm + side, HumanBodyBones.LeftHand + side);
                    TestContext.WriteLine($"{stance} {shoulder:F0} {elbow:F0}");
                    Assert.That(shoulder, Is.InRange(30, 60));
                    Assert.Less(elbow, 60);
                    Assert.Less(Vector3.Dot((left ? hands.Left : hands.Right).Normal, Vector3.up), -.9f, "Palms lie on the thighs");
                }
                // The bones of this skeleton have no turn of their own in the bind pose.
                float Turned(HumanBodyBones id, HumanBodyBones next)
                {
                    var bone = model.Animator.GetBoneTransform(id);
                    var reach = model.Animator.GetBoneTransform(next).localPosition.normalized;
                    return Quaternion.Angle(Quaternion.FromToRotation(reach, bone.localRotation * reach), bone.localRotation);
                }
                foreach (var id in new[] { HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand })
                {
                    Vector3 l = At(id) - At(HumanBodyBones.LeftUpperArm), r = At(id + 1) - At(HumanBodyBones.RightUpperArm);
                    Assert.Less(Vector3.Distance(new Vector3(-l.x, l.y, l.z), r), .005f, "Both arms alike");
                }
                Hold(Stance.Flat);
                Assert.Zero(rig.Legs.Lowered);
                Assert.Less(Vector3.Distance(foot, At(HumanBodyBones.LeftFoot)), .0001f);
                Assert.Less(Vector3.Distance(head, At(HumanBodyBones.Head)), .0001f);
            }
            finally
            {
                model.Dispose();
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(avatar);
            }
        }

        [TestCase(Stance.SitCrossed, 0, 1)]
        [TestCase(Stance.SitCrossed, 130, .7f)]
        [TestCase(Stance.SitKneesIn, 40, 1)]
        public void LegsLieOnEachOtherByTheirOwnSize(Stance stance, float turn, float scale)
        {
            var source = new GameObject("Folded");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            source.AddComponent<Animator>().avatar = avatar;
            var model = PrefabAdapter.Create(source);
            try
            {
                var top = model.Root.transform;
                top.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, turn, 0));
                top.localScale = Vector3.one * scale;
                var rig = new FaceRig(model, top.forward);
                rig.Bind(new FaceProfile());
                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.5f);
                hands.Relax();
                Vector3 At(HumanBodyBones id) => top.InverseTransformPoint(model.Animator.GetBoneTransform(id).position);
                float floor = At(HumanBodyBones.LeftFoot).y, last = 0;
                foreach (float size in new[] { .05f, .1f })
                {
                    rig.Legs.Size = new LegSize { Front = size, Back = size, Inner = size, Shin = size };
                    for (int i = 0; i < 50; i++)
                    {
                        rig.Legs.Tick(stance, 0, 1 / 60f);
                        rig.Rest(default, default);
                        hands.Stand(rig.Legs);
                        hands.Tick(1 / 60f);
                    }
                    Vector3 l = At(HumanBodyBones.LeftLowerLeg), r = At(HumanBodyBones.RightLowerLeg);
                    Vector3 lf = At(HumanBodyBones.LeftFoot), rf = At(HumanBodyBones.RightFoot);
                    Assert.AreEqual(floor, lf.y, .0005f, "The left foot stays on the floor");
                    if (stance == Stance.SitKneesIn)
                    {
                        Assert.AreEqual(floor, rf.y, .0005f);
                        Assert.Greater(r.x - l.x, last + .02f, "Thicker legs keep the knees further apart");
                        Assert.Greater(rf.x - lf.x, r.x - l.x);
                        last = r.x - l.x;
                        continue;
                    }
                    Assert.Greater(r.y, l.y + last + .02f, "Thicker legs lie higher");
                    last = r.y - l.y;
                    Assert.Greater(rf.y, floor + .02f, "The right foot hangs");
                    Assert.Less(r.x, l.x, "The knee is past the other one");
                    Assert.Less(rf.x, lf.x);
                    Vector3 lh = At(HumanBodyBones.LeftHand), rh = At(HumanBodyBones.RightHand);
                    Assert.Greater(rh.y, lh.y, "The right hand is on top");
                    Assert.Less(Vector3.Distance(lh, rh), .2f);
                }
            }
            finally
            {
                model.Dispose();
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(avatar);
            }
        }

        // A flat front this far before the shoulders, on a bone of its own like breasts or a collar.
        [TestCase("Chest", 0, 0)]
        [TestCase("Chest", .2f, .2f)]
        [TestCase("Head", .2f, 0)]
        public void FoldedArmsLieOnTheChestNotInIt(string parent, float depth, float expected)
        {
            var source = new GameObject("Folded arms");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            source.AddComponent<Animator>().avatar = avatar;
            var holder = source.GetComponentsInChildren<Transform>().Single(t => t.name == parent);
            var bone = new GameObject("Front").transform;
            bone.SetParent(holder, false);
            var skin = new GameObject("Skin").AddComponent<SkinnedMeshRenderer>();
            skin.transform.SetParent(source.transform, false);
            var shoulder = source.GetComponentsInChildren<Transform>().Single(t => t.name == "LeftUpperArm").position.y;
            var points = (from x in Enumerable.Range(0, 18) from y in Enumerable.Range(0, 28)
                select new Vector3(-.17f + x * .02f, shoulder - y * .02f, depth)).ToArray();
            var mesh = new Mesh { vertices = points, triangles = new[] { 0, 1, 2 },
                boneWeights = points.Select(_ => new BoneWeight { weight0 = 1 }).ToArray(),
                bindposes = new[] { bone.worldToLocalMatrix * source.transform.localToWorldMatrix } };
            skin.sharedMesh = mesh;
            skin.bones = new[] { bone };
            var model = PrefabAdapter.Create(source);
            try
            {
                var rig = new FaceRig(model, Vector3.forward);
                rig.Bind(new FaceProfile());
                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.5f, model.Root);
                hands.Relax();
                rig.Legs.Tick(Stance.ArmsFolded, 0, 0);
                rig.Rest(default, default);
                hands.Stand(rig.Legs);
                hands.Tick(1 / 60f);
                var chest = model.Animator.GetBoneTransform(HumanBodyBones.Chest).rotation;
                float Before(HumanoidHands.Arm arm, float along) => (Quaternion.Inverse(chest) *
                    (Vector3.Lerp(arm.Lower.position, arm.Hand.position, along) - (hands.Left.Upper.position + hands.Right.Upper.position) * .5f)).z;
                float least = Mathf.Min(Before(hands.Left, 1), Before(hands.Right, 1), Mathf.Min(Before(hands.Left, .6f), Before(hands.Right, .6f)));
                TestContext.WriteLine($"{parent} {depth}: {least * 1000:F0} mm");
                if (expected > 0) Assert.Greater(least, expected);
                else Assert.Less(least, .2f, "Nothing in the way");
                Assert.Greater(hands.Left.Hand.position.x, hands.Right.Hand.position.x, "Still crossed");
            }
            finally
            {
                model.Dispose();
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(avatar);
                Object.DestroyImmediate(mesh);
            }
        }

        // A skirt on the left only, this far outside the shoulder. Both arms open alike, and no more than needed.
        [TestCase(-1, false)]
        [TestCase(.12f, false)]
        [TestCase(3, true)]
        public void HangingArmsOpenAsFarAsTheClothesNeed(float width, bool most)
        {
            var source = new GameObject("Skirt");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            source.AddComponent<Animator>().avatar = avatar;
            Transform Find(string name) => source.GetComponentsInChildren<Transform>().Single(t => t.name == name);
            var bone = Find("Hips");
            var shoulder = Find("LeftUpperArm").position;
            float side = Mathf.Sign(shoulder.x);
            var skin = new GameObject("Skin").AddComponent<SkinnedMeshRenderer>();
            skin.transform.SetParent(source.transform, false);
            var points = (from z in Enumerable.Range(0, 9) from y in Enumerable.Range(0, 60)
                select new Vector3(shoulder.x + side * width * .3f, shoulder.y - y * .02f, shoulder.z - .08f + z * .02f)).ToArray();
            var mesh = new Mesh { vertices = points, triangles = new[] { 0, 1, 2 },
                boneWeights = points.Select(_ => new BoneWeight { weight0 = 1 }).ToArray(),
                bindposes = new[] { bone.worldToLocalMatrix * source.transform.localToWorldMatrix } };
            skin.sharedMesh = mesh;
            skin.bones = new[] { bone };
            var model = PrefabAdapter.Create(source);
            try
            {
                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.5f, model.Root);
                hands.Relax();
                float Open(HumanoidHands.Arm arm) => Vector3.Angle(arm.Lower.position - arm.Upper.position, Vector3.down);
                float left = Open(hands.Left), clear = Mathf.Abs(hands.Left.Hand.position.x - hands.Left.Upper.position.x) - width * .3f;
                TestContext.WriteLine($"{width}: {left:F1} degrees, {clear * 1000:F0} mm");
                Assert.AreEqual(left, Open(hands.Right), .1f, "Both sides alike");
                if (width < 0) Assert.AreEqual(HumanoidHands.Arm.LeastSpread, left, .1f);
                else if (most) Assert.AreEqual(HumanoidHands.Arm.MostSpread, left, .1f);
                else
                {
                    Assert.That(left, Is.InRange(HumanoidHands.Arm.LeastSpread, HumanoidHands.Arm.MostSpread - 1));
                    Assert.That(clear, Is.InRange(0, .08f), "Beside the skirt, neither in it nor far off");
                }
            }
            finally
            {
                model.Dispose();
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(avatar);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
