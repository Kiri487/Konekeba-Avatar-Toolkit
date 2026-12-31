using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        // Estimated means the elbow is unreliable. The shoulder and wrist still
        // passed ArmMotion's current-pose checks, so wrist mapping remains valid.
        static bool HasWrist(Arm arm) =>
            arm.Motion.State == ArmState.Live || arm.Motion.State == ArmState.Estimated;

        static bool Measured(Arm arm, HandTrack track, BodyPose pose, double now) =>
            HasWrist(arm) && track?.State == HandState.Measured &&
            arm.Fingers.MeasuredPad.magnitude > .015f && arm.Fingers.MeasuredPad.magnitude < .17f &&
            track.Time == arm.Fingers.LastMeasurement && now-track.Time <= HandTracking.Window &&
            System.Math.Abs(track.Time-pose.Time) <= HandTracking.Window;

        // The two shoulders define an orthogonal image basis and a model
        // basis. The face specifies intermediate coordinates in those bases.
        // No hand observations enter the construction of this map.
        internal struct BodyMap
        {
            public Vector2 Origin, Across;
            public Vector3 Model, Right, Up;
            public float Width, ModelWidth, NoseX, ModelNoseX, VerticalScale;
            public float Ear, LeftCheek, RightCheek;
            public float CheekY, ModelCheekY, NoseY, ModelNoseY, HeadScale;

            static float Slope(float a, float b) => 2*a*b/(a+b);

            // Monotone cubic interpolation through the nose, cheek and
            // shoulder, with a shared derivative at each landmark.
            static float Segment(float x,float length,float rise,float first,float last)
            {
                float t = x/length;
                return t*t*(3-2*t)*rise + x*(1-t)*((1-t)*first-t*last);
            }

            float Horizontal(float x)
            {
                float scale = ModelWidth/Width;
                if (Ear == 0) return x*scale;
                bool left = x < NoseX;
                float u = Mathf.Abs(x-NoseX);
                float width = left ? NoseX : Width-NoseX;
                float extent = left ? ModelNoseX : ModelWidth-ModelNoseX;
                float cheek = left ? LeftCheek : RightCheek;
                float inner = cheek/Ear, outer = (extent-cheek)/(width-Ear);
                float middle = Slope(inner,outer);
                float end = Slope(outer,scale);
                float value;
                if (u <= Ear)
                    value = Segment(u,Ear,cheek,Slope(LeftCheek/Ear,RightCheek/Ear),middle);
                else if (u <= width)
                    value = cheek+Segment(u-Ear,width-Ear,extent-cheek,middle,end);
                else
                    value = extent+(u-width)*end;
                return ModelNoseX+(left ? -value : value);
            }

            float Vertical(float y)
            {
                if (CheekY == 0) return y*VerticalScale;
                float below = ModelCheekY/CheekY;
                float above = (ModelNoseY-ModelCheekY)/(NoseY-CheekY);
                float slope = Slope(below,above);
                if (y <= 0) return y*below;
                if (y <= CheekY) return Segment(y,CheekY,ModelCheekY,below,slope);
                float end = Slope(above,HeadScale);
                if (y <= NoseY)
                    return ModelCheekY+Segment(y-CheekY,NoseY-CheekY,ModelNoseY-ModelCheekY,slope,end);
                return ModelNoseY+(y-NoseY)*end;
            }

            public Vector3 Map(Vector2 image)
            {
                var d = image-Origin;
                float x = Vector2.Dot(d,Across);
                float y = Across.x*d.y-Across.y*d.x;
                return Model+Right*Horizontal(x)+Up*Vertical(y);
            }
        }

        BodyMap UnifiedFrame(BodyPose pose,double now,float aspect)
        {
            if ((!Surface.FaceReady && !Surface.ShoulderReady(true) && !Surface.ShoulderReady(false)) ||
                !pose.Valid(BodyJoint.LeftShoulder,now) || !pose.Valid(BodyJoint.RightShoulder,now)) return default;
            Vector2 Point(BodyJoint j) => ScreenPoint(pose.Image(j),mirrored,aspect);
            Vector3 Shoulder(bool left)
            {
                var anchor = (left ? Left : Right).Upper.position;
                if (Surface.ShoulderReady(left)) anchor = Surface.Shoulder(left);
                else if (Surface.ShoulderReady(!left))
                {
                    // One missing patch should not tilt the entire XY basis.
                    var other = (left ? Right : Left).Upper.position;
                    anchor += Vector3.Reflect(Surface.Shoulder(!left)-other,right);
                }
                else return anchor;
                var shift = new Vector3(left ? -Surface.ShoulderSpread : Surface.ShoulderSpread,Surface.ShoulderLift,0);
                return anchor+axes*shift*Width;
            }
            var origin = Point(mirrored ? BodyJoint.RightShoulder : BodyJoint.LeftShoulder);
            var line = Point(mirrored ? BodyJoint.LeftShoulder : BodyJoint.RightShoulder)-origin;
            var model = Shoulder(true);
            var axis = Vector3.ProjectOnPlane(Shoulder(false)-model,front);
            if (line.x < .06f || Vector3.Dot(axis,right) < .1f*Width) return default;
            var map = new BodyMap {
                Origin=origin, Across=line.normalized, Width=line.magnitude,
                Model=model, Right=axis.normalized, Up=Vector3.Cross(front,axis.normalized),
                ModelWidth=axis.magnitude, VerticalScale=axis.magnitude/line.magnitude
            };
            if (!Surface.FaceReady || !pose.Valid(BodyJoint.Nose,now) ||
                !pose.Valid(BodyJoint.LeftEar,now) || !pose.Valid(BodyJoint.RightEar,now)) return map;

            var nose = Point(BodyJoint.Nose)-origin;
            var target = Surface.Face(Vector2.zero);
            float height = map.Across.x*nose.y-map.Across.y*nose.x;
            float rise = Vector3.Dot(target-model,map.Up);
            if (height > .1f*map.Width && rise > 0)
                map.VerticalScale = rise/height;
            float ear = .5f*Vector2.Distance(Point(BodyJoint.LeftEar),Point(BodyJoint.RightEar));
            if (ear <= .1f*map.Width || ear >= .4f*map.Width) return map;
            var cheekL = Surface.Face(new Vector2(-1,-.25f));
            var cheekR = Surface.Face(new Vector2(1,-.25f));
            // Preserve vertical order even on stylised heads where both
            // cheek patches are almost level with the tip of the nose.
            float cheekY = height-.25f*ear;
            if (cheekY > .1f*map.Width && rise > 0)
            {
                map.CheekY = cheekY;
                map.NoseY = height;
                map.ModelNoseY = rise;
                float level = Vector3.Dot((cheekL+cheekR)*.5f-model,map.Up);
                float band = .25f*ear*map.VerticalScale;
                map.ModelCheekY = Mathf.Clamp(level,.5f*rise,rise-.2f*band);
                map.HeadScale = Mathf.Max(.2f*map.VerticalScale,
                    Vector3.Dot(Surface.Face(Vector2.up)-target,map.Up)/ear);
            }
            map.NoseX = Vector2.Dot(nose,map.Across);
            map.ModelNoseX = Vector3.Dot(target-model,map.Right);
            map.LeftCheek = Vector3.Dot(target-cheekL,map.Right);
            map.RightCheek = Vector3.Dot(cheekR-target,map.Right);
            // A profile, occlusion or inverted landmarks cannot define a
            // monotone chart. Keep the shoulder basis for that axis.
            if (map.NoseX > ear && map.Width-map.NoseX > ear &&
                map.LeftCheek > 0 && map.RightCheek > 0 &&
                map.ModelNoseX > map.LeftCheek && map.ModelWidth-map.ModelNoseX > map.RightCheek)
                map.Ear = ear;
            return map;
        }

        internal struct HandFit
        {
            public Vector3 Wrist;
            public float Weight, Span;
            public Vector2 Pad;
        }

        internal sealed partial class HandProjection
        {
            readonly float[] facing = new float[5];

            // A folded terminal phalanx can hide the palm and is a poor
            // observation of a fingertip. Use bone directions only, never
            // the distance to a target or a discrete gesture label.
            float PalmExposure(HandSample sample)
            {
                Vector3 Joint(int i)
                {
                    var p = sample.World[i];
                    return new Vector3(p.X,p.Y,p.Z);
                }
                var forward = ((Joint(5)+Joint(17))*.5f-Joint(0)).normalized;
                float coverage = 0;
                for (int i=0;i<5;i++)
                {
                    int end = 4*i+4;
                    float alignment = Vector3.Dot(forward,(Joint(end)-Joint(end-1)).normalized);
                    facing[i] = Mathf.Clamp01(.5f+.5f*alignment);
                    if (i != 0) coverage += (1-facing[i])*Confidence(sample.Image[end]);
                }
                // Retain a wrist/palm estimate even in a fully closed fist.
                float clear = 1-.25f*coverage;
                return Mathf.Lerp(.01f,1,Mathf.Pow(clear,6));
            }

            public HandFit LocateHand(BodyMap map, HumanoidHands rig, Arm arm, bool left,
                HandSample sample, float aspect)
            {
                if (!Read(sample,left,rig.mirrored,aspect,out var center)) return default;
                var image = sample.Image;
                var confidence = Mathf.Min(Confidence(image[0]),Mathf.Min(Confidence(image[5]),Confidence(image[17])));
                var fit = new HandFit {
                    Span=span,
                    Pad=Vector2.LerpUnclamped(ScreenPoint(image[0],rig.mirrored,aspect),center,.84f/.60f)
                        + offsets[Center]
                };
                if (map.Width == 0) return fit;

                // Each landmark yields one absolute wrist XY estimate. The
                // weighted mean is the least-squares translation of the hand.
                // Group weights avoid counting 15 correlated joints
                // as 15 independent measurements of the entire palm.
                var wrist = arm.Hand.position;
                float exposure = PalmExposure(sample);
                // Use the same body-facing surface point in both hands'
                // coordinate systems. Rotation changes its location, never
                // the strength of the constraint.
                if (rig.Surface.TrySurface(left,SurfaceLandmarks.HandSurface.Center,out var palm))
                {
                    var offset = offsets[Center];
                    if (rig.Surface.TrySurface(left,SurfaceLandmarks.HandSurface.Back,out var back))
                    {
                        float turn = Mathf.Clamp01(Normal.z);
                        offset = Vector2.Lerp(offset,offsets[Center+1],turn);
                        palm = Vector3.Lerp(palm,back,turn);
                    }
                    fit.Weight = 24f*confidence*exposure;
                    fit.Wrist = (map.Map(center+offset)-(palm-wrist))*fit.Weight;
                }
                for (int i=0;i<offsets.Length;i++)
                {
                    if (i==Center || i==Center+1) continue;
                    bool surface = i>=Center;
                    var point = surface ? center+offsets[i] : ScreenPoint(image[i],rig.mirrored,aspect);
                    float weight = surface ? confidence : Confidence(image[i])*(i==0 ? 1f : .1f);
                    weight *= exposure;
                    if (i>0 && i<Center && i%4==0)
                    {
                        int finger = i/4-1;
                        float visible = facing[finger];
                        weight = Confidence(image[i])*visible*visible*(finger==0 ? .1f : Mathf.Lerp(1,.25f,exposure));
                    }
                    if (weight <= 0 || !TryModel(rig.Surface,arm,left,i,ref weight,out var model)) continue;
                    fit.Wrist += (map.Map(point)-(model-wrist))*weight;
                    fit.Weight += weight;
                }
                if (fit.Weight > 0) fit.Wrist /= fit.Weight;
                return fit;
            }
        }

        // History is only used for dropped observations. Valid frames have
        // no dependence on approach direction, elapsed dwell or hand speed.
        struct UnifiedState
        {
            public Vector3 Held, Offset;
            public double Last;
            public bool Mapped, FromShoulder;
        }
        UnifiedState unifiedLeft, unifiedRight;
        // While a hand is not detected, keep its own last correction and follow its body estimate.
        // Dropping the correction moves the hand to a different place, often across the other one.
        public bool KeepOffset { get; set; } = true;
        const float OffsetHold = 1, OffsetFade = 1;

        void ResetUnified() => unifiedLeft = unifiedRight = default;

        void SolveUnified(BodyPose pose, double now, float aspect, HandTrack l, HandTrack r, long sequence,
            Vector3 a, Vector3 b, float hold, out Vector3 lc, out Vector3 rc)
        {
            bool valid = aspect > .01f && aspect < 100;
            var map = valid ? UnifiedFrame(pose,now,aspect) : default;
            HandFit Observe(Arm arm, bool left, HandTrack track) =>
                valid && Measured(arm,track,pose,now)
                    ? arm.projection.LocateHand(map,this,arm,left,track.Sample,aspect) : default;
            var x = Observe(Left,true,l);
            var y = Observe(Right,false,r);
            var u = x.Weight > 0 ? x.Wrist : a;
            var v = y.Weight > 0 ? y.Wrist : b;
            bool pair = Surface.PalmsReady && l.Sequence==sequence && r.Sequence==sequence &&
                x.Span>0 && y.Span>0;
            if (pair)
            {
                // One signed constraint for both wrists. Without a place on
                // the body the two observations determine separation, not
                // translation, so retain the original Pose midpoint.
                var gap = axes*(Vector3)((y.Pad-x.Pad)*((Left.PadSize+Right.PadSize)/(x.Span+y.Span)));
                var pads = (Surface.Palm(false)-Right.Hand.position)-(Surface.Palm(true)-Left.Hand.position);
                var error = gap-(v-u+pads);
                float share = x.Weight+y.Weight>0 ? y.Weight/(x.Weight+y.Weight) : .5f;
                u -= share*error;
                v += (1-share)*error;
            }

            Vector3 Solve(Arm arm, Vector3 goal, Vector3 target, bool body, double time, ref UnifiedState state)
            {
                if (!HasWrist(arm) || (!body && !pair && now < state.Last))
                {
                    state = default;
                    return Vector3.zero;
                }
                if (body || pair)
                {
                    state.Mapped = true;
                    state.Last = time;
                    // A Pose wrist may jump while hand landmarks are held.
                    // Only the pair-only solution depends on its translation.
                    state.FromShoulder = body;
                    state.Held = target-(body ? arm.Upper.position : goal);
                    state.Offset = target-goal;
                }
                if (!state.Mapped) return Vector3.zero;
                // Short gaps hold still. Longer ones ease to the body estimate, with or without the correction.
                float age = (float)(now-state.Last)-Mathf.Min(hold,.16f);
                float leave = body || pair ? 0 : Mathf.Clamp01(age/.16f);
                float fade = KeepOffset ? Mathf.Clamp01((age-OffsetHold)/OffsetFade) : leave;
                if (fade >= 1)
                {
                    state = default;
                    return Vector3.zero;
                }
                var baseGoal = goal-arm.Upper.position;
                var offset = Vector3.ProjectOnPlane(Vector3.Lerp(
                    state.FromShoulder ? state.Held-baseGoal : state.Held,state.Offset,KeepOffset ? leave : 0),front);
                float z = Vector3.Dot(baseGoal,front);
                float radius = Mathf.Sqrt(Mathf.Max(0,arm.Reach*arm.Reach-z*z));
                var xy = Vector3.ProjectOnPlane(baseGoal,front);
                var change = Vector3.ClampMagnitude(xy+offset*(1-fade),radius)-xy;
                return FlexionCorrection(arm,baseGoal,change);
            }
            lc = Solve(Left,a,u,x.Weight>0,l.Time,ref unifiedLeft);
            rc = Solve(Right,b,v,y.Weight>0,r.Time,ref unifiedRight);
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
