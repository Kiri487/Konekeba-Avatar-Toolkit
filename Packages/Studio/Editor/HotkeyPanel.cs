using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        // In the order of HotkeyAction.
        static readonly string[] HotkeyNames = { "畫面：全身", "畫面：半身", "畫面：特寫", "暫停追蹤", "坐姿置中", "隱藏角色" };
        HotkeySlot? reading;
        AvatarPreview suspended;
        // The last problem, and the key it is about.
        (HotkeySlot slot, string text)? hotkeyNotice;

        string SlotName(HotkeySlot slot)
        {
            if (slot.Action is HotkeyAction action) return T(HotkeyNames[(int)action]);
            if (slot.Stance is Stance stance) return T("動作 ") + StanceName(stance);
            if (slot.Motion != null) return T("動作 ") + slot.Motion.name;
            if (slot.Expression == null) return T("取消所有表情");
            // It may belong to a character that is not shown.
            var owner = preview.Characters.FirstOrDefault(c => c.expressions.Contains(slot.Expression));
            return T("表情 ") + slot.Expression.name + (owner == null || owner == preview.WornCharacter ? "" : F("（{0}）", owner.name));
        }

        // The switch stays on the page where its keys are set.
        Toggle KeySwitch(VisualElement page, string title, string id, Action<bool> write)
        {
            var toggle = new Toggle { text = title, name = id };
            toggle.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) write(e.newValue);
                RefreshKeys();
            });
            page.Add(toggle);
            return toggle;
        }

        void BuildHotkeys()
        {
            StopReading();
            hotkeyNotice = null;
            var group = Add(settingsBody, "live-part");
            Text(group, T("快捷鍵"), "part");
            Text(group, T("開始使用後，遊戲中也可使用。表情與動作的按鍵請到各自頁面設定。"), "description");
            int first = syncSettings.Count;
            Switch(group, T("啟用直播快捷鍵"), "hotkeys-on", s => Daily.hotkeysOn, (s,v) => preview.HotkeysEnabled = v);
            for (int i = 0; i < Hotkey.Count; i++) BuildHotkey(group, (HotkeyAction)i);
            syncSaved.AddRange(syncSettings.Skip(first));
            var note = Text(group, "", "mapping-state");
            note.name = "hotkey-note";
            syncSettings.Add(s =>
            {
                var taken = Enumerable.Range(0, Hotkey.Count)
                    .Where(i => preview.StateOf((HotkeyAction)i) == HotkeyState.Taken).Select(i => T(HotkeyNames[i])).ToArray();
                note.text = hotkeyNotice?.slot.Action != null ? hotkeyNotice?.text : (taken.Length > 0 ?
                    F("「{0}」的按鍵已被其他程式使用，請改鍵。", string.Join(T("、"), taken)) : "");
            });
            ResetButton(group, "hotkeys-reset", () => preview.HotkeysChanged, () =>
                ConfirmSettings(T("將直播快捷鍵恢復預設？"), s =>
                {
                    hotkeyNotice = null;
                    preview.ResetHotkeys();
                }));
        }

        void BuildHotkey(VisualElement group, HotkeyAction action)
        {
            string id = "hotkey-" + (int)action;
            var row = Add(group, "controls");
            row.AddToClassList("hotkey");
            Switch(row, T(HotkeyNames[(int)action]), id, s => !AvatarPreview.HotkeyIn(Daily, action).off, (s,v) =>
            {
                var next = preview.HotkeyFor(action);
                next.off = !v;
                preview.SetHotkey(action, next, out _);
            });
            syncSettings.Add(BuildKey(row, id, action));
        }

        // The button that shows and reads a key, and one to clear it. Returns what keeps them up to date.
        Action<FaceSession> BuildKey(VisualElement row, string id, HotkeySlot slot, bool card = false)
        {
            bool Reading() => reading?.Equals(slot) == true;
            Button key = null;
            key = ActionButton(row, "", id + "-key", () => StartReading(slot, key));
            if (card) key.AddToClassList("key-box");
            // Read before the page or the Editor can use the keys for navigation or shortcuts.
            key.RegisterCallback<KeyDownEvent>(e => { if (Reading()) Read(e); }, TrickleDown.TrickleDown);
            key.RegisterCallback<BlurEvent>(e => { if (Reading()) StopReading(); });
            var clear = ActionButton(row, "×", id + "-clear", () =>
            {
                StopReading();
                hotkeyNotice = null;
                if (Current) preview.SetHotkey(slot, default, out _);
                RefreshKeys();
            });
            clear.AddToClassList("remove");
            clear.tooltip = T("清除按鍵");
            return s =>
            {
                var hotkey = AvatarPreview.HotkeyIn(Daily, slot);
                key.text = Reading() ? card ? T("請按下按鍵…") : T("請按新按鍵") : hotkey.key == 0 ? card ? T("＋ 設定按鍵") : T("未設定") : hotkey.ToString();
                key.tooltip = Reading() ? T("按 Esc 取消") : hotkey.key == 0 ? T("按一下設定") : hotkey + T("，按一下改鍵");
                key.EnableInClassList("live", Reading());
                clear.SetEnabled(hotkey.key != 0);
                // Keeps its place, so that the keys stay below each other.
                clear.style.visibility = hotkey.key != 0 ? Visibility.Visible : Visibility.Hidden;
                if (!card) return;
                clear.style.display = hotkey.key != 0 && !Reading() ? DisplayStyle.Flex : DisplayStyle.None;
                key.EnableInClassList("unset", hotkey.key == 0);
                key.EnableInClassList("idle", hotkey.key != 0 && Dressing && !preview.HotkeysSuspended && preview.StateOf(slot) != HotkeyState.Ready);
            };
        }

        void RefreshKeys()
        {
            RefreshSettings();
            RefreshExpressionKeys();
            RefreshMotionKeys();
        }

        void StartReading(HotkeySlot slot, Button key)
        {
            if (!Current) return;
            bool cancel = reading?.Equals(slot) == true;
            StopReading();
            hotkeyNotice = null;
            if (!cancel)
            {
                reading = slot;
                suspended = preview;
                suspended.HotkeysSuspended = true;
                key.Focus();
            }
            RefreshKeys();
        }

        void StopReading()
        {
            reading = null;
            if (suspended) suspended.HotkeysSuspended = false;
            suspended = null;
        }

        void Read(KeyDownEvent e)
        {
            e.StopImmediatePropagation();
            e.PreventDefault();
            if (!Current || e.keyCode == KeyCode.None || Modifiers.Contains(e.keyCode)) return;
            var slot = reading.Value;
            hotkeyNotice = null;
            if (e.keyCode != KeyCode.Escape)
            {
                int held = (e.ctrlKey ? Hotkey.Control : 0) | (e.altKey ? Hotkey.Alt : 0) | (e.shiftKey ? Hotkey.Shift : 0);
                if (!Hotkey.TryCreate(e.keyCode, held, out var next))
                {
                    hotkeyNotice = (slot, T("請使用 F 鍵或數字鍵盤的數字，其他按鍵需搭配 Ctrl、Alt、Shift 至少兩個。"));
                    RefreshKeys();
                    return;
                }
                if (!preview.SetHotkey(slot, next, out var owner))
                {
                    hotkeyNotice = (slot, F("{0} 已用於「{1}」。", next, SlotName(owner)));
                    RefreshKeys();
                    return;
                }
            }
            StopReading();
            RefreshKeys();
        }

        static readonly HashSet<KeyCode> Modifiers = new HashSet<KeyCode>
        {
            KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.AltGr,
            KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftWindows, KeyCode.RightWindows
        };
    }
}
