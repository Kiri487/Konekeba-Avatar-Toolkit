using System;
using System.Linq;
using NUnit.Framework;
using C = Studio.FaceChannel;

namespace Studio.Validation.Tests
{
    public class FaceSampleTests
    {
        static float[] Face(params (C channel, float value)[] values)
        {
            var face = new float[FaceMotion.Size];
            face[(int)C.EyeSquintLeft] = face[(int)C.EyeSquintRight] = .2f;
            foreach (var (channel, value) in values) face[(int)channel] = value;
            return face;
        }

        static float[] Smile(float value = .6f) => Face((C.MouthSmileLeft, value), (C.MouthSmileRight, value));
        static float[] Brows(float value = .5f) => Face((C.BrowInnerUp, value), (C.BrowOuterUpLeft, value), (C.BrowOuterUpRight, value));
        static FaceSample Record(float[] face) => new FaceSample { rest = Face(), face = face };

        [Test] public void LikenessGrowsFromTheRestingFaceToTheRecordedOne()
        {
            var smile = Record(Smile());
            Assert.True(smile.Valid() && smile.Clear);
            Assert.AreEqual(0, smile.Likeness(Face(), false).Value, .01f);
            Assert.AreEqual(.5f, smile.Likeness(Smile(.3f), false).Value, .02f);
            Assert.AreEqual(1, smile.Likeness(Smile(), false).Value, .01f);
            Assert.AreEqual(1, smile.Likeness(Smile(.9f), false).Value, .01f, "More of it is the same face");
            Assert.AreEqual(0, smile.Likeness(Brows(), false).Value, .01f);
            var blinking = Smile();
            blinking[(int)C.EyeBlinkLeft] = blinking[(int)C.EyeBlinkRight] = 1;
            blinking[(int)C.Yaw] = 30;
            blinking[(int)C.EyeLookInLeft] = 1;
            Assert.AreEqual(1, smile.Likeness(blinking, false).Value, .01f, "Blinking, gaze and head do not matter");
            Assert.False(Record(Smile(.12f)).Clear);
            Assert.True(smile.Resembles(Record(Smile(.5f))));
            Assert.False(smile.Resembles(Record(Brows())));
        }

        [Test] public void SpeechHidesTheMouthOnly()
        {
            FaceSample smile = Record(Smile()), brows = Record(Brows());
            Assert.False(smile.WorksSpeaking);
            Assert.True(brows.WorksSpeaking);
            Assert.IsNull(smile.Likeness(Smile(), true));
            var talking = Brows();
            talking[(int)C.JawOpen] = .7f;
            talking[(int)C.MouthFunnel] = .6f;
            Assert.Less(brows.Likeness(talking, false).Value, .9f);
            Assert.AreEqual(1, brows.Likeness(talking, true).Value, .01f);
        }

        [Test] public void TheTriggerLevelGoesAllTheWayAndOldFilesKeepTheirs()
        {
            foreach (float level in new[] { 0f, .1f, 1f })
            {
                var sample = Record(Smile());
                sample.enter = level;
                Assert.True(sample.Valid());
                Assert.AreEqual(level, sample.Enter);
                Assert.AreEqual(level, UnityEngine.JsonUtility.FromJson<FaceSample>(UnityEngine.JsonUtility.ToJson(sample.Copy())).Enter);
            }
            foreach (var (sense, level) in new[] { (0f, .85f), (.5f, .6f), (1f, .35f) })
                Assert.AreEqual(level, UnityEngine.JsonUtility.FromJson<Holder>("{\"sample\":{\"sense\":" + sense.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}").sample.Enter, .0001f);
            var always = Record(Smile());
            always.enter = 0;
            var chooser = new FaceChooser();
            Run(chooser, new[] { always }, Face(), 1);
            Assert.AreSame(always, chooser.Current, "0 means always");
        }

        [Test] public void EveryLevelCanBeReachedAndLetGoAgain([Values(.01f, .15f, .16f, .3f, .99f, 1f)] float level, [Values(30, 60)] int rate)
        {
            var sample = Record(Smile());
            sample.enter = level;
            var one = new[] { sample };
            var chooser = new FaceChooser();
            void For(float[] now, float seconds)
            {
                for (int i = 0; i < seconds * rate; i++) chooser.Tick(one, now, false, true, 1f / rate);
            }
            for (int again = 0; again < 2; again++)
            {
                For(Face(), 2);
                Assert.IsNull(chooser.Current, "Let go");
                For(Smile(), 2);
                Assert.AreSame(sample, chooser.Current, "Reached");
            }
            chooser.Cancel();
            For(Face(), 2);
            For(Smile(), 2);
            Assert.AreSame(sample, chooser.Current, "Ready again after it was taken off by hand");
            Assert.AreEqual(Math.Max(level - .15f, level / 2), sample.Leave, .0001f);
        }

        [Serializable] sealed class Holder { public FaceSample sample = new FaceSample(); }

        static void Run(FaceChooser chooser, FaceSample[] samples, float[] now, float seconds, bool speaking = false, bool free = true)
        {
            for (int i = 0; i < seconds * 60; i++) chooser.Tick(samples, now, speaking, free, 1 / 60f);
        }

        [Test] public void AFaceHasToLastBeforeAnythingChanges()
        {
            FaceSample smile = Record(Smile()), brows = Record(Brows());
            var both = new[] { smile, brows };
            var chooser = new FaceChooser();
            Run(chooser, both, Face(), 1);
            Run(chooser, both, Smile(), .2f);
            Assert.IsNull(chooser.Current);
            Run(chooser, both, Face(), .3f);
            Assert.IsNull(chooser.Current);
            Run(chooser, both, Smile(), 1);
            Assert.AreSame(smile, chooser.Current);
            Run(chooser, both, Face(), .15f);
            Run(chooser, both, Smile(), .3f);
            Assert.AreSame(smile, chooser.Current, "A short drop does not end it");
            // Between both limits nothing changes in either direction.
            Run(chooser, both, Smile(.6f * (smile.Enter - .07f)), 1);
            Assert.AreSame(smile, chooser.Current);
            Run(chooser, both, Brows(), 1);
            Assert.AreSame(brows, chooser.Current);
            Run(chooser, both, Face(), 1);
            Assert.IsNull(chooser.Current);
            Run(chooser, both, Smile(.6f * (smile.Enter - .07f)), 1);
            Assert.IsNull(chooser.Current);
            smile.enter = .35f;
            Run(chooser, both, Smile(.36f), 1);
            Assert.AreSame(smile, chooser.Current, "Less is enough");
        }

        [Test] public void AfterCancellingTheFaceMustBeLetGoOnce()
        {
            var smile = new[] { Record(Smile()) };
            var chooser = new FaceChooser();
            Run(chooser, smile, Smile(), 1);
            chooser.Cancel();
            Run(chooser, smile, Smile(), 2);
            Assert.IsNull(chooser.Current);
            Run(chooser, smile, Face(), .5f);
            Run(chooser, smile, Smile(), 1);
            Assert.NotNull(chooser.Current);
            Run(chooser, smile, Smile(), .1f, free: false);
            Assert.IsNull(chooser.Current);
            Run(chooser, smile, Smile(), 2);
            Assert.IsNull(chooser.Current);
            Run(chooser, Array.Empty<FaceSample>(), Smile(), .1f);
            Assert.AreEqual(0, chooser.Likeness(smile[0]));
        }

        [Test] public void ANewRecordingWaitsAndOneSwitchedOffOnlyShows()
        {
            var smile = new[] { Record(Smile()) };
            var chooser = new FaceChooser();
            chooser.Recorded(smile[0]);
            Run(chooser, smile, Smile(), 2);
            Assert.IsNull(chooser.Current);
            Run(chooser, smile, Face(), .5f);
            Run(chooser, smile, Smile(), 1);
            Assert.NotNull(chooser.Current);
            smile[0].off = true;
            Run(chooser, smile, Smile(), 1);
            Assert.IsNull(chooser.Current);
            Assert.Greater(chooser.Likeness(smile[0]), .9f);
            Assert.True(smile[0].Copy().off);
        }

        [Test] public void AMouthFaceIsNotBegunWhileSpeakingAndEndsAfterAMoment()
        {
            var smile = new[] { Record(Smile()) };
            var chooser = new FaceChooser();
            Run(chooser, smile, Smile(), 1, speaking: true);
            Assert.IsNull(chooser.Current);
            Run(chooser, smile, Smile(), 1);
            Run(chooser, smile, Smile(), .8f, speaking: true);
            Assert.NotNull(chooser.Current);
            Run(chooser, smile, Smile(), 1.2f, speaking: true);
            Assert.IsNull(chooser.Current);

            chooser = new FaceChooser();
            bool Jaw(Func<float, float> open, float seconds, bool? voice = null)
            {
                bool speaks = false;
                for (int i = 0; i < seconds * 60; i++) speaks = chooser.Speaks(open(i / 60f), voice, 1 / 60f);
                return speaks;
            }
            Assert.False(Jaw(_ => .1f, 1));
            Assert.True(Jaw(t => .2f + .2f * (float)Math.Sin(t * 25), 1), "Without a microphone the jaw tells");
            Assert.False(Jaw(_ => .4f, 2), "An open mouth is not speech");
            Assert.True(Jaw(_ => .4f, .1f, true));
            Assert.False(Jaw(t => .2f + .2f * (float)Math.Sin(t * 25), 1, false));
        }

        static FaceRecorder Record(Func<FaceRecording, float[]> face, Func<FaceRecording, bool> seen = null)
        {
            var recorder = new FaceRecorder();
            for (int i = 0; i < 60 * 20 && recorder.Busy; i++)
            {
                bool sees = seen?.Invoke(recorder.Step) ?? true;
                recorder.Tick(1 / 60f, sees && i % 2 == 0 ? face(recorder.Step) : null, sees);
            }
            return recorder;
        }

        [Test] public void ARecordingNeedsAVisibleClearAndSteadyFace()
        {
            float[] Good(FaceRecording step) => step < FaceRecording.Prepare ? Face() : Smile();
            var done = Record(Good);
            Assert.AreEqual(FaceRecording.Done, done.Step);
            Assert.True(done.Result.Valid());
            Assert.AreEqual(1, done.Result.Likeness(Smile(), false).Value, .01f);
            Assert.AreEqual(FaceRecording.Faint, Record(_ => Face()).Step);
            Assert.AreEqual(FaceRecording.Lost, Record(Good, step => step != FaceRecording.HoldFace).Step);
            int n = 0;
            Assert.AreEqual(FaceRecording.Restless, Record(step => step < FaceRecording.Prepare || n++ % 2 == 0 ? Face() : Smile(.9f)).Step);
            Assert.False(new FaceSample { rest = Face(), face = new float[3] }.Valid());
            Assert.True(new FaceSample().Valid());
            var copy = done.Result.Copy();
            copy.face[1] = 1;
            Assert.AreEqual(0, done.Result.face[1]);
        }
    }
}
