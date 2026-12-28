using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Says when the programs could not be put in place, and leads to the optional packages.
    public sealed partial class StudioWindow
    {
        VisualElement setupNotice;
        Label setupText, extraState, setupState;
        Button setupCheck;
        readonly List<(StudioSetup.Extra extra, Button add)> extraButtons = new List<(StudioSetup.Extra, Button)>();

        void BuildSetupNotice(VisualElement shell)
        {
            setupNotice = Add(shell, "setup");
            setupText = Text(setupNotice, "", "hint");
            ActionButton(setupNotice, T("重試"), "setup-retry", () =>
            {
                StudioSetup.Run();
                OnInspectorUpdate();
            });
        }

        // For programs that went missing after the check at the start, for example into the quarantine of a virus scanner.
        void BuildSetupCheck(VisualElement page, VisualElement links)
        {
            setupCheck = null;
            if (!StudioSetup.HasArchive) return;
            setupCheck = ActionButton(links, T("檢查並修復程式"), "setup-check", () =>
            {
                bool repaired = StudioSetup.Run();
                setupState.text = StudioSetup.Problem != null ? "" : repaired ? T("已修復追蹤與輸出程式。") : T("追蹤與輸出程式完整。");
                OnInspectorUpdate();
            });
            setupCheck.tooltip = T("追蹤或輸出程式遺失時，從安裝包還原。");
            setupState = Text(page, "", "mapping-state");
        }

        // Works without a model and outside Play.
        void BuildExtras(VisualElement page)
        {
            extraButtons.Clear();
            var group = Add(page, "live-part");
            Text(group, T("額外的模型支援"), "part");
            foreach (var extra in StudioSetup.Extras)
            {
                var item = extra;
                var row = Add(group, "controls");
                row.AddToClassList("extra");
                Text(row, extra.Name + T("　") + T(extra.Use), "description");
                var open = ActionButton(row, "", "extra-" + extra.Id, () => Application.OpenURL(item.Page));
                open.tooltip = extra.Page;
                extraButtons.Add((extra, open));
            }
            extraState = Text(group, "", "mapping-state");
        }

        void RefreshSetup(bool playing)
        {
            setupNotice.style.display = StudioSetup.Problem != null ? DisplayStyle.Flex : DisplayStyle.None;
            setupText.text = StudioSetup.Problem ?? "";
            setupNotice.SetEnabled(!playing);
            if (selected != 2) return;
            setupCheck?.SetEnabled(!playing);
            foreach (var (extra, add) in extraButtons)
            {
                bool installed = extra.Installed, foreign = extra.Foreign;
                add.text = installed ? T("已安裝") : foreign ? T("已在專案中") : "GitHub";
                add.SetEnabled(!installed && !foreign);
            }
            extraState.text = playing ? T("請停止 Play 後再安裝。") : T("由原作者提供，請在官方頁面下載。安裝步驟見 README。");
            // Nothing left to install, nothing to say.
            Display(extraState, ExtrasMissing);
        }

        bool ExtrasMissing => extraButtons.Exists(x => !x.extra.Installed && !x.extra.Foreign);
    }
}
