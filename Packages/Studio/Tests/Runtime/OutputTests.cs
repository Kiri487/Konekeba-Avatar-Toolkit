using NUnit.Framework;
using UnityEngine;
using System.IO;

namespace Studio.Tests
{
    public class OutputTests
    {
        [Test]
        public void StraightAlphaAndFrame()
        {
            var go = new GameObject();
            try
            {
                var pattern = go.AddComponent<Pattern>();
                foreach (int size in new[] { 256, 512, 256 })
                {
                    pattern.Draw(size, .3f);
                    Assert.AreEqual(size, pattern.Texture.width);
                    Assert.AreEqual(Color.clear, pattern.Pixel(.1f,.5f));
                    Assert.AreEqual(Color.red, pattern.Pixel(.3f,.5f));
                    var half = pattern.Pixel(.5f,.5f);
                    Assert.AreEqual(1, half.g);
                    Assert.AreEqual(.5f, half.a, .004f);
                    Assert.AreEqual(.5f, pattern.Pixel(.8f,.5f).a, .015f);
                    Assert.AreEqual(pattern.Frame % 2, pattern.Pixel(.03f,.1f).a);
                    Assert.AreEqual(1, pattern.Pixel(.25f,.875f).a);
                    pattern.Draw(size, 1);
                    Assert.AreEqual(0, pattern.Pixel(.25f,.875f).a);
                    Assert.AreEqual(1, pattern.Pixel(.75f,.875f).a);
                }
                pattern.enabled = false;
                Assert.IsNull(pattern.Texture);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ProbeUsesLegacyOnlyBeforeFirstUserSave()
        {
            string path = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString());
            string legacy = path + ".legacy";
            try
            {
                Assert.AreEqual(256, ProbeSettings.Load(path, legacy));
                File.WriteAllText(legacy, "512");
                Assert.AreEqual(512, ProbeSettings.Load(path, legacy));
                ProbeSettings.Save(path, 256);
                Assert.AreEqual(256, ProbeSettings.Load(path, legacy));
                ProbeSettings.Save(path, 512);
                File.Delete(path);
                Assert.AreEqual(256, ProbeSettings.Load(path, legacy));
                Assert.AreEqual("512", File.ReadAllText(legacy));
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".bak");
                File.Delete(legacy);
            }
        }

        [Test]
        public void SettingsRecovery()
        {
            string path = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString());
            try
            {
                Assert.AreEqual(256, ProbeSettings.Load(path));
                File.WriteAllText(path, "512");
                Assert.AreEqual(512, ProbeSettings.Load(path));
                ProbeSettings.Save(path, 256);
                Assert.AreEqual(256, ProbeSettings.Load(path));
                File.WriteAllText(path, "bad");
                Assert.AreEqual(512, ProbeSettings.Load(path));
                Assert.Throws<InvalidDataException>(() => ProbeSettings.Save(path, 256));
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".bak");
            }
        }
    }
}
