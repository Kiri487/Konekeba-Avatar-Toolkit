using System;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public class RecolorTests
    {
        // Calculated apart from the shader, with the published formulas.
        [TestCase(DyeBlend.Multiply, 0.240f, 0.240f, 0.180f)]
        [TestCase(DyeBlend.Screen, 0.860f, 0.760f, 0.920f)]
        [TestCase(DyeBlend.Overlay, 0.720f, 0.480f, 0.360f)]
        [TestCase(DyeBlend.LinearLight, 0.400f, 0.600f, 1.000f)]
        [TestCase(DyeBlend.Normal, 0.300f, 0.600f, 0.900f)]
        [TestCase(DyeBlend.Darken, 0.300f, 0.400f, 0.200f)]
        [TestCase(DyeBlend.ColorBurn, 0.333f, 0.000f, 0.111f)]
        [TestCase(DyeBlend.LinearBurn, 0.100f, 0.000f, 0.100f)]
        [TestCase(DyeBlend.Lighten, 0.800f, 0.600f, 0.900f)]
        [TestCase(DyeBlend.ColorDodge, 1.000f, 1.000f, 1.000f)]
        [TestCase(DyeBlend.LinearDodge, 1.000f, 1.000f, 1.000f)]
        [TestCase(DyeBlend.SoftLight, 0.736f, 0.446f, 0.398f)]
        [TestCase(DyeBlend.HardLight, 0.480f, 0.520f, 0.840f)]
        [TestCase(DyeBlend.VividLight, 0.667f, 0.500f, 1.000f)]
        [TestCase(DyeBlend.PinLight, 0.600f, 0.400f, 0.800f)]
        [TestCase(DyeBlend.HardMix, 1.000f, 1.000f, 1.000f)]
        [TestCase(DyeBlend.Difference, 0.500f, 0.200f, 0.700f)]
        [TestCase(DyeBlend.Exclusion, 0.620f, 0.520f, 0.740f)]
        [TestCase(DyeBlend.Subtract, 0.500f, 0.000f, 0.000f)]
        [TestCase(DyeBlend.Divide, 1.000f, 0.667f, 0.222f)]
        [TestCase(DyeBlend.DarkerColor, 0.800f, 0.400f, 0.200f)]
        [TestCase(DyeBlend.LighterColor, 0.300f, 0.600f, 0.900f)]
        [TestCase(DyeBlend.Hue, 0.255f, 0.555f, 0.855f)]
        [TestCase(DyeBlend.Saturation, 0.800f, 0.400f, 0.200f)]
        [TestCase(DyeBlend.Color, 0.255f, 0.555f, 0.855f)]
        [TestCase(DyeBlend.Luminosity, 0.845f, 0.445f, 0.245f)]
        public void DyesMixAsInPaintPrograms(DyeBlend blend, float r, float g, float b)
        {
            var color = Paint(new Recolor { on = true, strength = 100, blend = blend, dye = new Color(.3f, .6f, .9f) });
            Assert.AreEqual(r, color.r, .015f, "red");
            Assert.AreEqual(g, color.g, .015f, "green");
            Assert.AreEqual(b, color.b, .015f, "blue");
            Assert.AreEqual(.5f, color.a, .01f, "Transparency stays");
        }

        [Test]
        public void EveryModeHasItsNumberInOldFiles()
        {
            Assert.AreEqual(26, Enum.GetValues(typeof(DyeBlend)).Length);
            Assert.AreEqual(new[] { 0, 1, 2, 3, 4 }, new[] { (int)DyeBlend.Multiply, (int)DyeBlend.Screen, (int)DyeBlend.Overlay,
                (int)DyeBlend.LinearLight, (int)DyeBlend.Normal });
        }

        static Color Paint(Recolor recolor)
        {
            var picture = new Texture2D(4, 4);
            var read = new Texture2D(4, 4);
            RenderTexture painted = null;
            try
            {
                var pixels = new Color[16];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(.8f, .4f, .2f, .5f);
                picture.SetPixels(pixels);
                picture.Apply();
                painted = recolor.Paint(picture);
                Assert.NotNull(painted);
                var active = RenderTexture.active;
                RenderTexture.active = painted;
                read.ReadPixels(new Rect(0, 0, 4, 4), 0, 0);
                RenderTexture.active = active;
                return read.GetPixel(1, 1);
            }
            finally
            {
                if (painted) Recolor.Release(painted);
                UnityEngine.Object.DestroyImmediate(picture);
                UnityEngine.Object.DestroyImmediate(read);
            }
        }
    }
}
