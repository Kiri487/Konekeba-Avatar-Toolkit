using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Studio.Validation
{
    public interface IHotkeySource : IDisposable
    {
        // False when another program already owns the key.
        bool Registered(int index);
        // True once per press.
        bool Pressed(int index);
        // While the key is down, whatever happened to its modifiers.
        bool Held(int index);
    }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    // Hotkeys that also work while a game is in front. Combinations are registered, so no other program sees them.
    // Windows delivers those to the thread that registered them, so a separate one waits for messages.
    // A key of its own would be missing everywhere else, so it is only watched and still reaches other programs.
    // Besides the chosen keys, only the modifiers are looked at.
    public sealed class WindowsHotkeys : IHotkeySource
    {
        const uint HotkeyMessage = 0x312, Quit = 0x12, Timer = 0x113, NoRepeat = 0x4000;
        readonly Hotkey[] keys;
        readonly bool[] registered, down;
        readonly long[] pressed;
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        uint threadId;
        bool disposed;

        public WindowsHotkeys(Hotkey[] keys)
        {
            this.keys = (Hotkey[])keys.Clone();
            registered = new bool[keys.Length];
            down = new bool[keys.Length];
            pressed = new long[keys.Length];
            thread = new Thread(Listen) { IsBackground = true, Name = "Studio hotkeys" };
            thread.Start();
            ready.Wait();
        }

        public bool Registered(int index) => registered[index];

        public bool Pressed(int index)
        {
            long at = Interlocked.Exchange(ref pressed[index], 0);
            // A press from before a pause or a long stall must not act later.
            return at != 0 && Stopwatch.GetTimestamp() - at < Stopwatch.Frequency;
        }

        public bool Held(int index) => registered[index] && IsDown(keys[index].key);

        static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        bool Alone(int index) => keys[index].Active && keys[index].modifiers == 0;

        void Watch()
        {
            // Shift, Ctrl, Alt and both Windows keys: Alt+F4 is not F4.
            bool held = IsDown(0x10) || IsDown(0x11) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C);
            for (int i = 0; i < keys.Length; i++)
            {
                if (!Alone(i)) continue;
                bool now = IsDown(keys[i].key);
                if (now && !down[i] && !held) Interlocked.Exchange(ref pressed[i], Stopwatch.GetTimestamp());
                down[i] = now;
            }
        }

        void Listen()
        {
            bool watch = false;
            var timer = IntPtr.Zero;
            try
            {
                threadId = GetCurrentThreadId();
                // Creates the message queue, so that Dispose can always reach it.
                PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
                for (int i = 0; i < keys.Length; i++)
                {
                    // One that is still down from being chosen does not count as pressed.
                    if (Alone(i)) { registered[i] = watch = true; down[i] = IsDown(keys[i].key); }
                    else registered[i] = keys[i].Active &&
                        RegisterHotKey(IntPtr.Zero, i, (uint)keys[i].modifiers | NoRepeat, (uint)keys[i].key);
                }
                if (watch) timer = SetTimer(IntPtr.Zero, IntPtr.Zero, 10, IntPtr.Zero);
            }
            finally { ready.Set(); }
            while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                if (message.type == Timer) { Watch(); continue; }
                int index = (int)message.id;
                if (message.type == HotkeyMessage && (uint)index < (uint)pressed.Length)
                    Interlocked.Exchange(ref pressed[index], Stopwatch.GetTimestamp());
            }
            if (timer != IntPtr.Zero) KillTimer(IntPtr.Zero, timer);
            for (int i = 0; i < keys.Length; i++)
                if (registered[i] && !Alone(i)) UnregisterHotKey(IntPtr.Zero, i);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            PostThreadMessage(threadId, Quit, IntPtr.Zero, IntPtr.Zero);
            thread.Join();
            ready.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Message
        {
            public IntPtr window;
            public uint type;
            public IntPtr id, detail;
            public uint time;
            public int x, y;
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr callback);
        [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, IntPtr id);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll", EntryPoint = "GetMessageW")] static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);
        [DllImport("user32.dll", EntryPoint = "PeekMessageW")] static extern bool PeekMessage(out Message message, IntPtr window, uint min, uint max, uint remove);
        [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] static extern bool PostThreadMessage(uint thread, uint type, IntPtr id, IntPtr detail);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    }
#endif
}
