using System.Collections;
using UnityEngine;
using UnityEngine.TestTools;
using NUnit.Framework;

namespace Studio.Tests
{
    public class PalmTests
    {
        GameObject root;
        PalmRig rig;
        Camera camera;
        RenderTexture texture;
        int seen;
        Vector3 captured;
        readonly Vector3 center = Vector3.forward * .18f;

        [SetUp]
        public void Setup()
        {
            root = new GameObject("Short arms");
            rig = root.AddComponent<PalmRig>();
            rig.Left = new PalmRig.Arm(root.transform, "Left", Vector3.left*.14f, .15f, .13f, Vector3.right*.03f);
            rig.Right = new PalmRig.Arm(root.transform, "Right", Vector3.right*.14f, .13f, .12f, Vector3.left*.04f);
            camera = root.AddComponent<Camera>();
            camera.cullingMask = 0;
            texture = new RenderTexture(16, 16, 16);
            camera.targetTexture = texture;
            Camera.onPreCull += Observe;
        }

        void Observe(Camera current)
        {
            if (current != camera) return;
            seen = Time.frameCount;
            captured = rig.Left.Palm.position;
        }

        [TearDown]
        public void Cleanup()
        {
            Camera.onPreCull -= Observe;
            camera.targetTexture = null;
            texture.Release();
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(root);
        }

        void Check(Vector3 l, Vector3 r)
        {
            Assert.AreEqual(rig.TargetFrame, rig.AppliedFrame);
            Assert.AreEqual(rig.TargetFrame, seen);
            Assert.AreEqual(rig.Left.Palm.position, captured);
            Assert.Less(Vector3.Distance(l, captured), .0001f);
            Assert.Less(Vector3.Distance(r, rig.Right.Palm.position), .0001f);
            foreach (var arm in new[] { rig.Left, rig.Right })
            {
                Assert.AreEqual(arm.Upper, Vector3.Distance(arm.Shoulder.position, arm.Elbow.position), .0001f);
                Assert.AreEqual(arm.Lower, Vector3.Distance(arm.Wrist.position, arm.Elbow.position), .0001f);
                Assert.Less(Vector3.Distance(arm.Wrist.position + arm.Offset, arm.Palm.position), .0001f);
            }
        }

        [UnityTest]
        public IEnumerator ContactCrossReleaseAndPulse()
        {
            yield return null;
            var dx = Vector3.right * .01f;
            for (int i = 0; i < 10; i++)
            {
                rig.Prepare(center - dx, center + dx, true);
                yield return null;
                Assert.True(rig.Contact);
                Check(center, center);
                Assert.Less(rig.Left.Elbow.position.y, 0);
                Assert.Less(rig.Right.Elbow.position.y, 0);

                rig.Prepare(center - dx, center + dx, false);
                yield return null;
                Assert.False(rig.Contact);
                Check(center - dx, center + dx);

                rig.Prepare(center + dx, center - dx, true);
                yield return null;
                Assert.False(rig.Contact);
                Check(center + dx, center - dx);

                var pulse = center + Vector3.up*.05f;
                rig.Prepare(pulse, center, false);
                yield return null;
                Check(pulse, center);
                rig.Prepare(center, center, false);
                yield return null;
                Check(center, center);
            }
        }

        [UnityTest]
        public IEnumerator ReachLimits()
        {
            yield return null;
            rig.Prepare(Vector3.forward, Vector3.forward, true);
            yield return null;
            Assert.False(rig.Contact);
            foreach (var arm in new[] { rig.Left, rig.Right })
            {
                Assert.False(arm.Reachable);
                Assert.AreEqual(arm.Upper + arm.Lower, Vector3.Distance(arm.Shoulder.position, arm.Wrist.position), .0001f);
            }
            rig.Prepare(rig.Left.Shoulder.position + rig.Left.Offset, center, false);
            yield return null;
            Assert.AreEqual(.02f, Vector3.Distance(rig.Left.Shoulder.position, rig.Left.Wrist.position), .0001f);
        }

        [UnityTest]
        public IEnumerator SlowApproachHoldAndSeparation()
        {
            yield return null;
            float old = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60;
                for (int cycle = 0; cycle < 10; cycle++)
                {
                    for (int step = 10; step > 0; step--)
                    {
                        Vector3 offset = Vector3.right * (.006f * step);
                        rig.Prepare(center - offset, center + offset, false);
                        yield return null;
                        Assert.False(rig.Contact);
                        Check(center - offset, center + offset);
                    }
                    for (int step = 0; step < 120; step++)
                    {
                        rig.Prepare(center, center, true);
                        yield return null;
                        Assert.True(rig.Contact);
                        Check(center, center);
                    }
                    var away = Vector3.right * .06f;
                    rig.Prepare(center - away, center + away, true);
                    yield return null;
                    Assert.False(rig.Contact);
                    Check(center - away, center + away);
                }
            }
            finally { Time.captureDeltaTime = old; }
        }

        [Test]
        public void RejectsAnimationOwnership()
        {
            var animator = root.AddComponent<Animator>();
            foreach (var mode in new[] { AnimatorUpdateMode.Normal, AnimatorUpdateMode.AnimatePhysics })
            foreach (var cull in new[] { AnimatorCullingMode.AlwaysAnimate, AnimatorCullingMode.CullCompletely })
            {
                animator.updateMode = mode;
                animator.cullingMode = cull;
                Assert.Throws<System.NotSupportedException>(() => rig.Prepare(center, center, true));
            }
        }
    }
}
