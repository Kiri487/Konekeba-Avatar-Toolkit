using NUnit.Framework;
using Studio.Validation;
using UnityEngine;

namespace Studio.Tests
{
    public class WristSpacingTests
    {
        const float Pad = .08f * .84f;

        static HandSample Sample(float x, float y, float aspect, float scale = 1)
        {
            var s = new HandSample();
            for (int i = 0; i < HandSample.Count; ++i)
            {
                float dx = i == 0 ? 0 : ((i-1)/4-2.5f)*.014f;
                float dy = i == 0 ? 0 : -.08f - ((i-1)%4)*.02f;
                s.Image[i] = new BodyPoint(x+dx*scale, y+dy*aspect*scale, 0, 1, 1);
                // Different translations in each local frame must cancel.
                s.World[i] = new BodyPoint(dx+x*.1f, dy-.03f, .01f, 1, 1);
            }
            return s;
        }

        [TestCase(4f/3, 1f, false)]
        [TestCase(16f/9, 1.4f, true)]
        [TestCase(9f/16, .75f, false)]
        public void PreservesMidpointAndMapsBothAxes(float aspect, float size, bool mirror)
        {
            var a = Sample(.54f, .5f+.03f*aspect, aspect);
            var b = Sample(.46f, .5f, aspect);
            var l = new Vector3(-.09f, .03f, .25f);
            var r = new Vector3(.09f, .07f, .29f);
            if (mirror) (a,b) = (b,a);
            var shift = WristSpacing.LeftShift(a,b,aspect,mirror,r-l,mirror ? -.02f : .02f,Pad*size,.6f);
            var expected = new Vector3(.08f*size, (mirror ? -1 : 1)*.03f*size,
                .02f + (mirror ? -1 : 1)*.01f*size);
            Assert.Less(((r-shift)-(l+shift)-expected).magnitude, .00001f);
            Assert.Less(((r-shift)+(l+shift)-(l+r)).magnitude, .00001f);
        }

        [Test]
        public void CrossedOrderIsPreservedAndMovementIsBounded()
        {
            var d = Vector3.left*.23f;
            var shift = WristSpacing.LeftShift(Sample(.47f,.5f,1),Sample(.53f,.5f,1),1,false,d,0,Pad,.5f);
            Assert.AreEqual(.075f, shift.magnitude, .00001f);
            Assert.Less((d-2*shift).x, 0);
        }

        [Test]
        public void RejectsDepthOverlapBadScaleAndDistantHands()
        {
            var a = Sample(.54f,.5f,1);
            var b = Sample(.46f,.5f,1);
            Vector3 Shift(HandSample other, float depth = 0) =>
                WristSpacing.LeftShift(a,other,1,false,Vector3.right*.15f,depth,Pad,.6f);
            Assert.AreNotEqual(Vector3.zero,Shift(b));
            Assert.AreEqual(Vector3.zero,Shift(b,.25f));
            Assert.AreEqual(Vector3.zero,Shift(Sample(.46f,.5f,1,2)));
            Assert.AreEqual(Vector3.zero,Shift(Sample(.1f,.5f,1)));
            Assert.AreEqual(Vector3.zero,Shift(Sample(.46f,.5f,1,0)));
            b.World[17] = new BodyPoint(float.NaN,0,0,1,1);
            Assert.AreEqual(Vector3.zero,Shift(b));
        }
    }
}
