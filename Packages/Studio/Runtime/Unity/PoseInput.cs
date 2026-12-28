using System;

namespace Studio.Validation
{
    static class PoseDecoder
    {
        public const int Size = 330;
        static readonly int[] Source = { 11,12,13,14,15,16,23,24,0,1,2,3,4,5,6,7,8,9,10,
            17,18,19,20,21,22,25,26,27,28,29,30,31,32 };

        static BodyPoint Point(float[] data, int i) =>
            new BodyPoint(data[i], data[i+1], data[i+2], data[i+3], data[i+4]);

        public static void Decode(float[] data, BodyPose pose)
        {
            for (int i = 0; i < Source.Length; i++)
            {
                int offset = Source[i] * 5;
                pose.Set((BodyJoint)i, Point(data, offset), Point(data, 165 + offset));
            }
        }
    }

    public sealed partial class FaceCamera
    {
        static readonly FaceWorker.Channel PoseChannel = new FaceWorker.Channel("Pose", PoseDecoder.Size);
        public int PoseLimit = 15;
        readonly float[] points = new float[PoseDecoder.Size];
        Func<IFrameEngine> poseFactory;
        FaceWorker poseWorker;
        public bool PoseEnabled { get; private set; }
        public TrackerStats PoseStats { get; private set; } = new TrackerStats();
        public BodyPose Pose { get; private set; } = new BodyPose();

        public void EnablePose(bool enabled)
        {
            PoseEnabled = enabled;
            if (!enabled) StopPose();
            else if (Active && poseWorker == null && poseFactory != null)
                poseWorker = new FaceWorker(poseFactory, nativeWorkers, PoseChannel);
        }

        void StopPose()
        {
            Hands.ClearPose();
            ReleaseWorker(ref poseWorker);
            Pose = new BodyPose();
            PoseStats = new TrackerStats();
        }

        void PollPose(double now)
        {
            if (poseWorker == null) return;
            if (PoseStats.Poll(poseWorker, now, points, out long id, out double time, out bool valid)
                && Pose.Begin(id, time, valid))
            {
                if (valid) PoseDecoder.Decode(points, Pose);
                if (handWorker != null) Hands.Body(Pose, now);
            }
            if (PoseStats.Error != null && Pose.Detected) { Pose = new BodyPose(); Hands.ClearPose(); }
        }
    }
}
