using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;
using C = Studio.FaceChannel;

namespace Studio.Validation
{
    // Which shapes follow the camera, and how far.
    public sealed partial class StudioWindow
    {
        Foldout liveFold;
        VisualElement liveRows, livePicker;
        Button liveTune;
        Slider liveSmooth;
        bool liveOpen, liveMore, liveTuning;
        FaceMap liveMap;
        string livePicked;
        readonly List<Action> syncLive = new List<Action>();
        // How the sides related before both were moved, so that going through zero does not even them out.
        readonly Dictionary<LiveExpression, (float left, float right, float leftNow, float rightNow)> liveSides =
            new Dictionary<LiveExpression, (float, float, float, float)>();

        FaceRule LiveRule(C channel) => boundSession.Motion.Profile.rules[(int)channel];

        static string LiveName(LiveExpression part)
        {
            switch (part.Left)
            {
                case C.MouthSmileLeft: return T("微笑");
                case C.JawOpen: return T("張嘴|表情");
                case C.MouthPucker: return T("嘟嘴|表情");
                case C.BrowDownLeft: return T("皺眉");
                case C.EyeWideLeft: return T("睜眼");
                case C.EyeSquintLeft: return T("瞇眼");
                case C.EyeBlinkLeft: return T("閉眼");
            }
            if (!part.Sided) return ChannelName(part.Left);
            var name = F(ChannelNames[Array.IndexOf(ChannelNames, part.Id) + 1], "").Trim();
            return char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        void BuildLive(VisualElement page)
        {
            liveFold = Group(page, T("即時表情"), liveOpen);
            liveFold.name = "live-expressions";
            Explain(liveFold, T("追蹤時跟著臉部動作的形狀。形狀依模型保存，幅度依角色保存。"));
            liveFold.RegisterValueChangedCallback(e =>
            {
                if (e.target != liveFold) return;
                liveOpen = e.newValue;
                CloseLivePicker();
            });
            Await(liveFold);
            liveTune = TuneButton(liveFold, "live-tune", T("左右分開調整。"), () =>
            {
                liveTuning = !liveTuning;
                RedrawLive();
            });
            var titles = Add(liveFold, "live-row");
            titles.AddToClassList("live-titles");
            titles.AddToClassList("model-only");
            Text(titles, T("部位"), "live-name");
            Text(titles, T("形狀"), "live-shape");
            Text(titles, T("幅度（%）|表情"), "live-amount").tooltip =
                T("100 為校正時的程度。\n調高時，較小的表情也能做到最大，不會超出模型的範圍。");
            liveRows = Add(liveFold, "settings");
            liveRows.AddToClassList("model-only");
            liveSmooth = new Slider(T("動作平滑") + " (ms)", 0, 500) { name = "live-smooth", showInputField = true };
            liveSmooth.AddToClassList("shape");
            liveSmooth.AddToClassList("model-only");
            liveSmooth.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Current && !float.IsNaN(e.newValue)) boundSession.Motion.Profile.smooth = Mathf.Clamp(e.newValue / 1000, 0, .5f);
            });
            liveFold.Add(liveSmooth);
            ResetButton(liveFold, "live-reset", LiveChanged, () =>
                ConfirmSettings(T("將「即時表情」恢復預設？\n目前選擇的形狀與幅度會被取代。"), s =>
                {
                    s.ResetSection(ModelSection.Response);
                    s.ResetChannels(LiveExpression.All.SelectMany(x => x.Channels).ToArray());
                    RedrawLive();
                }), liveFold);
            RedrawLive();
        }

        // What the reset beside the title takes back.
        bool LiveChanged()
        {
            FaceProfile now = boundSession.Motion.Profile, usual = new FaceProfile();
            return now.smooth != usual.smooth || now.hold != usual.hold || now.fade != usual.fade ||
                LiveExpression.All.SelectMany(x => x.Channels).Where(FaceMotion.Active).Any(c =>
                {
                    FaceRule a = now.rules[(int)c], b = usual.rules[(int)c];
                    return a.enabled != b.enabled || a.gain != b.gain || a.dead != b.dead || a.curve != b.curve ||
                        a.limit != b.limit || !string.IsNullOrEmpty(a.key);
                });
        }

        void RefreshLive()
        {
            if (liveFold == null) return;
            var map = Current ? boundSession.Rig.Map : null;
            if (map != liveMap) RedrawLive();
            foreach (var part in new[] { liveRows, liveSmooth, (VisualElement)liveTune }) part.SetEnabled(Current);
            if (!Current) return;
            liveSmooth.SetValueWithoutNotify(boundSession.Motion.Profile.smooth * 1000);
            foreach (var sync in syncLive) sync();
        }

        void RedrawLive()
        {
            CloseLivePicker();
            liveMap = Current ? boundSession.Rig.Map : null;
            syncLive.Clear();
            liveRows.Clear();
            liveTune.text = T(liveTuning ? "完成" : "微調");
            foreach (var part in LiveExpression.All.Where(x => x.Common)) AddLive(liveRows, part);
            var more = new Foldout { text = T("更多"), value = liveMore, name = "live-more" };
            more.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (e.target == more) liveMore = e.newValue;
            });
            liveRows.Add(more);
            foreach (var part in LiveExpression.All.Where(x => !x.Common)) AddLive(more, part);
            foreach (var sync in syncLive) sync();
        }

        void AddLive(VisualElement parent, LiveExpression part)
        {
            string name = LiveName(part);
            // Nothing to separate when one shape does both.
            if (!liveTuning || !part.Sided || liveMap?.Shared(part.Left) == true)
            {
                var row = LiveRow(parent, part, name, "live-" + part.Id, part.Channels);
                if (liveTuning && part.Sided) row.Q<Label>().tooltip = T("此形狀不分左右。");
                return;
            }
            LiveRow(parent, part, name + " " + T("左"), "live-" + part.Id + "-left", part.Left);
            LiveRow(parent, part, name + " " + T("右"), "live-" + part.Id + "-right", part.Right);
        }

        VisualElement LiveRow(VisualElement parent, LiveExpression part, string title, string id, params C[] channels)
        {
            var slot = Add(parent, "live-slot");
            var row = Add(slot, "live-row");
            Text(row, title, "live-name");
            var pick = ActionButton(row, T("自動配對"), id + "-pick", () =>
            {
                bool open = livePicked == id;
                CloseLivePicker();
                if (!open && Current) OpenLivePicker(slot, part, id, channels);
            });
            pick.AddToClassList("live-shape");
            var amount = new Slider(0, LiveExpression.Most * 100) { name = id + "-amount", showInputField = true };
            amount.AddToClassList("live-amount");
            amount.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (!Current || float.IsNaN(e.newValue)) return;
                SetLiveAmount(part, channels, Mathf.Clamp(e.newValue / 100, 0, LiveExpression.Most));
            });
            row.Add(amount);
            syncLive.Add(() =>
            {
                if (!Current) return;
                float now = Mathf.Min(LiveExpression.Most, channels.Average(c => LiveExpression.Amount(LiveRule(c)))) * 100;
                if (Mathf.Abs(amount.value - now) > .01f) amount.SetValueWithoutNotify(now);
                pick.text = LiveShape(channels, out string about, out bool usable);
                pick.tooltip = about;
                pick.EnableInClassList("unset", !usable);
                pick.EnableInClassList("live", livePicked == id);
                pick.SetEnabled(!boundSession.Rig.Locked);
            });
            return slot;
        }

        void SetLiveAmount(LiveExpression part, C[] channels, float value)
        {
            if (channels.Length == 1) { LiveExpression.SetAmount(LiveRule(channels[0]), value); return; }
            FaceRule left = LiveRule(part.Left), right = LiveRule(part.Right);
            var now = (left: LiveExpression.Amount(left), right: LiveExpression.Amount(right));
            if (!liveSides.TryGetValue(part, out var sides) || (sides.leftNow, sides.rightNow) != now)
                sides = (now.left, now.right, 0, 0);
            var next = LiveExpression.Scale(sides.left, sides.right, value);
            LiveExpression.SetAmount(left, next.left);
            LiveExpression.SetAmount(right, next.right);
            liveSides[part] = (sides.left, sides.right, left.gain, right.gain);
        }

        // What the button says, and in full what drives this part.
        string LiveShape(C[] channels, out string about, out bool usable)
        {
            var map = boundSession.Rig.Map;
            var labels = channels.Select(c => map.Labels[(int)c]).Distinct().Select(LiveState).ToArray();
            about = string.Join("\n", labels);
            var keys = channels.Select(c => LiveRule(c).key ?? "").ToArray();
            usable = channels.All(c => map.Has(c) || map.Shared(c) || map.Labels[(int)c] == "Eye bone" || map.Labels[(int)c] == "Visual jaw attenuation");
            if (keys.All(k => k == FaceMap.Disabled)) return T("不使用");
            if (keys.All(k => k == "")) return usable ? T("自動配對") : T("未對應");
            if (!usable && keys.All(k => k != FaceMap.Disabled)) return T("無法使用");
            var shapes = keys.Select(k => boundSession.Rig.Shapes.FirstOrDefault(s => s.Key == k)).ToArray();
            if (shapes.Length == 1) return shapes[0]?.Name ?? T("無法使用");
            bool pair = shapes[0] != null && shapes[1] != null && (shapes[0] == shapes[1] ||
                ShapeNames.Bare(shapes[0].Name, out _) == ShapeNames.Bare(shapes[1].Name, out _));
            return pair ? LiveExpression.CommonName(shapes[0].Name, shapes[1].Name) : T("左右不同");
        }

        static string LiveState(string label) => label == "Visual jaw attenuation" || label == "VRoid vowel attenuation" ? T("自動配對") :
            MappingState(label.StartsWith("Approx. ") ? label.Substring(8) : label);

        void CloseLivePicker()
        {
            livePicked = null;
            livePicker?.RemoveFromHierarchy();
            livePicker = null;
            if (Dressing) preview.TryShapes();
        }

        void OpenLivePicker(VisualElement slot, LiveExpression part, string id, C[] channels)
        {
            livePicked = id;
            var picker = livePicker = Add(slot, "details");
            picker.name = "live-picker";
            LiveShape(channels, out string about, out bool usable);
            if (!usable) Text(picker, about, "description");
            Text(picker, T("滑鼠移到名稱上可預覽。其他形狀請用搜尋。"), "description");
            var all = LiveExpression.Choices(boundSession.Rig.Choosable, channels.Length == 2);
            var found = new List<(string name, string left, string right, LiveExpression.Choice choice)>();
            var search = new TextField(T("搜尋")) { name = "live-search", tooltip = T("輸入部分名稱，例如 smile。") };
            search.AddToClassList("face-search");
            picker.Add(search);
            var none = Text(picker, T("未找到符合的名稱。"), "description");
            var list = new ListView(found, 24, NewRow, FillRow) { name = "live-list", selectionType = SelectionType.None };
            list.AddToClassList("face-list");
            picker.Add(list);
            list.RegisterCallback<PointerLeaveEvent>(e => { if (Dressing) preview.TryShapes(); });
            search.RegisterValueChangedCallback(e => { e.StopPropagation(); Find(); });
            Find();

            void Find()
            {
                found.Clear();
                var words = SearchWords(search.value);
                if (words.Length == 0)
                {
                    found.Add((T("自動配對"), "", "", null));
                    found.Add((T("不使用"), FaceMap.Disabled, FaceMap.Disabled, null));
                }
                var fitting = all.Where(x => words.Length == 0 ? part.Likely(x.Name) : Holds(words, x.Left.Name, x.Right.Name)).ToList();
                if (words.Length == 0 && fitting.Count == 0) fitting = all.Where(x => ShapeNames.Expression(x.Name)).ToList();
                found.AddRange(fitting.Select(x => (x.Name, x.Left.Key, x.Right.Key, x)));
                Display(none, found.Count == 0);
                Display(list, found.Count > 0);
                list.style.height = Math.Min(found.Count, 10) * 24 + 2;
                list.Rebuild();
            }

            VisualElement NewRow()
            {
                var button = new Button();
                button.AddToClassList("face-choice");
                button.clicked += () =>
                {
                    if (!Current || boundSession.Rig.Locked || !(button.userData is int index) || index >= found.Count) return;
                    var (_, left, right, _) = found[index];
                    boundSession.Remap(channels.Select(c => (c, c == part.Right ? right : left)).ToArray());
                    RedrawLive();
                    RefreshLive();
                };
                button.RegisterCallback<PointerEnterEvent>(e =>
                {
                    if (!Current || livePicker != picker || !(button.userData is int index) || index >= found.Count) return;
                    var choice = found[index].choice;
                    if (choice == null) preview.TryShapes();
                    else preview.TryShapes(choice.Left, choice.Right);
                });
                return button;
            }

            void FillRow(VisualElement row, int index)
            {
                var (name, left, right, choice) = found[index];
                row.userData = index;
                row.name = "live-choice-" + (choice != null ? name : left == "" ? "auto" : "none");
                ((Button)row).text = name;
                row.EnableInClassList("live", Current && channels.All(c => (LiveRule(c).key ?? "") == (c == part.Right ? right : left)));
            }
        }
    }
}
