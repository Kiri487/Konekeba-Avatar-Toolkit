using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using static Studio.Words;
using Object = UnityEngine.Object;

namespace Studio.Validation
{
    // Saves the worn outfit as one Prefab with the clothes already on, for use in another project.
    // Unity refuses to save components without their scripts, so those are written back as text afterwards.
    public static class OutfitExport
    {
        const string Folder = "Assets/Konekeba Outfits";
        // Joins the bones of clothes when an avatar is built. They are joined already.
        const string MergeArmature = "2df373bf91cf30b4bbd495e11cb1a2ec";
        const string VrcDynamics = "2a2c05204084d904aa4945ccff20d8e5";
        static readonly HashSet<string> ModularAvatar = new HashSet<string>
        {
            "7ef83cb0c23d4d7c9d41021e544a1978", "71a96d4ea0c344f39e277d82035bf9bd",
            "1bb122659f724ebf85fe095ac02dc339", "560fdafd46c74b2db6422fdf0e7f2363"
        };

        public sealed class Report
        {
            // What the other project has to have installed.
            public readonly List<string> Needs = new List<string>();
            // Files that are used but not in this project, and settings that cannot be carried over.
            public int MissingFiles, LostSettings;
        }

        sealed class Source
        {
            public GameObject Asset;
            public List<(long id, string text)> Blocks;
            // Objects and components of the file by their number, and what became of them.
            public readonly Dictionary<long, Object> Made = new Dictionary<long, Object>();
        }

        static Source Open(string guid, ref int lost)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!asset) throw new InvalidDataException("Missing model file");
            var source = new Source { Asset = asset, Blocks = PrefabText.Missing(path, ref lost) };
            int expected = asset.GetComponentsInChildren<Transform>(true)
                .Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
            lost += Math.Max(0, expected - source.Blocks.Count);
            source.Blocks.RemoveAll(b => PrefabText.Script(b.text) == MergeArmature);
            return source;
        }

        static IEnumerable<string> Links(string block) => Regex.Matches(block, @"guid: (\w{32})").Cast<Match>()
            .Select(m => m.Groups[1].Value).Where(g => g != PrefabText.Script(block) && !g.StartsWith("0000000000000000", StringComparison.Ordinal));

        static string[] Used(IEnumerable<string> paths) => AssetDatabase.GetDependencies(paths.Where(p => p != "").Distinct().ToArray(), true);

        public static Report Check(AvatarPreview preview)
        {
            var outfit = preview.WornOutfit;
            var report = new Report();
            var guids = new[] { outfit.guid }.Concat(outfit.garments.Select(g => g.guid)).ToArray();
            var blocks = guids.SelectMany(g => Open(g, ref report.LostSettings).Blocks).Select(b => b.text).ToArray();
            var links = blocks.SelectMany(Links).Distinct().ToArray();
            report.MissingFiles = links.Count(g => AssetDatabase.GUIDToAssetPath(g) == "");
            // The Shader of a material that was put on instead, too.
            var materials = preview.Materials.Items.SelectMany(s => s.Parts.Select(p => preview.ChosenMaterial(s, p)).Append(preview.ChosenMaterial(s)))
                .Where(m => m != null && m.material != "").Select(m => m.material.Split(':')[0]);
            var used = Used(guids.Concat(links).Concat(materials).Select(AssetDatabase.GUIDToAssetPath));
            report.Needs.AddRange(used.Where(p => p.StartsWith("Packages/", StringComparison.Ordinal))
                .Select(UnityEditor.PackageManager.PackageInfo.FindForAssetPath)
                .Where(p => p != null && !p.name.StartsWith("com.unity.", StringComparison.Ordinal))
                .Select(p => string.IsNullOrEmpty(p.displayName) ? p.name : p.displayName).Distinct());
            var scripts = new HashSet<string>(blocks.Select(PrefabText.Script));
            if (scripts.Contains(VrcDynamics)) report.Needs.Add(T("VRChat SDK（頭髮與衣服擺動）"));
            if (scripts.Overlaps(ModularAvatar)) report.Needs.Add(T("Modular Avatar（衣服選單與特效，選用）"));
            return report;
        }

        public static string Name(AvatarPreview preview)
        {
            var name = preview.WornCharacter.name + " " + preview.WornOutfit.name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim().TrimEnd('.');
        }

        public static void Write(AvatarPreview preview, string package)
        {
            bool made = !Directory.Exists(Folder);
            string path = null;
            try
            {
                path = Build(preview, out var extra);
                var files = Used(extra.Append(path)).Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)).ToArray();
                // A failed export leaves an earlier file alone. Written beside it, so that a full disk is noticed before.
                var draft = package + "." + Guid.NewGuid().ToString("N") + ".tmp";
                bool replacing = false;
                try
                {
                    UnityPackage.Write(draft, files);
                    replacing = File.Exists(package);
                    if (replacing) File.Replace(draft, package, null);
                    else File.Move(draft, package);
                }
                finally
                {
                    // Windows can fail after it has removed the earlier file. The new one is complete by then.
                    if (replacing && !File.Exists(package)) File.Move(draft, package);
                    else File.Delete(draft);
                }
            }
            finally
            {
                if (path != null) AssetDatabase.DeleteAssets(new[] { path, Materials(path) }.Where(p => AssetDatabase.AssetPathToGUID(p,
                    AssetPathToGUIDOptions.OnlyExistingAssets) != "").ToArray(), new List<string>());
                // Not a file of that name, nor what someone else has put there meanwhile.
                if (made && Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) AssetDatabase.DeleteAsset(Folder);
            }
        }

        // Lies beside the Prefab and holds the materials with another picture.
        public static string Materials(string prefab) => prefab.Substring(0, prefab.Length - ".prefab".Length) + " Materials";

        // Also files that Unity could not read or has not seen yet, which are not among its assets.
        static bool Taken(string prefab) => new[] { prefab, Materials(prefab) }.Any(p =>
            File.Exists(p) || Directory.Exists(p) || File.Exists(p + ".meta"));

        static void Remove(string prefab)
        {
            if (AssetDatabase.DeleteAsset(prefab)) return;
            File.Delete(prefab);
            File.Delete(prefab + ".meta");
        }

        // Returns the new Prefab. extra lists files that only its scripts refer to.
        public static string Build(AvatarPreview preview, out string[] extra)
        {
            var outfit = preview.WornOutfit;
            if (outfit == null || outfit.guid.Length == 0) throw new InvalidDataException("No outfit");
            int lost = 0;
            // Nothing below an inactive object wakes up, also not while playing.
            var holder = new GameObject("Outfit export") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            string draft = null, materials = null, written = null;
            bool done = false;
            try
            {
                var body = Open(outfit.guid, ref lost);
                var sources = new List<Source> { body };
                var root = Object.Instantiate(body.Asset, holder.transform);
                Pair(body.Asset.transform, root.transform, (a, b) => body.Made[Id(a)] = b);
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                var own = new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true));
                if (!AssetDatabase.IsValidFolder(Folder))
                {
                    Directory.CreateDirectory(Folder);
                    AssetDatabase.ImportAsset(Folder);
                }
                var path = Folder + "/" + Name(preview) + ".prefab";
                // The outfit keeps its number, so a later export updates the same Prefab in the other project.
                var guid = outfit.id;
                if (Taken(path) || AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)))
                {
                    do path = Folder + "/" + Name(preview) + " " + Guid.NewGuid().ToString("N").Substring(0, 4) + ".prefab";
                    while (Taken(path));
                    guid = Guid.NewGuid().ToString("N");
                }
                preview.DressCopy(root.transform, (asset, nodes) =>
                {
                    // Animations of the clothes find their objects by name. Only a name that is taken stays different.
                    foreach (var pair in nodes)
                    {
                        var parent = pair.Value.parent;
                        if (!own.Contains(pair.Value) && !parent.Cast<Transform>().Any(t => t != pair.Value && t.name == pair.Key.name))
                            pair.Value.name = pair.Key.name;
                    }
                    var clothes = Open(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)), ref lost);
                    sources.Add(clothes);
                    CopyComponents(nodes, clothes.Made);
                }, (id, material) =>
                {
                    if (materials == null)
                    {
                        materials = Materials(path);
                        AssetDatabase.CreateFolder(Folder, Path.GetFileName(materials));
                    }
                    return SaveMaterial(material, materials, guid + "|" + id);
                });

                root.name = Path.GetFileNameWithoutExtension(path);
                draft = Folder + "/" + Guid.NewGuid().ToString("N") + ".prefab";
                var saved = PrefabUtility.SaveAsPrefabAsset(root, draft, out bool ok);
                if (!ok || !saved) throw new IOException("Prefab not saved");
                var numbers = new Dictionary<Object, long>();
                Pair(root.transform, saved.transform, (a, b) => numbers[a] = Id(b));
                var text = File.ReadAllText(draft).Replace("\r", "");
                if (!text.StartsWith("%YAML", StringComparison.Ordinal)) throw new InvalidDataException("Text assets only");
                text = Restore(text, sources, numbers, out int scripts);
                // The number of the uploaded avatar belongs to its owner.
                text = Regex.Replace(text, @"(?m)^(  blueprintId:).*$", "$1 ");
                text = Regex.Replace(text, @"(?m)^  m_Name: " + Path.GetFileNameWithoutExtension(draft) + "$",
                    m => "  m_Name: '" + root.name.Replace("'", "''") + "'");
                written = path;
                File.WriteAllText(path, text);
                File.WriteAllText(path + ".meta", "fileFormatVersion: 2\nguid: " + guid + "\nPrefabImporter:\n  externalObjects: {}\n" +
                    "  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var result = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!result || result.GetComponentsInChildren<Transform>(true)
                    .Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)) != scripts)
                    throw new InvalidDataException("Components not restored");
                extra = sources.SelectMany(s => s.Blocks).SelectMany(b => Links(b.text)).Distinct()
                    .Select(AssetDatabase.GUIDToAssetPath).Where(p => p != "").ToArray();
                done = true;
                return path;
            }
            finally
            {
                Object.DestroyImmediate(holder);
                if (draft != null) AssetDatabase.DeleteAsset(draft);
                if (!done && materials != null) AssetDatabase.DeleteAsset(materials);
                if (!done && written != null) Remove(written);
            }
        }

        static string Number(string id)
        {
            using var hash = System.Security.Cryptography.MD5.Create();
            return new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes(id))).ToString("N");
        }

        static Texture SavePicture(RenderTexture paint, string folder, string guid)
        {
            var name = paint.name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".png");
            var active = RenderTexture.active;
            var pixels = new Texture2D(paint.width, paint.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = paint;
                pixels.ReadPixels(new Rect(0, 0, paint.width, paint.height), 0, 0);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = active;
                Object.DestroyImmediate(pixels);
            }
            File.WriteAllText(path + ".meta", "fileFormatVersion: 2\nguid: " + guid + "\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(path) is TextureImporter importer) MaterialFiles.Follow(importer, Recolor.Source(paint));
            var saved = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return saved ? saved : throw new IOException("Picture not saved");
        }

        // Like the Prefab, a material keeps its number in later exports.
        static Material SaveMaterial(Material material, string folder, string id)
        {
            var guid = Number(id);
            var name = material.name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".mat");
            var draft = folder + "/" + guid + ".mat";
            var copy = new Material(material) { name = guid, hideFlags = HideFlags.None };
            // Pictures with other colors exist only in memory.
            Texture picture = null;
            foreach (var property in copy.GetTexturePropertyNames())
                if (copy.GetTexture(property) is RenderTexture paint && Recolor.Source(paint))
                    copy.SetTexture(property, picture ??= SavePicture(paint, folder, Number(id + "|picture")));
            AssetDatabase.CreateAsset(copy, draft);
            var text = File.ReadAllText(draft);
            AssetDatabase.DeleteAsset(draft);
            File.WriteAllText(path, Regex.Replace(text, @"(?m)^  m_Name: " + guid + @"\r?$",
                m => "  m_Name: '" + Path.GetFileNameWithoutExtension(path).Replace("'", "''") + "'"));
            File.WriteAllText(path + ".meta", "fileFormatVersion: 2\nguid: " + guid + "\nNativeFormatImporter:\n  externalObjects: {}\n" +
                "  mainObjectFileID: 2100000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var saved = AssetDatabase.LoadAssetAtPath<Material>(path);
            return saved ? saved : throw new IOException("Material not saved");
        }

        static long Id(Object o) => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string _, out long id) ? id : 0;

        // Both have the same objects and components in the same order.
        static void Pair(Transform a, Transform b, Action<Object, Object> found)
        {
            found(a.gameObject, b.gameObject);
            var from = a.GetComponents<Component>().Where(c => c).ToArray();
            var to = b.GetComponents<Component>().Where(c => c).ToArray();
            if (from.Length != to.Length || a.childCount != b.childCount) throw new InvalidDataException("Copy differs");
            for (int i = 0; i < from.Length; i++) found(from[i], to[i]);
            for (int i = 0; i < a.childCount; i++) Pair(a.GetChild(i), b.GetChild(i), found);
        }

        static void CopyComponents(IReadOnlyDictionary<Transform, Transform> nodes, Dictionary<long, Object> made)
        {
            var twins = new Dictionary<Object, Object>();
            // Components of the body stay as they are. Some of the clothes come in pairs, like particles and their renderer.
            var taken = new HashSet<Component>(nodes.Values.Distinct().SelectMany(t => t.GetComponents<Component>()).Where(c => c));
            foreach (var pair in nodes)
            {
                twins[pair.Key] = pair.Value;
                twins[pair.Key.gameObject] = pair.Value.gameObject;
                foreach (var from in pair.Key.GetComponents<Component>())
                {
                    if (!from || from is Transform || from is MonoBehaviour script && Joins(script)) continue;
                    var type = from.GetType();
                    var to = pair.Value.GetComponents(type).FirstOrDefault(c => c.GetType() == type && !taken.Contains(c));
                    if (!to) to = pair.Value.gameObject.AddComponent(type);
                    if (!to) continue;
                    taken.Add(to);
                    EditorUtility.CopySerialized(from, to);
                    twins[from] = to;
                }
            }
            foreach (var to in twins.Values.OfType<Component>().Where(c => !(c is Transform)))
            {
                var data = new SerializedObject(to);
                var p = data.GetIterator();
                bool changed = false;
                while (p.Next(true))
                {
                    if (p.propertyType != SerializedPropertyType.ObjectReference || !p.objectReferenceValue ||
                        !twins.TryGetValue(p.objectReferenceValue, out var twin)) continue;
                    p.objectReferenceValue = twin;
                    changed = true;
                }
                if (changed) data.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var twin in twins) made[Id(twin.Key)] = twin.Value;
        }

        static bool Joins(MonoBehaviour script) =>
            AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(script))) == MergeArmature;

        // Writes the stored components into the saved Prefab and points them at its objects.
        static string Restore(string yaml, List<Source> sources, Dictionary<Object, long> numbers, out int written)
        {
            written = 0;
            long next = 7100000000000000001;
            var hosts = new Dictionary<long, List<long>>();
            var added = new StringBuilder();
            foreach (var source in sources)
            {
                var own = new Dictionary<long, long>();
                foreach (var block in source.Blocks)
                {
                    while (yaml.Contains("&" + next)) next++;
                    own[block.id] = next++;
                }
                long Moved(long id) => own.TryGetValue(id, out long to) ||
                    source.Made.TryGetValue(id, out var o) && o && numbers.TryGetValue(o, out to) ? to : 0;
                foreach (var (id, text) in source.Blocks)
                {
                    // An outer Prefab may have removed the object that carried it.
                    var host = Regex.Match(text, @"(?m)^  m_GameObject: " + PrefabText.Local);
                    long target = host.Success ? Moved(long.Parse(host.Groups[1].Value)) : 0;
                    if (target == 0) continue;
                    var block = Regex.Replace(text, @"(?m)^(  m_(?:CorrespondingSourceObject|PrefabInstance|PrefabAsset): )\{[^}]*\}", "$1{fileID: 0}");
                    block = Regex.Replace(block, PrefabText.Local, m => "{fileID: " + Moved(long.Parse(m.Groups[1].Value)) + "}");
                    if (!hosts.TryGetValue(target, out var list)) hosts[target] = list = new List<long>();
                    list.Add(own[id]);
                    added.Append("--- !u!114 &" + own[id] + "\n" + block);
                    written++;
                }
            }
            var documents = Regex.Split(yaml.TrimEnd('\n') + "\n", @"(?m)^(?=--- )");
            for (int i = 0; i < documents.Length; i++)
            {
                var m = Regex.Match(documents[i], @"^--- !u!1 &(-?\d+)\n");
                if (!m.Success || !hosts.TryGetValue(long.Parse(m.Groups[1].Value), out var list)) continue;
                int at = documents[i].LastIndexOf("  - component: ", StringComparison.Ordinal);
                at = documents[i].IndexOf('\n', at) + 1;
                documents[i] = documents[i].Insert(at, string.Concat(list.Select(n => "  - component: {fileID: " + n + "}\n")));
            }
            return string.Concat(documents) + added;
        }
    }
}
