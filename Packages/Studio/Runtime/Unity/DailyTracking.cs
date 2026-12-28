using System;

namespace Studio.Validation
{
    public partial class AvatarPreview
    {
        FaceStore store;
        DailySettings daily;
        public DailySettings Daily => daily;
        bool restoring;
        TrackerStats attemptedFace;
        TrackingMode attemptedMode;

        public int ModelCount => ExternalLabels.Length + 1;
        public string ModelLabel(int slot) => slot == 0 ? "Prefab" : ExternalLabels[slot - 1];
        public bool Loading => reload;
        public bool LoadFailed { get; private set; }
        // Nothing is loaded because nothing was chosen yet.
        public bool NeedsModel { get; private set; }
        public bool PreferencesNotSaved { get; private set; }
        public TrackingMode PreferredMode => daily.mode;
        public string PreferredDevice => daily.device;

        protected virtual FaceStore CreateStore() => new FaceStore(FaceStore.Local);

        void RestoreDaily()
        {
            store = CreateStore();
            daily = store.LoadDaily();
            restoring = daily.slot >= 0 && daily.slot < ModelCount;
            requested = restoring ? daily.slot : DefaultSlot;
            RestoreWardrobe();
            hairEnabled = !daily.hairOff;
            hairHands = daily.hairHands;
            fadeOutfits = !daily.fadeOff;
            LoadFailed = PreferencesNotSaved = false;
        }

        public void SetCameraFormat(bool deviceDefaults, int resolution, int frameRate)
        {
            if (TrackingFace == null || TrackingFace.Camera.Active || (uint)resolution > 2 || (uint)frameRate > 1) return;
            daily.deviceDefaults = deviceDefaults;
            daily.resolution = resolution;
            daily.frameRate = frameRate;
            RestoreFormat(TrackingFace);
            PreferencesNotSaved = !store.SaveDaily(daily);
        }

        void RestoreFormat(FaceSession session)
        {
            session.DeviceDefaults = daily.deviceDefaults;
            session.Resolution = daily.resolution;
            session.FrameRate = daily.frameRate;
        }

        void RememberModel()
        {
            // Synthetic/anonymous bindings have no stable identity to restore.
            var id = model.Identity;
            if (string.IsNullOrEmpty(id)) return;
            var guid = daily.prefabGuid;
            if (Slot == 0 && id.StartsWith("prefab-", StringComparison.Ordinal) &&
                Guid.TryParseExact(id.Substring(7), "N", out _)) guid = id.Substring(7);
            if (daily.slot == Slot && daily.prefabGuid == guid) return;
            daily.slot = Slot;
            daily.prefabGuid = guid;
            PreferencesNotSaved = !store.SaveDaily(daily);
        }

        void RememberInput()
        {
            var session = TrackingFace;
            if (string.IsNullOrEmpty(session.InputDevice) || !session.InputReady) return;
            // FaceStats is replaced on every restart. A write failure must not issue I/O every frame.
            if (attemptedFace == session.Camera.FaceStats && attemptedMode == session.Mode) return;
            attemptedFace = session.Camera.FaceStats;
            attemptedMode = session.Mode;
            if (!PreferencesNotSaved && daily.device == session.InputDevice && daily.mode == session.Mode) return;
            daily.device = session.InputDevice;
            daily.mode = session.Mode;
            PreferencesNotSaved = !store.SaveDaily(daily);
        }

        public bool SupportsMode(TrackingMode mode) => TrackingFace != null && (mode == TrackingMode.Face ||
            (TrackingFace.Rig.Torso.Count > 0 && (mode == TrackingMode.UpperBody ||
                (mode == TrackingMode.Full && Hands != null))));

        protected virtual bool StartDevice(FaceSession session, string device) =>
            session.StartCamera(device);

        // Explicit command only. Centering remains a separate action after the user is seated.
        public bool StartTracking(string device, TrackingMode mode)
        {
            if (!isActiveAndEnabled || reload || !SupportsMode(mode) || TrackingFace.Camera.Active ||
                string.IsNullOrWhiteSpace(device) || !model.Animator || model.Animator.runtimeAnimatorController != approved)
                return false;
            ToggleFace(true);
            var session = TrackingFace;
            if (!session.Webcam) session.SelectSource(true);
            var previousMode = session.Mode;
            var arms = session.Motion.Profile.arms;
            bool previousArms = arms.modeEnabled;
            session.SetPoseTracking(mode != TrackingMode.Face);
            arms.modeEnabled = mode != TrackingMode.Face && Hands != null;
            session.SetHandTracking(mode == TrackingMode.Full);
            if (StartDevice(session, device))
            {
                // Whoever starts with the model that is there has seen the failure. The wardrobe still names the reason.
                LoadFailed = false;
                return true;
            }
            session.SetPoseTracking(previousMode != TrackingMode.Face);
            arms.modeEnabled = previousArms;
            session.SetHandTracking(previousMode == TrackingMode.Full);
            return false;
        }
    }
}
