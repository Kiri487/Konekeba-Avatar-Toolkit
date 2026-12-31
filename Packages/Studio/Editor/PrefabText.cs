using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Studio.Validation
{
    // Keeps components whose scripts are not installed here, such as PhysBones, as the text Unity stored.
    internal static class PrefabText
    {
        public const string Local = @"\{fileID: (-?\d+)\}";
        const string Reference = @"\{fileID: (-?\d+)(?:,\s+guid: (\w+),\s+type: \d+)?\}";

        public static string Script(string block) =>
            Regex.Match(block, @"(?m)^  m_Script: \{fileID: -?\d+,\s+guid: (\w+)").Groups[1].Value;

        // The Prefabs inside this one, with the text that says what is different about them.
        public static IEnumerable<(long instance, string source, string text)> Nested(string yaml)
        {
            foreach (Match m in Regex.Matches(yaml, @"(?ms)^--- !u!1001 &(-?\d+)\n(.*?)(?=^--- |\z)"))
            {
                var text = m.Groups[2].Value;
                yield return (long.Parse(m.Groups[1].Value), Regex.Match(text, @"(?m)^  m_SourcePrefab: " + Reference).Groups[2].Value, text);
            }
        }

        // The components taken out, and the changed values: path, value and reference are groups 3 to 5.
        public static (HashSet<long> removed, ILookup<long, Match> changes) Overrides(string text, string source)
        {
            var removed = new HashSet<long>(Regex.Matches(
                    Regex.Match(text, @"(?m)^    m_RemovedComponents:\n((?:    - .*\n(?:      .*\n)*)+)").Groups[1].Value, Reference)
                .Cast<Match>().Select(r => long.Parse(r.Groups[1].Value)));
            var changes = Regex.Matches(text, @"(?m)^    - target: " + Reference +
                    @"\n      propertyPath: (.*)\n      value: ?(.*)\n      objectReference: (\{[^}]*\})").Cast<Match>()
                .Where(c => c.Groups[2].Value == source).ToLookup(c => long.Parse(c.Groups[1].Value));
            return (removed, changes);
        }

        // All of them including nested Prefabs and variant bases, numbered as in the given file.
        // failed counts changes of outer Prefabs that could not be written into the text.
        public static List<(long id, string text)> Missing(string path, ref int failed)
        {
            var result = new List<(long, string)>();
            if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return result;
            var yaml = File.ReadAllText(path).Replace("\r", "");
            foreach (var (instance, source, text) in Nested(yaml))
            {
                var inner = Missing(AssetDatabase.GUIDToAssetPath(source), ref failed);
                if (inner.Count == 0) continue;
                var (removed, changes) = Overrides(text, source);
                foreach (var (id, block) in inner)
                {
                    if (removed.Contains(id)) continue;
                    var lines = Regex.Replace(block, Local, r => r.Groups[1].Value == "0" ? r.Value :
                        "{fileID: " + PrefabBlock.Shift(long.Parse(r.Groups[1].Value), instance) + "}").TrimEnd('\n').Split('\n').ToList();
                    foreach (var c in changes[id])
                        if (!Set(lines, c.Groups[3].Value, c.Groups[4].Value, Regex.Replace(c.Groups[5].Value, @"\s+", " "))) failed++;
                    result.Add((PrefabBlock.Shift(id, instance), string.Join("\n", lines) + "\n"));
                }
            }
            foreach (Match m in Regex.Matches(yaml, @"(?ms)^--- !u!114 &(-?\d+)\n(.*?)(?=^--- |\z)"))
                if (AssetDatabase.GUIDToAssetPath(Script(m.Groups[2].Value)) == "")
                    result.Add((long.Parse(m.Groups[1].Value), m.Groups[2].Value.TrimEnd('\n') + "\n"));
            return result;
        }

        // Changes one value by its property path. False leaves the text as it was.
        public static bool Set(List<string> lines, string path, string value, string reference)
        {
            var steps = Regex.Matches(path, @"Array\.data\[(\d+)\]|Array\.size|[^.]+").Cast<Match>().ToArray();
            int from = 1, to = lines.Count, indent = 2;
            for (int i = 0; i < steps.Length; i++)
            {
                var key = steps[i].Value + ":";
                int at = -1;
                for (int l = from; l < to && at < 0; l++)
                    if (Indent(lines[l]) == indent && string.CompareOrdinal(lines[l], indent, key, 0, key.Length) == 0) at = l;
                if (at < 0) return false;
                int end = at + 1;
                while (end < to && (Indent(lines[end]) > indent || Item(lines[end], indent))) end++;
                var head = lines[at].Substring(0, indent + key.Length);
                var rest = lines[at].Substring(head.Length).Trim();
                bool inline = rest.StartsWith("{", StringComparison.Ordinal);
                if (i == steps.Length - 1)
                {
                    // Long references continue on the next line. Lists and groups cannot be set as a whole.
                    if (end > at + 1 && rest.Length == 0) return false;
                    lines.RemoveRange(at + 1, end - at - 1);
                    lines[at] = head + " " + Value(rest);
                    return true;
                }
                if (inline)
                {
                    var all = string.Join(" ", lines.Skip(at).Take(end - at).Select(l => l.Trim())).Substring(key.Length);
                    var part = new Regex(@"([{ ]" + Regex.Escape(steps[i + 1].Value) + @": )[^,}]*");
                    if (i != steps.Length - 2 || !part.IsMatch(all)) return false;
                    lines.RemoveRange(at + 1, end - at - 1);
                    lines[at] = head + part.Replace(all, m => m.Groups[1].Value + value, 1);
                    return true;
                }
                if (steps[i + 1].Value.StartsWith("Array.", StringComparison.Ordinal))
                {
                    var starts = Enumerable.Range(at + 1, end - at - 1).Where(l => Item(lines[l], indent)).ToList();
                    if (starts.Count == 0 && rest != "[]") return false;
                    i++;
                    if (steps[i].Value == "Array.size")
                    {
                        if (!int.TryParse(value, out int size) || size < 0 || size > 1000) return false;
                        if (size < starts.Count) lines.RemoveRange(starts[size], end - starts[size]);
                        else if (size > starts.Count)
                        {
                            // Added elements start out empty, as Unity only records what differs from that.
                            var blank = starts.Count == 0 ? new[] { new string(' ', indent) + "- {fileID: 0}" } :
                                lines.Skip(starts[starts.Count - 1]).Take(end - starts[starts.Count - 1]).Select(Blank).ToArray();
                            if (blank.Length > 1 && blank[0].Contains("{fileID")) blank = new[] { new string(' ', indent) + "- {fileID: 0}" };
                            for (int n = starts.Count; n < size; n++) lines.InsertRange(end, blank);
                        }
                        lines[at] = head + (size == 0 ? " []" : "");
                        return true;
                    }
                    int index = int.Parse(steps[i].Groups[1].Value);
                    if (index >= starts.Count) return false;
                    from = starts[index];
                    to = index + 1 < starts.Count ? starts[index + 1] : end;
                    if (i == steps.Length - 1)
                    {
                        var old = lines[from].Substring(indent + 2);
                        if (to > from + 1 && !old.StartsWith("{", StringComparison.Ordinal)) return false;
                        lines.RemoveRange(from + 1, to - from - 1);
                        lines[from] = new string(' ', indent) + "- " + Value(old);
                        return true;
                    }
                }
                else from = at + 1;
                if (to > end) to = end;
                indent += 2;
            }
            return false;

            string Value(string old) => old.StartsWith("{fileID", StringComparison.Ordinal) || value == "" && reference != "{fileID: 0}" ?
                reference : value;
        }

        // The first field of a list element sits behind its dash.
        static int Indent(string line)
        {
            int n = 0;
            while (n < line.Length && line[n] == ' ') n++;
            return n + 1 < line.Length && line[n] == '-' && line[n + 1] == ' ' ? n + 2 : n;
        }

        static bool Item(string line, int indent) =>
            line.Length > indent + 1 && line[indent] == '-' && line[indent + 1] == ' ' && line.Take(indent).All(c => c == ' ');

        static string Blank(string line) => line.Contains("serializedVersion:") ? line :
            Regex.Replace(Regex.Replace(line, @"\{fileID: [^}]*\}?", "{fileID: 0}"), @"(: |- )-?[\d.]+(e[+-]?\d+)?$", "${1}0");
    }
}
