using System;
using C = Studio.FaceChannel;

namespace Studio
{
    // Hybrid is zero, so settings written before A5-2 select it.
    public enum MouthMode { Hybrid, Camera, Voice }

    // Combines camera and voice estimates before the single write to the model.
    // Voice opens the jaw and, once calibrated, shapes the vowel. Corners always follow the camera.
    public sealed class MouthMixer
    {
        public const float DefaultMix = .6f, MinMix = .05f, MinStrength = .25f, MaxStrength = 2.5f;
        const float Handover = .1f, Release = .06f;
        // Lip shapes that describe speech. Cleared when the camera has no say.
        static readonly C[] Lips =
        {
            C.MouthClose, C.MouthPressLeft, C.MouthPressRight, C.MouthRollLower, C.MouthRollUpper,
            C.MouthFunnel, C.MouthPucker, C.MouthStretchLeft, C.MouthStretchRight,
            C.MouthLowerDownLeft, C.MouthLowerDownRight, C.MouthUpperUpLeft, C.MouthUpperUpRight,
            C.MouthShrugLower, C.MouthShrugUpper
        };
        const int Closing = 5; // The first entries hold the lips together.

        public MouthMode Mode;
        float mix = DefaultMix, strength = 1;
        // Voice share while the camera sees a face. A lost face hands over fully.
        public float Mix { get => mix; set { if (value >= MinMix && value <= 1) mix = value; } }
        public float Strength
        {
            get => strength;
            set { if (value >= MinStrength && value <= MaxStrength) strength = value; }
        }
        public readonly float[] Output = new float[FaceMotion.Size];
        // Opening currently requested by voice, after mixing.
        public float Voice { get; private set; }
        // How much of the spread is an E according to voice, and how far to trust that over
        // the camera's guess from the jaw. Zero trust without a spread vowel.
        public float Mid { get; private set; }
        public float MidTrust { get; private set; }

        float camera = 1, share, level;
        VowelShape? vowel;

        public void Reset()
        {
            Array.Clear(Output, 0, Output.Length);
            Voice = share = level = Mid = MidTrust = 0;
            vowel = null;
            camera = Mode == MouthMode.Voice ? 0 : 1;
        }

        static float Follow(float value, float target, float dt, float time) =>
            Math.Abs(target - value) < .001f ? target : value + (target - value) * (1 - (float)Math.Exp(-dt / time));

        // "limit" is the model's own jaw limit, zero when that rule is disabled.
        // Without a shape, voice only opens the jaw. Rules bound the lips per model, and their amounts count as for the camera.
        // With a shape for E, the amount of the spread is that of I alone.
        public float[] Tick(float[] face, bool faceLive, float voiceLevel, bool voiceLive, float limit, float dt,
            VowelShape? shape = null, FaceRule[] rules = null, bool hasE = false)
        {
            dt = Math.Max(0, Math.Min(.1f, dt));
            Array.Copy(face, Output, Output.Length);
            camera = Follow(camera, Mode == MouthMode.Voice ? 0 : 1, dt, Handover);
            bool use = voiceLive && Mode != MouthMode.Camera;
            // Keep the last share while fading out, so a lost device closes the mouth smoothly.
            if (use) share = Follow(share, Mode == MouthMode.Voice || !faceLive ? 1 : mix, dt, Handover);
            float heard = use && voiceLevel >= 0 ? Math.Min(1, voiceLevel) : 0;
            level = heard > level ? heard : Follow(level, heard, dt, Release);
            if (!use && level == 0) share = 0;
            // Keep the last vowel while a lost device fades out.
            if (use) vowel = shape;
            Voice = Math.Min(limit, level * share * strength * (vowel?.Jaw ?? 1) * (rules?[(int)C.JawOpen].gain ?? 1));

            int jaw = (int)C.JawOpen;
            float seen = face[jaw] * camera;
            Output[jaw] = Math.Max(seen, Voice);
            // Lips cannot stay sealed by an amount the voice has already opened.
            float opened = Voice > seen ? (Voice - seen) / Voice : 0;
            for (int i = 0; i < Lips.Length; i++)
                Output[(int)Lips[i]] *= i < Closing ? camera * (1 - opened) : camera;
            MidTrust = 0;
            if (vowel is VowelShape lips)
            {
                if (lips.Stretch > 0) Mid = Math.Min(1, lips.Mid / lips.Stretch);
                MidTrust = Math.Min(1, level * 4) * Math.Min(1, lips.Stretch * 10);
                // Quiet speech still needs a readable lip shape.
                float presence = Math.Min(1, level * 4) * share;
                float half = hasE ? Mid : 0;
                Lip(C.MouthFunnel, lips.Funnel);
                Lip(C.MouthPucker, lips.Pucker);
                Lip(C.MouthStretchLeft, lips.Stretch, half);
                Lip(C.MouthStretchRight, lips.Stretch, half);

                void Lip(C channel, float value, float apart = 0)
                {
                    int i = (int)channel;
                    var rule = rules?[i];
                    if (rule != null) value = rule.enabled ? Math.Min(rule.limit, value * (rule.gain + (1 - rule.gain) * apart)) : 0;
                    Output[i] += (value - Output[i]) * presence;
                }
            }
            return Output;
        }
    }
}
