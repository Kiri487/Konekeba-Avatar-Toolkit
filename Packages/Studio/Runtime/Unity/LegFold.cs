using UnityEngine;

namespace Studio.Validation
{
    // Flesh and clothes around the bones near the knee, in lengths of the whole leg.
    public struct LegSize
    {
        public float Front, Back, Inner, Shin;
        public static LegSize Usual => new LegSize { Front = .09f, Back = .09f, Inner = .08f, Shin = .07f };
    }

    // The legs of someone who sits, seen from the body. Knees that meet and legs that cross need the size of the model,
    // so they are worked out once for each.
    internal sealed class LegFold
    {
        // Soft legs give way a little where they lie on each other.
        const float Pressed = .8f;
        public struct Way
        {
            public Vector3 Thigh, Shin;
            public static Way Lerp(Way a, Way b, float t) => new Way { Thigh = Vector3.Slerp(a.Thigh, b.Thigh, t), Shin = Vector3.Slerp(a.Shin, b.Shin, t) };
        }

        readonly Way[] together = new Way[2], crossed = new Way[2];

        // Sides are 0, left, and 1, right.
        public LegFold(Vector3[] hips, float[] thighs, float[] shins, LegSize size)
        {
            var knees = new Vector3[2];
            for (int i = 0; i < 2; i++)
            {
                float side = i * 2 - 1, whole = thighs[i] + shins[i];
                // The knees touch, and the feet stay about as far apart as in standing.
                float knee = side * size.Inner * whole * .95f;
                together[i].Thigh = Level(knee - hips[i].x, thighs[i], 25);
                float apart = Mathf.Clamp((hips[i].x * side + .05f * whole - knee * side) / shins[i], 0, .4f);
                together[i].Shin = new Vector3(side * apart, -1, 0).normalized;
            }

            // The left leg stands in the middle.
            float leg = thighs[0] + shins[0];
            crossed[0] = new Way { Thigh = Level(-hips[0].x, thighs[0], 25), Shin = Vector3.down };
            knees[0] = hips[0] + crossed[0].Thigh * thighs[0];
            var ankle = knees[0] + crossed[0].Shin * shins[0];
            // The right thigh lies over it, as high as both are thick, with the knee past the other one.
            var level = Level(knees[0].x - (size.Inner + size.Shin) * .6f * leg - hips[1].x, thighs[1], 40);
            float yaw = Mathf.Atan2(level.x, level.z) * Mathf.Rad2Deg, rise = 0;
            for (; rise < 32; rise++)
            {
                crossed[1].Thigh = Quaternion.Euler(-rise, yaw, 0) * Vector3.forward;
                knees[1] = hips[1] + crossed[1].Thigh * thighs[1];
                if (Apart(Vector3.Lerp(hips[1], knees[1], .5f), knees[1], hips[0], knees[0]) >= (size.Front + size.Back) * leg * Pressed) break;
            }
            // The shin hangs down on the other side, as far out as the calves need.
            for (float lean = 6; lean < 32; lean++)
            {
                crossed[1].Shin = Quaternion.Euler(-lean * .6f, 0, -lean) * Vector3.down;
                var foot = knees[1] + crossed[1].Shin * shins[1];
                if (Apart(Vector3.Lerp(knees[1], foot, .3f), foot, knees[0], ankle) >= 2 * size.Shin * leg * Pressed) break;
            }
        }

        public Way At(int side, StancePose.Seat seat)
        {
            // As on a chair of the right height: level thighs, upright shins.
            var way = new Way { Thigh = Quaternion.Euler(2, (side * 2 - 1) * seat.Open, 0) * Vector3.forward, Shin = Vector3.down };
            way = Way.Lerp(way, together[side], seat.Together);
            return Way.Lerp(way, crossed[side], seat.Crossed);
        }

        static Vector3 Level(float across, float length, float most) =>
            Quaternion.Euler(2, Mathf.Clamp(Mathf.Asin(Mathf.Clamp(across / length, -1, 1)) * Mathf.Rad2Deg, -most, most), 0) * Vector3.forward;

        // The smallest distance between two lines, close enough for flesh.
        static float Apart(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            float least = float.MaxValue;
            for (int i = 0; i <= 12; i++)
            {
                var p = Vector3.Lerp(a, b, i / 12f);
                var line = d - c;
                float along = Mathf.Clamp01(Vector3.Dot(p - c, line) / line.sqrMagnitude);
                least = Mathf.Min(least, Vector3.Distance(p, c + line * along));
            }
            return least;
        }
    }
}
