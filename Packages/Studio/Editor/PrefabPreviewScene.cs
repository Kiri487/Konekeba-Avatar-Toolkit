using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Studio.Validation
{
    // Characters only appear in a scene with a preview. It is opened, or made the first time, when the user starts.
    public static class PrefabPreviewScene
    {
        public const string Plain = "Assets/StudioPrefabPreview.unity";
        static (Type preview, string path) best = (typeof(AvatarPreview), Plain);

        // For the optional package, whose preview shows the same models and also reads VRM files.
        public static void Prefer<T>(string path) where T : AvatarPreview => best = (typeof(T), path);

        public static void Play()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !Prepare()) return;
            EditorApplication.EnterPlaymode();
        }

        // False when the user would rather keep the open scene.
        public static bool Prepare()
        {
            var found = Object.FindObjectOfType<AvatarPreview>();
            if (Fits(found ? found.GetType() : null, found ? found.gameObject.scene.path : null, best.preview)) return true;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            Open(best.preview, best.path);
            return true;
        }

        // A preview that the user placed in a scene of their own is left alone.
        public static bool Fits(Type found, string scene, Type wanted) =>
            found != null && (wanted.IsAssignableFrom(found) || scene != Plain);

        static void Open(Type preview, string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path))
            {
                EditorSceneManager.OpenScene(path);
                // The scene of a preview whose package is gone, or one that was emptied, stays as it is.
                if (Object.FindObjectOfType<AvatarPreview>()) return;
                path = AssetDatabase.GenerateUniqueAssetPath(path);
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Camera Create(string name, int depth)
            {
                var camera = new GameObject(name).AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.17f,.21f,.28f);
                camera.orthographic = true;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = 20;
                camera.depth = depth;
                return camera;
            }
            Create("Full body", 0).gameObject.AddComponent(preview);
            var light = new GameObject("Key light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(35, 155, 0);
            EditorSceneManager.SaveScene(scene, path);
        }
    }
}
