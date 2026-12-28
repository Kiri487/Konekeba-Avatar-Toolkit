using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        static readonly string[] Modes = { "僅臉部", "臉部＋上半身", "完整追蹤（含雙手）" };
        DropdownField characters, outfits, devices, trackingMode;
        Button reloadModel, scan, start, stop, center, release;
        Toggle mirror;
        Label hint;
        FaceSession boundSession;
        bool showingPause;
        string notice;

        // UI commands must still belong to the same model when a click is dispatched.
        bool Current => preview && preview.isActiveAndEnabled && !preview.Loading &&
            boundSession != null && preview.TrackingFace == boundSession;

        // Camera, microphone. Kept here, so another language does not fold them again.
        readonly bool[] deviceOpen = new bool[2];
        Label formatNote;
        Toggle deviceDefaults;
        DropdownField resolution, frameRate;

        void BuildDaily(VisualElement page)
        {
            boundSession = null;
            // First, because it says what to do next.
            hint = Text(page, "", "hint");
            hint.name = "live-hint";
            var modelRow = Add(page, "controls");
            modelRow.name = "model-row";
            // Two lines when the names would have no room beside each other.
            modelRow.RegisterCallback<GeometryChangedEvent>(e =>
                modelRow.EnableInClassList("stacked", e.newRect.width < (Words.Language == Language.Chinese ? 340 : 440)));
            characters = Choice(modelRow, T("角色"), "characters");
            characters.RegisterValueChangedCallback(e =>
            {
                if (Dressing && !preview.Loading && characters.index >= 0 && characters.index < preview.Characters.Count)
                    preview.ChooseCharacter(preview.Characters[characters.index]);
            });
            outfits = Choice(modelRow, T("穿搭"), "outfits");
            outfits.RegisterValueChangedCallback(e =>
            {
                var character = Dressing && !preview.Loading ? preview.WornCharacter : null;
                if (character != null && outfits.index >= 0 && outfits.index < character.outfits.Count)
                    preview.Wear(character, character.outfits[outfits.index]);
            });
            reloadModel = ActionButton(modelRow, T("重載"), "reload-model", () =>
            {
                if (Current) preview.ReloadModel();
                OnInspectorUpdate();
            });
            reloadModel.tooltip = T("重新載入模型，追蹤不會中斷。");
            Text(page, T("追蹤"), "part");
            var cameraRow = Add(page, "controls");
            devices = Choice(cameraRow, T("攝影機"), "devices");
            devices.RegisterValueChangedCallback(e => notice = null);
            scan = ActionButton(cameraRow, T("掃描"), "scan", Scan);
            BuildCameraFormat(DeviceSettings(page, cameraRow, 0, "camera-settings", T("攝影機設定")));
            trackingMode = Choice(page, T("模式"), "tracking-mode");
            trackingMode.choices = Modes.Select(T).ToList();
            trackingMode.RegisterValueChangedCallback(e => notice = null);

            var actions = Add(page, "controls");
            start = ActionButton(actions, T("開始追蹤"), "start", StartOrPause);
            stop = ActionButton(actions, T("停止追蹤"), "stop", () =>
            {
                if (Current)
                {
                    if (boundSession.Webcam) boundSession.Reset();
                    else preview.ToggleFace(false);
                }
                notice = null;
                OnInspectorUpdate();
            });
            var options = Add(page, "controls");
            center = ActionButton(options, T("坐姿置中"), "center", ToggleCenter);
            mirror = new Toggle { text = T("動作鏡像"), name = "mirror" };
            mirror.RegisterValueChangedCallback(e =>
            {
                if (Current) boundSession.Motion.MirrorMotion = e.newValue;
            });
            options.Add(mirror);
            release = ActionButton(page, T("解除手動 IK"), "release", () =>
            {
                if (Current && preview.Hands?.Manual == true) preview.Hands.Select(HandPose.Reset);
                OnInspectorUpdate();
            });
            BuildVoice(page);
            BuildOutput(page);
        }

        // What belongs to a device is set once, so it stays folded behind a gear on the line of the device.
        VisualElement DeviceSettings(VisualElement page, VisualElement row, int device, string id, string tooltip)
        {
            Button gear = null;
            var body = new VisualElement { name = id + "-body" };
            void Show()
            {
                Display(body, deviceOpen[device]);
                gear.EnableInClassList("live", deviceOpen[device]);
            }
            gear = Gear(row, id, tooltip, () =>
            {
                deviceOpen[device] = !deviceOpen[device];
                Show();
            });
            body.AddToClassList("details");
            body.AddToClassList("device");
            page.Add(body);
            Show();
            return body;
        }

        void BuildCameraFormat(VisualElement body)
        {
            formatNote = Text(body, T("追蹤中無法調整，請先停止追蹤。"), "description");
            formatNote.name = "format-note";
            deviceDefaults = new Toggle { text = T("使用裝置預設"), name = "device-defaults" };
            deviceDefaults.RegisterValueChangedCallback(e => SetFormat());
            body.Add(deviceDefaults);
            DropdownField Format(string title, string id, params string[] choices)
            {
                var field = Choice(body, title, id);
                field.choices = choices.ToList();
                field.RegisterValueChangedCallback(e => SetFormat());
                return field;
            }
            resolution = Format(T("尺寸"), "resolution", T("640×480（建議）"), "1280×720", "1920×1080");
            frameRate = Format(T("幀率"), "frame-rate", "30 FPS", "60 FPS");
        }

        void SetFormat()
        {
            if (Current && resolution.index >= 0 && frameRate.index >= 0)
                preview.SetCameraFormat(deviceDefaults.value, resolution.index, frameRate.index);
        }

        void RefreshCameraFormat(FaceSession session, bool active)
        {
            bool automatic = session?.DeviceDefaults ?? Daily.deviceDefaults;
            Display(formatNote, active);
            deviceDefaults.SetEnabled(Current && !active);
            deviceDefaults.SetValueWithoutNotify(automatic);
            resolution.SetEnabled(Current && !active && !automatic);
            resolution.SetValueWithoutNotify(resolution.choices[session?.Resolution ?? Daily.resolution]);
            frameRate.SetEnabled(Current && !active && !automatic);
            frameRate.SetValueWithoutNotify(frameRate.choices[session?.FrameRate ?? Daily.frameRate]);
        }

        // Devices and a mode that were chosen but not started yet, for the same page in another language.
        Action KeepChoices()
        {
            var session = boundSession;
            List<string> cameras = devices.choices, voices = mics.choices;
            int camera = devices.index, way = trackingMode.index, voice = mics.index;
            return () =>
            {
                if (session == null || boundSession != session) return;
                if (!session.Camera.Active)
                {
                    Put(devices, cameras, camera);
                    if (way >= 0) trackingMode.SetValueWithoutNotify(trackingMode.choices[way]);
                }
                if (!preview.Voice.Active) Put(mics, voices, voice);
                OnInspectorUpdate();
            };
        }

        static void Put(DropdownField field, List<string> choices, int index)
        {
            // Never scanned: the field already asks for it.
            if (choices.Count == 0 && field.choices.Count == 0) return;
            field.choices = choices;
            field.SetValueWithoutNotify(index >= 0 ? choices[index] : T("請選擇"));
        }

        static DropdownField Choice(VisualElement parent, string title, string id)
        {
            var field = new DropdownField(title) { name = id };
            field.AddToClassList("choice");
            parent.Add(field);
            return field;
        }

        static Button ActionButton(VisualElement parent, string title, string id, Action callback)
        {
            var button = new Button(callback) { name = id, text = title };
            button.AddToClassList("command");
            parent.Add(button);
            return button;
        }

        void Scan()
        {
            if (!Current || boundSession.Camera.Active) return;
            var previous = devices.index >= 0 ? devices.value : preview.PreferredDevice;
            var found = boundSession.ScanDevices(out _);
            devices.choices = FaceSession.DeviceChoices(found, previous, out string pick);
            bool missing = !string.IsNullOrEmpty(previous) && pick == null;
            devices.SetValueWithoutNotify(pick ?? T("請選擇"));
            notice = found.Length == 0 ? T("未找到攝影機，請檢查連線與權限後重新掃描。") :
                devices.choices.Count == 0 ? T("裝置同名，僅能連接其中一台。") :
                missing ? T("未找到上次的攝影機，請重新選擇。") : null;
            OnInspectorUpdate();
        }

        void StartOrPause()
        {
            if (!Current) return;
            notice = null;
            // A disconnect between drawing and clicking Pause must never turn it into Start.
            if (showingPause) boundSession.PauseCamera();
            else if (!boundSession.Camera.Active && devices.index >= 0 && trackingMode.index >= 0 &&
                !preview.StartTracking(devices.value, (TrackingMode)trackingMode.index))
                notice = T("啟動失敗，請檢查模型、攝影機與追蹤程式。");
            OnInspectorUpdate();
        }

        void RefreshDaily(FaceSession session, bool playing)
        {
            bool loaded = session != null;
            var source = session?.Camera;
            bool active = source?.Active == true;
            showingPause = active;
            bool rebound = session != boundSession || trackingMode.index < 0;
            if (rebound)
            {
                boundSession = session;
                notice = null;
                var last = loaded ? preview.PreferredDevice : "";
                devices.choices = string.IsNullOrEmpty(last) ? new List<string>() : new List<string> { last };
                devices.SetValueWithoutNotify(last.Length > 0 ? last : T("請掃描"));
                trackingMode.SetValueWithoutNotify(T(Modes[(int)(loaded ? preview.PreferredMode : Daily.mode)]));
            }
            if (!Dressing) trackingMode.SetValueWithoutNotify(T(Modes[(int)Daily.mode]));
            // Before that there is no way to scan.
            if (!loaded && devices.choices.Count == 0) devices.SetValueWithoutNotify(Dressing ? T("請掃描") : T("開始後載入"));
            if (active)
            {
                if (!string.IsNullOrEmpty(session.InputDevice) && devices.value != session.InputDevice)
                {
                    devices.choices = new List<string> { session.InputDevice };
                    devices.SetValueWithoutNotify(session.InputDevice);
                }
                trackingMode.SetValueWithoutNotify(T(Modes[(int)session.Mode]));
            }
            if (rebound) outputNotice = null;
            RefreshVoice(rebound);
            RefreshOutput();
            RefreshModelRow(loaded);
            reloadModel.SetEnabled(Current);
            devices.SetEnabled(Current && !active && devices.choices.Count > 0);
            devices.tooltip = devices.index >= 0 ? devices.value : "";
            scan.SetEnabled(Current && !active);
            RefreshCameraFormat(session, active);
            trackingMode.SetEnabled(Current && !active);
            bool supported = loaded && preview.SupportsMode((TrackingMode)trackingMode.index);
            start.SetEnabled(Current && (active || (devices.index >= 0 && supported && FaceCamera.Available)));
            start.text = active ? T("暫停追蹤") : session?.Paused == true ? T("恢復追蹤") : T("開始追蹤");
            start.EnableInClassList("next", start.enabledSelf && !active);
            stop.SetEnabled(Current && (active || session.Paused || (session.Active && !session.Webcam)));
            mirror.SetEnabled(Current);
            mirror.SetValueWithoutNotify(session?.Motion.MirrorMotion ?? true);
            release.style.display = preview && preview.Hands?.Manual == true ? DisplayStyle.Flex : DisplayStyle.None;
            string message = Guidance(session, playing, supported);
            if (preview && preview.Outputting && preview.OutputHidden) message = T("角色已隱藏，輸出仍在進行。") + "\n" + message;
            if (preview && preview.LoadFailed && preview.FailedReason != null)
                message = (loaded ? T("載入失敗，已保留原模型。") : T("載入失敗。")) + Reason(preview.FailedReason) + "\n" + message;
            if (loaded && preview.PreferencesNotSaved) message += T("\n偏好設定保存失敗，請檢查本機設定檔。");
            if (loaded && preview.ChangeSaveFailed) message += T("\n模型設定保存失敗，請檢查本機設定檔。");
            hint.text = message;
        }

        void RefreshModelRow(bool loaded)
        {
            var worn = Dressing ? preview.WornCharacter : null;
            var people = Dressing ? preview.Characters.Select(c => c.name).ToList() : new List<string>();
            if (!characters.choices.SequenceEqual(people)) characters.choices = people;
            var clothes = worn?.outfits.Select(o => o.name).ToList() ?? new List<string>();
            if (!outfits.choices.SequenceEqual(clothes)) outfits.choices = clothes;
            characters.SetValueWithoutNotify(worn?.name ?? (loaded ? preview.ModelName : T("未載入")));
            outfits.SetValueWithoutNotify(worn == null ? "—" : preview.WornOutfit.name);
            characters.tooltip = worn == null ? "" : characters.value;
            outfits.tooltip = worn == null ? "" : outfits.value;
            bool ready = Dressing && !preview.Loading;
            characters.SetEnabled(ready && people.Count > 0);
            outfits.SetEnabled(ready && worn != null);
        }

        string Guidance(FaceSession session, bool playing, bool supported)
        {
            if (!playing) return PressPlay + T("，載入角色。\n攝影機與麥克風不會自動開啟。");
            if (preview && preview.Loading) return T("正在載入模型…");
            if (!Dressing) return NoScene;
            if (preview.NeedsModel) return T("尚無模型。請到「衣櫃」新增角色。");
            if (session == null) return T("請到「衣櫃」選擇可用的模型。");
            var source = session.Camera;
            if (!source.Active)
            {
                if (notice != null) return notice;
                if (session.Active && !session.Webcam) return T("模擬輸入中，攝影機未開啟。");
                if (!FaceCamera.Available) return T("目前平台無法使用攝影機。");
                if (!supported) return T("模型缺少所需骨架，請改用其他模式。");
                if (session.Paused) return T("已暫停並釋放攝影機。");
                if (source.InputStatus.Length > 0) return T("未收到畫面，請檢查連線後重新啟動。");
                if (session.InputDevice != null) return T("輸入中斷，請檢查裝置或重新掃描。");
                if (devices.index < 0) return devices.choices.Count > 0 ? T("請選擇攝影機。") :
                    T("請掃描並選擇攝影機。");
                return preview.Outputting && !preview.OutputHidden ? T("輸出中，攝影機未開啟。") : T("已就緒，攝影機未開啟。");
            }
            if (source.PoseStats.Error != null || source.HandStats.Error != null)
                return T("部分追蹤異常，請停止後重試或切換模式。");
            if (!session.InputReady) return T("等待攝影機與追蹤就緒…");
            if (source.PoseEnabled)
            {
                if (session.Torso.Calibrating) return T("置中中，請保持坐正。");
                if (!SeesPerson(session)) return NobodySeen;
                if (!session.Torso.Shoulders) return T("請後退，讓雙肩入鏡。");
                if (session.Torso.Status.StartsWith("Retry")) return T("雙肩不穩，請坐正後重新置中。");
                if (!session.Torso.Calibrated || !session.Torso.Enabled) return T("請坐正後按「坐姿置中」。");
                if (preview.Hands?.Manual == true) return T("手動 IK 控制中，解除後可恢復手臂追蹤。");
            }
            return source.FaceStats.Tracking(session.Now) ? T("追蹤中，僅在本機處理影像。") : source.PoseEnabled ? T("未偵測到臉部，請面向鏡頭。") : NobodySeen;
        }

        static string NobodySeen => T("未偵測到人物，請檢查鏡頭與光線。");

        static string Rate(TrackerStats stats, double now) => $"{State(stats, now)}  {stats.Fps:0} FPS";
        static string Side(HandState state) => state == HandState.Measured ? T("正常") : state == HandState.Held ? T("保持") : T("未偵測");
    }
}
