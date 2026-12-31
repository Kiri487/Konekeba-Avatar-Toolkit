using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    // Which names belong to which part of the face.
    public sealed partial class FaceMap
    {
        static string Canon(string name) => ShapeNames.Plain(name);

        static string[] Aliases(C c)
        {
            switch (c)
            {
                case C.MouthLeft: return new[] { "mouth_position_left" };
                case C.MouthRight: return new[] { "mouth_position_right" };
                case C.EyeWideLeft: return new[] { "eyeOpenLeft", "eyeWideL" };
                case C.EyeWideRight: return new[] { "eyeOpenRight", "eyeWideR" };
                case C.EyeSquintLeft: return new[] { "eyeSquintL" };
                case C.EyeSquintRight: return new[] { "eyeSquintR" };
                case C.BrowDownLeft: return new[] { "eyebrowDownLeft", "browLowererLeft" };
                case C.BrowDownRight: return new[] { "eyebrowDownRight", "browLowererRight" };
                case C.BrowOuterUpLeft: return new[] { "eyebrowUpLeft", "browOuterUpL" };
                case C.BrowOuterUpRight: return new[] { "eyebrowUpRight", "browOuterUpR" };
                case C.BrowInnerUp: return new[] { "eyebrowUp" };
                case C.JawOpen: return new[] { "mouthOpen", "mouthA", "vrc.v.aa", "あ" };
                case C.MouthSmileLeft: return new[] { "mouthSmile2Left", "mouthCornerPullLeft" };
                case C.MouthSmileRight: return new[] { "mouthSmile2Right", "mouthCornerPullRight" };
                case C.MouthFrownLeft: return new[] { "mouthSadLeft", "mouthFrownL" };
                case C.MouthFrownRight: return new[] { "mouthSadRight", "mouthFrownR" };
                case C.MouthFunnel: return new[] { "mouthO", "vrc.v.oh", "お" };
                case C.MouthPucker: return new[] { "mouthU", "vrc.v.ou", "う" };
                case C.MouthStretchLeft: return new[] { "mouthWideLeft", "mouthStretchL" };
                case C.MouthStretchRight: return new[] { "mouthWideRight", "mouthStretchR" };
                default: return Array.Empty<string>();
            }
        }

        // Names of other standards: Unified Expressions, SRanipal and MMD. A plus joins shapes that only make the movement together.
        static string[] Others(C c)
        {
            switch (c)
            {
                case C.BrowInnerUp: return new[] { "browInnerUpLeft+browInnerUpRight", "browSad", "困る" };
                case C.BrowOuterUpLeft: return new[] { "browUpLeft" };
                case C.BrowOuterUpRight: return new[] { "browUpRight" };
                case C.MouthClose: return new[] { "mouthClosed" };
                case C.MouthPucker: return new[] { "lipPucker", "lipPuckerUpper+lipPuckerLower",
                    "lipPuckerUpperLeft+lipPuckerUpperRight+lipPuckerLowerLeft+lipPuckerLowerRight", "mouthPout" };
                case C.MouthFunnel: return new[] { "lipFunnel", "lipFunnelUpper+lipFunnelLower",
                    "lipFunnelUpperLeft+lipFunnelUpperRight+lipFunnelLowerLeft+lipFunnelLowerRight" };
                // In SRanipal the second side is where the eye looks.
                case C.EyeLookOutLeft: return new[] { "Eye_Left_Left" };
                case C.EyeLookInLeft: return new[] { "Eye_Left_Right" };
                case C.EyeLookInRight: return new[] { "Eye_Right_Left" };
                case C.EyeLookOutRight: return new[] { "Eye_Right_Right" };
                default: return Array.Empty<string>();
            }
        }

        // One shape for both sides, by the left one.
        static string[] Both(C left)
        {
            switch (left)
            {
                case C.EyeWideLeft: return new[] { "eyeWide", Surprised, "見開き" };
                case C.EyeSquintLeft: return new[] { "eyeSquint" };
                case C.BrowDownLeft: return new[] { "browDown", "eyebrowDown", "browAngry", "怒り" };
                case C.BrowOuterUpLeft: return new[] { "browUp", "上" };
                case C.MouthSmileLeft: return new[] { "mouthSmile", "口角上げ" };
                case C.MouthFrownLeft: return new[] { "mouthFrown", "mouthSad", "口角下げ" };
                default: return Array.Empty<string>();
            }
        }

        // Shrinks the iris by itself.
        const string Surprised = "びっくり";
        // These words only mean a brow or an eye beside other shapes of MMD.
        static readonly HashSet<string> OnlyMmd = new HashSet<string> { "困る", "怒り", "上", Surprised };
        static readonly string[] SmallIris = { "eyeConstrict", "瞳小" }, LargeIris = { "eyeDilation", "瞳大" };

        static bool ShrinksIris(string name) => name == IrisName || SmallIris.SelectMany(n => new[] { n, n + "Left", n + "Right" })
            .Any(n => ShapeNames.Sided(n) == ShapeNames.Sided(name));

        // Shapes that no expression uses yet, by a name in which every way to write a side is the same.
        static ILookup<string, Shape> Free(Shape[] shapes, HashSet<string> chosen, ICollection<Renderer> visible, IEnumerable<Shape> used)
        {
            var taken = new HashSet<(SkinnedMeshRenderer, int)>(used.Select(s => (s.Renderer, s.Index)));
            var mmd = new HashSet<SkinnedMeshRenderer>(shapes.GroupBy(s => s.Renderer)
                .Where(g => g.Any(s => s.Name == "まばたき") && g.Any(s => s.Name == "困る")).Select(g => g.Key));
            return shapes.Where(s => visible.Contains(s.Renderer) && s.Target > 0 && s.Initial != s.Target && !chosen.Contains(s.Key) &&
                !taken.Contains((s.Renderer, s.Index)) && (!OnlyMmd.Contains(s.Name) || mmd.Contains(s.Renderer)))
                .ToLookup(s => ShapeNames.Sided(s.Name));
        }

        // Fills only what the usual names left open.
        void FindOthers(Shape[][] matches, ILookup<string, Shape> free, HashSet<int> joined, bool leftEye, bool rightEye)
        {
            Shape[] Find(string[] names)
            {
                foreach (var name in names)
                {
                    var parts = name.Split('+').Select(p => free[ShapeNames.Sided(p)].ToArray()).ToArray();
                    if (parts.All(p => p.Length > 0 && ExpressionBinding.OnePerMesh(p))) return parts.SelectMany(p => p).ToArray();
                }
                return Array.Empty<Shape>();
            }
            bool Open(int i) => matches[i]?.Length == 0;
            for (int i = 1; i < matches.Length; i++)
            {
                if (!Open(i)) continue;
                // Eyes with bones look around with those.
                if (i >= (int)C.EyeLookDownLeft && i <= (int)C.EyeLookUpRight && ((i - (int)C.EyeLookDownLeft) % 2 == 0 ? leftEye : rightEye)) continue;
                matches[i] = Find(new[] { ((C)i).ToString() });
                if (!Open(i)) continue;
                matches[i] = Find(Aliases((C)i).Concat(Others((C)i)).ToArray());
                approximate[i] = !Open(i);
                if (approximate[i]) joined.Add(i);
            }
            for (int i = 1; i < matches.Length; i++)
            {
                int other = LiveExpression.Partner(i);
                if (!Open(i) || !Open(other)) continue;
                var names = Both((C)i);
                if (names.Length == 0) continue;
                matches[i] = matches[other] = Find(names);
                approximate[i] = approximate[other] = !Open(i);
            }
        }
    }
}
