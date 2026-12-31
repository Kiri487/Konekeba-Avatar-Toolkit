using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    // Shapes of a whole mouth, one for each vowel. Together they never go beyond one full mouth, whoever chose them.
    // Shapes for single movements, such as a jaw without lips, stay as they are and add up.
    public sealed partial class FaceMap
    {
        static readonly Regex Whole = new Regex("^(vrcv(aa|e|ih|oh|ou)|fclmth[aiueo]|mouth[aiueo]|[あいうえお])$", RegexOptions.CultureInvariant);
        static readonly string[] Vowels = { "MTH_A", "MTH_I", "MTH_U", "MTH_E", "MTH_O" };
        static readonly string[] AutoI = { "mouthI", "vrc.v.ih", "い" }, AutoE = { "mouthE", "vrc.v.e", "え", "Fcl_MTH_E" };
        readonly float[] vowels = new float[5];
        public Mapping MidLabel { get; private set; } = MapState.Unsupported;
        // Whether E has a shape of its own.
        public bool HasMid => mixed?.ContainsKey("MTH_E") == true;
        public Mapping Label(C c) => c == LiveExpression.Mid ? MidLabel : Labels[(int)c];

        void BindVowels(Shape[] shapes, Shape[] usual, bool corners, Dictionary<(SkinnedMeshRenderer, int), int> owners, HashSet<C> unsupported, ICollection<Renderer> visible)
        {
            var binding = new VowelBinding(this, shapes, corners, owners, unsupported, visible);
            binding.FindMouth(usual);
            binding.BindSpread();
            binding.Adopt("MTH_A", C.JawOpen);
            binding.Adopt("MTH_U", C.MouthPucker);
            binding.Adopt("MTH_O", C.MouthFunnel);
            binding.Adopt("MTH_I", C.MouthStretchLeft, C.MouthStretchRight);
            binding.BindMid();
            if (mixed == null) return;
            // Sharing one mouth already leaves room for each other.
            overlaps.RemoveAll(o => mixedInputs[o.source] || mixedInputs[o.target]);
            if (Vowels.Any(mixed.ContainsKey) && (closeJaw || unsupported.Contains(C.MouthClose)) && !mixedInputs[(int)C.MouthClose] &&
                targets[(int)C.JawOpen] == null)
            {
                closeJaw = false;
                mixedInputs[(int)C.MouthClose] = true;
                Labels[(int)C.MouthClose] = MapState.JawOnly;
            }
        }

        // Only lives while the vowels of one model are found.
        sealed class VowelBinding
        {
            const C Left = C.MouthStretchLeft, Right = C.MouthStretchRight;
            readonly FaceMap map;
            readonly Shape[] shapes;
            readonly bool corners;
            readonly Dictionary<(SkinnedMeshRenderer, int), int> owners;
            readonly HashSet<C> unsupported;
            readonly ICollection<Renderer> visible;
            // An A and a U alone, or beside corners of the mouth, are a jaw and lips that move freely. With an I or an E they are vowels.
            readonly HashSet<SkinnedMeshRenderer> speaking;
            // The A of a model that speaks in whole mouths.
            Shape[] open;

            public VowelBinding(FaceMap map, Shape[] shapes, bool corners, Dictionary<(SkinnedMeshRenderer, int), int> owners, HashSet<C> unsupported, ICollection<Renderer> visible)
            {
                this.map = map;
                this.shapes = shapes;
                this.corners = corners;
                this.owners = owners;
                this.unsupported = unsupported;
                this.visible = visible;
                speaking = new HashSet<SkinnedMeshRenderer>(shapes.Where(s => AutoI.Concat(AutoE).Append("Fcl_MTH_I").Any(n => Canon(n) == Canon(s.Name)))
                    .Select(s => s.Renderer));
            }

            // The A tells whether this model speaks in whole mouths, also while another shape was chosen for it.
            public void FindMouth(Shape[] usual)
            {
                var jaw = map.targets[(int)C.JawOpen];
                if (map.mixed != null) usual = shapes.Where(s => visible.Contains(s.Renderer) && Canon(s.Name) == "fclmtha").ToArray();
                open = WholeMouth(jaw) ? jaw : WholeMouth(usual) && ExpressionBinding.OnePerMesh(usual) ? usual : null;
            }

            public void BindSpread()
            {
                if (!unsupported.Contains(Left) || !unsupported.Contains(Right) || map.Has(Left) || !(Find(AutoI) is Shape[] group) ||
                    group.Any(s => owners.ContainsKey((s.Renderer, s.Index)))) return;
                Spread(group);
                map.mixed["MTH_I"] = group;
                foreach (var s in group) owners[(s.Renderer, s.Index)] = (int)Left;
            }

            // A shape chosen by hand joins the others, unless it is one of single movements.
            public void Adopt(string part, params C[] channels)
            {
                int first = (int)channels[0];
                var group = map.targets[first];
                if (group == null || (channels.Length == 2 && !map.shared[first])) return;
                bool vowel = WholeMouth(group) || (part == "MTH_I" && group.All(IsWhole));
                bool byHand = !string.IsNullOrEmpty(map.profile.rules[first].key);
                if (!vowel && (open == null || !byHand)) return;
                foreach (var c in channels)
                {
                    Mix(c);
                    map.targets[(int)c] = null;
                }
                map.mixed[part] = group;
            }

            public void BindMid()
            {
                var key = map.profile.mid.key;
                Shape[] group;
                if (key == Disabled) { map.MidLabel = MapState.SwitchedOff; return; }
                if (string.IsNullOrEmpty(key))
                {
                    // No E without the sound beside it, which some models leave to the corners of the mouth.
                    group = Find(AutoE);
                    if (group == null || group.Any(Taken)) return;
                    map.MidLabel = Mapping.To(group[0].Name, true);
                }
                else
                {
                    var found = shapes.Where(s => s.Key == key && !Reserved(s.Name)).ToArray();
                    map.MidLabel = found.Length == 0 ? MapState.Missing : found.Length > 1 ? MapState.Ambiguous :
                        !Usable(found[0]) ? MapState.NoTravel : Taken(found[0]) ? MapState.Duplicate : Mapping.To(found[0].Name);
                    if (map.MidLabel.State != MapState.Shape) return;
                    group = found;
                }
                Spread(group);
                map.mixed["MTH_E"] = group;
            }

            static bool IsWhole(Shape shape) => Whole.IsMatch(Canon(shape.Name));

            // Teeth may only have the A. They follow the face.
            bool WholeMouth(Shape[] group) => !corners && group?.Length > 0 && group.Any(s => speaking.Contains(s.Renderer)) && group.All(IsWhole);

            bool Usable(Shape s) => visible.Contains(s.Renderer) && s.Target > 0 && s.Initial != s.Target;

            Shape[] Find(string[] names)
            {
                if (open == null) return null;
                foreach (var name in names)
                {
                    var found = shapes.Where(s => open.Any(o => o.Renderer == s.Renderer) && Canon(s.Name) == Canon(name)).ToArray();
                    if (found.Length > 0) return ExpressionBinding.OnePerMesh(found) && found.All(Usable) ? found : null;
                }
                return null;
            }

            void Mix(C channel)
            {
                map.mixed ??= new Dictionary<string, Shape[]>();
                map.mixedInputs ??= new bool[FaceMotion.Size];
                map.mixedInputs[(int)channel] = true;
            }

            void Spread(Shape[] group)
            {
                foreach (var c in new[] { Left, Right })
                {
                    Mix(c);
                    if (!unsupported.Remove(c)) continue;
                    map.shared[(int)c] = true;
                    map.Labels[(int)c] = Mapping.To(group[0].Name, true);
                    map.Mapped++;
                }
            }

            // Two vowels may look the same, but a shape for anything else stays with that.
            bool Taken(Shape shape)
            {
                var parts = map.mixed?.Where(p => p.Value.Any(s => s.Renderer == shape.Renderer && s.Index == shape.Index)).Select(p => p.Key).ToArray() ?? new string[0];
                return (parts.Length > 0 || owners.ContainsKey((shape.Renderer, shape.Index))) && !parts.Any(Vowels.Contains);
            }
        }

        // Returns what the vowels leave for the rest of the mouth.
        float MixVowels(float mid, float midTrust)
        {
            const C left = C.MouthStretchLeft, right = C.MouthStretchRight;
            // Round lips take priority over horizontal stretch.
            float jaw = Input(C.JawOpen);
            float u = Input(C.MouthPucker), o = Input(C.MouthFunnel);
            float round = Mathf.Max(u, o);
            float spread = Pair(left, right) * (1 - round);
            bool hasI = mixed.ContainsKey("MTH_I"), hasE = HasMid, corners = targets[(int)left] != null || targets[(int)right] != null;
            // The camera cannot tell I from E, so it guesses from the jaw. Voice can.
            float e = Mathf.Lerp(Mathf.InverseLerp(.15f, .65f, Applied[(int)C.JawOpen]), mid, midTrust);
            // One stands in for a missing other, but not for one that was switched off.
            if (!hasE && profile.mid.key != Disabled) e = 0;
            else if (!hasI && !corners && (profile.rules[(int)left].key != Disabled || profile.rules[(int)right].key != Disabled)) e = 1;
            float i = hasI ? spread * (1 - e) : 0;
            float half = hasE ? Mathf.Clamp(spread * e * LiveExpression.Amount(profile.mid), 0, 1 - round - i) : 0;
            float open = 1 - Input(C.MouthClose);
            float scale = open * round / Mathf.Max(.0001f, u + o);
            vowels[0] = open * jaw * (1 - round - i - half);
            vowels[1] = open * i;
            vowels[2] = u * scale;
            vowels[3] = open * half;
            vowels[4] = o * scale;
            // Vowels that share a shape add up.
            foreach (var name in Vowels) Part(name, 0);
            for (int v = 0; v < 5; v++)
                if (mixed.TryGetValue(Vowels[v], out var group))
                    foreach (var shape in group) writes[(shape.Renderer, shape.Index)] += (shape.Target - shape.Initial) * Mathf.Max(0, vowels[v]);
            // A mouth for a vowel is already open, and an E takes the place of the corners.
            float taken = open * (round + i + half);
            Soften(C.JawOpen, 1 - taken);
            if (hasE && corners)
            {
                Soften(left, 1 - e);
                Soften(right, 1 - e);
            }
            return 1 - taken - vowels[0];
        }

        void Soften(C channel, float keep)
        {
            if (targets[(int)channel] == null) return;
            foreach (var shape in targets[(int)channel])
            {
                var slot = (shape.Renderer, shape.Index);
                if (writes.TryGetValue(slot, out float now)) writes[slot] = Mathf.Lerp(shape.Initial, now, keep);
            }
        }
    }
}
