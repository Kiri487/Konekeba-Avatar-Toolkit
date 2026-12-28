using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Studio.Validation
{
    // A movement for any humanoid body, as Unity describes one: the body as a whole, and how far each muscle is stretched.
    public sealed class MotionClip
    {
        public const float Rate = 30, MaxSeconds = 300;
        // Lengths are in heights of the hips. Wandering further than this takes the character out of the picture.
        const float Wandering = .35f;
        const int Magic = 0x334D5341, Body = 8;
        const int Head = 24;
        static int Stride => Body + HumanTrait.MuscleCount;

        readonly float[] data;
        // Of the body it was made with: half the width of the shoulders, the lengths of the arm, and the hand up to the
        // knuckles, which is 0 without fingers.
        public readonly Vector4 Arm;
        public int Frames => data.Length / Stride;
        public float Length => (Frames - 1) / Rate;

        MotionClip(float[] data, Vector4 arm)
        {
            for (int i = 0; i < 3; i++) if (!(arm[i] > .001f && arm[i] < 1000)) throw new InvalidDataException("Arm");
            if (!(arm.w >= 0 && arm.w < 1000)) throw new InvalidDataException("Arm");
            if (!Finite(data)) throw new InvalidDataException("Numbers");
            (this.data, Arm) = (data, arm);
        }

        // One pose per frame, and how high the lower foot is, from anywhere. The character starts out facing the front, however the file was made, and stays in its place.
        public static MotionClip Create(IReadOnlyList<HumanPose> poses, IReadOnlyList<float> feet, Vector4 arm)
        {
            if (poses.Count == 0 || feet.Count != poses.Count || poses.Count > MaxSeconds * Rate + 1) throw new InvalidDataException("Length");
            var start = poses[0].bodyRotation * Vector3.forward;
            var turn = Quaternion.AngleAxis(-90 * Mathf.Round(Mathf.Atan2(start.x, start.z) * Mathf.Rad2Deg / 90), Vector3.up);
            var places = new Vector3[poses.Count];
            for (int i = 0; i < places.Length; i++) places[i] = turn * poses[i].bodyPosition;
            Stay(places);
            // At some time it stands on the floor.
            float floor = float.PositiveInfinity;
            foreach (float foot in feet) floor = Mathf.Min(floor, foot);
            var data = new float[poses.Count * Stride];
            for (int i = 0; i < poses.Count; i++)
            {
                int at = i * Stride;
                var q = turn * poses[i].bodyRotation;
                (data[at], data[at + 1], data[at + 2]) = (places[i].x, places[i].y, places[i].z);
                (data[at + 3], data[at + 4], data[at + 5], data[at + 6]) = (q.x, q.y, q.z, q.w);
                data[at + 7] = feet[i] - floor;
                poses[i].muscles.CopyTo(data, at + Body);
            }
            return new MotionClip(data, arm);
        }

        // Takes the way out of a walk but keeps its sway. A step to the side and back stays as it is.
        static void Stay(Vector3[] places)
        {
            int last = places.Length - 1, half = Mathf.Min(last, Mathf.RoundToInt(Rate / 2));
            var way = new Vector3[places.Length];
            // Goes on past both ends as it came.
            Vector3 At(int i) => i < 0 ? 2 * places[0] - places[-i] : i > last ? 2 * places[last] - places[2 * last - i] : places[i];
            var low = Vector3.positiveInfinity;
            var high = Vector3.negativeInfinity;
            for (int i = 0; i <= last; i++)
            {
                for (int j = -half; j <= half; j++) way[i] += At(i + j);
                way[i] /= 2 * half + 1;
                way[i].y = 0;
                low = Vector3.Min(low, way[i]);
                high = Vector3.Max(high, way[i]);
            }
            if ((high - low).magnitude < Wandering) return;
            for (int i = 0; i <= last; i++) places[i] -= way[i];
        }

        // Returns how high the lower foot is above the floor.
        public float Sample(float seconds, ref HumanPose pose)
        {
            float at = Mathf.Clamp(seconds * Rate, 0, Frames - 1);
            int first = Mathf.Min((int)at, Frames - 1), a = first * Stride, b = Mathf.Min(first + 1, Frames - 1) * Stride;
            float share = at - first;
            float Mix(int i) => Mathf.Lerp(data[a + i], data[b + i], share);
            pose.bodyPosition = new Vector3(Mix(0), Mix(1), Mix(2));
            Quaternion Turn(int from) => new Quaternion(data[from + 3], data[from + 4], data[from + 5], data[from + 6]);
            pose.bodyRotation = Quaternion.Slerp(Turn(a), Turn(b), share).normalized;
            if (pose.muscles?.Length != Stride - Body) pose.muscles = new float[Stride - Body];
            for (int i = 0; i < pose.muscles.Length; i++)
            {
                // A twist that goes on past half a turn continues from the other side.
                bool across = Mathf.Abs(data[a + Body + i] - data[b + Body + i]) > 1.5f;
                pose.muscles[i] = across ? data[(share < .5f ? a : b) + Body + i] : Mix(Body + i);
            }
            return Mix(7);
        }

        static bool Finite(float[] numbers) => Array.TrueForAll(numbers, n => !float.IsNaN(n) && Mathf.Abs(n) < 1000);

        internal byte[] Write()
        {
            var bytes = new byte[Head + data.Length * 4];
            Buffer.BlockCopy(new[] { Magic, Stride }, 0, bytes, 0, 8);
            Buffer.BlockCopy(new[] { Arm.x, Arm.y, Arm.z, Arm.w }, 0, bytes, 8, 16);
            Buffer.BlockCopy(data, 0, bytes, Head, data.Length * 4);
            return bytes;
        }

        internal static MotionClip Read(string file)
        {
            long size = new FileInfo(file).Length - Head, frame = Stride * 4;
            if (size < frame || size % frame != 0 || size / frame > MaxSeconds * Rate + 1) throw new InvalidDataException();
            var bytes = File.ReadAllBytes(file);
            var head = new int[2];
            Buffer.BlockCopy(bytes, 0, head, 0, 8);
            if (head[0] != Magic || head[1] != Stride) throw new InvalidDataException();
            var data = new float[size / 4];
            var arm = new float[4];
            Buffer.BlockCopy(bytes, 8, arm, 0, 16);
            Buffer.BlockCopy(bytes, Head, data, 0, (int)size);
            return new MotionClip(data, new Vector4(arm[0], arm[1], arm[2], arm[3]));
        }
    }
}
