using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    // One part of the face that follows the camera. Both sides of a face belong together until somebody separates them.
    public sealed class LiveExpression
    {
        public const float Most = 2;
        // The E among the vowels. Tracking has no channel of its own for it, only a share of a stretched mouth.
        public const C Mid = C.Count;
        public readonly C Left, Right;
        // Those that are changed most often come first.
        public readonly bool Common;
        // Chosen where speaking is set up, as the camera and the microphone both use them.
        public bool Vowel => Left == C.JawOpen || Left == C.MouthStretchLeft || Left == C.MouthPucker || Left == Mid || Left == C.MouthFunnel;
        readonly Regex likely, unlikely;
        public bool Sided => Left != Right;
        public C[] Channels => Sided ? new[] { Left, Right } : new[] { Left };
        // Without a side, for controls.
        public string Id => Left == Mid ? "MouthMid" : Sided ? Left.ToString().Substring(0, Left.ToString().Length - 4) : Left.ToString();

        LiveExpression(C channel, string likely = null, string unlikely = null)
        {
            Left = channel;
            Right = channel == Mid ? channel : (C)Partner((int)channel);
            Common = likely != null;
            string id = channel.ToString();
            likely ??= id.StartsWith("Eye") ? "eye|目|瞳" : id.StartsWith("Brow") ? "brow(?!n)|眉" :
                id.StartsWith("Cheek") ? "cheek|頬" : id.StartsWith("Nose") ? "nose|鼻" : "mouth|jaw|mth|lip|口";
            this.likely = new Regex(likely, RegexOptions.IgnoreCase);
            this.unlikely = unlikely == null ? null : new Regex(unlikely, RegexOptions.IgnoreCase);
        }

        public static readonly LiveExpression[] All = Build();

        static LiveExpression[] Build()
        {
            const string eyes = "eye|brow|brw|[目眉瞳]", mouth = "mouth|mth|jaw|lip|口";
            var list = new List<LiveExpression>
            {
                new LiveExpression(C.MouthSmileLeft, "smile|grin|happy|joy|fun|corner_?pull|笑|にこ|にっこり|にや|ω", eyes),
                new LiveExpression(C.MouthFrownLeft, "frown|sad|sorrow|mouth.*(down|angry)|mth.*(down|angry)|への字|悲", eyes),
                new LiveExpression(C.JawOpen, "open|jaw|mouth_?a$|mth_a$|v[._]aa|あ", eyes),
                new LiveExpression(C.MouthStretchLeft, "stretch|mouth.*wide|mouth_?i$|mth_i$|v[._]ih|い", eyes),
                new LiveExpression(C.MouthPucker, "pucker|pout|kiss|mouth_?u$|mth_u$|v[._]ou|う|すぼ", eyes),
                new LiveExpression(Mid, "mouth_?e$|mth_e$|v[._]e$|え", eyes),
                new LiveExpression(C.MouthFunnel, "funnel|mouth_?o$|mth_o$|v[._]oh|お", eyes),
                new LiveExpression(C.BrowInnerUp, "brow(?!n)|brw|眉|困"),
                new LiveExpression(C.BrowOuterUpLeft, "brow(?!n)|brw|眉"),
                new LiveExpression(C.BrowDownLeft, "brow(?!n)|brw|眉|怒"),
                new LiveExpression(C.EyeWideLeft, "wide|eye.*(open|big|surprise)|びっくり|見開", mouth + "|brow|brw|眉"),
                new LiveExpression(C.EyeSquintLeft, "squint|eye.*(joy|smile|half|narrow)|笑|じと|なごみ|細", mouth + "|brow|brw|眉")
            };
            for (int i = 1; i < FaceMotion.Angles; i++)
                if (FaceMotion.Active((C)i) && !list.Any(x => (int)x.Left == i || (int)x.Right == i)) list.Add(new LiveExpression((C)i));
            return list.ToArray();
        }

        // The same thing on the other side of the face. Moving the mouth to the left has none, as its opposite means something else.
        public static int Partner(int channel)
        {
            var c = (C)channel;
            return c == C.JawLeft || c == C.JawRight || c == C.MouthLeft || c == C.MouthRight || c == C.MouthTiltLeft || c == C.MouthTiltRight
                ? channel : FaceMotion.OtherSide(channel);
        }

        public bool Likely(string name) => likely.IsMatch(name) && unlikely?.IsMatch(name) != true;

        // An old upper limit counts as the amount, because nothing else shows it any more.
        public static float Amount(FaceRule rule) => rule.limit < 1 ? Mathf.Min(rule.gain, rule.limit) : rule.gain;

        public static void SetAmount(FaceRule rule, float value) => (rule.gain, rule.limit) = (Mathf.Clamp(value, 0, Most), 1);

        // Both sides grow and shrink together, and so does the difference between them.
        public static (float left, float right) Scale(float left, float right, float wanted)
        {
            float now = (left + right) / 2;
            return now <= 0 ? (wanted, wanted) : (Mathf.Min(Most, left * wanted / now), Mathf.Min(Most, right * wanted / now));
        }

        // What can be chosen: one shape for the part, or two that differ only in their side.
        public sealed class Choice
        {
            public Shape Left, Right;
            public string Name;
        }

        public static List<Choice> Choices(IEnumerable<Shape> shapes, bool pairs)
        {
            var list = new List<Choice>();
            var all = shapes.GroupBy(s => s.Key).Select(g => g.First()).ToList();
            foreach (var shape in all)
            {
                int side = pairs ? ShapeNames.Side(shape.Name) : -1;
                if (side < 0) { list.Add(new Choice { Left = shape, Right = shape, Name = shape.Name }); continue; }
                // Listed once. One side alone would leave half a face, so that takes the fine tuning.
                if (side == 1) continue;
                var bare = ShapeNames.Bare(shape.Name, out _);
                var other = all.Find(s => s.Renderer == shape.Renderer && ShapeNames.Side(s.Name) == 1 && ShapeNames.Bare(s.Name, out _) == bare);
                if (other != null) list.Add(new Choice { Left = shape, Right = other, Name = CommonName(shape.Name, other.Name) });
            }
            return list;
        }

        public static string CommonName(string a, string b)
        {
            if (a == b) return a;
            int start = 0, end = 0, most = Math.Min(a.Length, b.Length);
            while (start < most && a[start] == b[start]) start++;
            while (end < most - start && a[a.Length - 1 - end] == b[b.Length - 1 - end]) end++;
            // "Left" and "Right" both end in t.
            if (end > 0 && char.IsLetter(a[a.Length - end])) end = 0;
            var name = (a.Substring(0, start) + a.Substring(a.Length - end)).Trim('_', '.', '-', ' ');
            return name.Length == 0 ? a : name;
        }
    }

    public partial class AvatarPreview
    {
        Shape[] tried = Array.Empty<Shape>();
        readonly List<(Shape shape, float weight)> covered = new List<(Shape, float)>();

        // Shapes that are only being looked at. They lie on top of everything and leave no trace.
        public void TryShapes(params Shape[] shapes) => tried = shapes.Distinct().ToArray();

        // As far as it goes. Without a shape, nothing is looked at any more.
        public void TryShape(BodyShape shape) => tried = shape == null ? Array.Empty<Shape>() :
            shape.Targets.Concat(shape.Followers).Distinct().Where(t => t.skin)
                .Select(t => new Shape(t.skin, t.index, shape.Max)).ToArray();

        void UncoverShapes()
        {
            foreach (var (shape, weight) in covered)
                if (shape.Renderer) shape.Renderer.SetBlendShapeWeight(shape.Index, weight);
            covered.Clear();
        }

        void CoverShapes()
        {
            foreach (var shape in tried)
            {
                if (!shape.Renderer) continue;
                covered.Add((shape, shape.Renderer.GetBlendShapeWeight(shape.Index)));
                shape.Renderer.SetBlendShapeWeight(shape.Index, shape.Target);
            }
        }
    }
}
