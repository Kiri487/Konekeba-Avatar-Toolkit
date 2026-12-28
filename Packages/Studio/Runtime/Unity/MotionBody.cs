using System;
using System.Collections.Generic;
using UnityEngine;

namespace Studio.Validation
{
    // Works out how a movement looks on one model. It moves an invisible copy of the skeleton, so the bones of the
    // model keep their single writers, which take over from the pose read here.
    internal sealed class MotionBody : IDisposable
    {
        readonly GameObject copy;
        readonly Dictionary<Transform, Transform> twins = new Dictionary<Transform, Transform>();
        readonly HumanPoseHandler handler;
        readonly LegChain legs;
        readonly HumanoidHands hands;
        const float Correction = .3f;
        HumanPose human;
        MotionClip clip;
        Vector3 middle;
        float level;
        public readonly StancePose Pose = StancePose.Moving();
        // Whether the end leads into the beginning.
        public bool Seamless { get; private set; }

        public MotionBody(IAvatarBinding model, LegChain legs, HumanoidHands hands)
        {
            (this.legs, this.hands) = (legs, hands);
            copy = new GameObject(model.Root.name) { hideFlags = HideFlags.HideAndDontSave };
            copy.SetActive(false);
            Copy(model.Root.transform, copy.transform);
            handler = new HumanPoseHandler(model.Animator.avatar, twins[model.Animator.transform]);
        }

        void Copy(Transform from, Transform to)
        {
            twins[from] = to;
            for (int i = 0; i < from.childCount; i++)
            {
                var child = from.GetChild(i);
                var twin = new GameObject(child.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
                twin.SetParent(to, false);
                twin.localPosition = child.localPosition;
                twin.localRotation = child.localRotation;
                twin.localScale = child.localScale;
                Copy(child, twin);
            }
        }

        // The middle of the movement goes where the model stands.
        public void Prepare(MotionClip next)
        {
            if (clip == next) return;
            clip = next;
            foreach (var arm in new[] { Pose.LeftArm, Pose.RightArm }) (arm.Source, arm.Free) = (clip.Arm, 1);
            middle = Vector3.zero;
            level = 0;
            const int Looks = 64;
            int count = Mathf.Min(Looks, clip.Frames);
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                Sample(count == 1 ? 0 : clip.Length * i / (count - 1));
                sum += Pose.Place;
            }
            middle = new Vector3(sum.x / count, 0, sum.z / count);
            // Movements close to the floor take the camera down. Hopping does not take it up.
            level = Mathf.Min(0, sum.y / count);
            Sample(clip.Length);
            var end = (float[])human.muscles.Clone();
            var turn = human.bodyRotation;
            Sample(0);
            float most = Quaternion.Angle(turn, human.bodyRotation) / 60;
            for (int i = 0; i < end.Length; i++) most = Mathf.Max(most, Mathf.Abs(end[i] - human.muscles[i]));
            Seamless = most < .08f;
        }

        Transform Twin(Transform bone) => twins[bone];

        public void Sample(float seconds)
        {
            float foot = clip.Sample(seconds, ref human);
            handler.SetHumanPose(ref human);
            legs.Read(Twin, Pose);
            Pose.Place -= middle;
            // Legs differ, and bend by different amounts. The feet still belong on the floor.
            Pose.Place.y += Mathf.Clamp(foot - legs.Lift(Twin), -Correction, Correction);
            Pose.Level = level;
            hands?.Read(Twin, Pose);
        }

        public void Dispose()
        {
            handler.Dispose();
            if (Application.isPlaying) UnityEngine.Object.Destroy(copy);
            else UnityEngine.Object.DestroyImmediate(copy);
        }
    }
}
