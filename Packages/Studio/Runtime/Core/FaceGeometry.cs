using System;

namespace Studio
{
    // Shared with the standalone worker (C# 5). Inputs use image pixels, Y down.
    public static class FaceGeometry
    {
        public const int Features = 6;
        public const int SampleSize = (int)FaceChannel.Count + Features;
        public struct Point
        {
            public float X, Y, Z;
            public Point(float x, float y, float z) { X = x; Y = y; Z = z; }
        }

        // Complementary values with a nominal midpoint of .5 allow calibration to account
        // for natural asymmetry. Two zeroes mean the estimate is unavailable.
        static void Pair(float[] values, FaceChannel left, float delta)
        {
            int i = (int)left;
            if (float.IsNaN(delta) || float.IsInfinity(delta))
            {
                values[i] = values[i + 1] = 0;
                return;
            }
            values[i] = Math.Max(0, Math.Min(1, .5f + delta));
            values[i + 1] = 1 - values[i];
        }

        public static void Estimate(Point leftEye, Point rightEye, Point leftLip, Point rightLip, float[] values)
        {

            float x = leftEye.X - rightEye.X, y = leftEye.Y - rightEye.Y;
            float plane = x * x + y * y;
            if (!(plane > 16 && x > 0))
            {
                Pair(values, FaceChannel.MouthTiltLeft, float.NaN);
                return;
            }
            // Height difference perpendicular to the eye line cancels camera roll.
            float tilt = (leftLip.Y - rightLip.Y) * x - (leftLip.X - rightLip.X) * y;
            Pair(values, FaceChannel.MouthTiltLeft, 3 * tilt / plane);
        }
    }
}
