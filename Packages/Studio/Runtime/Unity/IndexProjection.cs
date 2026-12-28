using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        public enum ProjectionRegion { None, Face, LeftShoulder, RightShoulder }

        // Keep both detectors in the same upright image. The reference is
        // the pointing tip or the palm centre, never a snapped target.
        ProjectionRegion Locate(BodyPose pose, HandSample hand, double now, bool left,
            float aspect, bool hasTip, bool allowHand, HandProjection projection,
            out Vector2 offset, out bool whole)
        {
            offset = default;
            whole = false;
            Vector2 Image(BodyPoint p) => ScreenPoint(p, mirrored, aspect);
            Vector2 Point(BodyJoint id) => Image(pose.Image(id));
            if (!(aspect > .01f && aspect < 100) || !pose.Valid(BodyJoint.LeftShoulder,now) ||
                !pose.Valid(BodyJoint.RightShoulder,now)) return ProjectionRegion.None;
            var a = Point(BodyJoint.LeftShoulder);
            var b = Point(BodyJoint.RightShoulder);
            float width = Vector2.Distance(a,b);
            var tip = hand.Image[8];
            Vector3 Joint(int i)
            {
                var p = hand.World[i];
                return new Vector3(p.X,p.Y,p.Z);
            }
            var origin = Joint(0);
            float length = Vector3.Distance(origin,Joint(8));
            var wrist = left != mirrored ? BodyJoint.LeftWrist : BodyJoint.RightWrist;
            if (width < .06f ||
                !pose.Valid(wrist,now) || Vector2.Distance(Image(hand.Image[0]),Point(wrist)) > width*.2f)
                return ProjectionRegion.None;

            bool pointing = hasTip && length >= .055f && length <= .32f &&
                length >= 1.06f*Vector3.Distance(origin,Joint(12)) &&
                length >= 1.06f*Vector3.Distance(origin,Joint(16)) &&
                tip.X >= 0 && tip.X <= 1 && tip.Y >= 0 && tip.Y <= 1;
            var point = Image(tip);
            if (!pointing)
            {
                if (!allowHand || !projection.Read(hand,left,mirrored,aspect,out point))
                    return ProjectionRegion.None;
                whole = true;
            }
            if (pose.Valid(BodyJoint.Nose,now) && pose.Valid(BodyJoint.LeftEar,now) &&
                pose.Valid(BodyJoint.RightEar,now))
            {
                float span = Vector2.Distance(Point(BodyJoint.LeftEar),Point(BodyJoint.RightEar));
                if (span > width*.2f && span < width*.8f)
                {
                    var local = (point - Point(BodyJoint.Nose)) * (2/span);
                    if (local.magnitude < 1.9f && local.y > -1.45f)
                    {
                        offset = local;
                        if (whole) projection.Weight(local,2/span);
                        return ProjectionRegion.Face;
                    }
                }
            }
            bool atLeft = (point-a).sqrMagnitude < (point-b).sqrMagnitude;
            offset = (point - (atLeft ? a : b))/width;
            if (offset.magnitude > .34f) return ProjectionRegion.None;
            if (whole) projection.Weight(offset,1/width);
            return atLeft != mirrored ? ProjectionRegion.LeftShoulder : ProjectionRegion.RightShoulder;
        }

        internal struct IndexConstraint
        {
            public ProjectionRegion Active;
            public Vector2 Offset;
            public float Weight;
            public Vector3 Change;
            public bool Whole;
            ProjectionRegion candidate;
            Vector2 previous, start;
            Vector3 startNormal;
            long sequence;
            double last, since;

            public bool Seen(HandTrack track) => sequence == track.Sequence;

            public void Observe(ProjectionRegion region, Vector2 point, HandTrack track, bool whole, Vector3 normal)
            {
                if (sequence == track.Sequence) return;
                double elapsed = track.Time-last;
                float unit = region == ProjectionRegion.Face ? .25f : 1;
                float speed = Vector2.Distance(previous,point)*unit;
                // A sweep slows near its turnaround. Require a compact group
                // of distinct observations before engaging whole-hand mapping.
                bool drift = whole && Active == ProjectionRegion.None &&
                    (Vector2.Distance(point,start)*unit > .04f || Vector3.Dot(startNormal,normal) < .966f);
                if (region == ProjectionRegion.None || region != candidate || whole != Whole || elapsed <= 0 || elapsed > .18 ||
                    drift || speed > (Active == region ? 1.5f : .85f)*elapsed)
                {
                    since = track.Time;
                    start = point;
                    startNormal = normal;
                    Active = ProjectionRegion.None;
                }
                else if (track.Time-since >= (whole ? .32 : .13))
                {
                    Offset = Active == region ? Vector2.Lerp(Offset,point,(float)(elapsed/(elapsed+.045))) : point;
                    Active = region;
                }
                candidate = region;
                Whole = whole;
                previous = point;
                sequence = track.Sequence;
                last = track.Time;
            }

            public void Expire(double now)
            {
                if (now-last > .18 || now < last) Active = candidate = ProjectionRegion.None;
            }
        }

        Vector3 ProjectPoint(ProjectionRegion region, Vector2 offset)
        {
            if (region == ProjectionRegion.Face)
                return UseSurface && Surface.FaceReady ? Surface.Face(offset) :
                    head.TransformPoint(headCenter) + head.rotation*Quaternion.Inverse(headBind)*front*headRadius
                    + axes * (Vector3)(offset * headRadius);

            bool atLeft = region == ProjectionRegion.LeftShoulder;
            float width = Vector3.ProjectOnPlane(Right.Upper.position-Left.Upper.position,front).magnitude;
            bool surface = UseSurface && Surface.ShoulderReady(atLeft);
            var anchor = surface ? Surface.Shoulder(atLeft) : (atLeft ? Left : Right).Upper.position;
            if (surface)
                anchor += axes * new Vector3(atLeft ? -Surface.ShoulderSpread : Surface.ShoulderSpread,
                    Surface.ShoulderLift,0) * width;
            return anchor + axes * (Vector3)(offset * width);
        }

        Vector3 IndexCorrection(Arm arm, bool left, HandTrack track, BodyPose pose, double now,
            float aspect, Vector3 goal, bool allowHand, float dt)
        {
            ref var state = ref arm.indexProjection;
            bool hasTip = arm.Fingers.TryIndexTip(out var tip);
            if (!HasWrist(arm) || (!hasTip && !allowHand))
            {
                state = default;
                return Vector3.zero;
            }
            if (!allowHand && state.Whole) state = default;
            if (Measured(arm,track,pose,now) && !state.Seen(track))
            {
                var region = Locate(pose,track.Sample,now,left,aspect,hasTip,allowHand,arm.projection,
                    out var relative,out var whole);
                if (region == ProjectionRegion.Face && !head) region = ProjectionRegion.None;
                state.Observe(region,relative,track,whole,arm.projection.Normal);
            }
            state.Expire(now);
            bool active = state.Active != ProjectionRegion.None;
            state.Weight = Mathf.MoveTowards(state.Weight,active ? 1 : 0,dt*(active ? 6 : 9));
            var delta = Vector3.zero;
            if (active)
            {
                // Recompute from the current rig. Preserve the measured gap
                // from the landmark, including when the finger only hovers.
                Vector3 desired;
                if (state.Whole)
                    desired = arm.projection.Wrist(this,arm,left,state.Active,state.Offset);
                else
                {
                    if (UseSurface && Surface.TryTip(left,out var measuredTip)) tip = measuredTip;
                    desired = ProjectPoint(state.Active,state.Offset) - (tip-arm.Hand.position);
                }
                delta = Vector3.ProjectOnPlane(desired - arm.Upper.position - goal,front);
                delta = FlexionCorrection(arm,goal,delta);
                delta = Vector3.ClampMagnitude(delta,arm.Reach*.75f)*state.Weight;
            }
            state.Change = Vector3.MoveTowards(state.Change,delta,dt*arm.Reach*5);
            return LimitPlanar(arm,goal,state.Change);
        }

        // At maximum flexion IK projects the goal radially onto the
        // minimum reach sphere. Choose the ray with the requested XY
        // after that projection, leaving the input depth unchanged.
        Vector3 FlexionCorrection(Arm arm, Vector3 goal, Vector3 delta)
        {
            var xy = Vector3.ProjectOnPlane(goal,front) + delta;
            float z = Mathf.Abs(Vector3.Dot(goal,front));
            float remaining = arm.MinimumReachSquared - xy.sqrMagnitude;
            if (remaining > z*z)
            {
                float safe = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.02f,.08f,z/arm.Reach));
                delta += xy * ((z/Mathf.Sqrt(remaining)-1)*safe);
            }
            return delta;
        }
    }
}
