using System;

namespace Studio.Validation
{
    static class HandDecoder
    {
        public const int Size = 425;

        static BodyPoint Point(float[] data, int i) =>
            new BodyPoint(data[i], data[i+1], data[i+2], data[i+3], data[i+4]);

        public static HandSample Read(float[] data, int index, HandSample sample)
        {
            if ((data[0] != 1 && data[0] != 2) || index >= data[0]) return null;
            int k = 1 + index * 212;
            if (data[k] != -1 && data[k] != 0 && data[k] != 1) return null;
            sample.Label = (HandSide)(int)data[k];
            sample.LabelScore = data[k+1];
            sample.DetectionConfidence = float.NaN;
            for (int i = 0; i < HandSample.Count; i++)
            {
                sample.Image[i] = Point(data, k+2+i*5);
                sample.World[i] = Point(data, k+107+i*5);
            }
            return sample;
        }
    }

    public sealed partial class FaceCamera
    {
        static readonly FaceWorker.Channel HandChannel = new FaceWorker.Channel("Hand", HandDecoder.Size);
        readonly float[] handData = new float[HandDecoder.Size];
        readonly HandSample firstHand = new HandSample(), secondHand = new HandSample();
        Func<IFrameEngine> handFactory;
        FaceWorker handWorker;
        public int HandLimit = 15;
        public bool HandsEnabled { get; private set; }
        public TrackerStats HandStats { get; private set; } = new TrackerStats();
        public HandTracking Hands { get; private set; } = new HandTracking();

        public void EnableHands(bool enabled)
        {
            HandsEnabled = enabled;
            if (!enabled) StopHands();
            else if (Active && handWorker == null && handFactory != null)
                handWorker = new FaceWorker(handFactory, nativeWorkers, HandChannel);
        }

        void StopHands()
        {
            ReleaseWorker(ref handWorker);
            Hands = new HandTracking();
            HandStats = new TrackerStats();
        }

        void PollHands(double now)
        {
            if (HandStats.Poll(handWorker, now, handData, out long id, out double time, out bool detected))
                Hands.Push(id, time, now, detected ? HandDecoder.Read(handData, 0, firstHand) : null,
                    detected ? HandDecoder.Read(handData, 1, secondHand) : null);
            else Hands.Tick(now);
        }
    }
}
