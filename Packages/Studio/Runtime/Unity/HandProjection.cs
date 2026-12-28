using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        // Per-arm observations. Retain image offsets during a brief dropout,
        // but read the articulated model again on every solver step.
        internal sealed partial class HandProjection
        {
            const int Center = HandSample.Count;
            readonly Vector2[] offsets = new Vector2[Center+4];
            readonly float[] weights = new float[Center+4];
            float span, imageScale;
            public Vector3 Normal { get; private set; }

            static float Confidence(BodyPoint p)
            {
                if (p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1) return 0;
                float Score(float value) => float.IsNaN(value) ? 1 : Mathf.InverseLerp(.35f,.85f,value);
                return Score(p.Visibility)*Score(p.Presence);
            }

            public bool Read(HandSample sample, bool left, bool mirror, float aspect, out Vector2 point,
                bool geometryOnly = false)
            {
                point = default;
                var image = sample.Image;
                if (Confidence(image[0])*Confidence(image[5])*Confidence(image[17]) < .1f ||
                    !WristSpacing.Fit(sample,aspect,out var scale,out var pad)) return false;

                Vector3 Joint(int i)
                {
                    var p = sample.World[i];
                    return new Vector3(mirror ? p.X : -p.X,-p.Y,-p.Z);
                }
                Vector2 Image(int i) => ScreenPoint(image[i], mirror, aspect);
                var forward = ((Joint(5)+Joint(17))*.5f-Joint(0)).normalized;
                var radial = Joint(5)-Joint(17);
                var normal = Vector3.Cross(radial,forward).normalized * (left ? 1 : -1);
                Normal = normal;
                var across = Vector3.ProjectOnPlane(radial,forward).normalized;
                float breadth = radial.magnitude*scale;
                span = scale*pad;
                imageScale = scale;
                if (breadth < .18f*span || breadth > 1.8f*span) return false;

                // Match the neutral mesh seeds. Z only determines orientation,
                // never the distance from a face or a shoulder.
                point = Vector2.Lerp(Image(0),(Image(5)+Image(17))*.5f,.60f);
                offsets[Center] = (Vector2)normal*(breadth*.254f);
                offsets[Center+1] = -offsets[Center];
                offsets[Center+2] = (Vector2)across*(breadth*.65f);
                offsets[Center+3] = -offsets[Center+2];
                if (geometryOnly) return true;
                weights[Center] = 4f-3f*normal.z;
                weights[Center+1] = 4f+3f*normal.z;
                weights[Center+2] = weights[Center+3] = 1f;
                offsets[0] = Image(0)-point;
                weights[0] = .25f*Confidence(image[0]);
                for (int i=1;i<Center;i++)
                {
                    offsets[i] = Image(i)-point;
                    bool tip = i%4 == 0;
                    float extension = Vector3.Distance(Joint(i),Joint(0))*scale/span;
                    float leverage = tip ? Mathf.Lerp(.08f,1.5f,Mathf.InverseLerp(1,2,extension)) : .12f;
                    weights[i] = offsets[i].magnitude < 3*span ? Confidence(image[i])*leverage : 0;
                }
                return true;
            }

            public void Weight(Vector2 center, float units)
            {
                // Prefer features near the observed region, without moving
                // their targets towards it. Preserve signed gaps on both axes.
                float radius = span*units;
                for (int i=0;i<offsets.Length;i++)
                {
                    offsets[i] *= units;
                    float d = (offsets[i]+center).sqrMagnitude/(radius*radius);
                    weights[i] /= (1+d)*(1+d);
                }
            }

            bool TryModel(SurfaceLandmarks map, Arm arm, bool left, int i, ref float weight, out Vector3 model)
            {
                if (i >= Center)
                    return map.TrySurface(left,(SurfaceLandmarks.HandSurface)(i-Center),out model);
                if (i == 0)
                {
                    model = arm.Hand.position;
                    return true;
                }
                if (i%4 == 0)
                {
                    if (map.TryTip(left,i/4-1,out model)) return true;
                    weight *= .5f;
                }
                return arm.Fingers.TryPoint(i,out model);
            }

            public Vector3 Wrist(HumanoidHands rig, Arm arm, bool left, ProjectionRegion region, Vector2 center)
            {
                var wrist = arm.Hand.position;
                // A stylised hand or a limited wrist cannot match every target.
                // Downweight incompatible translations relative to the palm.
                rig.Surface.TrySurface(left,SurfaceLandmarks.HandSurface.Center,out var anchor);
                var origin = rig.ProjectPoint(region,center+offsets[Center])-(anchor-wrist);
                if (rig.Surface.TrySurface(left,SurfaceLandmarks.HandSurface.Back,out var back))
                {
                    var opposite = rig.ProjectPoint(region,center+offsets[Center+1])-(back-wrist);
                    origin = Vector3.Lerp(origin,opposite,Mathf.InverseLerp(-.5f,.5f,Normal.z));
                }
                float tolerance = .25f*arm.PadSize;
                var sum = Vector3.zero;
                float total = 0;
                for (int i=0;i<weights.Length;i++)
                {
                    float weight = weights[i];
                    if (weight <= 0 || !TryModel(rig.Surface,arm,left,i,ref weight,out var model)) continue;
                    var target = rig.ProjectPoint(region,center+offsets[i])-(model-wrist);
                    var residual = Vector3.ProjectOnPlane(target-origin,rig.front);
                    weight /= 1+residual.sqrMagnitude/(tolerance*tolerance);
                    sum += target*weight;
                    total += weight;
                }
                return total > 0 ? sum/total : wrist;
            }
        }
    }
}
