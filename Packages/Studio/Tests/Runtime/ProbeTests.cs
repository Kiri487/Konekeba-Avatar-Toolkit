using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections;

namespace Studio.Tests
{
    public class ProbeTests
    {
        [UnityTest]
        public IEnumerator Loads()
        {
            var go = new GameObject();
            try { Assert.AreEqual(.3f, go.AddComponent<Probe>().Left); }
            finally { Object.Destroy(go); }
            yield return null;
            Assert.IsTrue(go == null);
        }
    }
}
