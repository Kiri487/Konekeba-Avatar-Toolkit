using System;
using System.Collections.Generic;

namespace Studio
{
    // Decides which recorded face the performer makes. Waits a moment before every change, so it does not flicker.
    public sealed class FaceChooser
    {
        public const float Wait = .3f;
        const float Smooth = .08f, Close = .001f, Unsure = 1, Better = .1f, SpeechHold = .5f, JawMoves = .035f;

        sealed class State
        {
            public float Likeness, Unsure;
            // Off after it was taken off by hand, until the face was let go once.
            public bool Ready = true;
        }

        readonly Dictionary<FaceSample, State> states = new Dictionary<FaceSample, State>();
        readonly List<FaceSample> gone = new List<FaceSample>();
        FaceSample next;
        float nextFor, leaving, jaw = -1, jawMoves, speech;

        public FaceSample Current { get; private set; }
        public float Likeness(FaceSample sample) => sample != null && states.TryGetValue(sample, out var state) ? state.Likeness : 0;

        // It has to be let go once before it can switch anything.
        public bool Waits(FaceSample sample) => sample != null && states.TryGetValue(sample, out var state) && !state.Ready;

        public void Reset()
        {
            states.Clear();
            Drop();
            (jaw, jawMoves, speech) = (-1, 0, 0);
        }

        // Taken off by hand. A face that is still being made must not bring it back.
        public void Cancel()
        {
            foreach (var state in states.Values) state.Ready = false;
            Drop();
        }

        // Just recorded, so the face is still being made. It has to be let go once.
        public void Recorded(FaceSample sample) => states[sample] = new State { Likeness = 1, Ready = false };

        void Drop()
        {
            Current = next = null;
            nextFor = leaving = 0;
        }

        // Without a microphone, a jaw that keeps moving means speech.
        public bool Speaks(float jawOpen, bool? voice, float dt)
        {
            if (jaw < 0) jaw = jawOpen;
            jaw += (jawOpen - jaw) * Ease(dt, .25f);
            jawMoves += (Math.Abs(jawOpen - jaw) - jawMoves) * Ease(dt, .25f);
            speech = voice ?? jawMoves > JawMoves ? SpeechHold : Math.Max(0, speech - dt);
            return speech > 0;
        }

        static float Ease(float dt, float time) => 1 - (float)Math.Exp(-dt / time);

        public void Tick(IReadOnlyList<FaceSample> samples, float[] now, bool speaking, bool free, float dt)
        {
            gone.Clear();
            foreach (var known in states.Keys) if (!Contains(samples, known)) gone.Add(known);
            foreach (var old in gone) states.Remove(old);
            if (Current != null && (Current.off || !states.ContainsKey(Current))) Drop();

            FaceSample best = null;
            float lead = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                if (!states.TryGetValue(sample, out var state)) states[sample] = state = new State();
                var seen = sample.Likeness(now, speaking);
                state.Unsure = seen == null ? state.Unsure + dt : 0;
                // Talking hides the mouth. What was there may stay for a moment, but nothing new begins.
                if (seen != null || state.Unsure > Unsure)
                {
                    float target = seen ?? 0;
                    state.Likeness += (target - state.Likeness) * Ease(dt, Smooth);
                    // Smoothing alone never quite gets there, and then a level of 100 % could not be reached.
                    if (Math.Abs(target - state.Likeness) < Close) state.Likeness = target;
                }
                if (state.Likeness < sample.Leave) state.Ready = true;
                float above = state.Likeness - sample.Enter;
                if (seen == null || sample.off || !state.Ready || above < 0 || (best != null && above <= lead)) continue;
                (best, lead) = (sample, above);
            }
            if (!free) { Cancel(); return; }

            if (Current != null)
            {
                leaving = states[Current].Likeness < Current.Leave ? leaving + dt : 0;
                if (leaving >= Wait) Drop();
                else if (best != null && lead < states[Current].Likeness - Current.Enter + Better) best = null;
            }
            if (best == null || best == Current) { (next, nextFor) = (null, 0); return; }
            nextFor = best == next ? nextFor + dt : 0;
            next = best;
            if (nextFor < Wait) return;
            Drop();
            Current = best;
        }

        static bool Contains(IReadOnlyList<FaceSample> samples, FaceSample sample)
        {
            for (int i = 0; i < samples.Count; i++) if (samples[i] == sample) return true;
            return false;
        }
    }
}
