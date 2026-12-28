using UnityEditor;

namespace Studio.Validation
{
    // Only compiled with UniVRM.
    [InitializeOnLoad]
    public static class PreviewScene
    {
        static PreviewScene() => PrefabPreviewScene.Prefer<VrmPreview>("Assets/StudioVrmPreview.unity");
    }
}
