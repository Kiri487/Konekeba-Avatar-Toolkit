#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        [UnityTest]
        public IEnumerator CharactersBreatheInTheirOwnWayWithAndWithoutTracking()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioMotion-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic breath");
            var host = new GameObject("Breath");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            UnityEditor.EditorWindow window = null;
            var pick = Type.GetType("Studio.Validation.MotionFiles, Studio.Editor", true).GetField("Pick");
            var originalPick = pick.GetValue(null);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                string guid = Guid.NewGuid().ToString("N");
                IAvatarBinding Open(string id)
                {
                    var next = UnityEngine.Object.Instantiate(source);
                    return new AvatarBinding(next, next.GetComponent<Animator>(), ExpressionBinding.Map(ExpressionBinding.Scan(next.transform), null),
                        () => UnityEngine.Object.Destroy(next), identity: "prefab-" + id);
                }
                AvatarPreview.OpenPrefab = () => Open(guid);
                AvatarPreview.OpenModel = Open;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Wait(.2);
                var first = preview.WornCharacter;
                Assert.AreEqual(50, preview.Breathing.depth);
                Assert.AreEqual(15, preview.Breathing.rate);

                float chest = 0, tilt = 0, legs = 0;
                IEnumerator Watch(double seconds)
                {
                    chest = tilt = legs = 0;
                    var animator = preview.Hands.Left.Hand.GetComponentInParent<Animator>();
                    var foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    var place = foot.position;
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        var head = preview.TrackingFace.Rig.Head;
                        chest = Mathf.Max(chest, Quaternion.Angle(Quaternion.identity, head.Inherited));
                        tilt = Mathf.Max(tilt, Quaternion.Angle(Quaternion.identity, head.Actual));
                        legs = Mathf.Max(legs, Vector3.Distance(place, foot.position));
                    }
                }
                preview.SetBreathing(100, 30);
                yield return Watch(3);
                Assert.AreEqual(3, chest, .2f);
                Assert.Less(tilt, .1f, "The head stays level");
                Assert.Less(legs, .0001f, "The feet stay in place");

                // Switching it off puts the model back exactly.
                preview.SetBreathing(0, 30);
                yield return Watch(.1);
                yield return Watch(.5);
                Assert.Less(chest, .05f);
                Assert.False(preview.TrackingFace.Rig.Torso.Driving);

                // The same breath below a tracked face.
                preview.SetBreathing(100, 30);
                preview.ToggleFace(true);
                yield return Watch(3);
                Assert.AreEqual(3, chest, .2f);

                // Without a face the eyes close after a while, and open again at once. An expression keeps its own.
                float Lid() => preview.TrackingFace.Rig.Map.Applied[(int)FaceChannel.EyeBlinkLeft];
                Assert.True(preview.Dozes);
                preview.TrackingFace.Demo = false;
                preview.TrackingFace.SimulateLoss = true;
                yield return Wait(2);
                Assert.AreEqual(FaceState.Lost, preview.TrackingFace.Motion.State);
                Assert.AreEqual(0, Lid(), .01f, "Looking away for a moment");
                yield return Wait(3.2);
                Assert.AreEqual(1, Lid(), .01f);
                preview.TrackingFace.SimulateLoss = false;
                yield return Wait(.4);
                Assert.AreEqual(0, Lid(), .01f);
                preview.SetDoze(false);
                preview.Blinks = false;
                preview.TrackingFace.SimulateLoss = true;
                yield return Wait(5.2);
                Assert.AreEqual(0, Lid(), .01f, "Switched off");
                preview.ToggleFace(false);

                // A copied character starts the same and changes on its own.
                Assert.True(BeCopy(preview));
                yield return Wait(.3);
                Assert.AreNotSame(first, preview.WornCharacter);
                Assert.AreEqual(100, preview.Breathing.depth);
                Assert.False(preview.Dozes);
                preview.SetBreathing(20, 10);
                Assert.AreEqual(100, first.breathing.depth);
                yield return Wait(.8);
                var stored = preview.Store.LoadWardrobe(out _);
                Assert.AreEqual(100, stored.characters.Single(c => c.id == first.id).breathing.depth);
                Assert.AreEqual(20, stored.characters.Single(c => c.id != first.id).breathing.depth);

                window = (UnityEditor.EditorWindow)ScriptableObject.CreateInstance(Type.GetType("Studio.Validation.StudioWindow, Studio.Editor", true));
                window.Show();
                window.position = new Rect(80, 80, 384, 680);
                yield return Wait(.5);
                var root = window.rootVisualElement;
                void Press(string id)
                {
                    var button = root.Q<Button>(id);
                    Assert.NotNull(button, id);
                    Assert.True(button.enabledInHierarchy, id);
                    using var submit = NavigationSubmitEvent.GetPooled();
                    submit.target = button;
                    button.SendEvent(submit);
                }
                Press("tab-6");
                yield return Wait(.3);
                Assert.True(root.Q("stand-0").ClassListContains("live"));
                Press("stand-3");
                Assert.AreEqual(Stance.ArmsFolded, preview.Stance);
                Assert.True(root.Q("stand-3").ClassListContains("live"));
                Assert.False(root.Q("stand-0").ClassListContains("live"));
                Assert.AreEqual(Stance.Flat, first.stance);
                yield return Wait(.8);
                Assert.AreEqual(Stance.ArmsFolded, preview.TrackingFace.Rig.Legs.Stance);
                Assert.AreEqual(Stance.ArmsFolded, preview.Store.LoadWardrobe(out _).characters.Single(c => c.id != first.id).stance);
                // Each stance has a key once it is given one, for all characters, and none that an expression uses.
                FakeKeys keys = null;
                preview.OpenKeys = k => keys = new FakeKeys { Keys = k };
                Hotkey Key(KeyCode code)
                {
                    Assert.True(Hotkey.TryCreate(code, 0, out var made));
                    return made;
                }
                Assert.True(preview.StanceKeysEnabled && !preview.HotkeysEnabled);
                foreach (Stance stance in Enum.GetValues(typeof(Stance)))
                {
                    Assert.AreEqual(0, preview.HotkeyFor(stance).key);
                    Assert.AreEqual("＋ 設定按鍵", root.Q<Button>("stand-" + (int)stance + "-key").text);
                }
                first.expressions.Add(new Expression { name = "Elsewhere", key = Key(KeyCode.F6) });
                Assert.False(preview.SetHotkey(Stance.Natural, Key(KeyCode.F6), out var owner));
                Assert.AreEqual("Elsewhere", owner.Expression.name);
                Assert.True(preview.SetHotkey(Stance.Natural, Key(KeyCode.F7), out _));
                Assert.False(preview.SetHotkey(Stance.HandOnHip, Key(KeyCode.F7), out owner));
                Assert.AreEqual(Stance.Natural, owner.Stance);
                Assert.False(preview.SetHotkey(HotkeySlot.NoExpression, Key(KeyCode.F7), out _));
                Assert.False(preview.SetHotkey(HotkeyAction.Pause, Key(KeyCode.F7), out _));
                Assert.AreEqual(HotkeyState.Ready, preview.StateOf(Stance.Natural));
                int natural = Array.FindIndex(keys.Keys, k => k.key != 0);
                for (int i = 0; i < 2; i++)
                {
                    keys.Down = natural;
                    yield return Wait(.2);
                    Assert.AreEqual(-1, keys.Down);
                    Assert.AreEqual(Stance.Natural, preview.Stance, "Pressing again keeps it");
                }
                yield return Wait(.2);
                Assert.AreEqual("F7", root.Q<Button>("stand-1-key").text);
                Assert.True(root.Q("stand-1").ClassListContains("live"));
                root.Q<Toggle>("stance-keys-on").value = false;
                Assert.True(keys.Closed);
                Assert.AreEqual(HotkeyState.Off, preview.StateOf(Stance.Natural));
                root.Q<Toggle>("stance-keys-on").value = true;
                preview.ResetHotkeys();
                Assert.AreEqual("F7", preview.Store.LoadDaily().stanceKeys[(int)Stance.Natural].ToString());
                // Read from the keyboard, with a word about a key in use.
                IEnumerator Read(KeyCode code)
                {
                    window.SendEvent(new Event { type = EventType.KeyDown, keyCode = code });
                    yield return Wait(.2);
                }
                Press("stand-2-key");
                yield return Wait(.2);
                Assert.AreEqual("請按下按鍵…", root.Q<Button>("stand-2-key").text);
                StringAssert.Contains("Esc", root.Q<Label>("motion-hint").text);
                StringAssert.DoesNotContain("Esc", root.Q<Label>("expression-hint").text);
                yield return Read(KeyCode.F6);
                StringAssert.Contains("Elsewhere（" + first.name, root.Q<Label>("motion-hint").text);
                yield return Read(KeyCode.F7);
                StringAssert.Contains("自然站", root.Q<Label>("motion-hint").text);
                yield return Read(KeyCode.F8);
                Assert.AreEqual("F8", preview.HotkeyFor(Stance.HandOnHip).ToString());
                Assert.AreEqual(Stance.Natural, preview.Stance, "Choosing a key does not switch the stance");
                Press("stand-2-clear");
                Assert.AreEqual(0, preview.HotkeyFor(Stance.HandOnHip).key);
                first.expressions.Clear();
                // Sitting down takes the camera along.
                float height = preview.transform.position.y;
                Press("stand-4");
                yield return Wait(.9);
                float lowered = preview.TrackingFace.Rig.Legs.Lowered;
                Assert.Less(lowered, -.2f);
                Assert.AreEqual(height + lowered, preview.transform.position.y, .0001f);
                Press("stand-0");
                yield return Wait(.9);
                Assert.AreEqual(height, preview.transform.position.y, .0001f);
                Assert.AreEqual(20, root.Q<Slider>("breath-depth").value);
                root.Q<Slider>("breath-rate").value = 24.3f;
                Assert.AreEqual(24, preview.Breathing.rate);
                Assert.AreEqual(20, preview.Breathing.depth);
                Press("breath-reset");
                Assert.AreEqual(20, preview.Breathing.depth, "Asked first");
                Press("question-yes");
                Assert.AreEqual(50, preview.Breathing.depth);
                Assert.AreEqual(15, preview.Breathing.rate);
                Assert.False(root.Q<Toggle>("doze").value);
                root.Q<Toggle>("doze").value = true;
                Assert.True(preview.Dozes);
                Assert.True(first.noDoze);
                yield return Wait(.3);
                Assert.AreEqual(DisplayStyle.None, root.Q("breath-reset").style.display.value, "Nothing to restore");

                // Everything stays within reach in the narrowest window, also beside a scroll bar.
                window.position = new Rect(80, 80, 320, 420);
                yield return Wait(.4);
                float edge = root.Q<ScrollView>("page-6").contentViewport.worldBound.xMax + .5f;
                foreach (var name in new[] { "stand-0-key", "stand-7-key", "motion-import" })
                    Assert.LessOrEqual(root.Q(name).worldBound.xMax, edge, name);
                Press("tab-0");
                yield return Wait(.4);
                VisualElement people = root.Q("characters"), clothes = root.Q("outfits");
                Assert.Greater(clothes.worldBound.yMin, people.worldBound.yMax - 1, "One line each");
                Assert.AreEqual(preview.WornOutfit.name, clothes.tooltip);
                window.position = new Rect(80, 80, 384, 680);
                yield return Wait(.4);
                Assert.AreEqual(people.worldBound.yMin, clothes.worldBound.yMin, .5f);
                Press("tab-6");
                yield return Wait(.3);

                // A failure nobody expected is told in the panel as well.
                pick.SetValue(null, (Func<string>)(() => "Broken\0.fbx"));
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("ArgumentException"));
                Press("motion-import");
                Assert.AreEqual("無法匯入檔案，詳見 Console。", root.Q<Label>("motion-notice").text);
                Assert.AreEqual(DisplayStyle.Flex, root.Q<Label>("motion-notice").style.display.value);
            }
            finally
            {
                pick.SetValue(null, originalPick);
                if (window) window.Close();
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.LoadHair = originalHair;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        // One second: both arms go from hanging to straight up, the knees bend, and the body turns by the given angle.
        static MotionClip Rise(GameObject source, float turn = 0)
        {
            using var handler = new HumanPoseHandler(source.GetComponent<Animator>().avatar, source.transform);
            var poses = new HumanPose[31];
            for (int i = 0; i < poses.Length; i++)
            {
                handler.GetHumanPose(ref poses[i]);
                float t = i / 30f;
                poses[i].bodyRotation = Quaternion.Euler(0, turn * t, 0) * poses[i].bodyRotation;
                poses[i].bodyPosition += Vector3.forward * t * 2;
                void Pull(string muscle, float to) => poses[i].muscles[Array.IndexOf(HumanTrait.MuscleName, muscle)] = to;
                foreach (var side in new[] { "Left ", "Right " })
                {
                    Pull(side + "Arm Down-Up", Mathf.Lerp(-.6f, 1, t));
                    Pull(side + "Upper Leg Front-Back", Mathf.Lerp(.6f, 0, t));
                    Pull(side + "Lower Leg Stretch", Mathf.Lerp(1, 0, t));
                }
            }
            return MotionClip.Create(poses, new float[poses.Length], new Vector4(.17f, .28f, .25f, .1f));
        }

        [UnityTest]
        public IEnumerator ImportedMotionsRunOnceOrStayAndBelongToEveryone()
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalModel = AvatarPreview.OpenModel;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioImported-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic movement");
            var host = new GameObject("Movement");
            host.SetActive(false);
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                string guid = Guid.NewGuid().ToString("N");
                IAvatarBinding Open(string id)
                {
                    var next = UnityEngine.Object.Instantiate(source);
                    return new AvatarBinding(next, next.GetComponent<Animator>(), ExpressionBinding.Map(ExpressionBinding.Scan(next.transform), null),
                        () => UnityEngine.Object.Destroy(next), identity: "prefab-" + id);
                }
                AvatarPreview.OpenPrefab = () => Open(guid);
                AvatarPreview.OpenModel = Open;
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                FakeKeys keys = null;
                preview.OpenKeys = k => keys = new FakeKeys { Keys = k };
                host.SetActive(true);
                IEnumerator Wait(double seconds)
                {
                    var end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                }
                yield return Wait(.2);
                Animator Model() => preview.Hands.Left.Hand.GetComponentInParent<Animator>();
                Vector3 At(HumanBodyBones id) => Model().transform.InverseTransformPoint(Model().GetBoneTransform(id).position);
                float Hand() => At(HumanBodyBones.LeftHand).y - At(HumanBodyBones.LeftUpperArm).y;
                float Foot() => Mathf.Min(At(HumanBodyBones.LeftFoot).y, At(HumanBodyBones.RightFoot).y);
                float floor = Foot(), hips = At(HumanBodyBones.Hips).y;
                var clip = Rise(source);
                var rise = preview.AddMotion("Rise", clip);
                Assert.AreEqual("Rise 2", preview.AddMotion("Rise", Rise(source, 180)).name);
                var turn = preview.Motions[1];
                Assert.False(rise.loop || rise.breath);
                preview.SetStance(Stance.SitUpright);
                preview.SetBreathing(100, 30);
                yield return Wait(.9);

                // Once: up, over, and back to the stance of before.
                Assert.True(preview.Play(rise));
                Assert.AreSame(rise, preview.Moving);
                yield return Wait(.3);
                float sunk = hips;
                while (preview.Moving == rise)
                {
                    sunk = Mathf.Min(sunk, At(HumanBodyBones.Hips).y);
                    yield return null;
                }
                Assert.Greater(Hand(), .3f, "The arms went up");
                Assert.Less(Vector2.Distance(new Vector2(At(HumanBodyBones.Hips).x, At(HumanBodyBones.Hips).z), Vector2.zero), .15f, "In place");
                yield return Wait(.9);
                Assert.IsNull(preview.Moving);
                Assert.AreEqual(Stance.SitUpright, preview.Stance);
                Assert.Less(Hand(), 0);
                Assert.AreEqual(hips + preview.TrackingFace.Rig.Legs.Lowered, At(HumanBodyBones.Hips).y, .001f, "Sitting again");

                // Again and again, with the feet on the floor all the time, and kept by the character.
                preview.SetLoop(rise, true);
                Assert.IsNull(preview.Moving, "Only once it is chosen");
                Assert.True(preview.Play(rise));
                yield return Wait(.8);
                float low = float.PositiveInfinity, high = float.NegativeInfinity, tilt = 0;
                var end = Time.realtimeSinceStartupAsDouble + 2.5;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    low = Mathf.Min(low, Foot());
                    high = Mathf.Max(high, Foot());
                    tilt = Mathf.Max(tilt, Quaternion.Angle(Quaternion.identity, preview.TrackingFace.Rig.Head.Actual));
                    yield return null;
                }
                Assert.AreEqual(floor, low, .03f);
                Assert.AreEqual(floor, high, .03f);
                Assert.Less(tilt, .1f, "The head follows the performer only");
                Assert.AreSame(rise, preview.Moving);
                yield return Wait(.6);
                Assert.AreEqual(rise.id, preview.Store.LoadWardrobe(out _).characters.Single().motion);

                // Breath belongs to each entry, also of the program itself.
                float Chest() => Quaternion.Angle(Quaternion.identity, preview.TrackingFace.Rig.Head.Inherited);
                preview.SetStance(Stance.Flat);
                Assert.IsNull(preview.Moving);
                float most = 0;
                IEnumerator Breath()
                {
                    yield return Wait(1.2);
                    most = 0;
                    var until = Time.realtimeSinceStartupAsDouble + 2.2;
                    while (Time.realtimeSinceStartupAsDouble < until) { most = Mathf.Max(most, Chest()); yield return null; }
                }
                preview.SetBreathes(Stance.Flat, false);
                yield return Breath();
                Assert.Less(most, .05f);
                preview.SetBreathes(Stance.Flat, true);
                yield return Breath();
                Assert.Greater(most, 2);

                // Turning around takes the head along when the neck ends.
                Assert.True(preview.Play(turn));
                float back = 0;
                while (preview.Moving == turn)
                {
                    back = Mathf.Max(back, Quaternion.Angle(preview.TrackingFace.Rig.Head.Inherited, preview.TrackingFace.Rig.Head.Actual));
                    yield return null;
                }
                Assert.AreEqual(55, back, 3);

                // A key of its own, which nothing else may use. A copy of the character goes on with the same movement.
                Assert.True(Hotkey.TryCreate(KeyCode.F7, 0, out var f7));
                Assert.True(preview.SetHotkey(rise, f7, out _));
                Assert.False(preview.SetHotkey(Stance.Natural, f7, out var owner));
                Assert.AreSame(rise, owner.Motion);
                keys.Down = Array.FindIndex(keys.Keys, k => k.key != 0);
                yield return Wait(.1);
                Assert.AreSame(rise, preview.Moving);
                Assert.True(BeCopy(preview));
                yield return Wait(.3);
                Assert.AreEqual(2, preview.Characters.Count);
                Assert.AreSame(rise, preview.Moving);

                // Everything is there again next time.
                preview.Rename(rise, "Up");
                preview.SetBreathes(rise, true);
                preview.SetBreathes(Stance.Natural, false);
                preview.enabled = false;
                preview.enabled = true;
                yield return Wait(.3);
                rise = preview.Motions[0];
                Assert.AreEqual("Up", rise.name);
                Assert.True(rise.loop && rise.breath);
                Assert.AreEqual("F7", rise.key.ToString());
                Assert.False(preview.Breathes(Stance.Natural));
                Assert.AreSame(rise, preview.Moving);
                yield return Wait(.3);
                Assert.AreSame(rise, preview.Moving, "Its file was read");

                // Not for ever any more: characters take their stance again. So they do when it is gone.
                preview.SetLoop(rise, false);
                Assert.IsNull(preview.Moving);
                preview.SetLoop(rise, true);
                Assert.True(preview.Play(rise));
                preview.Remove(rise);
                Assert.IsNull(preview.Moving);
                Assert.True(preview.Characters.All(c => c.motion == ""));
                Assert.AreEqual(1, Directory.GetFiles(Path.Combine(dir, "motions")).Length);
                // A file that went missing is no reason to stop.
                File.Delete(Directory.GetFiles(Path.Combine(dir, "motions")).Single());
                preview.enabled = false;
                preview.enabled = true;
                yield return Wait(.3);
                Assert.False(preview.Play(preview.Motions.Single()));
                Assert.IsNull(preview.Moving);
            }
            finally
            {
                host.SetActive(false);
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.OpenModel = originalModel;
                AvatarPreview.LoadHair = originalHair;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        // Palms that touch in the file do so on narrow and on wide shoulders, though the hands are half as long there.
        [UnityTest]
        public IEnumerator ClappingHandsMeetOnEveryBody([Values(.1f, .17f, .24f)] float halfWidth)
        {
            var originalPrefab = AvatarPreview.OpenPrefab;
            var originalHair = AvatarPreview.LoadHair;
            var dir = Path.Combine(Path.GetTempPath(), "StudioClap-" + Guid.NewGuid().ToString("N"));
            GameObject performer = new GameObject("Performer"), source = new GameObject("Synthetic clap"), host = new GameObject("Clap");
            host.SetActive(false);
            Avatar made = AvatarPreviewTests.Skeleton(performer, true), avatar = AvatarPreviewTests.Skeleton(source, true, halfWidth: halfWidth);
            try
            {
                foreach (int side in new[] { -1, 1 })
                {
                    Transform Bone(string name) => performer.GetComponentsInChildren<Transform>().Single(t => t.name == (side < 0 ? "Left" : "Right") + name);
                    var along = Vector3.right * side;
                    Bone("UpperArm").rotation = Quaternion.FromToRotation(along, Vector3.down);
                    // Forwards and inwards, thumbs up.
                    Bone("LowerArm").rotation = Quaternion.LookRotation(new Vector3(-.305f * side, 0, .952f), Vector3.up) *
                        Quaternion.Inverse(Quaternion.LookRotation(along, Vector3.forward));
                }
                var pose = new HumanPose();
                using (var handler = new HumanPoseHandler(made, performer.transform)) handler.GetHumanPose(ref pose);
                var clip = MotionClip.Create(new[] { pose }, new float[1], new Vector4(.17f, .3f, .26f, .16f));

                source.AddComponent<Animator>().avatar = avatar;
                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(source.transform, false);
                string guid = Guid.NewGuid().ToString("N");
                AvatarPreview.OpenPrefab = () =>
                {
                    var next = UnityEngine.Object.Instantiate(source);
                    return new AvatarBinding(next, next.GetComponent<Animator>(), ExpressionBinding.Map(ExpressionBinding.Scan(next.transform), null),
                        () => UnityEngine.Object.Destroy(next), identity: "prefab-" + guid);
                };
                AvatarPreview.LoadHair = null;
                var preview = host.AddComponent<DailyTestPreview>();
                preview.Store = new FaceStore(dir);
                preview.Wardrobe = true;
                host.SetActive(true);
                for (var ready = Time.realtimeSinceStartupAsDouble + .2; Time.realtimeSinceStartupAsDouble < ready;) yield return null;
                var clap = preview.AddMotion("Clap", clip);
                preview.SetLoop(clap, true);
                Assert.True(preview.Play(clap));
                var end = Time.realtimeSinceStartupAsDouble + 1;
                while (Time.realtimeSinceStartupAsDouble < end) yield return null;
                HumanoidHands.Arm left = preview.Hands.Left, right = preview.Hands.Right;
                Assert.Less(Vector3.Distance(left.Palm, right.Palm), .012f);
                Assert.Less(Vector3.Dot(left.Normal, right.Normal), -.6f);
                Assert.Greater((left.Palm.z + right.Palm.z) / 2 - left.Upper.position.z, .25f, "In front of the body");
            }
            finally
            {
                host.SetActive(false);
                foreach (var o in new UnityEngine.Object[] { host, source, performer, avatar, made }) UnityEngine.Object.Destroy(o);
                AvatarPreview.OpenPrefab = originalPrefab;
                AvatarPreview.LoadHair = originalHair;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
#endif
