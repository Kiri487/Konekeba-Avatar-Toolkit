using System;
using System.Collections.Generic;
using UnityEngine;

namespace Studio.Validation
{
    public enum HotkeyAction { FullBody, HalfBody, CloseUp, Pause, Center, Hide }

    // What a key does: a fixed action, an added framing, one stance or movement, one expression, or, without any, switching all expressions off.
    public readonly struct HotkeySlot : IEquatable<HotkeySlot>
    {
        public readonly HotkeyAction? Action;
        public readonly Stance? Stance;
        public readonly MotionEntry Motion;
        public readonly Expression Expression;
        public readonly ShotSlot Shot;
        public static readonly HotkeySlot NoExpression = default;

        public bool OfLive => Action != null || Shot != null;
        public bool OfExpressions => !OfLive && !OfBody;
        public bool OfBody => Stance != null || Motion != null;

        HotkeySlot(HotkeyAction? action, Stance? stance, MotionEntry motion, Expression expression, ShotSlot shot = null) =>
            (Action, Stance, Motion, Expression, Shot) = (action, stance, motion, expression, shot);
        public static implicit operator HotkeySlot(HotkeyAction action) => new HotkeySlot(action, null, null, null);
        public static implicit operator HotkeySlot(Stance stance) => new HotkeySlot(null, stance, null, null);
        public static implicit operator HotkeySlot(MotionEntry motion) => new HotkeySlot(null, null, motion, null);
        public static implicit operator HotkeySlot(Expression expression) => new HotkeySlot(null, null, null, expression);
        public static implicit operator HotkeySlot(ShotSlot shot) => new HotkeySlot(null, null, null, null, shot);
        public bool Equals(HotkeySlot other) => Action == other.Action && Stance == other.Stance && Motion == other.Motion && Expression == other.Expression && Shot == other.Shot;
        public override bool Equals(object other) => other is HotkeySlot slot && Equals(slot);
        public override int GetHashCode() => Action.GetHashCode() ^ (Stance.GetHashCode() << 8) ^ (Motion?.GetHashCode() ?? 0) ^ (Expression?.GetHashCode() ?? 0) ^ (Shot?.GetHashCode() ?? 0);
        public override string ToString() => Action?.ToString() ?? Stance?.ToString() ?? Motion?.name ?? Expression?.name ?? Shot?.name ?? nameof(NoExpression);
    }

    // A Windows virtual key with modifiers. No key means the action was cleared.
    [Serializable]
    public struct Hotkey
    {
        public const int Alt = 1, Control = 2, Shift = 4;
        public int key, modifiers;
        public bool off;

        public static readonly int Count = Enum.GetValues(typeof(HotkeyAction)).Length;
        static readonly Dictionary<int, string> Named = new Dictionary<int, string>
        {
            [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home", [0x25] = "←", [0x26] = "↑",
            [0x27] = "→", [0x28] = "↓", [0x2D] = "Insert", [0x2E] = "Delete"
        };

        public bool Active => key != 0 && !off;
        bool Function => key >= 0x70 && key <= 0x87;
        bool Letter => key >= 'A' && key <= 'Z' || key >= '0' && key <= '9';
        bool Pad => key >= 0x60 && key <= 0x69;

        // Only function keys and the number pad work alone. Others need two modifiers, so typing and copying keep working elsewhere.
        internal bool Valid()
        {
            if (key == 0) return modifiers == 0;
            int held = (modifiers & Alt) + (modifiers & Control) / Control + (modifiers & Shift) / Shift;
            return (uint)modifiers <= (Alt | Control | Shift) &&
                (Function || Pad || held >= 2 && (Letter || Named.ContainsKey(key)));
        }

        public bool Same(Hotkey other) => key == other.key && modifiers == other.modifiers;

        public static bool TryCreate(KeyCode code, int modifiers, out Hotkey hotkey)
        {
            hotkey = new Hotkey { key = VirtualKey(code), modifiers = modifiers };
            return hotkey.key != 0 && hotkey.Valid();
        }

        static int VirtualKey(KeyCode code)
        {
            if (code >= KeyCode.A && code <= KeyCode.Z) return 'A' + (code - KeyCode.A);
            if (code >= KeyCode.Alpha0 && code <= KeyCode.Alpha9) return '0' + (code - KeyCode.Alpha0);
            if (code >= KeyCode.Keypad0 && code <= KeyCode.Keypad9) return 0x60 + (code - KeyCode.Keypad0);
            if (code >= KeyCode.F1 && code <= KeyCode.F15) return 0x70 + (code - KeyCode.F1);
            switch (code)
            {
                case KeyCode.PageUp: return 0x21;
                case KeyCode.PageDown: return 0x22;
                case KeyCode.End: return 0x23;
                case KeyCode.Home: return 0x24;
                case KeyCode.LeftArrow: return 0x25;
                case KeyCode.UpArrow: return 0x26;
                case KeyCode.RightArrow: return 0x27;
                case KeyCode.DownArrow: return 0x28;
                case KeyCode.Insert: return 0x2D;
                case KeyCode.Delete: return 0x2E;
                default: return 0;
            }
        }

        public override string ToString()
        {
            if (key == 0) return "";
            string name = Function ? "F" + (key - 0x6F) : Pad ? "Num" + (key - 0x60) :
                Named.TryGetValue(key, out var text) ? text : ((char)key).ToString();
            return ((modifiers & Control) != 0 ? "Ctrl+" : "") + ((modifiers & Alt) != 0 ? "Alt+" : "") +
                ((modifiers & Shift) != 0 ? "Shift+" : "") + name;
        }

        public static Hotkey[] Defaults
        {
            get
            {
                Hotkey Key(char key) => new Hotkey { key = key, modifiers = Control | Alt };
                return new[] { Key('1'), Key('2'), Key('3'), Key('P'), Key('C'), Key('H') };
            }
        }

        internal static bool Valid(Hotkey[] keys)
        {
            if (keys?.Length != Count) return false;
            for (int i = 0; i < keys.Length; i++)
                for (int j = 0; j <= i; j++)
                    if (!keys[i].Valid() || (j < i && keys[i].key != 0 && keys[i].Same(keys[j]))) return false;
            return true;
        }

        // Older files have no keys. Damaged keys must not discard the other settings.
        // Actions are added over time, and the keys chosen before stay.
        public static Hotkey[] Restore(Hotkey[] saved)
        {
            if (saved?.Length > 0 && saved.Length < Count)
            {
                var keys = Defaults;
                for (int i = 0; i < keys.Length; i++)
                    if (i < saved.Length) keys[i] = saved[i];
                    else if (Array.Exists(saved, k => k.Same(keys[i]))) keys[i] = default;
                saved = keys;
            }
            return Valid(saved) ? saved : Defaults;
        }

        // One per stance, without any to begin with. Stances are added over time, and a damaged key loses only itself.
        internal static Hotkey[] RestoreStances(Hotkey[] saved)
        {
            var keys = new Hotkey[Enum.GetValues(typeof(Stance)).Length];
            for (int i = 0; i < keys.Length && i < saved?.Length; i++)
                if (saved[i].Valid() && (saved[i].key == 0 || !Array.Exists(keys, k => k.Same(saved[i])))) keys[i] = saved[i];
            return keys;
        }
    }
}
