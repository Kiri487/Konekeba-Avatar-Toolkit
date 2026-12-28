using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UniGLTF;
using VRM;
using static Studio.Words;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Studio.VrmProbe.Tests")]

namespace Studio.Validation
{
    public sealed class VrmPreview : AvatarPreview
    {
        string[] labels = Array.Empty<string>();
        string[] paths = Array.Empty<string>();
        protected override int DefaultSlot => File.Exists(Config("StudioPrefabGuid.txt")) ? 0 : 1;
        protected override string[] ExternalLabels => labels;

        static string Config(string file) => Path.Combine(Application.dataPath, "../UserSettings", file);

        void Awake()
        {
            bool second = File.Exists(Config("StudioVrmPath2.txt"));
            var menu = Config("StudioVrmMenu.txt");
            try
            {
                (labels,paths) = ReadMenu(second,File.Exists(menu) ? File.ReadLines(menu) : Array.Empty<string>());
            }
            catch (Exception e) when (e is InvalidDataException || e is IOException ||
                e is UnauthorizedAccessException || e is ArgumentException)
            {
                (labels,paths) = ReadMenu(second,Array.Empty<string>());
                Debug.LogWarning(T("無法讀取本機 VRM 選單，保留原有模型。請檢查 StudioVrmMenu.txt。"));
            }
        }

        // Keep the legacy slots first. A missing model must not renumber the
        // remaining entries because daily preferences store the slot number.
        internal static (string[] labels, string[] paths) ReadMenu(bool second, IEnumerable<string> lines)
        {
            var names = second ? new List<string> { "VRM 1", "VRM 2" } : new List<string> { "VRM" };
            var paths = new List<string>(new string[names.Count]);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                int separator = line.IndexOf('|');
                if (separator < 1) throw new InvalidDataException();
                string label = line.Substring(0,separator).Trim();
                string path = line.Substring(separator+1).Trim();
                if (label.Length == 0 || label == "Prefab" || names.Contains(label) ||
                    path.Contains("|") || !Path.IsPathRooted(path) ||
                    !path.EndsWith(".vrm",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                names.Add(label);
                paths.Add(path);
            }
            return (names.ToArray(),paths.ToArray());
        }

        string ModelPath(int slot)
        {
            if (paths[slot-1] != null) return paths[slot-1];
            string file = slot == 1 ? "StudioVrmPath.txt" : "StudioVrmPath2.txt";
            var config = Config(file);
            if (!File.Exists(config)) throw new NoModelException();
            return File.ReadAllText(config).Trim();
        }

        public override bool OpensFiles => true;

        protected override string ExternalPath(int slot)
        {
            try { return ModelPath(slot); }
            // Without the old menu there is no file, which is the usual case.
            catch (Exception e) when (e is NoModelException || e is InvalidDataException || e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        protected override IAvatarBinding LoadExternal(int slot) => LoadFile(ModelPath(slot));

        protected override IAvatarBinding LoadFile(string path)
        {
            RuntimeGltfInstance next = null;
            try
            {
                if (!Path.IsPathRooted(path) || !path.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(path)) throw new InvalidDataException("Missing model file");
                var bytes = File.ReadAllBytes(path);
                var identity = "vrm-" + FaceStore.Fingerprint(bytes);
                using (var data = new GlbBinaryParser(bytes, "preview.vrm").Parse())
                {
                    // A file can hold both versions.
                    if (data.GLTF.extensionsUsed.Contains("VRMC_vrm") && !data.GLTF.extensionsUsed.Contains("VRM"))
                        throw new InvalidDataException("VRM 1.0");
                    if (data.GLTF.buffers.Any(b => !string.IsNullOrEmpty(b.uri)) ||
                        data.GLTF.images.Any(i => !string.IsNullOrEmpty(i.uri)))
                        throw new InvalidDataException("Embedded resources only");
                    using (var loader = new VRMImporterContext(new VRMData(data)))
                        next = loader.Load();
                }

                var animator = next.GetComponent<Animator>();
                var proxy = next.GetComponent<VRMBlendShapeProxy>();
                var clips = proxy ? proxy.BlendShapeAvatar?.Clips : null;
                if (proxy) proxy.enabled = false;
                var eyes = VrmBlink.Resolve(next.transform, clips?.ToArray() ?? Array.Empty<BlendShapeClip>());
                next.ShowMeshes();
                return new AvatarBinding(next.gameObject, animator, eyes, next.Dispose, identity: identity,
                    hair: VrmPhysics.Build(next.gameObject, animator),
                    presets: VrmBlink.Faces(next.transform, clips?.ToArray() ?? Array.Empty<BlendShapeClip>()));
            }
            catch
            {
                if (next) next.Dispose();
                throw;
            }
        }
    }
}
