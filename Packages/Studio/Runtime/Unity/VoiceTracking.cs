using System;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    public partial class AvatarPreview
    {
        MicInput voice;
        VoiceState reportedVoice;
        // Both belong to the preview, so changing models does not reopen the device.
        public readonly MouthMixer Mouth = new MouthMixer();
        public MicInput Voice => voice ??= new MicInput();
        public string PreferredMic => daily.mic;

        void RestoreVoice()
        {
            Voice.Meter.Gate = daily.voiceGate;
            Mouth.Mode = daily.mouth;
            Mouth.Mix = daily.voiceMix;
            Mouth.Reset();
            useVowels = !daily.vowelsOff;
            var set = VowelSet.Find(daily.language);
            Voice.Vowels.Use(set, store?.LoadVowels(set));
        }

        // Each language keeps its own calibration. The microphone stays open.
        public void SetLanguage(VowelSet set)
        {
            if (Voice.Vowels.Set == set) return;
            vowelNotice = null;
            Voice.Vowels.Use(set, store?.LoadVowels(set));
            RememberVoice();
        }

        bool useVowels = true;
        public string VowelNotice => vowelNotice?.Text;
        Said vowelNotice;
        public bool UseVowels
        {
            get => useVowels;
            set
            {
                if (useVowels == value) return;
                useVowels = value;
                RememberVoice();
            }
        }

        public bool StartVowels()
        {
            if (Voice.State != VoiceState.Live) return false;
            vowelNotice = null;
            Voice.Vowels.StartCapture();
            return true;
        }

        public void CancelVowels() => voice?.Vowels.EndCapture();

        // Replaces the previous profile only when every vowel can be told apart.
        void FinishVowels()
        {
            var vowels = voice.Vowels;
            if (vowels.Capture?.Done != true) return;
            var profile = vowels.Capture.Build(voice.Device, out int a, out int b);
            vowels.EndCapture();
            if (profile == null)
            {
                string one = a < 0 ? null : vowels.Set.Symbols[a], two = a < 0 ? null : vowels.Set.Symbols[b];
                vowelNotice = new Said(() => one == null ? T("校正失敗，請重試。") :
                    F("「{0}」與「{1}」太相似，已保留原校正，請重試。", one, two));
                return;
            }
            vowels.Use(profile);
            useVowels = true;
            RememberVoice(voice.Device);
            bool saved = store?.SaveVowels(vowels.Set, profile) == true;
            vowelNotice = new Said(() => saved ? T("母音校正已保存。") : T("母音校正無法保存，僅本次有效。"));
        }

        // Opening strength belongs to the model, because mouth shapes differ in size.
        string strengthModel;
        float savedStrength;

        void RestoreStrength()
        {
            RememberStrength();
            strengthModel = model.Identity;
            savedStrength = store?.LoadVoiceStrength(strengthModel, daily.voiceStrength) ?? 1;
            if (worn.Character != null)
            {
                // The character keeps its own value and starts from the model's.
                float start = savedStrength;
                strengthModel = "character-" + worn.Character.id;
                savedStrength = store.LoadVoiceStrength(strengthModel, float.NaN);
                if (float.IsNaN(savedStrength)) store.SaveVoiceStrength(strengthModel, savedStrength = start);
            }
            Mouth.Strength = savedStrength;
        }

        bool RememberStrength()
        {
            if (store == null || string.IsNullOrEmpty(strengthModel) || Mouth.Strength == savedStrength) return true;
            float now = Mouth.Strength;
            if (store.SaveVoiceStrength(strengthModel, now)) savedStrength = now;
            else PreferencesNotSaved = true;
            return Mouth.Strength == savedStrength;
        }

        // The sliders. Written once they rest.
        bool voiceDue;
        public void SetVoiceGate(float value) { Voice.Meter.Gate = value; VoiceLater(); }
        public void SetVoiceMix(float value) { Mouth.Mix = value; VoiceLater(); }
        public void SetVoiceStrength(float value) { Mouth.Strength = value; VoiceLater(); }

        void VoiceLater()
        {
            voiceDue = true;
            SaveLater();
        }

        protected virtual IVoiceFeed OpenVoice(string device) => MicInput.Open(device);

        // Explicit command only. Never called while loading a model or settings.
        public bool StartVoice(string device)
        {
            if (!isActiveAndEnabled || reload || TrackingFace == null || Voice.Active ||
                string.IsNullOrWhiteSpace(device)) return false;
            reportedVoice = VoiceState.Off;
            if (!Voice.Start(device, () => OpenVoice(device), Time.realtimeSinceStartupAsDouble)) return false;
            if (!TrackingFace.Active) ListenOnly(TrackingFace);
            return true;
        }

        // Lets voice move the mouth with the camera off and without demo expressions.
        void ListenOnly(FaceSession session)
        {
            ToggleFace(true);
            if (!session.Webcam) session.SelectSource(true);
        }

        public void StopVoice()
        {
            if (voice == null) return;
            voice.Stop();
            RememberVoice(daily.mic);
        }

        public void SetMouthMode(MouthMode mode)
        {
            if ((uint)mode > (uint)MouthMode.Voice) return;
            Mouth.Mode = mode;
            RememberVoice();
        }

        void TickVoice()
        {
            if (voice == null) return;
            voice.Tick(Time.realtimeSinceStartupAsDouble);
            FinishVowels();
            if (voice.State == reportedVoice) return;
            reportedVoice = voice.State;
            // Remember a device only once it has delivered audio.
            if (reportedVoice == VoiceState.Live) RememberVoice(voice.Device);
        }

        float[] MixMouth(float dt)
        {
            var motion = TrackingFace.Motion;
            var rule = motion.Profile.rules[(int)FaceChannel.JawOpen];
            var vowels = voice?.Vowels;
            return Mouth.Tick(motion.Output, motion.State == FaceState.Live, voice?.Meter.Level ?? 0,
                voice?.State == VoiceState.Live, rule.enabled ? rule.limit : 0, dt,
                useVowels && vowels?.Profile != null ? vowels.Shape : (VowelShape?)null, motion.Profile.rules, TrackingFace.Rig.Map.HasMid);
        }

        void RememberVoice() => RememberVoice(Voice.State == VoiceState.Live ? Voice.Device : daily.mic);

        void RememberVoice(string device)
        {
            bool strength = RememberStrength();
            if (store == null || (!PreferencesNotSaved && daily.mic == device && daily.voiceGate == voice.Meter.Gate &&
                daily.mouth == Mouth.Mode && daily.voiceMix == Mouth.Mix &&
                daily.vowelsOff == !useVowels &&
                daily.language == voice.Vowels.Set.Id)) return;
            daily.mic = device;
            daily.voiceGate = voice.Meter.Gate;
            daily.mouth = Mouth.Mode;
            daily.voiceMix = Mouth.Mix;
            daily.vowelsOff = !useVowels;
            daily.language = voice.Vowels.Set.Id;
            PreferencesNotSaved = !store.SaveDaily(daily) || !strength;
        }
    }
}
