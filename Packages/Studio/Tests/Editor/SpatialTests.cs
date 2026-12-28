using System.IO;
using NUnit.Framework;
using Studio.Validation;
using UnityEngine;

namespace Studio.Tests
{
    public class SpatialTests
    {
        string root;
        FaceStore store;
        SpatialCalibration space;

        [SetUp]
        public void Setup()
        {
            root = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString());
            store = new FaceStore(root);
            space = new SpatialCalibration(store, "fixture");
            space.Begin();
        }

        [TearDown]
        public void Cleanup()
        {
            if (Directory.Exists(root)) Directory.Delete(root,true);
        }

        void Collect()
        {
            space.Capture(2, 0);
            var s = new SpatialSample { width=.4f, left=new Vector3(-.1f,.1f,.05f),
                right=new Vector3(.1f,.1f,.05f), leftPad=Vector3.up*.06f, rightPad=Vector3.up*.06f };
            for (int i=1; i<=15; i++)
            {
                s.left.y = i%5 == 0 ? .18f : .1f + .002f*Mathf.Sin(i);
                space.Observe(s,i,i,i*.03);
                space.Observe(s,i+1,i,i*.03+.01);
                if (i<15) Assert.True(space.Taking);
            }
            Assert.False(space.Taking);
            Assert.AreEqual(.1f,space.Draft.samples[2].left.y,.002f);
        }

        [Test]
        public void MissingPartialCancelResetAndIsolation()
        {
            Assert.AreEqual(0,space.Current.mask);
            Assert.AreEqual(SpatialMode.Auto,space.Current.mode);
            space.Skip();
            Assert.False(space.Save());
            Collect();
            space.Draft.mode = SpatialMode.Manual;
            space.Draft.strength = .6f;
            Assert.True(space.Save());
            space.Begin();
            space.Draft.samples[2] = default;
            Assert.False(space.Save());
            space.Cancel();
            Assert.True(space.Current.Valid());
            Assert.AreEqual(0,new SpatialCalibration(store,"other").Current.mask);
            var loaded = new SpatialCalibration(store,"fixture");
            Assert.AreEqual(.6f,loaded.Current.strength);
            Assert.True(loaded.Save(true));
            Assert.AreEqual(0,new SpatialCalibration(store,"fixture").Current.mask);
        }

        [Test]
        public void BackupAndFailedSaveKeepWorkingProfile()
        {
            Collect();
            Assert.True(space.Save());
            string file = Directory.GetFiles(root,"*.json")[0];
            space.Begin();
            space.Draft.mode = SpatialMode.Off;
            Assert.True(space.Save());
            File.WriteAllText(file,"{}");
            Assert.AreEqual(4,new SpatialCalibration(store,"fixture").Current.mask);
            File.WriteAllText(file+".bak","{}");
            Assert.AreEqual(0,new SpatialCalibration(store,"fixture").Current.mask);
            File.WriteAllText(file,"{\"version\":99}");
            Assert.False(space.Save(true));
            Assert.AreEqual(4,space.Current.mask);
        }

        [Test]
        public void UnreadablePrimaryIsNotReplacedAsCorrupt()
        {
            Collect();
            Assert.True(space.Save());
            string file = Directory.GetFiles(root,"*.json")[0];
            var original = File.ReadAllBytes(file);
            space.Begin();
            space.Draft.mode = SpatialMode.Off;
            using (File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Delete))
                Assert.False(space.Save());
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            Assert.False(File.Exists(file+".bad"));
            Assert.False(File.Exists(file+".tmp"));
            Assert.AreEqual(SpatialMode.Auto,space.Current.mode);
        }

        [Test]
        public void FailedWriteKeepsLiveProfileAndRetryableDraft()
        {
            Collect();
            Assert.True(space.Save());
            string file = Directory.GetFiles(root,"*.json")[0];
            var original = File.ReadAllBytes(file);
            space.Begin();
            space.Draft.mode = SpatialMode.Off;
            Directory.CreateDirectory(file+".tmp");
            Assert.False(space.Save());
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            Assert.False(File.Exists(file+".bak"));
            Assert.AreEqual(SpatialMode.Auto,space.Current.mode);
            Assert.AreEqual(SpatialMode.Off,space.Draft.mode);
            Directory.Delete(file+".tmp");
            Assert.True(space.Save());
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file+".bak"));
            Assert.AreEqual(SpatialMode.Off,new SpatialCalibration(store,"fixture").Current.mode);
        }

        [TestCase("avatar-test")]
        [TestCase("performer-test")]
        [TestCase("space")]
        public void RepairPreservesBackupAndRefusesFutureVersion(string id)
        {
            var motion = new FaceMotion();
            bool Save() => id == "space" ? space.Save() : store.Save(id,motion) == FaceStore.Saved;
            if (id == "space") Collect();
            Assert.True(Save());
            string file = Directory.GetFiles(root,"*.json")[0];
            var first = File.ReadAllBytes(file);
            if (id == "space")
            {
                space.Begin();
                space.Draft.mode = SpatialMode.Off;
            }
            motion.Calibration.neutral[0] = .1f;
            motion.Profile.rules[0].key = "OFF";
            Assert.True(Save());
            CollectionAssert.AreEqual(first,File.ReadAllBytes(file+".bak"));

            File.WriteAllText(file,"{}");
            if (id == "space") space.Begin();
            Assert.True(Save());
            Assert.AreEqual("{}",File.ReadAllText(file+".bad"));
            CollectionAssert.AreEqual(first,File.ReadAllBytes(file+".bak"));

            const string future = "{\"version\":99}";
            File.WriteAllText(file,future);
            if (id == "space")
            {
                Assert.Zero(new SpatialCalibration(store,"fixture").Current.mask);
                space.Begin();
            }
            else Assert.AreEqual("Newer version - kept current",store.Load(id,motion));
            Assert.False(Save());
            Assert.AreEqual(future,File.ReadAllText(file));
            CollectionAssert.AreEqual(first,File.ReadAllBytes(file+".bak"));
            Assert.False(File.Exists(file+".tmp"));
        }

        [Test]
        public void UnstableOrStaleRequiresRetry()
        {
            space.Capture(0, 1);
            for (int i=1; i<=24; i++)
                space.Observe(new SpatialSample {width=i%2==0 ? .4f : .6f},i,i,1+i*.04);
            Assert.True(space.Taking);
            space.Tick(10);
            Assert.False(space.Taking);
            Assert.AreEqual(0,space.Draft.mask);
        }
    }
}
