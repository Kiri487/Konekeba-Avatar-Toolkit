using System.Linq;
using NUnit.Framework;
using Studio.Validation;
using UnityEditor.Compilation;

namespace Studio.Tests
{
    public class AssemblyTests
    {
        [Test]
        public void PureCore()
        {
            foreach (var reference in typeof(Eye).Assembly.GetReferencedAssemblies())
                Assert.That(reference.Name, Does.Match(@"^(mscorlib|netstandard|System(\..*)?)$"));
            Assert.AreEqual(1f, Eye.Close(.3f, 1));
        }

        [Test]
        public void SharedRuntimeOnlyUsesCoreFrameworkAndUnityEngine()
        {
            var runtime = typeof(AvatarPreview).Assembly;
            Assert.AreEqual("Studio.Runtime", runtime.GetName().Name);
            foreach (var reference in runtime.GetReferencedAssemblies())
                Assert.That(reference.Name, Does.Match(
                    @"^(mscorlib|netstandard|System(\..*)?|UnityEngine(\..*)?|Studio\.Core)$"));
        }

        [Test]
        public void PlayerGraphKeepsIntegrationsDownstream()
        {
            var player = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies);
            var core = player.Single(a => a.name == "Studio.Core");
            var runtime = player.Single(a => a.name == "Studio.Runtime");
            Assert.IsEmpty(core.assemblyReferences);
            // Unity can add engine modules such as UnityEngine.UI automatically.
            var dependencies = runtime.assemblyReferences.Select(a => a.name)
                .Where(name => !name.StartsWith("UnityEngine.")).ToArray();
            CollectionAssert.AreEquivalent(new[] { core.name }, dependencies);
            foreach (var assembly in player.Where(a => a.name.StartsWith("Studio.")))
            {
                StringAssert.DoesNotContain(".Editor", assembly.name);
                StringAssert.DoesNotContain(".Tests", assembly.name);
            }
            var vrm = player.SingleOrDefault(a => a.name == "Studio.VrmProbe");
            if (vrm != null)
                CollectionAssert.Contains(vrm.assemblyReferences.Select(a => a.name), runtime.name);
        }
    }
}
