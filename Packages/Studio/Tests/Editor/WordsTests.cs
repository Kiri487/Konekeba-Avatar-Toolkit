using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Studio;
using Studio.Validation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

// The other tests read the Chinese text, whatever the person at this computer chose.
[SetUpFixture]
public class ChineseForTests
{
    // The choice of the person stays untouched, also when tests are stopped halfway or run in two projects at once.
    public static readonly string Key = "Konekeba.Language.Test." + System.Diagnostics.Process.GetCurrentProcess().Id;
    static readonly System.Reflection.FieldInfo Used = typeof(PanelLanguage).GetField("Key",
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
    object real;
    Language before;

    [OneTimeSetUp]
    public void Begin()
    {
        real = Used.GetValue(null);
        Used.SetValue(null, Key);
        before = Words.Language;
        // Open windows are written anew both times, or they would mix two languages.
        PanelLanguage.Use(Language.Chinese);
    }

    [OneTimeTearDown]
    public void End()
    {
        Used.SetValue(null, real);
        PanelLanguage.Use(before);
    }
}

namespace Studio.Tests
{
    public class WordsTests
    {
        static readonly Language[] Others = { Language.English, Language.Japanese };
        // Shapes and hair are recognized by these, or the text never reaches the panel.
        static readonly string[] NotShown = { "ExpressionBinding.cs", "ShapeNames.cs", "PrefabAdapter.cs",
            "PanelLanguage.cs", "Words.Table.cs", "LiveExpression.cs", "HairShape.cs", "FaceMap.Names.cs" };
        static readonly string[] Allowed = { "／" };

        StudioWindow[] opened;

        [SetUp]
        public void Remember() => opened = Resources.FindObjectsOfTypeAll<StudioWindow>();

        // A test that fails while waiting never reaches its end, so its windows are closed here.
        [TearDown]
        public void Restore()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<StudioWindow>().Except(opened)) window.Close();
            PanelLanguage.Use(Language.Chinese);
        }

        static UnityEditor.PackageManager.PackageInfo Main => UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(StudioWindow).Assembly);
        // Found by its place, because without UniVRM its code is there but not compiled.
        static UnityEditor.PackageManager.PackageInfo Vrm => UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + Main.name + ".vrm");

        static HashSet<string> Written()
        {
            var found = new HashSet<string>();
            foreach (var package in new[] { Main, Vrm }.Where(p => p != null))
            {
                var root = package.resolvedPath;
                foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Replace('\\', '/').Contains("/Tests/") || NotShown.Contains(Path.GetFileName(file))) continue;
                    var code = Regex.Replace(File.ReadAllText(file), @"(?m)^\s*//.*$|\s// .*$", "");
                    foreach (Match text in Regex.Matches(code, "\"((?:\\\\.|[^\"\\\\\\n])*)\""))
                        if (Regex.IsMatch(text.Groups[1].Value, "[\u3000-\u303f\u3400-\u9fff\uff00-\uffef]"))
                            found.Add(text.Groups[1].Value.Replace("\\n", "\n"));
                }
            }
            found.ExceptWith(Allowed);
            return found;
        }

        [Test]
        public void EveryTextIsTranslatedAndNoneIsLeftOver()
        {
            var written = Written();
            Assert.Greater(written.Count, 500);
            Assert.IsEmpty(written.Where(t => !Words.Has(t)), "Without a translation");
            // The table also holds the words of the optional package.
            if (Vrm != null) Assert.IsEmpty(Words.All.Where(t => !written.Contains(t)), "No longer used");
        }

        [Test]
        public void TranslationsKeepTheirValuesAndLines()
        {
            string Values(string text) => string.Join(" ", Regex.Matches(text, @"\{\d[^}]*\}").Cast<Match>().Select(m => m.Value).OrderBy(v => v));
            foreach (var text in Words.All)
                foreach (var language in Others)
                {
                    var other = Words.In(language, text);
                    Assert.IsNotEmpty(other, text);
                    Assert.AreEqual(Values(text), Values(other), text);
                    Assert.AreEqual(text.StartsWith("\n"), other.StartsWith("\n"), text);
                    Assert.AreEqual(text.EndsWith("\n"), other.EndsWith("\n"), text);
                    Assert.AreEqual(text.Count(c => c == '\n'), other.Count(c => c == '\n'), text);
                    if (language == Language.English) Assert.False(Regex.IsMatch(other, "[\u3040-\u30ff\u3400-\u9fff]"), other);
                }
        }

        [Test]
        public void ChineseShowsAsWrittenAndMeaningsStayApart()
        {
            Assert.AreEqual("正常", Words.T("正常|混色"));
            Assert.AreEqual("不在表裡", Words.In(Language.English, "不在表裡"));
            Assert.AreEqual("Normal", Words.In(Language.English, "正常|混色"));
            Assert.AreEqual("OK", Words.In(Language.English, "正常"));
            Words.Language = Language.English;
            Assert.AreEqual("Left eye closed", StudioWindow.ChannelName(FaceChannel.EyeBlinkLeft));
            Words.Language = Language.Japanese;
            Assert.AreEqual("左目を閉じる", StudioWindow.ChannelName(FaceChannel.EyeBlinkLeft));
        }

        [Test]
        public void WordsThatStayFollowTheLanguageWithoutBeingBuiltEachTime()
        {
            var said = new Said(() => Words.F("請保持表情… {0}", 3));
            var chinese = said.Text;
            Assert.AreSame(chinese, said.Text);
            Words.Language = Language.English;
            Assert.AreNotEqual(chinese, said.Text);
            Assert.AreSame(said.Text, said.Text);
            StringAssert.Contains("3", said.Text);
        }

        [TestCase(SystemLanguage.ChineseTraditional, Language.Chinese)]
        [TestCase(SystemLanguage.ChineseSimplified, Language.Chinese)]
        [TestCase(SystemLanguage.Japanese, Language.Japanese)]
        [TestCase(SystemLanguage.English, Language.English)]
        [TestCase(SystemLanguage.French, Language.English)]
        public void FirstLanguageFollowsTheSystem(SystemLanguage system, Language expected) =>
            Assert.AreEqual(expected, PanelLanguage.Of(system));

        [UnityTest]
        public IEnumerator EveryPageFitsInEveryLanguage([Values(Language.Chinese, Language.English, Language.Japanese)] Language language,
            [Values(320, 384)] int width)
        {
            Words.Language = language;
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            var cut = new List<string>();
            try
            {
                window.Show();
                window.position = new Rect(window.position.position, new Vector2(Mathf.Max(width, window.minSize.x), 680));
                yield return null;
                yield return null;
                var root = window.rootVisualElement;
                StudioWindowTests.ShowAll(root);
                foreach (var list in root.Query<DropdownField>().ToList())
                    CollectionAssert.AllItemsAreUnique(list.choices, list.name);
                void Check(VisualElement area, float right)
                {
                    area.Query<TextElement>().ForEach(text =>
                    {
                        if (string.IsNullOrEmpty(text.text) || !Shown(text) || text.resolvedStyle.whiteSpace == WhiteSpace.Normal && !(text is Button)) return;
                        // The names of characters and devices are of any length and end in dots.
                        if (text.ClassListContains(BasePopupField<string, string>.textUssClassName)) return;
                        var needed = text.MeasureTextSize(text.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                        if (text.contentRect.width < needed.x - 1.5f || text.worldBound.xMax > right + 1)
                            cut.Add($"{area.name}/{text.name} “{text.text}” {text.contentRect.width:0} < {needed.x:0}, {text.worldBound} in {text.parent.worldBound}, {right:0}");
                    });
                }
                Check(root.Q(className: "tabs"), root.worldBound.xMax);
                foreach (int i in new[] { 0, 1, 2, 4, 5, 6, 3, 7 })
                {
                    using (var submit = NavigationSubmitEvent.GetPooled())
                    {
                        var tab = root.Q<Button>(i == 3 ? "diagnostics-open" : i == 7 ? "about-open" : "tab-" + i);
                        if (i == 3 || i == 7) root.Q("page-2").style.display = DisplayStyle.Flex;
                        submit.target = tab;
                        tab.SendEvent(submit);
                    }
                    var page = root.Q<ScrollView>("page-" + i);
                    page.Query<Foldout>().ForEach(f => f.value = true);
                    // What a gear unfolds.
                    page.Query(className: "device").ForEach(d => d.style.display = DisplayStyle.Flex);
                    if (i == 3) page.Q("report").style.display = DisplayStyle.Flex;
                    yield return null;
                    yield return null;
                    Check(page, page.contentViewport.worldBound.xMax);
                }
            }
            finally { window.Close(); }
            Assert.IsEmpty(cut, string.Join("\n", cut));
        }

        // They lie on top of the page, and most only appear once something was changed.
        [UnityTest]
        public IEnumerator ButtonsBesideATitleCoverNoText([Values(Language.Chinese, Language.English, Language.Japanese)] Language language,
            [Values(320, 384, 470)] int width)
        {
            Words.Language = language;
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            var covered = new List<string>();
            int seen = 0;
            try
            {
                window.Show();
                window.position = new Rect(window.position.position, new Vector2(Mathf.Max(width, window.minSize.x), 680));
                yield return null;
                yield return null;
                var root = window.rootVisualElement;
                StudioWindowTests.ShowAll(root);
                foreach (int i in new[] { 0, 1, 2, 4, 5, 6 })
                {
                    using (var submit = NavigationSubmitEvent.GetPooled())
                    {
                        submit.target = root.Q<Button>("tab-" + i);
                        submit.target.SendEvent(submit);
                    }
                    var page = root.Q<ScrollView>("page-" + i);
                    page.Query<Foldout>().ForEach(f => f.value = true);
                    var buttons = page.Query<Button>(className: "tune").ToList();
                    // These say how many cards there are.
                    foreach (var button in buttons.Where(b => string.IsNullOrEmpty(b.text) && b.name.EndsWith("-more")))
                        button.text = string.Format(Words.In(language, "展開（{0}）"), 12);
                    // A refresh in between hides them again.
                    for (int tries = 0; tries < 10 && (tries == 0 || buttons.Exists(b => b.resolvedStyle.display == DisplayStyle.None)); tries++)
                    {
                        foreach (var button in buttons) button.style.display = DisplayStyle.Flex;
                        yield return null;
                        yield return null;
                    }
                    foreach (var button in buttons.Where(Shown))
                    {
                        seen++;
                        page.Query<TextElement>().ForEach(text =>
                        {
                            if (text == button || string.IsNullOrEmpty(text.text) || !Shown(text)) return;
                            // Only as far as the words go. A line may well end below the button.
                            var area = text.contentRect;
                            var words = text.MeasureTextSize(text.text, area.width, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined);
                            if (!(text is Button)) area.width = Mathf.Min(area.width, words.x);
                            area = text.LocalToWorld(area);
                            if (area.xMax > button.worldBound.xMin + 1 && area.xMin < button.worldBound.xMax - 1 &&
                                area.yMax > button.worldBound.yMin + 1 && area.yMin < button.worldBound.yMax - 1)
                                covered.Add($"page-{i}/{button.name} {button.worldBound} on “{text.text}” {area}");
                        });
                    }
                }
            }
            finally { window.Close(); }
            Assert.Greater(seen, 8);
            Assert.IsEmpty(covered, string.Join("\n", covered));
        }

        [UnityTest]
        public IEnumerator SwitchingRewritesAnOpenWindowOnTheSamePage()
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                yield return null;
                var tab = window.rootVisualElement.Q<Button>("tab-6");
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = tab;
                    tab.SendEvent(submit);
                }
                PanelLanguage.Use(Language.Japanese);
                yield return null;
                tab = window.rootVisualElement.Q<Button>("tab-6");
                Assert.AreEqual("動き", tab.text);
                Assert.True(tab.ClassListContains("selected"));
                Assert.AreEqual("コントロールパネル", window.titleContent.text);
                PanelLanguage.Use(Language.Chinese);
                Assert.AreEqual("動作", window.rootVisualElement.Q<Button>("tab-6").text);
            }
            finally
            {
                PanelLanguage.Use(Language.Chinese);
                window.Close();
            }
        }

        [UnityTest]
        public IEnumerator AboutOpensFromTheSettingsAndTellsOfTheTranslation([Values(Language.Chinese, Language.English)] Language language)
        {
            Words.Language = language;
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            window.Show();
            yield return null;
            var root = window.rootVisualElement;
            void Press(string id)
            {
                using var submit = NavigationSubmitEvent.GetPooled();
                submit.target = root.Q(id);
                root.Q(id).SendEvent(submit);
            }
            Press("tab-2");
            // These lead to the pages of their authors. Nothing is installed from here.
            Assert.AreEqual("https://github.com/lilxyzw/lilToon/releases", root.Q("extra-jp.lilxyzw.liltoon").tooltip);
            Assert.AreEqual("https://github.com/vrm-c/UniVRM/releases", root.Q("extra-com.vrmc.univrm").tooltip);
            foreach (var extra in StudioSetup.Extras)
                Assert.AreEqual(!extra.Installed && !extra.Foreign, root.Q("extra-" + extra.Id).enabledSelf);
            Press("about-open");
            Assert.AreEqual(DisplayStyle.Flex, root.Q("page-7").style.display.value);
            Assert.True(root.Q("tab-2").ClassListContains("selected"));
            Assert.AreEqual(language != Language.Chinese, root.Q("about-translation") != null);
            Assert.True(root.Q("page-7").Query<Label>().ToList().Any(l => l.text == "v0.2.0 · MIT License"));
            Assert.AreEqual("https://ko-fi.com/kiri487_xxx", root.Q("about-support").tooltip);
            Assert.AreEqual("https://kiri487.github.io/", root.Q("about-author").tooltip);
            const string repository = "https://github.com/Kiri487/Konekeba-Avatar-Toolkit";
            Assert.AreEqual(repository, root.Q("about-repository").tooltip);
            Assert.AreEqual(repository + "/issues", root.Q("about-issues").tooltip);
            Assert.True(root.Q("about-notices").enabledSelf);
            Press("about-back");
            Assert.AreEqual(DisplayStyle.Flex, root.Q("page-2").style.display.value);
        }

        // The choice of "Auto" and the language it stands for write the same words.
        [Test]
        public void EveryWindowShowsTheChoiceAndDropsWordsOfTheOldLanguage()
        {
            var windows = new[] { ScriptableObject.CreateInstance<StudioWindow>(), ScriptableObject.CreateInstance<StudioWindow>() };
            var notice = typeof(StudioWindow).GetField("dropNotice", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            try
            {
                foreach (var window in windows)
                {
                    window.Show();
                    if (window.rootVisualElement.Q("panel-language") == null) window.CreateGUI();
                }
                var system = PanelLanguage.Of(Application.systemLanguage);
                PanelLanguage.Chosen = system;
                foreach (var window in windows) Assert.AreEqual((int)system + 1, window.rootVisualElement.Q<DropdownField>("panel-language").index);
                PanelLanguage.Chosen = null;
                foreach (var window in windows) Assert.AreEqual(0, window.rootVisualElement.Q<DropdownField>("panel-language").index);
                notice.SetValue(windows[0], "舊");
                PanelLanguage.Use(system == Language.Japanese ? Language.English : Language.Japanese);
                Assert.IsNull(notice.GetValue(windows[0]));
            }
            finally
            {
                EditorPrefs.DeleteKey(ChineseForTests.Key);
                foreach (var window in windows) window.Close();
            }
        }

        [UnityTest]
        public IEnumerator ChoosingFromTheListSwitchesAtOnce()
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            try
            {
                window.Show();
                yield return null;
                foreach (var (index, live) in new[] { (2, "Live"), (3, "配信"), (1, "直播") })
                {
                    window.rootVisualElement.Q<DropdownField>("panel-language").index = index;
                    for (int i = 0; i < 3; i++) yield return null;
                    Assert.AreEqual(live, window.rootVisualElement.Q<Button>("tab-0").text);
                    Assert.AreEqual(index, window.rootVisualElement.Q<DropdownField>("panel-language").index);
                    Assert.AreEqual(index - 1, EditorPrefs.GetInt(ChineseForTests.Key, -1));
                }
            }
            finally
            {
                EditorPrefs.DeleteKey(ChineseForTests.Key);
                window.Close();
            }
        }

        // Characters that were measured but not yet drawn wait in a list of Unity for all windows.
        // Without their font, no text of the Editor could be drawn again.
        [UnityTest]
        public IEnumerator SwitchingOrClosingWithTextNotYetDrawnKeepsTextWorking([Values(false, true)] bool close)
        {
            var window = ScriptableObject.CreateInstance<StudioWindow>();
            StudioWindow other = null;
            try
            {
                window.Show();
                yield return null;
                yield return null;
                var label = window.rootVisualElement.Q<Label>(className: "brand");
                label.MeasureTextSize(close ? "鬱鑿龜齲" : "驫麤籲爨", 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                if (close) window.Close();
                else PanelLanguage.Use(Language.Japanese);
                other = ScriptableObject.CreateInstance<StudioWindow>();
                other.Show();
                for (int i = 0; i < 5; i++)
                {
                    other.Repaint();
                    yield return null;
                }
                var text = other.rootVisualElement.Q<Label>(className: "brand");
                Assert.Greater(text.MeasureTextSize("驗證", 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x, 10);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                PanelLanguage.Use(Language.Chinese);
                if (window) window.Close();
                if (other) other.Close();
            }
        }

        static bool Shown(VisualElement element)
        {
            for (; element != null; element = element.parent)
                if (element.resolvedStyle.display == DisplayStyle.None || element.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }
    }
}
