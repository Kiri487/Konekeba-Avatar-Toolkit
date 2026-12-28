using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow : EditorWindow
    {
        const string Styles = "Packages/com.kiri487.konekeba/Editor/StudioWindow.uss";
        static readonly string[] Titles = { "直播", "校正", "設定", "診斷", "衣櫃", "表情|分頁", "動作", "關於" };
        const int SettingsPage = 2, DiagnosticsPage = 3, AboutPage = 7;
        // The wardrobe, expressions and motion are used while live, so their tabs sit next to the live page.
        // Diagnostics and the page about the program have no tab. Buttons in the settings lead there.
        static readonly int[] Order = { 0, 4, 5, 6, 1, 2 };
        static string PressPlay => T("請先按右上角「▶ 開始使用」");
        readonly Button[] tabs = new Button[Titles.Length];
        readonly ScrollView[] pages = new ScrollView[Titles.Length];
        [SerializeField] int selected;
        Label mode;
        AvatarPreview preview;

        [MenuItem("Konekeba/Control Panel", false, 1)]
        public static void Open()
        {
            bool existing = HasOpenInstances<StudioWindow>();
            var window = GetWindow<StudioWindow>(T("控制台"));
            // Wait for Unity to restore the native window position before resizing it.
            if (!existing) window.rootVisualElement.schedule.Execute(window.FitDailyView);
        }

        // Give a new floating window room for the live controls without imposing a docking minimum.
        public void FitDailyView()
        {
            if (docked) return;
            Rect frame = position;
            var area = Screen.mainWindowDisplayInfo.workArea;
            float scale = EditorGUIUtility.pixelsPerPoint;
            var work = new Rect(area.x / scale, area.y / scale, area.width / scale, area.height / scale);
            frame.size = Vector2.Max(frame.size, new Vector2(384, 680));
            // Leave a window restored on a different display on that display.
            if (work.Contains(frame.position))
            {
                frame.size = Vector2.Min(frame.size, Vector2.Max(minSize, work.size - new Vector2(16, 56)));
                frame.x = Mathf.Clamp(frame.x, work.xMin + 8, work.xMax - frame.width - 8);
                frame.y = Mathf.Clamp(frame.y, work.yMin + 40, work.yMax - frame.height - 16);
            }
            position = frame;
        }

        void OnEnable()
        {
            Fit();
            EditorApplication.playModeStateChanged += ModeChanged;
        }

        // The other languages need more room for the same words.
        void Fit()
        {
            titleContent = new GUIContent(T("控制台"));
            minSize = new Vector2(Words.Language == Language.Chinese ? 320 : 360, 210);
        }

        // Written anew in the language chosen, on the same page.
        public void Translate()
        {
            Fit();
            // Said in the language from before. What still holds is found again.
            notice = micNotice = outputNotice = materialNotice = dropNotice = null;
            plainModel = false;
            hotkeyNotice = null;
            if (mode == null) return;
            var restore = KeepChoices();
            CreateGUI();
            restore();
        }

        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= ModeChanged;
            StopReading();
            ClearPictures();
            ClearExpressionPictures();
            if (preview) { preview.Marked = null; preview.TryShapes(); }
            preview = null;
            boundSession = null;
        }

        void ModeChanged(PlayModeStateChange state)
        {
            KeepFonts();
            preview = null;
            saved = null;
            Refresh(state == PlayModeStateChange.EnteredPlayMode);
        }

        static string NoScene => T("此場景無法顯示角色。請停止 Play 後按「▶ 開始使用」。");
        Button begin, end;
        // Replaced in tests, which run in Play themselves.
        internal static System.Action EndPlay = EditorApplication.ExitPlaymode;

        // The way in and the way out share one place.
        void BuildBegin(VisualElement header)
        {
            begin = ActionButton(header, T("▶ 開始使用"), "begin", PrefabPreviewScene.Play);
            begin.AddToClassList("next");
            begin.tooltip = T("開啟預覽場景並進入 Play，首次會自動建立場景。");
            end = ActionButton(header, T("■ 停止使用"), "end", () =>
            {
                // Hiding the character is right beside it, and viewers would see the picture go.
                if (preview && preview.Outputting)
                    Ask(T("輸出中，確定要停止使用？\nOBS 的角色畫面會中斷，追蹤與麥克風也會關閉。"), T("停止使用"), () => EndPlay());
                else EndPlay();
            });
            end.tooltip = T("關閉追蹤、麥克風與輸出，並結束 Play。設定會自動保存。");
        }

        void RefreshBegin(bool playing)
        {
            begin.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            begin.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
            Display(end, playing);
            end.SetEnabled(EditorApplication.isPlayingOrWillChangePlaymode);
            RefreshStatus(playing);
            Display(mode, playing && EditorApplication.isPaused);
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            CloseMenu();
            CloseQuestion();
            root.Clear();
            var shell = Add(root, "studio");
            shell.EnableInClassList("light", !EditorGUIUtility.isProSkin);
            shell.EnableInClassList("wordy", Words.Language != Language.Chinese);
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(Styles);
            if (sheet) shell.styleSheets.Add(sheet);

            UseFont(shell);
            WatchMenu(shell);
            var header = Add(shell, "header");
            Text(header, ProductName, "brand");
            var actions = Add(header, "header-actions");
            mode = Text(actions, T("已暫停"), "mode");
            BuildStatus(header, actions);
            BuildBegin(actions);
            var nav = Add(shell, "tabs");
            BuildSetupNotice(shell);
            BuildArmGuide(shell);
            foreach (int i in Order)
            {
                int index = i;
                var tab = new Button(() => Select(index)) { text = T(Titles[i]), name = "tab-" + i };
                tab.AddToClassList("tab");
                nav.Add(tab);
                tabs[i] = tab;
            }
            foreach (int i in Order.Append(DiagnosticsPage).Append(AboutPage))
            {
                var page = new ScrollView(ScrollViewMode.Vertical) { name = "page-" + i };
                page.AddToClassList("page");
                pages[i] = page;
                shell.Add(page);
            }

            saved = null;
            syncSettings.Clear();
            syncSaved.Clear();
            settingsBodies.Clear();
            sectionResets.Clear();
            BuildDaily(pages[0]);
            BuildCalibration(pages[1]);

            BuildSettings(pages[2]);

            BuildDiagnostics(pages[3]);
            BuildWardrobe(pages[4]);
            BuildExpressions(pages[5]);
            BuildMotion(pages[6]);
            BuildAbout(pages[AboutPage]);

            Select(Mathf.Clamp(selected, 0, pages.Length - 1));
            OnInspectorUpdate();
        }

        // Settings, expressions, motion.
        static bool SharesSettings(int page) => page == 2 || page == 5 || page == 6;

        void Select(int index)
        {
            selected = index;
            StopReading();
            hotkeyNotice = null;
            CloseMenu();
            CloseMaterial();
            CloseExpression();
            CloseLivePicker();
            lastExpressions.Clear();
            for (int i = 0; i < pages.Length; i++)
            {
                tabs[i]?.EnableInClassList("selected", i == (index == DiagnosticsPage || index == AboutPage ? SettingsPage : index));
                pages[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (SharesSettings(index)) RefreshSettings();
            if (index == 2) RefreshSetup(EditorApplication.isPlaying);
            if (index == 3) RefreshDiagnostics();
        }

        // Refresh never opens an input or modifies the model.
        void OnInspectorUpdate() => Refresh(EditorApplication.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode);

        void Refresh(bool playing)
        {
            if (mode == null) return;
            KeepFonts();
            if (!playing) preview = null;
            else if (!preview || !preview.isActiveAndEnabled) preview = FindObjectOfType<AvatarPreview>();
            var session = preview && preview.isActiveAndEnabled ? preview.TrackingFace : null;
            if (session != boundSession)
            {
                if (session == null)
                {
                    // Clear labels and shape paths from the previous instance on leaving Play.
                    StopReading();
                    hotkeyNotice = null;
                    pages[3].Clear();
                    BuildDiagnostics(pages[3]);
                }
            }
            RefreshBegin(playing);
            RefreshSetup(playing);
            RefreshDaily(session, playing);
            // Also after the start, until the first character is there. Not while one takes the place of another.
            rootVisualElement.Q(className: "studio").EnableInClassList("idle", !Dressing || (session == null && !preview.Loading));
            RefreshQuestion();
            RefreshWardrobe(playing);
            RefreshExpressions(playing);
            RefreshMotion(playing);
            RefreshArmGuide();
            RefreshCalibration(session);
            if (SharesSettings(selected) || session == null) RefreshSettings();
            if (selected == 3 || session == null) RefreshDiagnostics();
        }

        static string State(TrackerStats stats, double now) => stats.Error != null ? T("異常") :
            !stats.Ready ? T("載入中") : stats.Tracking(now) ? T("追蹤中") : T("未偵測到");

        static VisualElement Add(VisualElement parent, string style)
        {
            var element = new VisualElement();
            element.AddToClassList(style);
            parent.Add(element);
            return element;
        }

        static Label Text(VisualElement parent, string text, string style)
        {
            var label = new Label(text);
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        static VisualElement Section(VisualElement page, string title)
        {
            Text(page, title, "heading");
            return Add(page, "summary");
        }

        static Label Row(VisualElement section, string title)
        {
            var row = Add(section, "row");
            Text(row, title, "key");
            return Text(row, "", "value");
        }

        static Foldout Group(VisualElement page, string title, bool expanded = false)
        {
            var group = new Foldout { text = title, value = expanded };
            group.AddToClassList("guide");
            page.Add(group);
            return group;
        }
    }
}
