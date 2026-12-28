using System;
using Klak.Spout;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class OutputBuild
{
    public static void Run()
    {
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.companyName = "Konekeba";
        PlayerSettings.productName = "KonekebaOutput";
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow = PlayerSettings.runInBackground = true;
        // Required by the Unity Personal plan.
        PlayerSettings.SplashScreen.show = PlayerSettings.SplashScreen.showUnityLogo = true;
        // Nothing is meant to be sent. There is no public property for the statistics about the computer.
        var settings = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
        settings.FindProperty("submitAnalytics").boolValue = false;
        settings.ApplyModifiedPropertiesWithoutUndo();
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
            new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var camera = new GameObject("Output", typeof(Camera)).GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.cullingMask = 0;
        camera.allowHDR = camera.allowMSAA = false;
        var receiver = new GameObject("Receiver").AddComponent<SpoutReceiver>();
        receiver.SetResources(AssetDatabase.LoadAssetAtPath<SpoutResources>(
            "Packages/jp.keijiro.klak.spout/Editor/SpoutResources.asset"));
        camera.gameObject.AddComponent<OutputWindow>().Bind(receiver);
        EditorSceneManager.SaveScene(scene, "Assets/Output.unity");
        AssetDatabase.SaveAssets();
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Output.unity" },
            Environment.GetEnvironmentVariable("STUDIO_EXE"), BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException(report.summary.result.ToString());
        Debug.Log("OUTPUT_BUILD Succeeded");
    }
}
