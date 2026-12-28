using System;
using System.IO.MemoryMappedFiles;
using UnityEngine;

// Shared source. Tools/OutputWindow/build.ps1 copies this file into the output window project.
namespace Studio.Validation
{
    // Camera framing for OBS. The mouse in the output window and the shots in the Editor both change it.
    // Pan is measured in half picture heights at zoom 1, so it carries over between models.
    [Serializable]
    public struct OutputView
    {
        public float yaw, pitch, zoom;
        public Vector3 pan;

        public static OutputView Default => new OutputView { zoom = 1 };
        public Quaternion Rotation => Quaternion.Euler(pitch, yaw, 0);

        public bool Valid()
        {
            float sum = yaw + pitch + zoom + pan.x + pan.y + pan.z;
            return !float.IsNaN(sum) && !float.IsInfinity(sum) && Mathf.Abs(yaw) <= 360 && Mathf.Abs(pitch) <= 85 &&
                zoom >= .1f && zoom <= 4 && pan.magnitude <= 20;
        }

        // Same directions and speed as the Game View. Delta is in pixels with Y up.
        public void Orbit(Vector2 delta)
        {
            yaw = (yaw + delta.x * .3f) % 360;
            pitch = Mathf.Clamp(pitch + delta.y * .3f, -85, 85);
        }

        public void Move(Vector2 delta, float pictureHeight)
        {
            float units = 2 * zoom / Mathf.Max(1, pictureHeight);
            pan = Vector3.ClampMagnitude(pan + Rotation * new Vector3(-delta.x, -delta.y, 0) * units, 20);
        }

        public void Scroll(float notches) => zoom = Mathf.Clamp(zoom * Mathf.Exp(-notches * .15f), .1f, 4);
    }

    // One small block of session-local shared memory. The latest change wins on both sides.
    // Nothing is sent over the network.
    public sealed class OutputViewLink : IDisposable
    {
        public const string Name = "Konekeba.OutputView.1";
        const int Size = 32;
        readonly MemoryMappedFile file;
        readonly MemoryMappedViewAccessor memory;
        int seen;

        OutputViewLink(MemoryMappedFile file)
        {
            this.file = file;
            memory = file.CreateViewAccessor(0, Size);
        }

        public static OutputViewLink Create(string name = Name) =>
            new OutputViewLink(MemoryMappedFile.CreateOrOpen(name, Size));

        // An odd sequence marks an unfinished write.
        public void Write(OutputView view)
        {
            int sequence = memory.ReadInt32(0) & ~1;
            memory.Write(0, sequence + 1);
            System.Threading.Thread.MemoryBarrier();
            float[] values = { view.yaw, view.pitch, view.zoom, view.pan.x, view.pan.y, view.pan.z };
            for (int i = 0; i < values.Length; i++) memory.Write(4 + i * 4, values[i]);
            System.Threading.Thread.MemoryBarrier();
            memory.Write(0, seen = sequence + 2);
        }

        // True only for a valid change made by the other side.
        public bool Poll(out OutputView view)
        {
            view = OutputView.Default;
            int before = memory.ReadInt32(0);
            if (before == seen || (before & 1) != 0) return false;
            System.Threading.Thread.MemoryBarrier();
            var next = new OutputView
            {
                yaw = memory.ReadSingle(4), pitch = memory.ReadSingle(8), zoom = memory.ReadSingle(12),
                pan = new Vector3(memory.ReadSingle(16), memory.ReadSingle(20), memory.ReadSingle(24))
            };
            System.Threading.Thread.MemoryBarrier();
            if (memory.ReadInt32(0) != before) return false;
            seen = before;
            if (!next.Valid()) return false;
            view = next;
            return true;
        }

        public void Dispose()
        {
            memory.Dispose();
            file.Dispose();
        }
    }
}
