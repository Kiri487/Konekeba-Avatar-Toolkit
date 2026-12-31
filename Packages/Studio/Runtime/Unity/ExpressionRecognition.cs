using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Switches expressions on when the performer makes a recorded face. Whatever is switched by hand goes first.
    public partial class AvatarPreview
    {
        readonly FaceChooser chooser = new FaceChooser();
        readonly List<FaceSample> samples = new List<FaceSample>();
        Expression recognized;
        FaceRecorder recorder;
        double recordedFrame;

        // Switched on by the face, not by hand.
        public bool IsRecognized(Expression expression) => expression != null && recognized == expression;
        public float Likeness(Expression expression) => chooser.Likeness(expression.sample);
        public bool MustRelax(Expression expression) => chooser.Waits(expression.sample);
        public bool SeesFace => TrackingFace?.Active == true && TrackingFace.Motion.State == FaceState.Live;

        // The last recording, also after it ended.
        public Expression RecordedFor { get; private set; }
        public FaceRecording? Recording => recorder?.Step;
        public float RecordingLeft => recorder?.Left ?? 0;
        public bool RecordingFace => recorder?.Busy == true;
        // Others that would be hard to tell apart.
        public IEnumerable<Expression> Twins(Expression expression) => !expression.sample.Recorded ? Enumerable.Empty<Expression>() :
            Expressions.Where(e => e != expression && e.sample.Recorded &&
                (e.sample.Resembles(expression.sample) || expression.sample.Resembles(e.sample)));

        public bool RecordFace(Expression expression)
        {
            if (!Knows(expression) || !SeesFace) return false;
            // The performer should see the own face followed, and can try the result right away.
            ClearExpressions();
            (recorder, RecordedFor, recordedFrame) = (new FaceRecorder(), expression, -1);
            return true;
        }

        public void CancelRecording() => (recorder, RecordedFor) = (null, null);

        public void ForgetFace(Expression expression)
        {
            if (!Knows(expression)) return;
            CancelRecording();
            expression.sample = new FaceSample();
            SaveWardrobe();
        }

        // One that is switched off keeps its recording.
        public void SetRecognized(Expression expression, bool on)
        {
            if (!Knows(expression) || expression.sample.off == !on) return;
            expression.sample.off = !on;
            SaveLater();
        }

        public void SetTrigger(Expression expression, float enter)
        {
            if (!Knows(expression) || float.IsNaN(enter)) return;
            expression.sample.enter = Mathf.Clamp01(enter);
            SaveLater();
        }

        void TickRecognition(float dt)
        {
            var motion = TrackingFace.Motion;
            if (recorder?.Busy == true) TickRecording(motion, dt);
            // Already off, or on another character: taken off by hand.
            if (recognized != null && !IsOn(recognized))
            {
                recognized = null;
                chooser.Cancel();
            }
            // A short gap in tracking changes nothing.
            if (TrackingFace.Active && motion.State == FaceState.Holding) return;
            samples.Clear();
            if (SeesFace)
                foreach (var expression in Expressions)
                    if (expression.sample.Recorded) samples.Add(expression.sample);
            if (samples.Count == 0)
            {
                chooser.Reset();
                Recognize(null);
                return;
            }
            bool speaking = chooser.Speaks(motion.Raw[(int)FaceChannel.JawOpen],
                voice?.State == VoiceState.Live ? voice.Meter.Speaking : (bool?)null, dt);
            bool byHand = false;
            foreach (var expression in Expressions) byHand |= expression != recognized && IsOn(expression);
            chooser.Tick(samples, motion.Raw, speaking, !byHand && !RecordingFace, dt);
            Expression found = null;
            if (chooser.Current != null)
                foreach (var expression in Expressions) if (expression.sample == chooser.Current) found = expression;
            Recognize(found);
        }

        void Recognize(Expression expression)
        {
            if (expression == recognized) return;
            if (recognized != null) mixer.Set(recognized, false);
            recognized = expression;
            if (expression != null) mixer.Set(expression, true);
        }

        void TickRecording(FaceMotion motion, float dt)
        {
            if (!Knows(RecordedFor)) { CancelRecording(); return; }
            bool fresh = SeesFace && motion.Last != recordedFrame;
            recordedFrame = motion.Last;
            recorder.Tick(dt, fresh ? motion.Raw : null, SeesFace);
            if (recorder.Step != FaceRecording.Done) return;
            (recorder.Result.sense, recorder.Result.enter) = (RecordedFor.sample.sense, RecordedFor.sample.enter);
            RecordedFor.sample = recorder.Result;
            chooser.Recorded(RecordedFor.sample);
            SaveWardrobe();
        }
    }
}
