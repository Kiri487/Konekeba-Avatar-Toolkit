using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    public enum FacePart { Blink, Mouth, Brows, Gaze }

    // A drawn expression such as closed smiling eyes or a blush, switched on by hand. It lies on top of the resting
    // face and the tracked one, and changes neither.
    [Serializable]
    public sealed class Expression
    {
        public string id = "", name = "";
        // By shape name, so it still fits another model of the same character. A value of 0 also counts.
        public List<ShapeState> shapes = new List<ShapeState>();
        // Can be added to any other. Of those that cannot, only one is on at a time.
        public bool layer;
        // Parts of the face that no longer follow the performer meanwhile.
        public bool noBlink, noMouth, noBrows, noGaze;

        public bool Holds(FacePart part) => part == FacePart.Blink ? noBlink : part == FacePart.Mouth ? noMouth :
            part == FacePart.Brows ? noBrows : noGaze;

        // Switches it on and off, or holds it for as long as the key is down.
        public Hotkey key;
        public bool hold;
        // The face of the performer that switches it on, if one was recorded.
        public FaceSample sample = new FaceSample();

        internal bool Valid() => key.Valid() && sample?.Valid() == true && Wardrobe.ValidId(id) && Wardrobe.ValidName(name) && Wardrobe.ValidShapes(shapes);

        public Expression Copy()
        {
            var copy = (Expression)MemberwiseClone();
            copy.shapes = shapes.Select(s => new ShapeState { key = s.key, value = s.value }).ToList();
            copy.sample = sample.Copy();
            return copy;
        }

        // The look only. The name, the key and the recorded face stay.
        public void Take(Expression from)
        {
            shapes = from.Copy().shapes;
            layer = from.layer;
            (noBlink, noMouth, noBrows, noGaze) = (from.noBlink, from.noMouth, from.noBrows, from.noGaze);
        }
    }

    // Fades expressions in and out. Writes last in a frame, and takes its writes back before the next one.
    public sealed class ExpressionMixer
    {
        sealed class Entry
        {
            public Expression Expression;
            public bool On;
            public float Level;
            public float Share => Mathf.SmoothStep(0, 1, Level);
        }

        static readonly int[] Parts = Enumerable.Range(0, FaceMotion.Size).Select(i =>
        {
            var name = ((FaceChannel)i).ToString();
            return name.StartsWith("EyeLook") ? (int)FacePart.Gaze : name.StartsWith("Eye") ? (int)FacePart.Blink :
                name.StartsWith("Brow") ? (int)FacePart.Brows :
                name.StartsWith("Jaw") || name.StartsWith("Mouth") ? (int)FacePart.Mouth : -1;
        }).ToArray();

        // In the order they were switched on. Where two use the same shape, the later one decides.
        readonly List<Entry> entries = new List<Entry>();
        readonly HashSet<BodyShape> written = new HashSet<BodyShape>();
        readonly float[] free = { 1, 1, 1, 1 }, values = new float[FaceMotion.Size];

        public bool Active => entries.Count > 0 || written.Count > 0;
        public bool IsOn(Expression expression) => entries.Exists(e => e.Expression == expression && e.On);
        // Something decides about the eyes. A layer without the blink, like a blush, does not.
        internal bool HoldsFace => entries.Exists(e => !e.Expression.layer || e.Expression.noBlink);
        // How far a part still follows the performer.
        public float Free(FacePart part) => free[(int)part];

        public void Set(Expression expression, bool on)
        {
            var entry = entries.Find(e => e.Expression == expression);
            if (on == (entry?.On == true)) return;
            if (!on) { entry.On = false; return; }
            if (entry == null) entry = new Entry { Expression = expression };
            else entries.Remove(entry);
            entry.On = true;
            entries.Add(entry);
            if (!expression.layer) Exclude(expression);
        }

        internal void Exclude(Expression expression)
        {
            foreach (var other in entries.Where(e => e.Expression != expression && !e.Expression.layer)) other.On = false;
        }

        public void SetAllOff() { foreach (var entry in entries) entry.On = false; }

        public Expression[] On => entries.Where(e => e.On).Select(e => e.Expression).ToArray();

        // The same expressions on a model that was loaded again, without fading in.
        internal void Resume(IEnumerable<Expression> on)
        {
            foreach (var expression in on) entries.Add(new Entry { Expression = expression, On = true, Level = 1 });
        }

        // The model is gone, so there is nothing to write back.
        public void Forget()
        {
            entries.Clear();
            written.Clear();
            for (int i = 0; i < free.Length; i++) free[i] = 1;
        }

        public void Release()
        {
            foreach (var shape in written) BodyShapes.Force(shape, shape.Rest);
            written.Clear();
        }

        public void Tick(float seconds, float fade)
        {
            foreach (var entry in entries)
                entry.Level = Mathf.MoveTowards(entry.Level, entry.On ? 1 : 0, fade > 0 ? seconds / fade : 1);
            entries.RemoveAll(e => !e.On && e.Level == 0);
            // The shares of one that comes and one that goes add up to one, so a part stays held between them.
            for (int i = 0; i < free.Length; i++)
                free[i] = 1 - Mathf.Min(1, entries.Where(e => e.Expression.Holds((FacePart)i)).Sum(e => e.Share));
        }

        public float[] Filter(float[] tracked)
        {
            for (int i = 0; i < values.Length; i++) values[i] = Parts[i] < 0 ? tracked[i] : tracked[i] * free[Parts[i]];
            return values;
        }

        // How far the expressions close one eye, so half closed eyes at rest can give way.
        public float Closing(BodyShapes shapes, int side)
        {
            float most = 0;
            if (shapes != null)
                foreach (var entry in entries) most = Mathf.Max(most, shapes.Closing(entry.Expression.shapes, side) * entry.Share);
            return most;
        }

        public void Apply(BodyShapes shapes)
        {
            if (shapes == null || entries.Count == 0) return;
            var weights = new Dictionary<BodyShape, float>();
            foreach (var entry in entries)
                foreach (var state in entry.Expression.shapes)
                {
                    var shape = shapes.FindFace(state.key);
                    if (shape == null) continue;
                    if (!weights.TryGetValue(shape, out float now)) now = BodyShapes.Now(shape);
                    weights[shape] = Mathf.Lerp(now, Mathf.Clamp(state.value, 0, shape.Max), entry.Share);
                }
            foreach (var pair in weights)
            {
                BodyShapes.Force(pair.Key, pair.Value);
                written.Add(pair.Key);
            }
        }
    }
}
