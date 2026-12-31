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
        VisualElement liveRows, vowelRows, livePicker;
        Button liveTune;
        UnitSlider liveSmooth;
        Toggle liveIris;
        VisualElement liveIrisShapes;
        bool liveOpen, liveMore, liveTuning, vowelsOpen = true;
        FaceMap liveMap;
        string livePicked;
        readonly List<Action> syncLive = new List<Action>();
        // How the sides related before both were moved, so that going through zero does not even them out.
        readonly Dictionary<LiveExpression, (float left, float right, float leftNow, float rightNow)> liveSides =
            new Dictionary<LiveExpression, (float, float, float, float)>();
        // Whose sides those are. Another character has its own.
        FaceProfile liveSidesOf;

        FaceRule LiveRule(C channel) => boundSession.Motion.Profile.RuleFor(channel);

        static string LiveName(LiveExpression part)
        {
            switch (part.Left)
            {
                case C.MouthSmileLeft: return T("微笑");
                case C.JawOpen: return T("張嘴（あ）");
                case C.MouthStretchLeft: return T("橫拉（い）");
                case LiveExpression.Mid: return T("半開（え）");
                case C.MouthFunnel: return T("圓嘴（お）");
                case C.MouthPucker: return T("嘟嘴（う）");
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
            Explain(liveFold, T("追蹤時隨臉部動作變化的形狀。形狀依模型保存，幅度依角色保存。"));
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
            liveRows = LiveTable(liveFold, T("部位"));
            liveSmooth = new UnitSlider(F("{0}（ms）", T("動作平滑")), "live-smooth", 0, .5f,
                v => { if (Current) boundSession.Motion.Profile.smooth = v; }, UnitSlider.Milliseconds);
            liveSmooth.AddToClassList("model-only");
            liveFold.Add(liveSmooth);
            liveIris = TickBox(liveFold, T("睜眼時縮小虹膜"), "live-iris", on =>
            {
                if (Current) boundSession.Motion.Profile.wideIris = on;
                RefreshLive();
            });
            liveIrisShapes = Add(liveFold, "settings");
            BuildJellyShapes(liveIrisShapes, ReboundPart.Wide);
            ResetButton(liveFold, "live-reset", () => ResponseChanged() || LiveChanged(false), () =>
                ConfirmSettings(T("將「即時表情」恢復預設？\n目前選擇的形狀與幅度會被取代。"), s =>
                {
                    s.ResetSection(ModelSection.Response, LiveChannels(false));
                    RedrawLive();
                }));
        }

        // Inside of what belongs to speaking. Built after the live expressions, as both are drawn together.
        void BuildVowelShapes(VisualElement page)
        {
            var fold = Group(page, T("母音形狀"), vowelsOpen);
            fold.name = "vowel-shapes";
            Explain(fold, T("攝影機與麥克風共用。形狀依模型保存，幅度依角色保存。"));
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target != fold) return;
                vowelsOpen = e.newValue;
                CloseLivePicker();
            });
            Await(fold);
            vowelRows = LiveTable(fold, T("母音"));
            ResetButton(fold, "vowel-shapes-reset", () => LiveChanged(true), () =>
                ConfirmSettings(T("將「母音形狀」恢復預設？\n目前選擇的形狀與幅度會被取代。"), s =>
                {
                    s.ResetChannels(LiveChannels(true));
                    RedrawLive();
                }));
            RedrawLive();
        }

        static VisualElement LiveTable(VisualElement page, string first)
        {
            var titles = Add(page, "live-row");
            titles.AddToClassList("live-titles");
            titles.AddToClassList("model-only");
            Text(titles, first, "live-name");
            Text(titles, T("形狀"), "live-shape");
            Text(titles, T("幅度（%）|表情"), "live-amount").tooltip =
                T("100 為校正時的程度。\n調高後，較小的表情也能達到最大幅度，但不會超出模型範圍。");
            var rows = Add(page, "settings");
            rows.AddToClassList("model-only");
            return rows;
        }

        static C[] LiveChannels(bool vowels) => LiveExpression.All.Where(x => x.Vowel == vowels).SelectMany(x => x.Channels).ToArray();

        // What the resets beside the titles take back.
        bool ResponseChanged()
        {
            FaceProfile now = boundSession.Motion.Profile, usual = new FaceProfile();
            return now.smooth != usual.smooth || now.hold != usual.hold || now.fade != usual.fade ||
                now.wideIris != usual.wideIris || now.wideIrisAmount != usual.wideIrisAmount || now.wideShapes.chosen;
        }

        bool LiveChanged(bool vowels)
        {
            FaceProfile now = boundSession.Motion.Profile, usual = new FaceProfile();
            return LiveChannels(vowels).Any(c =>
            {
                FaceRule a = now.RuleFor(c), b = usual.RuleFor(c);
                return a.enabled != b.enabled || a.gain != b.gain || a.dead != b.dead || a.curve != b.curve ||
                    a.limit != b.limit || !string.IsNullOrEmpty(a.key);
            });
        }

        void RefreshLive()
        {
            if (liveFold == null) return;
            var map = Current ? boundSession.Rig.Map : null;
            if (map != liveMap) RedrawLive();
            foreach (var part in new[] { liveRows, vowelRows, liveSmooth, (VisualElement)liveTune }) part.SetEnabled(Current);
            bool iris = Current && !boundSession.Rig.Locked;
            Display(liveIris, iris);
            Display(liveIrisShapes, iris && boundSession.Motion.Profile.wideIris);
            if (!Current) return;
            liveIris.SetValueWithoutNotify(boundSession.Motion.Profile.wideIris);
            liveSmooth.Show(boundSession.Motion.Profile.smooth);
            foreach (var sync in syncLive) sync();
        }

        void RedrawLive()
        {
            CloseLivePicker();
            liveMap = Current ? boundSession.Rig.Map : null;
            syncLive.Clear();
            liveRows.Clear();
            vowelRows.Clear();
            liveTune.text = T(liveTuning ? "完成" : "微調");
            foreach (var part in LiveExpression.All.Where(x => x.Common)) AddLive(part.Vowel ? vowelRows : liveRows, part);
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
            // Nothing to separate when one shape does both, and a vowel is one mouth.
            if (!liveTuning || part.Vowel || !part.Sided || liveMap?.Shared(part.Left) == true)
            {
                var row = LiveRow(parent, part, name, "live-" + part.Id, part.Channels);
                if (liveTuning && part.Sided && !part.Vowel) row.Q<Label>().tooltip = T("此形狀不分左右。");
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
            var amount = new UnitSlider(null, id + "-amount", 0, LiveExpression.Most,
                v => { if (Current) SetLiveAmount(part, channels, v); });
            amount.AddToClassList("live-amount");
            row.Add(amount);
            syncLive.Add(() =>
            {
                if (!Current) return;
                amount.Show(Mathf.Min(LiveExpression.Most, channels.Average(c => LiveExpression.Amount(LiveRule(c)))));
                // Without a shape there is nothing to make stronger.
                amount.SetEnabled(channels.Any(Drives));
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
            if (liveSidesOf != boundSession.Motion.Profile) liveSides.Clear();
            liveSidesOf = boundSession.Motion.Profile;
            FaceRule left = LiveRule(part.Left), right = LiveRule(part.Right);
            var now = (left: LiveExpression.Amount(left), right: LiveExpression.Amount(right));
            if (!liveSides.TryGetValue(part, out var sides) || (sides.leftNow, sides.rightNow) != now)
                sides = (now.left, now.right, 0, 0);
            var next = LiveExpression.Scale(sides.left, sides.right, value);
            LiveExpression.SetAmount(left, next.left);
            LiveExpression.SetAmount(right, next.right);
            liveSides[part] = (sides.left, sides.right, left.gain, right.gain);
        }

        bool Drives(C channel)
        {
            var map = boundSession.Rig.Map;
            return channel == LiveExpression.Mid ? map.HasMid : map.Has(channel) || map.Shared(channel) ||
                map.Labels[(int)channel].State == MapState.EyeBone || map.Labels[(int)channel].State == MapState.JawOnly;
        }

        // What the button says, and in full what drives this part.
        string LiveShape(C[] channels, out string about, out bool usable)
        {
            var map = boundSession.Rig.Map;
            var labels = channels.Select(c => map.Label(c)).Select(m => m.Name ?? MappingState(m)).Distinct().ToArray();
            about = string.Join("\n", labels);
            var keys = channels.Select(c => LiveRule(c).key ?? "").ToArray();
            usable = channels.All(Drives);
            if (keys.All(k => k == FaceMap.Disabled)) return T("不使用");
            if (keys.All(k => k == "")) return usable ? T("自動配對") : T("未對應");
            if (!usable && keys.All(k => k != FaceMap.Disabled)) return T("無法使用");
            var shapes = keys.Select(k => boundSession.Rig.Shapes.FirstOrDefault(s => s.Key == k)).ToArray();
            if (shapes.Length == 1) return shapes[0]?.Name ?? T("無法使用");
            bool pair = shapes[0] != null && shapes[1] != null && (shapes[0] == shapes[1] ||
                ShapeNames.Bare(shapes[0].Name, out _) == ShapeNames.Bare(shapes[1].Name, out _));
            return pair ? LiveExpression.CommonName(shapes[0].Name, shapes[1].Name) : T("左右不同");
        }

        void CloseLivePicker()
        {
            // Other panels let shapes be looked at as well.
            if (livePicker == null) return;
            livePicked = null;
            livePicker?.RemoveFromHierarchy();
            livePicker = null;
            if (Dressing) preview.TryShapes();
        }

        void OpenLivePicker(VisualElement slot, LiveExpression part, string id, C[] channels)
        {
            LiveShape(channels, out string about, out bool usable);
            string Key(int first, LiveExpression.Choice choice, C channel) => choice != null ? channel == part.Right ? choice.Right.Key : choice.Left.Key :
                first == 0 ? "" : FaceMap.Disabled;
            OpenShapePicker(slot, id, usable ? null : about, channels.Length == 2, part.Likely, new[] { (T("自動配對"), "auto"), (T("不使用"), "none") },
                (first, choice) => channels.All(c => (LiveRule(c).key ?? "") == Key(first, choice, c)),
                (first, choice) =>
                {
                    boundSession.Remap(channels.Select(c => (c, Key(first, choice, c))).ToArray());
                    RedrawLive();
                    RefreshLive();
                });
        }

        // The mesh is only told where several of them have a shape of that name.
        static Dictionary<T, string> NamesByMesh<T>(IEnumerable<T> all, Func<T, string> name, Func<T, ExpressionBinding.Shape> shape) =>
            all.GroupBy(name).SelectMany(g => g.Select(x => (x, text: g.Select(y => shape(y).Renderer).Distinct().Skip(1).Any() ? g.Key + " (" + shape(x).Renderer.name + ")" : g.Key)))
                .ToDictionary(p => p.x, p => p.text);

        // A list to choose from, with a search. "firsts" stand above the shapes and are told apart by their number.
        void OpenShapePicker(VisualElement slot, string id, string about, bool pairs, Func<string, bool> likely, (string text, string id)[] firsts,
            Func<int, LiveExpression.Choice, bool> live, Action<int, LiveExpression.Choice> choose, bool once = false)
        {
            livePicked = id;
            var picker = livePicker = Add(slot, "details");
            picker.name = "live-picker";
            if (about != null) Text(picker, about, "description");
            Text(picker, T("將滑鼠移至名稱上可預覽。其他形狀請用搜尋。"), "description");
            var all = LiveExpression.Choices(boundSession.Rig.Choosable, pairs);
            // Some models have a third shape for both sides under the same name. The two sides can do more.
            if (once) all = all.GroupBy(x => (x.Left.Renderer, x.Name)).Select(g => g.OrderBy(x => x.Left == x.Right).First()).ToList();
            var labels = NamesByMesh(all, x => x.Name, x => x.Left);
            var found = new List<(string name, int first, LiveExpression.Choice choice)>();
            var search = SearchField(picker, "live-search", T("輸入部分名稱，例如 smile。"), "");
            var none = Text(picker, T("未找到符合的名稱。"), "description");
            var list = NameList(picker, "live-list", found, Fill, x => { if (Current && !boundSession.Rig.Locked) choose(x.first, x.choice); }, Look);
            search.RegisterValueChangedCallback(e => { e.StopPropagation(); Find(); });
            Find();

            void Find()
            {
                found.Clear();
                var words = SearchWords(search.value);
                if (words.Length == 0)
                    for (int i = 0; i < firsts.Length; i++) found.Add((firsts[i].text, i, null));
                var fitting = all.Where(x => words.Length == 0 ? likely(x.Name) : Holds(words, x.Left.Name, x.Right.Name)).ToList();
                if (words.Length == 0 && fitting.Count == 0) fitting = all.Where(x => ShapeNames.Expression(x.Name)).ToList();
                found.AddRange(fitting.Select(x => (labels[x], -1, x)));
                ShowFound(none, list, found.Count);
                FitRows(list, found.Count);
                list.Rebuild();
            }

            void Look((string name, int first, LiveExpression.Choice choice) x)
            {
                if (!Dressing) return;
                if (x.choice == null || !Current || livePicker != picker) preview.TryShapes();
                else preview.TryShapes(x.choice.Left, x.choice.Right);
            }

            void Fill(Button row, (string name, int first, LiveExpression.Choice choice) x)
            {
                row.name = "live-choice-" + (x.choice != null ? x.name : firsts[x.first].id);
                row.text = x.name;
                row.EnableInClassList("live", Current && live(x.first, x.choice));
            }
        }
    }
}
