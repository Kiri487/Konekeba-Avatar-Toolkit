using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using System.IO;
using System.Linq;

namespace Studio
{
    public sealed class ProbeBuild : IFilterBuildAssemblies
    {
        static bool buildingProbe;
        public int callbackOrder => 0;
        public string[] OnFilterAssemblies(BuildOptions options, string[] assemblies)
            => buildingProbe ? assemblies.Where(a => Path.GetFileName(a) != "MCPForUnity.Runtime.dll").ToArray() : assemblies;

        public static string Build(string output)
        {
            const string path = "Assets/StudioProbe.unity";
            if (!File.Exists(path))
            {
                if (!Application.isBatchMode) throw new FileNotFoundException(path);
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
                new GameObject("Studio", typeof(Probe));
                if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException();
            }
            buildingProbe = true;
            try
            {
                var report = BuildPipeline.BuildPlayer(new[] { path }, output,
                    BuildTarget.StandaloneWindows64, BuildOptions.None);
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException(report.summary.result.ToString());
                return report.summary.result.ToString();
            }
            finally { buildingProbe = false; }
        }

        public static void Run() => Build(System.Environment.GetEnvironmentVariable("STUDIO_EXE"));
    }
}
