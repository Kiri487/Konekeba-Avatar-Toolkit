using System;
using System.Collections.Generic;
using UnityEngine;

namespace Studio.Validation
{
    public enum SpatialMode { Auto, Manual, Off }

    [Serializable]
    public struct SpatialSample
    {
        public float width;
        public Vector3 left, right, leftPad, rightPad;

        public bool Valid(int step)
        {
            bool Pad(Vector3 v) => v.magnitude > .015f && v.magnitude < .17f;
            if (!(width > .12f && width < 1)) return false;
            if (step == 0) return true;
            if (!(left.magnitude < 1.3f && right.magnitude < 1.3f && Pad(leftPad) && Pad(rightPad))) return false;
            var a = left + leftPad;
            var b = right + rightPad;
            float span = b.x - a.x;
            switch (step)
            {
                case 1: return span > width * .55f && leftPad.y > 0 && rightPad.y > 0;
                case 2: return span > .06f && span < .5f && a.y > 0 && b.y > 0 &&
                    Mathf.Abs(a.y-b.y) < .1f && Mathf.Abs(a.z-b.z) < .16f;
                case 3: return a.y > width * .3f && b.y > width * .3f && (a-b).magnitude < .36f;
                case 4: return (a-b).magnitude < .22f && a.z > 0 && b.z > 0 &&
                    Mathf.Max(a.y,b.y) < width*.3f;
                default: return false;
            }
        }

        public Vector3 Center => (left + leftPad + right + rightPad) * .5f;
        public float Radius => (right.x + rightPad.x - left.x - leftPad.x) * .625f;
    }

    [Serializable]
    public sealed class SpatialProfile
    {
        public int mask;
        public SpatialSample[] samples = new SpatialSample[5];
        public SpatialMode mode;
        public float strength = 1;
        public bool Has(int i) => (mask & (1 << i)) != 0;
        public bool Valid()
        {
            if (mask < 0 || mask > 31 || samples?.Length != 5 || (uint)mode > 2 ||
                !(strength >= 0 && strength <= 1.2f)) return false;
            for (int i = 0; i < 5; i++)
            {
                if (!Has(i)) continue;
                if (!samples[i].Valid(i)) return false;
                if (Has(0) && Mathf.Abs(samples[i].width-samples[0].width) > samples[0].width*.35f)
                    return false;
            }
            return !Has(2) || !Has(3) || samples[3].Center.y > samples[2].Center.y + .025f;
        }

        public SpatialProfile Copy() => new SpatialProfile {
            mask = mask, samples = (SpatialSample[])samples.Clone(), mode = mode, strength = strength
        };
    }

    // A draft never participates in tracking or model saves until explicitly committed.
    public sealed class SpatialCalibration
    {
        const int Count = 15;
        readonly List<SpatialSample> frames = new List<SpatialSample>(Count);
        readonly FaceStore store;
        readonly string id;
        public SpatialProfile Current { get; private set; }
        public SpatialProfile Draft { get; private set; }
        public string Status { get; private set; } = "";
        public int Step { get; private set; }
        public bool Taking { get; private set; }
        public int Progress => frames.Count;
        double start, last;
        long poseId, handId;

        public SpatialCalibration(FaceStore store, string id)
        {
            this.store = store;
            this.id = id;
            Current = store.LoadSpace(id) ?? new SpatialProfile();
        }

        public void Begin()
        {
            Cancel();
            Draft = Current.Copy();
            Step = 0;
            Status = "跳過會保留該步原有資料";
        }

        public void Cancel()
        {
            Draft = null;
            Taking = false;
            frames.Clear();
            Status = "已取消，沿用已保存設定";
        }

        public void Capture(int step, double now)
        {
            if (Draft == null || (uint)step >= 5) return;
            Step = step;
            frames.Clear();
            start = now;
            last = -1;
            poseId = handId = 0;
            Taking = true;
            Status = "請維持姿勢";
        }

        public void Skip()
        {
            if (Draft == null) return;
            Taking = false;
            frames.Clear();
            Step = Mathf.Min(5, Step+1);
            Status = "已跳過，保留原值";
        }

        public void Tick(double now)
        {
            if (now-start >= 8) Interrupt();
        }

        internal void Interrupt()
        {
            if (!Taking) return;
            Taking = false;
            frames.Clear();
            Status = "追蹤不足或姿勢不穩，請重新採樣";
        }

        public void Observe(SpatialSample value, long pose, long hand, double time)
        {
            if (!Taking || time < start || time <= last || pose <= poseId || hand <= handId ||
                !value.Valid(Step)) return;
            if (last >= 0 && time-last > .5) frames.Clear();
            last = time;
            poseId = pose;
            handId = hand;
            frames.Add(value);
            if (frames.Count < Count) return;
            // Select the densest neighbourhood, then average only its inliers.
            float tolerance = value.width * .09f;
            bool Near(SpatialSample a, SpatialSample b) => Mathf.Abs(a.width-b.width) < tolerance &&
                (a.left-b.left).magnitude < tolerance && (a.right-b.right).magnitude < tolerance &&
                (a.leftPad-b.leftPad).magnitude < tolerance*.6f && (a.rightPad-b.rightPad).magnitude < tolerance*.6f;
            int best = 0;
            SpatialSample mean = default;
            foreach (var a in frames)
            {
                int n = 0;
                SpatialSample sum = default;
                foreach (var b in frames)
                {
                    if (!Near(a,b)) continue;
                    n++;
                    sum.width += b.width;
                    sum.left += b.left;
                    sum.right += b.right;
                    sum.leftPad += b.leftPad;
                    sum.rightPad += b.rightPad;
                }
                if (n <= best) continue;
                best = n;
                mean = new SpatialSample { width = sum.width/n, left = sum.left/n, right = sum.right/n,
                    leftPad = sum.leftPad/n, rightPad = sum.rightPad/n };
            }
            if (best < 12 || !mean.Valid(Step)) { frames.RemoveAt(0); return; }
            Draft.samples[Step] = mean;
            Draft.mask |= 1 << Step;
            Taking = false;
            Step++;
            Status = "採樣完成，保存後生效";
        }

        public bool Save(bool reset = false)
        {
            if (Taking) return false;
            var next = reset ? new SpatialProfile() : Draft;
            if (next == null || !next.Valid() || (!reset && (next.mask & 28) == 0))
            {
                Status = "請確認肩寬穩定、頭頂高於臉頰，並完成至少一個定位步驟";
                return false;
            }
            if (!store.SaveSpace(id, next))
            {
                Status = "寫入失敗，保留原設定";
                return false;
            }
            Current = next.Copy();
            Cancel();
            Status = reset ? "已重設此模型" : "已保存此模型";
            return true;
        }
    }
}
