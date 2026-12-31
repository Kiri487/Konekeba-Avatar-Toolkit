using System;

namespace Studio
{
    [Serializable]
    public sealed class FaceCalibration
    {
        public float[] neutral = new float[FaceMotion.Size];
        public float[] peak = new float[FaceMotion.Size];
        public bool sideNeutral, gazeNeutral;
        public float tiltNoise, puffNoise;
        public float widthCenter;
        public float[] restNoise = new float[FaceMotion.Size];
        public PuffSignature both = new PuffSignature(), left = new PuffSignature(), right = new PuffSignature();
        public CheekBaseline cheeks = new CheekBaseline();
        public bool UsesWidth => peak[(int)FaceChannel.CheekWidth] > 0;

        public FaceCalibration Copy() => new FaceCalibration
        {
            neutral = (float[])neutral.Clone(), peak = (float[])peak.Clone(), sideNeutral = sideNeutral, gazeNeutral = gazeNeutral,
            tiltNoise = tiltNoise, puffNoise = puffNoise,
            restNoise = (float[])restNoise.Clone(), widthCenter = widthCenter,
            both = both.Copy(), left = left.Copy(), right = right.Copy(), cheeks = cheeks.Copy()
        };

        public float Noise(int i)
        {
            if (i < FaceMotion.Geometry) return restNoise[i];
            if (i >= FaceMotion.Angles) return 0;
            return i < (int)FaceChannel.CheekPuffLeft ? tiltNoise : puffNoise;
        }

        // Numerical guard for identical readings. Actual separation depends on measured noise.
        public const float Epsilon = 1e-6f;
        public float MinimumSpan(int i) => Math.Max(Epsilon, 4 * Noise(i));

        public bool Valid()
        {
            if (neutral?.Length != FaceMotion.Size || !FaceMotion.Valid(neutral) || peak == null ||
                peak.Length != FaceMotion.Size || both?.Valid() != true || left?.Valid() != true ||
                right?.Valid() != true || cheeks?.Valid() != true) return false;
            if (!(tiltNoise >= 0 && tiltNoise <= .051f && puffNoise >= 0 && puffNoise <= .051f)) return false;
            if (!(widthCenter >= 0 && widthCenter <= 1) || restNoise == null || restNoise.Length != FaceMotion.Size)
                return false;
            foreach (float noise in restNoise) if (!(noise >= 0 && noise <= .5f)) return false;
            if (UsesWidth && (neutral[0] <= .3f || peak[0] >= .95f || peak[(int)FaceChannel.CheekPuff] != 0))
                return false;
            for (int i = 0; i < peak.Length; i++)
                if (!(peak[i] == 0 || (peak[i] <= 1 && peak[i] - neutral[i] >= MinimumSpan(i))))
                    return false;
            return true;
        }
    }

    [Serializable]
    public sealed class FaceRule
    {
        public bool enabled = true;
        public float gain = 1, dead = .035f, curve = 1, limit = 1;
        public string key = "";
        public bool Valid => gain >= 0 && gain <= 4 && dead >= 0 && dead <= .5f &&
            curve >= .25f && curve <= 3 && limit >= 0 && limit <= 1 && (key == null || key.Length <= 2048);
    }

    // Small per-model corrections to the surface points the hands aim at.
    [Serializable]
    public sealed class SurfaceAdjust
    {
        public float cheekSpread = 1, faceLift, shoulderSpread, shoulderLift;

        static bool Offset(float value) => value >= -.3f && value <= .3f;
        public bool Valid => cheekSpread >= .5f && cheekSpread <= 1.5f &&
            Offset(faceLift) && Offset(shoulderSpread) && Offset(shoulderLift);
    }

    // The last one is no part of the rebound: the iris while the eyes are wide open.
    public enum ReboundPart { Lids, Bigger, Smaller, Wide }

    [Serializable]
    public sealed class ReboundShape
    {
        public const float Most = 3;
        public string left = "", right = "";
        public float amount = 1;
        public bool Valid => !string.IsNullOrEmpty(left) && !string.IsNullOrEmpty(right) && left.Length <= 2048 && right.Length <= 2048 &&
            amount >= 0 && amount <= Most;
    }

    // Without a choice, shapes with known names are used.
    [Serializable]
    public sealed class ReboundShapes
    {
        public const int MaxShapes = 8;
        public bool chosen;
        public ReboundShape[] shapes = Array.Empty<ReboundShape>();
        public bool Valid => shapes != null && shapes.Length <= MaxShapes && Array.TrueForAll(shapes, s => s?.Valid == true);

        public bool Same(ReboundShapes other)
        {
            if (chosen != other.chosen || shapes.Length != other.shapes.Length) return false;
            for (int i = 0; i < shapes.Length; i++)
                if (shapes[i].left != other.shapes[i].left || shapes[i].right != other.shapes[i].right || shapes[i].amount != other.shapes[i].amount) return false;
            return true;
        }
    }

    [Serializable]
    public sealed class EyeReboundSettings
    {
        public bool enabled = true;
        public float duration = .429f, lid = 68, expansion = 80, compression = 8, second = 100;
        public ReboundShapes lids = new ReboundShapes(), bigger = new ReboundShapes(), smaller = new ReboundShapes();

        public ReboundShapes Of(ReboundPart part) => part == ReboundPart.Lids ? lids : part == ReboundPart.Bigger ? bigger : smaller;

        public bool Valid => lids?.Valid == true && bigger?.Valid == true && smaller?.Valid == true && duration >= .18f && duration <= .8f && lid >= 0 && lid <= 100 &&
            expansion >= 0 && expansion <= 100 && compression >= 0 && compression <= 20 &&
            second >= 0 && second <= 200;
    }

    [Serializable]
    public sealed class FaceProfile
    {
        public FaceRule[] rules = Defaults();
        // The shape and amount for an E, which has no channel of its own.
        public FaceRule mid = new FaceRule();
        public FaceRule RuleFor(FaceChannel channel) => channel == FaceChannel.Count ? mid : rules[(int)channel];
        public float hold = .3f, fade = .5f, smooth = .065f;

        public float neckShare = .23f, gazeSmooth = .065f;
        public bool gazeEnabled = true;
        // How far the iris shrinks while the eyes are wide open, with the shape that is known by its name.
        public bool wideIris = true;
        public float wideIrisAmount = 1;
        // Chosen ones have their own amounts.
        public ReboundShapes wideShapes = new ReboundShapes();
        public ReboundShapes ShapesOf(ReboundPart part) => part == ReboundPart.Wide ? wideShapes : rebound.Of(part);
        public ArmSettings arms = new ArmSettings();
        public HandSettings fingers = new HandSettings();
        public EyeReboundSettings rebound = new EyeReboundSettings();
        public SurfaceAdjust surface = new SurfaceAdjust();

        static float DefaultGain(int i) => i == (int)FaceChannel.Yaw ? 1.35f : 1.2f;

        static FaceRule[] Defaults()
        {
            var list = new FaceRule[FaceMotion.Size];
            for (int i = 0; i < list.Length; i++) list[i] = new FaceRule();
            for (int i = FaceMotion.Angles; i < list.Length; i++) list[i].gain = DefaultGain(i);
            return list;
        }

        public bool Valid()
        {
            if (rebound?.Valid != true || wideShapes?.Valid != true || mid?.Valid != true || surface?.Valid != true || arms?.Valid() != true || fingers?.Valid != true || rules == null || rules.Length != FaceMotion.Size || !(hold >= 0 && hold <= 2 &&
                neckShare >= 0 && neckShare <= 1 && wideIrisAmount >= 0 && wideIrisAmount <= 1 && gazeSmooth >= 0 && gazeSmooth <= .5f &&
                fade >= .05f && fade <= 3 && smooth >= 0 && smooth <= .5f)) return false;
            foreach (var rule in rules) if (rule == null || !rule.Valid) return false;
            return true;
        }
    }

    public enum FaceState { Waiting, Live, Holding, Returning, Lost }

    // All timings are monotonic seconds. Angles are signed degrees, shapes are unit scores.
    public sealed class FaceMotion
    {
        public const int Size = (int)FaceChannel.Count;
        public const int Angles = (int)FaceChannel.Pitch;
        public readonly float[] Raw = new float[FaceGeometry.SampleSize], Output = new float[Size], Target = new float[Size];
        readonly float[] held = new float[Size];
        public FaceCalibration Calibration = new FaceCalibration();
        public FaceProfile Profile = new FaceProfile();
        public bool MirrorMotion { get; set; }
        public bool RequireSideCalibration { get; set; }
        public const int Geometry = (int)FaceChannel.MouthTiltLeft;
        static readonly int[] Opposite = BuildOpposites();

        static int[] BuildOpposites()
        {
            var indices = new int[Size];
            for (int i = 0; i < Size; i++)
            {
                string name = ((FaceChannel)i).ToString();
                string other = name.EndsWith("Left", StringComparison.Ordinal) ? name.Substring(0, name.Length - 4) + "Right" :
                    name.EndsWith("Right", StringComparison.Ordinal) ? name.Substring(0, name.Length - 5) + "Left" : name;
                indices[i] = (int)Enum.Parse(typeof(FaceChannel), other);
            }
            return indices;
        }

        public static int OtherSide(int i) => Opposite[i];

        public FaceChannel SourceFor(FaceChannel target) =>
            MirrorMotion ? (FaceChannel)Opposite[(int)target] : target;
        public FaceState State { get; private set; }
        public double Last { get; private set; } = -1;
        public long Session { get; private set; }
        long sequence = -1;
        double watermark = -1, resume;
        bool fresh;
        bool detected;

        public void Reset()
        {
            Session++;
            Last = watermark = -1;
            sequence = -1;
            fresh = detected = false;
            Array.Clear(reopening, 0, reopening.Length);
            State = FaceState.Waiting;
            foreach (var buffer in new[] { Raw, Output, Target, held }) Array.Clear(buffer, 0, buffer.Length);
        }

        // Another model follows the same performer without starting over. Its own profile stays.
        public void Continue(FaceMotion from)
        {
            foreach (var (source, target) in new[] { (from.Raw, Raw), (from.Output, Output), (from.Target, Target),
                (from.held, held), (from.reopening, reopening) }) Array.Copy(source, target, source.Length);
            Calibration = from.Calibration;
            RequireSideCalibration = from.RequireSideCalibration;
            MirrorMotion = from.MirrorMotion;
            State = from.State;
            Last = from.Last;
            Session = from.Session;
            sequence = from.sequence;
            watermark = from.watermark;
            resume = from.resume;
            fresh = from.fresh;
            detected = from.detected;
        }

        // Time in which nothing could arrive does not count as a lost face.
        public void Skip(double seconds)
        {
            if (Last >= 0) Last += seconds;
        }

        public static bool Active(FaceChannel c) => c > FaceChannel.CheekWidth && c < FaceChannel.Count &&
            c != FaceChannel.CheekPuff && c != FaceChannel.CheekPuffLeft && c != FaceChannel.CheekPuffRight;

        public static bool Valid(float[] input)
        {
            if (input == null || (input.Length != Size && input.Length != FaceGeometry.SampleSize)) return false;
            for (int i = 0; i < Size; i++)
                if (Active((FaceChannel)i) && !(i < Angles ? input[i] >= 0 && input[i] <= 1 : Math.Abs(input[i]) <= 180)) return false;
            return true;
        }

        public bool Accept(long session, long id, double stamp, double now, float[] input, float confidence = 1)
        {
            if (session != Session || id <= sequence || !(stamp >= 0 && stamp > watermark &&
                stamp <= now && now - stamp <= .25)) return false;
            sequence = id;
            watermark = stamp;
            fresh = detected = confidence >= .5f && confidence <= 1 && Valid(input);
            if (!detected) return false;
            if (Last < 0 || State == FaceState.Lost || State == FaceState.Returning ||
                now - Last > Math.Max(.12, Profile.hold)) resume = now;
            Last = stamp;
            for (int i = 1; i < Size; i++) if (Active((FaceChannel)i)) Raw[i] = input[i];
            return true;
        }

        public static bool Gaze(int i) => i >= (int)FaceChannel.EyeLookDownLeft && i <= (int)FaceChannel.EyeLookUpRight;
        public static float Cap(int i) => i == (int)FaceChannel.Yaw ? 65 : i == (int)FaceChannel.Roll ? 35 : 45;
        public static float Clamp(float f) => Math.Max(0, Math.Min(1, f));

        float Normalize(int i)
        {
            var r = Profile.rules[i];
            if (!r.enabled || !Active((FaceChannel)i)) return 0;
            // Calibration belongs to the performer. Tuning and bindings belong to the avatar.
            int source = (int)SourceFor((FaceChannel)i);
            var zero = Calibration.neutral[source];
            var diff = Raw[source] - zero;
            if (Gaze(i) && !Profile.gazeEnabled) return 0;
            if (MirrorMotion && (i == (int)FaceChannel.Yaw || i == (int)FaceChannel.Roll)) diff = -diff;
            bool angle = i >= Angles;
            float peak = Calibration.peak[source];
            if (RequireSideCalibration && i >= Geometry && !angle &&
                (!Calibration.sideNeutral || peak == 0)) return 0;
            float span = angle ? Cap(i) : Math.Max(FaceCalibration.Epsilon, (peak > 0 ? peak : 1) - zero);
            // Ignore small changes within two standard deviations of the resting pose.
            float dead = Math.Max(r.dead, Math.Min(.5f, 2 * Calibration.Noise(source) / span));
            float x = Clamp(((angle ? Math.Abs(diff) : diff) / span - dead) / (1 - dead));
            var value = Tune(r, x);
            return angle ? Math.Sign(diff) * value * span : value;
        }

        static float Tune(FaceRule r, float x) => Math.Min(r.limit, (float)Math.Pow(x, r.curve) * r.gain);

        void Opposing(FaceChannel a, FaceChannel b)
        {
            float diff = Target[(int)a] - Target[(int)b];
            Target[(int)a] = Math.Max(0, diff);
            Target[(int)b] = Math.Max(0, -diff);
        }

        readonly float[] reopening = new float[2];

        public void Tick(double now, float dt)
        {
            dt = Math.Max(0, Math.Min(.05f, dt));
            if (Last < 0) return;
            double age = Math.Max(0, now - Last);
            bool received = fresh;
            fresh = false;
            if (!detected || (!received && age > .12))
            {
                float t = Clamp((float)(age - Profile.hold) / Profile.fade);
                State = t >= 1 ? FaceState.Lost : t > 0 ? FaceState.Returning : FaceState.Holding;
                for (int i = 1; i < Size; i++)
                {
                    if (!Profile.rules[i].enabled || t >= 1) held[i] = 0;
                    Output[i] = held[i] * (1 - t * t * (3 - 2 * t));
                }
                return;
            }
            State = FaceState.Live;
            for (int i = 1; i < Size; i++) Target[i] = Normalize(i);
            Opposing(FaceChannel.MouthLeft, FaceChannel.MouthRight);
            Opposing(FaceChannel.MouthTiltLeft, FaceChannel.MouthTiltRight);
            Opposing(FaceChannel.MouthSmileLeft, FaceChannel.MouthFrownLeft);
            Opposing(FaceChannel.MouthSmileRight, FaceChannel.MouthFrownRight);
            // A fast closure takes priority over a lingering wide-eye score.
            for (int side = 0; side < 2; side++)
            {
                float blink = Target[(int)FaceChannel.EyeBlinkLeft + side];
                Target[(int)FaceChannel.EyeWideLeft + side] *= 1 - blink;
                reopening[side] = blink > .25f ? .15f : Math.Max(0, reopening[side] - dt);
            }
            for (int i = 1; i < Size; i++)
            {
                bool angle = i >= Angles;
                bool blink = i == (int)FaceChannel.EyeBlinkLeft || i == (int)FaceChannel.EyeBlinkRight;
                var tau = blink ? Math.Min(.014f, Profile.smooth) : Profile.smooth;
                if (Gaze(i))
                {
                    int side = (i - (int)FaceChannel.EyeLookDownLeft) % 2;
                    int lid = (int)FaceChannel.EyeBlinkLeft + side;
                    // Fade once before both rig paths. A slow gaze filter must not leave
                    // the eye turned while closed, even when gaze smoothing is disabled.
                    float closure = Math.Max(Target[lid], Output[lid]);
                    Target[i] *= 1 - closure;
                    tau = Profile.gazeSmooth;
                    if (closure > .5f) tau = .018f;
                    else if (reopening[side] > 0) tau = Math.Max(.045f, tau);
                }
                if (now - resume < .12) tau = Math.Max(tau, .045f);
                float step = (Target[i] - Output[i]) * (tau <= 0 ? 1 : 1 - (float)Math.Exp(-dt / tau));
                if (angle) step = Math.Max(-180 * dt, Math.Min(180 * dt, step));
                held[i] = Output[i] = Profile.rules[i].enabled ? Output[i] + step : 0;
            }
        }
    }

    // Only accepted, distinct frames reach this collector. Each target must independently clear its noise floor.
    public sealed class FaceCapture
    {
        public const int CloseBoth = 18;
        public static readonly int[][] Guides =
        {
            new[] { 0 },
            new[] { 0, CloseBoth, 3, 4, 5, 6, 7, 8 },
            new[] { 1, 2, 9, 10, 11, 12, 13, 14, 15, 16, 17 }
        };
        public static readonly string[] Steps =
        {
            "Neutral", "Close left", "Close right", "Wide eyes", "Smile", "Open jaw",
            "Raise brows", "Frown brows", "Pucker", "Squint",
            "Shift left", "Shift right", "Tilt left", "Tilt right",
            "Smile left", "Smile right", "Frown left", "Frown right", "Close both eyes"
        };
        static readonly FaceChannel[][] Channels =
        {
            Array.Empty<FaceChannel>(), new[] { FaceChannel.EyeBlinkLeft }, new[] { FaceChannel.EyeBlinkRight },
            new[] { FaceChannel.EyeWideLeft, FaceChannel.EyeWideRight },
            new[] { FaceChannel.MouthSmileLeft, FaceChannel.MouthSmileRight }, new[] { FaceChannel.JawOpen },
            new[] { FaceChannel.BrowInnerUp, FaceChannel.BrowOuterUpLeft, FaceChannel.BrowOuterUpRight },
            new[] { FaceChannel.BrowDownLeft, FaceChannel.BrowDownRight }, new[] { FaceChannel.MouthPucker },
            new[] { FaceChannel.EyeSquintLeft, FaceChannel.EyeSquintRight },
            new[] { FaceChannel.MouthLeft }, new[] { FaceChannel.MouthRight },
            new[] { FaceChannel.MouthTiltLeft }, new[] { FaceChannel.MouthTiltRight },
            new[] { FaceChannel.MouthSmileLeft }, new[] { FaceChannel.MouthSmileRight },
            new[] { FaceChannel.MouthFrownLeft }, new[] { FaceChannel.MouthFrownRight },
            new[] { FaceChannel.EyeBlinkLeft, FaceChannel.EyeBlinkRight }
        };
        public static FaceChannel Primary(int step) =>
            Channels[step].Length == 0 ? FaceChannel.Count : Channels[step][0];
        public static bool SingleSide(int step) => Channels[step].Length == 1 &&
            FaceMotion.OtherSide((int)Primary(step)) != (int)Primary(step);
        public static bool Derived(int step) => (int)Primary(step) >= FaceMotion.Geometry && Primary(step) != FaceChannel.Count;

        // Reject poor geometry without dropping the whole face.
        public static void FilterGeometry(float[] raw, FaceCalibration calibration = null)
        {
            float yaw = Math.Abs(raw[(int)FaceChannel.Yaw] - (calibration?.neutral[(int)FaceChannel.Yaw] ?? 0));
            float pitch = Math.Abs(raw[(int)FaceChannel.Pitch] - (calibration?.neutral[(int)FaceChannel.Pitch] ?? 0));
            if (yaw > 30 || pitch > 25)
                raw[(int)FaceChannel.MouthTiltLeft] = raw[(int)FaceChannel.MouthTiltRight] = 0;
        }

        readonly bool webcam;
        bool tiltValid = true;
        public string Feedback { get; private set; }
        readonly double[] sum = new double[FaceMotion.Size], square = new double[FaceMotion.Size];
        // Bounded tail after the session's settling delay. Sort only when committing.
        const int Window = 31;
        readonly float[,] samples = new float[FaceMotion.Size, Window];
        public readonly int Step;
        public int Count { get; private set; }
        double last = -1;
        public readonly bool GazeOnly;
        public FaceCapture(int step, bool webcam = false, bool gazeOnly = false)
        {
            Step = step;
            this.webcam = webcam;
            GazeOnly = gazeOnly;
        }

        public static void Simulate(int step, float[] raw, float strength)
        {
            Array.Clear(raw, 0, raw.Length);
            foreach (var c in Channels[step]) raw[(int)c] = strength;
        }

        public bool Add(double stamp, float[] raw, float confidence)
        {
            if (!(stamp >= 0 && stamp < double.PositiveInfinity && stamp > last && confidence >= .5f && confidence <= 1) || !FaceMotion.Valid(raw)) return false;
            if (last >= 0 && stamp - last > .25) return false;
            last = stamp;
            if (webcam)
                tiltValid &= raw[(int)FaceChannel.MouthTiltLeft] + raw[(int)FaceChannel.MouthTiltRight] > .99f;
            for (int i = 1; i < FaceMotion.Size; i++)
            {
                if (!FaceMotion.Active((FaceChannel)i)) continue;
                if (Step == 0)
                {
                    sum[i] += raw[i];
                    square[i] += (double)raw[i] * raw[i];
                }
                else samples[i, Count % Window] = raw[i];
            }
            Count++;
            return true;
        }

        internal float Mean(int i) => (float)(sum[i] / Count);
        internal float Sigma(int i) => (float)Math.Sqrt(Math.Max(0, square[i] / Count - sum[i] / Count * (sum[i] / Count)));
        float Median(int i, out float spread)
        {
            int n = Math.Min(Count, Window);
            var values = new float[n];
            for (int j = 0; j < n; j++) values[j] = samples[i, j];
            Array.Sort(values);
            // Trim isolated outliers, but reject sustained transitions or jitter.
            int trim = n / 10;
            spread = (values[n - 1 - trim] - values[trim]) * .5f;
            return (values[n / 2] + values[(n - 1) / 2]) * .5f;
        }

        public FaceCalibration Finish(FaceCalibration previous)
        {
            if (Count < 10 || Step < 0 || Step >= Channels.Length) return null;
            if (GazeOnly)
            {
                if (Step != 0) return null;
                var gaze = previous.Copy();
                for (int side = 0; side < 2; side++)
                {
                    int lid = (int)FaceChannel.EyeBlinkLeft + side;
                    if (Mean(lid) > .45f || Sigma(lid) > .1f) return null;
                }
                for (int i = (int)FaceChannel.EyeLookDownLeft; FaceMotion.Gaze(i); i++)
                {
                    if (Sigma(i) > .08f || Mean(i) > .9f) return null;
                    gaze.neutral[i] = Mean(i);
                    gaze.restNoise[i] = Sigma(i);
                }
                gaze.gazeNeutral = true;
                return gaze.Valid() ? gaze : null;
            }
            if (Step == 0) return Neutral(previous);
            if (Derived(Step) && ((webcam && !previous.sideNeutral) || !tiltValid))
            {
                Feedback = "Check lip tracking and Neutral.";
                return null;
            }

            var next = previous.Copy();
            int accepted = 0;
            foreach (var channel in Channels[Step])
            {
                int i = (int)channel;
                float peak = Median(i, out float spread);
                float delta = peak - previous.neutral[i];
                if (delta < Math.Max(previous.MinimumSpan(i), 3 * spread))
                {
                    Feedback = $"{channel} weak or unstable. Previous value kept.";
                    continue;
                }
                if (SingleSide(Step))
                {
                    int other = FaceMotion.OtherSide(i);
                    float follow = Math.Max(0, Median(other, out float variation) - previous.neutral[other]);
                    float margin = Math.Max(previous.MinimumSpan(i), previous.MinimumSpan(other));
                    if (delta - follow < Math.Max(.1f * delta, Math.Max(margin, spread + variation)))
                    {
                        Feedback = "Cannot tell which side is stronger. Repeat with a clearer lead.";
                        return null;
                    }
                }
                next.peak[i] = peak;
                accepted++;
            }
            if (accepted == 0 || (Step == CloseBoth && accepted != 2) || !next.Valid()) return null;
            if (Feedback != null) Feedback = $"Updated {accepted}/{Channels[Step].Length}. " + Feedback;
            return next;
        }

        FaceCalibration Neutral(FaceCalibration previous)
        {
            var next = new FaceCalibration { sideNeutral = tiltValid, gazeNeutral = previous.gazeNeutral };
            for (int i = 1; i < FaceMotion.Size; i++)
            {
                if (!FaceMotion.Active((FaceChannel)i)) continue;
                if (previous.gazeNeutral && FaceMotion.Gaze(i))
                {
                    next.neutral[i] = previous.neutral[i];
                    next.restNoise[i] = previous.restNoise[i];
                    continue;
                }
                float mean = Mean(i), noise = Sigma(i);
                if (i >= FaceMotion.Angles)
                {
                    if (noise > 3 || Math.Abs(mean) > 45) return null;
                }
                else if (i >= FaceMotion.Geometry)
                {
                    if (!next.sideNeutral || noise > .05f || mean > .85f)
                    {
                        next.sideNeutral = false;
                        continue;
                    }
                    next.tiltNoise = Math.Max(next.tiltNoise, noise);
                }
                else
                {
                    if (noise * noise > .015f) return null;
                    next.restNoise[i] = noise;
                }
                next.neutral[i] = mean;
            }
            // Missing lip geometry must not erase an existing tilt calibration.
            if (!next.sideNeutral && previous.sideNeutral)
            {
                next.sideNeutral = true;
                next.tiltNoise = previous.tiltNoise;
                Array.Copy(previous.neutral, FaceMotion.Geometry, next.neutral, FaceMotion.Geometry, 2);
            }
            for (int i = 1; i < FaceMotion.Angles; i++)
            {
                if (!FaceMotion.Active((FaceChannel)i) || previous.peak[i] == 0) continue;
                float span = previous.peak[i] - previous.neutral[i];
                next.peak[i] = Math.Min(1, next.neutral[i] + span);
                if (next.peak[i] - next.neutral[i] < next.MinimumSpan(i))
                {
                    Feedback = $"{(FaceChannel)i} has too little stable range.";
                    return null;
                }
            }
            return next.Valid() ? next : null;
        }
    }
}
