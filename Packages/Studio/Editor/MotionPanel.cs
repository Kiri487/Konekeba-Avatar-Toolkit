using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // How the character stands and breathes while nothing else moves it.
    public sealed partial class StudioWindow
    {
        VisualElement motionPage;
        Label motionHint;
        readonly List<(HotkeySlot slot, Button card, Label name, Toggle breath, Toggle loop, Action<FaceSession> key)> moves =
            new List<(HotkeySlot, Button, Label, Toggle, Toggle, Action<FaceSession>)>();
        VisualElement motionList, motionPicker;
        Label motionNotice;
        int shownMotions = -1;
        // Movements of a file with several, waiting to be chosen.
        List<(string name, MotionClip clip)> foundMotions;
        Toggle stanceKeysOn;
        Slider breathDepth, breathRate;
        Toggle dozes;

        static string MotionHint => T("點選可切換。姿勢與呼吸依角色保存，按鍵與勾選由所有角色共用。");
        // In the order shown.
        static readonly (string title, (Stance stance, string name, string tooltip)[] group)[] StanceGroups =
        {
            ("站姿", new[]
            {
                (Stance.Flat, "雙腳平站", "模型預設站姿。"),
                (Stance.Natural, "自然站", "身體微側，雙手自然垂下。"),
                (Stance.HandOnHip, "單手插腰", "右手插腰，重心偏一側。"),
                (Stance.ArmsFolded, "雙手抱胸", "雙手在胸前交疊。")
            }),
            ("坐姿", new[]
            {
                (Stance.SitUpright, "端坐", "雙手放在大腿上。不包含椅子。"),
                (Stance.SitKneesIn, "併膝坐", "膝蓋靠攏，腳尖朝內。不包含椅子。"),
                (Stance.SitOpen, "開腳坐", "雙腳微開，穿短裙時可能走光。不包含椅子。"),
                (Stance.SitCrossed, "翹腳坐", "右腿疊左腿，雙手放在腿上。不包含椅子。")
            })
        };

        static string StanceName(Stance stance) => T(StanceGroups.SelectMany(g => g.group).First(s => s.stance == stance).name);

        void BuildMotion(VisualElement page)
        {
            motionHint = Text(page, "", "hint");
            motionHint.name = "motion-hint";
            BuildLiveMotion(page);
            motionPage = Add(page, "settings");
            Text(motionPage, T("姿勢"), "heading");
            stanceKeysOn = KeySwitch(motionPage, T("啟用動作快捷鍵"), "stance-keys-on", v => preview.StanceKeysEnabled = v);
            MoveTitles(T("名稱"), false);
            moves.Clear();
            shownMotions = -1;
            foundMotions = null;
            foreach (var (title, group) in StanceGroups)
            {
                Text(motionPage, T(title), "option-title");
                var list = Add(motionPage, "entries");
                foreach (var stance in group)
                    Move(list, stance.stance, "stand-" + (int)stance.stance, T(stance.name), T(stance.tooltip), () => preview.SetStance(stance.stance));
            }
            Text(motionPage, T("自訂動作"), "heading");
            // An empty list would look like lost movements.
            Await(motionPage, T("載入角色後會顯示。"));
            // Named again, since the first names are out of sight here.
            MoveTitles(T("名稱"), true).AddToClassList("model-only");
            motionList = Add(motionPage, "entries");
            motionList.AddToClassList("model-only");
            motionList.name = "motions";
            var add = ActionButton(Add(motionPage, "slot"), T("＋ 匯入動作"), "motion-import", ImportMotion);
            add.parent.AddToClassList("entry");
            add.parent.AddToClassList("model-only");
            add.AddToClassList("empty");
            add.tooltip = T("選擇人形 FBX 動作檔。");
            motionNotice = Text(motionPage, "", "description");
            motionNotice.name = "motion-notice";
            motionPicker = Add(motionPage, "motion-picker");
            var breathing = Add(motionPage, "title");
            breathing.name = "breath-title";
            Text(breathing, T("呼吸"), "heading");
            ResetButton(breathing, "breath-reset", () =>
            {
                Breathing now = preview.Breathing, usual = new Breathing();
                return now.depth != usual.depth || now.rate != usual.rate;
            }, () =>
            {
                var usual = new Breathing();
                if (Dressing) preview.SetBreathing(usual.depth, usual.rate);
                RefreshSettings();
                RefreshMotion(true);
            });
            Await(motionPage);
            var tells = Text(motionPage, T("手部追蹤時會暫停呼吸。"), "description");
            tells.name = "breath-hint";
            tells.AddToClassList("model-only");
            breathDepth = Breath(T("幅度（%）"), "breath-depth", 0, Breathing.MaxDepth, T("設為 0 可停用。"));
            breathRate = Breath(T("速度（次／分）"), "breath-rate", Breathing.MinRate, Breathing.MaxRate, T("放鬆時約為 12 到 18 次。"));
            Text(motionPage, T("離席"), "heading");
            Await(motionPage);
            dozes = new Toggle { text = T("離席時閉眼"), name = "doze" };
            dozes.AddToClassList("model-only");
            dozes.tooltip = T("約 3 秒未偵測到臉部時會閉眼，說話或手入鏡時除外。");
            dozes.RegisterValueChangedCallback(e => { if (Dressing) preview.SetDoze(e.newValue); });
            motionPage.Add(dozes);
            TellMotion(null);
        }

        // The poses of the program always last, so only the others can be looped.
        VisualElement MoveTitles(string name, bool loops)
        {
            var titles = Add(motionPage, "entry-titles");
            titles.AddToClassList("moves");
            Text(titles, name, "entry-name");
            Text(titles, T("呼吸"), "entry-tick").tooltip = BreathTip;
            Text(titles, loops ? T("循環") : "", "entry-tick").tooltip = loops ? LoopTip : "";
            Text(titles, T("按鍵"), "entry-key");
            return titles;
        }

        static string BreathTip => T("播放時加上呼吸。\n幅度與速度可在下方調整。");
        static string LoopTip => T("持續播放，適合姿勢、待機與舞蹈。\n未勾選時，播放一次後會恢復原姿勢。");

        void TellMotion(string text)
        {
            motionNotice.text = text ?? "";
            motionNotice.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        void ImportMotion()
        {
            if (!Dressing) return;
            foundMotions = null;
            TellMotion(null);
            var file = MotionFiles.Pick();
            if (!string.IsNullOrEmpty(file))
            {
                try
                {
                    var found = MotionFiles.Read(file);
                    if (found.Count > 1) foundMotions = found;
                    else AddMotion(found[0]);
                }
                catch (InvalidDataException e) { TellMotion(e.Message); }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogException(e);
                    TellMotion(T("無法匯入這個檔案，請查看 Console。"));
                }
            }
            ShowFoundMotions();
            RefreshMotion(true);
        }

        void AddMotion((string name, MotionClip clip) found)
        {
            var made = preview.AddMotion(found.name, found.clip);
            TellMotion(made == null ? T("動作檔無法保存，請檢查磁碟空間與資料夾權限。") : F("已加入「{0}」。姿勢或待機請勾選「循環」。", made.name));
        }

        // One button for each movement of the file.
        void ShowFoundMotions()
        {
            motionPicker.Clear();
            if (foundMotions == null) return;
            Text(motionPicker, F("共有 {0} 個動作，點選可加入。", foundMotions.Count), "description");
            var choices = Add(motionPicker, "motion-choices");
            for (int i = 0; i < foundMotions.Count; i++)
            {
                var found = foundMotions[i];
                Button button = null;
                button = ActionButton(choices, found.name, "motion-choice-" + i, () =>
                {
                    if (!Dressing) return;
                    AddMotion(found);
                    button.SetEnabled(false);
                    RefreshMotion(true);
                });
            }
            ActionButton(motionPicker, T("完成"), "motion-choices-done", () =>
            {
                foundMotions = null;
                TellMotion(null);
                ShowFoundMotions();
            });
        }

        void RebuildMotions()
        {
            motionList.Clear();
            moves.RemoveAll(m => m.slot.Motion != null);
            for (int i = 0; i < preview.Motions.Count; i++)
            {
                var entry = preview.Motions[i];
                string id = "motion-" + i;
                var line = Move(motionList, entry, id, entry.name, entry.name + T("\n點兩下改名"), () =>
                {
                    if (!preview.Play(entry)) TellMotion(F("「{0}」的檔案遺失或損壞，請移除後重新匯入。", entry.name));
                });
                var (_, card, name, _, _, _) = moves[moves.Count - 1];
                card.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.clickCount != 2 || !Dressing) return;
                    Rename(line, id + "-field", entry.name, value => preview.Rename(entry, value));
                    renaming.PlaceInFront(name);
                    name.style.display = DisplayStyle.None;
                });
                RemoveButton(line, id + "-remove", F("移除動作「{0}」？\n所有角色都將無法使用，需重新匯入。", entry.name), null, () => preview.Remove(entry));
            }
        }

        // One line each: the name switches to it, and beside it are its settings.
        VisualElement Move(VisualElement list, HotkeySlot slot, string id, string title, string tooltip, Action choose)
        {
            Entry(list, out var line).AddToClassList("pose");
            var card = ActionButton(line, "", id, () =>
            {
                if (Dressing) choose();
                RefreshMotion(true);
            });
            card.AddToClassList("card");
            card.tooltip = tooltip;
            var name = new Label(title) { pickingMode = PickingMode.Ignore };
            foreach (var style in new[] { "command", "caption" }) name.AddToClassList(style);
            line.Add(name);
            Toggle Tick(string part, string tip, Action<bool> write)
            {
                var cell = Add(line, "tick");
                var toggle = new Toggle { name = id + part, tooltip = tip };
                toggle.RegisterValueChangedCallback(e =>
                {
                    e.StopPropagation();
                    if (Dressing) write(e.newValue);
                    RefreshMotion(true);
                });
                cell.Add(toggle);
                return toggle;
            }
            var breath = Tick("-breath", BreathTip, on => preview.SetBreathes(slot, on));
            Toggle loop = null;
            // The poses of the program always last.
            if (slot.Motion != null) loop = Tick("-loop", LoopTip, on => preview.SetLoop(slot.Motion, on));
            else Add(line, "tick").pickingMode = PickingMode.Ignore;
            var key = BuildKey(Add(line, "key-row"), id, slot, true);
            if (slot.Motion == null) Add(line, "entry-rest").pickingMode = PickingMode.Ignore;
            moves.Add((slot, card, name, breath, loop, key));
            return line;
        }

        string MotionProblems() =>
            (Dressing && preview.MotionsNotSaved ? T("\n動作清單無法保存，重新開啟後變更會遺失。") : "") + SaveProblem();

        void RefreshMotionKeys()
        {
            if (motionPage != null && !Dressing)
            {
                stanceKeysOn.SetValueWithoutNotify(!Daily.stanceKeysOff);
                foreach (var move in moves)
                    if (move.slot.Stance is Stance stance)
                    {
                        move.key(null);
                        move.breath.SetValueWithoutNotify(!Saved.still.Contains(stance));
                    }
            }
            if (motionPage == null || !Current || preview.WornCharacter == null) return;
            stanceKeysOn.SetValueWithoutNotify(preview.StanceKeysEnabled);
            foreach (var (_, _, _, _, _, key) in moves) key(boundSession);
            var taken = moves.Where(m => preview.StateOf(m.slot) == HotkeyState.Taken)
                .Select(m => preview.HotkeyFor(m.slot).ToString()).ToArray();
            motionHint.text = (hotkeyNotice is (HotkeySlot about, string problem) && about.OfBody ? problem :
                reading?.OfBody == true ? T("請按下按鍵，或按 Esc 取消。") :
                taken.Length > 0 ? F("{0} 已被其他程式使用，請改鍵。", string.Join(T("、"), taken)) : MotionHint) + MotionProblems();
        }

        Slider Breath(string title, string id, float low, float high, string tooltip)
        {
            var slider = new Slider(title, low, high) { name = id, showInputField = true, tooltip = tooltip };
            slider.AddToClassList("shape");
            slider.AddToClassList("model-only");
            slider.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) preview.SetBreathing(breathDepth.value, breathRate.value);
            });
            motionPage.Add(slider);
            return slider;
        }

        void RefreshMotion(bool playing)
        {
            if (motionPage == null) return;
            bool ready = Dressing && !preview.Loading && preview.WornCharacter != null;
            motionPage.SetEnabled(ready);
            motionHint.text = !playing ? PressPlay + T("。") : !Dressing ? NoScene :
                preview.Loading ? T("正在載入模型…") : !ready ? T("請先到「衣櫃」選擇角色。") : MotionHint;
            motionHint.text += MotionProblems();
            // Not while a line is waiting for a key or a name.
            if (ready && shownMotions != preview.MotionsVersion && !Busy && reading == null)
            {
                shownMotions = preview.MotionsVersion;
                RebuildMotions();
            }
            foreach (var (slot, card, name, breath, loop, _) in moves)
            {
                bool on = ready && (slot.Motion != null ? preview.Moving == slot.Motion : preview.Moving == null && preview.Stance == slot.Stance);
                card.EnableInClassList("live", on);
                name.EnableInClassList("live", on);
                if (!ready) continue;
                breath.SetValueWithoutNotify(preview.Breathes(slot));
                loop?.SetValueWithoutNotify(slot.Motion.loop);
            }
            RefreshMotionKeys();
            if (!ready) return;
            var now = preview.Breathing;
            breathDepth.SetValueWithoutNotify(now.depth);
            breathRate.SetValueWithoutNotify(now.rate);
            dozes.SetValueWithoutNotify(preview.Dozes);
        }
    }
}
