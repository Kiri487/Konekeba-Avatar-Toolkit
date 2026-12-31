using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Studio.Validation;
using C = Studio.FaceChannel;

namespace Studio.Tests
{
    // Faces of models that name their shapes in other ways.
    public sealed class FaceNamesTests
    {
        GameObject root;
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly Dictionary<string, SkinnedMeshRenderer> skins = new Dictionary<string, SkinnedMeshRenderer>();
        FaceProfile profile;
        float[] output;

        [SetUp] public void Setup()
        {
            root = new GameObject("Synthetic");
            profile = new FaceProfile();
            output = new float[FaceMotion.Size];
        }

        [TearDown] public void Cleanup()
        {
            Object.DestroyImmediate(root);
            foreach (var mesh in meshes) Object.DestroyImmediate(mesh);
            meshes.Clear();
            skins.Clear();
        }

        void Add(string part, params string[] names)
        {
            var mesh = new Mesh { vertices = new[] { Vector3.zero } };
            foreach (var name in names) mesh.AddBlendShapeFrame(name, 100, new[] { Vector3.up }, null, null);
            meshes.Add(mesh);
            var child = new GameObject(part);
            child.transform.SetParent(root.transform);
            skins[part] = child.AddComponent<SkinnedMeshRenderer>();
            skins[part].sharedMesh = mesh;
        }

        FaceMap Bind(bool bones = true)
        {
            var shapes = ExpressionBinding.Scan(root.transform);
            return new FaceMap(shapes, ExpressionBinding.Map(shapes, null), profile, false, bones, bones);
        }

        float Weight(string part, string name) => skins[part].GetBlendShapeWeight(skins[part].sharedMesh.GetBlendShapeIndex(name));

        const string Arkit = "eyeBlinkLeft eyeBlinkRight eyeWideLeft eyeWideRight eyeSquintLeft eyeSquintRight browDownLeft browDownRight browInnerUp " +
            "browOuterUpLeft browOuterUpRight jawOpen mouthPucker mouthFunnel mouthSmileLeft mouthSmileRight mouthFrownLeft mouthFrownRight";

        static string[] Written(string how) => Arkit.Split(' ').Select(n =>
            how == "short" ? n.Replace("Left", "_L").Replace("Right", "_R") :
            how == "dot" ? n.Replace("Left", ".l").Replace("Right", ".r") :
            how == "first" ? n.EndsWith("Left") ? "L_" + n.Replace("Left", "") : n.EndsWith("Right") ? "R_" + n.Replace("Right", "") : n : how + n).ToArray();

        [TestCase("")]
        [TestCase("short")]
        [TestCase("dot")]
        [TestCase("first")]
        [TestCase("blendShape1.")]
        [TestCase("Head_blendShape.")]
        public void TheSameNamesWrittenInAnyWayAreFound(string how)
        {
            var names = Written(how);
            Add("Face", names);
            var map = Bind();
            foreach (var (usual, i) in Arkit.Split(' ').Select((n, i) => (n, i)))
            {
                var c = (C)System.Enum.Parse(typeof(C), usual, true);
                Assert.True(map.Has(c), usual);
                StringAssert.EndsWith(names[i], map.Labels[(int)c].Name);
            }
        }

        [TestCase("EyeClosedLeft EyeClosedRight EyeWideLeft EyeWideRight BrowLowererLeft BrowLowererRight BrowInnerUpLeft BrowInnerUpRight " +
            "BrowOuterUpLeft BrowOuterUpRight JawOpen MouthClosed LipPucker LipFunnel MouthCornerPullLeft MouthCornerPullRight MouthFrownLeft MouthFrownRight",
            "EyeBlinkLeft EyeBlinkRight EyeWideLeft BrowDownLeft BrowInnerUp BrowOuterUpLeft JawOpen MouthClose MouthPucker MouthFunnel MouthSmileLeft MouthFrownLeft")]
        [TestCase("Eye_Left_Blink Eye_Right_Blink Eye_Left_Wide Eye_Right_Wide Eye_Left_squeeze Eye_Right_squeeze Jaw_Open Mouth_Pout Mouth_Smile_Left " +
            "Mouth_Smile_Right Mouth_Sad_Left Mouth_Sad_Right", "EyeBlinkLeft EyeBlinkRight EyeWideLeft EyeWideRight JawOpen MouthPucker MouthSmileLeft MouthFrownLeft")]
        [TestCase("まばたき ウィンク ウィンク右 びっくり あ い う え お 口角上げ 口角下げ 困る にこり 怒り 上 下",
            "EyeBlinkLeft EyeBlinkRight EyeWideLeft EyeWideRight JawOpen MouthStretchLeft MouthPucker MouthFunnel MouthSmileLeft MouthFrownLeft BrowInnerUp BrowDownLeft BrowOuterUpLeft")]
        [TestCase("eye_blink eye_blink_L eye_blink_R eye_wide brow_up brow_down brow_sad mouth_smile mouth_sad mouth_a mouth_i mouth_u mouth_e mouth_o",
            "EyeBlinkLeft EyeBlinkRight EyeWideLeft BrowOuterUpLeft BrowDownLeft BrowInnerUp MouthSmileLeft MouthFrownLeft JawOpen MouthPucker MouthFunnel")]
        [TestCase("Face.M_F00_000_00_Fcl_EYE_Close Face.M_F00_000_00_Fcl_EYE_Close_L Face.M_F00_000_00_Fcl_EYE_Close_R Face.M_F00_000_00_Fcl_MTH_A " +
            "Face.M_F00_000_00_Fcl_MTH_Fun Face.M_F00_000_00_Fcl_BRW_Angry", "EyeBlinkLeft EyeBlinkRight JawOpen MouthSmileLeft BrowDownLeft")]
        public void OtherStandardsAreFound(string names, string expected)
        {
            Add("Face", names.Split(' '));
            var map = Bind();
            foreach (var name in expected.Split(' ')) Assert.True(map.Has((C)System.Enum.Parse(typeof(C), name)), name + ": " + map.Labels[(int)System.Enum.Parse(typeof(C), name)]);
            Assert.False(map.Has(C.EyeSquintLeft), "Nothing says that");
        }

        [Test] public void SameNamesOnSeveralMeshesMoveTogether()
        {
            Add("Face", "eyeBlinkLeft", "jawOpen", "mouthSmileLeft");
            Add("Lashes", "eyeBlinkLeft");
            Add("Teeth", "jaw_open");
            var map = Bind();
            output[(int)C.EyeBlinkLeft] = output[(int)C.JawOpen] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("Face", "eyeBlinkLeft"));
            Assert.AreEqual(100, Weight("Lashes", "eyeBlinkLeft"));
            Assert.AreEqual(100, Weight("Face", "jawOpen"));
            Assert.AreEqual(100, Weight("Teeth", "jaw_open"));
            Assert.Zero(Weight("Face", "mouthSmileLeft"));
            map.Apply(new float[FaceMotion.Size]);
            // Two on one mesh are still a question.
            Add("Double", "jawOpen", "jaw_open");
            Assert.AreEqual(MapState.Ambiguous, Bind().Labels[(int)C.JawOpen].State);
        }

        [TestCase("mouth_", "")]
        [TestCase("Fcl_MTH_", "Fcl_EYE_Close")]
        public void VowelsOnSeveralMeshesStayOneMouth(string front, string extra)
        {
            var names = "AIUEO".Select(v => front + (front == "mouth_" ? char.ToLower(v) : v)).Append(extra).Where(n => n != "").ToArray();
            Add("Face", names);
            Add("Teeth", names);
            var map = Bind();
            Assert.True(map.HasMid);
            foreach (var c in new[] { C.JawOpen, C.MouthStretchLeft, C.MouthStretchRight, C.MouthPucker, C.MouthFunnel }) output[(int)c] = 1;
            map.Apply(output);
            foreach (var part in new[] { "Face", "Teeth" })
                Assert.LessOrEqual(names.Where(n => n != extra).Sum(n => Weight(part, n)), 100.01f, part);
            Assert.Greater(Weight("Teeth", names[2]), 0);
        }

        [Test] public void AShapeChosenByHandIsNeverTaken()
        {
            Add("Face", "brow_up", "brow_down");
            Assert.True(Bind().Has(C.BrowOuterUpLeft));
            profile.rules[(int)C.BrowInnerUp].key = "Face | brow_up";
            var map = Bind();
            Assert.AreEqual("brow_up", map.Labels[(int)C.BrowInnerUp].Name);
            Assert.False(map.Has(C.BrowOuterUpLeft));
            Assert.True(map.Has(C.BrowDownLeft));
        }

        [Test] public void AnOldChoiceForSomethingElseStays()
        {
            Add("Face", "blendShape1.jawOpen", "blendShape1.eyeBlinkLeft");
            profile.rules[(int)C.MouthFunnel].key = "Face | blendShape1.jawOpen";
            profile.rules[(int)C.EyeSquintLeft].key = "Face | blendShape1.eyeBlinkLeft";
            var map = Bind();
            Assert.True(map.Has(C.MouthFunnel) && map.Has(C.EyeSquintLeft));
            Assert.False(map.Has(C.JawOpen) || map.Has(C.EyeBlinkLeft));
        }

        [TestCase("mouth_a mouth_i mouth_u mouth_e mouth_o", "mouth_a")]
        [TestCase("Fcl_MTH_A Fcl_MTH_I Fcl_MTH_U Fcl_MTH_E Fcl_MTH_O Fcl_EYE_Close", "Fcl_MTH_A")]
        public void TeethWithOnlyAnAFollowAFaceWithAllVowels(string face, string teeth)
        {
            Add("Teeth", teeth);
            Add("Face", face.Split(' '));
            var map = Bind();
            Assert.True(map.HasMid && map.Has(C.MouthStretchLeft));
            output[(int)C.JawOpen] = 1;
            map.Apply(output);
            Assert.AreEqual(100, Weight("Teeth", teeth), .01f);
            Assert.AreEqual(100, Weight("Face", teeth), .01f);
            output[(int)C.MouthPucker] = 1;
            map.Apply(output);
            Assert.AreEqual(0, Weight("Teeth", teeth), .01f);
            Assert.AreEqual(Weight("Face", teeth), Weight("Teeth", teeth), .01f);
        }

        [Test] public void AnIrisServesBothEffectsAndKeepsItsStrengthWhenChosen()
        {
            Add("Face", "eyeBlinkLeft", "eyeBlinkRight", "eyeWideLeft", "eyeWideRight", "EyeConstrict", "EyeDilation", "other");
            const string iris = "Face | EyeConstrict";
            ReboundShapes Chosen(params string[] keys) => new ReboundShapes { chosen = true, shapes = keys.Select(k => new ReboundShape { left = k, right = k, amount = 1 }).ToArray() };
            profile.rebound.smaller = Chosen(iris);
            var map = Bind();
            Assert.AreEqual(1, map.Rebounders(ReboundPart.Wide).Count, "Still there for wide eyes");
            Assert.AreEqual(1, map.Rebounders(ReboundPart.Bigger).Count);
            output[(int)C.EyeWideLeft] = output[(int)C.EyeWideRight] = 1;
            map.Apply(output);
            Assert.AreEqual(70, Weight("Face", "EyeConstrict"), .01f);
            profile.wideShapes = Chosen(iris, "Face | other");
            Bind().Apply(output);
            Assert.AreEqual(70, Weight("Face", "EyeConstrict"), .01f, "The same after it was chosen");
        }

        [Test] public void WhatWasFoundOnManyMeshesCanBeSaved()
        {
            for (int i = 0; i < ReboundShapes.MaxShapes + 1; i++) Add("Mesh" + i, "EyeConstrict", "EyeDilation");
            Add("Face", "eyeBlinkLeft", "eyeBlinkRight");
            var found = Bind().Rebounders(ReboundPart.Bigger).Select(r => r.Setting).ToArray();
            Assert.IsNotEmpty(found);
            Assert.True(new ReboundShapes { chosen = true, shapes = found }.Valid);
        }

        [Test] public void ShortWordsOnlyCountBesideOthersOfMmd()
        {
            Add("Face", "上", "怒り", "びっくり", "まばたき");
            var map = Bind();
            Assert.False(map.Has(C.BrowOuterUpLeft) || map.Has(C.BrowDownLeft) || map.Has(C.EyeWideLeft));
        }

        [Test] public void EyesWithBonesKeepThemUnlessTheUsualNamesAreThere()
        {
            Add("Face", "Eye_Left_Left", "Eye_Left_Right", "Eye_Left_Look_Up", "Eye_Right_Left", "Eye_Right_Right");
            Assert.True(Bind().EyeBone(1) && !Bind().Has(C.EyeLookOutLeft));
            var map = Bind(false);
            Assert.AreEqual(Mapping.To("Eye_Left_Left", true), map.Labels[(int)C.EyeLookOutLeft]);
            Assert.AreEqual(Mapping.To("Eye_Right_Left", true), map.Labels[(int)C.EyeLookInRight]);
        }

        [Test] public void AnIrisIsOnlyFoundByAClearName()
        {
            Add("Face", "EyeClosedLeft", "EyeClosedRight", "EyeWideLeft", "EyeWideRight", "EyeConstrictLeft", "EyeConstrictRight", "eye_small");
            var map = Bind();
            Assert.AreEqual(1, map.Rebounders(ReboundPart.Wide).Count);
            Assert.False(map.HasIrisRebound, "Shrinking alone is no bounce");
            output[(int)C.EyeWideLeft] = 1;
            map.Apply(output);
            Assert.AreEqual(70, Weight("Face", "EyeConstrictLeft"), .01f, "Never all the way");
            Assert.Zero(Weight("Face", "EyeConstrictRight"));
            Assert.Zero(Weight("Face", "eye_small"));
        }

        [Test] public void EyesThatShrinkTheirIrisThemselvesAreNotShrunkTwice()
        {
            Add("Face", "まばたき", "困る", "ウィンク", "ウィンク右", "びっくり", "瞳小", "瞳大");
            var map = Bind();
            Assert.True(map.Has(C.EyeWideLeft) && map.HasIrisRebound);
            Assert.Zero(map.Rebounders(ReboundPart.Wide).Count);
        }
    }
}
