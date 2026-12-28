using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        public bool ContinuousBody { get; set; }
        public bool ContinuousPalms { get; set; }
        public bool ContinuousEnabled => ContinuousBody || ContinuousPalms;

        // The translation of a wrist changes every attached point equally.
        // Sum the normal equations for that arm before coupling the two arms.
        internal struct Fit
        {
            public float Weight, Evidence;
            public Vector3 Sum;

            public void Add(Vector3 delta, float weight)
            {
                Weight += weight;
                Evidence += weight;
                Sum += delta*weight;
            }
        }

        struct Reference
        {
            public Vector2 Image;
            public Vector3 Model;
            public float Scale, Radius;
            public bool Shoulder;
        }
        readonly Reference[] references = new Reference[7];

        int BodyReferences(BodyPose pose, double now, float aspect, out float width)
        {
            width = 0;
            if (!ContinuousBody || !(aspect > .01f && aspect < 100) ||
                !pose.Valid(BodyJoint.LeftShoulder,now) || !pose.Valid(BodyJoint.RightShoulder,now)) return 0;
            Vector2 Point(BodyJoint id)
            {
                var p = pose.Image(id);
                return ScreenPoint(p, mirrored, aspect);
            }
            var a = Point(BodyJoint.LeftShoulder);
            var b = Point(BodyJoint.RightShoulder);
            width = Vector2.Distance(a,b);
            if (width < .06f) return 0;
            int count = 0;
            void Add(Vector2 image, Vector3 model, float scale, float radius, bool shoulder = false)
            {
                references[count++] = new Reference { Image=image, Model=model, Scale=scale, Radius=radius, Shoulder=shoulder };
            }
            float size = Vector3.ProjectOnPlane(Right.Upper.position-Left.Upper.position,front).magnitude;
            for (int i=0;i<2;i++)
            {
                bool left = i==0;
                if (!Surface.ShoulderReady(left)) continue;
                var shift = new Vector3(left ? -Surface.ShoulderSpread : Surface.ShoulderSpread,Surface.ShoulderLift,0);
                Add(left != mirrored ? a : b,Surface.Shoulder(left)+axes*shift*size,size/width,.24f*width,true);
            }
            if (!Surface.FaceReady || !pose.Valid(BodyJoint.Nose,now) ||
                !pose.Valid(BodyJoint.LeftEar,now) || !pose.Valid(BodyJoint.RightEar,now)) return count;
            var nose = Point(BodyJoint.Nose);
            float half = Vector2.Distance(Point(BodyJoint.LeftEar),Point(BodyJoint.RightEar))*.5f;
            if (half <= width*.1f || half >= width*.4f) return count;

            // Estimate the same facial landmarks used by the surface map.
            // Different horizontal and vertical proportions need not agree.
            var origin = Surface.Face(Vector2.zero);
            float faceScale = 0;
            void Face(Vector2 local)
            {
                var anchor = Surface.Face(local);
                float ratio = Vector3.ProjectOnPlane(anchor-origin,front).magnitude/(local.magnitude*half);
                faceScale += ratio;
                Add(nose+local*half,anchor,ratio,.72f*half);
            }
            Face(new Vector2(-1,-.25f));
            Face(new Vector2(1,-.25f));
            Face(Vector2.up);
            Face(Vector2.down);
            Add(nose,origin,faceScale*.25f,.72f*half);
            return count;
        }

        internal sealed partial class HandProjection
        {
            readonly float[] lengths = new float[5], prominence = new float[5];
            // Compare lengths within each hand, never absolute Hand.World
            // positions from two independently centred detectors.
            float SegmentScale(HandSample sample, Arm arm, int i, Vector3 model, float handScale)
            {
                if (i == 0 || i >= Center) return handScale;
                int parent = i%4 == 1 ? 0 : i-1;
                var start = arm.Hand.position;
                if (parent > 0 && !arm.Fingers.TryPoint(parent,out start)) return handScale;
                var p = sample.World[parent];
                var q = sample.World[i];
                float length = new Vector3(p.X-q.X,p.Y-q.Y,p.Z-q.Z).magnitude;
                if (length < .003f) return handScale;
                float ratio = Vector3.Distance(model,start)/(imageScale*length);
                return Mathf.Clamp(ratio,handScale*.5f,handScale*2);
            }

            public void Accumulate(HumanoidHands rig, Arm arm, bool left, HandSample sample,
                float aspect, Vector3 goal, int count, float quality, ref Fit fit)
            {
                if (!Read(sample,left,rig.mirrored,aspect,out var center)) return;
                float handScale = arm.PadSize/span;
                var wrist = arm.Hand.position;
                // A fingertip extended beyond its neighbours carries more
                // information than the curled fingers behind it. Vary its
                // leverage continuously without selecting a pointing gesture.
                float Length(int i)
                {
                    var p = sample.World[i];
                    var w = sample.World[0];
                    return new Vector3(p.X-w.X,p.Y-w.Y,p.Z-w.Z).magnitude;
                }
                float strongest = 0;
                for (int f=0;f<5;f++) lengths[f] = Length(4*f+4);
                for (int f=0;f<5;f++)
                {
                    // The thumb extends sideways from a different base.
                    // Its reach must not mask the four longitudinal digits.
                    float other = 0;
                    for (int j=1;j<5;j++)
                        if (j != f) other = Mathf.Max(other,lengths[j]);
                    float lead = (lengths[f]-other)/Mathf.Max(other,.01f);
                    prominence[f] = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.03f,.23f,lead));
                    strongest = Mathf.Max(strongest,prominence[f]);
                }
                for (int i=0;i<weights.Length;i++)
                {
                    float weight = weights[i]*quality;
                    if (weight <= 0 || !TryModel(rig.Surface,arm,left,i,ref weight,out var model)) continue;
                    float scale = SegmentScale(sample,arm,i,model,handScale);
                    float lead = i>0 && i<Center && i%4==0 ? prominence[i/4-1] : 0;
                    weight *= (1+100*lead)/(1+8*strongest);
                    var predicted = goal+(model-wrist);
                    var observed = center+offsets[i];
                    for (int j=0;j<count;j++)
                    {
                        var target = rig.references[j];
                        var gap = observed-target.Image;
                        float d = gap.sqrMagnitude/(target.Radius*target.Radius);
                        // A smooth distance weight, with no nearest-point
                        // selection, dwell timer or gesture classification.
                        // Each shoulder has one landmark for a broad region,
                        // whereas the five facial landmarks overlap.
                        float w = weight/((1+d)*(1+d)*(1+d));
                        if (target.Shoulder) w = Mathf.Lerp(w,weight/(1+d*d*d),lead);
                        float ratio = Mathf.Lerp(Mathf.Sqrt(scale*target.Scale),target.Scale,.5f+.4f*lead);
                        var desired = target.Model+rig.axes*(Vector3)(gap*ratio);
                        fit.Add(desired-predicted,w);
                    }
                }
            }
        }

        struct ContinuousState
        {
            public Vector3 Change, Pair;
            public double Last;
            Vector2 previous;
            float speed;
            bool seen;

            public float Speed(Vector2 relative, double time)
            {
                if (seen && time == Last) return speed;
                double elapsed = time-Last;
                if (seen && elapsed > 0 && elapsed <= BodyPose.Lifetime)
                {
                    float rate = Vector2.Distance(relative,previous)/(float)elapsed;
                    speed = Mathf.Lerp(speed,rate,1-Mathf.Exp(-(float)elapsed/.09f));
                }
                else speed = 0;
                Last = time;
                previous = relative;
                seen = true;
                return speed;
            }
        }
        ContinuousState leftState, rightState;
        bool previousBody, previousPalms;

        void ResetContinuous() => leftState = rightState = default;

        void SolveContinuous(BodyPose pose, double now, float aspect, HandTrack l, HandTrack r,
            Vector3 a, Vector3 b, Vector3 pads, Vector3 separation, float pairWeight, bool measuredPair, float hold, float dt,
            out Vector3 lc, out Vector3 rc, out float blend)
        {
            if (previousBody != ContinuousBody || previousPalms != ContinuousPalms)
            {
                ResetContinuous();
                previousBody = ContinuousBody;
                previousPalms = ContinuousPalms;
            }
            int count = BodyReferences(pose,now,aspect,out float width);
            Fit Body(Arm arm, bool left, HandTrack track, Vector3 goal, ref ContinuousState state)
            {
                // The unconstrained Pose wrist is a permanent observation.
                var fit = new Fit { Weight=.22f };
                if (!Measured(arm,track,pose,now))
                {
                    // Pose and Hand arrive independently. Do not repeatedly
                    // fade to zero between consecutive detector packets.
                    if (now >= state.Last && now-state.Last <= Mathf.Min(hold,.16f))
                        fit.Sum = state.Change*fit.Weight;
                    return fit;
                }
                if (count == 0) return fit;
                var joint = left != mirrored ? BodyJoint.LeftWrist : BodyJoint.RightWrist;
                if (!pose.Valid(joint,now)) return fit;
                var p = pose.Image(joint);
                var q = track.Sample.Image[0];
                // Fast movement amplifies time skew between detectors. Give
                // the native arm motion more weight continuously, without
                // requiring a stop. A strong palm pair also favours its own
                // midpoint over incidental shoulder projections.
                var shoulder = pose.Image(left != mirrored ? BodyJoint.LeftShoulder : BodyJoint.RightShoulder);
                var relative = new Vector2(q.X-shoulder.X,(q.Y-shoulder.Y)/aspect)/width;
                float speed = state.Speed(relative,track.Time);
                fit.Weight += 10*speed*speed+8*pairWeight*pairWeight;
                float mismatch = new Vector2(p.X-q.X,(p.Y-q.Y)/aspect).magnitude/width;
                float quality = Falloff(mismatch,.08f,.24f);
                if (quality > 0)
                    arm.projection.Accumulate(this,arm,left,track.Sample,aspect,goal,count,quality,ref fit);
                return fit;
            }
            var x = Body(Left,true,l,a,ref leftState);
            var y = Body(Right,false,r,b,ref rightState);
            Vector3 Smooth(Arm arm, Vector3 target, Fit fit, ref ContinuousState state)
            {
                if (!HasWrist(arm))
                {
                    state = default;
                    return Vector3.zero;
                }
                var goal = target-arm.Upper.position;
                var delta = Vector3.ProjectOnPlane(fit.Sum/fit.Weight,front);
                var reachable = FlexionCorrection(arm,goal,delta);
                delta = Vector3.Lerp(delta,reachable,fit.Evidence/fit.Weight);
                var filtered = Vector3.Lerp(state.Change,Vector3.ClampMagnitude(delta,arm.Reach*.65f),
                    1-Mathf.Exp(-dt/.045f));
                float rate = fit.Evidence > 0 ? 1 : 2;
                state.Change = Vector3.MoveTowards(state.Change,filtered,dt*arm.Reach*rate);
                return LimitPlanar(arm,goal,state.Change);
            }
            lc = Smooth(Left,a,x,ref leftState);
            rc = Smooth(Right,b,y,ref rightState);
            blend = 0;
            if (!ContinuousPalms || !HasWrist(Left) || !HasWrist(Right))
            {
                leftState.Pair = rightState.Pair = default;
                return;
            }
            // Couple the smoothed body estimates in the current frame. A
            // filtered relative correction would lag behind changes in Pose.
            var start = a+lc;
            var end = b+rc;
            var deltaPair = Vector3.zero;
            if (measuredPair)
            {
                lastPalmPair = l.Time;
                var error = Vector3.ProjectOnPlane(separation-(end-start+pads),front);
                deltaPair = error*pairWeight;
                // A rotated palm can cross at the centre even with its pad
                // aligned. Penalise extra projected overlap only. An observed
                // signed crossing remains possible and no gap is pulled shut.
                var relative = end-start+deltaPair;
                float gap = Vector3.Dot(relative+pads,right);
                if (Surface.HandReady(true) && Surface.HandReady(false))
                {
                    Surface.TrySurface(true,SurfaceLandmarks.HandSurface.Center,out var p);
                    Surface.TrySurface(false,SurfaceLandmarks.HandSurface.Center,out var q);
                    var centers = (q-Right.Hand.position)-(p-Left.Hand.position);
                    gap = Mathf.Min(gap,Vector3.Dot(relative+centers,right));
                }
                float excess = Mathf.Max(0,Mathf.Min(0,Vector3.Dot(separation,right))-gap);
                deltaPair += right*(pairWeight*excess);
            }
            if (measuredPair || now < lastPalmPair || now-lastPalmPair > Mathf.Min(hold,.16f))
            {
                // Weighted least squares with a prescribed relative change:
                // the arm with more reliable body references moves less.
                float share = y.Weight/(x.Weight+y.Weight);
                float step = dt*scale*(measuredPair ? 4 : 2);
                deltaPair = Vector3.ClampMagnitude(deltaPair,scale*.5f);
                leftState.Pair = Vector3.MoveTowards(leftState.Pair,-share*deltaPair,step);
                rightState.Pair = Vector3.MoveTowards(rightState.Pair,(1-share)*deltaPair,step);
            }
            float reach = Mathf.Min(PalmReach(Left,start,leftState.Pair),PalmReach(Right,end,rightState.Pair));
            lc += leftState.Pair*reach;
            rc += rightState.Pair*reach;
            blend = pairWeight*reach;
        }
    }
}
