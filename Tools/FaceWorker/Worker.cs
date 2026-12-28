// Windows x64 console process. Only anonymous standard pipes, no device access.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Studio;

internal static class Worker
{
    const string Library = "libmediapipe.dll";
    [StructLayout(LayoutKind.Sequential)]
    struct BaseOptions
    {
        public IntPtr Data;
        public uint Size;
        public IntPtr Path;
        public int Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Options
    {
        public BaseOptions Model;
        public int Mode, Faces;
        public float Detection, Presence, Tracking;
        public byte Shapes, Pose;
        public IntPtr Callback;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ListView { public IntPtr Data; public uint Count; }
    [StructLayout(LayoutKind.Sequential)]
    struct Result { public ListView Landmarks, Shapes, Poses; }
    [StructLayout(LayoutKind.Sequential)]
    struct Category { public int Index; public float Score; public IntPtr Name, Display; }
    [StructLayout(LayoutKind.Sequential)]
    struct Matrix { public uint Rows, Columns; public IntPtr Data; }
    // NormalizedLandmarkC in the pinned 0.10.32 x64 ABI.
    [StructLayout(LayoutKind.Sequential)]
    struct Landmark
    {
        public float X, Y, Z;
        public byte HasVisibility;
        public float Visibility;
        public byte HasPresence;
        public float Presence;
        public IntPtr Name;
    }

    static FaceGeometry.Point Point(IntPtr data, int index, int width, int height)
    {
        var p = (Landmark)Marshal.PtrToStructure(data + index * Marshal.SizeOf(typeof(Landmark)), typeof(Landmark));
        return new FaceGeometry.Point(p.X * width, p.Y * height, p.Z * width);
    }

    [DllImport(Library)] static extern int MpFaceLandmarkerCreate(ref Options options, out IntPtr task, out IntPtr error);
    [DllImport(Library)] static extern int MpImageCreateFromUint8Data(int type, int width, int height,
        byte[] pixels, int length, out IntPtr image, out IntPtr error);
    [DllImport(Library)] static extern int MpFaceLandmarkerDetectForVideo(IntPtr task, IntPtr image,
        IntPtr processing, long timeMs, out Result result, out IntPtr error);
    [DllImport(Library)] static extern void MpFaceLandmarkerCloseResult(ref Result result);
    [DllImport(Library)] static extern void MpImageFree(IntPtr image);
    [DllImport(Library)] static extern int MpFaceLandmarkerClose(IntPtr task, out IntPtr error);
    [DllImport(Library)] static extern void MpErrorFree(IntPtr error);

    static void Check(int code, IntPtr error)
    {
        if (error != IntPtr.Zero) MpErrorFree(error);
        if (code != 0) throw new InvalidOperationException("MediaPipe status " + code);
    }

    static readonly Dictionary<string, int> Ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    static bool ReadFace(Result result, float[] values, int width, int height)
    {
        if (result.Landmarks.Count != 1 || result.Shapes.Count != 1 || result.Poses.Count != 1) return false;
        var list = (ListView)Marshal.PtrToStructure(result.Shapes.Data, typeof(ListView));
        var pose = (Matrix)Marshal.PtrToStructure(result.Poses.Data, typeof(Matrix));
        if (pose.Rows != 4 || pose.Columns != 4 || list.Count != 52) throw new InvalidDataException();
        for (int i = 0; i < 52; i++) values[i] = float.NaN;
        for (int i = 0; i < list.Count; i++)
        {
            var c = (Category)Marshal.PtrToStructure(list.Data + i * Marshal.SizeOf(typeof(Category)), typeof(Category));
            int id;
            if (Ids.TryGetValue(Marshal.PtrToStringAnsi(c.Name), out id)) values[id] = c.Score;
        }
        values[0] = values[(int)FaceChannel.CheekPuff] = 0;
        for (int i = 1; i < 52; i++)
            if (!(values[i] >= 0 && values[i] <= 1)) throw new InvalidDataException();
        var points = (ListView)Marshal.PtrToStructure(result.Landmarks.Data, typeof(ListView));
        if (points.Data == IntPtr.Zero || points.Count < 468) return false;
        // Unmirrored camera. The performer's left appears on the viewer's right.
        var leftEye = Point(points.Data, 263, width, height);
        var rightEye = Point(points.Data, 33, width, height);
        FaceGeometry.Estimate(leftEye, rightEye, Point(points.Data, 291, width, height),
            Point(points.Data, 61, width, height), values);
        Marshal.Copy(pose.Data, values, (int)FaceChannel.Pitch, 16); // column-major
        // v4 reserved side and feature slots stay zero.
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PoseOptions
    {
        public BaseOptions Model;
        public int Mode, Poses;
        public float Detection, Presence, Tracking;
        public byte Masks;
        public IntPtr Callback;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PoseResult { public ListView Masks, Normalized, World; }

    [DllImport(Library)] static extern int MpPoseLandmarkerCreate(ref PoseOptions options, out IntPtr task, out IntPtr error);
    [DllImport(Library)] static extern int MpPoseLandmarkerDetectForVideo(IntPtr task, IntPtr image,
        IntPtr processing, long timeMs, out PoseResult result, out IntPtr error);
    [DllImport(Library)] static extern void MpPoseLandmarkerCloseResult(ref PoseResult result);
    [DllImport(Library)] static extern int MpPoseLandmarkerClose(IntPtr task, out IntPtr error);

    static ListView At(ListView lists, int index)
    {
        if (lists.Data == IntPtr.Zero || index >= lists.Count) throw new InvalidDataException();
        return (ListView)Marshal.PtrToStructure(lists.Data + index * Marshal.SizeOf(typeof(ListView)), typeof(ListView));
    }

    static void ReadPoints(ListView lists, float[] values, int offset, int index = 0, int count = 33)
    {
        var list = At(lists, index);
        if (list.Count != count || list.Data == IntPtr.Zero) throw new InvalidDataException();
        int size = Marshal.SizeOf(typeof(Landmark));
        for (int i = 0; i < count; i++)
        {
            var p = (Landmark)Marshal.PtrToStructure(list.Data + i * size, typeof(Landmark));
            values[offset++] = p.X;
            values[offset++] = p.Y;
            values[offset++] = p.Z;
            values[offset++] = p.HasVisibility != 0 ? p.Visibility : float.NaN;
            values[offset++] = p.HasPresence != 0 ? p.Presence : float.NaN;
        }
    }

    static bool DetectBody(IntPtr task, IntPtr image, long stamp, float[] values)
    {
        IntPtr error;
        PoseResult result;
        Check(MpPoseLandmarkerDetectForVideo(task, image, IntPtr.Zero, stamp, out result, out error), error);
        try
        {
            if (result.Normalized.Count != 1 || result.World.Count != 1) return false;
            ReadPoints(result.Normalized, values, 0);
            ReadPoints(result.World, values, 165);
            return true;
        }
        finally { MpPoseLandmarkerCloseResult(ref result); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HandOptions
    {
        public BaseOptions Model;
        public int Mode, Hands;
        public float Detection, Presence, Tracking;
        public IntPtr Callback;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct HandResult { public ListView Sides, Normalized, World; }
    [DllImport(Library)] static extern int MpHandLandmarkerCreate(ref HandOptions options, out IntPtr task, out IntPtr error);
    [DllImport(Library)] static extern int MpHandLandmarkerDetectForVideo(IntPtr task, IntPtr image,
        IntPtr processing, long timeMs, out HandResult result, out IntPtr error);
    [DllImport(Library)] static extern void MpHandLandmarkerCloseResult(ref HandResult result);
    [DllImport(Library)] static extern int MpHandLandmarkerClose(IntPtr task, out IntPtr error);

    static bool DetectHands(IntPtr task, IntPtr image, long stamp, float[] values)
    {
        IntPtr error;
        HandResult r;
        Check(MpHandLandmarkerDetectForVideo(task, image, IntPtr.Zero, stamp, out r, out error), error);
        try
        {
            uint n = r.Normalized.Count;
            if (n > 2 || r.World.Count != n || r.Sides.Count != n) throw new InvalidDataException();
            Array.Clear(values, 0, values.Length);
            values[0] = n;
            for (int i = 0; i < n; i++)
            {
                int k = 1 + 212*i;
                var categories = At(r.Sides, i);
                values[k+1] = float.NaN;
                if (categories.Count > 0 && categories.Data != IntPtr.Zero)
                {
                    var c = (Category)Marshal.PtrToStructure(categories.Data, typeof(Category));
                    string label = Marshal.PtrToStringAnsi(c.Name);
                    values[k] = label == "Left" ? -1 : label == "Right" ? 1 : 0;
                    values[k+1] = c.Score;
                }
                ReadPoints(r.Normalized, values, k+2, i, 21);
                ReadPoints(r.World, values, k+107, i, 21);
            }
            return n != 0;
        }
        finally { MpHandLandmarkerCloseResult(ref r); }
    }

    static void Run(IntPtr task, bool body, bool timed, bool hand = false)
    {
        var input = new BinaryReader(Console.OpenStandardInput());
        var output = new BinaryWriter(new BufferedStream(Console.OpenStandardOutput()));
        output.Write(hand ? 0x41344801 : body ? 0x41335001 : timed ? 0x41314605 : 0x41314604);
        output.Flush();
        var timer = new System.Diagnostics.Stopwatch();
        var values = new float[hand ? 425 : body ? 330 : (int)FaceChannel.Pitch + 16 + FaceGeometry.Features];
        byte[] pixels = null;
        while (true)
        {
            int width = input.ReadInt32();
            if (width == 0) break;
            int height = input.ReadInt32();
            long stamp = input.ReadInt64();
            if (width < 1 || width > 4096 || height < 1 || height > 4096) throw new InvalidDataException();
            int size = width * height * 3;
            if (pixels == null || pixels.Length != size) pixels = new byte[size];
            int offset = 0;
            while (offset < size)
            {
                int n = input.Read(pixels, offset, size - offset);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            IntPtr image, error;
            Check(MpImageCreateFromUint8Data(1, width, height, pixels, size, out image, out error), error);
            bool valid;
            try
            {
                timer.Restart();
                if (hand) valid = DetectHands(task, image, stamp, values);
                else if (body) valid = DetectBody(task, image, stamp, values);
                else
                {
                    Result result;
                    Check(MpFaceLandmarkerDetectForVideo(task, image, IntPtr.Zero, stamp, out result, out error), error);
                    try { valid = ReadFace(result, values, width, height); }
                    finally { MpFaceLandmarkerCloseResult(ref result); }
                }
                timer.Stop();
            }
            finally { MpImageFree(image); }
            output.Write(stamp);
            if (timed) output.Write((float)timer.Elapsed.TotalMilliseconds);
            output.Write(valid);
            if (valid) foreach (float v in values) output.Write(v);
            output.Flush();
        }
    }

    static int Main(string[] args)
    {
        try
        {
            for (int i = 1; i < 52; i++) Ids.Add(((FaceChannel)i).ToString(), i);
            bool body = args.Length == 1 && args[0] == "--pose";
            bool hand = args.Length == 1 && args[0] == "--hand";
            var buffer = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                hand ? "hand_landmarker.task" : body ? "pose_landmarker_lite.task" : "face_landmarker.task"));
            var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                var options = new Options {
                    Model = new BaseOptions { Data = pin.AddrOfPinnedObject(), Size = (uint)buffer.Length },
                    Mode = 2, Faces = 1, Detection = .55f, Presence = .55f, Tracking = .5f, Shapes = 1, Pose = 1
                };
                IntPtr task, error;
                if (hand)
                {
                    var config = new HandOptions { Model = options.Model, Mode = 2, Hands = 2,
                        Detection = .5f, Presence = .5f, Tracking = .5f };
                    Check(MpHandLandmarkerCreate(ref config, out task, out error), error);
                    try { Run(task, false, true, true); }
                    finally { Check(MpHandLandmarkerClose(task, out error), error); }
                    return 0;
                }
                if (body)
                {
                    var poseOptions = new PoseOptions { Model = options.Model, Mode = 2, Poses = 1,
                        Detection = .5f, Presence = .5f, Tracking = .5f };
                    Check(MpPoseLandmarkerCreate(ref poseOptions, out task, out error), error);
                    try { Run(task, true, true); }
                    finally { Check(MpPoseLandmarkerClose(task, out error), error); }
                    return 0;
                }
                Check(MpFaceLandmarkerCreate(ref options, out task, out error), error);
                try { Run(task, false, args.Length == 1 && args[0] == "--timed"); }
                finally { Check(MpFaceLandmarkerClose(task, out error), error); }
            }
            finally { pin.Free(); }
            return 0;
        }
        catch (EndOfStreamException) { return 0; }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + ": " + e.Message); return 1; }
    }
}
