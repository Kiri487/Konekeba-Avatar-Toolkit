using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Studio.Validation
{
    // The language of the panel belongs to the person, not to a project or a model.
    [InitializeOnLoad]
    public static class PanelLanguage
    {
        // All projects of the computer share it, so tests use another one.
        internal static string Key = "Konekeba.Language";
        // Each in its own language, so that it is found from any other.
        public static readonly string[] Names = { "繁體中文", "English", "日本語" };

        static PanelLanguage() => Words.Language = Chosen ?? Of(Application.systemLanguage);

        // Null follows the system.
        public static Language? Chosen
        {
            get
            {
                int saved = EditorPrefs.GetInt(Key, -1);
                return saved >= 0 && saved < Names.Length ? (Language)saved : (Language?)null;
            }
            set
            {
                if (value == null) EditorPrefs.DeleteKey(Key);
                else EditorPrefs.SetInt(Key, (int)value);
                Use(value ?? Of(Application.systemLanguage));
                // "Auto" and the language it stands for write the same words, but the choice differs.
                foreach (var window in Resources.FindObjectsOfTypeAll<StudioWindow>()) window.ShowLanguage();
            }
        }

        public static Language Of(SystemLanguage system)
        {
            switch (system)
            {
                case SystemLanguage.Chinese:
                case SystemLanguage.ChineseSimplified:
                case SystemLanguage.ChineseTraditional: return Language.Chinese;
                case SystemLanguage.Japanese: return Language.Japanese;
                default: return Language.English;
            }
        }

        public static void Use(Language language)
        {
            if (Words.Language == language) return;
            Words.Language = language;
            foreach (var window in Resources.FindObjectsOfTypeAll<StudioWindow>()) window.Translate();
        }
    }

    public sealed partial class StudioWindow
    {
        public void ShowLanguage() => ShowLanguage(rootVisualElement.Q<DropdownField>("panel-language"));

        static void ShowLanguage(DropdownField field) =>
            field?.SetValueWithoutNotify(field.choices[PanelLanguage.Chosen is Language chosen ? (int)chosen + 1 : 0]);

        // Also works without a model.
        static void BuildLanguage(VisualElement page)
        {
            var field = Choice(page, "Language", "panel-language");
            var choices = new List<string> { "Auto" };
            choices.AddRange(PanelLanguage.Names);
            field.choices = choices;
            ShowLanguage(field);
            field.RegisterValueChangedCallback(e =>
            {
                int index = field.index;
                if (index < 0) return;
                // After the event, because the page with this field is built anew. A delayed call can take seconds.
                void Change()
                {
                    EditorApplication.update -= Change;
                    PanelLanguage.Chosen = index == 0 ? (Language?)null : (Language)(index - 1);
                }
                EditorApplication.update += Change;
            });
        }
    }
}
