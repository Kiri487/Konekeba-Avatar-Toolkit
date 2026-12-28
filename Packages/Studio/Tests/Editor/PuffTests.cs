using System;
using System.IO;
using NUnit.Framework;
using Studio.Validation;
using UnityEngine;
using C = Studio.FaceChannel;

namespace Studio.Tests
{
    public sealed class LinkedExpressionTests
    {
        readonly float[] frame = new float[FaceGeometry.SampleSize];

        [SetUp] public void Clear() => Array.Clear(frame, 0, frame.Length);

        FaceCapture Sample(string name)
        {
            var capture = new FaceCapture(Array.IndexOf(FaceCapture.Steps, name), true);
            for (int n = 0; n < 12; n++) Assert.True(capture.Add(n / 30d, frame, 1));
            return capture;
        }

        [Test] public void NeutralAndGuideIgnoreMissingLegacyGeometry()
        {
            Assert.AreEqual(19, FaceCapture.Steps.Length);
            foreach (string step in FaceCapture.Steps) StringAssert.DoesNotContain("Puff", step);
            frame[(int)C.CheekPuff] = frame[FaceMotion.Size] = float.NaN;
            frame[(int)C.JawOpen] = .2f;
            var fit = Sample("Neutral").Finish(new FaceCalibration());
            Assert.AreEqual(.2f, fit.neutral[(int)C.JawOpen], .001f);
            frame[(int)C.JawOpen] = float.NaN;
            Assert.False(new FaceCapture(0).Add(0, frame, 1));
        }

        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void OldPerformerRetainsSmileButCannotReactivatePuff(int version)
        {
            var dir = Path.Combine(Path.GetTempPath(), "StudioFace-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var m = new FaceMotion { RequireSideCalibration = true };
                var cal = m.Calibration;
                cal.peak[(int)C.MouthSmileLeft] = .5f;
                cal.both.trained = true;
                cal.both.weight[0] = 1;
                cal.both.span[0] = .1f;
                string file = Path.Combine(dir, FaceStore.Fingerprint(System.Text.Encoding.UTF8.GetBytes("performer")) + ".json");
                File.WriteAllText(file, "{\"version\":" + version + ",\"identity\":\"performer\",\"calibration\":" +
                    JsonUtility.ToJson(cal) + "}");
                var store = new FaceStore(dir);
                Assert.AreEqual("Loaded", store.Load("performer", m));
                Assert.AreEqual(.5f, m.Calibration.peak[(int)C.MouthSmileLeft]);
                foreach (var c in new[] { C.CheekPuff, C.CheekPuffLeft, C.CheekPuffRight })
                    frame[(int)c] = 1;
                for (int n = 0; n < 2; n++)
                {
                    m.MirrorMotion = n == 1;
                    Assert.True(m.Accept(m.Session, n, n, n, frame));
                    m.Tick(n, .04f);
                    foreach (float value in m.Output) Assert.Zero(value);
                }
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test] public void ShiftAndSmileSurviveMirrorAndLossWithoutCrossTalk()
        {
            var m = new FaceMotion { MirrorMotion = true };
            int shift = (int)C.MouthLeft, smile = (int)C.MouthSmileLeft;
            frame[shift] = .8f;
            frame[(int)C.MouthRight] = .2f;
            frame[smile] = .7f;
            m.Calibration = Sample("Shift left").Finish(m.Calibration);
            Assert.Zero(m.Calibration.peak[smile]);
            m.Accept(m.Session, 1, 0, 0, frame);
            m.Tick(0, .05f);
            Assert.Greater(m.Target[(int)C.MouthRight], .7f);
            Assert.Greater(m.Target[smile + 1], .6f);
            Assert.Zero(m.Target[shift]);
            m.Tick(1, .05f);
            Assert.AreEqual(FaceState.Lost, m.State);
            foreach (float value in m.Output) Assert.Zero(value);
            m.MirrorMotion = false;
            m.Accept(m.Session, 2, 1.1, 1.1, frame);
            m.Tick(1.1, .05f);
            Assert.Greater(m.Output[shift], 0);
            Assert.Greater(m.Output[smile], 0);
            Assert.Zero(m.Output[smile + 1]);
        }

        [TestCase(0f)]
        [TestCase(.65f)]
        public void SmileDoesNotLearnOrInventSquint(float squint)
        {
            var m = new FaceMotion();
            frame[(int)C.MouthSmileLeft] = frame[(int)C.MouthSmileRight] = .8f;
            frame[(int)C.EyeSquintLeft] = squint;
            m.Calibration = Sample("Smile").Finish(m.Calibration);
            Assert.Zero(m.Calibration.peak[(int)C.EyeSquintLeft]);
            m.Accept(0, 1, 0, 0, frame);
            m.Tick(0, .02f);
            Assert.AreEqual(1, m.Target[(int)C.MouthSmileLeft], .001f);
            Assert.AreEqual(squint > 0, m.Target[(int)C.EyeSquintLeft] > .5f);
        }

        [Test] public void BrowsWithOpenEyesAndJawOnlyUpdateReliableTargets()
        {
            var m = new FaceMotion();
            m.Calibration.peak[(int)C.BrowOuterUpRight] = .75f;
            frame[(int)C.BrowInnerUp] = frame[(int)C.BrowOuterUpLeft] = .7f;
            frame[(int)C.EyeWideLeft] = frame[(int)C.JawOpen] = .9f;
            var stage = Sample("Raise brows");
            m.Calibration = stage.Finish(m.Calibration);
            StringAssert.Contains("BrowOuterUpRight", stage.Feedback);
            Assert.AreEqual(.75f, m.Calibration.peak[(int)C.BrowOuterUpRight]);
            m.Accept(0, 1, 0, 0, frame);
            m.Tick(0, .02f);
            foreach (C c in new[] { C.EyeWideLeft, C.JawOpen })
            {
                Assert.Zero(m.Calibration.peak[(int)c]);
                Assert.Greater(m.Target[(int)c], .8f);
            }
        }

        [TestCase(.25f, true)]
        [TestCase(.79f, false)]
        [TestCase(.95f, false)]
        public void WinkNeedsDirectionAfterSubtractingRest(float other, bool expected)
        {
            var cal = new FaceCalibration();
            cal.neutral[(int)C.EyeBlinkLeft] = .1f;
            frame[(int)C.EyeBlinkLeft] = .9f;
            frame[(int)C.EyeBlinkRight] = other;
            var stage = Sample("Close left");
            Assert.AreEqual(expected, stage.Finish(cal) != null);
            var m = new FaceMotion { Calibration = cal };
            m.Accept(0, 1, 0, 0, frame);
            m.Tick(0, .02f);
            Assert.Greater(m.Target[(int)C.EyeBlinkRight], .1f);
        }

        [Test] public void StableMedianRejectsSustainedJitterButToleratesAnOutlier()
        {
            int jaw = (int)C.JawOpen;
            frame[jaw] = .7f;
            var stage = Sample("Open jaw");
            frame[jaw] = 0;
            stage.Add(.4, frame, 1);
            Assert.AreEqual(.7f, stage.Finish(new FaceCalibration()).peak[jaw]);
            for (int i = 1; i <= 9; i++) stage.Add(.4 + i / 30d, frame, 1);
            Assert.Null(stage.Finish(new FaceCalibration()));
        }
    }
}
