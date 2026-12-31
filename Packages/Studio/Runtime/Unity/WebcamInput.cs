using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
#if STUDIO_WEBCAM
    sealed class UnityCameraFeed : ICameraFeed
    {
        readonly WebCamTexture source;
        public int Rotation => source.videoRotationAngle;
        public bool Flip => source.videoVerticallyMirrored;

        public UnityCameraFeed(string name, int width, int height, int fps)
        {
            if (WebCamTexture.devices.Count(d => d.name == name) != 1)
                throw new InvalidOperationException("Select one unique device");
            source = width == 0 && height == 0 && fps == 0
                ? new WebCamTexture(name)
                : new WebCamTexture(name, width, height, fps);
            try { source.Play(); }
            catch { Dispose(); throw; }
        }

        public bool Read(ref Color32[] pixels, out int width, out int height)
        {
            width = source.width;
            height = source.height;
            if (!source.didUpdateThisFrame || width < 32 || height < 32) return false;
            if (width > 4096 || height > 4096) throw new InvalidDataException();
            pixels = source.GetPixels32(pixels?.Length == width * height ? pixels : null);
            return true;
        }

        public void Dispose()
        {
            if (!source) return;
            try { source.Stop(); }
            finally { UnityEngine.Object.Destroy(source); }
        }
    }
#endif

    public sealed partial class FaceCamera
    {
        public static string[] Devices()
        {
#if STUDIO_WEBCAM
            return WebCamTexture.devices.Select(d => d.name).ToArray();
#else
            return Array.Empty<string>();
#endif
        }

        public static bool Available
        {
            get
            {
#if STUDIO_WEBCAM && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
                return true;
#else
                return false;
#endif
            }
        }

        // The first file that this kind of tracking needs and does not have, or null.
        public static string MissingFile(string bin, bool pose, bool hands) =>
            new[] { "StudioFace.exe", "libmediapipe.dll", "face_landmarker.task", pose ? "pose_landmarker_lite.task" : null, hands ? "hand_landmarker.task" : null }
                .FirstOrDefault(f => f != null && !File.Exists(Path.Combine(bin, f)));

        // Explicit UI action only. Never called from OnEnable or a settings load.
        public void Start(string name, int width, int height, int fps, double now)
        {
#if STUDIO_WEBCAM
            var bin = Path.Combine(FaceStore.Local, "bin");
            if (!Available || string.IsNullOrWhiteSpace(name)) { Stop("Select a webcam"); return; }
            var missing = MissingFile(bin, PoseEnabled, HandsEnabled);
            if (missing != null) { Stop("Missing " + missing); Fault = TrackerFault.Missing; return; }
            Start(() => new UnityCameraFeed(name, width, height, fps), () => new LocalLandmarker(bin), now, true,
                () => new LocalLandmarker(bin, true), () => new LocalLandmarker(bin, hand: true));
#else
            Stop("Webcam module unavailable");
#endif
        }
    }
}
