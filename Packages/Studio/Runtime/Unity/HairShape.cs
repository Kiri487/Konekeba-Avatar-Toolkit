using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Studio.Validation
{
    // The size and place of the part of some hair that covers the skull. Bones say little about it,
    // since authors put them at different heights.
    public struct HairShape
    {
        // The highest point at the back of the middle, halfway between forehead and back.
        public Vector3 Crown;
        public float Width, Depth;

        // Ears and tails share a heading with hair, but say nothing about the head.
        // Names without a known word may still say it in Japanese or Chinese.
        public static bool IsHair(string name) => PartGroups.Of(name, out var _) is var group && group == PartGroup.Other ?
            Regex.IsMatch(name, "ヘア|髪|髮|头发|アホ毛") && !Regex.IsMatch(name, "飾|饰|ピン|ゴム|バンド|留|リボン|耳|尾|しっぽ") : group == PartGroup.Hair &&
            !Regex.Matches(name, "[A-Z]?[a-z]+|[A-Z]+(?![a-z])").Cast<Match>().Any(m => Regex.IsMatch(m.Value, "^(ear|tail)s?$", RegexOptions.IgnoreCase));

        // Only a first guess for a question that the user answers. Many authors name hair in Japanese.
        public static bool LooksLikeHair(GameObject asset) => asset.GetComponentsInChildren<Transform>(true).Any(t =>
            Regex.IsMatch(t.name, "hair|bangs|ponytail|twintail|ahoge|wig|ヘア|髪|髮|头发|前髪", RegexOptions.IgnoreCase));

        // Long hair gets wider further down, buns and ribbons may stick out on one side, and a single strand may
        // stand up in front. So this looks at a cap that is half as high as it is wide, from the crown down.
        public static bool Read(IReadOnlyList<Vector3> points, float? middle, out HairShape shape)
        {
            shape = default;
            if (points.Count < 8) return false;
            float x = middle ?? points.Select(p => p.x).OrderBy(v => v).ElementAt(points.Count / 2);
            var cap = Cap(points, x, points.Max(p => p.y));
            var line = Line(cap, x);
            if (line.Length < 3) return false;
            float center = (line.Min(p => p.z) + line.Max(p => p.z)) / 2;
            float top = line.Where(p => p.z <= center).Max(p => p.y);
            cap = Cap(points, x, top);
            if (cap.Length == 0) return false;
            // The number of points says little about the middle when one side has more detail.
            float sides = (cap.Min(p => p.x) + cap.Max(p => p.x)) / 2;
            if (middle == null && Mathf.Abs(sides - x) < Wide(cap, x) * .1f) x = sides;
            line = Line(cap, x);
            if (line.Length < 3) return false;
            float back = line.Min(p => p.z), front = line.Max(p => p.z);
            shape = new HairShape { Crown = new Vector3(x, top, (back + front) / 2), Width = Wide(cap, x), Depth = front - back };
            return shape.Width > 0 && shape.Depth > 0;
        }

        static Vector3[] Line(Vector3[] cap, float x)
        {
            float width = cap.Length > 0 ? Wide(cap, x) : 0;
            return cap.Where(p => Mathf.Abs(p.x - x) < width * .12f).ToArray();
        }

        static Vector3[] Cap(IReadOnlyList<Vector3> points, float x, float top)
        {
            Vector3[] Down(float height) => points.Where(p => p.y <= top && p.y >= top - height).ToArray();
            float low = 0, high = top - points.Min(p => p.y);
            for (int i = 0; i < 16; i++)
            {
                float height = (low + high) / 2;
                var part = Down(height);
                if (part.Length > 0 && height * 2 > Wide(part, x)) high = height;
                else low = height;
            }
            return Down(high);
        }

        // The narrower side counts for both.
        static float Wide(IReadOnlyList<Vector3> points, float x) => 2 * Mathf.Min(points.Max(p => p.x) - x, x - points.Min(p => p.x));

        // How much larger the first is. Buns high on both sides make one of them too wide, so the depth decides then.
        public static float Ratio(HairShape a, HairShape b)
        {
            float width = a.Width / b.Width, depth = a.Depth / b.Depth;
            return Mathf.Max(width, depth) > Mathf.Min(width, depth) * 1.15f ? depth : Mathf.Sqrt(width * depth);
        }
    }
}
