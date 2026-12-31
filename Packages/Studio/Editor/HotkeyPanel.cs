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
        // In the order of HotkeyAction, after the framings.
        static readonly string[] HotkeyNames = { "暫停追蹤", "坐姿置中", "隱藏角色" };
        // Rows of the added framings.
        readonly List<Action<FaceSession>> syncShotKeys = new List<Action<FaceSession>>();

        string ActionName(HotkeyAction action) => action < HotkeyAction.Pause ? F("畫面：{0}", ShotName((int)action + 1)) :
            T(HotkeyNames[action - HotkeyAction.Pause]);
        HotkeySlot? reading;
        AvatarPreview suspended;
        // The last problem, and the key it is about.
        (HotkeySlot slot, string text)? hotkeyNotice;

        string SlotName(HotkeySlot slot)
        {
            if (slot.Action is HotkeyAction action) return ActionName(action);
            if (slot.Shot != null) return F("畫面：{0}", slot.Shot.name);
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
            return TickBox(page, title, id, on =>
            {
                if (Dressing) write(on);
                RefreshKeys();
            });
        }

        bool hotkeysOpen;

        void BuildHotkeys(VisualElement page)
        {
            StopReading();
            hotkeyNotice = null;
            var fold = Group(page, T("快捷鍵"), hotkeysOpen);
            fold.name = "live-hotkeys";
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target != fold) return;
                hotkeysOpen = e.newValue;
                if (e.newValue) return;
                StopReading();
                RefreshKeys();
            });
            var group = SettingsBody(fold);
            Text(group, T("開始使用後，遊戲中也可使用。表情與動作的按鍵請到各自頁面設定。"), "description");
            int first = syncSettings.Count;
            Switch(group, T("啟用直播快捷鍵"), "hotkeys-on", s => Daily.hotkeysOn, (s,v) => preview.HotkeysEnabled = v);
            for (int i = 0; i < Hotkey.Count; i++)
            {
                if ((HotkeyAction)i == HotkeyAction.Pause) BuildShotKeys(group);
                BuildHotkey(group, "hotkey-" + i, (HotkeyAction)i, syncSettings);
            }
            syncSaved.AddRange(syncSettings.Skip(first));
            var note = Text(group, "", "mapping-state");
            note.name = "hotkey-note";
            syncSettings.Add(s =>
            {
                var taken = Enumerable.Range(0, Hotkey.Count).Select(i => (HotkeySlot)(HotkeyAction)i)
                    .Concat(AvatarPreview.MoreShots(Daily).Select(x => (HotkeySlot)x))
                    .Where(x => preview.StateOf(x) == HotkeyState.Taken).Select(SlotName).ToArray();
                note.text = hotkeyNotice?.slot.OfLive == true ? hotkeyNotice?.text : (taken.Length > 0 ?
                    F("「{0}」的按鍵已被其他程式使用，請更換按鍵。", string.Join(T("、"), taken)) : "");
            });
            ResetButton(fold, "hotkeys-reset", () => preview.HotkeysChanged, () =>
                ConfirmSettings(T("將直播快捷鍵恢復預設？"), s =>
                {
                    hotkeyNotice = null;
                    preview.ResetHotkeys();
                }));
        }

        void BuildHotkey(VisualElement group, string id, HotkeySlot slot, List<Action<FaceSession>> syncs)
        {
            var row = Add(group, "controls");
            row.AddToClassList("hotkey");
            var toggle = TickBox(row, "", id, on =>
            {
                if (!Current) return;
                var next = preview.HotkeyFor(slot);
                next.off = !on;
                preview.SetHotkey(slot, next, out _);
            });
            syncs.Add(s =>
            {
                // Framings can be renamed.
                toggle.text = SlotName(slot);
                toggle.SetValueWithoutNotify(!AvatarPreview.HotkeyIn(Daily, slot).off);
            });
            syncs.Add(BuildKey(Add(row, "key-row"), id, slot));
        }

        // Below the usual framings, and drawn again whenever one is added or removed.
        void BuildShotKeys(VisualElement group)
        {
            var place = Add(group, "shot-keys");
            place.name = "shot-keys";
            ShotSlot[] drawn = null;
            syncShotKeys.Clear();
            syncSettings.Add(s =>
            {
                var now = AvatarPreview.MoreShots(Daily);
                if (drawn == null || !drawn.SequenceEqual(now)) Redraw(now);
                foreach (var sync in syncShotKeys) sync(s);
            });

            void Redraw(IReadOnlyList<ShotSlot> now)
            {
                if (reading?.Shot != null) StopReading();
                drawn = now.ToArray();
                place.Clear();
                syncShotKeys.Clear();
                foreach (var slot in drawn) BuildHotkey(place, "hotkey-shot-" + slot.id, slot, syncShotKeys);
            }
        }

        // The button that shows and reads a key, and one to clear it. Returns what keeps them up to date.
        Action<FaceSession> BuildKey(VisualElement row, string id, HotkeySlot slot)
        {
            bool Reading() => reading?.Equals(slot) == true;
            Button key = null;
            key = ActionButton(row, "", id + "-key", () => StartReading(slot, key), true);
            key.AddToClassList("key-box");
            // Read before the page or the Editor can use the keys for navigation or shortcuts.
            key.RegisterCallback<KeyDownEvent>(e => { if (Reading()) Read(e); }, TrickleDown.TrickleDown);
            key.RegisterCallback<BlurEvent>(e => { if (Reading()) StopReading(); });
            var clear = Cross(row, id + "-clear", T("清除按鍵"), () =>
            {
                StopReading();
                hotkeyNotice = null;
                if (Current) preview.SetHotkey(slot, default, out _);
                RefreshKeys();
            });
            return s =>
            {
                var hotkey = AvatarPreview.HotkeyIn(Daily, slot);
                key.text = Reading() ? T("請按下按鍵…") : hotkey.key == 0 ? T("＋ 設定按鍵") : hotkey.ToString();
                key.tooltip = Reading() ? T("按 Esc 取消") : hotkey.key == 0 ? T("點選可設定") : hotkey + T("，點選可更換按鍵");
                key.EnableInClassList("live", Reading());
                key.EnableInClassList("unset", hotkey.key == 0 && !Reading());
                clear.SetEnabled(hotkey.key != 0);
                // Keeps its place, so that the keys stay below each other.
                clear.style.visibility = hotkey.key != 0 && !Reading() ? Visibility.Visible : Visibility.Hidden;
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
