using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class PoseInputTests
    {
        // A copy is not worn by itself. Most tests go on with it.
        static void WearCopy(AvatarPreview preview) =>
            preview.Wear(preview.WornCharacter, preview.CopyOutfit(preview.WornCharacter, preview.WornOutfit));

        static bool BeCopy(AvatarPreview preview)
        {
            var copy = preview.CopyCharacter(preview.WornCharacter);
            preview.ChooseCharacter(copy);
            return copy != null;
        }

        static void WithSession(Action<FaceSession> check)
        {
            var path = Path.Combine(Path.GetTempPath(), "StudioControls-" + Guid.NewGuid().ToString("N"));
            var source = new GameObject("Synthetic controls");
            var avatar = AvatarPreviewTests.Skeleton(source, true);
            try
            {
                source.AddComponent<Animator>().avatar = avatar;
                using var model = PrefabAdapter.Create(source, guid: "controls-test");
                using var session = new FaceSession(model, Vector3.forward, new FixedClock(), new FaceStore(path));
                check(session);
            }
            finally
            {
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
        }

        [Test]
        public void LoadingDisabledArmsStopsHandsWithoutDrawingPosePanel()
        {
            WithSession(session =>
            {
                session.Open();
                session.SelectSource(true);
                session.SetArmTracking(false);
                session.Save(true);
                Assert.AreEqual(FaceStore.Saved, session.Message);
                session.SetPoseTracking(true);
                session.SetHandTracking(true);
                Assert.False(session.Camera.HandsEnabled);
                session.SetArmTracking(true);
                session.SetHandTracking(true);
                Assert.True(session.StartInput(() => feed, () => face, () => body, () => hand));
                Assert.True(session.Camera.HandsEnabled);
                session.Load(true);
                Assert.False(session.Motion.Profile.arms.enabled);
                Assert.False(session.Camera.HandsEnabled);
                Assert.True(session.Camera.PoseEnabled && session.Camera.Active);
            });
        }

        [Test]
        public void FiveArmClipsReplayWithoutCameraAndCancelWithoutSaving()
        {
            var source = new GameObject("Synthetic trace");
            var avatar = AvatarPreviewTests.Skeleton(source,true,fullHands:true);
            try
            {
                var animator = source.AddComponent<Animator>();
                animator.avatar = avatar;
                CheckArmClips(animator);
            }
            finally
            {
                UnityEngine.Object.Destroy(source);
                UnityEngine.Object.Destroy(avatar);
            }
        }

        static void CheckArmClips(Animator animator)
        {
            var dir = Path.Combine(Path.GetTempPath(),"StudioArmTrace-"+Guid.NewGuid().ToString("N"));
            try
            {
                var timer = new FixedClock();
                var binding = new AvatarBinding(animator.gameObject,animator,new ExpressionBinding(null,null,null),()=>{});
                using var s = new FaceSession(binding,Vector3.forward,timer,new FaceStore(dir));
                var h = new HumanoidHands(animator);
                h.Bind(1.6f);
                Assert.True(h.UnifiedXY && h.UnifiedPalms);
                s.Open();
                s.SelectSource(true);
                s.SetPoseTracking(true);
                s.SetArmTracking(true);
                s.SetHandTracking(true);
                var source = new Feed();
                Assert.True(s.StartInput(()=>source,()=>new Engine(),()=>new Engine(),()=>new Engine()));
                s.CenterTorso();
                var p = s.Camera.Pose;
                var input = s.Camera.Hands;
                var a = new HandSample();
                var b = new HandSample();
                for (int i=0;i<21;i++)
                {
                    a.Image[i] = new BodyPoint(.7f,.5f,0,float.NaN,float.NaN);
                    b.Image[i] = new BodyPoint(.3f,.5f,0,float.NaN,float.NaN);
                    a.World[i] = b.World[i] = new BodyPoint(i*.001f,i==0?0:.07f,0,float.NaN,float.NaN);
                }
                void Step()
                {
                    timer.Advance(1d/30);
                    if (p.Sequence == 0 || ((int)Math.Round(timer.Now*30))%2 == 0)
                    {
                        p.Begin(p.Sequence+1,timer.Now-.01,true);
                        void Add(BodyJoint joint,float x,float y,float z)
                        {
                            p.Set(joint,new BodyPoint(.5f+x,.5f,0,1,1),new BodyPoint(x,y,z,1,1));
                        }
                        Add(BodyJoint.LeftShoulder,.2f,-.5f,0);
                        Add(BodyJoint.RightShoulder,-.2f,-.5f,0);
                        Add(BodyJoint.LeftElbow,.22f,-.3f,-.16f);
                        Add(BodyJoint.RightElbow,-.22f,-.3f,-.16f);
                        Add(BodyJoint.LeftWrist,.15f,-.4f+.06f*Mathf.Sin((float)timer.Now*3),-.3f);
                        Add(BodyJoint.RightWrist,-.15f,-.4f,-.3f);
                        Add(BodyJoint.Nose,0,-.65f,-.12f);
                        Add(BodyJoint.LeftEar,.08f,-.65f,0);
                        Add(BodyJoint.RightEar,-.08f,-.65f,0);
                        input.Body(p,timer.Now);
                        input.Push(p.Sequence,p.Time,timer.Now,a,p.Sequence%7==0 ? null : b);
                    }
                    input.Tick(timer.Now);
                    s.Torso.Tick(p,timer.Now,1f/30,s.Motion.MirrorMotion);
                    s.ApplyHands(h,1f/30);
                }
                for (int i=0;i<40;i++) Step();
                var study = s.Study;
                study.Begin(s,h);
                Assert.True(study.Recording);
                Assert.AreEqual("準備 3 秒",study.Status);
                StringAssert.Contains("懸空",study.Instruction);
                for (int i=0;i<126;i++) Step();
                StringAssert.Contains("錄製中",study.Status);
                study.Stop();
                Assert.IsEmpty(study.Instruction);
                Assert.IsEmpty(study.Files());
                study.Begin(s,h);
                for (int i=0;i<2000 && study.Busy;i++) Step();
                Assert.AreEqual(5,study.Saved,study.Status);
                var files = study.Files();
                Assert.AreEqual(5,files.Length);
                StringAssert.Contains("合掌",ArmStudy.ClipLabel(files[0]));
                study.Begin(s,h,ArmClips.Contact);
                StringAssert.Contains("左肩",study.Instruction);
                for (int i=0;i<2000 && study.Busy;i++) Step();
                Assert.AreEqual(5,study.Saved,study.Status);
                var contact = study.Latest;
                StringAssert.Contains("揮過",ArmStudy.ClipLabel(contact));
                var check = new ArmTrace.Reader(File.ReadAllBytes(Path.Combine(study.Folder,contact)));
                Assert.True(check.Contact);
                while (check.ReadDue(10)) { }
                Assert.IsTrue(check.Done);
                Assert.AreEqual(.12f,-check.Pose.World(BodyJoint.Nose).Z);
                Assert.AreEqual(.08f,check.Pose.World(BodyJoint.LeftEar).X);
                Assert.AreEqual(s.Motion.Profile.arms.smooth,check.Smooth);
                study.Begin(s,h,ArmClips.Palms);
                StringAssert.Contains("左右移動",study.Instruction);
                for (int i=0;i<2000 && study.Busy;i++) Step();
                Assert.AreEqual(5,study.Saved,study.Status);
                var palms = study.Latest;
                StringAssert.StartsWith("P-",palms);
                StringAssert.Contains("放下一隻手",ArmStudy.ClipLabel(palms));
                Assert.AreEqual(palms,study.Files()[0]);
                Assert.AreEqual(15,study.Files().Length);
                study.Play(s,h,files[0]);
                Assert.False(study.Playing);
                s.PauseCamera();
                Assert.True(source.Closed);
                var bytes = File.ReadAllBytes(Path.Combine(study.Folder,files[0]));
                var reader = new ArmTrace.Reader(bytes);
                int frames = 0, missing = 0;
                while (reader.ReadDue(10))
                {
                    frames++;
                    if (reader.Hands.Second == null) missing++;
                }
                Assert.IsTrue(reader.Done);
                Assert.That(frames,Is.InRange(298,302));
                Assert.That(missing,Is.InRange(30,55));
                Assert.AreEqual(4,reader.Exercise);
                Assert.AreEqual(0,reader.Pose.Image(BodyJoint.Nose).X);
                study.Play(s,h,files[0]);
                Assert.True(study.Playing,study.Status);
                var initialStatus = study.Status;
                Assert.AreEqual("重播 10 秒", initialStatus);
                for (int i=0;i<99;i++)
                {
                    timer.Advance(.1);
                    s.ApplyHands(h,.1f);
                    if (i == 4) Assert.AreSame(initialStatus, study.Status);
                    if (i == 14) Assert.AreEqual("重播 9 秒", study.Status);
                }
                Assert.True(h.Tracking);
                Assert.IsFalse(s.Camera.Active);
                timer.Advance(.2);
                s.ApplyHands(h,.2f);
                Assert.False(study.Busy || h.Tracking);
                StringAssert.Contains("重播完成",study.Status);
                Assert.Less(study.WristDifferenceMm,.5,study.Status);
                // Keep the old nose/ear reference regression isolated from the live session.
                void CheckReference(byte[] trace, bool expected)
                {
                    var probe = new ArmTrace.Reader(trace);
                    var torso = new TorsoMotion();
                    torso.Begin(1);
                    h.UnifiedXY = h.UnifiedPalms = false;
                    while (probe.ReadDue(5))
                    {
                        torso.Tick(probe.Pose,probe.Time,probe.Delta,probe.Mirror);
                        h.Track(probe.Pose,probe.Time,torso,probe.Mirror,s.Motion.Profile.arms,
                            probe.Delta,probe.Hands,s.Fingers,aspect:probe.Aspect,nearHeadXY:true);
                    }
                    Assert.True(torso.Calibrated && h.Tracking);
                    Assert.AreEqual(expected,h.HeadReferenceReady);
                    h.Select(HandPose.Reset);
                    h.UnifiedXY = h.UnifiedPalms = true;
                }
                CheckReference(File.ReadAllBytes(Path.Combine(study.Folder,contact)),true);
                CheckReference(bytes,false);
                study.Play(s,h,contact);
                timer.Advance(5);
                s.ApplyHands(h,.02f);
                Assert.True(h.Tracking && study.ContactClip && !s.Camera.Active);
                study.Stop();
                study.Play(s,h,palms);
                StringAssert.Contains("放下一隻手",study.Instruction);
                timer.Advance(5);
                s.ApplyHands(h,.02f);
                Assert.True(h.Tracking && study.Clips == ArmClips.Palms);
                study.Stop();
                study.Play(s,h,files[0]);
                timer.Advance(5);
                s.ApplyHands(h,.02f);
                Assert.True(h.Tracking && !study.ContactClip && !s.Camera.Active);
                timer.Advance(5.1);
                s.ApplyHands(h,.02f);
                Assert.False(study.Busy || h.Tracking);
                Assert.Less(study.WristDifferenceMm,.5,study.Status);
                study.Play(s,h,files[0]);
                s.ApplyHands(h,.01f);
                Assert.AreEqual(initialStatus, study.Status);
                study.Stop();
                Assert.False(study.Busy || h.Tracking);
                Array.Resize(ref bytes,bytes.Length-3);
                File.WriteAllBytes(Path.Combine(study.Folder,"incomplete.arms"),bytes);
                study.Play(s,h,"incomplete.arms");
                Assert.False(study.Playing || h.Tracking);
                StringAssert.Contains("無法讀取",study.Status);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }

        [Test]
        public void TrackingCommandsRequireExplicitStartAndReleaseOnPause()
        {
            WithSession(session =>
            {
                int starts = 0;
                Feed CreateFeed() { starts++; return feed; }
                session.Open();
                Assert.False(session.StartInput(CreateFeed, () => face));
                session.SelectSource(true);
                session.SetHandTracking(true);
                Assert.False(session.Camera.HandsEnabled);
                session.SetPoseTracking(true);
                session.SetArmTracking(true);
                session.SetHandTracking(true);
                session.CenterTorso();
                Assert.False(session.Torso.Calibrating);
                Assert.Zero(starts);
                Assert.True(session.StartInput(CreateFeed, () => face, () => body, () => hand));
                Assert.True(session.Camera.HandsEnabled);
                session.CenterTorso();
                Assert.True(session.Torso.Calibrating);
                session.BeginCapture(0);
                session.PauseCamera();
                Assert.True(feed.Closed);
                Assert.False(session.Camera.Active || session.Calibrating || session.Torso.Calibrating);
                Assert.True(session.Active && session.Webcam);
                Assert.False(session.StartInput(() => null, () => face));
                feed = new Feed();
                Assert.True(session.StartInput(CreateFeed, () => new Engine(), () => new Engine(), () => new Engine()));
                session.SetArmTracking(false);
                Assert.False(session.Camera.HandsEnabled);
                Assert.True(session.Camera.PoseEnabled);
                session.SetArmTracking(true);
                session.SetHandTracking(true);
                session.CenterTorso();
                session.SetPoseTracking(false);
                Assert.False(session.Camera.HandsEnabled || session.Torso.Calibrating);
                Assert.True(session.Camera.Active);
                session.Reset();
                Assert.True(feed.Closed);
                session.Close();
                Assert.False(session.StartInput(CreateFeed, () => face));
                Assert.AreEqual(2, starts);
            });
        }

        [Test]
        public void CalibrationAndProfileCommandsWorkWithoutGui()
        {
            WithSession(session =>
            {
                session.Open();
                session.SelectGuide(1);
                session.SelectStep(1);
                session.SelectStep(session.GuideLength);
                Assert.AreEqual(1, session.GuidePosition);
                session.BeginGaze();
                session.SelectStep(0);
                Assert.True(session.CenteringGaze);
                Assert.AreEqual(1, session.GuidePosition);
                session.CancelCapture();
                Assert.False(session.CenteringGaze);
                var profile = session.Motion.Profile;
                var left = profile.rules[(int)FaceChannel.EyeLookInLeft];
                var right = profile.rules[(int)FaceChannel.EyeLookInRight];
                session.ResetChannels(FaceChannel.EyeLookInLeft);
                Assert.AreNotSame(left, profile.rules[(int)FaceChannel.EyeLookInLeft]);
                Assert.AreSame(right, profile.rules[(int)FaceChannel.EyeLookInRight]);
            });
        }
    }
}
