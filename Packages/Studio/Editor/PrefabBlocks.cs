using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Studio.Validation
{
    // Reads the PhysBone and avatar components of text Prefabs without the SDK that defines them.
    // Never deserialize or instantiate missing scripts.
    internal static class PrefabBlocks
    {
        const string Dynamics = "2a2c05204084d904aa4945ccff20d8e5";
        public const string Chain = "{fileID: 1661641543, guid: " + Dynamics + ", type: 3}";
        public const string Collider = "{fileID: -1631200402, guid: " + Dynamics + ", type: 3}";
        public const string Descriptor = "{fileID: 542108242, guid: 67cc4cb7839cd3741b63733d5adf0442, type: 3}";

        // What was read last, with the files it came from. Reading takes long enough to be seen while outfits change.
        static readonly Dictionary<string, (Dictionary<string, (DateTime, long)> files, List<(long, PrefabBlock)> blocks)> known =
            new Dictionary<string, (Dictionary<string, (DateTime, long)>, List<(long, PrefabBlock)>)>();

        public static IReadOnlyList<(long id, PrefabBlock block)> Load(string path)
        {
            if (known.TryGetValue(path, out var last) && last.files.All(f => Stamp(f.Key) == f.Value)) return last.blocks;
            known.Remove(path);
            var files = new Dictionary<string, (DateTime, long)>();
            var blocks = Flatten(path, new Dictionary<string, List<(long, PrefabBlock)>>(), files);
            // One that is missing may come back under any path.
            if (!files.ContainsKey("")) known.Add(path, (files, blocks));
            return blocks;
        }

        static (DateTime, long) Stamp(string path)
        {
            if (path == "") return default;
            var file = new FileInfo(path);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : default;
        }

        // Lists the components of a Prefab including nested Prefabs and variant bases, all numbered as in the
        // given file. Every level applies its own overrides and removals, so the outermost value wins.
        static List<(long id, PrefabBlock block)> Flatten(string path, Dictionary<string, List<(long, PrefabBlock)>> done,
            Dictionary<string, (DateTime, long)> files)
        {
            if (done.TryGetValue(path, out var result)) return result;
            // Registered before descending so a damaged cyclic reference ends.
            done[path] = result = new List<(long, PrefabBlock)>();
            // Taken before reading, so a change in between is noticed.
            files[path] = Stamp(path);
            var yaml = File.ReadAllText(path).Replace("\r", "");
            foreach (var (instance, source, text) in PrefabText.Nested(yaml))
            {
                var file = AssetDatabase.GUIDToAssetPath(source);
                if (!File.Exists(file)) files[""] = default;
                if (!file.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) continue;
                var (removed, changes) = PrefabText.Overrides(text, source);
                foreach (var (id, block) in Flatten(file, done, files))
                {
                    if (removed.Contains(id)) continue;
                    var moved = block.Move(instance);
                    foreach (var c in changes[id])
                        moved.Change(c.Groups[3].Value, c.Groups[4].Value != "" ? c.Groups[4].Value : c.Groups[5].Value);
                    result.Add((PrefabBlock.Shift(id, instance), moved));
                }
            }
            // Added after the nested ones, like Unity orders components.
            result.AddRange(Parse(yaml));
            return result;
        }

        public static IEnumerable<(long id, PrefabBlock block)> Parse(string yaml) =>
            Regex.Matches(yaml.Replace("\r", ""), @"(?ms)^--- !u!114 &(-?\d+)\n(.*?)(?=^--- |\z)").Cast<Match>()
                .Where(m => m.Value.Contains(Dynamics) || m.Value.Contains(Descriptor))
                .Select(m => (long.Parse(m.Groups[1].Value), new PrefabBlock(m.Groups[2].Value)));
    }

    // The serialized text of one component plus the values that outer Prefabs override.
    internal sealed class PrefabBlock
    {
        readonly string text;
        // Overrides from outer Prefabs by property path.
        readonly Dictionary<string, string> changes = new Dictionary<string, string>();
        // Searching the text takes long, and the same block is read each time its Prefab is loaded.
        readonly Dictionary<string, string> fields = new Dictionary<string, string>();
        public PrefabBlock(string text) => this.text = text;
        public void Change(string path, string value) => changes[path] = value;
        // Unity numbers a nested object by combining its own id with that of the instance.
        public static long Shift(long id, long instance) => (id ^ instance) & long.MaxValue;
        public PrefabBlock Move(long instance)
        {
            string Local(string value) => Regex.Replace(value, @"\{fileID: (-?\d+)\}",
                m => m.Groups[1].Value == "0" ? m.Value : "{fileID: " + Shift(long.Parse(m.Groups[1].Value), instance) + "}");
            var moved = new PrefabBlock(Local(text));
            foreach (var c in changes) moved.Change(c.Key, Local(c.Value));
            return moved;
        }
        public string Field(string key)
        {
            if (changes.TryGetValue(key, out var value) || fields.TryGetValue(key, out value)) return value;
            return fields[key] = Regex.Match(text, @"(?m)^  " + key + @": (.*)$").Groups[1].Value;
        }
        // Elements added by an override start out empty, as Unity only records what differs from that.
        List<T> Resize<T>(List<T> list, string path, T empty)
        {
            if (!changes.TryGetValue(path + ".Array.size", out var value)) return list;
            int size = Mathf.Clamp(int.Parse(value, CultureInfo.InvariantCulture), 0, 1000);
            if (list.Count > size) list.RemoveRange(size, list.Count - size);
            while (list.Count < size) list.Add(empty);
            return list;
        }
        public static float Number(string value)
        {
            float n = float.Parse(value, CultureInfo.InvariantCulture);
            if (!(Mathf.Abs(n) < 10000)) throw new FormatException();
            return n;
        }
        // A nested block, read as if its fields were at the top level.
        public PrefabBlock Section(string key)
        {
            var section = new PrefabBlock(Regex.Replace(
                Regex.Match(text, @"(?m)^  " + key + @":\n((?:    .*\n)+)").Groups[1].Value, "(?m)^  ", ""));
            foreach (var c in changes.Where(c => c.Key.StartsWith(key + ".", StringComparison.Ordinal)))
                section.Change(c.Key.Substring(key.Length + 1), c.Value);
            return section;
        }
        public Transform Link(string key, Dictionary<long, Transform> nodes) =>
            nodes.TryGetValue(Id(Field(key)), out var t) ? t : null;
        public float Get(string key) => Number(Field(key));
        public float[] Components(string key) => Field(key).Trim('{','}').Split(',').Select(v =>
        {
            var part = v.Split(':');
            return Number(changes.TryGetValue(key + "." + part[0].Trim(), out var value) ? value : part[1]);
        }).ToArray();
        public Vector3 Vector(string key)
        {
            var v = Components(key);
            return new Vector3(v[0], v[1], v[2]);
        }
        public Quaternion Rotation(string key)
        {
            var q = Components(key);
            return new Quaternion(q[0], q[1], q[2], q[3]).normalized;
        }
        // What unreadable numbers and missing fields throw.
        public static bool Damaged(Exception e) =>
            e is FormatException || e is IndexOutOfRangeException || e is OverflowException;
        public IEnumerable<long> References(string key)
        {
            var list = Regex.Match(text, @"(?m)^  " + key + @":((?:\n  - \{fileID: -?\d+\})*)");
            var ids = Resize(Regex.Matches(list.Value, @"fileID: (-?\d+)").Cast<Match>()
                .Select(m => long.Parse(m.Groups[1].Value)).ToList(), key, 0);
            for (int i = 0; i < ids.Count; i++)
                yield return changes.TryGetValue(key + ".Array.data[" + i + "]", out var value) ? Id(value) : ids[i];
        }
        static long Id(string value)
        {
            var m = Regex.Match(value, @"^\{fileID: (-?\d+)\}$");
            return m.Success ? long.Parse(m.Groups[1].Value) : 0;
        }
        public Transform Host(Dictionary<long, Transform> nodes) =>
            Link("m_GameObject", nodes);
        // The object that carried the component was removed by an outer Prefab.
        public bool Lost(Dictionary<long, Transform> nodes) => Id(Field("m_GameObject")) != 0 && !Host(nodes);
        // An unset root means the object that carries the component. A broken reference stays unresolved.
        public Transform Root(Dictionary<long, Transform> nodes)
        {
            var value = Field("rootTransform");
            if (value == "" || value == "{fileID: 0}") return Host(nodes);
            return nodes.TryGetValue(Id(value), out var t) ? t : null;
        }
        public Func<float,float> Parameter(string key)
        {
            if (Field(key) == "") return _ => 0;
            float value = Get(key);
            var curve = Curve(key);
            return depth => value * curve(depth);
        }
        public Func<float,float> Curve(string key)
        {
            var section = Regex.Match(text, @"(?m)^  " + key + @"Curve:\n(?:    .*\n)+");
            var keys = Regex.Matches(section.Value,
                @"time: (.*)\n      value: (.*)\n      inSlope: (.*)\n      outSlope: (.*)");
            var path = key + "Curve.m_Curve";
            var frames = Resize(keys.Cast<Match>().Select(m => Enumerable.Range(1, 4).Select(i => m.Groups[i].Value).ToArray()).ToList(),
                path, new[] { "0", "0", "0", "0" });
            if (frames.Count == 0) return _ => 1;
            var curve = new AnimationCurve();
            var names = new[] { "time", "value", "inSlope", "outSlope" };
            for (int k = 0; k < frames.Count; k++)
            {
                var v = names.Select((name, i) => Number(changes.TryGetValue(
                    path + ".Array.data[" + k + "]." + name, out var value) ? value : frames[k][i])).ToArray();
                curve.AddKey(new Keyframe(v[0], v[1], v[2], v[3]));
            }
            return curve.Evaluate;
        }
    }
}
