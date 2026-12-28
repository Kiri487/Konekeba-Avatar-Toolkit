using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class MotionTests
    {
        static MotionClip Make(int count, Func<int, Vector3> place, float yaw = 0, Action<int, float[]> pull = null)
        {
            var poses = Enumerable.Range(0, count).Select(i =>
            {
                var pose = new HumanPose { bodyPosition = place(i), bodyRotation = Quaternion.Euler(0, yaw, 0), muscles = new float[HumanTrait.MuscleCount] };
                pull?.Invoke(i, pose.muscles);
                return pose;
            }).ToArray();
            return MotionClip.Create(poses, new float[count], new Vector4(.17f, .28f, .25f, .1f));
        }

        [Test]
        public void WalkingStaysInPlaceAndStartsToTheFront()
        {
            // Three metres sideways in the file, which faces the wrong way by a quarter turn, and sways a little.
            var walk = Make(91, i => new Vector3(i / 30f, 1 + .02f * Mathf.Sin(i), .03f * Mathf.Sin(i * .4f)), 90);
            var pose = new HumanPose();
            for (float t = 0; t <= walk.Length; t += .1f)
            {
                walk.Sample(t, ref pose);
                Assert.Less(new Vector2(pose.bodyPosition.x, pose.bodyPosition.z).magnitude, .08f, $"{t} s");
                Assert.Less(Quaternion.Angle(Quaternion.identity, pose.bodyRotation), .1f);
            }
            // Leaning over for a while is no way to go.
            var lean = Make(91, i => new Vector3(i > 30 && i < 60 ? .2f : 0, 1, 0), 20);
            lean.Sample(1.5f, ref pose);
            Assert.AreEqual(.2f, pose.bodyPosition.x, .001f);
            Assert.AreEqual(20, pose.bodyRotation.eulerAngles.y, .1f, "Standing half sideways is part of it");
        }

        [Test]
        public void ATwistPastHalfATurnDoesNotFlash()
        {
            var clip = Make(2, _ => Vector3.up, 0, (i, m) => (m[0], m[1]) = (i == 0 ? 2 : -2, i == 0 ? 0 : 1));
            var pose = new HumanPose();
            for (float t = 0; t <= clip.Length; t += clip.Length / 8)
            {
                clip.Sample(t, ref pose);
                Assert.AreEqual(2, Mathf.Abs(pose.muscles[0]), .001f);
                Assert.AreEqual(t / clip.Length, pose.muscles[1], .001f);
            }
            Assert.Throws<InvalidDataException>(() => Make(2, _ => new Vector3(float.NaN, 0, 0)));
            Assert.Throws<InvalidDataException>(() => Make(0, _ => Vector3.zero));
        }

        [Test]
        public void FilesAreReadWithoutLeavingAnythingInTheProject()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFbx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string Write(string name, string text)
                {
                    var file = Path.Combine(dir, name);
                    File.WriteAllText(file, text);
                    return file;
                }
                var before = Directory.GetFileSystemEntries(Application.dataPath);
                var one = MotionFiles.Read(Write("Lift both arms.fbx", Fbx(true, "take"))).Single();
                Assert.AreEqual("Lift both arms", one.name);
                Assert.AreEqual(1, one.clip.Length, .04f);
                var pose = new HumanPose();
                int arm = Array.IndexOf(HumanTrait.MuscleName, "Left Arm Down-Up");
                one.clip.Sample(0, ref pose);
                float start = pose.muscles[arm];
                one.clip.Sample(1, ref pose);
                Assert.Greater(pose.muscles[arm] - start, .4f);
                CollectionAssert.AreEqual(new[] { "First", "Second" }, MotionFiles.Read(Write("Two.fbx", Fbx(true, "First", "Second"))).Select(m => m.name));

                // Bones that were not at rest when the file was made. What is bent and turned in it stays so.
                int Muscle(string muscle) => Array.IndexOf(HumanTrait.MuscleName, muscle);
                MotionFiles.Read(Write("Bent.fbx", Fbx(true, "take").Replace("\"Model::LeftForeArm\", \"LimbNode\" {\nVersion: 232\nProperties70: {\n",
                    "\"Model::LeftForeArm\", \"LimbNode\" {\nVersion: 232\nProperties70: {\nP: \"Lcl Rotation\", \"Lcl Rotation\", \"\", \"A\",60,-70,0\n"))).Single().clip.Sample(0, ref pose);
                Assert.AreEqual(0, pose.muscles[Muscle("Right Forearm Twist In-Out")], .1f);
                Assert.Greater(Mathf.Abs(pose.muscles[Muscle("Left Forearm Twist In-Out")]), .3f);
                Assert.Less(pose.muscles[Muscle("Left Forearm Stretch")], pose.muscles[Muscle("Right Forearm Stretch")] - .5f);

                void Refused(string file, string why) =>
                    StringAssert.Contains(why, Assert.Throws<InvalidDataException>(() => MotionFiles.Read(file)).Message);
                Refused(Write("Still.fbx", Fbx(true)), "沒有動作");
                Refused(Write("Chain.fbx", Fbx(false, "take")), "人形");
                Refused(Write("Other.bvh", "x"), "FBX");
                Refused(Path.Combine(dir, "Gone.fbx"), "無法讀取");
                CollectionAssert.AreEquivalent(before, Directory.GetFileSystemEntries(Application.dataPath));
            }
            finally { Directory.Delete(dir, true); }
        }

        // The same skeleton with one triangle on the head and on a strand of hair, for tests of models.
        public static string FbxModel()
        {
            string At(float y, float z) => $"1,0,0,0,0,1,0,0,0,0,1,0,0,{y},{z},1";
            string Bone(int id, string name, float y, float z) => $"NodeAttribute: {id + 1}, \"NodeAttribute::{name}\", \"LimbNode\" {{\nTypeFlags: \"Skeleton\"\n}}\n" +
                $"Model: {id}, \"Model::{name}\", \"LimbNode\" {{\nVersion: 232\nProperties70: {{\nP: \"Lcl Translation\", \"Lcl Translation\", \"\", \"A\",0,{y},{z}\n}}\n}}\n";
            string Cluster(int id, string points, float y, float z) => $"Deformer: {id}, \"SubDeformer::\", \"Cluster\" {{\nVersion: 100\nUserData: \"\", \"\"\n" +
                $"Indexes: *{points.Split(',').Length} {{\na: {points}\n}}\nWeights: *{points.Split(',').Length} {{\na: {string.Join(",", points.Split(',').Select(_ => "1"))}\n}}\n" +
                $"Transform: *16 {{\na: {At(-y, -z)}\n}}\nTransformLink: *16 {{\na: {At(y, z)}\n}}\n}}\n";
            var text = Fbx(true);
            // The bones are numbered in the order in which they were added.
            string head = System.Text.RegularExpressions.Regex.Match(text, "Model: (\\d+), \"Model::Head\"").Groups[1].Value;
            return text.Replace("Count: 7\n", "Count: 9\nObjectType: \"Geometry\" {\nCount: 1\n}\nObjectType: \"Deformer\" {\nCount: 3\n}\n")
                .Replace("Objects: {\n", "Objects: {\n" + Bone(800, "Hair", 0, -10) + Bone(810, "Hair_end", -20, 0) +
                    "Geometry: 900, \"Geometry::Body\", \"Mesh\" {\nVertices: *9 {\na: 0,165,0,10,165,0,0,155,-10\n}\nPolygonVertexIndex: *6 {\na: 0,1,-3,2,1,-1\n}\nGeometryVersion: 124\n}\n" +
                    "Model: 901, \"Model::Body\", \"Mesh\" {\nVersion: 232\n}\nDeformer: 910, \"Deformer::\", \"Skin\" {\nVersion: 101\nLink_DeformAcuracy: 50\n}\n" +
                    Cluster(911, "0,1", 165, 0) + Cluster(912, "2", 165, -10))
                .Replace("Connections: {\n", $"Connections: {{\nC: \"OO\",801,800\nC: \"OO\",800,{head}\nC: \"OO\",811,810\nC: \"OO\",810,800\nC: \"OO\",901,0\n" +
                    $"C: \"OO\",900,901\nC: \"OO\",910,900\nC: \"OO\",911,910\nC: \"OO\",912,910\nC: \"OO\",{head},911\nC: \"OO\",800,912\n");
        }

        // A bare skeleton in a T-pose as a text FBX. In every take both upper arms turn up for one second.
        public static string Fbx(bool human, params string[] takes)
        {
            const long Second = 46186158000;
            var bones = new List<(string name, int parent, float x, float y, float z)>();
            int Bone(string name, int parent, float x, float y, float z = 0) { bones.Add((name, parent, x, y, z)); return bones.Count - 1; }
            int hips = Bone("Hips", -1, 0, 100), spine = Bone("Spine", hips, 0, 15), chest = Bone(human ? "Spine1" : "Link", spine, 0, 20);
            if (human)
            {
                Bone("Head", Bone("Neck", chest, 0, 20), 0, 10);
                foreach (var (side, s) in new[] { ("Left", 1), ("Right", -1) })
                {
                    int hand = Bone(side + "Hand", Bone(side + "ForeArm", Bone(side + "Arm", Bone(side + "Shoulder", chest, 5 * s, 15), 12 * s, 0), 28 * s, 0), 25 * s, 0);
                    foreach (var (finger, z) in new[] { ("Index", 3), ("Pinky", -3) })
                        Bone(side + "Hand" + finger + "3", Bone(side + "Hand" + finger + "2", Bone(side + "Hand" + finger + "1", hand, 9 * s, 0, z), 3 * s, 0), 2 * s, 0);
                    Bone(side + "ToeBase", Bone(side + "Foot", Bone(side + "Leg", Bone(side + "UpLeg", hips, 10 * s, -5), 0, -42), 0, -42), 0, -6, 12);
                }
            }
            var objects = new StringBuilder();
            var links = new StringBuilder();
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                objects.Append($"NodeAttribute: {500 + i}, \"NodeAttribute::{b.name}\", \"LimbNode\" {{\nTypeFlags: \"Skeleton\"\n}}\n" +
                    $"Model: {100 + i}, \"Model::{b.name}\", \"LimbNode\" {{\nVersion: 232\nProperties70: {{\n" +
                    $"P: \"Lcl Translation\", \"Lcl Translation\", \"\", \"A\",{b.x},{b.y},{b.z}\n}}\n}}\n");
                links.Append($"C: \"OO\",{500 + i},{100 + i}\nC: \"OO\",{100 + i},{(b.parent < 0 ? 0 : 100 + b.parent)}\n");
            }
            for (int t = 0; t < takes.Length; t++)
            {
                int id = 1000 * (t + 1);
                objects.Append($"AnimationStack: {id}, \"AnimStack::{takes[t]}\", \"\" {{\nProperties70: {{\nP: \"LocalStop\", \"KTime\", \"Time\", \"\",{Second}\n" +
                    $"P: \"ReferenceStop\", \"KTime\", \"Time\", \"\",{Second}\n}}\n}}\nAnimationLayer: {id + 1}, \"AnimLayer::{takes[t]}\", \"\" {{\n}}\n");
                links.Append($"C: \"OO\",{id + 1},{id}\n");
                int next = id + 2;
                foreach (var (name, turn) in new[] { ("LeftArm", 70), ("RightArm", -70), ("Link", 70) })
                {
                    int bone = bones.FindIndex(b => b.name == name);
                    if (bone < 0) continue;
                    int node = next++, curve = next++;
                    objects.Append($"AnimationCurveNode: {node}, \"AnimCurveNode::R\", \"\" {{\nProperties70: {{\nP: \"d|X\", \"Number\", \"\", \"A\",0\n" +
                        "P: \"d|Y\", \"Number\", \"\", \"A\",0\nP: \"d|Z\", \"Number\", \"\", \"A\",0\n}\n}\n" +
                        $"AnimationCurve: {curve}, \"AnimCurve::\", \"\" {{\nDefault: 0.0\nKeyVer: 4008\nKeyTime: *2 {{\na: 0,{Second}\n}}\nKeyValueFloat: *2 {{\na: 0,{turn}\n}}\n" +
                        "KeyAttrFlags: *1 {\na: 4\n}\nKeyAttrDataFloat: *4 {\na: 0,0,0,0\n}\nKeyAttrRefCount: *1 {\na: 2\n}\n}\n");
                    links.Append($"C: \"OO\",{node},{id + 1}\nC: \"OP\",{node},{100 + bone}, \"Lcl Rotation\"\nC: \"OP\",{curve},{node}, \"d|Z\"\n");
                }
            }
            var kinds = string.Concat(new[] { "GlobalSettings", "Model", "NodeAttribute", "AnimationStack", "AnimationLayer", "AnimationCurveNode", "AnimationCurve" }
                .Select(k => $"ObjectType: \"{k}\" {{\nCount: 1\n}}\n"));
            return "; FBX 7.4.0 project file\nFBXHeaderExtension: {\nFBXHeaderVersion: 1003\nFBXVersion: 7400\n}\n" +
                "GlobalSettings: {\nVersion: 1000\nProperties70: {\nP: \"UpAxis\", \"int\", \"Integer\", \"\",1\nP: \"UpAxisSign\", \"int\", \"Integer\", \"\",1\n" +
                "P: \"FrontAxis\", \"int\", \"Integer\", \"\",2\nP: \"FrontAxisSign\", \"int\", \"Integer\", \"\",1\nP: \"CoordAxis\", \"int\", \"Integer\", \"\",0\n" +
                "P: \"CoordAxisSign\", \"int\", \"Integer\", \"\",1\nP: \"UnitScaleFactor\", \"double\", \"Number\", \"\",1\n}\n}\n" +
                "Documents: {\nCount: 1\nDocument: 1, \"\", \"Scene\" {\nRootNode: 0\n}\n}\nReferences: {\n}\n" +
                $"Definitions: {{\nVersion: 100\nCount: 7\n{kinds}}}\nObjects: {{\n{objects}}}\nConnections: {{\n{links}}}\n";
        }
    }
}
