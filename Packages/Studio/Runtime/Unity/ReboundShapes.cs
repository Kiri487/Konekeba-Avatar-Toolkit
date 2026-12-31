using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using C = Studio.FaceChannel;
using Shape = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    // Which shapes the jelly eyes and the iris of wide-open eyes are made of. Names that are known are used until somebody chooses.
    public sealed partial class FaceMap
    {
        // Left and right are the same for a shape that moves both eyes.
        public sealed class Rebounder
        {
            public Shape Left, Right;
            public ReboundShape Setting;
        }

        readonly List<Rebounder>[] rebounders = { new List<Rebounder>(), new List<Rebounder>(), new List<Rebounder>(), new List<Rebounder>() };
        public IReadOnlyList<Rebounder> Rebounders(ReboundPart part) => rebounders[(int)part];

        void BindRebound(Shape[] shapes, ILookup<string, Shape> names, ILookup<string, Shape> free, ExpressionBinding eyes, bool controller,
            ICollection<(SkinnedMeshRenderer, int)> taken, ICollection<Renderer> visible)
        {
            if (controller) return;
            Shape Free(string name)
            {
                if (eyes.Owns(name)) return null;
                var group = names[Canon(name)].Where(s => s.Renderer == iris.Renderer).ToArray();
                return group.Length == 1 && group[0].Name == name && group[0].Target > group[0].Initial &&
                    !taken.Contains((group[0].Renderer, group[0].Index)) ? group[0] : null;
            }
            void Known(ReboundPart part, Shape left, Shape right)
            {
                if (left != null && right != null)
                    rebounders[(int)part].Add(new Rebounder { Left = left, Right = right, Setting = new ReboundShape { left = left.Key, right = right.Key } });
            }
            // Names that say what they do to the iris. One for both eyes or one for each, on every mesh that has them.
            (Shape left, Shape right)[] Iris(string[] known)
            {
                foreach (var name in known)
                    foreach (var (left, right) in new[] { (name + "Left", name + "Right"), (name, name) })
                    {
                        Shape[] a = free[ShapeNames.Sided(left)].ToArray(), b = free[ShapeNames.Sided(right)].ToArray();
                        if (a.Length > 0 && b.Length > 0 && ExpressionBinding.OnePerMesh(a) && ExpressionBinding.OnePerMesh(b))
                            return a.Join(b, s => s.Renderer, s => s.Renderer, (l, r) => (l, r)).Take(ReboundShapes.MaxShapes).ToArray();
                    }
                return Array.Empty<(Shape, Shape)>();
            }
            var small = Iris(SmallIris);
            var large = Iris(LargeIris);
            var wide = targets[(int)C.EyeWideLeft];
            foreach (ReboundPart part in Enum.GetValues(typeof(ReboundPart)))
            {
                var own = profile.ShapesOf(part);
                if (own.chosen)
                {
                    Shape Find(string key) => shapes.FirstOrDefault(s => s.Key == key && visible.Contains(s.Renderer) && s.Target > s.Initial);
                    foreach (var setting in own.shapes)
                        if (Find(setting.left) is Shape left && Find(setting.right) is Shape right)
                            rebounders[(int)part].Add(new Rebounder { Left = left, Right = right, Setting = setting });
                }
                else if (part == ReboundPart.Wide)
                {
                    Known(part, iris, iris);
                    if (iris == null && wide != null && targets[(int)C.EyeWideRight] != null && wide[0].Name != Surprised)
                        foreach (var (left, right) in small) Known(part, left, right);
                    foreach (var known in rebounders[(int)part]) known.Setting.amount = profile.wideIrisAmount;
                }
                // Only on models made this way. A shape that is used here can no longer be set for the face at rest.
                else if (!Has(C.EyeBlinkLeft) || !Has(C.EyeBlinkRight)) continue;
                else if (iris == null)
                {
                    // An iris that only grows or only shrinks is no bounce.
                    if (part == ReboundPart.Lids || small.Length == 0 || large.Length == 0) continue;
                    foreach (var (left, right) in part == ReboundPart.Bigger ? large : small) Known(part, left, right);
                }
                else if (part == ReboundPart.Lids) Known(part, Free("eye_open2_left"), Free("eye_open2_right"));
                else if (Free("eye_open2_left") != null && Free("eye_open2_right") != null && Free("eye_big") is Shape big)
                    Known(part, part == ReboundPart.Bigger ? big : iris, part == ReboundPart.Bigger ? big : iris);
            }
            irises.UnionWith(rebounders.SelectMany(r => r).SelectMany(x => new[] { x.Left, x.Right }).Where(s => ShrinksIris(s.Name)));
        }

        // Known when the map is made, as names are too slow for every frame.
        readonly HashSet<Shape> irises = new HashSet<Shape>();

        // On top of what the face already does, and never further than the shape goes.
        void Push(Shape shape, float part)
        {
            var slot = (shape.Renderer, shape.Index);
            float now = writes.TryGetValue(slot, out float value) ? value : shape.Initial;
            writes[slot] = Mathf.Min(Mathf.Max(now, Most(shape)), now + (shape.Target - shape.Initial) * part);
        }

        // An iris disappears when it goes all the way.
        float Most(Shape shape) => irises.Contains(shape) ? Mathf.Min(IrisMaxWeight, shape.Target) : shape.Target;

        // Any other shape may do the same, so it starts lower.
        public static float FirstAmount(ReboundPart part, Shape shape) => part == ReboundPart.Wide && !ShrinksIris(shape.Name) ? IrisMaxWeight / 100 : 1;

        // Slowly at first, so that a small widening leaves the iris alone.
        void ApplyWide()
        {
            float left = Applied[(int)C.EyeWideLeft], right = Applied[(int)C.EyeWideRight];
            foreach (var x in rebounders[(int)ReboundPart.Wide])
            {
                float amount = !profile.wideIris ? 0 : profile.wideShapes.chosen ? x.Setting.amount : profile.wideIrisAmount;
                if (x.Left == x.Right) { Shrink(x.Left, (left + right) * .5f, amount); continue; }
                Shrink(x.Left, left, amount);
                Shrink(x.Right, right, amount);
            }

            void Shrink(Shape shape, float wide, float amount)
            {
                float most = Mathf.Max(shape.Initial, Most(shape)), middle = Mathf.Max(shape.Initial, most * 4 / 7);
                float weight = wide <= .5f ? Mathf.Lerp(shape.Initial, middle, Mathf.InverseLerp(.3f, .5f, wide))
                    : Mathf.Lerp(middle, most, Mathf.InverseLerp(.5f, 1, wide));
                Push(shape, (weight - shape.Initial) * amount / (shape.Target - shape.Initial));
            }
        }

        void ApplyRebound()
        {
            float wideLeft = Applied[(int)C.EyeWideLeft], wideRight = Applied[(int)C.EyeWideRight], wide = (wideLeft + wideRight) * .5f;
            // What both eyes share only follows a paired reopen.
            float both = Mathf.Abs(leftBounce.Age - rightBounce.Age) > .075f ? 0 : Mathf.Min(leftBounce.Age, rightBounce.Age);
            foreach (var lid in rebounders[(int)ReboundPart.Lids])
            {
                if (lid.Left == lid.Right) { Push(lid.Left, Lift(both, wide) * lid.Setting.amount); continue; }
                Push(lid.Left, Lift(leftBounce.Age, wideLeft) * lid.Setting.amount);
                Push(lid.Right, Lift(rightBounce.Age, wideRight) * lid.Setting.amount);
            }

            float age = both * .33f / Rebound.duration;
            // Cross neutral between peaks. eye_small has much more travel than eye_big.
            float bounce = age < .08f ? Mathf.SmoothStep(0, .8f, Mathf.InverseLerp(.015f, .08f, age))
                : age < .155f ? Mathf.SmoothStep(.8f, -.4f, Mathf.InverseLerp(.08f, .155f, age))
                : age < .235f ? Mathf.SmoothStep(-.4f, .32f, Mathf.InverseLerp(.155f, .235f, age))
                : Mathf.SmoothStep(.32f, 0, Mathf.InverseLerp(.235f, .33f, age));
            float strength = 1 - Mathf.InverseLerp(.15f, .3f, wide);
            float growth = Mathf.Max(0, bounce) / .8f * Rebound.expansion * .01f * strength;
            if (age > .155f) growth *= Rebound.second * .01f;
            Both(ReboundPart.Bigger, growth);
            Both(ReboundPart.Smaller, Mathf.Max(0, -bounce) / .4f * Rebound.compression * .01f * strength);

            void Both(ReboundPart part, float value)
            {
                foreach (var shape in rebounders[(int)part])
                {
                    Push(shape.Left, value * shape.Setting.amount);
                    if (shape.Right != shape.Left) Push(shape.Right, value * shape.Setting.amount);
                }
            }
        }

        float Lift(float age, float wide)
        {
            age *= .33f / Rebound.duration;
            return Rebound.lid * .01f * (Pulse(age, .05f, .135f) +
                (25f / 68f) * Rebound.second * .01f * Pulse(age - .135f, .065f, .165f)) * (1 - wide);
        }
    }

    public sealed partial class FaceSession
    {
        // Without a list, the known names are used again. An empty one switches the part off.
        public void SetRebound(ReboundPart part, IEnumerable<ReboundShape> shapes)
        {
            var own = Motion.Profile.ShapesOf(part);
            own.chosen = shapes != null;
            own.shapes = shapes?.Take(ReboundShapes.MaxShapes).ToArray() ?? Array.Empty<ReboundShape>();
            Rig.Bind(Motion.Profile);
        }
    }
}
