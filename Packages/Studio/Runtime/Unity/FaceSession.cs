using System;
using UnityEngine;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    public sealed partial class FaceSession : IDisposable
    {
        public readonly FaceMotion Motion = new FaceMotion();
        // Both follow the performer and move on to the next model.
        public TorsoMotion Torso { get; private set; } = new TorsoMotion();
        public FaceCamera Camera { get; private set; } = new FaceCamera();
        public readonly ArmStudy Study;
        public HandSettings Fingers => Motion.Profile.fingers;
        public readonly FaceRig Rig;
        public bool Webcam { get; private set; }
        public bool Active { get; private set; }
        public string Message { get; private set; } = "";
        public float Rate { get; private set; }
        public double Latency { get; private set; }
        readonly FaceStore store;
        readonly string avatar;
        readonly FaceCalibration[] performer = new FaceCalibration[2];
        readonly float[] sample = new float[FaceGeometry.SampleSize];
        IClock clock;
        string PerformerId => Webcam ? "performer-webcam" : "performer-synthetic";
        long sequence;
        double syntheticTime = -1, start, statsTime, captureStart;
        int frames;
        FaceCapture capture;
        SpatialCalibration space;
        public int Guide { get; private set; }
        int position;
        int[] Steps => FaceCapture.Guides[Guide];
        public int Stage => Steps[position];
        public int GuidePosition => position;
        public int GuideLength => Steps.Length;
        // The step that was last saved or skipped, and whether it was the last one of its guide.
        public int LastStep { get; private set; }
        public bool GuideFinished { get; private set; }
        public bool CanRestore => store.HasPrevious(PerformerId);

        void Leave()
        {
            LastStep = Stage;
            GuideFinished = position + 1 == Steps.Length;
        }
        public bool CenteringGaze => capture?.GazeOnly == true;
        public int CaptureCount => capture?.Count ?? 0;

        public void SelectStep(int index)
        {
            if (!Calibrating && index >= 0 && index < Steps.Length) position = index;
        }

        public void SelectGuide(int guide)
        {
            if (Calibrating || guide < 0 || guide >= FaceCapture.Guides.Length) return;
            Guide = guide;
            position = 0;
            Message = "";
        }

        public void Skip()
        {
            if (Calibrating) return;
            Leave();
            position = (position + 1) % Steps.Length;
            Message = "Skipped - settings kept";
        }

        public void CancelCapture()
        {
            capture = null;
            Message = "Cancelled - settings kept";
        }

        public void RestorePrevious()
        {
            if (!Calibrating) Message = store.RestorePerformer(PerformerId, Motion);
        }
        public bool Demo = true;
        public bool SimulateLoss;
        public C Selected = C.EyeBlinkLeft;
        public float TestValue;
        public bool Calibrating => capture != null;

        public FaceSession(IAvatarBinding model, Vector3 forward, IClock clock, FaceStore store, string character = null)
        {
            this.clock = clock;
            this.store = store;
            Study = new ArmStudy(store);
            Rig = new FaceRig(model, forward);
            avatar = string.IsNullOrEmpty(model.Identity) ? null : "avatar-" + model.Identity;
            this.character = string.IsNullOrEmpty(character) ? null : "avatar-character-" + character;
            if (avatar != null) Message = ReadSettings();
            ModelMessage = Message;
            RememberProfile();
            Rig.Bind(Motion.Profile);
        }

        public void Open()
        {
            Active = true;
            SelectSource(false);
        }

        // Continues the running input of another model. The camera never closes, and the seated center,
        // calibration and current expression stay. Unfinished captures end with the old model.
        public void Take(FaceSession from)
        {
            if (from.Study.Busy) from.Study.Stop();
            Camera.Dispose();
            // Every clock starts at zero, so all timestamps need the one they were taken with.
            clock = from.clock;
            (Camera, from.Camera) = (from.Camera, new FaceCamera());
            (Torso, from.Torso) = (from.Torso, new TorsoMotion());
            Motion.Continue(from.Motion);
            Array.Copy(from.performer, performer, performer.Length);
            Webcam = from.Webcam;
            performer[Webcam ? 1 : 0] = Motion.Calibration;
            Paused = from.Paused;
            InputDevice = from.InputDevice;
            PausedDevice = from.PausedDevice;
            Guide = from.Guide;
            position = from.position;
            Rate = from.Rate;
            Latency = from.Latency;
            frames = from.frames;
            statsTime = from.statsTime;
            start = from.start;
            Message = "";
            Active = from.Active;
            from.Active = false;
            ticked = from.ticked;
            settled = clock.Now + SettleTime;
        }

        // Loading a model and drawing it for the first time block the application. So do the dialogs of Unity,
        // at any time and for as long as the user reads.
        const double SettleTime = 2, LongFrame = .1, BlockedFrame = 1;
        double ticked, settled, received = -1;

        void SkipLongFrame(double now)
        {
            double gap = now - ticked;
            ticked = now;
            if (gap < (now < settled ? LongFrame : BlockedFrame)) return;
            Motion.Skip(gap);
            Camera.Skip(gap);
        }

        // True once the trackers have seen the performer after this moment.
        public bool Followed(double since) => !Active || !Webcam || !Camera.Active ||
            (received > since && (!Camera.PoseEnabled || Camera.PoseStats.Error != null || Camera.Pose.Time > since));

        public void SelectSource(bool webcam)
        {
            Camera.Stop();
            int previous = Webcam ? 1 : 0;
            if (performer[previous] != null) performer[previous] = Motion.Calibration;
            Webcam = webcam;
            Motion.RequireSideCalibration = webcam;
            int index = Webcam ? 1 : 0;
            Message = "";
            if (performer[index] == null)
            {
                Motion.Calibration = new FaceCalibration();
                Message = store.Load(PerformerId, Motion);
                performer[index] = Motion.Calibration;
            }
            else Motion.Calibration = performer[index];
            position = 0;
            SimulateLoss = false;
            Restart();
        }

        void Restart()
        {
            if (Study.Busy) Study.Stop();
            Paused = false;
            InputDevice = PausedDevice = null;
            space?.Interrupt();
            Motion.Reset();
            Rig.Map.ResetRebound();
            Torso.Reset();
            frames = 0;
            Rate = 0;
            Latency = 0;
            capture = null;
            syntheticTime = -1;
            start = statsTime = ticked = clock.Now;
        }

        public void Reset()
        {
            Camera.Stop();
            Demo = false;
            TestValue = 0;
            SimulateLoss = false;
            position = 0;
            Restart();
            Message = "Neutral - settings kept";
        }

        public void Close()
        {
            Reset();
            Active = false;
            Rig.Reset();
        }

        public void Dispose()
        {
            if (Study.Busy) Study.Stop();
            Active = false;
            capture = null;
            space?.Cancel();
            space = null;
            Torso.Reset();
            Camera.Dispose();
        }

        bool Synthetic(double now)
        {
            if (now - syntheticTime < 1d / 60) return false;
            syntheticTime = now;
            Array.Clear(sample, 0, sample.Length);
            if (capture != null) FaceCapture.Simulate(capture.Step, sample, .8f);
            else if (!Demo && FaceMotion.Active(Selected)) sample[(int)Selected] = TestValue;
            else
            {
                float t = (float)(now - start);
                int pose = (int)(t / 1.5f) % FaceCapture.Steps.Length;
                FaceCapture.Simulate(pose, sample, Mathf.Sin(t % 1.5f * Mathf.PI / 1.5f) * .9f);
                sample[(int)C.Yaw] = Mathf.Sin(t * 1.4f) * 24;
                sample[(int)C.Pitch] = Mathf.Sin(t * 1.7f) * 12;
                sample[(int)C.Roll] = Mathf.Sin(t * 2.1f) * 9;
                float look = Mathf.Sin(t * 2);
                sample[(int)C.EyeLookInLeft] = sample[(int)C.EyeLookOutRight] = Mathf.Max(0, look);
                sample[(int)C.EyeLookOutLeft] = sample[(int)C.EyeLookInRight] = Mathf.Max(0, -look);
            }
            return true;
        }

        public void Tick(float dt)
        {
            if (!Active) return;
            double now = clock.Now;
            SkipLongFrame(now);
            if (capture != null && now - captureStart > 4)
            {
                Message = "Retry recommended - no stable samples";
                capture = null;
            }
            if (Webcam)
            {
                if (Camera.Tick(now, sample, out long id, out double time, out bool valid))
                    Receive(id, time, now, valid);
            }
            else if (Synthetic(now)) Receive(++sequence, now, now, !SimulateLoss);
            if (now - statsTime >= 1)
            {
                Rate = (float)(frames / (now - statsTime));
                frames = 0;
                statsTime = now;
            }
            Motion.Tick(now, dt);
            Rig.Map.TickRebound(Motion, dt);
            if (Webcam && Camera.Active && Camera.PoseEnabled)
                Torso.Tick(Camera.Pose, now, dt, Motion.MirrorMotion, Camera.Aspect);
            else if (Torso.Calibrated || Torso.Calibrating || Torso.Shoulders)
                Torso.Reset();
        }

        public void BindSpace(HumanoidHands hands, string previous = null)
        {
            hands?.BindSpace(store, avatar, string.IsNullOrEmpty(previous) ? null : "avatar-" + previous);
            space?.Cancel();
            space = hands?.Space;
        }
        public double Now => clock.Now;

        public void ApplyHands(HumanoidHands hands, float dt)
        {
            if (hands.Surface != null)
            {
                var adjust = Motion.Profile.surface;
                hands.Surface.CheekSpread = adjust.cheekSpread;
                hands.Surface.FaceLift = adjust.faceLift;
                hands.Surface.ShoulderSpread = adjust.shoulderSpread;
                hands.Surface.ShoulderLift = adjust.shoulderLift;
            }
            hands.Relax();
            if (Study.Playing)
            {
                Study.Replay(this,hands);
                return;
            }
            hands.Space?.Tick(clock.Now);
            if (!Active || !Webcam || !Camera.Active || !Camera.PoseEnabled || !Camera.HandsEnabled ||
                !Torso.Enabled || !Motion.Profile.arms.Active || hands.Manual)
                hands.Space?.Interrupt();
            double now = clock.Now;
            if (Active && Webcam && Camera.Active && Camera.PoseEnabled)
            {
                float Angle(C channel) => Motion.Raw[(int)channel] - Motion.Calibration.neutral[(int)channel];
                float sign = Motion.MirrorMotion ? -1 : 1;
                hands.PerformerHead = Motion.State == FaceState.Live
                    ? Quaternion.Euler(Angle(C.Pitch), sign*Angle(C.Yaw), sign*Angle(C.Roll))
                    : Rig.Head.Actual;
                hands.Track(Camera.Pose, now, Torso, Motion.MirrorMotion, Motion.Profile.arms, dt,
                    Camera.HandsEnabled ? Camera.Hands : null, Fingers, aspect:Camera.Aspect,
                    basicHands:!hands.UnifiedEnabled && hands.Space?.Draft == null);
            }
            else hands.Tick(dt);
            if (Study.Recording) Study.Capture(this,hands,now,dt);
        }

        void Receive(long id, double time, double now, bool valid)
        {
            Latency = (now - time) * 1000;
            // Collect the performer's natural expression before applying expression suppression.
            if (Webcam && valid && capture?.Step != 0) FaceCapture.FilterGeometry(sample, Motion.Calibration);
            if (!Motion.Accept(Motion.Session, id, time, now, valid ? sample : null)) return;
            frames++;
            received = time;
            if (capture == null || time < captureStart + .35) return;
            if (!capture.Add(time, sample, 1))
            {
                capture = null;
                Message = "Retry recommended - interrupted";
                return;
            }
            if (now - captureStart < 1.15 || capture.Count < 10) return;
            var next = capture.Finish(Motion.Calibration);
            var completed = capture;
            capture = null;
            if (next == null)
            {
                Message = "Retry recommended - " + (completed.Feedback ?? "hold steady");
                return;
            }
            var saved = store.CommitPerformer(PerformerId, Motion, next, completed.GazeOnly);
            if (saved != FaceStore.Saved)
            {
                Message = "Retry recommended - " + saved;
                return;
            }
            if (completed.GazeOnly)
            {
                Message = "Gaze center saved";
                return;
            }
            Message = $"Success - {FaceCapture.Steps[completed.Step]} saved";
            if (completed.Feedback != null) Message += ". " + completed.Feedback;
            Leave();
            if (Guide == 1 && position + 1 < Steps.Length) position++;
        }

        public void BeginGaze()
        {
            if (Calibrating || !Active) return;
            if (Webcam && !Camera.Active) { Message = "Start camera first"; return; }
            capture = new FaceCapture(0, Webcam, true);
            captureStart = clock.Now;
            Message = "Eyes open, look straight ahead";
        }

        public void BeginCapture(int step)
        {
            if (!Active || (Webcam && !Camera.Active)) { Message = "Start camera first"; return; }
            if (step < 0 || step >= FaceCapture.Steps.Length) return;
            if (Webcam && FaceCapture.Derived(step) && !Motion.Calibration.sideNeutral)
            {
                Message = "Run Neutral first";
                return;
            }
            if (Calibrating) return;
            int selected = Array.IndexOf(Steps, step);
            if (selected < 0) return;
            position = selected;
            capture = new FaceCapture(step, Webcam);
            captureStart = clock.Now;
            Message = "Hold " + FaceCapture.Steps[step];
        }

        public void Remap(params (C channel, string key)[] changes)
        {
            foreach (var (channel, key) in changes) Motion.Profile.rules[(int)channel].key = key;
            Rig.Bind(Motion.Profile);
            Message = Rig.Map.Labels[(int)changes[0].channel];
        }

        public void Save(bool mapping)
        {
            if (mapping)
            {
                SaveModel();
                Message = ModelMessage;
            }
            else Message = store.Save(PerformerId, Motion);
        }

        public void Load(bool mapping)
        {
            if (mapping) { LoadModel(); return; }
            capture = null;
            Message = store.Load(PerformerId, Motion);
        }
    }
}
