using NUnit.Framework;
using UnityEngine;
using VRM;

namespace Studio.Validation.Tests
{
    public class VrmPhysicsTests
    {
        GameObject model;
        Animator animator;

        [SetUp]
        public void Create()
        {
            model = new GameObject("Synthetic");
            animator = model.AddComponent<Animator>();
        }

        [TestCase(30)]
        [TestCase(144)]
        public void DefaultSpringSettlesAfterTurning(int fps)
        {
            var first = Strand("Hair");
            var end = first.GetChild(0);
            for (int i = 0; i < 8; i++)
            {
                var next = new GameObject("strand").transform;
                next.SetParent(end, false);
                next.localPosition = Vector3.down * .06f;
                end = next;
            }
            model.AddComponent<VRMSpringBone>().RootBones.Add(first);
            var motion = VrmPhysics.Build(model, animator);
            var rest = end.position;
            float peak = 0;
            for (int i = 0; i <= fps * 3; i++)
            {
                float t = (float)i / fps;
                model.transform.rotation = Quaternion.Euler(0, 0, t < 1 ? 40 * Mathf.Sin(t * Mathf.PI * 2) : 0);
                motion.Tick(1f / fps);
                if (t > 2.5f) peak = Mathf.Max(peak, Vector3.Distance(end.position, rest));
            }
            Assert.Less(peak, .005f);
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(model);

        Transform Strand(string name)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(model.transform, false);
            var tip = new GameObject("end").transform;
            tip.SetParent(bone, false);
            tip.localPosition = Vector3.down * .1f;
            return bone;
        }

        [Test]
        public void EmptyGroupsUseOnlyRecognisedSkinBones()
        {
            var empty = model.AddComponent<VRMSpringBone>();
            var tail = Strand("Tail");
            model.AddComponent<SkinnedMeshRenderer>().bones = new[] { tail, Strand("Mystery") };
            var motion = VrmPhysics.Build(model, animator);
            Assert.False(empty.enabled);
            Assert.AreEqual(1, motion.Count);
            Assert.True(motion.HasSource(MotionPart.Tail, true));
            Assert.AreEqual(1, tail.childCount);
        }

        [Test]
        public void AuthoredAndAutomaticHairCanCoexistWithoutReactivatingDisabledChains()
        {
            var authored = Strand("Hair_L");
            var inferred = Strand("Hair_R");
            var excluded = Strand("CatEar");
            model.AddComponent<SkinnedMeshRenderer>().bones = new[] { authored, inferred, excluded };
            var spring = model.AddComponent<VRMSpringBone>();
            spring.RootBones.Add(authored);
            spring.m_gravityDir = Vector3.right;
            spring.m_gravityPower = .5f;
            var disabled = model.AddComponent<VRMSpringBone>();
            disabled.RootBones.Add(excluded);
            disabled.enabled = false;

            var motion = VrmPhysics.Build(model, animator);
            Assert.False(spring.enabled || disabled.enabled);
            Assert.True(motion.HasSource(MotionPart.Hair, false));
            Assert.True(motion.HasSource(MotionPart.Hair, true));
            Assert.False(motion.Has(MotionPart.Ears));
            motion.Settings = OutfitPhysics.Defaults();
            motion.Tick(.02f);
            model.transform.rotation = Quaternion.Euler(0, 0, 30);
            motion.Tick(.02f);
            Assert.Greater(Quaternion.Angle(inferred.localRotation, Quaternion.identity), 5);
            motion.Settings.automaticOff = true;
            model.transform.rotation = Quaternion.identity;
            for (int i = 0; i < 100; i++) motion.Tick(.02f);
            Assert.AreEqual(Quaternion.identity, inferred.localRotation);
            Assert.AreEqual(Quaternion.identity, excluded.localRotation);
            Assert.Greater(authored.GetChild(0).position.x, .01f);
            Assert.True(motion.HasActive(MotionPart.Hair));
            motion.Reset();
            Assert.AreEqual(Quaternion.identity, authored.localRotation);
        }

        [Test]
        public void ReferenceCenterCarriesBothSamplesAndAuthoredSpheresDeflectTheTip()
        {
            var bone = Strand("Tail");
            var spring = model.AddComponent<VRMSpringBone>();
            spring.RootBones.Add(bone);
            spring.m_center = model.transform;
            var group = model.AddComponent<VRMSpringBoneColliderGroup>();
            group.Colliders = new[] { new VRMSpringBoneColliderGroup.SphereCollider
                { Offset = new Vector3(-.02f, -.1f, 0), Radius = .03f } };
            spring.ColliderGroups = new[] { null, group };
            var motion = VrmPhysics.Build(model, animator);
            motion.Settings = OutfitPhysics.Defaults();
            motion.Settings.collisionsOff = true;
            motion.Tick(.02f);
            model.transform.rotation = Quaternion.Euler(0, 0, 45);
            model.transform.position = Vector3.right * .1f;
            motion.Tick(.02f);
            Assert.Less(Quaternion.Angle(bone.localRotation, Quaternion.identity), .1f);
            motion.Settings.collisionsOff = false;
            for (int i = 0; i < 60; i++) motion.Tick(.02f);
            Assert.Greater(Quaternion.Angle(bone.localRotation, Quaternion.identity), 5);
        }
    }
}
