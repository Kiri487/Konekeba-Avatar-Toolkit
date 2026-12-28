using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    public sealed partial class FaceMap
    {
        bool[] vroidInputs;
        Dictionary<string, Shape> vroid;

        void BindVroid(Shape[] shapes, Dictionary<(SkinnedMeshRenderer, int), int> owners, HashSet<C> unsupported,
            ICollection<Renderer> visible)
        {
            // Match one face per instance. Never combine parts from different renderers.
            var faces = shapes.Where(s => visible.Contains(s.Renderer))
                .GroupBy(s => s.Renderer).Where(g => g.Any(s => s.Name == "Fcl_MTH_A") &&
                    g.Any(s => s.Name == "Fcl_EYE_Close")).ToArray();
            if (faces.Length != 1) return;
            var face = faces[0].ToLookup(s => s.Name);
            vroidInputs = new bool[FaceMotion.Size];
            vroid = new Dictionary<string, Shape>();

            void Bind(string part, params C[] inputs)
            {
                var group = face["Fcl_" + part];
                if (group.Count() != 1) return;
                var shape = group.First();
                if (owners.ContainsKey((shape.Renderer, shape.Index)) || shape.Target <= shape.Initial) return;
                foreach (var c in inputs)
                {
                    int i = (int)c;
                    if (!unsupported.Contains(c)) continue;
                    vroid[part] = shape;
                    shared[i] = inputs.Length == 2;
                    if (vroidInputs[i]) { Labels[i] += " / " + part; continue; }
                    vroidInputs[i] = true;
                    Labels[i] = "Approx. VRoid " + part;
                    Mapped++;
                }
            }

            Bind("MTH_A", C.JawOpen);
            Bind("MTH_U", C.MouthPucker);
            Bind("MTH_O", C.MouthFunnel);
            Bind("MTH_I", C.MouthStretchLeft, C.MouthStretchRight);
            Bind("MTH_E", C.MouthStretchLeft, C.MouthStretchRight);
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
                var shape = targets[l][0];
                if (shape.Renderer != faces[0].Key || !shape.Name.StartsWith("Fcl_MTH_")) return;
                vroid[part] = shape;
                vroidInputs[l] = vroidInputs[r] = true;
                targets[l] = targets[r] = null;
            }
            Replace("MTH_Fun", C.MouthSmileLeft, C.MouthSmileRight);
            Replace("MTH_Sorrow", C.MouthFrownLeft, C.MouthFrownRight);
            if (vroid.ContainsKey("MTH_A") && unsupported.Contains(C.MouthClose))
            {
                vroidInputs[(int)C.MouthClose] = true;
                Labels[(int)C.MouthClose] = "VRoid vowel attenuation";
                Mapped++;
            }
        }

        float Input(C c) => vroidInputs[(int)c] ? Mathf.Clamp01(Applied[(int)c]) : 0;
        float Pair(C left, C right) => (Input(left) + Input(right)) * .5f;

        void Part(string name, float weight)
        {
            if (vroid.TryGetValue(name, out var shape))
                writes[(shape.Renderer, shape.Index)] = Mathf.Lerp(shape.Initial, shape.Target, weight);
        }

        void MixVroid(float mid, float midTrust)
        {
            // Round lips take priority over horizontal stretch.
            float jaw = Input(C.JawOpen);
            float u = Input(C.MouthPucker), o = Input(C.MouthFunnel);
            float round = Mathf.Max(u, o);
            float stretch = Pair(C.MouthStretchLeft, C.MouthStretchRight);
            float spread = stretch * (1 - round);
            // The camera cannot tell I from E, so it guesses from the jaw. Voice can.
            float e = Mathf.Lerp(Mathf.InverseLerp(.15f, .65f, jaw), mid, midTrust);
            if (!vroid.ContainsKey("MTH_E")) e = 0;
            else if (!vroid.ContainsKey("MTH_I")) e = 1;
            float open = 1 - Input(C.MouthClose);
            float scale = open * round / Mathf.Max(.0001f, u + o);
            Part("MTH_U", u * scale);
            Part("MTH_O", o * scale);
            Part("MTH_I", open * spread * (1 - e));
            Part("MTH_E", open * spread * e);
            float a = open * jaw * (1 - round - spread);
            Part("MTH_A", a);
            float mood = Pair(C.MouthSmileLeft, C.MouthSmileRight) - Pair(C.MouthFrownLeft, C.MouthFrownRight);
            float remaining = 1 - (round + spread) * open - a;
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
