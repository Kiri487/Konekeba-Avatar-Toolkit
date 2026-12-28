using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    public sealed partial class StudioWindow
    {
        DropdownField mics;
        Button micScan, micToggle;
        VisualElement micLevel, micMark;
        static readonly string[] MouthModes = { "混合（建議）", "純鏡頭", "純聲音" };
        DropdownField mouthMode;
        Slider micGate, voiceMix, voiceStrength;
        Label micHint, vowelHint;
        DropdownField vowelLanguage;
        Toggle vowelUse;
        Foldout vowelFold;
        Button vowelGo;
        VisualElement speechMic;
        Label speechMicHint;
        bool speechOpen;
        Button vowelCapture;
        string micNotice;

        void BuildVoice(VisualElement page)
        {
            Text(page, T("聲音"), "part");
            var row = Add(page, "controls");
            mics = Choice(row, T("麥克風"), "mics");
            mics.RegisterValueChangedCallback(e => micNotice = null);
            micScan = ActionButton(row, T("掃描"), "mic-scan", ScanMics);
            var settings = DeviceSettings(page, row, 1, "mic-settings", T("麥克風設定"));
            micGate = new Slider(T("雜音門檻 dB"), VoiceMeter.MinGate, VoiceMeter.MaxGate)
                { name = "mic-gate", showInputField = true };
            micGate.AddToClassList("saved");
            micGate.tooltip = T("音量超過直線視為說話。安靜時若會亮起則調高。");
            micGate.RegisterValueChangedCallback(e =>
            {
                if (Current) preview.Voice.Meter.Gate = e.newValue;
            });
            settings.Add(micGate);
            var state = Add(page, "controls");
            micToggle = ActionButton(state, T("開啟麥克風"), "mic-toggle", ToggleMic);
            var meter = Add(state, "meter");
            micLevel = Add(meter, "level");
            micMark = Add(meter, "mark");
            micHint = Text(page, "", "description");
            micHint.name = "mic-hint";
        }

        // How the mouth moves while speaking, below what follows the camera.
        void BuildSpeech(VisualElement page)
        {
            var fold = Group(page, T("說話嘴型"), speechOpen);
            fold.name = "speech";
            Explain(fold, T("所有模型共用，張嘴幅度除外。"));
            fold.RegisterValueChangedCallback(e => { if (e.target == fold) speechOpen = e.newValue; });
            page = fold;
            speechMic = Add(page, "controls");
            speechMic.name = "speech-mic";
            speechMic.AddToClassList("extra");
            speechMicHint = Text(speechMic, "", "description");
            ActionButton(speechMic, T("前往麥克風"), "mic-go", () => GoTo(0, mics)).tooltip = T("到「直播」開啟麥克風。");
            mouthMode = Choice(page, T("驅動方式"), "mouth-mode");
            mouthMode.choices = new List<string>(Array.ConvertAll(MouthModes, T));
            mouthMode.tooltip = T("混合：以鏡頭為主，聲音輔助。未偵測到臉部時改用聲音。");
            mouthMode.RegisterValueChangedCallback(e =>
            {
                if (Current && mouthMode.index >= 0) preview.SetMouthMode((MouthMode)mouthMode.index);
            });
            voiceMix = new Slider(T("聲音比例") + " (%)", MouthMixer.MinMix * 100, 100) { name = "voice-mix", showInputField = true };
            voiceMix.AddToClassList("saved");
            voiceMix.tooltip = T("僅用於混合模式。越高，說話時嘴張得越明顯。");
            voiceMix.RegisterValueChangedCallback(e => { if (Current) preview.Mouth.Mix = Mathf.Round(e.newValue) / 100; });
            page.Add(voiceMix);
            voiceStrength = new Slider(T("張嘴幅度"), MouthMixer.MinStrength, MouthMixer.MaxStrength)
                { name = "voice-strength", showInputField = true };
            voiceStrength.AddToClassList("model-only");
            voiceStrength.tooltip = T("聲音控制的開口大小，依模型保存。");
            voiceStrength.RegisterValueChangedCallback(e => { if (Current) preview.Mouth.Strength = e.newValue; });
            page.Add(voiceStrength);
            var vowels = Add(page, "controls");
            vowelUse = new Toggle { text = T("依母音改變嘴型"), name = "vowel-use", tooltip = T("關閉時僅控制開口大小。") };
            vowelUse.RegisterValueChangedCallback(e => { if (Current) preview.UseVowels = e.newValue; });
            vowels.Add(vowelUse);
            vowelGo = ActionButton(vowels, T("前往校正"), "vowel-go", () =>
            {
                vowelFold.value = true;
                GoTo(1, vowelFold);
            });
            vowelGo.tooltip = T("校正後才能依母音改變嘴型。");
        }

        void GoTo(int page, VisualElement target)
        {
            Select(page);
            // Once the page has a layout.
            pages[page].schedule.Execute(() => ((ScrollView)pages[page]).ScrollTo(target)).StartingIn(50);
        }

        void BuildVowels(VisualElement page)
        {
            vowelLanguage = Choice(page, T("語言"), "vowel-language");
            vowelLanguage.choices = new List<string>(Array.ConvertAll(VowelSet.All, s => T(s.Name)));
            vowelLanguage.tooltip = T("請選擇最熟悉的語言校正一次，其他語言將套用相近母音。");
            vowelLanguage.RegisterValueChangedCallback(e =>
            {
                if (Current && vowelLanguage.index >= 0) preview.SetLanguage(VowelSet.All[vowelLanguage.index]);
            });
            vowelCapture = ActionButton(page, "", "vowel-capture", ToggleVowels);
            vowelHint = Text(page, "", "description");
            vowelHint.name = "vowel-hint";
        }

        void ScanMics()
        {
            if (!Current || preview.Voice.Active) return;
            var previous = mics.index >= 0 ? mics.value : preview.PreferredMic;
            string[] found;
            try { found = MicInput.Devices(); }
            catch (Exception) { found = Array.Empty<string>(); }
            mics.choices = MicInput.Choices(found, previous, out string pick);
            mics.SetValueWithoutNotify(pick ?? T("請選擇"));
            micNotice = found.Length == 0 ? T("未找到麥克風，請檢查連線與權限。") :
                mics.choices.Count == 0 ? T("裝置同名，僅能連接其中一支。") :
                pick == null && !string.IsNullOrEmpty(previous) ? T("未找到上次的麥克風，請重新選擇。") : null;
            OnInspectorUpdate();
        }

        void ToggleMic()
        {
            micNotice = null;
            // Off always works, even while a model loads. A failure between drawing
            // and clicking Off must never reopen the device.
            if (micToggle.ClassListContains("live"))
            {
                if (preview) preview.StopVoice();
            }
            else if (Current && mics.index >= 0) preview.StartVoice(mics.value);
            OnInspectorUpdate();
        }

        void ToggleVowels()
        {
            if (!preview) return;
            if (preview.Voice.Vowels.Capture != null) preview.CancelVowels();
            else if (Current) preview.StartVowels();
            OnInspectorUpdate();
        }

        const double Unheard = 4;
        double heard;

        void RefreshVowels(MicInput voice)
        {
            var vowels = voice?.Vowels;
            var capture = vowels?.Capture;
            double now = UnityEditor.EditorApplication.timeSinceStartup;
            if (capture == null || voice.Meter.Speaking) heard = now;
            bool ready = voice == null ? Saved.vowels : vowels.Profile != null;
            var language = vowels?.Set ?? VowelSet.Find(Daily.language);
            vowelLanguage.SetEnabled(Current && capture == null);
            vowelLanguage.SetValueWithoutNotify(T(language.Name));
            Display(vowelGo, voice != null && !ready);
            vowelUse.SetEnabled(Current && ready && capture == null);
            vowelUse.SetValueWithoutNotify(ready && (voice == null ? !Daily.vowelsOff : preview.UseVowels));
            vowelCapture.SetEnabled(capture != null || (Current && voice.State == VoiceState.Live));
            vowelCapture.text = capture != null ? T("取消校正") : ready ? F("重新校正{0}母音", T(language.Name)) : F("校正{0}母音", T(language.Name));
            vowelCapture.EnableInClassList("live", capture != null);
            if (voice == null) vowelHint.text = ready ? F("{0}母音已校正。", T(language.Name)) : F("{0}母音尚未校正。", T(language.Name));
            else if (capture != null && !capture.Done)
            {
                var set = capture.Set;
                string step = F("{0}/{1}　", capture.Index + 1, set.Count);
                // Speech must stop before the next vowel begins.
                vowelHint.text = capture.Paused && voice.Meter.Speaking ? step + T("請暫停發聲。若無反應，到「直播」按麥克風旁的齒輪，調高雜音門檻。") :
                    F("{0}長音「{1}」（{2}）　{3:P0}", step, set.Symbols[capture.Index], T(set.Examples[capture.Index]), capture.Progress) +
                    (voice.Muted || now - heard > Unheard ? T("\n未偵測到聲音，請檢查靜音鍵與權限。") : "");
            }
            else if (preview && preview.VowelNotice != null && !voice.Meter.Speaking) vowelHint.text = preview.VowelNotice;
            else if (!ready) vowelHint.text = F("{0}尚未校正，目前僅控制開口大小。請依提示各念約一秒，不保存聲音。", T(language.Name)) +
                (voice.State == VoiceState.Live ? "" : T("\n請先到「直播」開啟麥克風。"));
            else if (!preview.UseVowels) vowelHint.text = T("母音嘴型已關閉，可在「表情」的「說話嘴型」開啟。");
            else if (voice.State == VoiceState.Live && voice.Device != vowels.Profile.device)
                vowelHint.text = T("麥克風與校正時不同，辨識不準時請重新校正。");
            else if (voice.State != VoiceState.Live) vowelHint.text = T("已校正。重新校正需先到「直播」開啟麥克風。");
            else vowelHint.text = vowels.Current >= 0 ? T("辨識：") + vowels.Set.Symbols[vowels.Current] :
                voice.Meter.Speaking ? T("辨識：") + "—" : T("已校正，目前安靜。");
        }

        void RefreshVoice(bool rebound)
        {
            var voice = preview && preview.isActiveAndEnabled ? preview.Voice : null;
            bool active = voice?.Active == true;
            if (rebound)
            {
                micNotice = null;
                var last = voice == null ? "" : active ? voice.Device : preview.PreferredMic;
                mics.choices = string.IsNullOrEmpty(last) ? new List<string>() : new List<string> { last };
                mics.SetValueWithoutNotify(string.IsNullOrEmpty(last) ? T("請掃描") : last);
            }
            if (voice == null) mics.SetValueWithoutNotify(T("開始後載入"));
            mics.SetEnabled(Current && !active && mics.choices.Count > 0);
            micScan.SetEnabled(Current && !active);
            micToggle.tooltip = T("麥克風不隨攝影機暫停。");
            micToggle.SetEnabled(active || (Current && (mics.index >= 0 && MicInput.Available)));
            micToggle.text = active ? T("關閉麥克風") : voice?.State == VoiceState.Failed ? T("重新開啟") : T("開啟麥克風");
            micToggle.EnableInClassList("live", active);
            micGate.SetEnabled(Current);
            var meter = voice?.Meter;
            float gate = meter?.Gate ?? Daily.voiceGate;
            micGate.SetValueWithoutNotify(gate);
            var mode = voice != null ? preview.Mouth.Mode : Daily.mouth;
            mouthMode.SetEnabled(Current);
            mouthMode.SetValueWithoutNotify(T(MouthModes[(int)mode]));
            voiceMix.SetEnabled(Current && mode == MouthMode.Hybrid);
            voiceMix.SetValueWithoutNotify(Mathf.Round((voice != null ? preview.Mouth.Mix : Daily.voiceMix) * 100));
            Display(speechMic, Current && !active && mode != MouthMode.Camera);
            speechMicHint.text = mode == MouthMode.Voice ? T("純聲音模式需開啟麥克風。") :
                voice != null && preview.TrackingFace?.Camera.Active == true ? T("麥克風未開啟，嘴型僅依鏡頭。") : T("鏡頭與麥克風都未開啟。");
            voiceStrength.SetEnabled(Current && mode != MouthMode.Camera);
            voiceStrength.SetValueWithoutNotify(voice != null ? preview.Mouth.Strength : 1);
            micMark.style.left = Percent(gate);
            RefreshVowels(voice);
            micLevel.style.width = Percent(active ? meter.Decibels : VoiceMeter.Floor);
            micLevel.EnableInClassList("live", active && meter.Speaking);
            micHint.text = micNotice ?? (voice == null ? "" :
                voice.State == VoiceState.Failed ? T("收音中斷，請檢查連線與權限後重新開啟。") :
                voice.State == VoiceState.Starting ? T("等待麥克風聲音…") :
                voice.Muted ? T("未偵測到聲音，請檢查靜音鍵與權限。") :
                active ? (meter.Speaking ? T("收音中 · 說話") : T("收音中 · 安靜")) :
                mode == MouthMode.Voice ? T("純聲音模式需開啟麥克風。") :
                !MicInput.Available ? T("目前平台無法使用麥克風。") :
                T("已關閉。僅在本機分析，不播放、不錄音。"));
        }

        static Length Percent(float db) =>
            Length.Percent(100 * Mathf.InverseLerp(VoiceMeter.Floor, 0, db));
    }
}
