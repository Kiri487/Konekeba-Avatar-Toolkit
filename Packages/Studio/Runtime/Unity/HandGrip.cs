using System;
using UnityEngine;

namespace Studio.Validation
{
    public enum GripKind { None, Hold, Pinch }

    // How far the fingers close around something in the hand, 0 to 1 each.
    public struct HandGrip
    {
        public GripKind Kind;
        public float Thumb, Index, Others;
    }

    public sealed partial class HandArticulation
    {
        const float GripSeconds = .25f, GripSpeed = 5;
        readonly Quaternion[] ungripped = new Quaternion[15];
        HandGrip wish, shape;
        float pinch, gripWeight;
        bool gripped;

        public void Hold(HandGrip grip) => wish = grip;

        // Everything below starts from the pose at rest again, never from what the bones show, so holding on
        // cannot add up. Whoever moves the fingers next first gets back what was there before.
        internal void LeaveGrip()
        {
            if (!gripped) return;
            gripped = false;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i].Bone) joints[i].Bone.localRotation = ungripped[i];
        }

        internal void TakeGrip(float dt)
        {
            LeaveGrip();
            dt = Mathf.Clamp(dt, 0, .04f);
            bool on = wish.Kind != GripKind.None;
            if (on)
            {
                // Closes in the right shape at once. Only a change while holding is eased.
                float step = gripWeight > 0 ? GripSpeed * dt : 1;
                shape.Thumb = Mathf.MoveTowards(shape.Thumb, Mathf.Clamp01(wish.Thumb), step);
                shape.Index = Mathf.MoveTowards(shape.Index, Mathf.Clamp01(wish.Index), step);
                shape.Others = Mathf.MoveTowards(shape.Others, Mathf.Clamp01(wish.Others), step);
                pinch = Mathf.MoveTowards(pinch, wish.Kind == GripKind.Pinch ? 1 : 0, step);
            }
            gripWeight = Mathf.MoveTowards(gripWeight, on ? 1 : 0, dt / GripSeconds);
            if (gripWeight <= 0) return;
            gripped = true;
            for (int i = 0; i < joints.Length; i++) kept[i] = joints[i].Target;
            GripPoints();
            // The same limits for each joint as while tracking.
            ReadFingers(Quaternion.identity);
            float weight = Mathf.SmoothStep(0, 1, gripWeight);
            for (int i = 0; i < joints.Length; i++)
            {
                ref var joint = ref joints[i];
                if (joint.Bone)
                {
                    ungripped[i] = joint.Bone.localRotation;
                    joint.Bone.localRotation = Quaternion.Slerp(ungripped[i], joint.Target * joint.Rest, weight);
                }
                joint.Target = kept[i];
            }
        }

        // In the frame of the palm: fingers along Z, the palm faces Y, the thumb is on the side of the index finger.
        void GripPoints()
        {
            float side = left ? -1 : 1;
            Vector3 Thumb(Vector3 open, Vector3 hold, Vector3 pinched)
            {
                var to = Vector3.Slerp(hold.normalized, pinched.normalized, pinch);
                var way = Vector3.Slerp(open.normalized, to, shape.Thumb);
                return new Vector3(way.x * side, way.y, way.z) * .03f;
            }
            points[0] = points[1] = Vector3.zero;
            var open = new Vector3(.7f, .15f, .7f);
            points[2] = points[1] + Thumb(open, new Vector3(.45f, .65f, .6f), new Vector3(.12f, .8f, .55f));
            points[3] = points[2] + Thumb(open, new Vector3(-.05f, .75f, .65f), new Vector3(-.1f, .6f, .8f));
            points[4] = points[3] + Thumb(open, new Vector3(-.45f, .6f, .65f), new Vector3(-.1f, .4f, .9f));
            for (int finger = 1; finger < 5; finger++)
            {
                float closed = finger == 1 ? shape.Index : shape.Others, bend = 0;
                int start = 1 + finger * 4;
                points[start] = Vector3.forward * .08f;
                for (int j = 0; j < 3; j++)
                {
                    float hold = Mathf.Lerp(j == 2 ? 10 : 15, j == 0 ? 75 : j == 1 ? 95 : 60, closed);
                    float tips = Mathf.Lerp(10, j == 0 ? 80 : j == 1 ? 65 : 30, closed);
                    bend += Mathf.Lerp(hold, tips, pinch);
                    points[start + j + 1] = points[start + j] + Quaternion.Euler(-bend, 0, 0) * Vector3.forward * .03f;
                }
            }
        }
    }
}
