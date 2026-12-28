using System;
using System.IO;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class FaceStore
    {
        internal string ArmFolder => Path.Combine(root,"ArmTraces");
    }

    public enum ArmClips { Arms, Contact, Palms }

    // One study belongs to one preview. Only explicit controls can start it.
    public sealed class ArmStudy
    {
        static readonly string[] Tasks = {
            "雙手自然懸空不動", "雙手抬高不動", "慢慢伸展、收回",
            "快速揮手後停住", "雙手靠近、合掌、分開"
        };
        public string Folder { get; }
        static readonly string[] Contacts = {
            "右食指碰左肩", "右食指停在左肩前 15 公分",
            "右食指碰右臉頰", "右食指停在右臉前 15 公分", "左右手輪流揮過臉前，不碰臉"
        };
        static readonly string[] Palms = {
            "雙手合掌，左右移動", "雙手合掌，上下移動", "雙手合掌，前後移動",
            "快速合掌再分開，重複", "合掌後放下一隻手，左右輪流"
        };
        // File name prefixes, so clips from before a set existed keep their meaning.
        static readonly string[] Prefixes = { "", "C-", "P-" };
        public ArmClips Clips { get; private set; }
        public bool ContactClip => Clips == ArmClips.Contact;
        static string[] Names(ArmClips clips) =>
            clips == ArmClips.Contact ? Contacts : clips == ArmClips.Palms ? Palms : Tasks;

        static ArmClips Split(string name, out string stamp)
        {
            var clips = name.StartsWith(Prefixes[1],StringComparison.Ordinal) ? ArmClips.Contact :
                name.StartsWith(Prefixes[2],StringComparison.Ordinal) ? ArmClips.Palms : ArmClips.Arms;
            stamp = name.Substring(Prefixes[(int)clips].Length);
            return clips;
        }
        internal ArmStudy(FaceStore store) => Folder = store?.ArmFolder;
        public bool Recording { get; private set; }
        public bool Playing => reader != null;
        public bool Busy => Recording || Playing;
        public string Instruction => Busy ? T(Names(Clips)[Exercise]) : "";
        public string Status => status?.Text ?? "";
        Said status;
        string countdownPhase;
        int countdownSeconds;

        void Countdown(string phase, double remaining)
        {
            int seconds = Math.Max(0, (int)Math.Ceiling(remaining));
            if (phase == countdownPhase && seconds == countdownSeconds) return;
            countdownPhase = phase;
            countdownSeconds = seconds;
            status = new Said(() => F("{0} {1} 秒", T(phase), seconds));
        }

        public string Latest { get; private set; }
        public int Exercise { get; private set; }
        public int Saved { get; private set; }
        public double WristDifferenceMm => samples == 0 ? 0 : Math.Sqrt(squared/samples)*1000;
        public static string ClipLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var clips = Split(name,out name);
            if (name.Length != 26 || name[20] < '1' || name[20] > '5')
                return name;
            return $"{name.Substring(4,2)}/{name.Substring(6,2)} {name.Substring(9,2)}:{name.Substring(11,2)}:{name.Substring(13,2)} · {T(Names(clips)[name[20]-'1'])}";
        }
        ArmTrace.Writer writer;
        ArmTrace.Reader reader;
        HumanoidHands owner;
        FaceRig replayRig;
        double start, squared;
        int samples;
        bool mirror;
        float aspect;
        Quaternion oldHead;

        public static bool CanRecord(FaceSession s, HumanoidHands h) =>
            h != null && h.Tracking && !h.Manual && h.Space?.Draft == null &&
            s.Active && s.Webcam && s.Camera.Active && s.Camera.PoseEnabled && s.Camera.HandsEnabled &&
            s.Camera.PoseStats.Error == null && s.Camera.HandStats.Error == null &&
            s.Torso.Calibrated && s.Torso.Enabled && !s.Torso.Calibrating && s.Motion.Profile.arms.Active;

        public void Begin(FaceSession session, HumanoidHands hands, ArmClips clips = ArmClips.Arms)
        {
            if (Busy || !CanRecord(session,hands)) return;
            owner = hands;
            mirror = session.Motion.MirrorMotion;
            aspect = session.Camera.Aspect;
            Recording = true;
            Clips = clips;
            Saved = Exercise = 0;
            start = session.Now+3;
            Countdown("準備", 3);
        }

        internal void Capture(FaceSession session, HumanoidHands hands, double now, float dt)
        {
            if (!Recording) return;
            var camera = session.Camera;
            if (owner != hands || !CanRecord(session,hands) || mirror != session.Motion.MirrorMotion ||
                camera.Aspect != aspect)
            {
                Stop(() => T("追蹤或設定已變更，錄製中止"));
                return;
            }
            double t = now-start;
            if (t < 0) { Countdown("準備", -t); return; }
            var torso = session.Torso;
            try
            {
                if (t < ArmTrace.Seconds)
                {
                    writer ??= new ArmTrace.Writer(start,Exercise,mirror,aspect,torso.Upper.Width,torso.Center,
                        Clips != ArmClips.Arms,session.Motion.Profile.arms.smooth,session.Motion.Profile.neckShare);
                    writer.Add(now,dt,camera.Pose,camera.Hands,torso.Target,torso.Output,torso.Upper.Output,hands,session.Rig.Head.Actual);
                    string phase = !ContactClip || Exercise==4 ? "錄製中" : t<2 ? "靠近" : t<8 ? "保持" : "移開";
                    Countdown(phase, ArmTrace.Seconds-t);
                    return;
                }
                if (writer == null) throw new InvalidDataException();
                var bytes = writer.Finish();
                Validate(bytes);
                Directory.CreateDirectory(Folder);
                string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + (Exercise+1) + ".arms";
                name = Prefixes[(int)Clips] + name;
                using (var file = new FileStream(Path.Combine(Folder,name), FileMode.CreateNew,FileAccess.Write))
                    file.Write(bytes,0,bytes.Length);
                Latest = name;
                Saved++;
                writer = null;
                if (++Exercise == Tasks.Length) Stop(() => T("已完成五組錄製"));
                else
                {
                    start = session.Now+3;
                    Countdown("準備", 3);
                }
            }
            catch (Exception e) { Stop(() => T("錄製失敗，請檢查追蹤與磁碟 · ") + e.GetType().Name); }
        }

        static void Validate(byte[] bytes)
        {
            var check = new ArmTrace.Reader(bytes);
            while (check.ReadDue(ArmTrace.Seconds)) { }
            if (!check.Done) throw new InvalidDataException();
        }

        public string[] Files()
        {
            if (!Directory.Exists(Folder)) return Array.Empty<string>();
            var list = Directory.GetFiles(Folder,"*.arms");
            for (int i=0;i<list.Length;i++) list[i] = Path.GetFileName(list[i]);
            string Stamp(string name) { Split(name,out var stamp); return stamp; }
            Array.Sort(list,(a,b) => string.CompareOrdinal(Stamp(b),Stamp(a)));
            return list;
        }

        public void Play(FaceSession session, HumanoidHands hands, string name)
        {
            if (Busy || session.Camera.Active || hands == null || hands.Manual || hands.Space?.Draft != null ||
                (session.Active && !session.Webcam)) return;
            try
            {
                if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) ||
                    !name.EndsWith(".arms",StringComparison.Ordinal) || name.Contains(":"))
                    throw new InvalidDataException();
                byte[] bytes;
                using (var file = File.OpenRead(Path.Combine(Folder,name)))
                {
                    if (file.Length > ArmTrace.MaxBytes) throw new InvalidDataException();
                    using var input = new BinaryReader(file);
                    bytes = input.ReadBytes((int)file.Length);
                }
                Validate(bytes);
                reader = new ArmTrace.Reader(bytes);
                owner = hands;
                replayRig = session.Rig;
                // Without a breath left over from the last frame.
                replayRig.Rest(default, default);
                oldHead = hands.PerformerHead;
                hands.Select(HandPose.Reset);
                hands.PerformerHead = Quaternion.identity;
                start = session.Now;
                Exercise = reader.Exercise;
                Clips = Split(name,out _);
                samples = 0;
                squared = 0;
                Countdown("重播", ArmTrace.Seconds);
            }
            catch (Exception e) { Stop(() => T("無法讀取錄製檔 · ") + e.GetType().Name); }
        }

        internal void Replay(FaceSession session, HumanoidHands hands)
        {
            if (!Playing) return;
            if (session.Camera.Active || owner != hands || hands.Manual || hands.Space?.Draft != null)
            {
                Stop(() => T("重播中止"));
                return;
            }
            double elapsed = session.Now-start;
            var r = reader;
            // Run all original solver steps in order, independently of display FPS.
            while (r.ReadDue(elapsed))
            {
                replayRig.Torso.Apply(r.Torso);
                replayRig.Shoulders.Apply(r.Shoulders);
                if (r.Contact) replayRig.Head.Apply(r.Head,r.NeckShare);
                hands.TrackFrame(r.Pose,r.Time,r.Center,r.Target,r.Width,r.Mirror,session.Motion.Profile.arms,
                    r.Delta,r.Hands,session.Fingers,false,r.Aspect,!hands.UnifiedEnabled,replay:true);
                if (r.Time < 2) continue; // Ignore initial settling in the comparison.
                void Compare(HumanoidHands.Arm arm, int i)
                {
                    var recorded = r.Original[i+2]-r.Original[i];
                    squared += (arm.Hand.position-arm.Upper.position-recorded).sqrMagnitude;
                    samples++;
                }
                Compare(hands.Left,0);
                Compare(hands.Right,3);
            }
            if (r.Done && elapsed >= ArmTrace.Seconds)
            {
                double apart = WristDifferenceMm;
                Stop(() => F("重播完成 · 腕相對肩的均方根差 {0:F1} mm", apart));
            }
            else Countdown("重播", ArmTrace.Seconds-elapsed);
        }

        public void Stop(Func<string> reason = null)
        {
            reason ??= () => T("已停止");
            if (Playing && owner != null && owner.Left.Hand && owner.Right.Hand)
            {
                owner.PerformerHead = oldHead;
                replayRig.Torso.Apply(default);
                replayRig.Shoulders.Apply(default);
                if (reader.Contact) replayRig.Head.Reset();
                if (!owner.Manual) owner.Select(HandPose.Reset);
            }
            countdownPhase = null;
            int saved = Saved;
            status = new Said(Recording ? () => F("{0} · 已存 {1}/5 組", reason(), saved) : reason);
            owner = null;
            replayRig = null;
            reader = null;
            writer = null;
            Recording = false;
        }
    }
}
