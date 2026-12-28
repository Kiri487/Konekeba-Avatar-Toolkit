using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Studio.Validation
{
    [InitializeOnLoad, CustomEditor(typeof(AvatarPreview), true)]
    public sealed class AvatarPreviewInspector : Editor
    {
        const string Choice = "Studio.Preview.Guid";
        const string DefaultConfig = "UserSettings/StudioPrefabGuid.txt";
        static string Guid
        {
            get
            {
                var value = SessionState.GetString(Choice, "default");
                if (value != "default") return value;
                var saved = new FaceStore(FaceStore.Local).LoadDaily().prefabGuid;
                if (Asset(saved))
                {
                    SessionState.SetString(Choice, saved);
                    return saved;
                }
                return File.Exists(DefaultConfig) ? File.ReadAllText(DefaultConfig).Trim() : "";
            }
        }
        static GameObject Asset(string guid) => string.IsNullOrEmpty(guid) ? null :
            AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
        static string Key(string guid, int i) => Choice + guid + "." + i;
        GameObject inspected;
        string[] options;
        string summary, warnings;

        static AvatarPreviewInspector()
        {
            AvatarPreview.OpenPrefab = () => Open(Guid);
            AvatarPreview.OpenGarment = Asset;
            AvatarPreview.LoadHair = PrefabHair.Load;
            AvatarPreview.OpenModel = guid =>
            {
                if (!Asset(guid)) throw new InvalidDataException("Missing model file");
                var binding = Open(guid);
                // The Inspector then shows and edits the model that is worn.
                SessionState.SetString(Choice, guid);
                return binding;
            };
        }

        static IAvatarBinding Open(string guid) => PrefabAdapter.Create(Asset(guid), Enumerable.Range(0, 3)
            .Select(i => SessionState.GetString(Key(guid, i), "")).ToArray(), PreviewAnimation.Safe, guid, PrefabHair.Load);

        void OnEnable() => EditorApplication.projectChanged += Invalidate;
        void OnDisable() => EditorApplication.projectChanged -= Invalidate;
        void Invalidate() => inspected = null;

        // An unassigned texture slot is valid. Report only broken serialized references.
        static string MissingTextures(Material mat)
        {
            if (!mat) return "Missing material";
            if (!mat.shader || !mat.shader.isSupported || mat.shader.name.Contains("ErrorShader"))
                return mat.name + " — unsupported shader";
            using var data = new SerializedObject(mat);
            var textures = data.FindProperty("m_SavedProperties.m_TexEnvs");
            if (textures == null) return null;
            var missing = new System.Collections.Generic.List<string>();
            for (int i = 0; i < textures.arraySize; i++)
            {
                var pair = textures.GetArrayElementAtIndex(i);
                var texture = pair.FindPropertyRelative("second.m_Texture");
                if (texture != null && !texture.objectReferenceValue && texture.objectReferenceInstanceIDValue != 0)
                    missing.Add(pair.FindPropertyRelative("first").stringValue);
            }
            return missing.Count > 0 ? mat.name + " — " + string.Join(", ", missing) : null;
        }

        void Scan(GameObject asset)
        {
            var shapes = ExpressionBinding.Scan(asset.transform);
            var auto = ExpressionBinding.Map(shapes, null);
            var transforms = asset.GetComponentsInChildren<Transform>(true);
            int missing = transforms.Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
            summary = $"Humanoid: {asset.GetComponentsInChildren<Animator>(true).Count(a => a.avatar && a.avatar.isHuman)}   " +
                $"Skins: {asset.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length}   Shapes: {shapes.Length}\n" +
                $"Missing scripts: {missing} (visual copy only)\n" +
                $"Auto L/R/Both: {auto.HasLeft}/{auto.HasRight}/{auto.Combined}";
            warnings = string.Join("\n", asset.GetComponentsInChildren<Renderer>(true)
                .SelectMany(x => x.sharedMaterials).Distinct().Select(MissingTextures).Where(x => x != null));
            options = new[] { "Auto", "Disabled" }.Concat(shapes.Select(x => x.Key)).ToArray();
            inspected = asset;
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var guid = Guid;
            var asset = Asset(guid);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Local Prefab (Editor session)", EditorStyles.boldLabel);
            var selected = (GameObject)EditorGUILayout.ObjectField("Prefab", asset, typeof(GameObject), false);
            if (selected != asset)
            {
                if (selected && !PrefabUtility.IsPartOfPrefabAsset(selected)) return;
                guid = selected ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(selected)) : "";
                SessionState.SetString(Choice, guid);
                asset = selected;
            }
            if (!asset) return;
            if (asset != inspected) Scan(asset);
            EditorGUILayout.HelpBox(summary, MessageType.Info);
            if (warnings.Length > 0) EditorGUILayout.HelpBox("Material references\n" + warnings, MessageType.Warning);
            var labels = new[] { "Left blink", "Right blink", "Both blink" };
            for (int i = 0; i < labels.Length; i++)
            {
                string current = SessionState.GetString(Key(guid, i), "");
                int index = current == "" ? 0 : System.Array.IndexOf(options, current);
                if (index < 0) EditorGUILayout.HelpBox("Mapping no longer resolves", MessageType.Warning);
                var next = EditorGUILayout.Popup(labels[i], index, options);
                if (next != index && next >= 0)
                    SessionState.SetString(Key(guid, i), next == 0 ? "" : options[next]);
            }
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
                if (GUILayout.Button("Load Prefab / Apply mappings")) ((AvatarPreview)target).ChooseModel(0);
        }
    }
}
