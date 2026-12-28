using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    public interface IVoiceFeed : IDisposable
    {
        int Rate { get; }
        int Channels { get; }
        bool Alive { get; }
        // Fills the whole buffer with the next unread samples, or returns false.
        bool Read(float[] buffer);
    }

    public enum VoiceState { Off, Starting, Live, Failed }

    // Capture and measurement only. Audio is never played back, stored or sent.
    public sealed class MicInput : IDisposable
    {
        public const double FirstSampleTimeout = 5, StallTimeout = 2;
        // The most that one tick adds to the wait. While the application is frozen nothing is
        // read, which says nothing about the device.
        const double LongestStep = .5;
        const int Frames = 256, MaxReads = 512;
        public readonly VoiceMeter Meter = new VoiceMeter();
        public readonly VowelTracker Vowels = new VowelTracker();
        public VoiceState State { get; private set; }
        public string Device { get; private set; }
        public string Error { get; private set; }
        public bool Active => feed != null;
        // Nothing but digital silence since opening. Usually a mute switch or a blocked permission.
        public bool Muted => State == VoiceState.Live && !Meter.Signal && last - opened > 2;

        IVoiceFeed feed;
        float[] buffer;
        double opened, last, ticked, waited;

        // Only an explicit user command may call this.
        public bool Start(string device, Func<IVoiceFeed> create, double now)
        {
            Stop();
            Error = null;
            Device = device;
            try
            {
                feed = create() ?? throw new InvalidOperationException("Missing voice feed");
                if (feed.Channels < 1 || feed.Channels > 8 || feed.Rate < 8000 || feed.Rate > 192000)
                    throw new InvalidOperationException("Unsupported format");
                buffer = new float[Frames * feed.Channels];
                opened = last = ticked = now;
                waited = 0;
                State = VoiceState.Starting;
                return true;
            }
            catch (Exception e)
            {
                Fail("Start failed: " + e.GetType().Name);
                Debug.LogWarning("Microphone not started: " + e);
                return false;
            }
        }

        public void Tick(double now)
        {
            if (feed == null) return;
            waited += Math.Min(Math.Max(0, now - ticked), LongestStep);
            ticked = now;
            try
            {
                if (!feed.Alive) { Fail("Device disconnected"); return; }
                // Bounded, so a faulty driver cannot hold the main thread.
                for (int i = 0; i < MaxReads && feed.Read(buffer); i++)
                {
                    Meter.Push(buffer, buffer.Length, feed.Channels, feed.Rate);
                    Vowels.Push(buffer, buffer.Length, feed.Channels, feed.Rate, Meter.Speaking);
                    if (State == VoiceState.Starting) opened = now;
                    last = now;
                    waited = 0;
                    State = VoiceState.Live;
                }
                if (waited >= (State == VoiceState.Starting ? FirstSampleTimeout : StallTimeout))
                    Fail(State == VoiceState.Starting ? "No first sample" : "Stream stalled");
            }
            catch (Exception e)
            {
                Fail("Input fault: " + e.GetType().Name);
                Debug.LogWarning("Microphone stopped: " + e);
            }
        }

        void Fail(string reason)
        {
            Stop();
            Error = reason;
            State = VoiceState.Failed;
        }

        public void Stop()
        {
            var previous = feed;
            feed = null;
            if (buffer != null) Array.Clear(buffer, 0, buffer.Length);
            buffer = null;
            Meter.Reset();
            Vowels.Reset();
            State = VoiceState.Off;
            Error = null;
            try { previous?.Dispose(); }
            catch (Exception e) { Error = "Release failed: " + e.GetType().Name; }
        }

        public void Dispose() => Stop();

        // Listing names does not open a device.
        public static string[] Devices()
        {
#if STUDIO_WEBCAM
            return Microphone.devices;
#else
            return Array.Empty<string>();
#endif
        }

        public static bool Available
        {
            get
            {
#if STUDIO_WEBCAM && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
                return true;
#else
                return false;
#endif
            }
        }

        // Keep the previous choice or the only device. Never substitute silently.
        public static List<string> Choices(string[] names, string previous, out string selected)
        {
            var choices = names.Where(n => !string.IsNullOrWhiteSpace(n) && names.Count(x => x == n) == 1).ToList();
            selected = !string.IsNullOrEmpty(previous) ? (choices.Contains(previous) ? previous : null) :
                choices.Count == 1 ? choices[0] : null;
            return choices;
        }

        internal static IVoiceFeed Open(string device)
        {
#if STUDIO_WEBCAM
            return new UnityMicFeed(device);
#else
            throw new NotSupportedException();
#endif
        }
    }

#if STUDIO_WEBCAM
    sealed class UnityMicFeed : IVoiceFeed
    {
        const int Seconds = 2;
        readonly string device;
        readonly AudioClip clip;
        int position;
        double read;

        public int Rate => clip.frequency;
        public int Channels => clip.channels;
        public bool Alive => clip && Microphone.IsRecording(device);

        public UnityMicFeed(string device)
        {
            if (Microphone.devices.Count(d => d == device) != 1)
                throw new InvalidOperationException("Select one unique device");
            // End() would otherwise stop a recording that something else in this process owns.
            if (Microphone.IsRecording(device)) throw new InvalidOperationException("Device already in use");
            this.device = device;
            Microphone.GetDeviceCaps(device, out int min, out int max);
            // Both limits are zero when any rate is supported.
            int rate = max == 0 ? 48000 : Mathf.Clamp(48000, min, max);
            clip = Microphone.Start(device, true, Seconds, rate);
            if (!clip) throw new InvalidOperationException("Microphone unavailable");
            read = Time.realtimeSinceStartupAsDouble;
        }

        public bool Read(float[] buffer)
        {
            int frames = buffer.Length / clip.channels;
            int head = Microphone.GetPosition(device);
            double now = Time.realtimeSinceStartupAsDouble;
            // After a long editor stall the ring may have wrapped. Drop the backlog.
            if (now - read > Seconds * .75) position = head;
            read = now;
            int ready = (head - position + clip.samples) % clip.samples;
            if (ready < frames || !clip.GetData(buffer, position)) return false;
            position = (position + frames) % clip.samples;
            return true;
        }

        public void Dispose()
        {
            try { if (Microphone.IsRecording(device)) Microphone.End(device); }
            finally { if (clip) UnityEngine.Object.Destroy(clip); }
        }
    }
#endif
}
