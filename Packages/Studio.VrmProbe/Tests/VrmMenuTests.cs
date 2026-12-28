using System;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class VrmMenuTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void LocalChoicesFollowLegacySlotsEvenWhenAFileIsMissing(bool second)
        {
            var legacy = VrmPreview.ReadMenu(second,Array.Empty<string>());
            string[] expected = second ? new[] { "VRM 1","VRM 2" } : new[] { "VRM" };
            CollectionAssert.AreEqual(expected,legacy.labels);
            int start = expected.Length;
            var a = Path.GetFullPath("Missing A.vrm");
            var b = Path.GetFullPath("Missing B.VRM");
            var menu = VrmPreview.ReadMenu(second,new[] { " A | "+a,"", "B|"+b });
            Assert.AreEqual(start+2,menu.labels.Length);
            for (int i=0;i<start;i++)
            {
                Assert.AreEqual(expected[i],menu.labels[i]);
                Assert.IsNull(menu.paths[i]);
            }
            Assert.AreEqual("A",menu.labels[start]);
            Assert.AreEqual(a,menu.paths[start]);
            Assert.AreEqual("B",menu.labels[start+1]);
            Assert.AreEqual(b,menu.paths[start+1]);
        }

        // The first character of a new user looks through the older menu, which is usually not there.
        [Test]
        public void AMissingOldMenuIsNoFailure()
        {
            var host = new GameObject("Synthetic VRM preview");
            try
            {
                var preview = host.AddComponent<VrmPreview>();
                object Call(string name, params object[] values) =>
                    typeof(VrmPreview).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(preview, values);
                Call("Awake");
                Assert.DoesNotThrow(() => Call("ExternalPath", 1));
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }
        }

        // Made-up files without a model: only the version decides which reason is given.
        [TestCase("VRMC_vrm", true)]
        [TestCase("VRM", false)]
        [TestCase("VRMC_vrm\",\"VRM", false)]
        public void TheNewerFormatIsNamedAsTheReason(string extensions, bool newer)
        {
            var json = Encoding.ASCII.GetBytes("{\"asset\":{\"version\":\"2.0\"},\"extensionsUsed\":[\"" + extensions + "\"]}");
            Array.Resize(ref json, (json.Length + 3) / 4 * 4);
            for (int i = json.Length - 1; json[i] == 0; i--) json[i] = (byte)' ';
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".vrm");
            using (var writer = new BinaryWriter(File.Create(file)))
            {
                writer.Write(0x46546C67);
                writer.Write(2);
                writer.Write(28 + json.Length);
                writer.Write(json.Length);
                writer.Write(0x4E4F534A);
                writer.Write(json);
                writer.Write(0);
                writer.Write(0x004E4942);
            }
            var host = new GameObject("Synthetic VRM preview");
            try
            {
                var preview = host.AddComponent<VrmPreview>();
                var load = typeof(VrmPreview).GetMethod("LoadFile", BindingFlags.Instance | BindingFlags.NonPublic);
                var error = Assert.Throws<TargetInvocationException>(() => load.Invoke(preview, new object[] { file })).InnerException;
                Assert.AreEqual(newer, error is InvalidDataException && error.Message == "VRM 1.0", error.ToString());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                File.Delete(file);
            }
        }

        [TestCase("Prefab")]
        [TestCase("VRM")]
        [TestCase("A")]
        [TestCase(" ")]
        public void AmbiguousLabelsAreRejected(string label)
        {
            string path = Path.GetFullPath("Sample.vrm");
            Assert.Throws<InvalidDataException>(() => VrmPreview.ReadMenu(false,new[] { "A|"+path,label+"|"+path }));
        }

        [TestCase("B|relative.vrm")]
        [TestCase("broken")]
        [TestCase("B|")]
        public void MalformedEntriesCannotShiftLaterSlots(string line)
        {
            Assert.Throws<InvalidDataException>(() => VrmPreview.ReadMenu(false,new[] { line,"C|"+Path.GetFullPath("C.vrm") }));
        }
    }
}
