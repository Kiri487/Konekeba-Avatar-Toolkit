using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

namespace Studio.Validation
{
    // The worker owns MediaPipe and its native memory. Only the I/O thread waits on pipes.
    public sealed class LocalLandmarker : IFaceEngine, IInferenceTiming
    {
        readonly Process process;
        readonly BinaryWriter writer;
        readonly BinaryReader reader;
        readonly float[] pose = new float[16];

        readonly bool body, timed, hand;
        volatile bool timedOut;
        int disposed;
        // The last lines the worker wrote about an error.
        readonly Queue<string> notes = new Queue<string>();
        public float InferenceMs { get; private set; }

        public LocalLandmarker(string directory, bool body = false, bool hand = false)
        {
            if (hand && body) throw new ArgumentException();
            this.hand = hand;
            this.body = body;
            var start = new ProcessStartInfo(Path.Combine(directory, "StudioFace.exe"))
            {
                Arguments = hand ? "--hand" : body ? "--pose" : "--timed",
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            try { process = Process.Start(start); }
            catch (Exception ex) when (BlockedProgramException.Caused(ex)) { throw new BlockedProgramException(ex); }
            try
            {
                process.ErrorDataReceived += (_, e) => Note(e.Data);
                process.BeginErrorReadLine();
                writer = new BinaryWriter(process.StandardInput.BaseStream);
                reader = new BinaryReader(process.StandardOutput.BaseStream);
                // The first start on a computer waits for the virus scanner to read the large library.
                using var timeout = new Timer(TimeoutWorker, null, 30000, Timeout.Infinite);
                int version = reader.ReadInt32();
                timed = version != 0x41314604;
                if (hand ? version != 0x41344801 : body ? version != 0x41335001 : timed && version != 0x41314605)
                    throw new InvalidDataException("Worker version");
            }
            catch (Exception ex)
            {
                Explain();
                Kill(null);
                ClosePipes();
                if (timedOut) throw new TimeoutException("Worker startup", ex);
                // The program itself may run while its library is refused.
                lock (notes) if (BlockedProgramException.Caused(ex, notes)) throw new BlockedProgramException(ex);
                throw;
            }
        }

        void Note(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (notes)
            {
                if (notes.Count == 5) notes.Dequeue();
                notes.Enqueue(line);
            }
        }

        // The exception itself only says that a pipe broke.
        void Explain()
        {
            string code = "still running";
            try
            {
                if (process.WaitForExit(300))
                {
                    // Without a limit it also waits for the last lines about the error.
                    process.WaitForExit();
                    code = "exit code " + process.ExitCode;
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            lock (notes) Debug.LogWarning($"StudioFace {(hand ? "hand" : body ? "pose" : "face")}: " +
                (timedOut ? "no answer in time, " : "") + code + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""));
        }

        void TimeoutWorker(object state)
        {
            timedOut = true;
            Kill(state);
        }

        void Kill(object _)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public static bool DecodePose(float[] matrix, float[] values)
        {
            if (matrix == null || matrix.Length != 16) return false;
            foreach (float x in matrix) if (float.IsNaN(x) || float.IsInfinity(x)) return false;
            // Camera X points to the viewer's right. Avatar-local X points to the performer's right.
            var z = new Vector3(-matrix[8], matrix[9], matrix[10]);
            var y = new Vector3(-matrix[4], matrix[5], matrix[6]);
            if (z.sqrMagnitude < .1f || y.sqrMagnitude < .1f ||
                Mathf.Abs(Vector3.Dot(z.normalized, y.normalized)) > .1f) return false;
            var e = Quaternion.LookRotation(z, y).eulerAngles;
            for (int i = 0; i < 3; i++)
            {
                var a = Mathf.DeltaAngle(0, e[i]);
                if (Mathf.Abs(a) > 89) return false;
                values[FaceMotion.Angles + i] = a;
            }
            return true;
        }

        public bool Detect(byte[] rgb, int width, int height, long timeMs, float[] values)
        {
            using var timeout = new Timer(TimeoutWorker, null, 4000, Timeout.Infinite);
            try { return Exchange(rgb, width, height, timeMs, values); }
            catch (Exception ex)
            {
                Explain();
                if (timedOut) throw new TimeoutException("Worker inference", ex);
                throw;
            }
        }

        bool Exchange(byte[] rgb, int width, int height, long timeMs, float[] values)
        {
            writer.Write(width);
            writer.Write(height);
            writer.Write(timeMs);
            writer.Write(rgb);
            writer.Flush();
            if (reader.ReadInt64() != timeMs) throw new InvalidDataException();
            InferenceMs = timed ? reader.ReadSingle() : float.NaN;
            if (!reader.ReadBoolean()) return false;
            if (body || hand)
            {
                int count = hand ? HandDecoder.Size : PoseDecoder.Size;
                for (int i = 0; i < count; i++) values[i] = reader.ReadSingle();
                return true;
            }
            for (int i = 0; i < FaceMotion.Angles; i++) values[i] = reader.ReadSingle();
            for (int i = 0; i < pose.Length; i++) pose[i] = reader.ReadSingle();
            for (int i = FaceMotion.Size; i < FaceGeometry.SampleSize; i++)
            {
                float x = reader.ReadSingle();
                if (i < values.Length) values[i] = x;
            }
            return DecodePose(pose, values);
        }

        // We own the redirected streams once their BaseStreams have been acquired.
        void ClosePipes()
        {
            try
            {
                try { writer?.Dispose(); }
                catch (IOException) { } // The worker may have already closed its end.
                reader?.Dispose();
            }
            finally { process.Dispose(); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try
            {
                writer.Write(0);
                writer.Flush();
                if (!process.WaitForExit(700)) Kill(null);
            }
            catch (IOException) { Kill(null); }
            finally { ClosePipes(); }
        }
    }
}
