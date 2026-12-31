using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        static readonly string[] ShotNames = { "全身", "半身", "特寫" };
        readonly List<(int id, Button button)> shots = new List<(int, Button)>();
        VisualElement shotRow, shotList;
        // The numbers and names that are drawn.
        string shotsShown;
        Button outputToggle, outputWindow, shotSave;
        Label outputHint;
        // Looked up now and then only.
        bool outputShown;
        double outputChecked;
        int outputProcess;
        string outputNotice;
        // Set from starting the output here until its window is closed again. Survives reloading scripts.
        const string OutputStarted = "Studio.OutputStarted";
        static double closeUntil, closeNext;

        static string OutputProgram =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "../UserSettings/StudioOutput/KonekebaOutput.exe"));

        void BuildOutput(VisualElement page)
        {
            Text(page, T("OBS 輸出"), "part");
            var row = Add(page, "controls");
            row.name = "output-row";
            outputToggle = ActionButton(row, T("開始輸出"), "output-toggle", ToggleOutput);
            outputWindow = ActionButton(row, T("顯示輸出視窗"), "output-window", OpenOutputWindow);
            outputWindow.tooltip = T("OBS：「遊戲擷取」選 KonekebaOutput，勾選「允許透明」。\n視窗越大畫面越清楚，1080p 螢幕建議將視窗最大化。");
            shotRow = Add(page, "controls");
            shotRow.name = "shots";
            // These two move to the next line together.
            var end = Add(shotRow, "shot-end");
            shotSave = ActionButton(end, T("保存角度"), "shot-save", () =>
            {
                if (Current) outputNotice = preview.SaveShot() ? null : T("畫面範圍保存失敗，請檢查本機設定檔。");
                OnInspectorUpdate();
            });
            Gear(end, "shot-manage", T("新增、改名或移除畫面。"), ManageShots);
            shotsShown = null;
            RedrawShots();
            outputHint = Text(page, "", "description");
            outputHint.name = "output-hint";
        }

        IEnumerable<int> ShotIds => Enumerable.Range(1, AvatarPreview.ShotCount).Concat(AvatarPreview.MoreShots(Daily).Select(s => s.id));

        string ShotName(int id)
        {
            var own = AvatarPreview.ShotName(Daily, id);
            return own.Length > 0 || id < 1 || id > ShotNames.Length ? own : T(ShotNames[id - 1]);
        }

        string ShotsNow => string.Join("\n", ShotIds.Select(id => id + " " + ShotName(id)));

        void RedrawShots()
        {
            var now = ShotsNow;
            if (now == shotsShown) return;
            shotsShown = now;
            foreach (var (_, old) in shots) old.RemoveFromHierarchy();
            shots.Clear();
            foreach (int id in ShotIds)
            {
                var button = ActionButton(shotRow, ShotName(id), "shot-" + id, () =>
                {
                    outputNotice = null;
                    if (Current) preview.ShowShot(id);
                    OnInspectorUpdate();
                });
                button.tooltip = ShotName(id) + "\n" + T("切換 OBS 畫面範圍，依模型保存。");
                button.PlaceBehind(shotSave.parent);
                shots.Add((id, button));
            }
        }

        // Names are shared by all models, the framings are not.
        void ManageShots()
        {
            if (!Current) return;
            var box = Popup(T("管理畫面"), true);
            shotList = new ScrollView(ScrollViewMode.Vertical) { name = "shot-list" };
            shotList.AddToClassList("question-body");
            box.Add(shotList);
            Text(box, T("新增時會使用目前的畫面角度。名稱由所有角色共用，角度依模型保存。"), "description");
            var actions = Add(box, "question-actions");
            Button add = null;
            add = ActionButton(actions, T("＋ 新增畫面"), "shot-add", () =>
            {
                if (!Current) return;
                var used = ShotIds.Select(ShotName).ToList();
                int number = used.Count + 1;
                while (used.Contains(F("畫面 {0}", number))) number++;
                preview.AddShot(F("畫面 {0}", number));
                OnInspectorUpdate();
                ListShots();
                shotList.Query<TextField>().Last()?.Focus();
            });
            ActionButton(actions, T("完成"), "shot-done", CloseQuestion).AddToClassList("live");
            ListShots();

            void ListShots()
            {
                shotList.Clear();
                add.SetEnabled(AvatarPreview.MoreShots(Daily).Count < AvatarPreview.MaxMoreShots);
                foreach (int id in ShotIds)
                {
                    var row = Add(shotList, "controls");
                    var field = new TextField { name = "shot-name-" + id, maxLength = AvatarPreview.MaxShotName, isDelayed = true };
                    field.AddToClassList("shot-name");
                    field.SetValueWithoutNotify(ShotName(id));
                    field.RegisterValueChangedCallback(e =>
                    {
                        e.StopPropagation();
                        // The usual name itself is not an own one, so it still follows the language.
                        if (Current) preview.RenameShot(id, id <= ShotNames.Length && e.newValue.Trim() == T(ShotNames[id - 1]) ? "" : e.newValue);
                        field.SetValueWithoutNotify(ShotName(id));
                        OnInspectorUpdate();
                    });
                    row.Add(field);
                    var remove = Cross(row, "shot-remove-" + id, T("移除"), () =>
                    {
                        if (!Current) return;
                        Ask(F("移除畫面「{0}」？\n按鍵與各模型的角度會一併刪除，無法復原。", ShotName(id)), T("移除"),
                            () => { if (Current) preview.RemoveShot(id); }, back: ManageShots);
                    });
                    // Keeps its place, so that the names stay equally wide.
                    remove.style.visibility = id > AvatarPreview.ShotCount ? Visibility.Visible : Visibility.Hidden;
                }
            }
        }

        void ToggleOutput()
        {
            outputNotice = null;
            if (!preview) return;
            if (preview.Outputting)
            {
                preview.StopOutput();
                CloseOutputWindow();
            }
            else if (Current && !preview.StartOutput()) outputNotice = T("無法輸出，詳見 Console。");
            else if (preview.Outputting)
            {
                SessionState.SetBool(OutputStarted, true);
                if (File.Exists(OutputProgram)) OpenOutputWindow();
            }
            OnInspectorUpdate();
        }

        // Leaving Play ends the output, also when the panel is closed. A window that was only opened to set up OBS stays.
        [InitializeOnLoadMethod]
        static void WatchPlay() => EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingPlayMode && SessionState.GetBool(OutputStarted, false)) CloseOutputWindow();
        };

        // Asks the window to close, as its own × does. One that is still opening is asked again for a while.
        static void CloseOutputWindow()
        {
            SessionState.SetBool(OutputStarted, false);
            EditorApplication.update -= KeepClosing;
            closeUntil = EditorApplication.timeSinceStartup + 5;
            closeNext = 0;
            EditorApplication.update += KeepClosing;
            KeepClosing();
        }

        static void KeepClosing()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < closeNext) return;
            closeNext = now + .5;
            if (AskToClose(OutputProgram) && now < closeUntil) return;
            EditorApplication.update -= KeepClosing;
            closeUntil = 0;
        }

        // The running copies of exactly this file. Another project has its own output window with the same name.
        public static List<Process> Running(string program)
        {
            var found = new List<Process>();
            foreach (int id in RunningIds(program))
                try { found.Add(Process.GetProcessById(id)); }
                // It closed meanwhile.
                catch (ArgumentException) { }
            return found;
        }

        // Asks Windows itself. The same through Process stops the Editor for so long that hair visibly jumps.
        public static List<int> RunningIds(string program)
        {
            var found = new List<int>();
#if UNITY_EDITOR_WIN
            var ids = new int[1024];
            int size;
            while (K32EnumProcesses(ids, ids.Length * sizeof(int), out size) && size == ids.Length * sizeof(int)) ids = new int[ids.Length * 2];
            for (int i = 0; i < size / sizeof(int); i++)
                if (Runs(ids[i], program)) found.Add(ids[i]);
#endif
            return found;
        }

        // Whether this process was started from exactly this file.
        public static bool Runs(int id, string program)
        {
#if UNITY_EDITOR_WIN
            // Enough to read its path. Those of others and of the system stay closed.
            var process = OpenProcess(0x1000, false, id);
            if (process == IntPtr.Zero) return false;
            int length = processPath.Capacity;
            var path = QueryFullProcessImageName(process, 0, processPath, ref length) ? processPath.ToString() : "";
            CloseHandle(process);
            return path.EndsWith("\\" + Path.GetFileName(program), StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(path, Path.GetFullPath(program), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, RealPath(program), StringComparison.OrdinalIgnoreCase));
#else
            return false;
#endif
        }

#if UNITY_EDITOR_WIN
        // Windows names a process by where its file really is, also when the project lies in a linked folder.
        static string RealPath(string file)
        {
            try
            {
                using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                int length = GetFinalPathNameByHandle(open.SafeFileHandle, processPath, processPath.Capacity, 0);
                if (length <= 0 || length >= processPath.Capacity) return "";
                var path = processPath.ToString();
                return path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + path.Substring(8) :
                    path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
        }
#endif

        // Returns whether any was running.
        static bool AskToClose(string program)
        {
            bool found = false;
            foreach (var process in Running(program))
                using (process)
                {
                    found = true;
                    try { process.CloseMainWindow(); }
                    // It closed by itself meanwhile.
                    catch (InvalidOperationException) { }
                }
            return found;
        }

        // The window is a separate program so OBS never captures the Editor.
        void OpenOutputWindow()
        {
            outputNotice = null;
            // It takes a moment to appear.
            (outputShown, outputChecked) = (true, EditorApplication.timeSinceStartup + 3);
            try
            {
                if (closeUntil > 0)
                {
                    // The last one is on its way out and must not be taken for an open one.
                    EditorApplication.update -= KeepClosing;
                    closeUntil = 0;
                    foreach (var process in Running(OutputProgram))
                        using (process) process.WaitForExit(2000);
                }
                if (ShowRunning(OutputProgram))
                {
                    OnInspectorUpdate();
                    return;
                }
                using (Process.Start(new ProcessStartInfo(OutputProgram)
                    { WorkingDirectory = Path.GetDirectoryName(OutputProgram), UseShellExecute = false })) { }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("Output window not opened: " + e);
                outputNotice = T("無法開啟輸出視窗，詳見 Console。請按「顯示輸出視窗」重試。");
            }
            OnInspectorUpdate();
        }

        // OBS might capture the wrong one of two windows, so an open one comes to the front instead.
        static bool ShowRunning(string program)
        {
            bool found = false;
            foreach (var process in Running(program))
                using (process)
                {
                    found = true;
#if UNITY_EDITOR_WIN
                    var window = process.MainWindowHandle;
                    if (window == IntPtr.Zero) continue;
                    if (IsIconic(window)) ShowWindow(window, 9);
                    SetForegroundWindow(window);
#endif
                }
            return found;
        }

#if UNITY_EDITOR_WIN
        static readonly System.Text.StringBuilder processPath = new System.Text.StringBuilder(1024);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool K32EnumProcesses([System.Runtime.InteropServices.Out] int[] ids, int size, out int used);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int id);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder path, ref int length);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, System.Text.StringBuilder path, int size, uint flags);
#endif

        bool OutputWindowOpen()
        {
            if (EditorApplication.timeSinceStartup <= outputChecked) return outputShown;
            outputChecked = EditorApplication.timeSinceStartup + 2;
            // Usually still the one from last time, which is much quicker than looking through all of them.
            if (outputProcess != 0 && Runs(outputProcess, OutputProgram)) return outputShown = true;
            outputProcess = RunningIds(OutputProgram).FirstOrDefault();
            return outputShown = outputProcess != 0;
        }

        void RefreshOutput()
        {
            bool active = preview && preview.Outputting;
            bool installed = File.Exists(OutputProgram);
            outputToggle.SetEnabled(active || (Current && AvatarOutput.Available));
            bool hidden = active && preview.OutputHidden;
            outputToggle.tooltip = active ? T("結束輸出，並關閉輸出視窗。") : T("開始輸出畫面。");
            outputToggle.text = active ? T("停止輸出") : preview && preview.OutputWasHidden ? T("輸出並顯示角色") : T("開始輸出");
            outputToggle.EnableInClassList("live", active);
            outputWindow.SetEnabled(installed);
            int shot = preview ? preview.OutputShot : 0;
            bool changed = active && preview.ShotChanged;
            RedrawShots();
            foreach (var (id, button) in shots)
            {
                button.SetEnabled(active && Current);
                button.EnableInClassList("live", active && shot == id);
            }
            rootVisualElement.Q("shot-manage")?.SetEnabled(Current);
            shotSave.SetEnabled(changed && Current && preview.CanSaveShot);
            shotSave.tooltip = changed ? F("將目前角度存為「{0}」", ShotName(shot)) : "";
            outputHint.text = outputNotice ?? (!installed ? T("未找到輸出視窗程式。請停止使用後，到「設定」按「檢查並修復程式」。") :
                boundSession == null ? "" :
                !AvatarOutput.Available ? T("專案未安裝 KlakSpout，無法輸出。") :
                active ? OutputWindowOpen() ? hidden ? T("角色已隱藏，不影響收音。") : T("輸出中。OBS 請用「遊戲擷取」，勾選「允許透明」。\n") +
                    (changed ? F("「{0}」已調整。可保存角度，或按「{0}」恢復。", ShotName(shot)) : T("在輸出視窗拖曳或滾動滾輪，可調整畫面。")) :
                    T("輸出視窗未開啟，OBS 無法接收。\n請按「顯示輸出視窗」。") :
                T("尚未輸出。"));
        }
    }
}
