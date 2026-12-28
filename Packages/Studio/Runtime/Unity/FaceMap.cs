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
        public readonly string[] Labels = new string[FaceMotion.Size];
        public readonly float[] Applied = new float[FaceMotion.Size];
        readonly List<(int source, int target, float coverage)> overlaps = new List<(int, int, float)>();
        readonly Shape[][] targets = new Shape[FaceMotion.Size][];
        readonly bool[] approximate = new bool[FaceMotion.Size];
        // Both sides of the face use the same shape.
        readonly bool[] shared = new bool[FaceMotion.Size];
        readonly bool[] gaze = new bool[2];
        readonly Dictionary<(SkinnedMeshRenderer, int), float> writes = new Dictionary<(SkinnedMeshRenderer, int), float>();
        readonly ExpressionBinding fallback;
        readonly bool combined, closeJaw;
        const string IrisName = "eye_small";
        const float IrisMaxWeight = 70f;
        readonly Shape iris;
        readonly Shape leftLift, rightLift, irisBig;
        Reopen leftBounce, rightBounce;

        readonly FaceProfile profile;
        EyeReboundSettings Rebound => profile.rebound;
        public bool HasLidRebound => leftLift != null || rightLift != null;
        public bool HasIrisRebound => irisBig != null;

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
        public bool Has(C c) => targets[(int)c]?.Length > 0 || vroidInputs?[(int)c] == true;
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
            return targets.Any(t => t?.Any(Same) == true) || Same(iris) || Same(irisBig) || Same(leftLift) || Same(rightLift) ||
                fallback.LeftShapes.Any(Same) || fallback.RightShapes.Any(Same) || fallback.BothShapes.Any(Same) ||
                vroid?.Values.Any(Same) == true;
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
            for (int i = 1; i < FaceMotion.Angles; i++)
            {
                var channel = (C)i;
                if (!FaceMotion.Active(channel)) continue;
                var key = profile.rules[i].key;
                bool blink = channel == C.EyeBlinkLeft || channel == C.EyeBlinkRight;
                if (key == Disabled) { Labels[i] = "Unmapped by user"; continue; }
                if (controller && (!blink || !string.IsNullOrEmpty(key)))
                {
                    Labels[i] = "Blocked by Animator";
                    continue;
                }
                Shape[] match;
                if (!string.IsNullOrEmpty(key))
                    match = shapes.Where(s => s.Key == key && !Reserved(s.Name)).ToArray();
                else if (blink)
                    match = channel == C.EyeBlinkLeft ? eyes.LeftShapes : eyes.RightShapes;
                else
                {
                    match = Named(channel, out approximate[i]);
                    // Some models smile with both corners at once.
                    if (match.Length == 0 && (channel == C.MouthSmileLeft || channel == C.MouthSmileRight) &&
                        Named((C)LiveExpression.Partner(i), out _).Length == 0) match = names[Canon("mouthSmile")].ToArray();
                }
                if (match.Length == 0)
                {
                    if (string.IsNullOrEmpty(key)) unsupported.Add(channel);
                    Labels[i] = string.IsNullOrEmpty(key) ? "Unsupported" : "Missing mapping";
                    continue;
                }
                if (match.Length > 1 && (!blink || !string.IsNullOrEmpty(key)))
                {
                    Labels[i] = "Ambiguous - map manually";
                    continue;
                }
                if (match.Any(s => !visible.Contains(s.Renderer) ||
                    !(s.Target > 0) || s.Initial == s.Target))
                {
                    Labels[i] = "Inactive or no travel";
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
                Labels[i] = (approximate[i] ? "Approx. " : "") + match[0].Name;
            }
            foreach (int i in collisions)
            {
                Labels[i] = "Duplicate - blocked";
                shared[i] = false;
                targets[i] = null;
            }
            // Combined-only models have no independent wink. Never turn a wink into a full blink.
            combined = !Has(C.EyeBlinkLeft) && !Has(C.EyeBlinkRight) && eyes.Combined &&
                string.IsNullOrEmpty(profile.rules[(int)C.EyeBlinkLeft].key) &&
                string.IsNullOrEmpty(profile.rules[(int)C.EyeBlinkRight].key) &&
                eyes.BothShapes.All(s => !owners.ContainsKey((s.Renderer, s.Index)) && visible.Contains(s.Renderer));
            if (combined) shared[(int)C.EyeBlinkLeft] = shared[(int)C.EyeBlinkRight] = true;
            if (combined) Labels[(int)C.EyeBlinkLeft] = Labels[(int)C.EyeBlinkRight] = "Both only";
            for (int s = 0; s < 2; s++)
            {
                if (!(s == 0 ? leftEye : rightEye)) continue;
                bool useBone = true;
                for (int i = (int)C.EyeLookDownLeft + s; i <= (int)C.EyeLookUpRight; i += 2)
                    if (Has((C)i) || !string.IsNullOrEmpty(profile.rules[i].key)) useBone = false;
                gaze[s] = useBone;
                if (useBone)
                    for (int i = (int)C.EyeLookDownLeft + s; i <= (int)C.EyeLookUpRight; i += 2)
                        Labels[i] = "Eye bone";
            }
            Mapped = targets.Count(t => t != null);
            closeJaw = Has(C.JawOpen) && approximate[(int)C.JawOpen] && !Has(C.MouthClose) &&
                string.IsNullOrEmpty(profile.rules[(int)C.MouthClose].key) && !collisions.Contains((int)C.MouthClose);
            if (closeJaw) Labels[(int)C.MouthClose] = "Visual jaw attenuation";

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
                    Shape FreeShape(string name)
                    {
                        if (eyes.Owns(name)) return null;
                        var group = names[Canon(name)].Where(s => s.Renderer == iris.Renderer).ToArray();
                        if (group.Length != 1) return null;
                        var shape = group[0];
                        return shape.Name == name && shape.Target > shape.Initial &&
                            !owners.ContainsKey((shape.Renderer, shape.Index)) ? shape : null;
                    }
                    if (Has(C.EyeBlinkLeft)) leftLift = FreeShape("eye_open2_left");
                    if (Has(C.EyeBlinkRight)) rightLift = FreeShape("eye_open2_right");
                    if (leftLift != null && rightLift != null) irisBig = FreeShape("eye_big");
                    Labels[(int)C.EyeWideLeft] += " + " + IrisName;
                    Labels[(int)C.EyeWideRight] += " + " + IrisName;
                }
            }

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
            if (!controller) BindVroid(shapes, owners, unsupported, visible);
        }

        // Project actual travel onto the target's displacement once per binding.
        // Only compensate strongly aligned motion on vertices used by the target.
        void Measure(C source, C target)
        {
            if (!Has(source) || !Has(target)) return;
            var from = targets[(int)source];
            var to = targets[(int)target];
            if (from.Length != 1 || to.Length != 1 || from[0].Renderer != to[0].Renderer) return;
            Shape a = from[0], b = to[0];
            var mesh = a.Renderer.sharedMesh;
            if (!mesh.isReadable || mesh.GetBlendShapeFrameCount(a.Index) != 1 ||
                mesh.GetBlendShapeFrameCount(b.Index) != 1) return;
            float weightA = mesh.GetBlendShapeFrameWeight(a.Index, 0);
            float weightB = mesh.GetBlendShapeFrameWeight(b.Index, 0);
            if (!(weightA > 0 && weightB > 0)) return;
            var x = new Vector3[mesh.vertexCount];
            var y = new Vector3[mesh.vertexCount];
            mesh.GetBlendShapeFrameVertices(a.Index, 0, x, null, null);
            mesh.GetBlendShapeFrameVertices(b.Index, 0, y, null, null);
            double dot = 0, xx = 0, yy = 0;
            float scaleA = (a.Target - a.Initial) / weightA;
            float scaleB = (b.Target - b.Initial) / weightB;
            for (int k = 0; k < x.Length; k++)
            {
                if (y[k].sqrMagnitude == 0) continue;
                var u = x[k] * scaleA;
                var v = y[k] * scaleB;
                dot += Vector3.Dot(u, v);
                xx += u.sqrMagnitude;
                yy += v.sqrMagnitude;
            }
            if (dot > 0 && dot >= .8 * Math.Sqrt(xx * yy))
                overlaps.Add(((int)source, (int)target, (float)(dot / yy)));
        }

        public static bool Reserved(string name)
        {
            string key = Canon(name);
            return key == "optionpout" || key == "optionpoutleft" || key == "optionpoutright" ||
                key == "cheekpuff" || key == "cheekpuffleft" || key == "cheekpuffright";
        }

        static string Canon(string name) => name.Replace("_", "").Replace(".", "").Replace("-", "").ToLowerInvariant();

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

        void Lift(Shape shape, float age, float wide)
        {
            if (shape == null) return;
            age *= .33f / Rebound.duration;
            float lift = Rebound.lid * .01f * (Pulse(age, .05f, .135f) +
                (25f / 68f) * Rebound.second * .01f * Pulse(age - .135f, .065f, .165f));
            writes[(shape.Renderer, shape.Index)] = Mathf.Lerp(shape.Initial, shape.Target, lift * (1 - wide));
        }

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
            if (iris != null)
            {
                float wide = (Applied[(int)C.EyeWideLeft] + Applied[(int)C.EyeWideRight]) * .5f;
                float midpoint = Mathf.Max(iris.Initial, 40f);
                writes[(iris.Renderer, iris.Index)] = wide <= .5f
                    ? Mathf.Lerp(iris.Initial, midpoint, Mathf.InverseLerp(.3f, .5f, wide))
                    : Mathf.Lerp(midpoint, IrisMaxWeight, Mathf.InverseLerp(.5f, 1f, wide));
                Lift(leftLift, leftBounce.Age, Applied[(int)C.EyeWideLeft]);
                Lift(rightLift, rightBounce.Age, Applied[(int)C.EyeWideRight]);
                if (irisBig != null)
                {
                    // Shared iris only follows a paired reopen. Leave the wide-eye curve untouched.
                    float age = Mathf.Min(leftBounce.Age, rightBounce.Age) * .33f / Rebound.duration;
                    if (Mathf.Abs(leftBounce.Age - rightBounce.Age) > .075f) age = 0;
                    // Cross neutral between peaks. eye_small has much more travel than eye_big.
                    float bounce = age < .08f ? Mathf.SmoothStep(0, .8f, Mathf.InverseLerp(.015f, .08f, age))
                        : age < .155f ? Mathf.SmoothStep(.8f, -.4f, Mathf.InverseLerp(.08f, .155f, age))
                        : age < .235f ? Mathf.SmoothStep(-.4f, .32f, Mathf.InverseLerp(.155f, .235f, age))
                        : Mathf.SmoothStep(.32f, 0, Mathf.InverseLerp(.235f, .33f, age));
                    float strength = 1 - Mathf.InverseLerp(.15f, .3f, wide);
                    float expansion = Mathf.Max(0, bounce) / .8f * Rebound.expansion * .01f * strength;
                    if (age > .155f) expansion *= Rebound.second * .01f;
                    writes[(irisBig.Renderer, irisBig.Index)] = Mathf.Lerp(irisBig.Initial, irisBig.Target, expansion);
                    if (bounce < 0)
                        writes[(iris.Renderer, iris.Index)] += Mathf.Min(IrisMaxWeight - iris.Initial,
                            -bounce / .4f * Rebound.compression * strength);
                }
            }
            if (vroidInputs != null) MixVroid(mid, midTrust);
            foreach (var entry in writes)
                entry.Key.Item1.SetBlendShapeWeight(entry.Key.Item2, entry.Value);
        }
    }
}
