using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    public sealed class FaceRig
    {
        sealed class Joint
        {
            readonly Transform bone;
            readonly Quaternion rest, basis;
            public Joint(Transform bone, Quaternion body)
            {
                this.bone = bone;
                rest = bone.localRotation;
                basis = Quaternion.Inverse(bone.rotation) * body;
            }
            public void Rotate(Quaternion delta) =>
                bone.localRotation = rest * basis * delta * Quaternion.Inverse(basis);
        }

        // Remove inherited torso motion in the bind frame, excluding root motion.
        public sealed class HeadChain
        {
            readonly Joint head, neck;
            readonly Transform root, parent, tip;
            readonly Quaternion basis, parentRest, tipRest;
            Quaternion Relative(Transform t) => Quaternion.Inverse(root.rotation) * t.rotation;

            public HeadChain(Transform root, Transform tip, Transform cervical, Quaternion body)
            {
                this.root = root;
                this.tip = tip;
                parent = (cervical ? cervical : tip).parent;
                basis = Quaternion.Inverse(root.rotation) * body;
                parentRest = Relative(parent);
                tipRest = Relative(tip);
                head = new Joint(tip, body);
                if (cervical) neck = new Joint(cervical, body);
            }

            Quaternion Delta(Transform t, Quaternion rest) =>
                Quaternion.Inverse(basis) * Relative(t) * Quaternion.Inverse(rest) * basis;
            public bool HasNeck => neck != null;
            public Quaternion Inherited => Delta(parent, parentRest);
            public Quaternion Actual => Delta(tip, tipRest);

            // The head looks to the front whatever the body does, but only as far as a neck turns.
            const float Farthest = 55;
            Quaternion Carried
            {
                get
                {
                    var chest = Inherited;
                    float angle = Quaternion.Angle(Quaternion.identity, chest);
                    return angle <= Farthest ? Quaternion.identity : Quaternion.Slerp(Quaternion.identity, chest, 1 - Farthest / angle);
                }
            }

            public void Apply(Quaternion desired, float fraction)
            {
                var local = Quaternion.Inverse(Inherited) * Carried * desired;
                var share = HasNeck ? Quaternion.Slerp(Quaternion.identity, local, fraction) : Quaternion.identity;
                neck?.Rotate(share);
                head.Rotate(Quaternion.Inverse(share) * local);
            }

            public void Reset()
            {
                neck?.Rotate(Quaternion.identity);
                head.Rotate(Quaternion.identity);
            }
        }

        // Only bind ancestors of the head. Each joint receives a fraction of
        // the same bind-space rotation, so the product remains the requested delta.
        public sealed class TorsoChain
        {
            readonly Joint[] joints;
            public bool Driving { get; private set; }
            // How the stance turns the chest, and the hips below the first joint.
            Quaternion hips = Quaternion.identity, chest = Quaternion.identity;
            bool standing;
            public void Stand(Quaternion hips, Quaternion chest)
            {
                this.hips = hips;
                this.chest = chest;
                standing = !hips.Equals(Quaternion.identity) || !chest.Equals(Quaternion.identity);
            }
            public int Count => joints.Length;
            // The last bone that turns, which carries the arms.
            public Transform Top { get; }

            public TorsoChain(Animator animator, Quaternion basis)
            {
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                var bones = new System.Collections.Generic.List<Joint>(3);
                Transform previous = null;
                foreach (var id in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                {
                    var bone = animator.GetBoneTransform(id);
                    if (!bone || bone == head || !head.IsChildOf(bone) ||
                        (previous && (bone == previous || !bone.IsChildOf(previous)))) continue;
                    bones.Add(new Joint(bone, basis));
                    previous = bone;
                }
                joints = bones.ToArray();
                Top = previous;
            }

            public void Apply(TorsoAngles angles)
            {
                bool active = standing || angles.Pitch != 0 || angles.Yaw != 0 || angles.Roll != 0;
                if (Count == 0 || (!active && !Driving)) return;
                var delta = Quaternion.Euler(angles.Pitch, angles.Yaw, angles.Roll);
                if (standing) delta = Quaternion.Inverse(hips) * delta * chest;
                var share = Quaternion.Slerp(Quaternion.identity, delta, 1f / Count);
                foreach (var joint in joints) joint.Rotate(share);
                Driving = active;
            }
        }

        public sealed class ShoulderChain
        {
            sealed class Clavicle
            {
                readonly Transform bone;
                readonly Quaternion rest;
                readonly Vector3 axis;
                bool active;

                public Clavicle(Transform bone, Transform upper)
                {
                    this.bone = bone;
                    rest = bone.localRotation;
                    var pivot = Vector3.Cross(upper.position - bone.position, Vector3.up);
                    axis = bone.InverseTransformDirection(pivot.normalized);
                }

                public void Apply(float degrees)
                {
                    if (!active && degrees == 0) return;
                    bone.localRotation = rest * Quaternion.AngleAxis(degrees, axis);
                    active = degrees != 0;
                }
            }

            readonly Clavicle left, right;
            readonly Transform root;
            readonly Vector3 origin, horizontal, vertical;
            public bool HasLeft => left != null;
            public bool HasRight => right != null;
            public bool Moving { get; private set; }

            public ShoulderChain(IAvatarBinding binding, Quaternion basis)
            {
                root = binding.Root.transform;
                origin = root.localPosition;
                var animator = binding.Animator;
                var l = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                var r = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Clavicle Bind(HumanBodyBones id, Transform upper)
                {
                    var bone = animator.GetBoneTransform(id);
                    if (!bone || !upper || bone == upper || !upper.IsChildOf(bone) ||
                        Vector3.Cross(upper.position - bone.position, Vector3.up).sqrMagnitude < 1e-10f)
                        return null;
                    return new Clavicle(bone, upper);
                }
                left = Bind(HumanBodyBones.LeftShoulder, l);
                right = Bind(HumanBodyBones.RightShoulder, r);
                if (!l || !r) return;
                float width = Vector3.Distance(l.position, r.position);
                Vector3 ToParent(Vector3 v) => root.parent ? root.parent.InverseTransformVector(v) : v;
                horizontal = ToParent(basis * Vector3.right * width);
                vertical = ToParent(Vector3.up * width);
            }

            public void Apply(ShoulderOutput pose)
            {
                left?.Apply(pose.Left);
                right?.Apply(pose.Right);
                bool translated = pose.X != 0 || pose.Y != 0;
                if (translated || Moving)
                    root.localPosition = origin + horizontal * pose.X + vertical * pose.Y;
                Moving = translated;
            }
        }

        public readonly ShoulderChain Shoulders;
        public readonly TorsoChain Torso;
        public readonly HeadChain Head;
        public readonly LegChain Legs;
        FaceProfile profile;
        readonly Joint[] eyes = new Joint[2];
        readonly IAvatarBinding model;
        readonly float[] neutral = new float[FaceMotion.Size], lids = new float[FaceMotion.Size];
        public readonly ExpressionBinding.Shape[] Shapes;
        public FaceMap Map { get; private set; }
        // Runs before the face goes back to neutral, also for another mapping. Weights that were put aside would come back over it.
        internal System.Action Resetting;
        // Those that can move part of a face.
        public IEnumerable<ExpressionBinding.Shape> Choosable => Shapes.Where(s => visible.Contains(s.Renderer) && s.Target > 0 &&
            s.Initial != s.Target && !FaceMap.Reserved(s.Name) && !ShapeNames.Heading(s.Name));
        // Showing or hiding clothes later must not change which shapes make the expressions.
        readonly HashSet<Renderer> visible;
        public bool Locked => model.Animator.runtimeAnimatorController != null;

        public FaceRig(IAvatarBinding binding, Vector3 forward)
        {
            model = binding;
            Shapes = ExpressionBinding.Scan(binding.Root.transform);
            visible = new HashSet<Renderer>(Shapes.Select(s => s.Renderer).Where(r => r.enabled && r.gameObject.activeInHierarchy));
            var basis = Quaternion.LookRotation(forward, Vector3.up);
            Joint Create(HumanBodyBones id)
            {
                var bone = binding.Animator.GetBoneTransform(id);
                return bone ? new Joint(bone, basis) : null;
            }
            Shoulders = new ShoulderChain(binding, basis);
            Torso = new TorsoChain(binding.Animator, basis);
            Legs = new LegChain(binding, basis, Torso);
            Head = new HeadChain(binding.Root.transform, binding.Animator.GetBoneTransform(HumanBodyBones.Head),
                binding.Animator.GetBoneTransform(HumanBodyBones.Neck), basis);
            eyes[0] = Create(HumanBodyBones.LeftEye);
            eyes[1] = Create(HumanBodyBones.RightEye);
        }

        public void Bind(FaceProfile profile)
        {
            if (Map != null) Reset();
            this.profile = profile;
            Map = new FaceMap(Shapes, model.Eyes, profile, Locked, eyes[0] != null, eyes[1] != null, visible);
        }

        public void Reset()
        {
            Resetting?.Invoke();
            Map.ResetRebound();
            Map.Apply(neutral);
            Shoulders.Apply(default);
            Torso.Apply(default);
            Head.Reset();
            for (int side = 0; side < 2; side++)
                if (Map.EyeBone(side)) eyes[side].Rotate(Quaternion.identity);
        }

        // The eyelids alone, with the shapes that tracking uses.
        public void Blink(float left, float right)
        {
            lids[(int)C.EyeBlinkLeft] = left;
            lids[(int)C.EyeBlinkRight] = right;
            Map.Apply(lids);
        }

        // The body without a tracked face. The head stays level on a moving chest.
        public void Rest(TorsoAngles torso, ShoulderOutput shoulders)
        {
            bool moved = Torso.Driving;
            Torso.Apply(torso);
            Shoulders.Apply(shoulders);
            if (moved || Torso.Driving) Head.Apply(Quaternion.identity, profile.neckShare);
        }

        public void Apply(float[] v, TorsoAngles torso = default, ShoulderOutput shoulders = default,
            float mid = 0, float midTrust = 0)
        {
            Map.Apply(v, mid, midTrust);
            Torso.Apply(torso);
            Shoulders.Apply(shoulders);
            var delta = Quaternion.Euler(v[(int)C.Pitch], v[(int)C.Yaw], v[(int)C.Roll]);
            Head.Apply(delta, profile.neckShare);
            for (int side = 0; side < 2; side++)
            {
                if (!Map.EyeBone(side)) continue;
                float yaw = (v[(int)C.EyeLookInLeft + side] - v[(int)C.EyeLookOutLeft + side]) *
                    (side == 0 ? 22 : -22);
                float pitch = (v[(int)C.EyeLookDownLeft + side] - v[(int)C.EyeLookUpLeft + side]) * 15;
                eyes[side].Rotate(Quaternion.Euler(pitch, yaw, 0));
            }
        }
    }
}
