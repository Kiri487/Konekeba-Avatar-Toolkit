using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Studio.Validation
{
    // What the name of a shape says. It only sorts shapes and is never translated.
    public static class ShapeNames
    {
        // What usually fits each part of the jelly eyes. Everything else is found by the search.
        public static bool Rebounds(ReboundPart part, string name) => Regex.IsMatch(name,
            part == ReboundPart.Lids ? "eye.*(open|wide|round|surprise)|lid.*up|見開|びっくり|まぶた.*上" :
            "(eye|iris|pupil|highlight|瞳|ハイライト).*(" + (part == ReboundPart.Bigger ? "big|large|大" : "small|小") + ")", RegexOptions.IgnoreCase);

        const string Japanese = "胸腰肩腕肘手首脚足膝腿尻腹";
        static readonly HashSet<string> Left = new HashSet<string> { "left", "l" }, Right = new HashSet<string> { "right", "r" };
        static readonly HashSet<string> Shrinks = new HashSet<string>
            { "off", "shrink", "hide", "hidden", "delete", "kisekae", "invisible" };
        static readonly HashSet<string> Places = new HashSet<string>((
            "upperarm lowerarm upperleg lowerleg highheel shoulder arm forearm elbow wrist hand finger neck chest bust " +
            "breast breasts spine waist belly stomach hip hips butt leg legs thigh thighs knee calf shin ankle foot " +
            "feet toe toes heel heels torso body").Split(' '));
        static readonly HashSet<string> Changes = new HashSet<string>
            { "slim", "thin", "big", "large", "small", "flat", "fat", "thick", "long", "short" };

        static string[] Split(string name) => Regex.Matches(name, @"[A-Z]?[a-z]+|[A-Z]+(?![a-z])|\d+|[^\x00-\x7F]+").Cast<Match>()
            .Select(m => m.Value.ToLowerInvariant()).ToArray();

        // Without what programs put in front, such as "blendShape1." or "Face.M_F00_000_00_" of older VRoid models.
        static string Short(string name)
        {
            int start = name.IndexOf("Fcl_", System.StringComparison.Ordinal);
            if (start < 0 && name.IndexOf("blendShape", System.StringComparison.OrdinalIgnoreCase) is int at && at >= 0) start = name.IndexOf('.', at) + 1;
            return start > 0 ? name.Substring(start) : name;
        }

        // Without signs and capitals.
        public static string Plain(string name) => Regex.Replace(Short(name), "[_. -]", "").ToLowerInvariant();

        // The same for "eye_L_wide", "eyeWide.L" and "EyeWideLeft". With two sides, both mean something and stay in place.
        public static string Sided(string name)
        {
            var words = Split(Short(name).Replace("左", " left ").Replace("右", " right "));
            if (words.Count(w => Left.Contains(w) || Right.Contains(w)) != 1) return string.Concat(words);
            return string.Concat(words.Where(w => !Left.Contains(w) && !Right.Contains(w))) + (words.Any(Left.Contains) ? "left" : "right");
        }

        // "Brown" is no brow, and 袖口 is a cuff.
        public static bool Expression(string name) => Regex.IsMatch(name,
            @"^vrc\.|Fcl_|blink|mouth|jaw|brow(?!n)|eye(?!let)|smile|viseme|まばたき|ウィンク|びっくり|[笑怒困目眉瞳舌]|(?<!袖)口", RegexOptions.IgnoreCase);

        // Expressions drive the face, so a mesh with several of them is one.
        public static bool Face(Mesh mesh) => mesh && Enumerable.Range(0, mesh.blendShapeCount).Count(i => Expression(mesh.GetBlendShapeName(i))) >= 3;

        // Headings such as "-----Separate-----" are shapes too.
        public static bool Heading(string name) => Regex.IsMatch(name, @"[-=_─]{3}|[▼▽■□◆◇●○★☆]");

        public static string Title(string heading) => heading.Trim("-=_─▼▽■□◆◇●○★☆ ".ToCharArray());

        public static bool Viseme(string name) => name.StartsWith("vrc.", System.StringComparison.OrdinalIgnoreCase);

        public static ShapeKind KindOf(string name, bool pure)
        {
            if (Expression(name) || Heading(name)) return ShapeKind.None;
            var words = Split(name);
            if (words.Length == 0) return ShapeKind.None;
            bool known = words.Any(w => Places.Contains(w) || w.Any(c => Japanese.IndexOf(c) >= 0));
            if (!pure && !known) return ShapeKind.None;
            bool shrink = words.Any(w => Shrinks.Contains(w) || w.StartsWith("shrink")) || Regex.IsMatch(name, "縮|消|非表示|貫通");
            if (shrink) return ShapeKind.Shrink;
            // Without a body part of its own mesh, a shape has to say what it changes.
            return pure || words.Any(Changes.Contains) || words.Contains("heel") || words.Contains("heels") || Regex.IsMatch(name, "[大小細太長短]")
                ? ShapeKind.Figure : ShapeKind.None;
        }

        // 0 is left, 1 is right, -1 neither.
        public static int Side(string name)
        {
            var words = Split(name);
            return words.Any(Left.Contains) ? 0 : words.Any(Right.Contains) ? 1 : -1;
        }

        // The name without its side.
        public static string Bare(string name, out bool sided)
        {
            var words = Split(name);
            var rest = words.Where(w => !Left.Contains(w) && !Right.Contains(w)).ToArray();
            sided = rest.Length < words.Length;
            return string.Join(" ", rest);
        }
    }
}
