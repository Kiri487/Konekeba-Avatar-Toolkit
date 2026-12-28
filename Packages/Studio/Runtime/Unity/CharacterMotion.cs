using UnityEngine;

namespace Studio.Validation
{
    // Movement of the character's own, below whatever tracking adds.
    public partial class AvatarPreview
    {
        static readonly Breathing usualBreathing = new Breathing();
        readonly BreathMotion breath = new BreathMotion();

        // Belongs to the character and is the same in every outfit.
        public Breathing Breathing => worn.Character?.breathing ?? usualBreathing;

        public void SetBreathing(float depth, float rate)
        {
            if (reload || worn.Character == null || float.IsNaN(depth) || float.IsNaN(rate)) return;
            var breathing = worn.Character.breathing;
            depth = Mathf.Clamp(Mathf.Round(depth), 0, Breathing.MaxDepth);
            rate = Mathf.Clamp(Mathf.Round(rate), Breathing.MinRate, Breathing.MaxRate);
            if (depth == breathing.depth && rate == breathing.rate) return;
            breathing.depth = depth;
            breathing.rate = rate;
            SaveLater();
        }

        public Stance Stance => worn.Character?.stance ?? Stance.Flat;

        public void SetStance(Stance stance)
        {
            if (reload || worn.Character == null) return;
            playing = null;
            if (worn.Character.stance == stance && worn.Character.motion.Length == 0) return;
            worn.Character.stance = stance;
            worn.Character.motion = "";
            SaveLater();
        }

        // An animated body has its own writer. Arm recordings and surface calibration need a still one,
        // and so do raised hands: a moving chest would shake them, or their elbows.
        void TickBreath() => breath.Tick(Time.unscaledDeltaTime, Breathing,
            Measuring || Hands?.Raised == true || !Breathes(Moving ?? (HotkeySlot)Stance));

        bool Measuring => TrackingFace.Rig.Locked || TrackingFace.Study.Busy || Hands?.Space?.Draft != null;

        readonly DozeMotion doze = new DozeMotion();

        public bool Dozes => worn.Character?.noDoze != true;

        public void SetDoze(bool on)
        {
            if (reload || worn.Character == null || Dozes == on) return;
            worn.Character.noDoze = !on;
            SaveLater();
        }

        // Only while tracking runs and has lost the face. Someone who still speaks or shows a hand is not away,
        // and an expression that was left on keeps its eyes.
        void TickDoze()
        {
            var face = TrackingFace;
            bool away = Dozes && face.Active && face.Motion.State == FaceState.Lost && (!face.Webcam || face.Camera.Active) &&
                !face.Calibrating && !face.Study.Busy && !mixer.HoldsFace && Hands?.Raised != true &&
                !(voice?.State == VoiceState.Live && voice.Meter.Speaking);
            doze.Tick(Time.unscaledDeltaTime, away);
        }

        void CloseEyes(float[] face)
        {
            if (doze.Closed == 0) return;
            for (var lid = FaceChannel.EyeBlinkLeft; lid <= FaceChannel.EyeBlinkRight; lid++)
            {
                var rule = TrackingFace.Motion.Profile.rules[(int)lid];
                if (rule.enabled) face[(int)lid] = Mathf.Max(face[(int)lid], doze.Closed * rule.limit);
            }
        }
    }
}
