using System.Collections.Generic;
using UnityEngine;

namespace Studio.Validation
{
    // One neutral visual copy, sampled once. Keep only local points, never
    // mesh buffers or vertex indices across poses, avatars or costumes.
    public sealed class SurfaceLandmarks
    {
        struct Anchor
        {
            readonly Transform bone;
            readonly Vector3 local;
            public bool Valid => bone;
            public Vector3 Position => bone.TransformPoint(local);

            public Anchor(Transform bone, Vector3 world)
            {
                this.bone = bone;
                local = bone.InverseTransformPoint(world);
            }
        }

        struct Patch
        {
            public int Count;
            public float Error;
            public Vector3 Best;

            public void Add(Vector3 world, float error)
            {
                if (!(error >= 0 && error < 1)) return;
                if (Count++ != 0 && error >= Error) return;
                Best = world;
                Error = error;
            }
        }

        // Coordinates relative to the eye midpoint, in interocular distances.
        // Require bilateral coverage in a single skin; isolated bangs and
        // accessories must not win by protruding in front of the face.
        static readonly Vector2[] FaceSeeds = {
            new Vector2(0,-.16f), new Vector2(-.52f,-.30f), new Vector2(.52f,-.30f),
            new Vector2(0,.52f), new Vector2(0,-.70f)
        };

        static void SampleFace(Patch[] patches, Vector3 world, Vector3 p, float noseY = 0)
        {
            if (!(p.z > .04f && p.z < 1.6f)) return;
            for (int j=0;j<patches.Length;j++)
            {
                var seed = FaceSeeds[j];
                if (j < 3 && noseY < seed.y) seed.y = noseY;
                var d = (Vector2)p-seed;
                patches[j].Add(world,d.sqrMagnitude/(.24f*.24f) + .04f*(1.6f-p.z));
            }
        }

        static float FaceScore(Patch[] patches)
        {
            float score = 0;
            foreach (var patch in patches)
            {
                if (patch.Count < 3) return float.PositiveInfinity;
                score += patch.Error;
            }
            return score;
        }
        readonly Anchor[] face = new Anchor[5];
        readonly Anchor[] shoulders = new Anchor[2], palms = new Anchor[2];
        readonly Anchor[,] tips = new Anchor[2,5], surfaces = new Anchor[2,4];
        public float CheekSpread = 1, FaceLift, ShoulderSpread, ShoulderLift;
        public bool FaceReady => face[0].Valid;
        public bool ShoulderReady(bool left) => shoulders[left ? 0 : 1].Valid;
        public bool TipReady(bool left) => tips[left ? 0 : 1,1].Valid;
        public bool HandReady(bool left) => surfaces[left ? 0 : 1,0].Valid;
        public bool PalmsReady => palms[0].Valid && palms[1].Valid;
        public Vector3 Palm(bool left) => palms[left ? 0 : 1].Position;

        public bool TryTip(bool left, out Vector3 position) => TryTip(left,1,out position);

        public bool TryTip(bool left, int finger, out Vector3 position)
        {
            var tip = tips[left ? 0 : 1,finger];
            position = tip.Valid ? tip.Position : default;
            return tip.Valid;
        }

        public enum HandSurface { Center, Back, ThumbSide, LittleSide }

        public bool TrySurface(bool left, HandSurface part, out Vector3 position)
        {
            var point = surfaces[left ? 0 : 1,(int)part];
            position = point.Valid ? point.Position : default;
            return point.Valid;
        }

        public Vector3 Shoulder(bool left) => shoulders[left ? 0 : 1].Position;

        public Vector3 Face(Vector2 offset)
        {
            var nose = face[0].Position;
            var cheek = face[offset.x < 0 ? 1 : 2].Position;
            // A point level with the cheek is below the nose. Keep any
            // additional observed gap, including beyond the cheek contour.
            float x = Mathf.Abs(offset.x);
            var p = Vector3.LerpUnclamped(nose,cheek,x);
            p += Vector3.ProjectOnPlane(cheek-nose,Vector3.up)*(x*(CheekSpread-1));
            float y = offset.y + .25f*x;
            var height = face[3].Position-face[4].Position;
            return p + (face[y > 0 ? 3 : 4].Position-nose)*Mathf.Abs(y) + height*FaceLift;
        }

        // How far body and clothes reach out sideways from each shoulder joint, by the height below it. In arm lengths.
        const int Heights = 16;
        readonly float[,] flanks = new float[2,Heights];

        internal bool TryFlank(bool left, float below, out float outward)
        {
            return Between(flanks,left ? 0 : 1,below*Heights-.5f,out outward);
        }

        // How far chest and clothes reach forward from the line between the shoulder joints. In metres.
        const int Columns = 8;
        readonly float[,] fronts = new float[Columns,Heights];
        float chestWidth, chestHeight;

        internal bool TryChest(float x, float below, out float forward)
        {
            float column = Mathf.Clamp((x/chestWidth+.5f)*Columns-.5f,0,Columns-1), row = below/chestHeight*Heights-.5f;
            int at = Mathf.Min((int)column,Columns-2);
            bool a = Between(fronts,at,row,out float l), b = Between(fronts,at+1,row,out float r);
            forward = !b ? l : !a ? r : Mathf.Lerp(l,r,column-at);
            return a || b;
        }

        // The widest nearby, without steps from one height to the next.
        static bool Between(float[,] map, int line, float row, out float value)
        {
            int at = Mathf.FloorToInt(row);
            float Widest(int middle)
            {
                float most = float.NegativeInfinity;
                for (int i=Mathf.Max(0,middle-1);i<=Mathf.Min(Heights-1,middle+1);i++) most = Mathf.Max(most,map[line,i]);
                return most;
            }
            float a = Widest(at), b = Widest(at+1);
            value = float.IsInfinity(b) ? a : float.IsInfinity(a) ? b : Mathf.Lerp(a,b,row-at);
            return !float.IsInfinity(value);
        }

        void SampleChest(Vector3 p)
        {
            int column = Mathf.FloorToInt((p.x/chestWidth+.5f)*Columns), row = Mathf.FloorToInt(-p.y/chestHeight*Heights);
            if (column < 0 || column >= Columns || row < 0 || row >= Heights || p.z < 0) return;
            fronts[column,row] = Mathf.Max(fronts[column,row],p.z);
        }

        void SampleFlank(int i, HumanoidHands.Arm arm, Vector3 world, Quaternion inverse)
        {
            var p = inverse*(world-arm.Upper.position)/arm.Reach;
            int at = Mathf.FloorToInt(-p.y*Heights);
            if (at < 0 || at >= Heights || Mathf.Abs(p.z) > .5f) return;
            flanks[i,at] = Mathf.Max(flanks[i,at],i == 0 ? -p.x : p.x);
        }

        internal LegSize Legs { get; private set; } = LegSize.Usual;

        // Legs hang down in the measured pose. Hands and crossed legs lie past the middle of the thigh, where most
        // skirts have ended.
        sealed class LegSampler
        {
            readonly Dictionary<Transform,(Vector3 from,Vector3 to,float length,float side,bool shin)> bones =
                new Dictionary<Transform,(Vector3,Vector3,float,float,bool)>();
            readonly List<float> front = new List<float>(), back = new List<float>(), inner = new List<float>(), shins = new List<float>();
            readonly Quaternion inverse;

            public LegSampler(Animator rig, Quaternion inverse)
            {
                this.inverse = inverse;
                for (int i=0;i<2;i++)
                {
                    var hip = rig.GetBoneTransform(HumanBodyBones.LeftUpperLeg+i);
                    var knee = rig.GetBoneTransform(HumanBodyBones.LeftLowerLeg+i);
                    var foot = rig.GetBoneTransform(HumanBodyBones.LeftFoot+i);
                    if (!hip || !knee || !foot) continue;
                    float length = Vector3.Distance(hip.position,knee.position)+Vector3.Distance(knee.position,foot.position);
                    bones[hip] = (hip.position,knee.position,length,i*2-1,false);
                    bones[knee] = (knee.position,foot.position,length,i*2-1,true);
                }
            }

            public void Sample(Transform bone, Vector3 world)
            {
                if (!bones.TryGetValue(bone,out var leg)) return;
                float along = Mathf.InverseLerp(leg.from.y,leg.to.y,world.y);
                var p = inverse*(world-Vector3.Lerp(leg.from,leg.to,along))/leg.length;
                p.y = 0;
                if (leg.shin)
                {
                    if (along > .2f && along < .9f) shins.Add(p.magnitude);
                    return;
                }
                if (along < .55f || along > .85f) return;
                // Only what lies straight in that direction, not the sides.
                if (Mathf.Abs(p.z) > Mathf.Abs(p.x)*2) (p.z > 0 ? front : back).Add(Mathf.Abs(p.z));
                else if (-p.x*leg.side > Mathf.Abs(p.z)*2) inner.Add(Mathf.Abs(p.x));
            }

            public LegSize Finish()
            {
                var size = LegSize.Usual;
                void Read(List<float> values, ref float into)
                {
                    values.Sort();
                    if (values.Count >= 4) into = Mathf.Clamp(values[values.Count/2],.02f,.35f);
                }
                Read(front,ref size.Front);
                Read(back,ref size.Back);
                Read(inner,ref size.Inner);
                Read(shins,ref size.Shin);
                return size;
            }
        }

        sealed class Side
        {
            readonly HumanoidHands.Arm arm;
            readonly Dictionary<Transform,int> fingerBones = new Dictionary<Transform,int>();
            readonly Vector3[] directions = new Vector3[5], origins = new Vector3[5];
            readonly Transform[] tipBones = new Transform[5];
            readonly Patch[] tips = new Patch[5], surfaces = new Patch[4];
            readonly float sign;
            Patch shoulder, palm;
            readonly Vector3 pad, normal, center, side;
            readonly float thickness;

            public Side(Animator rig, HumanoidHands.Arm arm, bool left)
            {
                this.arm = arm;
                normal = arm.Normal;
                pad = arm.Hand.position + arm.RestFrame * Vector3.forward * arm.PadSize;
                thickness = Vector3.Dot(arm.Palm-pad,normal);
                sign = left ? -1 : 1;
                center = Vector3.Lerp(arm.Hand.position,pad,.60f/.84f);
                side = arm.RestFrame * Vector3.right * (sign*thickness*.65f/.254f);
                int first = (int)(left ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
                for (int f=0;f<5;f++)
                {
                    var distal = rig.GetBoneTransform((HumanBodyBones)(first+3*f));
                    var middle = rig.GetBoneTransform((HumanBodyBones)(first+3*f-1));
                    if (!distal || !middle || !distal.IsChildOf(middle) || !middle.IsChildOf(arm.Hand)) continue;
                    origins[f] = distal.position;
                    directions[f] = distal.position-middle.position;
                    if (directions[f].magnitude > .0001f) fingerBones[distal] = fingerBones[middle] = f;
                }
            }

            public void Sample(Transform bone, Vector3 world, Quaternion inverse, float width)
            {
                if (bone == arm.Hand && thickness > .0001f)
                {
                    // Sample only the inner pad near the distal palm. Project onto
                    // its centre line so sparse or asymmetric topology cannot
                    // introduce a lateral bias. Exclude cuffs and the hand back.
                    var d = world-pad;
                    float depth = Vector3.Dot(d,normal);
                    if (Mathf.Abs(depth) > thickness*1.9f) return;
                    var c = world-center;
                    float centerRadius = .30f*arm.PadSize;
                    if (Mathf.Abs(depth) >= thickness*.25f)
                        surfaces[depth > 0 ? 0 : 1].Add(center+normal*depth,
                            (c-normal*depth).sqrMagnitude/(centerRadius*centerRadius));
                    bool thumb = Vector3.Dot(c,side) > 0;
                    surfaces[thumb ? 2 : 3].Add(world,(c-(thumb ? side : -side)).sqrMagnitude/(.16f*side.sqrMagnitude));
                    if (depth < thickness*.25f) return;
                    float radius = arm.PadSize*.4f;
                    palm.Add(pad+normal*depth,(d-normal*depth).sqrMagnitude/(radius*radius));
                }
                else if (bone == arm.Shoulder || bone == arm.Upper)
                {
                    var p = inverse*(world-arm.Upper.position)/width;
                    if (p.y < .03f || p.z < 0) return;
                    var delta = p - new Vector3(sign*.04f,.23f,.16f);
                    shoulder.Add(world,delta.sqrMagnitude/(.21f*.21f));
                }
                else if (fingerBones.TryGetValue(bone,out int f))
                {
                    var direction = directions[f].normalized;
                    var v = (world-origins[f])/directions[f].magnitude;
                    float axial = Vector3.Dot(v,direction);
                    float radial = (v-direction*axial).sqrMagnitude;
                    if (axial < -.4f || axial > 1.6f || radial > .49f) return;
                    float error = (1.6f-axial + radial*.5f)/2.3f;
                    if (tips[f].Count == 0 || error < tips[f].Error) tipBones[f] = bone;
                    tips[f].Add(world,error);
                }
            }

            public void Finish(SurfaceLandmarks map, int i)
            {
                // The clavicle follows a shrug but not the arm's axial spin.
                if (shoulder.Count >= 3) map.shoulders[i] = new Anchor(arm.Shoulder,shoulder.Best);
                for (int f=0;f<tips.Length;f++)
                    if (tips[f].Count >= 3) map.tips[i,f] = new Anchor(tipBones[f],tips[f].Best);
                for (int p=0;p<surfaces.Length;p++)
                    if (surfaces[p].Count >= 3) map.surfaces[i,p] = new Anchor(arm.Hand,surfaces[p].Best);
                if (palm.Count >= 3) map.palms[i] = new Anchor(arm.Hand,palm.Best);
            }
        }

        internal void Measure(GameObject root, Animator rig, HumanoidHands hands, Quaternion axes)
        {
            var head = rig.GetBoneTransform(HumanBodyBones.Head);
            var le = rig.GetBoneTransform(HumanBodyBones.LeftEye);
            var re = rig.GetBoneTransform(HumanBodyBones.RightEye);
            float span = le && re ? Vector3.Distance(le.position,re.position) : 0;
            bool eyes = head && span > .015f && span < .25f;
            var center = eyes ? (le.position+re.position)*.5f : Vector3.zero;
            var inverse = Quaternion.Inverse(axes);
            var left = new Side(rig,hands.Left,true);
            var right = new Side(rig,hands.Right,false);
            for (int i=0;i<Heights;i++) flanks[0,i] = flanks[1,i] = float.NegativeInfinity;
            var legs = new LegSampler(rig,inverse);
            var trunk = new HashSet<Transform>();
            foreach (var id in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                if (rig.GetBoneTransform(id)) trunk.Add(rig.GetBoneTransform(id));
            // Breasts and collars often have bones of their own. Hair belongs to the head and never counts.
            var body = new HashSet<Transform>();
            for (int i=0;i<(int)HumanBodyBones.LastBone;i++)
                if (rig.GetBoneTransform((HumanBodyBones)i)) body.Add(rig.GetBoneTransform((HumanBodyBones)i));
            var carried = new Dictionary<Transform,bool>();
            bool OnTrunk(Transform bone)
            {
                if (carried.TryGetValue(bone,out bool known)) return known;
                var t = bone;
                while (t && !body.Contains(t)) t = t.parent;
                return carried[bone] = t && trunk.Contains(t);
            }
            var middle = (hands.Left.Upper.position+hands.Right.Upper.position)*.5f;
            chestWidth = hands.Width;
            chestHeight = hands.Left.Reach;
            for (int c=0;c<Columns;c++) for (int i=0;i<Heights;i++) fronts[c,i] = float.NegativeInfinity;
            float best = float.PositiveInfinity;
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var skins = root.GetComponentsInChildren<SkinnedMeshRenderer>();
                // Share scratch space only within this bind. Never retain vertex
                // or weight buffers after sampling the current avatar.
                int capacity = 0;
                foreach (var skin in skins)
                {
                    var source = skin.sharedMesh;
                    if (skin.enabled && source && source.isReadable && source.bindposeCount > 0)
                        capacity = Mathf.Max(capacity,source.vertexCount);
                }
                var weights = new List<BoneWeight>(capacity);
                var vertices = new List<Vector3>(capacity);
                foreach (var skin in skins)
                {
                    var source = skin.sharedMesh;
                    if (!skin.enabled || !source || !source.isReadable || source.vertexCount == 0) continue;
                    var bones = skin.bones;
                    if (bones.Length == 0 || source.bindposeCount != bones.Length) continue;
                    source.GetBoneWeights(weights);
                    if (weights.Count != source.vertexCount) continue;
                    // Use renderer-local vertices: the matrix below already
                    // includes the node's scale, including scaled imports.
                    skin.BakeMesh(mesh,true);
                    mesh.GetVertices(vertices);
                    if (vertices.Count != weights.Count) continue;
                    var patches = new Patch[FaceSeeds.Length];
                    List<float> bridge = null;
                    Vector3 profile = default;
                    var matrix = skin.transform.localToWorldMatrix;
                    for (int i=0;i<weights.Count;i++)
                    {
                        var w = weights[i];
                        if ((uint)w.boneIndex0 >= bones.Length || !(w.weight0 >= .4f)) continue;
                        var bone = bones[w.boneIndex0];
                        if (!bone) continue;
                        var world = matrix.MultiplyPoint3x4(vertices[i]);
                        legs.Sample(bone,world);
                        if (OnTrunk(bone)) SampleChest(inverse*(world-middle));
                        if (eyes && bone == head)
                        {
                            var p = inverse*(world-center)/span;
                            SampleFace(patches,world,p);
                            if (Mathf.Abs(p.x) < .25f && p.y < 0 && p.y > -2.5f && p.z > profile.z)
                                profile = p;
                            if (p.z >= 1.6f && p.z <= 4 && Mathf.Abs(p.x) < .25f && p.y < .1f && p.y > -.66f)
                                (bridge ??= new List<float>()).Add(p.z*span);
                        }
                        else if (trunk.Contains(bone))
                        {
                            SampleFlank(0,hands.Left,world,inverse);
                            SampleFlank(1,hands.Right,world,inverse);
                        }
                        else
                        {
                            left.Sample(bone,world,inverse,hands.Width);
                            right.Sample(bone,world,inverse,hands.Width);
                        }
                    }
                    float score = FaceScore(patches);
                    // Some eye pivots sit close together and far behind the skin.
                    // Retry only a failed skin using its median bridge depth as
                    // the scale. Never mix patches or displace a normal five-point fit.
                    if (float.IsInfinity(score) && best >= FaceSeeds.Length && bridge?.Count >= 3)
                    {
                        bridge.Sort();
                        float extent = bridge[bridge.Count/2];
                        // A recessed pivot may be above the visible eye. Use
                        // the central nose ridge to locate the cheek row.
                        var nose = profile*(span/extent);
                        float noseY = nose.z > 1.08f && nose.z < 1.6f && nose.y > -.6f ? nose.y : 0;
                        System.Array.Clear(patches,0,patches.Length);
                        for (int i=0;i<weights.Count;i++)
                        {
                            var w = weights[i];
                            if ((uint)w.boneIndex0 >= bones.Length || !(w.weight0 >= .4f) ||
                                bones[w.boneIndex0] != head) continue;
                            var world = matrix.MultiplyPoint3x4(vertices[i]);
                            SampleFace(patches,world,inverse*(world-center)/extent,noseY);
                        }
                        score = FaceSeeds.Length + FaceScore(patches);
                    }
                    if (score >= best) continue;
                    best = score;
                    for (int j=0;j<face.Length;j++) face[j] = new Anchor(head,patches[j].Best);
                }
                Legs = legs.Finish();
                left.Finish(this,0);
                right.Finish(this,1);
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                else UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
