using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    // Finds materials and pictures of the project by number, and brings in pictures from outside.
    [InitializeOnLoad]
    public static class MaterialFiles
    {
        const string Folder = "Assets/Konekeba Images";

        static MaterialFiles()
        {
            AvatarPreview.MaterialKey = Key;
            AvatarPreview.OpenMaterial = Open;
            AvatarPreview.OpenImage = guid => AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guid));
        }

        // A model file may hold several materials, so the file alone is not enough.
        public static string Key(Material material) => AssetDatabase.Contains(material) &&
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string guid, out long id) ? guid + ":" + id : null;

        public static Material Open(string key)
        {
            var path = AssetDatabase.GUIDToAssetPath(key.Split(':')[0]);
            if (path == "") return null;
            var main = AssetDatabase.LoadAssetAtPath<Material>(path);
            return main && Key(main) == key ? main : AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>().FirstOrDefault(m => Key(m) == key);
        }

        // Pictures of the project are used where they are. Others are copied, once.
        public static string Import(string file, Texture like)
        {
            var extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg") throw new InvalidDataException(T("請選擇 PNG 或 JPG 圖片。"));
            var inside = FileUtil.GetProjectRelativePath(Path.GetFullPath(file).Replace('\\', '/'));
            if (inside.StartsWith("Assets/", StringComparison.Ordinal) && AssetDatabase.LoadAssetAtPath<Texture2D>(inside))
                return AssetDatabase.AssetPathToGUID(inside);
            var bytes = File.ReadAllBytes(file);
            if (AssetDatabase.IsValidFolder(Folder))
                foreach (var known in Directory.GetFiles(Folder))
                {
                    var path = known.Replace('\\', '/');
                    if (new FileInfo(path).Length == bytes.Length && AssetDatabase.LoadAssetAtPath<Texture2D>(path) &&
                        File.ReadAllBytes(path).SequenceEqual(bytes)) return AssetDatabase.AssetPathToGUID(path);
                }
            // Broken files are found before anything is added to the project.
            var probe = new Texture2D(2, 2);
            try { if (!probe.LoadImage(bytes, true)) throw new InvalidDataException(T("無法讀取圖片，可能已損壞。")); }
            finally { UnityEngine.Object.DestroyImmediate(probe); }
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));
            var target = AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + Path.GetFileName(file));
            File.WriteAllBytes(target, bytes);
            AssetDatabase.ImportAsset(target);
            if (AssetImporter.GetAtPath(target) is TextureImporter importer)
            {
                Follow(importer, like);
            }
            var guid = AssetDatabase.AssetPathToGUID(target);
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(target)) return guid;
            AssetDatabase.DeleteAsset(target);
            throw new InvalidDataException(T("無法讀取圖片，可能已損壞。"));
        }

        // Same size, sharpness and edges as the picture it replaces.
        internal static void Follow(TextureImporter importer, Texture like)
        {
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(like)) is TextureImporter old && old.textureType == TextureImporterType.Default)
            {
                var settings = new TextureImporterSettings();
                old.ReadTextureSettings(settings);
                importer.SetTextureSettings(settings);
                importer.maxTextureSize = old.maxTextureSize;
                importer.textureCompression = old.textureCompression;
                importer.crunchedCompression = old.crunchedCompression;
                importer.compressionQuality = old.compressionQuality;
            }
            else importer.alphaIsTransparency = importer.DoesSourceTextureHaveAlpha();
            importer.SaveAndReimport();
        }

        static IEnumerable<string> Words(string name) => Regex.Matches(name, "[A-Z]?[a-z]+|[A-Z]+(?![a-z])").Cast<Match>()
            .Select(m => m.Value.ToLowerInvariant()).Distinct();

        // Materials of the project whose names have the most in common come first. Words like "hair" count more
        // than others, then materials that lie near the original one.
        public static string[] Find(string name, string beside, string search)
        {
            var words = new HashSet<string>(Words(name));
            var wanted = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var folder = beside.Split('/');
            return AssetDatabase.FindAssets("t:Material", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .Where(p => p != beside && p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) &&
                    wanted.All(w => p.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderByDescending(p => Words(Path.GetFileNameWithoutExtension(p)).Where(words.Contains).Sum(w => PartGroups.Knows(w) ? 3 : 1))
                .ThenByDescending(p => p.Split('/').Zip(folder, (a, b) => a == b).TakeWhile(same => same).Count())
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
}
