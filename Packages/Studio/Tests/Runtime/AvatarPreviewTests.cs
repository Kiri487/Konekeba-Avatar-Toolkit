using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Studio.Validation.Tests
{
    public class AvatarPreviewTests
    {
        [Test]
        public void SyntheticCycle()
        {
            var clock = new FixedClock();
            var signal = new SyntheticBlink(clock);
            for (int i = 0; i < 2; i++)
            {
                foreach (float expected in new[] {0f, .5f, 1f, 0f})
                {
                    Assert.AreEqual(expected, signal.Tick(), .0001f);
                    clock.Advance(.125);
                }
                clock.Advance(1.5);
            }
        }

        // A valid Humanoid without finger bones must still support the eye controls.
        internal static Avatar Skeleton(GameObject root, bool shoulders = false,
            float upperLength = .3f, float lowerLength = .26f, float halfWidth = .17f, float headHeight = .15f,
            bool fullHands = false, float boneRoll = 0, bool omitIndex = false, float eyeSpan = 0)
        {
            var human = new List<HumanBone>();
            Transform Add(Transform parent, string name, float x, float y)
            {
                var joint = new GameObject(name).transform;
                joint.SetParent(parent, false);
                joint.localPosition = new Vector3(x, y, 0);
                human.Add(new HumanBone { boneName = name, humanName = name,
                    limit = new HumanLimit { useDefaultValues = true } });
                return joint;
            }
            var hips = Add(root.transform, "Hips", 0, 1);
            var spine = Add(hips, "Spine", 0, .2f);
            var chest = Add(spine, "Chest", 0, .2f);
            var neck = Add(chest, "Neck", 0, .15f);
            var head = Add(neck, "Head", 0, headHeight - .05f);
            if (eyeSpan > 0)
            {
                Add(head, "LeftEye", -eyeSpan*.5f, eyeSpan*.2f);
                Add(head, "RightEye", eyeSpan*.5f, eyeSpan*.2f);
            }
            foreach (int side in new[] {-1, 1})
            {
                string s = side < 0 ? "Left" : "Right";
                var leg = Add(hips, s + "UpperLeg", .1f * side, -.05f);
                var shin = Add(leg, s + "LowerLeg", 0, -.44f);
                Add(shin, s + "Foot", 0, -.44f);
                var arm = shoulders
                    ? Add(Add(chest, s + "Shoulder", .05f * side, .1f), s + "UpperArm", (halfWidth - .05f) * side, 0)
                    : Add(chest, s + "UpperArm", .17f * side, .1f);
                var elbow = Add(arm, s + "LowerArm", upperLength * side, 0);
                var hand = Add(elbow, s + "Hand", lowerLength * side, 0);
                if (fullHands)
                {
                    foreach (string digit in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                    {
                        if (side < 0 && omitIndex && digit == "Index") continue;
                        float z = digit == "Thumb" ? .034f : digit == "Index" ? .021f :
                            digit == "Middle" ? .007f : digit == "Ring" ? -.007f : -.021f;
                        string name = s + " " + digit + " ";
                        var p = Add(hand, name + "Proximal", (digit == "Thumb" ? .035f : .08f)*side, 0);
                        p.localPosition += Vector3.forward*z;
                        p.localRotation = Quaternion.Euler(boneRoll, 0, 0);
                        var m = Add(p, name + "Intermediate", .033f*side, 0);
                        m.localRotation = Quaternion.Euler(-boneRoll*2, 0, 0);
                        Add(m, name + "Distal", .023f*side, 0);
                    }
                }
                else if (shoulders)
                {
                    Add(hand, s + " Index Proximal", .08f * side, 0).localPosition += Vector3.forward * .02f;
                    Add(hand, s + " Little Proximal", .08f * side, 0).localPosition -= Vector3.forward * .02f;
                }
            }
            return AvatarBuilder.BuildHumanAvatar(root, new HumanDescription
            {
                human = human.ToArray(),
                skeleton = root.GetComponentsInChildren<Transform>().Select(t => new SkeletonBone
                {
                    name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale
                }).ToArray(),
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f
            });
        }

        [Test]
        public void ShoulderAndRootDriveOnlyTheBoundCopyAndKeepManualTargetsRelative()
        {
            var source = new GameObject("Shoulders");
            Avatar avatar = null;
            try
            {
                avatar = Skeleton(source, true);
                var animator = source.AddComponent<Animator>();
                animator.avatar = avatar;
                using var model = PrefabAdapter.Create(source);
                var rig = new FaceRig(model, Vector3.forward);
                rig.Bind(new FaceProfile());
                Assert.True(rig.Shoulders.HasLeft && rig.Shoulders.HasRight);
                var hands = new HumanoidHands(model.Animator);
                hands.Bind(1.6f);
                var root = model.Root.transform;
                var left = hands.Left.Upper;
                var right = hands.Right.Upper;
                var rest = left.localRotation;
                var baseLeft = left.position;
                var baseRight = right.position;
                var origin = root.position;
                var values = new float[FaceMotion.Size];
                var shift = new Vector3(.4f, .2f, 0) * hands.Width;
                for (int i = 0; i < 20; i++)
                {
                    rig.Apply(values, default, new ShoulderOutput(18, 0, .4f, .2f));
                    hands.Tick(.02f);
                }
                Assert.Less(Vector3.Distance(origin + shift, root.position), .0001f);
                Assert.Less(Vector3.Distance(baseRight + shift, right.position), .0001f);
                Assert.Greater(left.position.y, baseLeft.y + shift.y + .02f);
                Assert.Less(Quaternion.Angle(rest, left.localRotation), .1f);
                Assert.Less(hands.Left.Error, .0001f);
                Assert.AreEqual(Vector3.zero, source.transform.position);
                hands.Select(HandPose.Together);
                var translatedGoal = hands.Left.Target.position;
                for (int i = 0; i < 180; i++) hands.Tick(.02f);
                Assert.True(hands.Contact);
                rig.Reset();
                hands.Select(HandPose.Together);
                Assert.Less(Vector3.Distance(translatedGoal - shift, hands.Left.Target.position), .0001f);
                Assert.AreEqual(origin, root.position);
                Assert.Less(Vector3.Distance(baseLeft, left.position), .0001f);
            }
            finally
            {
                Object.Destroy(source);
                Object.Destroy(avatar);
            }
        }

        [Test]
        public void IrisLinkRestoresThePreviewOnRebindAndLeavesSourceAlone()
        {
            var source = new GameObject("Synthetic");
            var mesh = new Mesh { vertices = new[] { Vector3.zero } };
            Avatar avatar = null;
            try
            {
                avatar = Skeleton(source);
                source.AddComponent<Animator>().avatar = avatar;
                foreach (var name in new[] { "eye_small", "eye_open_left", "eye_open_right" })
                    mesh.AddBlendShapeFrame(name, 100, new[] { Vector3.up }, null, null);
                var skin = source.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = mesh;
                skin.SetBlendShapeWeight(0, 10);
                using var model = PrefabAdapter.Create(source);
                var copy = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
                var rig = new FaceRig(model, Vector3.forward);
                var profile = new FaceProfile();
                rig.Bind(profile);
                var values = new float[FaceMotion.Size];
                values[(int)FaceChannel.EyeWideLeft] = values[(int)FaceChannel.EyeWideRight] = 1;
                rig.Apply(values);
                Assert.AreEqual(70, copy.GetBlendShapeWeight(0));
                Assert.AreEqual(10, skin.GetBlendShapeWeight(0));
                profile.rules[(int)FaceChannel.EyeWideRight].key = FaceMap.Disabled;
                rig.Bind(profile);
                rig.Apply(values);
                Assert.AreEqual(10, copy.GetBlendShapeWeight(0));
            }
            finally
            {
                Object.Destroy(source);
                Object.Destroy(avatar);
                Object.Destroy(mesh);
            }
        }

        [Test]
        public void TorsoAndAmplifiedHeadComposeOnceAndRestoreTheCopy()
        {
            var source = new GameObject("Seated");
            Avatar avatar = null;
            try
            {
                avatar = Skeleton(source);
                var animator = source.AddComponent<Animator>();
                animator.avatar = avatar;
                var original = animator.GetBoneTransform(HumanBodyBones.Spine);
                var originalRotation = original.localRotation;
                using var model = PrefabAdapter.Create(source);
                using var session = new FaceSession(model, Vector3.forward, new FixedClock(),
                    new FaceStore(Path.GetTempPath()));
                var rig = session.Rig;
                Assert.AreEqual(2, rig.Torso.Count);
                Assert.False(rig.Shoulders.HasLeft);
                Assert.False(rig.Shoulders.HasRight);
                rig.Shoulders.Apply(new ShoulderOutput(12, 15, 0, 0));
                var hips = model.Animator.GetBoneTransform(HumanBodyBones.Hips);
                var spine = model.Animator.GetBoneTransform(HumanBodyBones.Spine);
                var position = hips.position;
                var rest = spine.localRotation;
                var values = new float[FaceMotion.Size];
                values[(int)FaceChannel.Yaw] = 40.5f;
                var delta = new TorsoAngles(12, 30, -15);
                for (int i = 0; i < 60; i++) rig.Apply(values, delta);
                Assert.Less(Quaternion.Angle(rig.Head.Inherited, Quaternion.Euler(12, 30, -15)), .1f);
                Assert.Less(Quaternion.Angle(rig.Head.Actual, Quaternion.Euler(0, 40.5f, 0)), .1f);
                Assert.Greater(Quaternion.Angle(rest, spine.localRotation), 5);
                Assert.AreEqual(position, hips.position);
                Assert.AreEqual(originalRotation, original.localRotation);
                rig.Apply(values);
                Assert.Less(Quaternion.Angle(rest, spine.localRotation), .1f);
                rig.Apply(values, delta);
                session.Close();
                Assert.Less(Quaternion.Angle(rig.Head.Inherited, Quaternion.identity), .1f);
                Assert.Less(Quaternion.Angle(rig.Head.Actual, Quaternion.identity), .1f);
            }
            finally
            {
                Object.Destroy(source);
                Object.Destroy(avatar);
            }
        }

        [Test]
        public void GuideAutoSavesRestoresAndKeepsFilesOnCancelOrTimeout()
        {
            var source = new GameObject("Calibration");
            Avatar avatar = null;
            string dir = Path.Combine(Path.GetTempPath(), "StudioGuide-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                avatar = Skeleton(source);
                source.AddComponent<Animator>().avatar = avatar;
                var clock = new FixedClock();
                var store = new FaceStore(dir);
                using var model = PrefabAdapter.Create(source);
                using var session = new FaceSession(model, Vector3.forward, clock, store);
                session.Open();
                session.Motion.Calibration.neutral[1] = .25f;
                session.SelectSource(true);
                Assert.False(session.Camera.Active);
                Assert.AreEqual(0, session.Motion.Calibration.neutral[1]);
                session.BeginCapture(0);
                Assert.False(session.Calibrating);
                var frame = new float[FaceGeometry.SampleSize];
                frame[(int)FaceChannel.MouthTiltLeft] = frame[(int)FaceChannel.MouthTiltRight] = .5f;
                var neutral = new FaceCapture(0, true);
                for (int i = 0; i < 12; i++) neutral.Add(i / 30d, frame, 1);
                session.Motion.Calibration = neutral.Finish(session.Motion.Calibration);
                session.Reset();
                Assert.True(session.Motion.Calibration.sideNeutral);
                session.SelectSource(false);
                Assert.False(session.Motion.Calibration.sideNeutral);
                session.SelectSource(true);
                Assert.True(session.Motion.Calibration.sideNeutral);
                session.SelectSource(false);
                Assert.AreEqual(.25f, session.Motion.Calibration.neutral[1]);
                session.BeginCapture(0);
                Assert.True(session.Calibrating);
                session.Reset();
                Assert.False(session.Calibrating);
                Assert.AreEqual(0, session.Motion.Output[(int)FaceChannel.EyeBlinkLeft]);
                void CompleteStep()
                {
                    session.BeginCapture(session.Stage);
                    for (int i = 0; i < 40; i++)
                    {
                        clock.Advance(.033);
                        session.Tick(.033f);
                    }
                    StringAssert.StartsWith("Success", session.Message);
                }
                CompleteStep();
                session.SelectGuide(1);
                session.Skip();
                Assert.AreEqual(FaceCapture.CloseBoth, session.Stage);
                CompleteStep();
                Assert.AreEqual(3, session.Stage);
                int left = (int)FaceChannel.EyeBlinkLeft;
                Assert.AreEqual(.8f, session.Motion.Calibration.peak[left]);
                string file = Directory.GetFiles(dir, "*.json").Single();
                var saved = File.ReadAllText(file);
                session.BeginCapture(session.Stage);
                session.CancelCapture();
                Assert.False(session.Calibrating);
                session.BeginCapture(session.Stage);
                clock.Advance(5);
                session.Tick(.033f);
                StringAssert.StartsWith("Retry recommended", session.Message);
                Assert.AreEqual(saved, File.ReadAllText(file));
                session.RestorePrevious();
                Assert.Zero(session.Motion.Calibration.peak[left]);
                using var reload = new FaceSession(model, Vector3.forward, clock, store);
                reload.Open();
                Assert.Zero(reload.Motion.Calibration.peak[left]);
                reload.RestorePrevious();
                Assert.AreEqual(.8f, reload.Motion.Calibration.peak[left]);
                reload.SelectSource(true);
                Assert.Zero(reload.Motion.Calibration.peak[left]);
                Assert.False(reload.Camera.Active);
                reload.SelectSource(false);
                session.SelectGuide(2);
                CompleteStep();
                Assert.AreEqual(1, session.Stage);
            }
            finally
            {
                Object.Destroy(source);
                Object.Destroy(avatar);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator ReloadRebindsAndInvalidSourceKeepsLastInstance()
        {
            var original = AvatarPreview.OpenPrefab;
            var source = new GameObject("Synthetic");
            var camera = new GameObject("Test camera");
            Avatar avatar = null;
            Mesh mesh = null;
            try
            {
                avatar = Skeleton(source);
                Assert.True(avatar && avatar.isValid && avatar.isHuman);
                source.AddComponent<Animator>().avatar = avatar;
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.SetParent(source.transform, false);
                var face = new GameObject("Eyes");
                face.transform.SetParent(source.transform, false);
                var skin = face.AddComponent<SkinnedMeshRenderer>();
                skin.enabled = false;
                mesh = new Mesh { vertices = new[] { Vector3.zero } };
                mesh.AddBlendShapeFrame("blink_l", 100, new[] { Vector3.up }, null, null);
                skin.sharedMesh = mesh;
                skin.SetBlendShapeWeight(0, 30);
                source.transform.position = Vector3.right * 20;
                IAvatarBinding current = null;
                AvatarPreview.OpenPrefab = () => current = PrefabAdapter.Create(source);
                var preview = camera.AddComponent<PoseInputTests.PlainPreview>();
                yield return null;
                yield return null;
                StringAssert.StartsWith("Prefab", preview.Status);
                Assert.IsNull(preview.Hands);
                var first = current.Root;
                var copy = first.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.False(copy.enabled);
                preview.Manual(.5f, 0);
                yield return null;
                yield return null;
                Assert.AreEqual(65, copy.GetBlendShapeWeight(0));
                Assert.AreEqual(30, skin.GetBlendShapeWeight(0));
                preview.ToggleFace(true);
                var session = preview.TrackingFace;
                Assert.True(session.Motion.MirrorMotion);
                session.Motion.MirrorMotion = false;
                Assert.True(session.Active);
                Assert.False(session.Webcam);
                Assert.False(session.Camera.Active);
                preview.SelectSource(99);
                yield return null;
                yield return null;
                StringAssert.StartsWith("Kept previous", preview.Status);
                Assert.True(first.activeInHierarchy);
                preview.RequestLoad();
                yield return null;
                yield return null;
                Assert.False(first);
                Assert.False(session.Active);
                Assert.True(preview.TrackingFace.Active);
                Assert.False(preview.TrackingFace.Camera.Active);
                Assert.AreNotSame(session.Rig, preview.TrackingFace.Rig);
                Assert.False(preview.TrackingFace.Motion.MirrorMotion);
                var second = current.Root;
                Assert.AreEqual(30, second.GetComponentInChildren<SkinnedMeshRenderer>().GetBlendShapeWeight(0));
                preview.enabled = false;
                yield return null;
                Assert.False(second);
            }
            finally
            {
                AvatarPreview.OpenPrefab = original;
                Object.Destroy(camera);
                Object.Destroy(source);
                Object.Destroy(mesh);
                Object.Destroy(avatar);
            }
        }
    }
}
