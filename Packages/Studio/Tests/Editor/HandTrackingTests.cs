using NUnit.Framework;

namespace Studio.Tests
{
    public class HandTrackingTests
    {
        static HandSample Sample(float x, HandSide label = HandSide.Unknown, float tag = 0)
        {
            var s = new HandSample { Label = label, LabelScore = .99f };
            for (int i = 0; i < 21; i++)
            {
                s.Image[i] = new BodyPoint(x, .4f, -.02f*i, float.NaN, float.NaN);
                s.World[i] = new BodyPoint(tag, .01f*i, 0, float.NaN, float.NaN);
            }
            return s;
        }

        static BodyPose Pose(long id, double time, float left, float right)
        {
            var p = new BodyPose();
            p.Begin(id, time, true);
            p.Set(BodyJoint.LeftWrist, new BodyPoint(left, .4f, 0, 1, 1), default);
            p.Set(BodyJoint.RightWrist, new BodyPoint(right, .4f, 0, 1, 1), default);
            return p;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CrossingReorderedAndMisclassified(bool mirrored)
        {
            var h = new HandTracking();
            float X(float x) => mirrored ? 1-x : x;
            for (int i = 1; i <= 7; i++)
            {
                float l = X(.9f - .1f*i), r = 1-l;
                double t = i*.05;
                h.Body(Pose(i, t, l, r), t);
                var a = Sample(l, HandSide.Left, 1);
                var b = Sample(r, HandSide.Left, 2);
                h.Push(i, t, t, i%2 == 0 ? b : a, i%2 == 0 ? a : b, mirrored);
                Assert.AreEqual(i == 4 ? HandState.Held : HandState.Measured, h.Left.State);
                Assert.NotNull(h.First);
                Assert.NotNull(h.Second);
                Assert.AreEqual(1, h.Left.Sample.World[20].X);
                Assert.AreEqual(2, h.Right.Sample.World[20].X);
            }
        }

        [Test]
        public void AmbiguousSingleLabelDoesNotInventAnatomicalIdentity()
        {
            var h = new HandTracking();
            var sample = Sample(.5f, HandSide.Right);
            h.Push(1, 1, 1, sample, null);
            Assert.AreEqual(HandState.Missing, h.Left.State);
            Assert.AreEqual(HandState.Missing, h.Right.State);
            Assert.AreEqual(HandSide.Right, h.First.Label);
            h.Tick(1.26);
            Assert.IsNull(h.First);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void VelocityCarriesCrossingWithoutPoseAndWithReversedLabels(bool reversed)
        {
            var l = reversed ? HandSide.Right : HandSide.Left;
            var r = reversed ? HandSide.Left : HandSide.Right;
            var h = new HandTracking();
            for (int i = 0; i < 6; i++)
            {
                float x = .75f - .1f*i;
                h.Push(i+1, 1+i*.05, 1+i*.05, Sample(1-x, r, 2), Sample(x, l, 1));
                Assert.AreEqual(1, h.Left.Sample.World[0].X);
                Assert.AreEqual(2, h.Right.Sample.World[0].X);
            }
        }

        // Hands meet, one disappears, and the survivor was first taken by the wrong track.
        [TestCase(false)]
        [TestCase(true)]
        public void SurvivorLeavesWrongTrackWhenBodyAndLabelAgree(bool mirrored)
        {
            var h = new HandTracking();
            float X(float x) => mirrored ? 1-x : x;
            var label = mirrored ? HandSide.Left : HandSide.Right;
            for (int i = 1; i <= 3; i++)
            {
                double t = i*.06;
                h.Body(Pose(i, t, X(.52f), X(.38f)), t);
                h.Push(i, t, t, Sample(X(.52f)), null, mirrored);
                Assert.AreEqual(i, h.Left.Sequence);
            }
            h.Body(Pose(4, .24, X(.66f), X(.48f)), .24);
            h.Push(4, .24, .24, Sample(X(.52f), label), null, mirrored);
            Assert.AreEqual(4, h.Right.Sequence);
            Assert.False(h.Right.LabelConflict);
            Assert.AreEqual(HandState.Held, h.Left.State);
        }

        [Test]
        public void UnmirroredLabelsAreAnatomicalAndCannotOverrideTheBody()
        {
            var h = new HandTracking();
            h.Body(Pose(1, 1, .7f, .3f), 1);
            h.Push(1, 1, 1, Sample(.7f, HandSide.Left), Sample(.3f, HandSide.Right));
            Assert.False(h.Left.LabelConflict || h.Right.LabelConflict);
            h.Body(Pose(2, 1.05, .7f, .3f), 1.05);
            h.Push(2, 1.05, 1.05, Sample(.7f, HandSide.Right), Sample(.3f, HandSide.Left));
            Assert.AreEqual(.7f, h.Left.Sample.Image[0].X);
            Assert.True(h.Left.LabelConflict && h.Right.LabelConflict);
        }

        [Test]
        public void MissingOneHandAndStaleHistoryAreIndependent()
        {
            var h = new HandTracking();
            var a = Sample(.8f);
            h.Push(1, 1, 1, a, Sample(.2f));
            a.Image[0] = default;
            h.Push(2, 1.05, 1.05, Sample(.22f, HandSide.Right), null);
            Assert.AreEqual(HandState.Held, h.Left.State);
            Assert.AreEqual(.8f, h.Left.Sample.Image[0].X);
            Assert.AreEqual(1, h.Left.Sequence);
            Assert.AreEqual(2, h.Right.Sequence);
            h.Push(3, 1.26, 1.26, Sample(.23f), null);
            Assert.AreEqual(HandState.Missing, h.Left.State);
            Assert.AreEqual(HandState.Measured, h.Right.State);
            h.Push(4, 1.27, 1.27, Sample(.78f), null);
            Assert.AreEqual(HandState.Measured, h.Left.State);
            h.Tick(1.6);
            Assert.AreEqual(HandState.Missing, h.Left.State);
            Assert.AreEqual(HandState.Missing, h.Right.State);
        }

        [Test]
        public void NearestCaptureSurvivesDifferentRatesAndLateResults()
        {
            var h = new HandTracking();
            h.Face(1, 1, true, 1.1);
            h.Face(3, 1.07, true, 1.1);
            h.Face(2, 1.05, false, 1.1);
            h.Body(Pose(1, .93, .8f, .2f), 1.1);
            h.Push(2, 1.05, 1.1, Sample(.8f), null);
            Assert.AreEqual(3, h.FacePair.Sequence);
            Assert.AreEqual(0, h.PosePair.Sequence);
            h.Body(Pose(2, 1.05, .8f, .2f), 1.11);
            h.Tick(1.11);
            Assert.AreEqual(2, h.PosePair.Sequence);
            Assert.False(h.Push(1, 1.06, 1.12, null, null));
            Assert.False(h.Push(4, 1.04, 1.12, null, null));
            Assert.False(h.Push(5, 1.13, 1.12, null, null));
            Assert.False(h.Push(6, double.NaN, 1.12, null, null));
            h.Face(4, 1.12, false, 1.12);
            h.Push(4, 1.12, 1.12, null, null);
            Assert.False(h.FacePair.Detected);
            Assert.AreEqual(HandState.Held, h.Left.State);
            Assert.False(h.Push(7, 1.13, 1.5, Sample(.8f), null));
            Assert.AreEqual(0, h.FacePair.Sequence);
            Assert.AreEqual(HandState.Missing, h.Left.State);
        }

        [Test]
        public void RejectBadPointsAndKeepUnknownScoresSeparate()
        {
            var h = new HandTracking();
            var a = Sample(.8f, HandSide.Right);
            a.World[20] = new BodyPoint(float.NaN, 0, 0, 1, 1);
            h.Push(1, 1, 1, a, Sample(.2f));
            Assert.AreEqual(HandState.Missing, h.Left.State);
            Assert.True(float.IsNaN(h.Right.Sample.DetectionConfidence));
            Assert.AreEqual(.99f, h.Right.Sample.LabelScore);
            a = Sample(.8f);
            a.LabelScore = 2;
            Assert.False(a.Valid());
            h.Push(2, 1.02, 1.02, null, null);
            Assert.AreEqual(HandState.Held, h.Right.State);
        }
    }
}
