using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    public enum HotkeyState { Off, Ready, Taken }

    // Hotkeys exist only while the preview runs. Actions share theirs between all models and start switched off.
    // Expressions have their own for each character, which work once chosen. So do stances, for all characters alike.
    public partial class AvatarPreview
    {
        IHotkeySource hotkeySource;
        bool hotkeysSuspended;
        // In the order in which the keys were registered, and for whom.
        readonly List<HotkeySlot> hotkeySlots = new List<HotkeySlot>();
        Character hotkeyCharacter;
        // Expressions held by their key, and what each of them replaced.
        readonly Dictionary<Expression, Expression> held = new Dictionary<Expression, Expression>();

        protected virtual IHotkeySource OpenHotkeys(Hotkey[] keys)
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            return new WindowsHotkeys(keys);
#else
            return null;
#endif
        }

        public bool HotkeysEnabled
        {
            get => daily.hotkeysOn;
            set
            {
                if (store == null || value == daily.hotkeysOn) return;
                daily.hotkeysOn = value;
                SaveHotkeys();
            }
        }

        public bool ExpressionKeysEnabled
        {
            get => !daily.expressionKeysOff;
            set
            {
                if (store == null || value == ExpressionKeysEnabled) return;
                daily.expressionKeysOff = !value;
                SaveHotkeys();
            }
        }

        public bool StanceKeysEnabled
        {
            get => !daily.stanceKeysOff;
            set
            {
                if (store == null || value == StanceKeysEnabled) return;
                daily.stanceKeysOff = !value;
                SaveHotkeys();
            }
        }

        // What is registered: nothing for a key that is switched off.
        Hotkey LiveKey(HotkeySlot slot) =>
            (slot.OfLive ? HotkeysEnabled : slot.OfBody ? StanceKeysEnabled : ExpressionKeysEnabled) ? HotkeyFor(slot) : default;

        IEnumerable<HotkeySlot> BodySlots => ((Stance[])Enum.GetValues(typeof(Stance))).Select(s => (HotkeySlot)s)
            .Concat(motions.entries.Select(e => (HotkeySlot)e));

        // Lets the settings page read a key that is currently registered.
        public bool HotkeysSuspended
        {
            get => hotkeysSuspended;
            set
            {
                if (value == hotkeysSuspended) return;
                hotkeysSuspended = value;
                ApplyHotkeys();
            }
        }

        public Hotkey HotkeyFor(HotkeySlot slot) => HotkeyIn(daily, slot);
        public static Hotkey HotkeyIn(DailySettings daily, HotkeySlot slot) => slot.Shot != null ? slot.Shot.key : slot.Expression != null ? slot.Expression.key : slot.Motion != null ? slot.Motion.key :
            slot.Action is HotkeyAction action ? Hotkey.Restore(daily.hotkeys)[(int)action] :
            slot.Stance is Stance stance ? Hotkey.RestoreStances(daily.stanceKeys)[(int)stance] : daily.noExpression;

        public HotkeyState StateOf(HotkeySlot slot)
        {
            int index = hotkeySource == null || !LiveKey(slot).Active ? -1 : hotkeySlots.IndexOf(slot);
            return index < 0 ? HotkeyState.Off : hotkeySource.Registered(index) ? HotkeyState.Ready : HotkeyState.Taken;
        }

        // Keys of an expression only meet those of the same character. The others are always there.
        IEnumerable<HotkeySlot> Meeting(HotkeySlot slot) => Enumerable.Range(0, Hotkey.Count).Select(i => (HotkeySlot)(HotkeyAction)i)
            .Append(HotkeySlot.NoExpression).Concat(BodySlots).Concat(MoreShots(daily).Select(s => (HotkeySlot)s))
            .Concat((slot.Expression != null ? Expressions : wardrobe.characters.SelectMany(c => c.expressions)).Select(e => (HotkeySlot)e))
            .Where(s => !s.Equals(slot));

        // Fails when something else uses the key, which is then returned in owner.
        public bool SetHotkey(HotkeySlot slot, Hotkey key, out HotkeySlot owner)
        {
            owner = slot;
            if (store == null || !key.Valid() || (slot.Expression != null && !Expressions.Contains(slot.Expression)) ||
                (slot.Motion != null && !motions.entries.Contains(slot.Motion)) ||
                (slot.Shot != null && !MoreShots(daily).Contains(slot.Shot))) return false;
            if (key.key != 0)
                foreach (var other in Meeting(slot))
                    if (HotkeyFor(other).Same(key)) { owner = other; return false; }
            if (slot.Expression != null)
            {
                slot.Expression.key = key;
                SaveWardrobe();
                ApplyHotkeys();
                return true;
            }
            if (slot.Motion != null)
            {
                slot.Motion.key = key;
                SaveMotions();
                ApplyHotkeys();
                return true;
            }
            if (slot.Shot != null) slot.Shot.key = key;
            else if (slot.Action is HotkeyAction action)
            {
                daily.hotkeys = (Hotkey[])Hotkey.Restore(daily.hotkeys).Clone();
                daily.hotkeys[(int)action] = key;
            }
            else if (slot.Stance is Stance stance)
            {
                daily.stanceKeys = Hotkey.RestoreStances(daily.stanceKeys);
                daily.stanceKeys[(int)stance] = key;
            }
            else daily.noExpression = key;
            SaveHotkeys();
            return true;
        }

        // On only while its key is down, instead of switching with each press.
        public void SetHold(Expression expression, bool hold)
        {
            if (!Expressions.Contains(expression) || expression.hold == hold) return;
            expression.hold = hold;
            SaveWardrobe();
        }

        public void ResetHotkeys()
        {
            if (store == null) return;
            daily.hotkeys = UsualHotkeys();
            foreach (var shot in MoreShots(daily)) shot.key = default;
            SaveHotkeys();
        }

        // Expressions and stances keep the keys they were given.
        Hotkey[] UsualHotkeys() => Hotkey.Defaults.Select(k => HotkeyFor(HotkeySlot.NoExpression).Same(k) ||
            BodySlots.Any(s => HotkeyFor(s).Same(k)) ||
            wardrobe.characters.Exists(c => c.expressions.Exists(e => e.key.Same(k))) ? default : k).ToArray();

        public bool HotkeysChanged => store != null && (MoreShots(daily).Any(s => s.key.key != 0) || UsualHotkeys().Where((k, i) =>
            HotkeyFor((HotkeyAction)i).off != k.off || !HotkeyFor((HotkeyAction)i).Same(k)).Any());

        void SaveHotkeys()
        {
            PreferencesNotSaved = !store.SaveDaily(daily);
            ApplyHotkeys();
        }

        void ApplyHotkeys()
        {
            CloseHotkeys();
            hotkeyCharacter = worn.Character;
            if (!isActiveAndEnabled || store == null || hotkeysSuspended) return;
            // An action added later must not take a key that is already in use.
            var hide = HotkeyFor(HotkeyAction.Hide);
            if (hide.key != 0 && Meeting(HotkeyAction.Hide).Any(s => HotkeyFor(s).Same(hide)))
            {
                daily.hotkeys = (Hotkey[])Hotkey.Restore(daily.hotkeys).Clone();
                daily.hotkeys[(int)HotkeyAction.Hide] = default;
            }
            for (int i = 0; i < Hotkey.Count; i++) hotkeySlots.Add((HotkeyAction)i);
            hotkeySlots.Add(HotkeySlot.NoExpression);
            foreach (var expression in Expressions) hotkeySlots.Add(expression);
            hotkeySlots.AddRange(BodySlots);
            foreach (var shot in MoreShots(daily)) hotkeySlots.Add(shot);
            var keys = hotkeySlots.Select(LiveKey).ToArray();
            if (!keys.Any(k => k.Active)) return;
            try { hotkeySource = OpenHotkeys(keys); }
            catch (Exception ex) { Debug.LogWarning("Hotkeys unavailable: " + ex.GetType().Name, this); }
        }

        void CloseHotkeys()
        {
            hotkeySource?.Dispose();
            hotkeySource = null;
            hotkeySlots.Clear();
            // Nobody would notice the keys being let go.
            foreach (var expression in held.Keys.ToArray()) LetGo(expression);
        }

        void TickHotkeys()
        {
            if (hotkeyCharacter != worn.Character) ApplyHotkeys();
            if (hotkeySource == null) return;
            // Pressing one may close the source, for example by a change of the settings.
            var source = hotkeySource;
            for (int i = 0; i < hotkeySlots.Count && source == hotkeySource; i++)
            {
                var slot = hotkeySlots[i];
                if (source.Pressed(i) && model != null)
                {
                    if (slot.Shot != null) { if (Outputting) ShowShot(slot.Shot.id); }
                    else if (slot.Action is HotkeyAction action) Run(action);
                    else if (slot.Stance is Stance stance) SetStance(stance);
                    else if (slot.Motion != null) Play(slot.Motion);
                    else if (slot.Expression == null) ClearExpressions();
                    else if (slot.Expression.hold) Hold(slot.Expression);
                    else ShowExpression(slot.Expression, !IsOn(slot.Expression));
                }
                else if (slot.Expression != null && held.ContainsKey(slot.Expression) && !source.Held(i)) LetGo(slot.Expression);
            }
        }

        void Hold(Expression expression)
        {
            if (!Knows(expression) || held.ContainsKey(expression)) return;
            held[expression] = expression.layer ? null : mixer.On.LastOrDefault(e => e != expression && !e.layer);
            // What the face switched on comes back by itself.
            if (held[expression] == recognized) held[expression] = null;
            ShowExpression(expression, true);
        }

        // What it replaced returns, unless something else was chosen meanwhile.
        void LetGo(Expression expression)
        {
            var before = held[expression];
            held.Remove(expression);
            foreach (var later in held.Keys.ToArray())
                if (held[later] == expression) held[later] = before;
            if (!IsOn(expression)) return;
            mixer.Set(expression, false);
            if (before != null && Expressions.Contains(before)) mixer.Set(before, true);
        }

        void Run(HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.Pause: TogglePause(); break;
                case HotkeyAction.Center: TrackingFace.CenterTorso(); break;
                case HotkeyAction.Hide: HideOutput(!OutputHidden); break;
                default: if (Outputting) ShowShot((int)action + 1); break;
            }
        }

        // Resumes only a camera that was started by hand, also when it was lost or did not come back.
        // A hotkey never opens one by itself, and stopping forgets the device.
        void TogglePause()
        {
            if (TrackingFace.Camera.Active) TrackingFace.PauseCamera();
            else StartTracking(TrackingFace.PausedDevice ?? TrackingFace.InputDevice, TrackingFace.Mode);
        }
    }
}
