using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Studio.Validation;
using C = Studio.FaceChannel;

namespace Studio.Tests
{
    public sealed class FaceMapTests
    {
        GameObject root;
        SkinnedMeshRenderer skin;
        Mesh mesh;
        FaceProfile profile;
        float[] output;
        ExpressionBinding.Shape[] shapes;

        void Make(params string[] names)
        {
            mesh = new Mesh { vertices = new[] { Vector3.zero } };
            foreach (string name in names)
                mesh.AddBlendShapeFrame(name, 100, new[] { Vector3.up }, null, null);
            skin.sharedMesh = mesh;
            skin.SetBlendShapeWeight(mesh.GetBlendShapeIndex("fixed"), 24);
            shapes = ExpressionBinding.Scan(root.transform);
        }

        [SetUp] public void Setup()
        {
            root = new GameObject("Synthetic");
            var child = new GameObject("Face");
            child.transform.SetParent(root.transform);
            skin = child.AddComponent<SkinnedMeshRenderer>();
            profile = new FaceProfile();
            output = new float[FaceMotion.Size];
        }

        FaceMap Bind(bool animated = false) => new FaceMap(shapes, ExpressionBinding.Map(shapes, null),
            profile, animated, true, true);

        [TearDown] public void Cleanup()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }

        void MakeVroid() => Make("fixed", "Fcl_EYE_Close", "Fcl_MTH_A", "Fcl_MTH_I",
            "Fcl_MTH_U", "Fcl_MTH_E", "Fcl_MTH_O", "Fcl_MTH_Fun", "Fcl_MTH_Sorrow",
            "Fcl_BRW_Angry", "Fcl_BRW_Surprised", "Fcl_BRW_Sorrow", "Fcl_EYE_Joy_L",
            "Fcl_EYE_Joy_R", "Fcl_EYE_Surprised", "Fcl_ALL_Joy");

        float Weight(string part) => skin.GetBlendShapeWeight(mesh.GetBlendShapeIndex("Fcl_" + part));

        [Test] public void VroidVowelsShareBudgetAndReturnToNeutral()
        {
            MakeVroid();
            var map = Bind();
            output[(int)C.JawOpen] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_A"));
            output[(int)C.MouthStretchLeft] = output[(int)C.MouthStretchRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_E"));
            Assert.AreEqual(0, Weight("MTH_A"));
            output[(int)C.JawOpen] = .1f;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_I"));
            output[(int)C.MouthPucker] = output[(int)C.MouthFunnel] = 1;
            map.Apply(output);
            Assert.AreEqual(50, Weight("MTH_U"));
            Assert.AreEqual(50, Weight("MTH_O"));
            Assert.AreEqual(0, Weight("MTH_I"));
            output[(int)C.MouthClose] = 1;
            map.Apply(output);
            Assert.AreEqual(0, Weight("MTH_U") + Weight("MTH_O"));
            map.Apply(new float[FaceMotion.Size]);
            Assert.AreEqual(24, skin.GetBlendShapeWeight(0));
        }

        // The hybrid default with a nearly closed mouth on camera, both loud and quiet.
        [TestCase(1f)]
        [TestCase(.3f)]
        public void VroidUsesTheHeardVowelInsteadOfTheJaw(float level)
        {
            MakeVroid();
            var map = Bind();
            foreach (var set in VowelSet.All)
                for (int v = 0; v < set.Count; v++)
                {
                    var shape = set.Shapes[v];
                    if (shape.Stretch < .3f) continue;
                    bool isE = shape.Mid > 0;
                    var mouth = new MouthMixer();
                    void Run(float loud, bool mic)
                    {
                        for (int i = 0; i < 100; i++) mouth.Tick(output, true, loud, mic, 1, .02f, shape, profile.rules);
                        map.Apply(mouth.Output, mouth.Mid, mouth.MidTrust);
                    }
                    Run(level, true);
                    Assert.Greater(Weight(isE ? "MTH_E" : "MTH_I"), 25, set.Symbols[v]);
                    Assert.AreEqual(0, Weight(isE ? "MTH_I" : "MTH_E"), .01f, set.Symbols[v]);
                    Run(0, false);
                    Assert.Zero(mouth.MidTrust);
                    Assert.Zero(Weight("MTH_I") + Weight("MTH_E"));
                }
        }

        [Test] public void VroidLocalExpressionsRespectBlinkAndAvoidFullFacePresets()
        {
            MakeVroid();
            var map = Bind();
            Assert.IsFalse(map.Has(C.MouthTiltLeft));
            output[(int)C.MouthSmileLeft] = output[(int)C.MouthSmileRight] = 1;
            output[(int)C.EyeSquintLeft] = output[(int)C.EyeSquintRight] = 1;
            output[(int)C.EyeBlinkLeft] = 1;
            output[(int)C.BrowDownLeft] = output[(int)C.BrowDownRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_Fun"));
            Assert.AreEqual(0, Weight("ALL_Joy"));
            Assert.AreEqual(100, Weight("BRW_Angry"));
            Assert.AreEqual(0, Weight("EYE_Joy_L"));
            Assert.Greater(Weight("EYE_Joy_R"), 0);
            output = new float[FaceMotion.Size];
            output[(int)C.BrowInnerUp] = output[(int)C.MouthFrownLeft] = output[(int)C.MouthFrownRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_Sorrow"));
            Assert.AreEqual(100, Weight("BRW_Sorrow"));
            Assert.AreEqual(0, Weight("MTH_Fun"));
            output[(int)C.BrowOuterUpLeft] = output[(int)C.BrowOuterUpRight] = 1;
            output[(int)C.EyeWideLeft] = output[(int)C.EyeWideRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("BRW_Surprised"));
            Assert.AreEqual(100, Weight("EYE_Surprised"));
            Assert.AreEqual(0, Weight("BRW_Sorrow"));
            map.Apply(new float[FaceMotion.Size]);
            Assert.AreEqual(0, Weight("EYE_Surprised") + Weight("BRW_Surprised") + Weight("MTH_Sorrow"));
        }

        [Test] public void VroidRespectsManualOwnershipDisabledChannelsAndAnimator()
        {
            MakeVroid();
            profile.rules[(int)C.MouthPucker].key = "Face | Fcl_MTH_A";
            profile.rules[(int)C.MouthFunnel].key = FaceMap.Disabled;
            var map = Bind();
            Assert.IsFalse(map.Has(C.JawOpen));
            Assert.IsFalse(map.Has(C.MouthFunnel));
            output[(int)C.MouthPucker] = .5f;
            map.Apply(output);
            Assert.AreEqual(50, Weight("MTH_A"));
            Assert.AreEqual(0, Weight("MTH_U"));
            Assert.IsFalse(Bind(true).Has(C.EyeWideLeft));
        }

        [Test] public void ManualPathsSurviveIndexChangesWithoutCrossWrites()
        {
            Make("fixed", "wink", "other");
            profile.rules[(int)C.EyeBlinkLeft].key = "Face | wink";
            output[(int)C.EyeBlinkLeft] = .5f;
            Bind().Apply(output);
            Assert.AreEqual(50, skin.GetBlendShapeWeight(1));
            var first = mesh;
            Make("other", "fixed", "wink");
            Object.DestroyImmediate(first);
            Bind().Apply(output);
            Assert.AreEqual(50, skin.GetBlendShapeWeight(2));
            Assert.AreEqual(24, skin.GetBlendShapeWeight(1));
            profile.rules[(int)C.MouthLeft].key = "Face | wink";
            var map = Bind();
            Assert.False(map.Has(C.MouthLeft));
            Assert.False(map.Has(C.EyeBlinkLeft));
            profile.rules[(int)C.MouthLeft].key = "Face | removed";
            Assert.False(Bind().Has(C.MouthLeft));
        }

        [Test] public void MixedNamesAndDisabledChannelsDoNotStealShapes()
        {
            Make("fixed", "browLowererLeft", "mouthSmileLeft", "mouth_a", "blink", "eyeOpenRight");
            var map = Bind();
            Assert.True(map.Has(C.BrowDownLeft));
            Assert.True(map.Has(C.EyeWideRight));
            Assert.False(map.Has(C.CheekPuff));
            Assert.True(map.EyeBone(0));
            output[(int)C.EyeBlinkLeft] = 1;
            output[(int)C.JawOpen] = .5f;
            output[(int)C.MouthClose] = .2f;
            map.Apply(output);
            Assert.AreEqual(0, skin.GetBlendShapeWeight(4));
            Assert.AreEqual(40, skin.GetBlendShapeWeight(3), .001f);
            output[(int)C.EyeBlinkRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, skin.GetBlendShapeWeight(4));
            profile.rules[(int)C.JawOpen].key = FaceMap.Disabled;
            Assert.False(Bind().Has(C.JawOpen));
            Assert.False(Bind(true).Has(C.MouthSmileLeft));
        }

        [Test] public void SharedIrisFollowsMeanWideWithoutChangingEitherLid()
        {
            Make("eye_open_right", "eye_small", "fixed", "eye_open_left");
            var map = Bind();
            void Check(float left, float right, float expected)
            {
                output[(int)C.EyeWideLeft] = left;
                output[(int)C.EyeWideRight] = right;
                map.Apply(output);
                Assert.AreEqual(expected, skin.GetBlendShapeWeight(1), .001f);
                Assert.AreEqual(left * 100, skin.GetBlendShapeWeight(3), .001f);
                Assert.AreEqual(right * 100, skin.GetBlendShapeWeight(0), .001f);
            }
            Check(.2f, .2f, 0);
            Check(.3f, .3f, 0);
            Check(.4f, .4f, 20);
            Check(.5f, .5f, 40);
            Check(.75f, .75f, 55);
            Check(1, .5f, 55);
            Check(1, 1, 70);
            profile.wideIrisAmount = .5f;
            Check(1, 1, 35);
            profile.wideIris = false;
            Check(1, 1, 0);
            profile.wideIris = true;
            profile.wideIrisAmount = 1;
            Check(0, 0, 0);
        }

        [Test] public void AnyShapesCanShrinkWithWideEyes()
        {
            Make("fixed", "eyeWideLeft", "eyeWideRight", "pupilTinyL", "pupilTinyR", "shineTiny", "eye_small");
            (output[(int)C.EyeWideLeft], output[(int)C.EyeWideRight]) = (1, 0);
            Bind().Apply(output);
            Assert.Zero(skin.GetBlendShapeWeight(3) + skin.GetBlendShapeWeight(5) + skin.GetBlendShapeWeight(6), "Nothing is guessed");
            ReboundShape One(string left, string right, float amount) => new ReboundShape { left = "Face | " + left, right = "Face | " + right, amount = amount };
            profile.wideShapes = new ReboundShapes { chosen = true, shapes = new[] { One("pupilTinyL", "pupilTinyR", .7f), One("shineTiny", "shineTiny", 1) } };
            float[] Now(FaceMap map)
            {
                map.Apply(output);
                return Enumerable.Range(1, 6).Select(i => Mathf.Round(skin.GetBlendShapeWeight(i))).ToArray();
            }
            var bound = Bind();
            CollectionAssert.AreEqual(new[] { 100f, 0, 70, 0, 57, 0 }, Now(bound), "One eye alone, and the mean for what both share");
            output[(int)C.EyeWideRight] = 1;
            CollectionAssert.AreEqual(new[] { 100f, 100, 70, 70, 100, 0 }, Now(bound));
            profile.wideIris = false;
            CollectionAssert.AreEqual(new[] { 100f, 100, 0, 0, 0, 0 }, Now(bound));
            profile.wideIris = true;
            profile.wideShapes.shapes = new[] { One("eye_small", "eye_small", 1) };
            Assert.AreEqual(70, Now(Bind())[5], "It never disappears");
            profile.wideShapes.shapes = new ReboundShape[0];
            CollectionAssert.AreEqual(new[] { 100f, 100, 0, 0, 0, 70 }, Now(Bind()), "None. The last one is only no longer written");
            Assert.AreEqual((.7f, 1f), (FaceMap.FirstAmount(ReboundPart.Wide, shapes[3]), FaceMap.FirstAmount(ReboundPart.Smaller, shapes[3])));
        }

        [Test] public void SharedIrisRespectsOtherOwnersAndUnmappedLids()
        {
            Make("eye_small", "eye_open_left", "eye_open_right", "fixed");
            output[(int)C.EyeWideLeft] = output[(int)C.EyeWideRight] = 1;
            skin.SetBlendShapeWeight(0, 12);
            Bind(true).Apply(output);
            Assert.AreEqual(12, skin.GetBlendShapeWeight(0));
            profile.rules[(int)C.EyeWideLeft].key = FaceMap.Disabled;
            Bind().Apply(output);
            Assert.AreEqual(12, skin.GetBlendShapeWeight(0));
            profile.rules[(int)C.EyeWideLeft].key = "";
            profile.rules[(int)C.JawOpen].key = "Face | eye_small";
            output[(int)C.JawOpen] = .4f;
            Bind().Apply(output);
            Assert.AreEqual(40, skin.GetBlendShapeWeight(0), .001f);
        }

        [Test] public void SharedIrisUsesFilteredLidsAndReturnsOnBlinkOrLoss()
        {
            Make("fixed", "eye_open_left", "eye_open_right", "eye_small");
            var map = Bind();
            var motion = new FaceMotion { Profile = profile };
            int frame = 0;
            float Advance(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    double t = ++frame * .02;
                    Assert.True(motion.Accept(0, frame, t, t, output));
                    motion.Tick(t, .02f);
                    map.Apply(motion.Output);
                }
                return skin.GetBlendShapeWeight(3);
            }
            output[(int)C.EyeWideLeft] = output[(int)C.EyeWideRight] = 1;
            Assert.That(Advance(3), Is.InRange(1f, 69f));
            Assert.AreEqual(70, Advance(30), .01f);
            output[(int)C.EyeBlinkLeft] = output[(int)C.EyeBlinkRight] = 1;
            Assert.Zero(Advance(10));
            output[(int)C.EyeBlinkLeft] = output[(int)C.EyeBlinkRight] = 0;
            Assert.AreEqual(70, Advance(35), .01f);
            motion.Tick(frame * .02 + 1, .02f);
            map.Apply(motion.Output);
            Assert.Zero(skin.GetBlendShapeWeight(3));
        }

        [Test] public void JellyEyesUseChosenShapesTogetherAndEachAsFarAsAsked()
        {
            Make("fixed", "eyeBlinkLeft", "eyeBlinkRight", "lidUpL", "lidUpR", "pupilBig", "shineBig", "pupilTiny", "eyeWideLeft", "eyeWideRight");
            Assert.False(Bind().HasLidRebound || Bind().HasIrisRebound, "Nothing is guessed");
            ReboundShape One(string left, string right = null, float amount = 1) =>
                new ReboundShape { left = "Face | " + left, right = "Face | " + (right ?? left), amount = amount };
            void Choose(ReboundPart part, params ReboundShape[] list) => (profile.rebound.Of(part).chosen, profile.rebound.Of(part).shapes) = (true, list);
            var tick = typeof(FaceMap).GetMethod("TickRebound", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            // The furthest each shape goes in one blink, after which all are back.
            float[] Blink(bool right = true)
            {
                var map = Bind();
                var motion = new FaceMotion { Profile = profile };
                var most = new float[mesh.blendShapeCount];
                for (int f = 1; f <= 160; f++)
                {
                    output[(int)C.EyeBlinkLeft] = f > 40 && f < 60 ? 1 : 0;
                    output[(int)C.EyeBlinkRight] = right ? output[(int)C.EyeBlinkLeft] : 0;
                    Assert.True(motion.Accept(0, f, f * .0125, f * .0125, output));
                    motion.Tick(f * .0125, .0125f);
                    tick.Invoke(map, new object[] { motion, .0125f });
                    map.Apply(motion.Output);
                    for (int i = 0; i < most.Length; i++) most[i] = Mathf.Max(most[i], skin.GetBlendShapeWeight(i));
                }
                for (int i = 1; i < most.Length; i++) Assert.AreEqual(0, skin.GetBlendShapeWeight(i), .01f, mesh.GetBlendShapeName(i));
                return most;
            }
            // The lids work without any shape for the iris.
            Choose(ReboundPart.Lids, One("lidUpL", "lidUpR"));
            var seen = Blink();
            Assert.AreEqual(68, seen[3], 1);
            Assert.AreEqual(68, seen[4], 1);
            Assert.Zero(seen[5] + seen[6] + seen[7]);
            Assert.Zero(Blink(false)[4], "A wink moves one lid");

            Choose(ReboundPart.Bigger, One("pupilBig"), One("shineBig", amount: .5f));
            Choose(ReboundPart.Smaller, One("pupilTiny", amount: 2));
            seen = Blink();
            Assert.AreEqual(80, seen[5], 1);
            Assert.AreEqual(40, seen[6], 1);
            Assert.AreEqual(16, seen[7], 1);
            Assert.Zero(Blink(false)[5], "What both eyes share waits for both");
            Choose(ReboundPart.Bigger, One("pupilBig", amount: ReboundShape.Most));
            Assert.AreEqual(100, Blink()[5], .01f, "Never past its end");

            // On top of a shape that follows the camera, which keeps working.
            Choose(ReboundPart.Lids, One("eyeWideLeft", "eyeWideRight"));
            Assert.True(Bind().Has(C.EyeWideLeft));
            Assert.AreEqual(68, Blink()[8], 1);
            // A shape that is gone is left out. An empty choice means none.
            Choose(ReboundPart.Lids, One("lidUpL", "lidUpR"), One("lost"));
            Assert.AreEqual(1, Bind().Rebounders(ReboundPart.Lids).Count);
            Choose(ReboundPart.Lids);
            Assert.False(Bind().HasLidRebound);
        }

        [Test] public void JellyEyesLieOnTopOfWhatVroidEyesDo()
        {
            MakeVroid();
            profile.rebound.lids.chosen = true;
            profile.rebound.lids.shapes = new[] { new ReboundShape { left = "Face | Fcl_EYE_Surprised", right = "Face | Fcl_EYE_Surprised" } };
            var map = Bind();
            var motion = new FaceMotion { Profile = profile };
            var tick = typeof(FaceMap).GetMethod("TickRebound", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            float most = 0;
            for (int f = 1; f <= 160; f++)
            {
                output[(int)C.EyeBlinkLeft] = output[(int)C.EyeBlinkRight] = f > 40 && f < 60 ? 1 : 0;
                Assert.True(motion.Accept(0, f, f * .0125, f * .0125, output));
                motion.Tick(f * .0125, .0125f);
                tick.Invoke(map, new object[] { motion, .0125f });
                map.Apply(motion.Output);
                most = Mathf.Max(most, Weight("EYE_Surprised"));
            }
            Assert.Greater(most, 10);
            Assert.AreEqual(0, Weight("EYE_Surprised"), .01f);
        }

        [Test] public void AVroidSmileCannotAlsoBeTheHalfOpenMouth()
        {
            MakeVroid();
            profile.mid.key = "Face | Fcl_MTH_Fun";
            Assert.AreEqual(MapState.Duplicate, Bind().MidLabel.State);
            profile.mid.key = "Face | Fcl_MTH_I";
            Assert.AreEqual("Fcl_MTH_I", Bind().MidLabel.Name, "Two vowels may share one");
        }

        [Test] public void JellyEyesTakeShapesOnTheirOwnOnlyFromModelsMadeForThem()
        {
            Make("fixed", "eyeBlinkLeft", "eyeBlinkRight", "eye_open2_left", "eye_open2_right", "eye_big", "eye_small");
            Assert.False(Bind().HasLidRebound || Bind().HasIrisRebound, "Still free for the face at rest");
            Object.DestroyImmediate(mesh);
            Make("fixed", "eyeBlinkLeft", "eyeBlinkRight", "eye_open2_left", "eye_open2_right", "eye_big", "eye_small", "eye_open_left", "eye_open_right");
            foreach (ReboundPart part in System.Enum.GetValues(typeof(ReboundPart))) Assert.AreEqual(1, Bind().Rebounders(part).Count, part.ToString());
            Assert.False(Bind(true).HasLidRebound);
            profile.rebound.lids.chosen = true;
            Assert.False(Bind().HasLidRebound, "Switched off by hand");
            Assert.True(Bind().HasIrisRebound);
        }

        [Test] public void OneSmileForBothCornersIsFoundAndSharedByHand()
        {
            Make("fixed", "mouthSmile", "mouthGrin", "mouthSad", "blink");
            var map = Bind();
            Assert.True(map.Has(C.MouthSmileLeft) && map.Has(C.MouthSmileRight) && map.Shared(C.MouthSmileLeft));
            output[(int)C.MouthSmileLeft] = 1;
            map.Apply(output);
            Assert.AreEqual(50, skin.GetBlendShapeWeight(1), .01f, "One corner smiles halfway");
            output[(int)C.MouthSmileRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, skin.GetBlendShapeWeight(1), .01f);
            map.Apply(new float[FaceMotion.Size]);

            var rules = profile.rules;
            rules[(int)C.MouthSmileLeft].key = rules[(int)C.MouthSmileRight].key = "Face | mouthGrin";
            map = Bind();
            map.Apply(output);
            Assert.AreEqual(100, skin.GetBlendShapeWeight(2), .01f);
            Assert.Zero(skin.GetBlendShapeWeight(1));
            map.Apply(new float[FaceMotion.Size]);

            // Something else on the same shape still blocks all of them, whatever comes first.
            foreach (var third in new[] { C.JawOpen, C.NoseSneerLeft })
            {
                rules[(int)third].key = "Face | mouthGrin";
                map = Bind();
                Assert.False(map.Has(C.MouthSmileLeft) || map.Has(C.MouthSmileRight) || map.Has(third) || map.Shared(C.MouthSmileLeft));
                rules[(int)third].key = "";
            }
            // Opposite directions are no pair.
            rules[(int)C.MouthLeft].key = rules[(int)C.MouthRight].key = "Face | mouthSad";
            Assert.False(Bind().Has(C.MouthLeft));

            // An own shape for one corner is not mixed with the one for both.
            Object.DestroyImmediate(mesh);
            profile = new FaceProfile();
            Make("fixed", "mouthSmile", "mouthSmileLeft");
            map = Bind();
            Assert.True(map.Has(C.MouthSmileLeft));
            Assert.False(map.Has(C.MouthSmileRight) || map.Shared(C.MouthSmileLeft));
        }

        [Test] public void AWinkNeverClosesBothThroughOneShape()
        {
            Make("fixed", "lids");
            profile.rules[(int)C.EyeBlinkLeft].key = profile.rules[(int)C.EyeBlinkRight].key = "Face | lids";
            var map = Bind();
            output[(int)C.EyeBlinkLeft] = 1;
            map.Apply(output);
            Assert.Zero(skin.GetBlendShapeWeight(1));
            output[(int)C.EyeBlinkRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, skin.GetBlendShapeWeight(1), .01f);
        }

        [Test] public void AnotherVroidSmileKeepsItsPlaceAmongTheVowels()
        {
            MakeVroid();
            Object.DestroyImmediate(mesh);
            Make("fixed", "Fcl_EYE_Close", "Fcl_MTH_A", "Fcl_MTH_Fun", "Fcl_MTH_Joy");
            profile.rules[(int)C.MouthSmileLeft].key = profile.rules[(int)C.MouthSmileRight].key = "Face | Fcl_MTH_Joy";
            var map = Bind();
            Assert.True(map.Has(C.MouthSmileLeft) && map.Shared(C.MouthSmileLeft));
            output[(int)C.MouthSmileLeft] = output[(int)C.MouthSmileRight] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_Joy"), .01f);
            Assert.Zero(Weight("MTH_Fun"));
            output[(int)C.JawOpen] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("MTH_A") + Weight("MTH_Joy"), .01f);
            map.Apply(new float[FaceMotion.Size]);
            Assert.Zero(Weight("MTH_Joy"));
        }

        float Shown(string shape) => skin.GetBlendShapeWeight(mesh.GetBlendShapeIndex(shape));

        void Mouth(float jaw = 0, float stretch = 0, float pucker = 0, float funnel = 0)
        {
            output[(int)C.JawOpen] = jaw;
            output[(int)C.MouthStretchLeft] = output[(int)C.MouthStretchRight] = stretch;
            output[(int)C.MouthPucker] = pucker;
            output[(int)C.MouthFunnel] = funnel;
        }

        // "あいうえお" or the vowels of a chat avatar, without any other shape for the mouth.
        [TestCase("あ", "い", "う", "え", "お")]
        [TestCase("vrc.v_aa", "vrc.v_ih", "vrc.v_ou", "vrc.v_e", "vrc.v_oh")]
        [TestCase("Mouth_A", "Mouth_I", "Mouth_U", "Mouth_E", "Mouth_O")]
        [TestCase("Fcl_MTH_A", "Fcl_MTH_I", "Fcl_MTH_U", "Fcl_MTH_E", "Fcl_MTH_O")]
        public void FiveVowelsAreFoundAndNeverAddUpBeyondOneMouth(string a, string i, string u, string e, string o)
        {
            Make("fixed", "Fcl_EYE_Close", a, i, u, e, o);
            var map = Bind();
            var names = new[] { a, i, u, e, o };
            float Sum() => names.Sum(Shown);
            Assert.True(map.HasMid && map.Has(C.MouthStretchLeft) && map.Shared(C.MouthStretchLeft));
            foreach (var (shape, name) in new[] { (VowelSet.Japanese.Shapes[0], a), (VowelSet.Japanese.Shapes[1], i), (VowelSet.Japanese.Shapes[2], u),
                (VowelSet.Japanese.Shapes[3], e), (VowelSet.Japanese.Shapes[4], o) })
            {
                Mouth(shape.Jaw, shape.Stretch, shape.Pucker, shape.Funnel);
                map.Apply(output, shape.Stretch > 0 ? shape.Mid / shape.Stretch : 0, 1);
                Assert.AreEqual(names.Max(Shown), Shown(name), .01f, name);
                Assert.Greater(Shown(name), 45, name);
                Assert.LessOrEqual(Sum(), 100.01f, name);
            }
            var random = new System.Random(3);
            for (int k = 0; k < 300; k++)
            {
                Mouth((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
                output[(int)C.MouthClose] = k % 3 == 0 ? (float)random.NextDouble() : 0;
                profile.mid.gain = (float)random.NextDouble() * 2;
                map.Apply(output, (float)random.NextDouble(), (float)random.NextDouble());
                Assert.LessOrEqual(Sum(), 100.01f);
                Assert.True(names.All(n => Shown(n) >= 0));
            }
            map.Apply(new float[FaceMotion.Size]);
            Assert.Zero(Sum());
        }

        [TestCase("Fcl_MTH_A", "Fcl_MTH_I", "Fcl_MTH_E")]
        [TestCase("あ", "い", "え")]
        public void VowelsChosenByHandShareTheMouthWithTheOthers(string a, string i, string e)
        {
            Make("fixed", "Fcl_EYE_Close", a, i, e, "MyWide", "MyHalf", "MyOpen");
            profile.rules[(int)C.MouthStretchLeft].key = profile.rules[(int)C.MouthStretchRight].key = "Face | MyWide";
            profile.mid.key = "Face | MyHalf";
            var map = Bind();
            Assert.AreEqual("MyHalf", map.MidLabel.Name);
            Mouth(1, 1);
            map.Apply(output, .5f, 1);
            Assert.AreEqual((50, 50, 0), (Mathf.RoundToInt(Shown("MyWide")), Mathf.RoundToInt(Shown("MyHalf")), Mathf.RoundToInt(Shown(a))));
            Assert.Zero(Shown(i) + Shown(e));
            // Another shape for the A as well.
            profile.rules[(int)C.JawOpen].key = "Face | MyOpen";
            map = Bind();
            Mouth(1, .5f);
            map.Apply(output, 0, 1);
            Assert.AreEqual(50, Shown("MyOpen"), .01f);
            Assert.Zero(Shown("MyHalf") + Shown(a));
            Assert.AreEqual(50, Shown("MyWide"), .01f);
        }

        [Test] public void VowelsCanBeSwitchedOffAndShareAShape()
        {
            Make("fixed", "あ", "い", "う", "え", "お");
            profile.mid.key = FaceMap.Disabled;
            var map = Bind();
            Assert.False(map.HasMid);
            Mouth(.6f, .8f);
            map.Apply(output, 1, 1);
            Assert.AreEqual((60, 0, 0), (Mathf.RoundToInt(Shown("あ")), Mathf.RoundToInt(Shown("い")), Mathf.RoundToInt(Shown("え"))));
            profile.mid.key = "Face | い";
            map = Bind();
            Assert.True(map.HasMid);
            map.Apply(output, .5f, 1);
            Assert.AreEqual(80, Shown("い"), .01f, "Both halves");
            profile.mid.key = "";
            profile.rules[(int)C.MouthStretchLeft].key = profile.rules[(int)C.MouthStretchRight].key = FaceMap.Disabled;
            map = Bind();
            map.Apply(output, 0, 1);
            Assert.AreEqual((60, 0), (Mathf.RoundToInt(Shown("あ")), Mathf.RoundToInt(Shown("え"))));
            map.Apply(output, 1, 1);
            Assert.AreEqual(80, Shown("え"), .01f);
        }

        [Test] public void SingleMovementsStayAsTheyAreUntilAVowelIsChosen()
        {
            Make("fixed", "jawOpen", "mouthStretchLeft", "mouthStretchRight", "mouthPucker", "mouthFunnel", "vrc.v_e", "vrc.v_ih", "vrc.v_aa");
            var map = Bind();
            Assert.False(map.HasMid);
            Mouth(.7f, .8f);
            map.Apply(output, 1, 1);
            Assert.AreEqual((70, 80, 80, 0), (Mathf.RoundToInt(Shown("jawOpen")), Mathf.RoundToInt(Shown("mouthStretchLeft")),
                Mathf.RoundToInt(Shown("mouthStretchRight")), Mathf.RoundToInt(Shown("mouthFunnel"))));
            profile.mid.key = "Face | vrc.v_e";
            map = Bind();
            Mouth(.6f, .5f);
            map.Apply(output, 1, 1);
            Assert.AreEqual((50, 0, 30), (Mathf.RoundToInt(Shown("vrc.v_e")), Mathf.RoundToInt(Shown("mouthStretchLeft")), Mathf.RoundToInt(Shown("jawOpen"))));
            map.Apply(output, 0, 1);
            Assert.AreEqual((0, 50, 60), (Mathf.RoundToInt(Shown("vrc.v_e")), Mathf.RoundToInt(Shown("mouthStretchLeft")), Mathf.RoundToInt(Shown("jawOpen"))));
        }

        // Named like vowels, but made to be combined.
        [Test] public void AMouthWithItsOwnCornersKeepsMovingFreely()
        {
            mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.zero, Vector3.zero } };
            var names = new[] { "mouth_a", "mouth_u", "mouth_o", "mouth_e", "mouth_i", "mouth_wide_left", "mouth_wide_right" };
            // Moves nothing in common, so nothing is held back for that.
            for (int k = 0; k < names.Length; k++)
            {
                var moved = new Vector3[3];
                moved[k / 3] = k % 3 == 0 ? Vector3.up : k % 3 == 1 ? Vector3.right : Vector3.forward;
                mesh.AddBlendShapeFrame(names[k], 100, moved, null, null);
            }
            skin.sharedMesh = mesh;
            shapes = ExpressionBinding.Scan(root.transform);
            var map = Bind();
            Assert.False(map.HasMid);
            Mouth(.6f, .5f, .4f, .3f);
            map.Apply(output, 1, 1);
            Assert.AreEqual((60, 40, 30, 50, 50, 0, 0), (Mathf.RoundToInt(Shown("mouth_a")), Mathf.RoundToInt(Shown("mouth_u")), Mathf.RoundToInt(Shown("mouth_o")),
                Mathf.RoundToInt(Shown("mouth_wide_left")), Mathf.RoundToInt(Shown("mouth_wide_right")), Mathf.RoundToInt(Shown("mouth_e")), Mathf.RoundToInt(Shown("mouth_i"))));
            map.Apply(new float[FaceMotion.Size]);
            profile.rules[(int)C.MouthStretchLeft].key = profile.rules[(int)C.MouthStretchRight].key = "Face | mouth_i";
            profile.mid.key = "Face | mouth_e";
            map = Bind();
            Mouth(.6f, .5f);
            map.Apply(output, 0, 1);
            Assert.AreEqual((50, 0, 30, 0), (Mathf.RoundToInt(Shown("mouth_i")), Mathf.RoundToInt(Shown("mouth_e")), Mathf.RoundToInt(Shown("mouth_a")), Mathf.RoundToInt(Shown("mouth_wide_left"))));
            map.Apply(output, 1, 1);
            Assert.AreEqual((0, 50, 30), (Mathf.RoundToInt(Shown("mouth_i")), Mathf.RoundToInt(Shown("mouth_e")), Mathf.RoundToInt(Shown("mouth_a"))));
        }

        [Test] public void OldSettingsHaveNoOwnHalfOpenMouth()
        {
            var old = JsonUtility.FromJson<FaceProfile>("{\"hold\":0.4}");
            Assert.True(old.Valid());
            Assert.AreEqual(("", 1f), (old.mid.key, old.mid.gain));
        }

        [Test] public void EveryPartIsListedOnceAndItsShapesAreOfferedInPairs()
        {
            var channels = LiveExpression.All.SelectMany(x => x.Channels).ToArray();
            CollectionAssert.AllItemsAreUnique(channels);
            CollectionAssert.AreEquivalent(Enumerable.Range(1, FaceMotion.Angles - 1).Select(i => (C)i).Where(FaceMotion.Active).Append(LiveExpression.Mid), channels);
            CollectionAssert.AllItemsAreUnique(LiveExpression.All.Select(x => x.Id));

            Make("fixed", "mouthSmile2Left", "mouthSmile2Right", "mouth_smile_L", "mouth_smile_R", "mouthGrin", "eye_smile", "mouthSmirkLeft", "Fcl_BRW_Joy");
            var smile = LiveExpression.All[0];
            Assert.AreEqual(C.MouthSmileLeft, smile.Left);
            CollectionAssert.AreEqual(new[] { "mouthSmile2", "mouth_smile", "mouthGrin" },
                LiveExpression.Choices(shapes, true).Where(x => smile.Likely(x.Name)).Select(x => x.Name));
            var pair = LiveExpression.Choices(shapes, true)[1];
            Assert.AreEqual("mouthSmile2Left", pair.Left.Name);
            Assert.AreEqual("mouthSmile2Right", pair.Right.Name);
            Assert.AreEqual(9, LiveExpression.Choices(shapes, false).Count);
        }

        [Test] public void AmountsScaleBothSidesAndTakeInAnOldLimit()
        {
            Assert.AreEqual((.5f, .25f), LiveExpression.Scale(1, .5f, .375f));
            Assert.AreEqual((.4f, .4f), LiveExpression.Scale(0, 0, .4f));
            Assert.AreEqual(2, LiveExpression.Scale(1, .5f, 2).left);
            var rule = new FaceRule { gain = 1.5f, limit = .6f };
            Assert.AreEqual(.6f, LiveExpression.Amount(rule));
            LiveExpression.SetAmount(rule, .8f);
            Assert.AreEqual((.8f, 1f), (rule.gain, rule.limit));
        }

        [Test] public void LegacyPuffOverridesCannotClaimOrWriteShapes()
        {
            Make("fixed", "option_pout", "cheekPuff", "mouthSmileLeft");
            profile.rules[(int)C.CheekPuff].key = "Face | mouthSmileLeft";
            profile.rules[(int)C.JawOpen].key = "Face | option_pout";
            var map = Bind();
            Assert.False(map.Has(C.CheekPuff));
            Assert.False(map.Has(C.JawOpen));
            Assert.True(map.Has(C.MouthSmileLeft));
            output[(int)C.CheekPuff] = output[(int)C.JawOpen] = 1;
            map.Apply(output);
            for (int i = 1; i <= 3; i++) Assert.Zero(skin.GetBlendShapeWeight(i));
        }

        [Test] public void TiltOnlySuppliesMeasuredShareOfSmileAndReturnsToSculpt()
        {
            Make("fixed", "mouthTiltLeft", "mouthSmileRight", "mouthSmileLeft");
            skin.SetBlendShapeWeight(1, 20);
            shapes = ExpressionBinding.Scan(root.transform);
            var map = Bind();
            output[(int)C.MouthTiltLeft] = .5f;
            output[(int)C.MouthSmileRight] = .7f;
            output[(int)C.MouthSmileLeft] = .6f;
            map.Apply(output);
            Assert.AreEqual(60, skin.GetBlendShapeWeight(1), .001f);
            Assert.AreEqual(30, skin.GetBlendShapeWeight(2), .001f);
            Assert.AreEqual(60, skin.GetBlendShapeWeight(3), .001f);
            map.Apply(new float[FaceMotion.Size]);
            Assert.AreEqual(20, skin.GetBlendShapeWeight(1));
            Assert.Zero(skin.GetBlendShapeWeight(2));
        }

        [Test] public void IndependentJawAndPuckerRetainFullTravel()
        {
            mesh = new Mesh { vertices = new[] { Vector3.zero } };
            mesh.AddBlendShapeFrame("mouth_a", 100, new[] { Vector3.down }, null, null);
            mesh.AddBlendShapeFrame("mouth_u", 100, new[] { Vector3.forward }, null, null);
            skin.sharedMesh = mesh;
            shapes = ExpressionBinding.Scan(root.transform);
            output[(int)C.JawOpen] = output[(int)C.MouthPucker] = 1;
            Bind().Apply(output);
            Assert.AreEqual(100, skin.GetBlendShapeWeight(0));
            Assert.AreEqual(100, skin.GetBlendShapeWeight(1));
        }

        [Test] public void AsymmetricAliasesRespectDirectionAndDoNotStackPuff()
        {
            Make("fixed", "option_pout_left", "option_pout_right", "option_pout",
                "mouth_position_left", "mouth_position_right", "mouth_tilt_left", "mouth_tilt_right");
            var map = Bind();
            Assert.AreEqual(4, map.Mapped);
            output[(int)C.MouthRight] = .75f;
            output[(int)C.MouthTiltLeft] = .2f;
            output[(int)C.CheekPuff] = 1;
            output[(int)C.CheekPuffRight] = .8f;
            map.Apply(output);
            float[] expected = { 24, 0, 0, 0, 0, 75, 20, 0 };
            for (int i = 0; i < expected.Length; i++)
                Assert.AreEqual(expected[i], skin.GetBlendShapeWeight(i), .001f);
            profile.rules[(int)C.CheekPuffRight].key = FaceMap.Disabled;
            Bind().Apply(output);
            Assert.AreEqual(0, skin.GetBlendShapeWeight(3));
        }

        [Test] public void PartialGazeUsesSharedBlinkFadeAndMissingEyesDoNotBlockJaw()
        {
            Make("EyeLookInLeft", "JawOpen", "fixed");
            var map = Bind();
            Assert.False(map.EyeBone(0));
            Assert.True(map.EyeBone(1));
            var m = new FaceMotion { Profile = profile };
            int g = (int)C.EyeLookInLeft;
            output[g] = output[(int)C.JawOpen] = 1;
            int frame = 0;
            void Advance(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    double t = ++frame * .02;
                    m.Accept(0, frame, t, t, output);
                    m.Tick(t, .02f);
                    map.Apply(m.Output);
                }
            }
            Advance(30);
            Assert.Greater(skin.GetBlendShapeWeight(0), 99);
            output[(int)C.EyeBlinkLeft] = 1;
            Advance(10);
            Assert.Less(skin.GetBlendShapeWeight(0), .1f);
            output[(int)C.EyeBlinkLeft] = 0;
            Advance(1);
            Assert.That(skin.GetBlendShapeWeight(0), Is.InRange(.01f, 40f));
            map = new FaceMap(shapes, ExpressionBinding.Map(shapes, null), profile, false, false, false);
            Advance(30);
            Assert.False(map.EyeBone(1));
            Assert.False(map.Has(C.EyeLookUpRight));
            Assert.Greater(skin.GetBlendShapeWeight(1), 99);
            Assert.AreEqual(24, skin.GetBlendShapeWeight(2));
        }

        [Test] public void AllSupportedDirectChannelsAndGazeHaveUniqueWriters()
        {
            Make(Enumerable.Range(1, FaceMotion.Angles - 1).Select(i => ((C)i).ToString())
                .Concat(new[] { "fixed" }).ToArray());
            var map = Bind();
            Assert.AreEqual(52, map.Mapped);
            Assert.False(map.EyeBone(0));
            for (int i = 1; i < FaceMotion.Angles; i++)
            {
                output[i] = .8f;
                map.Apply(output);
                for (int j = 0; j < FaceMotion.Angles - 1; j++)
                    Assert.AreEqual(j == i - 1 && FaceMotion.Active((C)i) ? 80 : 0, skin.GetBlendShapeWeight(j), .001f);
                Assert.AreEqual(24, skin.GetBlendShapeWeight(FaceMotion.Angles - 1));
                output[i] = 0;
            }
        }
    }
}
