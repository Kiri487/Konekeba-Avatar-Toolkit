using System;
using System.IO;
using UnityEngine;

namespace Studio.Validation
{
    public enum TrackingMode { Face, UpperBody, Full }

    // Kept apart from model tuning and performer calibration. Never stores an "on" flag.
    [Serializable]
    public struct DailySettings
    {
        public int version, slot;
        public string prefabGuid, device;
        public TrackingMode mode;
        // Optional since A5. Older files omit these fields.
        public string mic;
        public float voiceGate, voiceMix;
        // Starting value for models without their own. No longer written.
        public float voiceStrength;
        public MouthMode mouth;
        public bool vowelsOff;
        public string language;
        // OBS framing. Zero when none was chosen.
        public int shot, lastShot;
        // Own names of the usual three, empty for the usual ones.
        public string[] shotNames;
        public ShotSlot[] moreShots;
        public bool hairOff, hairHands, deviceDefaults, fadeOff, blinkOff;
        // Indices of the camera size and rate. Zero is 640x480 at 30 FPS.
        public int resolution, frameRate;
        // Seconds. Zero was never chosen, -1 switches at once.
        public float expressionFade;
        // One per HotkeyAction.
        public bool hotkeysOn;
        public Hotkey[] hotkeys;
        // Switches all expressions off. Keys of single expressions belong to their character.
        public Hotkey noExpression;
        public bool expressionKeysOff;
        // One per Stance, shared by all characters.
        public Hotkey[] stanceKeys;
        public bool stanceKeysOff;

        public static DailySettings Defaults => new DailySettings
        {
            version = 1, slot = -1, mode = TrackingMode.Full, device = "", prefabGuid = "",
            mic = "", language = VowelSet.Mandarin.Id, voiceGate = VoiceMeter.DefaultGate, voiceMix = MouthMixer.DefaultMix, voiceStrength = 1,
            hotkeys = Hotkey.Defaults
        };

        internal bool Valid() => version == 1 && slot >= -1 &&
            (uint)mode <= (uint)TrackingMode.Full && device != null && device.Length <= 512 &&
            (device.Length == 0 || !string.IsNullOrWhiteSpace(device)) &&
            VowelSet.Find(language).Id == language && shot >= 0 && ValidShots() &&
            (uint)resolution <= 2 && (uint)frameRate <= 1 && expressionFade >= -1 && expressionFade <= 1 && Hotkey.Valid(hotkeys) && noExpression.Valid() &&
            mic != null && mic.Length <= 512 && (mic.Length == 0 || !string.IsNullOrWhiteSpace(mic)) &&
            voiceGate >= VoiceMeter.MinGate && voiceGate <= VoiceMeter.MaxGate &&
            voiceMix >= MouthMixer.MinMix && voiceMix <= 1 && voiceStrength >= MouthMixer.MinStrength &&
            voiceStrength <= MouthMixer.MaxStrength && (uint)mouth <= (uint)MouthMode.Voice &&
            (prefabGuid == "" || Guid.TryParseExact(prefabGuid, "N", out _));

        bool ValidShots()
        {
            var ids = new System.Collections.Generic.HashSet<int>();
            for (int i = 1; i <= AvatarPreview.ShotCount; i++) ids.Add(i);
            if (moreShots?.Length > AvatarPreview.MaxMoreShots) return false;
            foreach (var slot in moreShots ?? Array.Empty<ShotSlot>())
                if (slot == null || !ids.Add(slot.id) || slot.id < 1 || slot.id > lastShot || string.IsNullOrWhiteSpace(slot.name) ||
                    slot.name.Length > AvatarPreview.MaxShotName || !slot.key.Valid() || !slot.view.Valid()) return false;
            return shot == 0 || ids.Contains(shot);
        }
    }

    public sealed partial class FaceStore
    {
        const string DailyId = "daily";

        static DailySettings ReadDaily(string file, string id)
        {
            if (new FileInfo(file).Length > 16384) throw new InvalidDataException();
            var json = File.ReadAllText(file);
            // Unity has no value to return for an empty file.
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException();
            var settings = JsonUtility.FromJson<DailySettings>(json);
            if (settings.version > 1) throw new NewerVersionException();
            settings.mic ??= "";
            settings.hotkeys = Hotkey.Restore(settings.hotkeys);
            if (!settings.noExpression.Valid()) settings.noExpression = default;
            settings.stanceKeys = Hotkey.RestoreStances(settings.stanceKeys);
            settings.language = VowelSet.Find(settings.language).Id;
            if (settings.voiceGate == 0) settings.voiceGate = VoiceMeter.DefaultGate;
            if (settings.voiceMix == 0) settings.voiceMix = MouthMixer.DefaultMix;
            if (settings.voiceStrength == 0) settings.voiceStrength = 1;
            if (!settings.Valid()) throw new InvalidDataException();
            return settings;
        }

        public DailySettings LoadDaily()
        {
            var file = FileFor(DailyId);
            if (!File.Exists(file) && !File.Exists(file + ".bak")) return DailySettings.Defaults;
            try { return ReadWithBackup(file, DailyId, ReadDaily, out _); }
            catch (Exception) { return DailySettings.Defaults; }
        }

        [Serializable]
        sealed class ModelVoice
        {
            public int version;
            public string identity;
            public float strength;
        }

        static string ModelVoiceId(string model) => "voice-" + model;

        static ModelVoice ReadModelVoice(string file, string id)
        {
            if (new FileInfo(file).Length > 4096) throw new InvalidDataException();
            var record = JsonUtility.FromJson<ModelVoice>(File.ReadAllText(file));
            if (record?.version > 1) throw new NewerVersionException();
            if (record?.version != 1 || record.identity != id || !(record.strength >= MouthMixer.MinStrength &&
                record.strength <= MouthMixer.MaxStrength)) throw new InvalidDataException();
            return record;
        }

        public float LoadVoiceStrength(string model, float fallback)
        {
            if (string.IsNullOrEmpty(model)) return fallback;
            var id = ModelVoiceId(model);
            try { return ReadWithBackup(FileFor(id), id, ReadModelVoice, out _).strength; }
            catch (Exception) { return fallback; }
        }

        public bool SaveVoiceStrength(string model, float strength)
        {
            if (string.IsNullOrEmpty(model) || !(strength >= MouthMixer.MinStrength &&
                strength <= MouthMixer.MaxStrength)) return false;
            var id = ModelVoiceId(model);
            try
            {
                WriteValidated(FileFor(id), id, JsonUtility.ToJson(
                    new ModelVoice { version = 1, identity = id, strength = strength }), ReadModelVoice);
                return true;
            }
            catch (Exception) { return false; }
        }

        [Serializable]
        sealed class VowelRecord
        {
            public int version;
            public VowelProfile profile;
        }

        static string VowelId(VowelSet set) => "vowels-" + set.Id;

        static Func<string, string, VowelProfile> VowelReader(VowelSet set) => (file, id) =>
        {
            if (new FileInfo(file).Length > 32768) throw new InvalidDataException();
            var record = JsonUtility.FromJson<VowelRecord>(File.ReadAllText(file));
            if (record?.version > 1) throw new NewerVersionException();
            if (record?.version != 1 || record.profile?.Valid(set) != true) throw new InvalidDataException();
            return record.profile;
        };

        public VowelProfile LoadVowels(VowelSet set)
        {
            try { return ReadWithBackup(FileFor(VowelId(set)), VowelId(set), VowelReader(set), out _); }
            catch (Exception) { return null; }
        }

        public bool SaveVowels(VowelSet set, VowelProfile profile)
        {
            if (profile?.Valid(set) != true) return false;
            try
            {
                WriteValidated(FileFor(VowelId(set)), VowelId(set),
                    JsonUtility.ToJson(new VowelRecord { version = 1, profile = profile }), VowelReader(set));
                return true;
            }
            catch (Exception) { return false; }
        }

        public bool SaveDaily(DailySettings settings)
        {
            if (!settings.Valid()) return false;
            try
            {
                WriteValidated(FileFor(DailyId), DailyId, JsonUtility.ToJson(settings), ReadDaily);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
