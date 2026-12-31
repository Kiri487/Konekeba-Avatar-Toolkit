using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    // Rebuilt for each instance. A resolved renderer/index has exactly one owner.
    public sealed partial class FaceMap
    {
        public const string Disabled = "#off";
        public readonly Mapping[] Labels = new Mapping[FaceMotion.Size];
        public readonly float[] Applied = new float[FaceMotion.Size];
        readonly List<(int source, int target, float coverage)> overlaps = new List<(int, int, float)>();
        readonly Shape[][] targets = new Shape[FaceMotion.Size][];
        readonly bool[] approximate = new bool[FaceMotion.Size];
        // Both sides of the face use the same shape.
        readonly bool[] shared = new bool[FaceMotion.Size];
        readonly bool[] gaze = new bool[2];
        readonly Dictionary<(SkinnedMeshRenderer, int), float> writes = new Dictionary<(SkinnedMeshRenderer, int), float>();
        readonly ExpressionBinding fallback;
        readonly bool combined;
        bool closeJaw;
        const string IrisName = "eye_small";
        const float IrisMaxWeight = 70f;
        readonly Shape iris;
        Reopen leftBounce, rightBounce;

        readonly FaceProfile profile;
        EyeReboundSettings Rebound => profile.rebound;
        public bool HasLidRebound => rebounders[0].Count > 0;
        public bool HasIrisRebound => rebounders[1].Count + rebounders[2].Count > 0;

        struct Reopen
        {
            bool closed;
            public float Age { get; private set; }

            public void Tick(float blink, float dt, float duration)
            {
                if (blink >= .65f) closed = true;
                if (closed && blink <= .22f)
                {
                    closed = false;
                    Age = .001f;
                }
                else if (blink > .35f || Age + dt >= duration + .075f) Age = 0;
                else if (Age > 0) Age += dt;
            }
        }
        public int Mapped { get; private set; }
        public bool Has(C c) => targets[(int)c]?.Length > 0 || mixedInputs?[(int)c] == true;
        public bool Shared(C c) => shared[(int)c];
        public bool EyeBone(int side) => gaze[side];

        // The shapes that close one eye, or both when the model has no separate ones.
        internal Shape[] Lids(int side)
        {
            var own = targets[(int)C.EyeBlinkLeft + side] ?? (side == 0 ? fallback.LeftShapes : fallback.RightShapes);
            return own.Length > 0 ? own : fallback.BothShapes;
        }

        // How far an eye is closed right now, whoever closed it.
        internal float Closed(int side)
        {
            float closed = 0;
            foreach (var shape in Lids(side).Concat(fallback.BothShapes))
                if (shape.Renderer && shape.Target != shape.Initial)
                    closed = Mathf.Max(closed, Mathf.InverseLerp(shape.Initial, shape.Target, shape.Renderer.GetBlendShapeWeight(shape.Index)));
            return closed;
        }

        // Whether expressions or blinking may write this shape.
        internal bool Owns(SkinnedMeshRenderer renderer, int index)
        {
            bool Same(Shape s) => s != null && s.Renderer == renderer && s.Index == index;
            return targets.Any(t => t?.Any(Same) == true) || rebounders.Any(r => r.Any(x => Same(x.Left) || Same(x.Right))) ||
                fallback.LeftShapes.Any(Same) || fallback.RightShapes.Any(Same) || fallback.BothShapes.Any(Same) ||
                mixed?.Values.Any(v => v.Any(Same)) == true;
        }

        public FaceMap(Shape[] shapes, ExpressionBinding eyes, FaceProfile profile, bool controller,
            bool leftEye, bool rightEye, ICollection<Renderer> visible = null)
        {
            visible ??= shapes.Select(s => (Renderer)s.Renderer).Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
            this.profile = profile;
            fallback = eyes;
            var owners = new Dictionary<(SkinnedMeshRenderer, int), int>();
            var names = shapes.Where(s => visible.Contains(s.Renderer))
                .ToLookup(s => Canon(s.Name));
            var collisions = new HashSet<int>();
            var unsupported = new HashSet<C>();
            Shape[] Named(C channel, out bool alias)
            {
                alias = false;
                var own = names[Canon(channel.ToString())].ToArray();
                if (own.Length > 0) return own;
                foreach (var other in Aliases(channel))
                {
                    own = names[Canon(other)].ToArray();
                    if (own.Length > 0) { alias = true; return own; }
                }
                return own;
            }
            var chosen = new HashSet<string>(profile.rules.Where((r, i) => FaceMotion.Active((C)i)).Select(r => r.key));
            // What fits by name, for everything nobody chose by hand, and without what was chosen for something else.
            var fits = new Shape[FaceMotion.Angles][];
            var joined = new HashSet<int>();
            for (int i = 1; i < fits.Length && !controller; i++)
            {
                var channel = (C)i;
                if (!FaceMotion.Active(channel) || channel == C.EyeBlinkLeft || channel == C.EyeBlinkRight || !string.IsNullOrEmpty(profile.rules[i].key)) continue;
                fits[i] = Named(channel, out approximate[i]);
                // Some models smile with both corners at once.
                if (fits[i].Length == 0 && (channel == C.MouthSmileLeft || channel == C.MouthSmileRight) &&
                    Named((C)LiveExpression.Partner(i), out _).Length == 0) fits[i] = names[Canon("mouthSmile")].ToArray();
                fits[i] = Array.FindAll(fits[i], s => !chosen.Contains(s.Key));
            }
            var lids = eyes.LeftShapes.Concat(eyes.RightShapes).Concat(eyes.BothShapes);
            // An E may share its shape with another vowel, but that is nothing to guess.
            chosen.Add(profile.mid.key);
            var free = Free(shapes, chosen, visible, fits.Where(m => m != null).SelectMany(m => m).Concat(lids));
            FindOthers(fits, free, joined, leftEye, rightEye);
            for (int i = 1; i < FaceMotion.Angles; i++)
            {
                var channel = (C)i;
                if (!FaceMotion.Active(channel)) continue;
                var key = profile.rules[i].key;
                bool blink = channel == C.EyeBlinkLeft || channel == C.EyeBlinkRight;
                if (key == Disabled) { Labels[i] = MapState.SwitchedOff; continue; }
                if (controller && (!blink || !string.IsNullOrEmpty(key)))
                {
                    Labels[i] = MapState.Animator;
                    continue;
                }
                Shape[] match;
                if (!string.IsNullOrEmpty(key))
                    match = shapes.Where(s => s.Key == key && !Reserved(s.Name)).ToArray();
                else if (blink)
                    match = Array.FindAll(channel == C.EyeBlinkLeft ? eyes.LeftShapes : eyes.RightShapes, s => !chosen.Contains(s.Key));
                else match = fits[i];
                if (match.Length == 0)
                {
                    if (string.IsNullOrEmpty(key)) unsupported.Add(channel);
                    Labels[i] = string.IsNullOrEmpty(key) ? MapState.Unsupported : MapState.Missing;
                    continue;
                }
                if (match.Length > 1 && (!string.IsNullOrEmpty(key) || (!blink && !joined.Contains(i) && !ExpressionBinding.OnePerMesh(match))))
                {
                    Labels[i] = MapState.Ambiguous;
                    continue;
                }
                match = match.Where(s => visible.Contains(s.Renderer) && s.Target > 0 && s.Initial != s.Target).ToArray();
                if (match.Length == 0)
                {
                    Labels[i] = MapState.NoTravel;
                    continue;
                }
                foreach (var shape in match)
                {
                    var slot = (shape.Renderer, shape.Index);
                    if (owners.TryGetValue(slot, out int other))
                    {
                        int partner = LiveExpression.Partner(other);
                        if (partner == i && !collisions.Contains(other)) shared[i] = shared[other] = true;
                        else
                        {
                            collisions.Add(other);
                            if (shared[other] || partner == i) collisions.Add(partner);
                            collisions.Add(i);
                        }
                    }
                    owners[slot] = i;
                }
                targets[i] = match;
                Labels[i] = Mapping.To(match[0].Name, approximate[i]);
            }
            foreach (int i in collisions)
            {
                Labels[i] = MapState.Duplicate;
                shared[i] = false;
                targets[i] = null;
            }
            // Combined-only models have no independent wink. Never turn a wink into a full blink.
            combined = !Has(C.EyeBlinkLeft) && !Has(C.EyeBlinkRight) && eyes.Combined &&
                string.IsNullOrEmpty(profile.rules[(int)C.EyeBlinkLeft].key) &&
                string.IsNullOrEmpty(profile.rules[(int)C.EyeBlinkRight].key) &&
                eyes.BothShapes.All(s => !owners.ContainsKey((s.Renderer, s.Index)) && visible.Contains(s.Renderer));
            if (combined) shared[(int)C.EyeBlinkLeft] = shared[(int)C.EyeBlinkRight] = true;
            if (combined) Labels[(int)C.EyeBlinkLeft] = Labels[(int)C.EyeBlinkRight] = MapState.BothOnly;
            for (int s = 0; s < 2; s++)
            {
                if (!(s == 0 ? leftEye : rightEye)) continue;
                bool useBone = true;
                for (int i = (int)C.EyeLookDownLeft + s; i <= (int)C.EyeLookUpRight; i += 2)
                    if (Has((C)i) || !string.IsNullOrEmpty(profile.rules[i].key)) useBone = false;
                gaze[s] = useBone;
                if (useBone)
                    for (int i = (int)C.EyeLookDownLeft + s; i <= (int)C.EyeLookUpRight; i += 2)
                        Labels[i] = MapState.EyeBone;
            }
            Mapped = targets.Count(t => t != null);
            closeJaw = Has(C.JawOpen) && approximate[(int)C.JawOpen] && !Has(C.MouthClose) &&
                string.IsNullOrEmpty(profile.rules[(int)C.MouthClose].key) && !collisions.Contains((int)C.MouthClose);
            if (closeJaw) Labels[(int)C.MouthClose] = MapState.JawOnly;

            // Only link the matching pair of lids and shared iris on the same mesh.
            var left = targets[(int)C.EyeWideLeft]?[0];
            var right = targets[(int)C.EyeWideRight]?[0];
            if (left?.Name == "eye_open_left" && right?.Name == "eye_open_right" &&
                left.Renderer == right.Renderer && !eyes.Owns(IrisName))
            {
                var matches = names[Canon(IrisName)].Where(s => s.Renderer == left.Renderer).ToArray();
                var candidate = matches.Length == 1 ? matches[0] : null;
                if (candidate?.Name == IrisName && candidate.Initial < IrisMaxWeight &&
                    candidate.Target >= IrisMaxWeight && !owners.ContainsKey((candidate.Renderer, candidate.Index)))
                {
                    iris = candidate;
                    if (!profile.wideShapes.chosen)
                        foreach (var side in new[] { C.EyeWideLeft, C.EyeWideRight }) Labels[(int)side] = Labels[(int)side].And(" + " + IrisName);
                }
            }

            BindRebound(shapes, names, free, eyes, controller, owners.Keys, visible);
            Measure(C.MouthTiltLeft, C.MouthSmileRight);
            Measure(C.MouthTiltLeft, C.MouthFrownLeft);
            Measure(C.MouthTiltRight, C.MouthSmileLeft);
            Measure(C.MouthTiltRight, C.MouthFrownRight);
            Measure(C.MouthPucker, C.MouthFunnel);
            Measure(C.MouthPucker, C.JawOpen);
            Measure(C.MouthFunnel, C.JawOpen);
            Measure(C.EyeBlinkLeft, C.EyeSquintLeft);
            Measure(C.EyeBlinkRight, C.EyeSquintRight);
            Measure(C.BrowOuterUpLeft, C.BrowInnerUp);
            Measure(C.BrowOuterUpRight, C.BrowInnerUp);
            if (controller) MidLabel = MapState.Animator;
            else
            {
                BindVroid(shapes, owners, unsupported, visible);
                BindVowels(shapes, Named(C.JawOpen, out _), Named(C.MouthStretchLeft, out _).Length > 0, owners, unsupported, visible);
            }
        }

        // Project actual travel onto the target's displacement once per binding.
        // Only compensate strongly aligned motion on vertices used by the target.
        void Measure(C source, C target)
        {
            if (!Has(source) || !Has(target)) return;
            double dot = 0, xx = 0, yy = 0;
            foreach (var mesh in targets[(int)target].GroupBy(s => s.Renderer))
            {
                // What moves on this mesh, with all shapes that belong together.
                var x = Travel(targets[(int)source].Where(s => s.Renderer == mesh.Key));
                var y = Travel(mesh);
                if (x == null || y == null) continue;
                for (int k = 0; k < x.Length; k++)
                {
                    if (y[k].sqrMagnitude == 0) continue;
                    dot += Vector3.Dot(x[k], y[k]);
                    xx += x[k].sqrMagnitude;
                    yy += y[k].sqrMagnitude;
                }
            }
            if (dot > 0 && dot >= .8 * Math.Sqrt(xx * yy))
                overlaps.Add(((int)source, (int)target, (float)(dot / yy)));
        }

        static Vector3[] Travel(IEnumerable<Shape> shapes)
        {
            Vector3[] sum = null;
            foreach (var shape in shapes)
            {
                var mesh = shape.Renderer.sharedMesh;
                if (!mesh.isReadable || mesh.GetBlendShapeFrameCount(shape.Index) != 1) return null;
                float weight = mesh.GetBlendShapeFrameWeight(shape.Index, 0);
                if (!(weight > 0)) return null;
                var moves = new Vector3[mesh.vertexCount];
                mesh.GetBlendShapeFrameVertices(shape.Index, 0, moves, null, null);
                sum ??= new Vector3[moves.Length];
                for (int k = 0; k < moves.Length; k++) sum[k] += moves[k] * ((shape.Target - shape.Initial) / weight);
            }
            return sum;
        }

        public static bool Reserved(string name)
        {
            string key = Canon(name);
            return key == "optionpout" || key == "optionpoutleft" || key == "optionpoutright" ||
                key == "cheekpuff" || key == "cheekpuffleft" || key == "cheekpuffright";
        }

        public void ResetRebound() => leftBounce = rightBounce = default;

        internal void TickRebound(FaceMotion motion, float dt)
        {
            if (!Rebound.enabled || motion.State != FaceState.Live || dt >= .25f)
            {
                ResetRebound();
                return;
            }
            leftBounce.Tick(motion.Output[(int)C.EyeBlinkLeft], dt, Rebound.duration);
            rightBounce.Tick(motion.Output[(int)C.EyeBlinkRight], dt, Rebound.duration);
        }

        static float Pulse(float age, float peak, float end) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, peak, age)) *
            Mathf.SmoothStep(1, 0, Mathf.InverseLerp(peak, end, age));

        // "mid" is the E share of a spread mouth, used as far as "midTrust" allows.
        public void Apply(float[] v, float mid = 0, float midTrust = 0)
        {
            writes.Clear();
            if (combined)
                foreach (var shape in fallback.BothShapes)
                    writes[(shape.Renderer, shape.Index)] = Mathf.Lerp(shape.Initial, shape.Target,
                        Math.Min(v[(int)C.EyeBlinkLeft], v[(int)C.EyeBlinkRight]));
            Array.Copy(v, Applied, Applied.Length);
            if (closeJaw) Applied[(int)C.JawOpen] *= 1 - v[(int)C.MouthClose];
            foreach (var pair in overlaps)
                Applied[pair.target] = Mathf.Max(0, Applied[pair.target] - pair.coverage * Applied[pair.source]);
            for (int i = 1; i < FaceMotion.Angles; i++)
            {
                if (targets[i] == null) continue;
                float value = Applied[i];
                if (shared[i])
                {
                    // One corner smiles halfway, but one eye never closes both.
                    float other = Applied[LiveExpression.Partner(i)];
                    value = i == (int)C.EyeBlinkLeft || i == (int)C.EyeBlinkRight ? Math.Min(value, other) : (value + other) / 2;
                }
                foreach (var shape in targets[i])
                    writes[(shape.Renderer, shape.Index)] = Mathf.Lerp(shape.Initial, shape.Target, value);
            }
            if (mixedInputs != null) MixShapes(mid, midTrust);
            ApplyWide();
            ApplyRebound();
            foreach (var entry in writes)
                entry.Key.Item1.SetBlendShapeWeight(entry.Key.Item2, entry.Value);
        }
    }
}
