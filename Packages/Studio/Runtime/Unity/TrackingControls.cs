using System;
using System.Collections.Generic;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    // Commands shared by the preview and other front ends. No polling or GUI events required.
    public sealed partial class FaceSession
    {
        public string InputDevice { get; private set; }
        public bool Paused { get; private set; }
        // The device to resume. Null unless paused.
        public string PausedDevice { get; private set; }
        public TrackingMode Mode => !Camera.PoseEnabled ? TrackingMode.Face :
            Camera.HandsEnabled ? TrackingMode.Full : TrackingMode.UpperBody;

        public bool InputReady => Camera.Active && Returned(Camera.FaceStats) &&
            (!Camera.PoseEnabled || Returned(Camera.PoseStats)) &&
            (!Camera.HandsEnabled || Returned(Camera.HandStats));

        static bool Returned(TrackerStats stats) => stats.Error == null && stats.Ready && stats.Sequence > 0;

        // Webcam APIs identify devices by name. Never substitute a different camera silently.
        public static List<string> DeviceChoices(string[] names, string previous, out string selected)
        {
            var choices = new List<string>();
            foreach (var name in names)
                if (!string.IsNullOrWhiteSpace(name) && Array.IndexOf(names, name) == Array.LastIndexOf(names, name))
                    choices.Add(name);
            selected = !string.IsNullOrEmpty(previous) ? (choices.Contains(previous) ? previous : null) :
                choices.Find(name => name.IndexOf("Brio 500", StringComparison.OrdinalIgnoreCase) >= 0) ??
                (choices.Count == 1 ? choices[0] : null);
            return choices;
        }

        public string[] ScanDevices(out int selected)
        {
            selected = 0;
            try
            {
                var devices = FaceCamera.Devices();
                selected = Math.Max(0, Array.FindIndex(devices, d =>
                    d.IndexOf("Brio 500", StringComparison.OrdinalIgnoreCase) >= 0));
                Message = devices.Length == 0 ? "No devices" : "Check device selection";
                return devices;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("Device scan failed: " + e);
                Message = "Device scan failed";
                return Array.Empty<string>();
            }
        }

        // Only an explicit start/reconnect command may open an input.
        public bool StartCamera(string device, int width, int height, int fps) =>
            StartInput(device, now => Camera.Start(device, width, height, fps, now));

        public bool StartInput(Func<ICameraFeed> feed, Func<IFaceEngine> face,
            Func<IFrameEngine> pose = null, Func<IFrameEngine> hand = null, string device = null) =>
            StartInput(device, now => Camera.Start(feed, face, now, pose: pose, hand: hand));

        bool StartInput(string device, Action<double> start)
        {
            if (!Active || !Webcam) return false;
            Restart();
            InputDevice = device;
            start(Now);
            Message = "";
            return Camera.Active;
        }

        public void PauseCamera()
        {
            if (!Camera.Active) return;
            var device = InputDevice;
            Camera.Stop("Paused - camera off");
            Restart();
            Paused = true;
            PausedDevice = device;
        }

        public void SetPoseTracking(bool enabled)
        {
            if (Camera.PoseEnabled == enabled) return;
            Camera.EnablePose(enabled);
            if (!enabled) SetHandTracking(false);
            Torso.Reset();
        }

        public void SetArmTracking(bool enabled)
        {
            Motion.Profile.arms.modeEnabled = false;
            Motion.Profile.arms.enabled = enabled;
            if (!enabled) SetHandTracking(false);
        }

        public void SetHandTracking(bool enabled)
        {
            if (enabled && (!Camera.PoseEnabled || !Motion.Profile.arms.Active)) return;
            if (enabled != Camera.HandsEnabled) Camera.EnableHands(enabled);
        }

        public bool CanCenterTorso => Active && Webcam && Camera.Active && Camera.PoseEnabled &&
            Camera.PoseStats.Error == null && Rig.Torso.Count > 0;

        public void CenterTorso()
        {
            if (CanCenterTorso && !Torso.Calibrating) Torso.Begin(Now);
        }

        public void ResetChannels(params C[] channels)
        {
            var defaults = new FaceProfile().rules;
            foreach (var channel in channels)
                if (FaceMotion.Active(channel)) Motion.Profile.rules[(int)channel] = defaults[(int)channel];
            Rig.Bind(Motion.Profile);
        }
    }
}
