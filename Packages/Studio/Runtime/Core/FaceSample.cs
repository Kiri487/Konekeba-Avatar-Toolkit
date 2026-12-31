using System;

namespace Studio
{
    // One face of the performer, recorded together with the resting face right before it. Only numbers, no picture.
    [Serializable]
    public sealed class FaceSample
    {
        // Empty until recorded.
        public float[] rest = Array.Empty<float>(), face = Array.Empty<float>();
        // Only read, from files of 0.1.0: how little of the face is already enough, 0 to 1.
        public float sense = .5f;
        // How alike the face must be before it counts, 0 to 1. Below 0 until it was set.
        public float enter = -1;
        // Kept, but switches nothing.
        public bool off;

        // A channel that changed less belongs to chance, not to this face.
        const float Involved = .1f, Weight = .35f;
        // Below this the face can hardly be told from the resting one.
        const float Least = .25f, LeastSpeaking = .2f, ShareSpeaking = .3f;
        public const float Twin = .55f;

        public bool Recorded => face?.Length == FaceMotion.Size;
        public float Enter => enter >= 0 ? enter : .85f - .5f * sense;
        // Never below the resting face, or a low level would hold on to its expression for good.
        public float Leave => Math.Max(Enter - .15f, Enter / 2);
        // Tells it from the resting face, also with the mouth busy talking.
        public bool Clear => Recorded && Math.Sqrt(Size(false)) >= Least;
        public bool WorksSpeaking => Recorded && Certain(true, Size(true));

        public bool Valid()
        {
            if (!(sense >= 0 && sense <= 1) || !(enter <= 1) || rest == null || face == null || rest.Length != face.Length) return false;
            return face.Length == 0 || (face.Length == FaceMotion.Size && FaceMotion.Valid(rest) && FaceMotion.Valid(face));
        }

        public FaceSample Copy() => new FaceSample { rest = (float[])rest.Clone(), face = (float[])face.Clone(), sense = sense, enter = enter, off = off };

        // The gaze and the head move all the time and say nothing about the face.
        static bool Used(int i) => i < FaceMotion.Geometry && FaceMotion.Active((FaceChannel)i) && !FaceMotion.Gaze(i);
        static bool Mouth(int i) => i >= (int)FaceChannel.JawForward && i <= (int)FaceChannel.MouthUpperUpRight;
        static bool Blink(int i) => i == (int)FaceChannel.EyeBlinkLeft || i == (int)FaceChannel.EyeBlinkRight;

        float Size(bool speaking)
        {
            float sum = 0;
            for (int i = 0; i < FaceMotion.Size; i++)
            {
                if (!Used(i) || (speaking && Mouth(i))) continue;
                float change = face[i] - rest[i];
                if (Math.Abs(change) >= Involved) sum += change * change;
            }
            return sum;
        }

        bool Certain(bool speaking, float size) => !speaking ||
            (Math.Sqrt(size) >= LeastSpeaking && size >= ShareSpeaking * Size(false));

        // 0 for the resting face, 1 for this one. Without a value when too little of it can be seen while speaking.
        public float? Likeness(float[] now, bool speaking) => Compare(now, null, speaking);

        // Whether another face would be taken for this one.
        public bool Resembles(FaceSample other) => Compare(other.face, other.rest, false) >= Twin;

        float? Compare(float[] now, float[] nowRest, bool speaking)
        {
            float size = Size(speaking);
            if (size == 0 || !Certain(speaking, size)) return null;
            float away = 0;
            for (int i = 0; i < FaceMotion.Size; i++)
            {
                if (!Used(i) || (speaking && Mouth(i))) continue;
                float change = face[i] - rest[i];
                float value = now[i] - (nowRest?[i] ?? rest[i]);
                float missing = change - value;
                if (Math.Abs(change) >= Involved)
                {
                    // More of the same is still the same face.
                    if (missing * change > 0) away += missing * missing;
                }
                else if (!Blink(i))
                {
                    float extra = Math.Max(0, Math.Abs(missing) - Involved);
                    away += Weight * extra * extra;
                }
            }
            return FaceMotion.Clamp(1 - (float)Math.Sqrt(away / size));
        }
    }

    public enum FaceRecording { Relax, HoldRest, Prepare, HoldFace, Done, Lost, Restless, Faint }

    // Leads through one recording: first the resting face, then the expression.
    public sealed class FaceRecorder
    {
        static readonly float[] Lengths = { 2, 1, 2.5f, 2 };
        const int LeastFrames = 8;
        readonly float[] sum = new float[FaceMotion.Size], squares = new float[FaceMotion.Size];
        float[] rest;
        float spent, unseen;
        int count;

        public FaceRecording Step { get; private set; }
        public bool Busy => Step < FaceRecording.Done;
        public float Left => Busy ? Lengths[(int)Step] - spent : 0;
        public FaceSample Result { get; private set; }

        // Values only when a new frame arrived.
        public void Tick(float dt, float[] fresh, bool seen)
        {
            if (!Busy) return;
            unseen = seen ? 0 : unseen + dt;
            if (unseen > .7f) { Step = FaceRecording.Lost; return; }
            bool holding = Step == FaceRecording.HoldRest || Step == FaceRecording.HoldFace;
            if (holding && seen && fresh != null)
            {
                count++;
                for (int i = 0; i < sum.Length; i++)
                {
                    sum[i] += fresh[i];
                    squares[i] += fresh[i] * fresh[i];
                }
            }
            spent += dt;
            if (spent < Lengths[(int)Step]) return;
            if (holding && count < LeastFrames) { Step = FaceRecording.Lost; return; }
            spent = 0;
            if (Step == FaceRecording.HoldFace) { Finish(); return; }
            if (holding) rest = Mean(out _);
            count = 0;
            Array.Clear(sum, 0, sum.Length);
            Array.Clear(squares, 0, squares.Length);
            Step++;
        }

        float[] Mean(out float spread)
        {
            var mean = new float[FaceMotion.Size];
            spread = 0;
            for (int i = 0; i < mean.Length; i++)
            {
                float value = sum[i] / count;
                mean[i] = (float)Math.Round(value, 4);
                bool blink = i == (int)FaceChannel.EyeBlinkLeft || i == (int)FaceChannel.EyeBlinkRight;
                if (i < FaceMotion.Geometry && !FaceMotion.Gaze(i) && !blink) spread += Math.Max(0, squares[i] / count - value * value);
            }
            spread = (float)Math.Sqrt(spread);
            return mean;
        }

        void Finish()
        {
            var sample = new FaceSample { rest = rest, face = Mean(out float spread) };
            if (!sample.Valid() || !sample.Clear) { Step = FaceRecording.Faint; return; }
            float size = 0;
            for (int i = 0; i < FaceMotion.Geometry; i++)
                if (!FaceMotion.Gaze(i)) size += (sample.face[i] - rest[i]) * (sample.face[i] - rest[i]);
            if (spread > .5f * Math.Sqrt(size)) { Step = FaceRecording.Restless; return; }
            Result = sample;
            Step = FaceRecording.Done;
        }
    }
}
