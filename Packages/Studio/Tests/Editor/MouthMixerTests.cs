using NUnit.Framework;
using C = Studio.FaceChannel;

namespace Studio.Validation.Tests
{
    public sealed class MouthMixerTests
    {
        const float Dt = .02f;
        readonly float[] face = new float[FaceMotion.Size];
        MouthMixer mouth;

        [SetUp]
        public void SetUp()
        {
            System.Array.Clear(face, 0, face.Length);
            mouth = new MouthMixer();
        }

        float Jaw => mouth.Output[(int)C.JawOpen];

        void Run(float level, bool mic = true, bool live = true, float limit = 1, int steps = 100)
        {
            for (int i = 0; i < steps; i++) mouth.Tick(face, live, level, mic, limit, Dt);
        }

        [TestCase(MouthMode.Hybrid, false)]
        [TestCase(MouthMode.Camera, true)]
        public void CameraResultIsUntouchedWithoutVoice(MouthMode mode, bool mic)
        {
            mouth.Mode = mode;
            for (int i = 1; i < face.Length; i++) face[i] = i * .01f;
            Run(1, mic);
            CollectionAssert.AreEqual(face, mouth.Output);
        }

        [Test]
        public void HybridTakesTheWiderOpeningAndKeepsTheSmile()
        {
            face[(int)C.JawOpen] = .1f;
            face[(int)C.MouthClose] = .5f;
            face[(int)C.MouthSmileLeft] = .8f;
            Run(1);
            Assert.AreEqual(MouthMixer.DefaultMix, Jaw, .001f);
            Assert.AreEqual(.8f, mouth.Output[(int)C.MouthSmileLeft]);
            Assert.Less(mouth.Output[(int)C.MouthClose], .1f);
            // Opening the mouth silently still works.
            face[(int)C.JawOpen] = .9f;
            Run(0);
            Assert.AreEqual(.9f, Jaw);
            Assert.AreEqual(.5f, mouth.Output[(int)C.MouthClose]);
            // A hidden face hands over to voice completely.
            face[(int)C.JawOpen] = 0;
            Run(1, live: false);
            Assert.AreEqual(1, Jaw, .001f);
        }

        [Test]
        public void VoiceModeIgnoresCameraLipsButNotCorners()
        {
            mouth.Mode = MouthMode.Voice;
            face[(int)C.JawOpen] = face[(int)C.MouthPucker] = 1;
            face[(int)C.MouthFrownRight] = .4f;
            Run(0);
            Assert.Zero(Jaw);
            Assert.Zero(mouth.Output[(int)C.MouthPucker]);
            Assert.AreEqual(.4f, mouth.Output[(int)C.MouthFrownRight]);
            Run(.5f);
            Assert.AreEqual(.5f, Jaw, .001f);
        }

        [TestCase(MouthMode.Hybrid)]
        [TestCase(MouthMode.Voice)]
        public void LosingTheMicrophoneClosesSmoothly(MouthMode mode)
        {
            mouth.Mode = mode;
            Run(1);
            float previous = Jaw;
            Assert.Greater(previous, .5f);
            for (int i = 0; i < 50; i++)
            {
                Run(0, mic: false, steps: 1);
                Assert.LessOrEqual(Jaw, previous);
                Assert.Less(previous - Jaw, .35f);
                previous = Jaw;
            }
            Assert.Zero(Jaw);
        }

        [Test]
        public void SwitchingModesDoesNotJump()
        {
            face[(int)C.JawOpen] = 1;
            Run(0);
            foreach (var mode in new[] { MouthMode.Voice, MouthMode.Camera, MouthMode.Voice, MouthMode.Hybrid })
            {
                mouth.Mode = mode;
                for (int i = 0; i < 40; i++)
                {
                    float previous = Jaw;
                    Run(0, steps: 1);
                    Assert.Less(System.Math.Abs(Jaw - previous), .2f);
                }
            }
            Assert.AreEqual(1, Jaw);
        }

        [Test]
        public void ModelLimitAndInvalidInputAreRespected()
        {
            mouth.Mode = MouthMode.Voice;
            mouth.Strength = 2;
            Run(1, limit: .3f);
            Assert.AreEqual(.3f, Jaw);
            Run(1, limit: 0);
            Assert.Zero(Jaw);
            Run(float.NaN);
            Assert.Zero(Jaw);
            mouth.Mix = 0;
            mouth.Strength = float.NaN;
            Assert.AreEqual(MouthMixer.DefaultMix, mouth.Mix);
            Assert.AreEqual(2, mouth.Strength);
        }
    }
}
