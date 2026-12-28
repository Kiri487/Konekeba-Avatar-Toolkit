using UnityEngine;

namespace Studio.Validation
{
    public static class WristSpacing
    {
        // Weak perspective fit in image-width units. Both projections are wrist-relative,
        // so the two independent Hand.World origins never enter the wrist separation.
        internal static bool Fit(HandSample hand, float aspect, out float projection, out float pad)
        {
            var w = hand.World[0];
            var p = hand.Image[0];
            float xx = 0, xy = 0, yy = 0;
            for (int i = 1; i < HandSample.Count; ++i)
            {
                var joint = hand.World[i];
                var pixel = hand.Image[i];
                var x = new Vector2(joint.X-w.X, joint.Y-w.Y);
                var y = new Vector2(pixel.X-p.X, (pixel.Y-p.Y)/aspect);
                // Finger articulation should have less leverage than the palm.
                float weight = (i-1)%4 == 0 ? 1 : .15f;
                xx += weight*x.sqrMagnitude;
                xy += weight*Vector2.Dot(x,y);
                yy += weight*y.sqrMagnitude;
            }
            var a = hand.World[5];
            var b = hand.World[17];
            pad = new Vector3((a.X+b.X)*.5f-w.X, (a.Y+b.Y)*.5f-w.Y, (a.Z+b.Z)*.5f-w.Z).magnitude*.84f;
            projection = xx > 1e-6f ? xy/xx : 0;
            return pad > .015f && pad < .17f && projection*pad > .008f && projection*pad < .5f &&
                xy*xy > .75f*xx*yy;
        }

        // Vectors are in the seated camera basis, right wrist minus left. Subtract
        // the returned displacement from the right wrist to preserve the midpoint.
        public static Vector3 LeftShift(HandSample left, HandSample right, float aspect, bool mirror,
            Vector3 current, float poseDepth, float modelPad, float reach)
        {
            if (!(aspect > 0 && modelPad > 0 && reach > 0) ||
                !Fit(left, aspect, out float lp, out float ls) ||
                !Fit(right, aspect, out float rp, out float rs)) return Vector3.zero;

            var a = left.Image[0];
            var b = right.Image[0];
            var planar = new Vector2((mirror ? -1 : 1)*(a.X-b.X), (a.Y-b.Y)/aspect);
            float projectedPad = (ls*lp + rs*rp)*.5f;
            float distance = planar.magnitude / projectedPad;
            // Don't move distant hands, reconcile incompatible scales or pull a
            // foreground hand towards a background hand at a projected crossing.
            float Fade(float x, float near, float far) =>
                Mathf.SmoothStep(1, 0, Mathf.InverseLerp(near, far, x));
            float weight = Fade(distance, 2.5f, 5f) *
                Fade(Mathf.Max(lp,rp)/Mathf.Min(lp,rp), 1.15f, 1.5f) *
                Fade(Mathf.Abs(poseDepth)*2/(ls+rs), 1, 2.5f) *
                Fade(current.magnitude/reach, .5f, .85f);
            planar *= modelPad/projectedPad;
            // Pose has a shared depth origin. Keep part of the calibrated depth
            // and never infer contact solely from a small image-space gap.
            float depth = Mathf.Lerp(current.z, poseDepth*2*modelPad/(ls+rs), .5f);
            var desired = new Vector3(planar.x, planar.y, depth);
            return Vector3.ClampMagnitude((current-desired)*.5f, reach*.15f)*weight;
        }
    }

    public sealed partial class HumanoidHands
    {
        public bool ProjectPalms { get; set; }
        Vector3 palmShift;
        double lastPalmPair;

        Vector3 PalmSeparation(HandSample l, HandSample r, float aspect, Quaternion basis,
            out float weight)
        {
            weight = 0;
            if (!(aspect > .01f && aspect < 100) ||
                !WristSpacing.Fit(l,aspect,out var lp,out var ls) ||
                !WristSpacing.Fit(r,aspect,out var rp,out var rs)) return Vector3.zero;

            // Estimate each pad relative to its own wrist. Only the image supplies
            // the shared origin. Keep signed offsets even at zero or overlap.
            var inverse = Quaternion.Inverse(basis);
            var a = l.Image[0];
            var b = r.Image[0];
            var wrists = new Vector2((mirrored ? -1 : 1)*(a.X-b.X),(a.Y-b.Y)/aspect);
            float unit = (lp*ls+rp*rs)*.5f;
            var pads = inverse*(Right.Fingers.MeasuredPad*rp-Left.Fingers.MeasuredPad*lp);
            var desired = (wrists+(Vector2)pads)*((Left.PadSize+Right.PadSize)*.5f/unit);

            // Blend back to independent tracking for widely separated hands,
            // incompatible scales or palms turning away. No contact threshold.
            float facing = Mathf.Min((inverse*Left.Fingers.MeasuredNormal).x,
                -(inverse*Right.Fingers.MeasuredNormal).x);
            weight = Falloff(wrists.magnitude/unit,2.5f,5f) *
                Falloff(Mathf.Max(lp,rp)/Mathf.Min(lp,rp),1.15f,1.5f) *
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.35f,.8f,facing));
            return axes*(Vector3)desired;
        }

        // Both wrists use the smaller fraction. Independent clamping would
        // translate the pair midpoint. The correction never changes depth.
        static float PalmReach(Arm arm, Vector3 target, Vector3 shift)
        {
            var goal = target-arm.Upper.position;
            float extension = Falloff(goal.magnitude/arm.Reach,.88f,.99f);
            if (extension == 0 || (goal+shift).sqrMagnitude <= arm.Reach*arm.Reach) return extension;
            float along = Vector3.Dot(goal,shift.normalized);
            float limit = Mathf.Sqrt(along*along+arm.Reach*arm.Reach-goal.sqrMagnitude)-along;
            return extension*Mathf.Clamp01(limit/shift.magnitude);
        }
    }
}
