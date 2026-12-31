using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    public sealed partial class FaceMap
    {
        // Shapes of a whole mouth or brow, by the part they stand for, and the channels that are mixed into them.
        // VRoid has all of them. Other models only have the vowels.
        bool[] mixedInputs;
        Dictionary<string, Shape[]> mixed;

        void BindVroid(Shape[] shapes, Dictionary<(SkinnedMeshRenderer, int), int> owners, HashSet<C> unsupported,
            ICollection<Renderer> visible)
        {
            // Needs a mesh with a whole face of this kind. Others, such as teeth, follow it.
            var shown = shapes.Where(s => visible.Contains(s.Renderer)).ToArray();
            var faces = shown
                .GroupBy(s => s.Renderer).Where(g => g.Any(s => Canon(s.Name) == "fclmtha") &&
                    g.Any(s => Canon(s.Name) == "fcleyeclose")).ToArray();
            if (faces.Length == 0) return;
            var face = shown.ToLookup(s => Canon(s.Name));
            mixedInputs = new bool[FaceMotion.Size];
            mixed = new Dictionary<string, Shape[]>();

            void Bind(string part, params C[] inputs)
            {
                var group = face[Canon("Fcl_" + part)].ToArray();
                if (group.Length == 0 || !ExpressionBinding.OnePerMesh(group) ||
                    group.Any(s => owners.ContainsKey((s.Renderer, s.Index)) || s.Target <= s.Initial)) return;
                foreach (var c in inputs)
                {
                    int i = (int)c;
                    if (!unsupported.Contains(c)) continue;
                    mixed[part] = group;
                    shared[i] = inputs.Length == 2;
                    if (mixedInputs[i]) { Labels[i] = Labels[i].And(" / " + part); continue; }
                    mixedInputs[i] = true;
                    Labels[i] = Mapping.To("VRoid " + part, true);
                    Mapped++;
                }
            }

            Bind("MTH_A", C.JawOpen);
            Bind("MTH_U", C.MouthPucker);
            Bind("MTH_O", C.MouthFunnel);
            Bind("MTH_I", C.MouthStretchLeft, C.MouthStretchRight);
            Bind("MTH_Fun", C.MouthSmileLeft, C.MouthSmileRight);
            Bind("MTH_Sorrow", C.MouthFrownLeft, C.MouthFrownRight);
            Bind("BRW_Angry", C.BrowDownLeft, C.BrowDownRight);
            Bind("BRW_Surprised", C.BrowOuterUpLeft, C.BrowOuterUpRight);
            Bind("BRW_Sorrow", C.BrowInnerUp);
            Bind("EYE_Joy_L", C.EyeSquintLeft);
            Bind("EYE_Joy_R", C.EyeSquintRight);
            Bind("EYE_Surprised", C.EyeWideLeft, C.EyeWideRight);
            // Another mouth chosen by hand takes the same place among the vowels.
            void Replace(string part, C left, C right)
            {
                int l = (int)left, r = (int)right;
                if (!shared[l] || targets[l] == null) return;
                if (!targets[l].All(s => faces.Any(f => f.Key == s.Renderer) && Canon(s.Name).StartsWith("fclmth"))) return;
                mixed[part] = targets[l];
                mixedInputs[l] = mixedInputs[r] = true;
                targets[l] = targets[r] = null;
            }
            Replace("MTH_Fun", C.MouthSmileLeft, C.MouthSmileRight);
            Replace("MTH_Sorrow", C.MouthFrownLeft, C.MouthFrownRight);
            if (mixed.ContainsKey("MTH_A") && unsupported.Contains(C.MouthClose))
            {
                mixedInputs[(int)C.MouthClose] = true;
                Labels[(int)C.MouthClose] = MapState.JawOnly;
                Mapped++;
            }
        }

        float Input(C c) => mixedInputs[(int)c] ? Mathf.Clamp01(Applied[(int)c]) : 0;
        float Pair(C left, C right) => (Input(left) + Input(right)) * .5f;

        void Part(string name, float weight)
        {
            if (!mixed.TryGetValue(name, out var group)) return;
            foreach (var shape in group)
                writes[(shape.Renderer, shape.Index)] = Mathf.Lerp(shape.Initial, shape.Target, weight);
        }

        void MixShapes(float mid, float midTrust)
        {
            float remaining = MixVowels(mid, midTrust);
            float mood = Pair(C.MouthSmileLeft, C.MouthSmileRight) - Pair(C.MouthFrownLeft, C.MouthFrownRight);
            Part("MTH_Fun", Mathf.Max(0, mood) * remaining);
            Part("MTH_Sorrow", Mathf.Max(0, -mood) * remaining);

            float brow = Pair(C.BrowOuterUpLeft, C.BrowOuterUpRight) - Pair(C.BrowDownLeft, C.BrowDownRight);
            Part("BRW_Surprised", Mathf.Max(0, brow));
            Part("BRW_Angry", Mathf.Max(0, -brow));
            Part("BRW_Sorrow", Input(C.BrowInnerUp) * (1 - Mathf.Abs(brow)));

            float left = Applied[(int)C.EyeBlinkLeft], right = Applied[(int)C.EyeBlinkRight];
            float wide = Pair(C.EyeWideLeft, C.EyeWideRight) * (1 - Mathf.Max(left, right));
            Part("EYE_Surprised", wide);
            Part("EYE_Joy_L", .65f * Input(C.EyeSquintLeft) * (1 - left) * (1 - wide));
            Part("EYE_Joy_R", .65f * Input(C.EyeSquintRight) * (1 - right) * (1 - wide));
        }
    }
}
