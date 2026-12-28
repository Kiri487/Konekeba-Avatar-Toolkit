using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Studio.Validation.Tests
{
    public partial class ArmTrackingTests
    {
        // Small triangles in world space, with one dominant bone per patch.
        Mesh Skin(Transform[] bones, Vector3[] points, float scale = 1)
        {
            var node = new GameObject("Synthetic surface");
            node.transform.SetParent(model.Root.transform,false);
            node.transform.localScale = Vector3.one*scale;
            var skin = node.AddComponent<SkinnedMeshRenderer>();
            var verts = new Vector3[points.Length*3];
            var weights = new BoneWeight[verts.Length];
            var indices = new int[verts.Length];
            var poses = new Matrix4x4[bones.Length];
            for (int i=0;i<bones.Length;i++)
            {
                poses[i] = bones[i].worldToLocalMatrix * node.transform.localToWorldMatrix;
                for (int j=0;j<3;j++)
                {
                    int k = 3*i+j;
                    var shift = j == 0 ? Vector3.zero : j == 1 ? Vector3.up : Vector3.left;
                    verts[k] = node.transform.InverseTransformPoint(points[i]+shift*.001f);
                    indices[k] = k;
                    weights[k] = new BoneWeight { boneIndex0 = i, weight0 = 1 };
                }
            }
            var mesh = new Mesh { vertices=verts, triangles=indices, bindposes=poses, boneWeights=weights };
            skin.bones = bones;
            skin.sharedMesh = mesh;
            return mesh;
        }

        [TestCase(.06f,.20f,.15f,1f)]
        [TestCase(.11f,.13f,.22f,.5f)]
        public void SurfaceUsesCurrentRigAndPreservesSources(float span, float half, float rise, float scale)
        {
            var meshes = new List<Mesh>();
            Vector3 eyes=default, cheek=default, shoulder=default, end=default;
            Vector3[] original=null;
            void Setup()
            {
                Transform Bone(HumanBodyBones key) => model.Animator.GetBoneTransform(key);
                var head = Bone(HumanBodyBones.Head);
                eyes = (Bone(HumanBodyBones.LeftEye).position+Bone(HumanBodyBones.RightEye).position)*.5f;
                var upper = Bone(HumanBodyBones.LeftUpperArm);
                var distal = Bone(HumanBodyBones.RightIndexDistal);
                var middle = Bone(HumanBodyBones.RightIndexIntermediate);
                end = distal.position+(distal.position-middle.position)*.55f;
                shoulder = upper.position+new Vector3(-.05f,.20f,.16f)*(2*half);
                Vector3 Point(float x,float y) => eyes+new Vector3(x,y,.5f)*span;
                cheek = Point(.48f,-.32f);
                // A separate fringe mesh contains a tempting but unpaired point.
                meshes.Add(Skin(new[]{head},new[]{Point(.52f,-.3f)}));
                var wrist = Bone(HumanBodyBones.RightHand);
                meshes.Add(Skin(new[]{head,head,head,head,head,upper,distal,wrist},new[]{
                    Point(0,-.14f),Point(-.48f,-.32f),cheek,Point(0,.6f),Point(0,-.64f),shoulder,end,
                    wrist.position+new Vector3(.048f,-.011f,0)
                },scale));
                original = meshes[1].vertices;
            }
            try
            {
                Bind(.3f,.26f,half,rise,true,eyeSpan:span,setupSurface:Setup);
                var map = hands.Surface;
                Assert.False(hands.UseSurface);
                Assert.True(map.FaceReady);
                Assert.Less(Vector3.Distance(cheek,map.Face(new Vector2(1,-.25f))),.002f);
                Assert.True(map.ShoulderReady(true));
                Assert.False(map.ShoulderReady(false));
                Assert.Less(Vector3.Distance(shoulder,map.Shoulder(true)),.002f);
                Assert.True(map.TryTip(false,out var tip));
                Assert.Less(Vector3.Distance(end,tip),.002f);
                Assert.False(map.TryTip(true,out _));
                hands.UseSurface = true;
                var target = new Vector2(.08f,.13f);
                for (int i=0;i<130;i++) PointFrame(target,false,1);
                Assert.AreEqual(HumanoidHands.ProjectionRegion.Face,hands.Right.IndexRegion);
                Assert.True(map.TryTip(false,out tip));
                Assert.Less(Vector2.Distance(cheek,tip),.008f);
                Assert.AreEqual(BaseGoal(hands.Right).z,hands.Right.WristTarget.z,.000001f);
                Lengths(hands.Right);
                hands.ProjectHand = true;
                for (int i=0;i<130;i++) PointFrame(target+new Vector2(.021f,.119f),false,1,open:true);
                Assert.True(hands.Right.ProjectingHand);
                Assert.True(map.TrySurface(false,SurfaceLandmarks.HandSurface.Center,out var palm));
                Assert.Less(Vector2.Distance(cheek,palm),.008f);
                hands.ProjectHand = false;
                map.CheekSpread = 1.15f;
                map.FaceLift = .1f;
                for (int i=0;i<90;i++) PointFrame(target,false,1);
                Assert.True(map.TryTip(false,out var adjusted));
                Assert.Greater(adjusted.x,tip.x);
                Assert.Greater(adjusted.y,tip.y);
                // Approach, pause at a nonzero gap, then withdraw. Compare
                // against the full input offset, not just the anchor itself.
                foreach (float gap in new[] { .06f,.03f,.015f,.03f,.06f })
                {
                    for (int i=0;i<75;i++) PointFrame(new Vector2(-.2f+gap,-.02f),false,1);
                    Assert.True(map.TryTip(false,out var finger));
                    var expected = (Vector2)map.Shoulder(true)+new Vector2(gap,-.02f)*(hands.Width/.4f);
                    Assert.Less(Vector2.Distance(expected,finger),.008f);
                }
                CollectionAssert.AreEqual(original,meshes[1].vertices);
            }
            finally { foreach (var mesh in meshes) Object.Destroy(mesh); }
        }

        [TestCase(false,1f,1f)]
        [TestCase(true,1.77f,.68f)]
        public void WholeHandFollowsPalmAcrossRegionsAndReleases(bool mirror, float aspect, float scale)
        {
            Mesh mesh = null;
            void Setup()
            {
                var wrist = model.Animator.GetBoneTransform(mirror ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                wrist.localScale *= scale;
                var center = wrist.position+Vector3.right*((mirror ? -1 : 1)*.048f*scale);
                var depth = Vector3.down*(.010668f*scale);
                var side = Vector3.forward*(.0273f*scale);
                var bones = new List<Transform>{wrist,wrist,wrist,wrist};
                var points = new List<Vector3>{center+depth,center-depth,center+side,center-side};
                int first = (int)(mirror ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
                for (int i=0;i<5;i++)
                {
                    var bone = model.Animator.GetBoneTransform((HumanBodyBones)(first+3*i));
                    bones.Add(bone);
                    points.Add(bone.position+(bone.position-bone.parent.position)*.75f);
                }
                mesh = Skin(bones.ToArray(),points.ToArray());
            }
            try
            {
                Bind(.30f,.26f,.20f,.15f,true,setupSurface:Setup);
                var map = hands.Surface;
                var arm = mirror ? hands.Left : hands.Right;
                var other = mirror ? hands.Right : hands.Left;
                Assert.True(map.HandReady(mirror));
                Assert.False(map.HandReady(!mirror));
                for (int i=0;i<5;i++) Assert.True(map.TryTip(mirror,i,out _));
                for (int i=0;i<4;i++) Assert.True(map.TrySurface(mirror,(SurfaceLandmarks.HandSurface)i,out _));
                Assert.False(hands.ProjectHand);
                hands.UseSurface = true;
                // Shape has a 48 mm palm centre and a 167 mm index tip.
                var relativeTip = new Vector2(.021f,.119f);
                var point = new Vector2(.06f,.14f)+relativeTip;
                for (int i=0;i<30;i++) PointFrame(point,mirror,aspect,open:true);
                Assert.Zero(arm.IndexWeight);
                hands.ProjectHand = true;
                for (int i=0;i<30;i++) PointFrame(point,mirror,aspect,open:true,unreliable:true);
                Assert.Zero(arm.IndexWeight);
                for (int i=0;i<45;i++)
                {
                    PointFrame(point+Vector2.left*(Mathf.PingPong(i,15)*.006f),mirror,aspect,open:true);
                    Assert.Zero(arm.IndexWeight);
                }
                float sign = mirror ? -1 : 1;
                void Check(Vector2 tip,Vector2 expected)
                {
                    for (int i=0;i<130;i++) PointFrame(tip,mirror,aspect,open:true);
                    Assert.True(arm.ProjectingHand);
                    Assert.Zero(other.IndexWeight);
                    Assert.True(map.TrySurface(mirror,SurfaceLandmarks.HandSurface.Center,out var palm));
                    Assert.Less(Vector2.Distance(expected,palm),.012f);
                    Assert.AreEqual(BaseGoal(arm,mirror).z,arm.WristTarget.z,.000001f);
                    Lengths(arm);
                }
                var head = model.Animator.GetBoneTransform(HumanBodyBones.Head);
                Check(point,(Vector2)head.position+new Vector2(sign*.75f,-.125f)*.12f);
                foreach (float gap in new[]{.05f,.015f,.05f})
                    Check(new Vector2(-.2f+gap,-.02f)+relativeTip,
                        (Vector2)other.Upper.position+new Vector2(sign*gap,-.02f));
                for (int i=0;i<30;i++) PointFrame(point,mirror,aspect,open:true,present:false);
                Assert.Zero(arm.IndexWeight);
                Check(point,(Vector2)head.position+new Vector2(sign*.75f,-.125f)*.12f);
                hands.ProjectHand = false;
                PointFrame(point,mirror,aspect,open:true);
                Assert.Zero(arm.IndexWeight);
                Assert.Less(Vector3.Distance(BaseGoal(arm,mirror),arm.WristTarget),.00001f);
                hands.ProjectHand = true;
                for (int i=0;i<65;i++) PointFrame(point-relativeTip,mirror,aspect);
                Assert.False(arm.ProjectingHand);
                Assert.AreEqual(HumanoidHands.ProjectionRegion.Face,arm.IndexRegion);
            }
            finally { if (mesh) Object.Destroy(mesh); }
        }

        [TestCase(false,1f,.06f,false)]
        [TestCase(true,1.77f,.11f,false)]
        [TestCase(false,1f,.06f,true)]
        [TestCase(true,1.77f,.11f,true)]
        public void ContinuousDistancesFollowMovingHandWithoutDwellOrRegionSwitch(bool mirror,float aspect,float eyes,
            bool unified)
        {
            Mesh mesh = null;
            void Setup()
            {
                Transform Bone(HumanBodyBones key) => model.Animator.GetBoneTransform(key);
                var head = Bone(HumanBodyBones.Head);
                var center = (Bone(HumanBodyBones.LeftEye).position+Bone(HumanBodyBones.RightEye).position)*.5f;
                var wrist = Bone(mirror ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var shoulder = Bone(mirror ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
                Vector3 Point(float x,float y) => center+new Vector3(x,y,.5f)*eyes;
                float sign = mirror ? -1 : 1;
                mesh = Skin(new[]{head,head,head,head,head,wrist,shoulder},new[]{
                    Point(0,-.16f),Point(-.52f,-.30f),Point(.52f,-.30f),Point(0,.52f),Point(0,-.70f),
                    wrist.position+new Vector3(sign*.048f,-.011f,0),
                    shoulder.position+new Vector3(-sign*.04f,.23f,.16f)*.4f
                });
            }
            try
            {
                Bind(.3f,.26f,.20f,.15f,true,eyeSpan:eyes,setupSurface:Setup);
                var arm = mirror ? hands.Left : hands.Right;
                var other = mirror ? hands.Right : hands.Left;
                var map = hands.Surface;
                Assert.True(map.FaceReady && map.ShoulderReady(!mirror) && map.HandReady(mirror));
                Assert.False(hands.ContinuousEnabled);
                Assert.False(hands.UnifiedEnabled);
                hands.ContinuousBody = true;
                hands.UnifiedXY = unified;
                Vector2 tip = new Vector2(.021f,.119f);
                Vector2 cheek = new Vector2(.08f,.13f);
                Vector3 Change() => arm.WristTarget-BaseGoal(arm,mirror);
                void Step(Vector2 point)
                {
                    PointFrame(point+tip,mirror,aspect,open:true);
                    Assert.Zero(arm.IndexWeight);
                    Assert.Zero(other.IndexWeight);
                    Assert.AreEqual(0,Change().z,.00001f);
                    Lengths(arm);
                }
                Step(cheek);
                Assert.Greater(Change().magnitude,.0001f);
                for (int i=0;i<100;i++) Step(cheek);
                var target = map.Face(new Vector2(mirror ? -1 : 1,-.25f));
                Vector3 Palm()
                {
                    Assert.True(map.TrySurface(mirror,SurfaceLandmarks.HandSurface.Center,out var p));
                    return p;
                }
                Assert.Less(Vector2.Distance(Palm(),target),.012f);
                var previous = Change();
                // Cross both old acquisition boundaries with no pause.
                for (int i=1;i<=180;i++)
                {
                    Step(Vector2.Lerp(cheek,new Vector2(-.18f,-.02f),i/180f));
                    Assert.Less(Vector3.Distance(previous,Change()),.012f);
                    previous = Change();
                }
                float Gap(float gap)
                {
                    for (int i=0;i<90;i++) Step(new Vector2(-.2f+gap,-.02f));
                    return (Palm().x-map.Shoulder(!mirror).x)*(mirror ? -1 : 1);
                }
                float far = Gap(.045f), near = Gap(.015f);
                Assert.Greater(near,0);
                Assert.Greater(far,near+.01f);
                Assert.AreEqual(far,Gap(.045f),.003f);
                if (unified)
                {
                    // Identical pose/world data, different image positions.
                    // The same pixel shift must move the hand immediately,
                    // even well outside the old acquisition area.
                    var edge = new Vector2(.24f,.10f);
                    for (int i=0;i<80;i++) Step(edge);
                    // Freeze the downstream IK for the round trip. Otherwise
                    // the second measurement sees a different wrist rotation.
                    void Observe(Vector2 p) => PointFrame(p+tip,mirror,aspect,open:true,solverStep:0);
                    Observe(edge);
                    var initial = arm.WristTarget;
                    Observe(edge+Vector2.right*.035f);
                    Assert.Greater((arm.WristTarget.x-initial.x)*(mirror ? -1 : 1),.012f);
                    Observe(edge);
                    Assert.Less(Vector2.Distance(initial,arm.WristTarget),.00001f);
                    for (int i=0;i<40;i++) Step(cheek);
                    var held = arm.WristTarget;
                    var original = BaseGoal(arm,mirror);
                    for (int i=0;i<3;i++)
                        PointFrame(cheek+tip,mirror,aspect,open:true,present:false,wristShift:.06f);
                    Assert.Greater(Vector2.Distance(original,BaseGoal(arm,mirror)),.001f);
                    Assert.Less(Vector2.Distance(held,arm.WristTarget),.0001f);
                }
                void Lose(int frames, float shift = 0)
                {
                    for (int i=0;i<frames;i++)
                        PointFrame(cheek+tip,mirror,aspect,open:true,present:false,wristShift:shift);
                }
                if (unified)
                {
                    // A hidden hand keeps its own correction while following its body estimate.
                    for (int i=0;i<40;i++) Step(cheek);
                    var kept = Change();
                    Assert.Greater(kept.magnitude,.01f);
                    Lose(35);
                    Assert.Less(Vector3.Distance(kept,Change()),.0005f);
                    var before = arm.WristTarget;
                    Lose(2,.02f);
                    Assert.Greater(Vector3.Distance(before,arm.WristTarget),.001f);
                    Assert.Less(Vector3.Distance(kept,Change()),.0005f);
                    // The correction expires, so a hand that is really gone ends at the estimate.
                    Lose(90);
                    Assert.Less(Change().magnitude,.0001f);
                    for (int i=0;i<50;i++) Step(cheek);
                    hands.KeepOffset = false;
                }
                Lose(35);
                Assert.Less(Change().magnitude,.0001f);
                hands.KeepOffset = true;
                for (int i=0;i<50;i++) Step(cheek);
                Assert.Less(Vector2.Distance(Palm(),target),.012f);
                PointFrame(cheek+tip,mirror,aspect,open:true,basic:true);
                Assert.Less(Change().magnitude,.00001f);
                hands.ContinuousBody = false;
                hands.UnifiedXY = false;
                PointFrame(cheek+tip,mirror,aspect,open:true);
                Assert.Less(Change().magnitude,.00001f);
            }
            finally { if (mesh) Object.Destroy(mesh); }
        }

        [TestCase(.024f,.068f,false)]
        [TestCase(.032f,.073f,false)]
        [TestCase(.024f,.068f,true)]
        [TestCase(.025f,.070f,false,true)]
        public void RecessedEyePivotsRequireACompleteFaceOnOneSkin(float span, float depth, bool split,
            bool lowNose = false)
        {
            var meshes = new List<Mesh>();
            var cheek = Vector3.zero;
            void Setup()
            {
                var head = model.Animator.GetBoneTransform(HumanBodyBones.Head);
                var center = (model.Animator.GetBoneTransform(HumanBodyBones.LeftEye).position+
                    model.Animator.GetBoneTransform(HumanBodyBones.RightEye).position)*.5f;
                Vector3 Point(float x,float y,float z) => center+new Vector3(x,y,z)*depth;
                float y = lowNose ? -.46f : -.30f;
                cheek = Point(.52f,y,.90f);
                var chin = Point(0,-.70f,.80f);
                var nose = Point(0,-.16f,1);
                meshes.Add(Skin(new[]{head,head,head,head,head,head,head},new[]{
                    nose,Point(-.52f,y,.90f),cheek,Point(0,.52f,.95f),split ? nose : chin,
                    lowNose ? Point(0,y,1.25f) : nose,Point(.52f,-.30f,.90f)
                },.5f));
                if (split) meshes.Add(Skin(new[]{head},new[]{chin}));
            }
            try
            {
                Bind(fullHands:true,eyeSpan:span,setupSurface:Setup);
                Assert.AreEqual(!split,hands.Surface.FaceReady);
                if (!split) Assert.Less(Vector3.Distance(cheek,hands.Surface.Face(new Vector2(1,-.25f))),.002f);
            }
            finally { foreach (var mesh in meshes) Object.Destroy(mesh); }
        }

        [TestCase(false,.30f,.26f,.20f,1f,.015f,1f,false)]
        [TestCase(true,.17f,.13f,.13f,1.77f,.008f,.68f,false)]
        [TestCase(false,.30f,.26f,.20f,1f,.015f,1f,true)]
        [TestCase(true,.17f,.13f,.13f,1.77f,.008f,.68f,true)]
        public void PalmSurfacesKeepSignedGapAndMidpoint(bool mirror, float upper, float lower,
            float half, float aspect, float thickness, float handScale, bool unified)
        {
            Mesh mesh = null;
            void Setup()
            {
                var a = model.Animator.GetBoneTransform(HumanBodyBones.LeftHand);
                var b = model.Animator.GetBoneTransform(HumanBodyBones.RightHand);
                a.localScale *= handScale;
                b.localScale *= handScale;
                Vector3 Pad(Transform bone,float side) =>
                    bone.position + Vector3.right*(side*.0672f*handScale) + Vector3.down*thickness;
                var head = model.Animator.GetBoneTransform(HumanBodyBones.Head);
                var eyes = (model.Animator.GetBoneTransform(HumanBodyBones.LeftEye).position+
                    model.Animator.GetBoneTransform(HumanBodyBones.RightEye).position)*.5f;
                Vector3 Point(float x,float y) => eyes+new Vector3(x,y,.5f)*.06f;
                mesh = Skin(new[]{a,b,a,a,b,head,head,head,head,head},new[]{
                    Pad(a,-1),Pad(b,1),Pad(a,-1)+Vector3.down*.05f,
                    Pad(a,-1)+Vector3.right*.0192f*handScale,Pad(b,1)-Vector3.right*.0192f*handScale,
                    Point(0,-.16f),Point(-.52f,-.30f),Point(.52f,-.30f),Point(0,.52f),Point(0,-.70f)},.5f);
            }
            try
            {
                Bind(upper,lower,half,fullHands:true,eyeSpan:.06f,setupSurface:Setup);
                var map = hands.Surface;
                Assert.True(map.PalmsReady);
                Assert.False(hands.ProjectPalms);
                hands.UseSurface = hands.ProjectPalms = true;
                var left = hands.Left;
                var right = hands.Right;
                const float rise = .012f;
                void Step(float gap, bool both = true, bool basic = false, bool facing = true, bool nearFace = false,
                    Vector2 translation = default)
                {
                    Frame();
                    if (nearFace)
                    {
                        HeadPoints();
                        void Set(BodyJoint j,float x,float y) =>
                            pose.Set(j,new BodyPoint(x,y,0,1,1),pose.World(j));
                        Set(BodyJoint.LeftShoulder,.7f,.6f);
                        Set(BodyJoint.RightShoulder,.3f,.6f);
                        Set(BodyJoint.Nose,.5f,.45f);
                        Set(BodyJoint.LeftEar,.58f,.45f);
                        Set(BodyJoint.RightEar,.42f,.45f);
                    }
                    HandSample Project(bool first)
                    {
                        Sample(Action.Together,first,out var elbow,out var wrist);
                        Send(first,elbow,wrist+(Vector3)translation);
                        float side = first ? -1 : 1;
                        var frame = Quaternion.LookRotation(Vector3.up,facing ? Vector3.left*side : Vector3.forward);
                        var hand = Shape(first,frame,0,0,0,0);
                        for (int i=0;i<HandSample.Count;i++)
                        {
                            var p = hand.World[i];
                            hand.Image[i] = new BodyPoint(.5f+p.X-side*(gap*.5f+.042f*.254f)-translation.x,
                                .5f+(p.Y-side*rise*.5f-translation.y)*aspect,p.Z,1,1);
                        }
                        var joint = first ? BodyJoint.LeftWrist : BodyJoint.RightWrist;
                        pose.Set(joint,hand.Image[0],pose.World(joint));
                        return hand;
                    }
                    var a = Project(true);
                    var b = Project(false);
                    input.Body(pose,now);
                    input.Push(pose.Sequence,now,now,a,both ? b : null);
                    hands.Track(pose,now,torso,mirror,settings,.02f,input,tuning,true,aspect,basic,indexProjection:true);
                    var l = BaseGoal(left,mirror);
                    var r = BaseGoal(right,mirror);
                    if (!hands.ContinuousBody)
                        Assert.Less((left.WristTarget+right.WristTarget-l-r).magnitude,.00001f);
                    Assert.AreEqual(l.z,left.WristTarget.z,.000001f);
                    Assert.AreEqual(r.z,right.WristTarget.z,.000001f);
                }
                foreach (float gap in new[]{.06f,.025f,.01f,0,-.005f,.01f,.025f,.06f})
                {
                    for (int i=0;i<90;i++) Step(gap);
                    var delta = map.Palm(false)-map.Palm(true);
                    Assert.AreEqual(gap*handScale,delta.x,.003f);
                    Assert.AreEqual((mirror ? -rise : rise)*handScale,delta.y,.003f);
                    Lengths(left);
                    Lengths(right);
                    Assert.False(hands.Contact);
                }
                float Change() => Vector3.Distance(left.WristTarget,BaseGoal(left,mirror));
                float beforeLoss = Change();
                Assert.Greater(beforeLoss,.005f*handScale);
                Step(.06f,false);
                Assert.AreEqual(beforeLoss,Change(),.00001f);
                for (int i=0;i<25;i++) Step(.06f,false);
                Assert.Less(Change(),.00001f);
                for (int i=0;i<25;i++) Step(.06f);
                Assert.AreEqual(beforeLoss,Change(),.0005f);
                for (int i=0;i<25;i++) Step(.06f,facing:false);
                Assert.Less(Change(),.00001f);
                for (int i=0;i<25;i++) Step(.06f);
                Step(.06f,basic:true);
                Assert.Less(Change(),.00001f);
                // Sweep through an ambiguous crossing and back. Do not clamp
                // the separation at contact or continue driving distant palms.
                for (int i=0;i<24;i++) Step(.06f-i*.006f);
                for (int i=0;i<30;i++) Step(-.08f);
                Assert.Less(map.Palm(false).x-map.Palm(true).x,-.05f*handScale);
                for (int i=0;i<12;i++) Step(-.08f+i*.035f);
                for (int i=0;i<10;i++) Step(.40f);
                Assert.Less(Change(),.00001f);
                Assert.False(hands.Contact);
                hands.ProjectHand = true;
                Assert.True(map.HandReady(true) && map.HandReady(false));
                for (int i=0;i<80;i++) Step(.025f,nearFace:true);
                Assert.Zero(left.IndexWeight+right.IndexWeight);
                Assert.Greater(Change(),.005f*handScale);
                hands.ContinuousPalms = true;
                hands.UnifiedPalms = unified;
                hands.ProjectPalms = hands.UseSurface = false;
                for (int i=0;i<90;i++) Step(.008f);
                for (int i=0;i<180;i++)
                {
                    Step(.008f,translation:new Vector2(.06f*Mathf.Sin(i*.05f),.04f*Mathf.Sin(i*.08f)));
                    var delta = map.Palm(false)-map.Palm(true);
                    Assert.Greater(delta.x,0);
                    Assert.AreEqual(.008f*handScale,delta.x,.005f);
                    Lengths(left);
                    Lengths(right);
                }
                for (int i=0;i<60;i++) Step(-.04f);
                Assert.Less(map.Palm(false).x-map.Palm(true).x,-.02f*handScale);
                if (unified)
                {
                    // A large signed gap with non-facing palms remains a
                    // measurement, even when the old palm fit would fade.
                    for (int i=0;i<100;i++) Step(.34f,facing:false);
                    Assert.AreEqual((.34f+.042f*.508f)*handScale,
                        map.Palm(false).x-map.Palm(true).x,.008f);
                }
                if (unified)
                {
                    // Only this hand's own correction remains, with no pull toward the visible one.
                    float last = Change();
                    for (int i=0;i<35;i++) Step(.01f,both:false);
                    Assert.AreEqual(last,Change(),.0005f);
                    for (int i=0;i<90;i++) Step(.01f,both:false);
                }
                else for (int i=0;i<35;i++) Step(.01f,both:false);
                Assert.Less(Change(),.00001f);
                for (int i=0;i<50;i++) Step(.01f);
                Assert.Greater(Change(),.005f*handScale);
                Step(.01f,basic:true);
                Assert.Less(Change(),.00001f);
                Assert.True(map.FaceReady);
                hands.ContinuousBody = true;
                hands.UnifiedXY = unified;
                for (int i=0;i<100;i++) Step(.01f,nearFace:true);
                for (int i=0;i<150;i++)
                {
                    Step(.01f,nearFace:true,translation:new Vector2(.045f*Mathf.Sin(i*.06f),.03f*Mathf.Sin(i*.1f)));
                    Assert.Greater(map.Palm(false).x-map.Palm(true).x,0);
                    Assert.Zero(left.IndexWeight+right.IndexWeight);
                }
            }
            finally { if (mesh) Object.Destroy(mesh); }
        }

        [Test]
        public void SurfaceUnavailableLeavesIndexProjectionIntact()
        {
            Mesh mesh = null;
            try
            {
                Bind(fullHands:true,setupSurface:() =>
                {
                    var head = model.Animator.GetBoneTransform(HumanBodyBones.Head);
                    mesh = Skin(new[]{head},new[]{head.position});
                    mesh.UploadMeshData(true);
                });
                Assert.False(hands.Surface.FaceReady || hands.Surface.ShoulderReady(true) || hands.Surface.TipReady(false));
                Assert.False(hands.Surface.PalmsReady);
                var target = new Vector2(.06f,.14f);
                for (int i=0;i<200;i++) PointFrame(target,false,1);
                var wrist = hands.Right.WristTarget;
                hands.UseSurface = true;
                for (int i=0;i<30;i++) PointFrame(target,false,1);
                Assert.AreEqual(1,hands.Right.IndexWeight);
                Assert.Less(Vector3.Distance(wrist,hands.Right.WristTarget),.0005f);
                hands.ContinuousBody = hands.ContinuousPalms = true;
                for (int i=0;i<40;i++) PointFrame(target,false,1);
                Assert.Less(Vector3.Distance(BaseGoal(hands.Right),hands.Right.WristTarget),.00001f);
                hands.UnifiedXY = hands.UnifiedPalms = true;
                for (int i=0;i<40;i++) PointFrame(target,false,1);
                Assert.Less(Vector3.Distance(BaseGoal(hands.Right),hands.Right.WristTarget),.00001f);
            }
            finally { if (mesh) Object.Destroy(mesh); }
        }
    }
}
