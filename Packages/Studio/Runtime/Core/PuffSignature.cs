using System;

namespace Studio
{
    // Legacy performer data only. Preserve on load and save.
    [Serializable]
    public sealed class CheekBaseline
    {
        public bool ready;
        public float[] rest = new float[FaceGeometry.Features], noise = new float[3];
        public float score, scoreNoise, yaw, pitch;

        public bool Valid()
        {
            if (rest?.Length != FaceGeometry.Features || noise?.Length != 3 ||
                !(score >= 0 && score <= 1 && scoreNoise >= 0 && scoreNoise <= .5f &&
                  Math.Abs(yaw) <= 45 && Math.Abs(pitch) <= 45)) return false;
            foreach (float value in rest) if (!(Math.Abs(value) < 2)) return false;
            foreach (float value in noise) if (!(value >= 0 && value < 2)) return false;
            return !ready || (rest[0] > .2f && rest[3] > .2f);
        }

        public CheekBaseline Copy() => new CheekBaseline
        {
            ready = ready, rest = (float[])rest.Clone(), noise = (float[])noise.Clone(),
            score = score, scoreNoise = scoreNoise, yaw = yaw, pitch = pitch
        };
    }

    // One fitted action. Stored with the performer, independent of avatar and mirror mode.
    [Serializable]
    public sealed class PuffSignature
    {
        public bool trained;
        public float[] rest = new float[6], span = new float[3], dead = new float[3], weight = new float[3];
        public float scoreRest, scoreSpan, yaw, pitch;

        public PuffSignature Copy() => new PuffSignature
        {
            trained = trained, scoreRest = scoreRest, scoreSpan = scoreSpan, yaw = yaw, pitch = pitch,
            rest = (float[])rest.Clone(), span = (float[])span.Clone(),
            dead = (float[])dead.Clone(), weight = (float[])weight.Clone()
        };

        public bool Valid()
        {
            if (rest?.Length != 6 || span?.Length != 3 || dead?.Length != 3 || weight?.Length != 3 ||
                !(scoreRest >= 0 && scoreRest <= 1 && scoreSpan >= 0 && scoreSpan <= 1 &&
                Math.Abs(yaw) <= 45 && Math.Abs(pitch) <= 45)) return false;
            foreach (float value in rest) if (!(Math.Abs(value) < 2)) return false;
            float total = 0;
            for (int k = 0; k < 3; k++)
            {
                if (!(weight[k] >= 0 && weight[k] <= 1 && span[k] >= 0 && span[k] <= 4 &&
                    dead[k] >= 0 && dead[k] <= .5f)) return false;
                if (weight[k] > 0 && span[k] < FaceCalibration.Epsilon) return false;
                total += weight[k];
            }
            return trained ? Math.Abs(total - 1) < .001f : total == 0;
        }

    }
}
