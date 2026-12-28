using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Expressions as a list, one click each. The gear unfolds the settings inside the line.
    public sealed partial class StudioWindow
    {
        VisualElement expressionPage, expressionCards, expressionPanel;
        Label expressionHint;
        Slider expressionFade;
        Button expressionNone, expressionLast;
        Label expressionNoneName;
        readonly List<Texture2D> expressionPictures = new List<Texture2D>();
        readonly List<(Expression expression, VisualElement slot, Button card, Button caption, Action<FaceSession> key, Button gear)> expressionButtons =
            new List<(Expression, VisualElement, Button, Button, Action<FaceSession>, Button)>();
        // Without an expression, the face at rest.
        readonly List<(Expression expression, Image image)> expressionImages = new List<(Expression, Image)>();
        (Character character, int version) shownExpressions;
        int shownExpressionPictures;
        Expression editing;
        // How they were before they were changed on this visit to the page.
        readonly Dictionary<Expression, Expression> lastExpressions = new Dictionary<Expression, Expression>();
        BodyShapes editingShapes;
        bool findingExpression;
        string expressionSearch = "";
        Toggle expressionKeysOn;
        Button expressionPress, expressionHold;
        Action<FaceSession> syncNoneKey;

        void BuildExpressions(VisualElement page)
        {
            expressionHint = Text(page, "", "hint");
            expressionHint.name = "expression-hint";
            BuildLive(page);
            BuildEyeRebound(page, new FaceProfile().rebound);
            BuildSpeech(page);
            Text(page, T("自訂表情"), "heading").name = "own-expressions";
            expressionPage = Add(page, "settings");
            expressionKeysOn = KeySwitch(expressionPage, T("啟用表情快捷鍵"), "expression-keys-on", v => preview.ExpressionKeysEnabled = v);
            expressionFade = new Slider(T("漸變（秒）"), 0, 1) { name = "expression-fade", showInputField = true, tooltip = T("切換時間，0 為立即切換。") };
            expressionFade.AddToClassList("shape");
            expressionFade.AddToClassList("saved");
            expressionFade.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                if (Dressing) preview.ExpressionFade = e.newValue;
            });
            expressionPage.Add(expressionFade);
            Await(expressionPage, T("載入角色後會顯示。"));
            var titles = Add(expressionPage, "entry-titles");
            titles.AddToClassList("model-only");
            Text(titles, T("表情"), "entry-name");
            Text(titles, T("按鍵"), "entry-key");
            Text(titles, T("自動"), "entry-auto").tooltip = T("臉部表情自動辨識");
            expressionCards = Add(expressionPage, "entries");
            expressionCards.name = "expressions";
            MovesCards(expressionCards);
            // Smaller pictures leave the names readable.
            expressionCards.RegisterCallback<GeometryChangedEvent>(e => expressionPage.EnableInClassList("narrow", e.newRect.width < 300));
            expressionPanel = new VisualElement();
            shownExpressions = default;
            editing = null;
            lastExpressions.Clear();
        }

        void RefreshExpressions(bool playing)
        {
            if (expressionPage == null) return;
            RefreshLive();
            bool ready = Dressing && !preview.Loading && preview.WornCharacter != null && preview.Shapes != null;
            expressionPage.SetEnabled(ready);
            expressionHint.text = !playing ? PressPlay + T("。") : !Dressing ? NoScene :
                preview.Loading ? T("正在載入模型…") : !ready ? T("請先到「衣櫃」選擇角色。") : UsualExpressionHint;
            if (!ready)
            {
                CloseExpression();
                // While a model loads, the cards of the last one stay.
                if (Dressing) return;
                expressionKeysOn.SetValueWithoutNotify(!Daily.expressionKeysOff);
                expressionFade.SetValueWithoutNotify(AvatarPreview.FadeIn(Daily));
                expressionCards.Clear();
                expressionButtons.Clear();
                expressionImages.Clear();
                ClearExpressionPictures();
                shownExpressions = default;
                return;
            }
            if (editing != null && (!preview.Expressions.Contains(editing) || editingShapes != preview.Shapes)) CloseExpression();
            var state = (preview.WornCharacter, preview.WardrobeVersion);
            // Not while a line is waiting for a key.
            if (state != shownExpressions && !Busy && reading == null)
            {
                shownExpressions = state;
                RebuildExpressions();
            }
            // In place, because the settings between the lines may be in use.
            if (shownExpressionPictures != preview.ExpressionPictures) ShowExpressionPictures();
            foreach (var (expression, slot, card, caption, _, gear) in expressionButtons)
            {
                gear.EnableInClassList("live", editing == expression);
                // On a closed line the name belongs to the line. On the open one it renames.
                slot.EnableInClassList("open", editing == expression);
                caption.pickingMode = editing == expression ? PickingMode.Position : PickingMode.Ignore;
                card.EnableInClassList("live", preview.IsOn(expression));
                caption.EnableInClassList("live", preview.IsOn(expression));
            }
            bool none = !preview.Expressions.Any(preview.IsOn);
            expressionNone?.EnableInClassList("live", none);
            expressionNoneName?.EnableInClassList("live", none);
            expressionFade.SetValueWithoutNotify(preview.ExpressionFade);
            RefreshExpressionKeys();
            RefreshRecognition();
            expressionHint.text += SaveProblem();
        }

        void RefreshExpressionKeys()
        {
            if (expressionPage == null || !Current || preview.WornCharacter == null) return;
            expressionKeysOn.SetValueWithoutNotify(preview.ExpressionKeysEnabled);
            syncNoneKey?.Invoke(boundSession);
            foreach (var (_, _, _, _, key, _) in expressionButtons) key(boundSession);
            if (editing != null)
            {
                expressionPress?.EnableInClassList("live", !editing.hold);
                expressionHold?.EnableInClassList("live", editing.hold);
            }
            if (preview.Shapes == null) return;
            // The hint has its place already, so the list does not jump.
            var taken = preview.Expressions.Select(e => (HotkeySlot)e).Append(HotkeySlot.NoExpression)
                .Where(s => preview.StateOf(s) == HotkeyState.Taken).Select(s => preview.HotkeyFor(s).ToString()).ToArray();
            expressionHint.text = hotkeyNotice is (HotkeySlot about, string problem) && about.OfExpressions ? problem :
                reading is HotkeySlot slot && slot.OfExpressions ? T("請按下按鍵，或按 Esc 取消。") :
                taken.Length > 0 ? F("{0} 已被其他程式使用，請改鍵。", string.Join(T("、"), taken)) : UsualExpressionHint;
        }

        static string ExpressionHint => T("點選可套用或取消，齒輪可調整，拖曳可排序。");
        string UsualExpressionHint => preview.Expressions.Count > 0 ? ExpressionHint : T("請按「＋ 新表情」建立表情。\n想調整笑容等臉部動作的幅度，請展開「即時表情」。");

        static VisualElement Entry(VisualElement list, out VisualElement line)
        {
            var slot = Add(list, "slot");
            slot.AddToClassList("entry");
            line = Add(slot, "line");
            return slot;
        }

        Image ExpressionImage(Expression expression)
        {
            // Closer than the stored picture, because it is small here.
            var image = new Image { uv = new Rect(.14f, .1f, .72f, .72f) };
            expressionImages.Add((expression, image));
            return image;
        }

        void ShowExpressionPictures()
        {
            shownExpressionPictures = preview.ExpressionPictures;
            ClearExpressionPictures();
            foreach (var (expression, image) in expressionImages)
                image.image = LoadPicture(expression == null ? preview.RestingPicture : preview.Picture(expression), expressionPictures);
        }

        void RebuildExpressions()
        {
            expressionCards.Clear();
            expressionButtons.Clear();
            expressionImages.Clear();
            faceMarks.Clear();
            Entry(expressionCards, out var first);
            expressionNone = Card(first, "expression-none", T("取消所有表情。"), ExpressionImage(null), false, () =>
            {
                if (Dressing) preview.ClearExpressions();
                OnInspectorUpdate();
            });
            expressionNoneName = new Label(T("預設")) { pickingMode = PickingMode.Ignore };
            foreach (var style in new[] { "command", "caption" }) expressionNoneName.AddToClassList(style);
            first.Add(expressionNoneName);
            syncNoneKey = BuildKey(Add(first, "key-row"), "expression-none", HotkeySlot.NoExpression, true);
            // Keeps the keys of all lines below each other.
            Add(first, "entry-rest").pickingMode = PickingMode.Ignore;
            var all = preview.Expressions;
            for (int i = 0; i < all.Count; i++)
            {
                var expression = all[i];
                var slot = Entry(expressionCards, out var line);
                var card = Card(line, "expression-" + i, expression.name, ExpressionImage(expression), false, () => Choose(expression));
                var caption = NameButton(line, "expression-name-" + i, expression.name, value => preview.Rename(expression, value));
                foreach (var handle in new[] { card, caption })
                    Draggable(handle, slot, i, all.Count, to => preview.Move(expression, to));
                var key = BuildKey(Add(line, "key-row"), "expression-" + i, expression, true);
                FaceMark(line, "expression-face-" + i, expression, slot);
                var gear = Gear(line, "expression-settings-" + i, T("調整表情"), () =>
                {
                    if (!Dressing) return;
                    if (editing == expression) CloseExpression();
                    else Unfold(expression, slot);
                });
                RemoveButton(line, "expression-remove-" + i, F("移除表情「{0}」？\n快捷鍵與錄製會一併刪除，無法復原。", expression.name), null, () =>
                {
                    if (!preview.Remove(expression)) hotkeyNotice = (expression, T(NotRemoved));
                });
                expressionButtons.Add((expression, slot, card, caption, key, gear));
            }
            var add = ActionButton(Add(expressionCards, "slot"), T("＋ 新表情"), "expression-new", () =>
            {
                if (!Dressing) return;
                var made = preview.AddExpression(T("新表情"));
                if (made == null) return;
                preview.ShowExpression(made, true);
                OpenExpression(made);
            });
            add.parent.AddToClassList("entry");
            add.AddToClassList("empty");
            add.tooltip = T("用模型的形狀建立表情。");
            ShowExpressionPictures();
            PlaceExpression();
        }

        // Only switches. Nothing in the list moves, so the next click lands where it should.
        void Choose(Expression expression)
        {
            if (!Dressing) return;
            preview.ShowExpression(expression, !preview.IsOn(expression));
            OnInspectorUpdate();
        }

        // The settings of another line may close above. The clicked line stays under the pointer.
        void Unfold(Expression expression, VisualElement slot)
        {
            const float Seen = 240;
            var page = pages[5];
            float y = slot.worldBound.y;
            EventCallback<GeometryChangedEvent> moved = null;
            moved = e =>
            {
                slot.UnregisterCallback(moved);
                page.scrollOffset += new Vector2(0, slot.worldBound.y - y);
                // At the lower edge, nothing would seem to happen.
                float hidden = Mathf.Min(slot.worldBound.yMax, slot[0].worldBound.yMax + Seen) - page.contentViewport.worldBound.yMax;
                if (hidden > 0) page.scrollOffset += new Vector2(0, hidden);
            };
            slot.RegisterCallback(moved);
            OpenExpression(expression);
        }

        void PlaceExpression()
        {
            expressionPanel.RemoveFromHierarchy();
            if (editing != null) expressionButtons.Find(b => b.expression == editing).slot?.Add(expressionPanel);
        }

        void ClearExpressionPictures()
        {
            foreach (var picture in expressionPictures) DestroyImmediate(picture);
            expressionPictures.Clear();
        }

        void OpenExpression(Expression expression)
        {
            (editing, editingShapes, expressionSearch) = (expression, preview.Shapes, "");
            // Without any shape, choosing one comes first.
            findingExpression = expression.shapes.Count == 0;
            RedrawExpression();
        }

        // Closes only the settings. What is on stays on.
        void CloseExpression()
        {
            if (editing == null) return;
            editing = null;
            RedrawExpression();
        }

        void RedrawExpression()
        {
            StopReading();
            if (Dressing && preview.RecordedFor != editing) preview.CancelRecording();
            faceState = null;
            expressionPanel.Clear();
            (expressionLast, expressionPress, expressionHold) = (null, null, null);
            if (editing != null && Dressing) BuildExpression(Add(expressionPanel, "details"), editing);
            PlaceExpression();
            OnInspectorUpdate();
        }

        void ChangeExpression(Action<Expression> change)
        {
            if (editing == null || !Dressing) return;
            if (!lastExpressions.ContainsKey(editing)) lastExpressions[editing] = editing.Copy();
            // A change that cannot be seen would be a guess.
            preview.ShowExpression(editing, true);
            preview.Edit(editing, change);
            expressionLast?.SetEnabled(true);
        }

        void BuildExpression(VisualElement panel, Expression expression)
        {
            panel.name = "expression-panel";
            Text(panel, T("調整會立即生效，收合後仍會保留。"), "description").name = "expression-live";
            int missing = 0;
            foreach (var state in expression.shapes)
            {
                var shape = preview.Shapes.Face.FirstOrDefault(s => s.Key == state.key);
                if (shape == null) { missing++; continue; }
                AddExpressionShape(panel, state, shape);
            }
            if (missing > 0) Text(panel, F("模型缺少 {0} 個形狀，已略過。", missing), "description").name = "expression-missing";
            var actions = Add(panel, "expression-actions");
            var find = ActionButton(actions, T("＋ 加入調整"), "expression-find", () =>
            {
                findingExpression = !findingExpression;
                RedrawExpression();
            });
            find.EnableInClassList("live", findingExpression);
            expressionLast = ActionButton(actions, T("恢復上次"), "expression-last", () =>
            {
                if (!Dressing || !lastExpressions.TryGetValue(expression, out var last)) return;
                ChangeExpression(x => x.Take(last));
                lastExpressions.Remove(expression);
                RedrawExpression();
            });
            expressionLast.tooltip = T("恢復到進入表情頁前的狀態。");
            expressionLast.SetEnabled(lastExpressions.ContainsKey(expression));
            if (findingExpression)
                BuildShapeSearch(panel, "expression", () => expressionSearch, value => expressionSearch = value,
                    shape => expression.shapes.Exists(s => s.key == shape.Key) ? T("已加入") : null, shape =>
                    {
                        ChangeExpression(x => x.shapes.Add(new ShapeState { key = shape.Key, value = shape.Max }));
                        RedrawExpression();
                    });

            var use = OptionRow(panel, T("使用方式"));
            Option(use, "layer", T("可疊加"), T("可與其他表情同時使用，例如臉紅。\n未勾選時，一次僅能套用一個。"), x => x.layer, (x, on) => x.layer = on);
            var press = Add(OptionRow(panel, T("按鍵觸發")), "choice");
            Button Trigger(string id, string title, string tooltip, bool hold)
            {
                var button = ActionButton(press, title, id, () =>
                {
                    if (Dressing) preview.SetHold(expression, hold);
                    RefreshKeys();
                });
                button.tooltip = tooltip;
                return button;
            }
            expressionPress = Trigger("expression-press", T("切換"), T("按一下開啟，再按一下關閉。"), false);
            expressionHold = Trigger("expression-hold", T("長按"), T("按住時套用，放開後取消。"), true);
            var stops = OptionRow(panel, T("停用追蹤"));
            Option(stops, "blink", T("眨眼"), T("眼皮不受追蹤影響。"), x => x.noBlink, (x, on) => x.noBlink = on);
            Option(stops, "mouth", T("嘴巴"), T("嘴巴不受追蹤與聲音影響。"), x => x.noMouth, (x, on) => x.noMouth = on);
            Option(stops, "brows", T("眉毛"), T("眉毛不受追蹤影響。"), x => x.noBrows, (x, on) => x.noBrows = on);
            Option(stops, "gaze", T("視線"), T("視線固定朝前。"), x => x.noGaze, (x, on) => x.noGaze = on);
            BuildRecognition(panel, expression);
        }

        static VisualElement OptionRow(VisualElement panel, string title)
        {
            var row = Add(panel, "option-row");
            Text(row, title, "option-title");
            return row;
        }

        void Option(VisualElement parent, string id, string title, string tooltip, Func<Expression, bool> read, Action<Expression, bool> write)
        {
            var toggle = new Toggle { name = "expression-" + id, text = title, tooltip = tooltip };
            toggle.AddToClassList("option");
            toggle.SetValueWithoutNotify(read(editing));
            toggle.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                ChangeExpression(x => write(x, e.newValue));
            });
            parent.Add(toggle);
        }

        void AddExpressionShape(VisualElement panel, ShapeState state, BodyShape shape)
        {
            var row = Add(panel, "face-row");
            void Set(float value) => ChangeExpression(x => { if (x.shapes.Find(s => s.key == shape.Key) is ShapeState now) now.value = value; });
            var slider = new Slider(shape.Name, 0, shape.Max) { name = "expression-shape-" + shape.Name, tooltip = shape.Name, showInputField = true };
            slider.AddToClassList("shape");
            slider.SetValueWithoutNotify(state.value);
            slider.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                Set(e.newValue);
            });
            row.Add(slider);
            var remove = ActionButton(row, "×", "expression-drop-" + shape.Name, () =>
            {
                ChangeExpression(x => x.shapes.RemoveAll(s => s.key == shape.Key));
                RedrawExpression();
            });
            remove.AddToClassList("remove");
            remove.tooltip = T("從表情移除。");
        }

        // For settings that unfold.
        static Button Gear(VisualElement parent, string id, string tooltip, Action callback)
        {
            var gear = ActionButton(parent, "", id, callback);
            gear.AddToClassList("adjust");
            gear.tooltip = tooltip;
            gear.Add(new Image { image = EditorGUIUtility.IconContent("SettingsIcon").image, scaleMode = ScaleMode.ScaleToFit });
            return gear;
        }
    }
}
