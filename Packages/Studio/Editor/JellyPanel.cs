using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // The shapes that the jelly eyes and the iris of wide-open eyes are made of, each with its own strength.
    public sealed partial class StudioWindow
    {
        void BuildJellyShapes(VisualElement parent, ReboundPart part)
        {
            // More than its end makes no sense for what does not swing.
            float most = part == ReboundPart.Wide ? 1 : ReboundShape.Most;
            var place = Add(parent, "jelly");
            place.name = "jelly-" + part;
            FaceMap shown = null;
            Label state = null;
            Button add = null;
            string id = "jelly-add-" + part;
            syncSettings.Add(s =>
            {
                var chosen = s.Motion.Profile.ShapesOf(part).chosen;
                place.EnableInClassList("changed", chosen);
                if (shown != s.Rig.Map) Redraw(s);
                add.EnableInClassList("live", livePicked == id);
                bool none = shown.Rebounders(part).Count == 0;
                state.text = chosen ? none ? T("不使用") : Full(s) ? F("自選形狀（已達上限 {0} 個）", ReboundShapes.MaxShapes) : T("自選形狀") : none ? T("未找到可自動配對的形狀。") : T("自動配對");
                foreach (var slider in place.Query<UnitSlider>().ToList()) slider.Show(((ReboundShape)slider.userData).amount);
            });

            bool Full(FaceSession s)
            {
                var own = s.Motion.Profile.ShapesOf(part);
                return own.chosen && own.shapes.Length >= ReboundShapes.MaxShapes;
            }

            void Redraw(FaceSession s)
            {
                shown = s.Rig.Map;
                if (livePicker != null && place.Contains(livePicker)) CloseLivePicker();
                place.Clear();
                var own = s.Motion.Profile.ShapesOf(part);
                var used = shown.Rebounders(part);
                state = Text(place, "", "description");
                state.name = "jelly-state-" + part;
                // Changing one of the known shapes makes them all chosen ones.
                List<ReboundShape> Now() => (own.chosen ? own.shapes : used.Select(x => x.Setting)).ToList();
                var names = NamesByMesh(used, x => LiveExpression.CommonName(x.Left.Name, x.Right.Name), x => x.Left);
                foreach (var x in used)
                {
                    var name = names[x];
                    var row = Add(place, "face-row");
                    // A shape alone already has the strength of the whole part above it.
                    if (part != ReboundPart.Wide && used.Count == 1 && x.Setting.amount == 1) Text(row, name, "jelly-name").tooltip = name;
                    else AddAmount(row, x, name);
                    Cross(row, "jelly-remove-" + name, T("移除"), () => Change(s, Now().Where(o => o != x.Setting)));
                }
                int lost = own.chosen ? own.shapes.Length - used.Count : 0;
                if (lost > 0) Text(place, F("有 {0} 個形狀目前無法使用。", lost), "description");
                add = ActionButton(place, T("＋ 加入形狀"), id, () =>
                {
                    bool open = livePicked == id;
                    CloseLivePicker();
                    if (open || !Current || boundSession != s) return;
                    var firsts = new[] { (T("自動配對"), "auto"), (T("不使用"), "none") };
                    OpenShapePicker(place, id, null, true, name => ShapeNames.Rebounds(part, name), firsts,
                        (first, choice) => choice == null ? own.chosen == (first == 1) && (first == 0 || used.Count == 0) :
                            used.Any(u => u.Setting.left == choice.Left.Key && u.Setting.right == choice.Right.Key),
                        (first, choice) =>
                        {
                            if (boundSession != s) return;
                            var list = Now();
                            if (choice == null) Change(s, first == 0 ? null : new ReboundShape[0]);
                            else if (list.RemoveAll(o => o.left == choice.Left.Key && o.right == choice.Right.Key) == 0)
                                Change(s, list.Append(new ReboundShape { left = choice.Left.Key, right = choice.Right.Key, amount = FaceMap.FirstAmount(part, choice.Left) }));
                            else Change(s, list);
                        }, true);
                });
                add.AddToClassList("find-shape");
                add.SetEnabled(!s.Rig.Locked && !Full(s));

                void AddAmount(VisualElement row, FaceMap.Rebounder x, string name)
                {
                    var amount = new UnitSlider(name, "jelly-amount-" + name, 0, most, v =>
                    {
                        if (!Current || boundSession != s) return;
                        // The map already holds these settings, so nothing has to be bound again while dragging.
                        if (!own.chosen && part != ReboundPart.Wide) (own.shapes, own.chosen) = (Now().ToArray(), true);
                        x.Setting.amount = v;
                        // The known iris has an amount of its own, so it stays the known one. All meshes share it.
                        if (!own.chosen)
                        {
                            s.Motion.Profile.wideIrisAmount = v;
                            foreach (var other in used) other.Setting.amount = v;
                        }
                        RefreshSettings();
                    }) { userData = x.Setting, tooltip = name + "\n" + T("強度（%）。不會超過此形狀的上限。") };
                    row.Add(amount);
                }
            }

            void Change(FaceSession s, IEnumerable<ReboundShape> shapes)
            {
                if (!Current || boundSession != s || s.Rig.Locked) return;
                s.SetRebound(part, shapes?.ToArray());
                RefreshSettings();
            }
        }
    }
}
