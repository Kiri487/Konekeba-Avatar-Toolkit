using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Lid = Studio.Validation.ExpressionBinding.Shape;

namespace Studio.Validation
{
    // A face with half closed eyes and a blink both push the lids down, together far into the face.
    // Shapes that move the lids the way a blink does give way while the eyes close.
    public sealed partial class BodyShapes
    {
        // On a real face, half closed eyes agree with the blink by .9 and more and lower the lids by at least .15.
        // Slanted, round and drooping eyes stay below both limits and keep their form when closed.
        const float Agreement = .75f, Reach = .1f;

        sealed class Resting
        {
            public BodyShape Shape;
            // Whether it lowers the left and the right lid.
            public readonly bool[] Lowers = new bool[2];
            // Shapes for one side, which together equal this one. They keep the other eye as it is during a wink.
            public BodyShape[] Halves;
        }

        FaceMap faceMap;
        // Null until measured again.
        List<Resting> lids;
        readonly HashSet<BodyShape> yielding = new HashSet<BodyShape>();

        // How far each shape closes the left and the right eye. Measured once for a map.
        readonly Dictionary<BodyShape, float[]> closing = new Dictionary<BodyShape, float[]>();
        FaceMap closingMap;

        // Runs after tracking was written. Expressions may close the eyes as well.
        public void YieldToBlink(float leftClosed = 0, float rightClosed = 0)
        {
            if (faceMap != null) Yield(Mathf.Max(faceMap.Closed(0), leftClosed), Mathf.Max(faceMap.Closed(1), rightClosed));
        }

        internal void Yield(float leftClosed, float rightClosed)
        {
            if (faceMap == null) return;
            if (lids == null) MeasureLids();
            if (lids.Count == 0) return;
            float left = 1 - leftClosed, right = 1 - rightClosed;
            if (left == 1 && right == 1)
            {
                Restore();
                return;
            }
            var weights = new Dictionary<BodyShape, float>();
            void Give(BodyShape shape, float weight) =>
                weights[shape] = (weights.TryGetValue(shape, out float before) ? before : 0) + weight;
            foreach (var lid in lids)
            {
                float l = lid.Lowers[0] ? left : 1, r = lid.Lowers[1] ? right : 1, value = lid.Shape.Value;
                if (lid.Halves != null)
                {
                    float shared = Mathf.Min(l, r);
                    Give(lid.Shape, value * shared);
                    Give(lid.Halves[0], value * (l - shared));
                    Give(lid.Halves[1], value * (r - shared));
                }
                // Without halves, a wink can only meet both eyes in the middle.
                else Give(lid.Shape, value * (lid.Lowers[0] && lid.Lowers[1] ? (l + r) / 2 : Mathf.Min(l, r)));
            }
            foreach (var pair in weights)
            {
                // A half may also have a value of its own.
                float own = lids.Exists(l => l.Shape == pair.Key) ? 0 : pair.Key.Value;
                Write(pair.Key, Mathf.Min(own + pair.Value, pair.Key.Max));
                yielding.Add(pair.Key);
            }
        }

        void Restore()
        {
            foreach (var shape in yielding) Write(shape);
            yielding.Clear();
        }

        void MeasureLids()
        {
            Restore();
            lids = new List<Resting>();
            foreach (var shape in face.Where(s => s.Value > 0 && !s.Driven))
            {
                var lid = new Resting { Shape = shape };
                for (int side = 0; side < 2; side++) lid.Lowers[side] = faceMap.Lids(side).Any(l => Follows(shape, l));
                if (!lid.Lowers[0] && !lid.Lowers[1]) continue;
                if (lid.Lowers[0] && lid.Lowers[1]) lid.Halves = HalvesOf(shape);
                lids.Add(lid);
            }
        }

        // From 0 to 1, where 1 is as far as a blink.
        internal float Closing(IEnumerable<ShapeState> states, int side)
        {
            if (faceMap == null) return 0;
            if (closingMap != faceMap) closing.Clear();
            closingMap = faceMap;
            float most = 0;
            foreach (var state in states)
            {
                var shape = FindFace(state.key);
                if (shape == null || state.value <= 0 || shape.Max <= 0) continue;
                if (!closing.TryGetValue(shape, out var reach))
                    closing[shape] = reach = Enumerable.Range(0, 2).Select(i =>
                        faceMap.Lids(i).Select(l => ReachOf(shape, l)).DefaultIfEmpty(0).Max()).ToArray();
                most = Mathf.Max(most, reach[side] * Mathf.Min(1, state.value / shape.Max));
            }
            return Mathf.Clamp01(most);
        }

        // Whether a shape moves the lid the way the blink does, and far enough to matter.
        static bool Follows(BodyShape shape, Lid blink) => ReachOf(shape, blink) > 0;

        // How much of the blink it covers, or 0 when it does something else.
        static float ReachOf(BodyShape shape, Lid blink)
        {
            foreach (var (skin, index) in shape.Targets)
            {
                if (skin != blink.Renderer || !Moves(skin.sharedMesh, blink.Index, out var close) ||
                    !Moves(skin.sharedMesh, index, out var rest)) continue;
                float most = close.Max(v => v.sqrMagnitude);
                double dot = 0, closing = 0, resting = 0;
                for (int i = 0; i < close.Length; i++)
                {
                    // Only the lid itself counts, not the skin around it.
                    if (close[i].sqrMagnitude < .04f * most) continue;
                    dot += Vector3.Dot(close[i], rest[i]);
                    closing += close[i].sqrMagnitude;
                    resting += rest[i].sqrMagnitude;
                }
                if (dot > Reach * closing && dot > Agreement * System.Math.Sqrt(closing * resting)) return (float)(dot / closing);
            }
            return 0;
        }

        BodyShape[] HalvesOf(BodyShape shape)
        {
            var halves = Enumerable.Range(0, 2).Select(side => face.Find(s => s != shape && !s.Driven && s.Base == shape.Base &&
                s.Max == shape.Max && ShapeNames.Side(s.Name) == side)).ToArray();
            if (halves.Contains(null)) return null;
            foreach (var (skin, index) in shape.Targets)
            {
                int l = skin.sharedMesh.GetBlendShapeIndex(halves[0].Name), r = skin.sharedMesh.GetBlendShapeIndex(halves[1].Name);
                if (l < 0 || r < 0 || !Moves(skin.sharedMesh, index, out var whole) || !Moves(skin.sharedMesh, l, out var left) ||
                    !Moves(skin.sharedMesh, r, out var right)) return null;
                float most = whole.Max(v => v.sqrMagnitude);
                for (int i = 0; i < whole.Length; i++)
                    if ((whole[i] - left[i] - right[i]).sqrMagnitude > .0025f * most) return null;
            }
            return halves;
        }

        static bool Moves(Mesh mesh, int index, out Vector3[] moves)
        {
            moves = null;
            if (!mesh.isReadable || mesh.vertexCount == 0 || mesh.GetBlendShapeFrameCount(index) != 1) return false;
            moves = new Vector3[mesh.vertexCount];
            mesh.GetBlendShapeFrameVertices(index, 0, moves, null, null);
            return true;
        }
    }
}
