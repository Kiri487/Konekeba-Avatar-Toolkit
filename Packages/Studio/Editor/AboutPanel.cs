using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        const string ProductName = "Konekeba";
        const string Repository = "https://github.com/Kiri487/Konekeba-Avatar-Toolkit", Issues = Repository + "/issues";
        const string AuthorPage = "https://kiri487.github.io/";
        const string Support = "https://ko-fi.com/kiri487_xxx";
        const string Notices = "ThirdPartyNotices.txt";
        // Styles have no height for the lines of a text that wraps.
        const string Airy = "<line-height=140%>";

        void BuildAbout(VisualElement page)
        {
            ActionButton(page, T("← 回到設定"), "about-back", () => Select(SettingsPage));
            var package = PackageInfo.FindForAssembly(typeof(StudioWindow).Assembly);
            var about = Add(page, "about");
            Text(about, "KONEKEBA", "about-name");
            Text(about, "Avatar Toolkit", "about-kind");
            Text(about, "v" + (package?.version ?? "—") + " · MIT License", "about-small");

            var links = Add(about, "about-links");
            Link(links, "GitHub", "about-repository", Repository);
            Link(links, T("回報問題"), "about-issues", Issues);
            var notices = package == null ? null : Path.Combine(package.resolvedPath, Notices);
            ActionButton(links, T("第三方授權"), "about-notices", () => EditorUtility.OpenWithDefaultApp(notices))
                .SetEnabled(File.Exists(notices));

            Add(about, "about-line");
            // Signed in the same words in every language.
            var signed = Add(about, "about-signed");
            Text(signed, "Made with love by", "about-word");
            Link(signed, "Kiri487", "about-author", AuthorPage);
            Text(about, Airy + T("本專案的程式開發與翻譯皆有 AI 協作。"), "about-small");
            // The Chinese text is the original.
            if (Words.Language != Language.Chinese)
                Text(about, Airy + T("英文與日文的翻譯可能有誤，歡迎回報。"), "about-small").name = "about-translation";
            Link(Add(about, "about-links"), T("請我吃罐頭") + " :3", "about-support", Support);
        }

        static void Link(VisualElement parent, string title, string id, string address) =>
            ActionButton(parent, title, id, () => Application.OpenURL(address)).tooltip = address;
    }
}
