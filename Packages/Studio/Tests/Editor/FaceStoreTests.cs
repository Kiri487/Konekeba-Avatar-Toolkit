using System.IO;
using NUnit.Framework;
using Studio.Validation;
using UnityEngine;

namespace Studio.Tests
{
    public class FaceStoreTests
    {
        const string Id = "avatar-test";
        string root;
        FaceStore store;
        FaceMotion motion;

        [SetUp]
        public void Setup()
        {
            root = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString());
            store = new FaceStore(root);
            motion = new FaceMotion();
        }

        [TearDown]
        public void Cleanup()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        bool Save(float share)
        {
            motion.Profile.neckShare = share;
            return store.Save(Id, motion) == FaceStore.Saved;
        }

        float Read(string id = Id)
        {
            var loaded = new FaceMotion();
            loaded.Profile.neckShare = 0;
            store.Load(id, loaded);
            return loaded.Profile.neckShare;
        }

        string Only() => Directory.GetFiles(root, "*.json")[0];

        [Test]
        public void BackupIsReadWhenTheFileIsBroken()
        {
            Assert.True(Save(.1f) && Save(.2f));
            Assert.AreEqual(.2f, Read());
            Assert.AreEqual(0, Read("avatar-other"));
            File.WriteAllText(Only(), "{}");
            Assert.AreEqual(.1f, Read());
            File.WriteAllText(Only() + ".bak", "{}");
            Assert.AreEqual(0, Read());
        }

        [Test]
        public void UnreadablePrimaryIsNotReplacedAsCorrupt()
        {
            Assert.True(Save(.1f));
            string file = Only();
            var original = File.ReadAllBytes(file);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Delete)) Assert.False(Save(.2f));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(file));
            Assert.False(File.Exists(file + ".bad"));
            Assert.False(File.Exists(file + ".tmp"));
        }

        [Test]
        public void FailedWriteKeepsTheFileAndCanBeRetried()
        {
            Assert.True(Save(.1f));
            string file = Only();
            var original = File.ReadAllBytes(file);
            Directory.CreateDirectory(file + ".tmp");
            Assert.False(Save(.2f));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(file));
            Assert.False(File.Exists(file + ".bak"));
            Directory.Delete(file + ".tmp");
            Assert.True(Save(.2f));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(file + ".bak"));
        }

        [TestCase("avatar-test")]
        [TestCase("performer-test")]
        public void RepairPreservesBackupAndRefusesFutureVersion(string id)
        {
            bool Save() => store.Save(id, motion) == FaceStore.Saved;
            Assert.True(Save());
            string file = Only();
            var first = File.ReadAllBytes(file);
            motion.Calibration.neutral[0] = .1f;
            motion.Profile.rules[0].key = "OFF";
            Assert.True(Save());
            CollectionAssert.AreEqual(first, File.ReadAllBytes(file + ".bak"));

            File.WriteAllText(file, "{}");
            Assert.True(Save());
            Assert.AreEqual("{}", File.ReadAllText(file + ".bad"));
            CollectionAssert.AreEqual(first, File.ReadAllBytes(file + ".bak"));

            const string future = "{\"version\":99}";
            File.WriteAllText(file, future);
            Assert.AreEqual("Newer version - kept current", store.Load(id, motion));
            Assert.False(Save());
            Assert.AreEqual(future, File.ReadAllText(file));
            CollectionAssert.AreEqual(first, File.ReadAllBytes(file + ".bak"));
            Assert.False(File.Exists(file + ".tmp"));
        }
    }
}
