using System;
using UnityEngine;

namespace Studio.Validation
{
    public enum ModelSection { Response, HeadAndGaze, Arms, EyeRebound, Surface }

    public sealed partial class FaceSession
    {
        FaceProfile baseline;
        public bool CanSaveModel => avatar != null;
        public string ModelMessage { get; private set; }

        // Snapshot only on bind or successful I/O. Both front ends can edit the live profile.
        void RememberProfile()
        {
            baseline = JsonUtility.FromJson<FaceProfile>(JsonUtility.ToJson(Motion.Profile));
        }

        public bool ModelChanged
        {
            get
            {
                var p = Motion.Profile;
                var b = baseline;
                if (p.hold != b.hold || p.fade != b.fade || p.smooth != b.smooth || p.neckShare != b.neckShare ||
                    p.gazeSmooth != b.gazeSmooth || p.gazeEnabled != b.gazeEnabled ||
                    p.wideIris != b.wideIris || p.wideIrisAmount != b.wideIrisAmount || !p.wideShapes.Same(b.wideShapes)) return true;
                var eye = p.rebound;
                var savedEye = b.rebound;
                if (eye.enabled != savedEye.enabled || eye.duration != savedEye.duration ||
                    eye.lid != savedEye.lid || eye.expansion != savedEye.expansion ||
                    eye.compression != savedEye.compression || eye.second != savedEye.second ||
                    !eye.lids.Same(savedEye.lids) || !eye.bigger.Same(savedEye.bigger) || !eye.smaller.Same(savedEye.smaller)) return true;
                var map = p.surface;
                var savedMap = b.surface;
                if (map.cheekSpread != savedMap.cheekSpread || map.faceLift != savedMap.faceLift ||
                    map.shoulderSpread != savedMap.shoulderSpread || map.shoulderLift != savedMap.shoulderLift) return true;
                var arm = p.arms;
                var old = b.arms;
                if (arm.enabled != old.enabled || arm.smooth != old.smooth || arm.hold != old.hold ||
                    arm.fade != old.fade) return true;
                if (p.fingers.speed != b.fingers.speed || p.fingers.smooth != b.fingers.smooth ||
                    p.fingers.hold != b.fingers.hold || p.fingers.fade != b.fingers.fade) return true;
                for (int i = 0; i <= p.rules.Length; i++)
                {
                    var r = p.RuleFor((FaceChannel)i);
                    var saved = b.RuleFor((FaceChannel)i);
                    if (r.enabled != saved.enabled || r.gain != saved.gain || r.dead != saved.dead ||
                        r.curve != saved.curve || r.limit != saved.limit || (r.key ?? "") != (saved.key ?? "")) return true;
                }
                return false;
            }
        }

        public bool SaveModel()
        {
            ModelMessage = avatar == null ? "No stable model ID" : store.Save(avatar, Motion);
            if (character != null && ModelMessage == FaceStore.Saved) ModelMessage = store.Save(character, Motion);
            if (ModelMessage != FaceStore.Saved) return false;
            RememberProfile();
            return true;
        }

        public bool LoadModel()
        {
            var previous = Motion.Profile;
            Message = ModelMessage = ReadSettings();
            if (Motion.Profile == previous) return false;
            capture = null;
            Rig.Bind(Motion.Profile);
            if (!Motion.Profile.arms.Active) SetHandTracking(false);
            RememberProfile();
            return true;
        }

        // Together with single channels, if any. The face is bound once for all of it.
        public void ResetSection(ModelSection section, params FaceChannel[] channels)
        {
            var defaults = new FaceProfile();
            var p = Motion.Profile;
            if (section == ModelSection.EyeRebound)
            {
                p.rebound = defaults.rebound;
            }
            if (section == ModelSection.Response)
            {
                p.hold = defaults.hold;
                p.fade = defaults.fade;
                p.smooth = defaults.smooth;
                p.wideIris = defaults.wideIris;
                p.wideIrisAmount = defaults.wideIrisAmount;
                p.wideShapes = defaults.wideShapes;
            }
            if (section == ModelSection.HeadAndGaze)
            {
                p.neckShare = defaults.neckShare;
                p.gazeEnabled = defaults.gazeEnabled;
                p.gazeSmooth = defaults.gazeSmooth;
                for (int i = 0; i < p.rules.Length; i++)
                    if (FaceMotion.Gaze(i) || i >= FaceMotion.Angles) p.rules[i] = defaults.rules[i];
            }
            if (section == ModelSection.Arms)
            {
                // The tracking mode decides whether the arms move. A reset must not stop them.
                defaults.arms.enabled = p.arms.enabled;
                defaults.arms.modeEnabled = p.arms.modeEnabled;
                p.arms = defaults.arms;
            }
            if (section == ModelSection.Surface) p.surface = defaults.surface;
            RestoreRules(channels);
            if (section != ModelSection.Arms && section != ModelSection.Surface) Rig.Bind(p);
        }

        // Shared by all models. The preview remembers it with the other daily settings.
        public bool DeviceDefaults;
        public int Resolution, FrameRate;
        public bool StartCamera(string device)
        {
            if (DeviceDefaults) return StartCamera(device, 0, 0, 0);
            if ((uint)Resolution > 2 || (uint)FrameRate > 1) return false;
            int width = Resolution == 0 ? 640 : Resolution == 1 ? 1280 : 1920;
            int height = Resolution == 0 ? 480 : Resolution == 1 ? 720 : 1080;
            return StartCamera(device, width, height, FrameRate == 0 ? 30 : 60);
        }
    }

    public partial class AvatarPreview
    {
        public bool ChangeSaveFailed { get; private set; }

        const double SaveInterval = .5, RetryInterval = 5;
        double nextSave, retryAt;
        string pendingProfile, failedProfile;

        public void ChooseModel(int slot) => SelectSource(slot);

        // Written once an edit has stayed unchanged between two checks, not on every slider step.
        void TickSave()
        {
            if (Time.unscaledTimeAsDouble < nextSave) return;
            nextSave = Time.unscaledTimeAsDouble + SaveInterval;
            var session = TrackingFace;
            if (!session.CanSaveModel || !session.ModelChanged) { pendingProfile = null; return; }
            var profile = JsonUtility.ToJson(session.Motion.Profile);
            if (profile == pendingProfile) SaveChanges();
            pendingProfile = profile;
        }

        // A failed write is retried after a while, or at once when it is the last chance.
        void SaveChanges(bool last = false)
        {
            var session = TrackingFace;
            if (session == null || !session.CanSaveModel || !session.ModelChanged) return;
            var profile = JsonUtility.ToJson(session.Motion.Profile);
            if (!last && profile == failedProfile && Time.unscaledTimeAsDouble < retryAt) return;
            ChangeSaveFailed = !session.SaveModel();
            failedProfile = ChangeSaveFailed ? profile : null;
            retryAt = Time.unscaledTimeAsDouble + RetryInterval;
        }

        double nextRetry;

        // The same for the wardrobe and the movements. Files that could not be read are left alone.
        void RetrySaves(bool last = false)
        {
            bool dressing = WardrobeNotSaved && wardrobeWritable, moving = MotionsNotSaved && motionsWritable;
            if (!dressing && !moving) { nextRetry = 0; return; }
            double now = Time.unscaledTimeAsDouble;
            if (nextRetry == 0) nextRetry = now + RetryInterval;
            if (!last && now < nextRetry) return;
            nextRetry = now + RetryInterval;
            if (dressing) StoreWardrobe();
            if (moving) SaveMotions();
        }
    }
}
