using UnityEngine;

namespace Studio.Validation
{
    public sealed partial class HumanoidHands
    {
        // One arm's hand as the image shows it.
        internal sealed partial class HandProjection
        {
            const int Center = HandSample.Count;
            readonly Vector2[] offsets = new Vector2[Center+4];
            float span;
            public Vector3 Normal { get; private set; }

            static float Confidence(BodyPoint p)
            {
                if (p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1) return 0;
                float Score(float value) => float.IsNaN(value) ? 1 : Mathf.InverseLerp(.35f,.85f,value);
                return Score(p.Visibility)*Score(p.Presence);
            }

            // Weak perspective fit in image-width units. Both projections are wrist-relative,
            // so the two independent Hand.World origins never enter the wrist separation.
            static bool Fit(HandSample hand, float aspect, out float projection, out float pad)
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

            public bool Read(HandSample sample, bool left, bool mirror, float aspect, out Vector2 point)
            {
                point = default;
                var image = sample.Image;
                if (Confidence(image[0])*Confidence(image[5])*Confidence(image[17]) < .1f ||
                    !Fit(sample,aspect,out var scale,out var pad)) return false;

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
                if (breadth < .18f*span || breadth > 1.8f*span) return false;

                // Match the neutral mesh seeds. Z only determines orientation,
                // never the distance from a face or a shoulder.
                point = Vector2.Lerp(Image(0),(Image(5)+Image(17))*.5f,.60f);
                offsets[Center] = (Vector2)normal*(breadth*.254f);
                offsets[Center+1] = -offsets[Center];
                offsets[Center+2] = (Vector2)across*(breadth*.65f);
                offsets[Center+3] = -offsets[Center+2];
                return true;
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
        }
    }
}
