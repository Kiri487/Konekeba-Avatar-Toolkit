using System;
using System.Collections.Generic;
using System.Linq;

namespace Studio.Validation
{
    // Which bone of the model a bone of some clothes stands for, going by its name.
    // Upper and lower case may differ, but a name that is exactly the same always comes first.
    public sealed class BoneNames
    {
        // Some clothes add the same text to every bone name.
        readonly string before, after;
        readonly HashSet<string> body, taken;
        readonly Dictionary<string, string> loose = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // How many names contain one of the model.
        public readonly int Count;

        public BoneNames(IEnumerable<string> clothes, IEnumerable<string> model)
        {
            body = new HashSet<string>(model.Where(n => !string.IsNullOrEmpty(n)));
            foreach (var name in body) if (!loose.ContainsKey(name)) loose.Add(name, name);
            var names = clothes.ToArray();
            var found = new Dictionary<(string, string), int> { [("", "")] = 0 };
            foreach (var own in names)
                foreach (var name in body)
                {
                    int at = own.IndexOf(name, StringComparison.Ordinal);
                    if (at < 0)
                    {
                        at = own.IndexOf(name, StringComparison.OrdinalIgnoreCase);
                        // A headphone is no head.
                        if (at < 0 || (at > 0 && char.IsLetter(own[at - 1])) ||
                            (at + name.Length < own.Length && char.IsLetter(own[at + name.Length]))) continue;
                    }
                    var affix = (own.Substring(0, at).ToLowerInvariant(), own.Substring(at + name.Length).ToLowerInvariant());
                    found[affix] = found.TryGetValue(affix, out int n) ? n + 1 : 1;
                }
            // Plain names win a draw.
            var best = found.OrderByDescending(f => f.Value).ThenBy(f => f.Key.Item1.Length + f.Key.Item2.Length).First();
            (before, after) = best.Key;
            Count = best.Value;
            taken = new HashSet<string>(names.Select(Plain).Where(body.Contains));
        }

        public string Plain(string name) => name.Length > before.Length + after.Length &&
            name.StartsWith(before, StringComparison.OrdinalIgnoreCase) && name.EndsWith(after, StringComparison.OrdinalIgnoreCase)
                ? name.Substring(before.Length, name.Length - before.Length - after.Length) : name;

        // The name in the model, or null.
        public string Find(string name)
        {
            name = Plain(name);
            if (body.Contains(name)) return name;
            return loose.TryGetValue(name, out var other) && !taken.Contains(other) ? other : null;
        }
    }
}
