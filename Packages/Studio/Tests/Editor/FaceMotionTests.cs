using System;
using System.IO;
using NUnit.Framework;
using Studio.Validation;
using UnityEngine;
using C = Studio.FaceChannel;
using Point = Studio.FaceGeometry.Point;

namespace Studio.Tests
{
    public class FaceMotionTests
    {
        const int Left = (int)C.EyeBlinkLeft;
        readonly float[] raw = new float[FaceMotion.Size];

        [SetUp] public void Init() => Array.Clear(raw, 0, raw.Length);

        [Test] public void AnimeAxesUseOneGainAndRetainSlewAndRest()
        {
            var m = new FaceMotion { MirrorMotion = true };
            int p = (int)C.Pitch, y = (int)C.Yaw, r = (int)C.Roll;
            for (int i = p; i <= r; i++)
            {
                raw[i] = 11;
                m.Calibration.neutral[i] = 1;
                m.Profile.rules[i].dead = 0;
            }
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .02f);
            Assert.AreEqual(12, m.Target[p], .001f);
            Assert.AreEqual(-13.5f, m.Target[y], .001f);
            Assert.AreEqual(-12, m.Target[r], .001f);
            m.Profile.rules[y].limit = 8f / 65;
            m.Tick(.02, .02f);
            Assert.AreEqual(-8, m.Target[y], .001f);
            Assert.AreEqual(12, m.Target[p], .001f);
            PlainHead(m);
            m.Tick(.04, .02f);
            Assert.AreEqual(-10, m.Target[y], .001f);
            foreach (int i in new[] { p, y, r }) m.Profile.rules[i] = new FaceMotion().Profile.rules[i];
            raw[p] = raw[y] = raw[r] = 1.5f;
            m.Accept(0, 2, .06, .06, raw);
            float before = m.Output[y];
            m.Tick(.06, .02f);
            Assert.AreEqual(0, m.Target[y]);
            Assert.LessOrEqual(Math.Abs(m.Output[y] - before), 3.601f);
            Assert.AreEqual(1.35f, m.Profile.rules[y].gain);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HeadChainRemovesInheritedTorsoAndRestoresBind(bool withNeck)
        {
            var root = new GameObject("Synthetic root").transform;
            Transform Child(Transform parent)
            {
                var t = new GameObject().transform;
                t.SetParent(parent, false);
                t.localRotation = Quaternion.Euler(8, 3, 4);
                return t;
            }
            try
            {
                var chest = Child(root);
                var neck = withNeck ? Child(chest) : null;
                var head = Child(withNeck ? neck : chest);
                var rest = head.localRotation;
                var initial = head.rotation;
                var chain = new FaceRig.HeadChain(root, head, neck, root.rotation);
                var desired = Quaternion.Euler(0, 40, 0);
                chain.Apply(desired, .23f);
                Assert.AreEqual(withNeck ? 30.8f : 40, Quaternion.Angle(rest, head.localRotation), .01f);
                if (withNeck) Assert.AreEqual(9.2f, Quaternion.Angle(rest, neck.localRotation), .01f);
                root.rotation = Quaternion.Euler(0, 70, 0);
                chest.localRotation = Quaternion.Euler(17, 23, -7);
                var torso = chest.localRotation;
                for (int i = 0; i <= 10; i++) chain.Apply(desired, i / 10f);
                Assert.Less(Quaternion.Angle(root.rotation * desired * initial, head.rotation), .1f);
                Assert.Less(Quaternion.Angle(desired, chain.Actual), .1f);
                Assert.AreEqual(torso, chest.localRotation);
                chain.Reset();
                Assert.Less(Quaternion.Angle(rest, head.localRotation), .1f);
            }
            finally { UnityEngine.Object.DestroyImmediate(root.gameObject); }
        }

        [Test] public void GazeRecalibrationPreservesOtherChannelsAndRejectsClosedEyes()
        {
            int g = (int)C.EyeLookInLeft, y = (int)C.Yaw;
            var old = new FaceCalibration();
            old.neutral[y] = 12;
            old.peak[Left] = .7f;
            FaceCalibration Collect(FaceCalibration previous, bool only)
            {
                var cap = new FaceCapture(0, true, only);
                for (int i = 0; i < 15; i++) Assert.True(cap.Add(i * .03, raw, 1));
                return cap.Finish(previous);
            }
            raw[g] = .2f;
            var next = Collect(old, true);
            Assert.AreEqual(.2f, next.neutral[g], .001f);
            Assert.AreEqual(0, old.neutral[g]);
            Assert.AreEqual(12, next.neutral[y]);
            Assert.AreEqual(.7f, next.peak[Left]);
            raw[g] = .4f;
            Assert.AreEqual(.4f, Collect(next, true).neutral[g], .001f);
            Assert.AreEqual(.2f, Collect(next, false).neutral[g], .001f);
            raw[Left] = 1;
            Assert.IsNull(Collect(next, true));
        }

        [Test] public void GazeFadesPerEyeAndRecoversWithoutJumpOrStaleData()
        {
            var m = new FaceMotion();
            int g = (int)C.EyeLookInLeft;
            m.Profile.gazeSmooth = 0;
            m.Profile.rules[g].limit = .6f;
            raw[g] = raw[g + 1] = 1;
            int n = 0;
            void Frames(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    n++;
                    Assert.True(m.Accept(0, n, n * .01, n * .01, raw));
                    m.Tick(n * .01, .01f);
                }
            }
            Frames(30);
            Assert.AreEqual(.6f, m.Output[g]);
            raw[Left] = 1;
            Frames(18);
            Assert.Less(m.Output[g], .001f);
            Assert.AreEqual(1, m.Output[g + 1]);
            raw[Left] = 0;
            Frames(1);
            Assert.Less(m.Output[g], .2f);
            Frames(25);
            Assert.AreEqual(.6f, m.Output[g], .001f);
            m.Tick(1.6, .01f);
            Assert.AreEqual(0, m.Output[g]);
            n = 160;
            Frames(1);
            Assert.That(m.Output[g], Is.InRange(.001f, .2f));
            m.Profile.gazeEnabled = false;
            raw[(int)C.JawOpen] = 1;
            Frames(30);
            Assert.AreEqual(0, m.Output[g], .001f);
            Assert.Greater(m.Output[(int)C.JawOpen], .9f);
        }

        [Test] public void LegacyPerformerCanCenterGazeWithoutResetAndRestore()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var m = new FaceMotion();
                int y = (int)C.Yaw;
                m.Calibration.neutral[y] = 4;
                Assert.AreEqual(FaceStore.Saved, store.Save("performer", m));
                var file = Directory.GetFiles(dir, "*.json")[0];
                File.WriteAllText(file, File.ReadAllText(file).Replace("\"version\":6", "\"version\":5")
                    .Replace("\"gazeNeutral\":false,", ""));
                Assert.AreEqual("Loaded", store.Load("performer", m));
                Assert.False(m.Calibration.gazeNeutral);
                raw[y] = 30;
                m.Accept(m.Session, 1, 0, 0, raw);
                m.Tick(0, .02f);
                var next = m.Calibration.Copy();
                next.gazeNeutral = true;
                next.neutral[(int)C.EyeLookInLeft] = .25f;
                Assert.AreEqual(FaceStore.Saved, store.CommitPerformer("performer", m, next, true));
                Assert.Greater(m.Output[y], 0);
                Assert.AreEqual("Loaded", store.Load("performer", m));
                Assert.True(m.Calibration.gazeNeutral);
                Assert.AreEqual(4, m.Calibration.neutral[y]);
                Assert.AreEqual("Previous calibration restored", store.RestorePerformer("performer", m));
                Assert.False(m.Calibration.gazeNeutral);
                Assert.AreEqual(4, m.Calibration.neutral[y]);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public void ReboundDefaultsForV7AndPreservesLastValidSave()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                const string id = "avatar-rebound";
                var store = new FaceStore(dir);
                var m = new FaceMotion();
                Assert.AreEqual(FaceStore.Saved, store.Save(id, m));
                var file = Directory.GetFiles(dir, "*.json")[0];
                var json = File.ReadAllText(file);
                var end = json.IndexOf(",\"rebound\"", StringComparison.Ordinal);
                Assert.Positive(end);
                var legacy = json.Substring(0, end).Replace("\"version\":8", "\"version\":7") + "}}";
                File.WriteAllText(file, legacy);
                Assert.AreEqual("Loaded", store.Load(id, m));
                Assert.AreEqual(legacy, File.ReadAllText(file));
                var eye = m.Profile.rebound;
                Assert.True(eye.enabled);
                Assert.AreEqual(.429f, eye.duration);
                Assert.AreEqual(68, eye.lid);
                Assert.AreEqual(80, eye.expansion);
                Assert.AreEqual(8, eye.compression);
                Assert.AreEqual(100, eye.second);
                eye.enabled = false;
                eye.duration = .33f;
                eye.second = 0;
                Assert.AreEqual(FaceStore.Saved, store.Save(id, m));
                // Files from before the surface corrections existed keep everything else.
                var saved = File.ReadAllText(file);
                int from = saved.IndexOf(",\"surface\"", StringComparison.Ordinal);
                Assert.Positive(from);
                File.WriteAllText(file, saved.Remove(from, saved.IndexOf('}', from) + 1 - from));
                Assert.AreEqual("Loaded", store.Load(id, m));
                Assert.AreEqual(1, m.Profile.surface.cheekSpread);
                Assert.AreEqual(.33f, m.Profile.rebound.duration);
                File.WriteAllText(file, saved);
                eye.duration = 0;
                m.Profile.rebound = eye;
                Assert.AreNotEqual(FaceStore.Saved, store.Save(id, m));
                Assert.AreEqual("Loaded", store.Load(id, m));
                Assert.False(m.Profile.rebound.enabled);
                Assert.AreEqual(.33f, m.Profile.rebound.duration);
                Assert.AreEqual(0, m.Profile.rebound.second);
                File.WriteAllText(file, "{}");
                Assert.AreEqual("Recovered backup", store.Load(id, m));
                Assert.AreEqual(.429f, m.Profile.rebound.duration);
                eye = m.Profile.rebound;
                Assert.False(eye.lids.chosen);
                eye.bigger = new ReboundShapes { chosen = true, shapes = new[] { new ReboundShape { left = "Face | big", right = "Face | big", amount = .4f } } };
                Assert.AreEqual(FaceStore.Saved, store.Save(id, m));
                Assert.AreEqual("Loaded", store.Load(id, m));
                Assert.True(m.Profile.rebound.bigger.Same(eye.bigger));
                Assert.False(m.Profile.rebound.bigger.Same(m.Profile.rebound.smaller));
                Assert.False(m.Profile.wideShapes.chosen);
                m.Profile.wideShapes = eye.bigger;
                Assert.AreEqual(FaceStore.Saved, store.Save(id, m));
                Assert.AreEqual("Loaded", store.Load(id, m));
                Assert.True(m.Profile.wideShapes.Same(eye.bigger));
                m.Profile.rebound.bigger.shapes[0].amount = 9;
                Assert.AreNotEqual(FaceStore.Saved, store.Save(id, m));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public void LegacyModelInheritsSmoothingAndNewSettingsRoundTrip()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var m = new FaceMotion();
                m.Profile.smooth = .11f;
                m.Profile.rules[(int)C.Yaw].gain = 1.6f;
                Assert.AreEqual(FaceStore.Saved, store.Save("avatar-a", m));
                var file = Directory.GetFiles(dir, "*.json")[0];
                var json = File.ReadAllText(file);
                var end = json.IndexOf(",\"neckShare\"", StringComparison.Ordinal);
                Assert.Positive(end);
                File.WriteAllText(file, json.Substring(0, end).Replace("\"version\":8", "\"version\":4") +
                    "}}");
                Assert.AreEqual("Loaded", store.Load("avatar-a", m));
                Assert.AreEqual(.11f, m.Profile.gazeSmooth);
                Assert.AreEqual(.23f, m.Profile.neckShare);
                Assert.True(m.Profile.gazeEnabled);
                Assert.AreEqual(1.6f, m.Profile.rules[(int)C.Yaw].gain);
                m.Profile.neckShare = .4f;
                m.Profile.gazeEnabled = false;
                Assert.AreEqual(FaceStore.Saved, store.Save("avatar-a", m));
                m.Profile.neckShare = 2;
                Assert.AreNotEqual(FaceStore.Saved, store.Save("avatar-a", m));
                Assert.AreEqual("Loaded", store.Load("avatar-a", m));
                Assert.AreEqual(.4f, m.Profile.neckShare);
                Assert.False(m.Profile.gazeEnabled);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        // The head as it was measured.
        static void PlainHead(FaceMotion m)
        {
            for (int i = FaceMotion.Angles; i < FaceMotion.Size; i++) m.Profile.rules[i] = new FaceRule { dead = 0 };
        }

        [Test] public void MirrorRoutesAllPairsAndReflectsOnlyYawAndRoll()
        {
            var m = new FaceMotion { MirrorMotion = true };
            PlainHead(m);
            int pairs = 0;
            for (int i = 1; i < FaceMotion.Size; i++)
            {
                var target = (C)i;
                var source = m.SourceFor(target);
                Assert.AreEqual(target, m.SourceFor(source));
                if (target.ToString().EndsWith("Left"))
                {
                    Assert.AreEqual(target.ToString().Replace("Left", "Right"), source.ToString());
                    pairs++;
                }
                m.Profile.rules[i].dead = 0;
            }
            Assert.AreEqual(22, pairs);
            raw[(int)C.Yaw] = 23;
            raw[(int)C.Roll] = -12;
            raw[(int)C.Pitch] = 10;
            m.Calibration.neutral[(int)C.Yaw] = 3;
            raw[(int)C.EyeLookInLeft] = .7f;
            raw[(int)C.MouthLeft] = .5f;
            raw[(int)C.JawOpen] = .3f;
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .02f);
            Assert.AreEqual(-20, m.Target[(int)C.Yaw], .001f);
            Assert.AreEqual(12, m.Target[(int)C.Roll], .001f);
            Assert.AreEqual(10, m.Target[(int)C.Pitch], .001f);
            Assert.AreEqual(.7f, m.Target[(int)C.EyeLookInRight]);
            Assert.AreEqual(.5f, m.Target[(int)C.MouthRight]);
            Assert.AreEqual(.3f, m.Target[(int)C.JawOpen]);
            m.MirrorMotion = false;
            m.Tick(.02, .02f);
            Assert.AreEqual(20, m.Target[(int)C.Yaw], .001f);
            Assert.AreEqual(-12, m.Target[(int)C.Roll], .001f);
            Assert.AreEqual(.5f, m.Target[(int)C.MouthLeft]);
            Assert.AreEqual(0, m.Target[(int)C.MouthRight]);
        }

        [Test] public void MirroredWinkUsesPerformerCalibrationAndAvatarTuning()
        {
            var m = new FaceMotion { MirrorMotion = true };
            m.Calibration.neutral[Left] = .2f;
            m.Calibration.peak[Left] = .8f;
            m.Profile.rules[Left + 1].dead = 0;
            m.Profile.rules[Left + 1].gain = .8f;
            raw[Left] = .5f;
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .02f);
            Assert.AreEqual(.5f, m.Raw[Left]);
            Assert.AreEqual(0, m.Output[Left]);
            Assert.AreEqual(.4f, m.Target[Left + 1], .001f);
            Assert.Greater(m.Output[Left + 1], 0);
        }

        [Test] public void RejectsStaleInvalidAndForeignFrames()
        {
            var m = new FaceMotion();
            m.Reset();
            Assert.True(m.Accept(m.Session, 1, .1, .2, raw));
            Assert.False(m.Accept(m.Session, 2, .1, .2, raw));
            Assert.False(m.Accept(m.Session, 0, .15, .2, raw));
            Assert.False(m.Accept(m.Session, 3, .2, .5, raw));
            Assert.False(m.Accept(m.Session, 3, .6, .5, raw));
            Assert.False(m.Accept(m.Session, 3, .4, .5, raw, .2f));
            raw[Left] = float.NaN;
            Assert.False(m.Accept(m.Session, 4, .5, .5, raw));
            Assert.AreEqual(.1, m.Last);
            m.Reset();
            raw[Left] = 0;
            Assert.False(m.Accept(m.Session - 1, 5, .6, .6, raw));
            Assert.True(m.Accept(m.Session, 1, .6, .6, raw));
        }

        [Test] public void LossHoldsFadesAndReacquiresGradually()
        {
            var m = new FaceMotion();
            raw[Left] = 1;
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .04f);
            var kept = m.Output[Left];
            Assert.Greater(kept, 0);
            m.Accept(0, 2, .05, .05, null);
            m.Tick(.299, .01f);
            Assert.AreEqual(kept, m.Output[Left]);
            Assert.AreEqual(FaceState.Holding, m.State);
            m.Tick(.55, .01f);
            Assert.AreEqual(kept * .5f, m.Output[Left], .001f);
            m.Tick(.81, .01f);
            Assert.AreEqual(0, m.Output[Left]);
            Assert.AreEqual(FaceState.Lost, m.State);
            m.Accept(0, 3, 1, 1, raw);
            m.Tick(1, .01f);
            Assert.That(m.Output[Left], Is.InRange(.01f, .4f));
            Assert.AreEqual(0, m.Output[Left + 1]);
        }

        [Test] public void GuidedRangeCalibrationRejectsNoiseAndWeakPeaks()
        {
            var cal = new FaceCalibration();
            var neutral = new FaceCapture(0);
            var invalid = new FaceCapture(0);
            var weak = new FaceCapture(1);
            Assert.False(neutral.Add(0, raw, .2f));
            for (int i = 0; i < 12; i++)
            {
                raw[Left] = .12f;
                Assert.True(neutral.Add(i / 30d, raw, 1));
                Assert.False(neutral.Add(i / 30d, raw, 1));
                weak.Add(i / 30d, raw, 1);
                raw[Left] = i % 2;
                invalid.Add(i / 30d, raw, 1);
            }
            Assert.Null(invalid.Finish(cal));
            var baseline = neutral.Finish(cal);
            Assert.AreEqual(.12f, baseline.neutral[Left], .0001f);
            Assert.Null(weak.Finish(baseline));
            for (int step = 1; step < FaceCapture.Steps.Length; step++)
            {
                var stage = new FaceCapture(step);
                FaceCapture.Simulate(step, raw, .72f);
                for (int i = 0; i < 12; i++) stage.Add(i / 30d, raw, 1);
                baseline = stage.Finish(baseline);
                Assert.NotNull(baseline);
            }
            Assert.AreEqual(.72f, baseline.peak[Left], .0001f);
            Assert.AreEqual(0, cal.neutral[Left]);
        }

        [Test] public void GainBlinkSpeedDeadZoneAndHeadSlew()
        {
            var m = new FaceMotion();
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .01f);
            raw[Left] = 1;
            raw[Left + 1] = .02f;
            raw[(int)C.Yaw] = 60;
            raw[(int)C.EyeWideLeft] = 1;
            raw[(int)C.JawOpen] = .6f;
            var rule = m.Profile.rules[(int)C.JawOpen];
            rule.gain = 2;
            rule.limit = .7f;
            m.Accept(0, 2, .2, .2, raw);
            m.Tick(.2, .02f);
            Assert.Greater(m.Output[Left], .7f);
            Assert.AreEqual(0, m.Output[Left + 1]);
            Assert.AreEqual(0, m.Output[(int)C.EyeWideLeft]);
            Assert.AreEqual(.7f, m.Target[(int)C.JawOpen]);
            Assert.LessOrEqual(m.Output[(int)C.Yaw], 3.61f);
            rule.enabled = false;
            m.Tick(.21, .01f);
            Assert.AreEqual(0, m.Output[(int)C.JawOpen]);
        }

        [Test] public void ProfileAndPerformerAreSeparateAndBackedUp()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var m = new FaceMotion();
                m.Profile.rules[Left].key = "Face | Blink";
                m.Calibration.neutral[Left] = .1f;
                Assert.AreEqual("Saved locally", store.Save("avatar-a", m));
                var file = Directory.GetFiles(dir, "*.json")[0];
                Assert.AreEqual("Saved locally", store.Save("performer", m));
                m.Profile.rules[Left].key = "OFF";
                store.Save("avatar-a", m);
                File.WriteAllText(file, "{");
                var copy = new FaceMotion();
                Assert.AreEqual("Recovered backup", store.Load("avatar-a", copy));
                Assert.AreEqual("Face | Blink", copy.Profile.rules[Left].key);
                Assert.AreEqual(0, copy.Calibration.neutral[Left]);
                Assert.AreEqual("Loaded", store.Load("performer", copy));
                Assert.AreEqual(.1f, copy.Calibration.neutral[Left]);
                Assert.AreEqual("No saved settings", store.Load("avatar-b", copy));
                File.WriteAllText(file, "{\"version\":99}");
                StringAssert.Contains("refused", store.Save("avatar-a", m));
                Assert.AreEqual("{\"version\":99}", File.ReadAllText(file));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public void GeometryCancelsRollAndRejectsTurnsOrInvalidEyes()
        {
            var l = new Point(140, 80, 0);
            var r = new Point(60, 20, 0);
            FaceGeometry.Estimate(l, r, new Point(86, 102, 0), new Point(54, 78, 0), raw);
            Assert.AreEqual(.5f, raw[(int)C.MouthTiltLeft], .001f);
            FaceGeometry.Estimate(l, r, new Point(86, 112, 0), new Point(54, 78, 0), raw);
            Assert.Greater(raw[(int)C.MouthTiltLeft], .6f);
            raw[(int)C.Yaw] = 17;
            FaceCapture.FilterGeometry(raw);
            Assert.Greater(raw[(int)C.MouthTiltLeft], .6f);
            FaceGeometry.Estimate(l, l, l, l, raw);
            Assert.Zero(raw[(int)C.MouthTiltLeft]);
            Assert.True(FaceMotion.Valid(raw));
        }

        FaceCalibration Collect(int step, FaceCalibration previous)
        {
            var stage = new FaceCapture(step, true);
            for (int i = 0; i < 12; i++) Assert.True(stage.Add(i / 30d, raw, 1));
            return stage.Finish(previous);
        }

        [Test] public void GuidesAndBilateralClosureUseBothIndependentEyeRanges()
        {
            CollectionAssert.AreEqual(new[] { 0 }, FaceCapture.Guides[0]);
            CollectionAssert.AreEqual(new[] { "Neutral", "Close both eyes", "Wide eyes", "Smile",
                "Open jaw", "Raise brows", "Frown brows", "Pucker" },
                Array.ConvertAll(FaceCapture.Guides[1], i => FaceCapture.Steps[i]));
            var seen = new bool[FaceCapture.Steps.Length];
            foreach (int guide in new[] { 1, 2 })
                foreach (int step in FaceCapture.Guides[guide])
                {
                    Assert.False(seen[step]);
                    seen[step] = true;
                }
            Assert.True(Array.TrueForAll(seen, x => x));
            var cal = new FaceCalibration();
            raw[Left] = .8f;
            Assert.Null(Collect(FaceCapture.CloseBoth, cal));
            raw[Left + 1] = .8f;
            raw[(int)C.MouthSmileLeft] = .6f;
            var closed = Collect(FaceCapture.CloseBoth, cal);
            Assert.AreEqual(.8f, closed.peak[Left]);
            Assert.AreEqual(.8f, closed.peak[Left + 1]);
            Assert.Zero(closed.peak[(int)C.MouthSmileLeft]);
        }

        [Test] public void NeutralRebasesSpansAndRejectsUnusableRestWithoutMutatingPrevious()
        {
            var old = new FaceCalibration { sideNeutral = true };
            old.neutral[Left] = .2f;
            old.peak[Left] = .75f;
            old.neutral[(int)C.MouthTiltLeft] = .45f;
            old.peak[(int)C.MouthTiltLeft] = .85f;
            raw[Left] = .3f;
            var next = Collect(0, old);
            Assert.AreEqual(.85f, next.peak[Left], .0001f);
            Assert.AreEqual(.85f, next.peak[(int)C.MouthTiltLeft], .0001f);
            Assert.True(next.sideNeutral);
            raw[Left] = .6f;
            Assert.AreEqual(1, Collect(0, old).peak[Left]);
            raw[Left] = 1;
            Assert.Null(Collect(0, old));
            Assert.AreEqual(.75f, old.peak[Left]);
        }

        [Test] public void FailedCommitAndCorruptBackupKeepLastValidCalibration()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FaceStore(dir);
                var m = new FaceMotion();
                const string id = "performer-test";
                var first = new FaceCalibration();
                first.peak[Left] = .7f;
                Assert.AreEqual(FaceStore.Saved, store.CommitPerformer(id, m, first));
                string file = Directory.GetFiles(dir, "*.json")[0];
                string before = File.ReadAllText(file);
                Directory.CreateDirectory(file + ".tmp");
                Assert.AreNotEqual(FaceStore.Saved, store.CommitPerformer(id, m, new FaceCalibration()));
                Assert.AreSame(first, m.Calibration);
                Assert.AreEqual(before, File.ReadAllText(file));
                File.WriteAllText(file + ".bak", "{}");
                StringAssert.Contains("failed", store.RestorePerformer(id, m));
                Assert.AreSame(first, m.Calibration);
                Assert.AreEqual(before, File.ReadAllText(file));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public void UnifiedNeutralPreservesPeaksAndOnlyCalibratedEstimatesDrive()
        {
            var m = new FaceMotion { RequireSideCalibration = true, MirrorMotion = true };
            m.Calibration.peak[Left] = .8f;
            int tilt = (int)C.MouthTiltLeft;
            int step = Array.IndexOf(FaceCapture.Steps, "Tilt left");
            Assert.False(Collect(0, m.Calibration).sideNeutral);
            for (int i = FaceMotion.Geometry; i < FaceMotion.Angles; i++) raw[i] = .5f;
            raw[tilt] = .55f;
            raw[tilt + 1] = .45f;
            var baseline = Collect(0, m.Calibration);
            Assert.True(baseline.sideNeutral);
            Assert.AreEqual(.8f, baseline.peak[Left]);
            Assert.AreEqual(.8f, m.Calibration.peak[Left]);
            Assert.Null(Collect(step, baseline));
            raw[tilt] = .87f;
            raw[tilt + 1] = .13f;
            Assert.Null(Collect(step, m.Calibration));
            Assert.Null(Collect(step + 1, baseline));
            m.Calibration = baseline;
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .02f);
            Assert.Zero(m.Target[tilt + 1]);
            m.Calibration = Collect(step, baseline);
            m.Tick(.02, .02f);
            Assert.AreEqual(1, m.Target[tilt + 1], .001f);
            Assert.Zero(m.Target[tilt]);
            raw[(int)C.Yaw] = 40;
            FaceCapture.FilterGeometry(raw);
            Assert.Null(Collect(step, m.Calibration));
            Assert.AreEqual(.87f, m.Calibration.peak[tilt], .001f);
            m.Accept(0, 2, .04, .04, raw);
            m.Tick(.04, .02f);
            Assert.Zero(m.Target[tilt + 1]);
        }

        [Test] public void SideCaptureLearnsRestNoiseAndRejectsWeakOrJitteryTilts()
        {
            int tilt = (int)C.MouthTiltLeft;
            var stage = new FaceCapture(0, true);
            for (int i = 0; i < 12; i++)
            {
                raw[(int)C.MouthTiltLeft] = raw[(int)C.MouthTiltRight] = .5f;
                raw[tilt] = i % 2 == 0 ? .47f : .53f;
                raw[tilt + 1] = 1 - raw[tilt];
                stage.Add(i / 30d, raw, 1);
            }
            var baseline = stage.Finish(new FaceCalibration());
            Assert.AreEqual(.03f, baseline.tiltNoise, .001f);
            int step = Array.IndexOf(FaceCapture.Steps, "Tilt left");
            raw[tilt] = .6f;
            raw[tilt + 1] = .4f;
            Assert.Null(Collect(step, baseline));
            raw[tilt] = .8f;
            raw[tilt + 1] = .2f;
            var m = new FaceMotion { RequireSideCalibration = true, Calibration = Collect(step, baseline) };
            raw[tilt] = .55f;
            raw[tilt + 1] = .45f;
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .02f);
            Assert.Zero(m.Target[tilt]);
        }

        [Test] public void OneSidedSmileRejectsSymmetricMotionAndPreservesOppositePeak()
        {
            var cal = new FaceCalibration();
            int smile = (int)C.MouthSmileLeft;
            int step = Array.IndexOf(FaceCapture.Steps, "Smile left");
            cal.peak[smile + 1] = .75f;
            raw[smile] = raw[smile + 1] = .6f;
            Assert.Null(Collect(step, cal));
            raw[smile + 1] = .1f;
            var next = Collect(step, cal);
            Assert.AreEqual(.6f, next.peak[smile], .001f);
            Assert.AreEqual(.75f, next.peak[smile + 1]);
        }

        [Test] public void V1ProfilesMigrateAnglesAndChannelsWithoutOverwritingFiles()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                var store = new FaceStore(dir);
                var cal = new FaceCalibration { neutral = new float[55], peak = new float[55] };
                cal.neutral[53] = -12;
                cal.peak[Left] = .7f;
                var profile = new FaceProfile();
                Array.Resize(ref profile.rules, 55);
                profile.rules[54].gain = 2;
                profile.rules[(int)C.MouthLeft].key = "Face | side";
                var m = new FaceMotion();
                foreach (string id in new[] { "performer", "avatar-old" })
                {
                    string path = Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes(id)) + ".json");
                    string record = "{\"version\":1,\"identity\":\"" + id + "\",\"calibration\":" +
                        JsonUtility.ToJson(cal) + ",\"profile\":" + JsonUtility.ToJson(profile) + "}";
                    File.WriteAllText(path, record);
                    Assert.AreEqual("Loaded", store.Load(id, m));
                    Assert.AreEqual(record, File.ReadAllText(path));
                }
                Assert.AreEqual(-12, m.Calibration.neutral[(int)C.Yaw]);
                Assert.AreEqual(.7f, m.Calibration.peak[Left]);
                Assert.False(m.Calibration.sideNeutral);
                Assert.AreEqual(2, m.Profile.rules[(int)C.Roll].gain);
                Assert.AreEqual(1, m.Profile.rules[(int)C.CheekPuffRight].gain);
                Assert.AreEqual("Face | side", m.Profile.rules[(int)C.MouthLeft].key);
                m.Calibration.sideNeutral = true;
                m.Calibration.neutral[(int)C.MouthTiltRight] = .4f;
                m.Calibration.peak[(int)C.MouthTiltRight] = .9f;
                Assert.AreEqual("Saved locally", store.Save("performer", m));
                var copy = new FaceMotion();
                Assert.AreEqual("Loaded", store.Load("performer", copy));
                Assert.True(copy.Calibration.sideNeutral);
                Assert.AreEqual(.9f, copy.Calibration.peak[(int)C.MouthTiltRight]);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public void SmallStableActionsReachFullScaleButRestNoiseDoesNot()
        {
            var neutral = new FaceCapture(0);
            for (int n = 0; n < 16; n++)
            {
                raw[Left] = n % 2 == 0 ? .111f : .109f;
                neutral.Add(n / 30d, raw, 1);
            }
            var cal = neutral.Finish(new FaceCalibration());
            Assert.AreEqual(.001f, cal.Noise(Left), .00001f);
            raw[Left] = .113f;
            Assert.Null(Collect(1, cal));
            raw[Left] = .12f;
            var m = new FaceMotion { Calibration = Collect(1, cal) };
            Assert.True(m.Calibration.Valid());
            m.Accept(0, 1, 0, 0, raw);
            m.Tick(0, .02f);
            Assert.AreEqual(1, m.Target[Left], .0001f);
            raw[Left] = .111f;
            m.Accept(0, 2, .03, .03, raw);
            m.Tick(.03, .02f);
            Assert.Zero(m.Target[Left]);
        }

        [Test] public void V2PerformerLoadsWithoutNoiseAndWidthRoundTrips()
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                var store = new FaceStore(dir);
                const string id = "performer";
                string file = Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes(id)) + ".json");
                var cal = new FaceCalibration { sideNeutral = true, restNoise = null };
                cal.peak[Left] = .45f;
                File.WriteAllText(file, "{\"version\":2,\"identity\":\"performer\",\"calibration\":" +
                    JsonUtility.ToJson(cal) + "}");
                var m = new FaceMotion();
                Assert.AreEqual("Loaded", store.Load(id, m));
                Assert.Zero(m.Calibration.Noise(Left));
                m.Calibration.neutral[0] = .65f;
                m.Calibration.peak[0] = .67f;
                Assert.AreEqual("Saved locally", store.Save(id, m));
                var copy = new FaceMotion();
                Assert.AreEqual("Loaded", store.Load(id, copy));
                Assert.True(copy.Calibration.UsesWidth);
                Assert.True(copy.Calibration.sideNeutral);
                Assert.AreEqual(.45f, copy.Calibration.peak[Left]);
                File.WriteAllText(file, "{}");
                Assert.AreEqual("Recovered backup", store.Load(id, copy));
                Assert.False(copy.Calibration.UsesWidth);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [TestCase(640, 480)]
        [TestCase(7, 3)]
        [TestCase(1280, 720)]
        public void UprightPackingPreservesRgbAndReusesBuffer(int width, int height)
        {
            var source = new Color32[width * height];
            for (int i = 0; i < source.Length; i++)
                source[i] = new Color32((byte)i, (byte)(i / width), (byte)(i >> 8), 123);
            byte[] rgb = null;
            foreach (bool flip in new[] { false, true })
            {
                var previous = rgb;
                FaceWorker.Pack(source, width, height, 0, flip, ref rgb, out int w, out int h);
                Assert.AreEqual(Math.Min(width, 640), w);
                Assert.AreEqual(height * w / width, h);
                Assert.AreEqual(w * h * 3, rgb.Length);
                if (previous != null) Assert.AreSame(previous, rgb);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int row = y * height / h;
                    var p = source[(flip ? row : height - 1 - row) * width + x * width / w];
                    int i = 3 * (y * w + x);
                    if (rgb[i] != p.r || rgb[i+1] != p.g || rgb[i+2] != p.b)
                        Assert.Fail($"RGB mismatch at ({x}, {y}), flip={flip}");
                }
            }
        }

        [Test] public void UprightPackingAndPoseSign()
        {
            var p = new Color32[6];
            for (int i = 0; i < p.Length; i++) p[i].r = (byte)i;
            byte[] dst = null;
            FaceWorker.Pack(p, 3, 2, 90, false, ref dst, out int w, out int h);
            Assert.AreEqual(2, w);
            Assert.AreEqual(3, h);
            Assert.AreEqual(0, dst[0]);
            Assert.AreEqual(3, dst[3]);
            FaceWorker.Pack(p, 3, 2, 0, true, ref dst, out _, out _);
            Assert.AreEqual(0, dst[0]);
            var matrix = new float[16];
            Assert.False(LocalLandmarker.DecodePose(matrix, raw));
            matrix[5] = 1;
            matrix[8] = -.5f;
            matrix[10] = .8660254f;
            Assert.True(LocalLandmarker.DecodePose(matrix, raw));
            Assert.AreEqual(30, raw[(int)C.Yaw], .001f);
        }
    }
}
