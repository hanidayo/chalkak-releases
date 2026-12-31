using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chalkak
{
    public enum NameMode { Program, Title }
    public enum FullScope { AllMonitors, PrimaryOnly }
    public enum CaptureTarget { Full, MouseMonitor, ActiveWindow, Region }
    public enum Sensitivity { Strict, Normal, Loose }
    public enum RecordFormat { Mp4, Gif }

    public class AppSettings
    {
        public string SaveFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "찰칵");
        public bool ShowPreview { get; set; } = true;
        public bool PlaySound { get; set; } = true;
        public string SoundName { get; set; } = "beepshot";          // beepshot / shot / burst / soft / custom
        public int SoundVolume { get; set; } = 80;               // 0~100
        public string SoundCustomPath { get; set; } = "";
        public bool IncludeCursor { get; set; } = false;
        public NameMode NameMode { get; set; } = NameMode.Program;
        public FullScope FullScope { get; set; } = FullScope.AllMonitors;

        public int DelaySeconds { get; set; } = 3;
        public CaptureTarget DelayTarget { get; set; } = CaptureTarget.Full;

        public double RepeatIntervalSec { get; set; } = 0.5;
        public double RepeatDurationSec { get; set; } = 30;
        public CaptureTarget RepeatTarget { get; set; } = CaptureTarget.Full;
        public bool GroupSimilar { get; set; } = true;
        public Sensitivity SimilarSensitivity { get; set; } = Sensitivity.Strict;
        public int MaxRepeatFrames { get; set; } = 600;

        public RecordFormat RecordFormat { get; set; } = RecordFormat.Mp4;
        public CaptureTarget RecordTarget { get; set; } = CaptureTarget.Region;
        public bool RecordSystemAudio { get; set; } = true;
        public bool RecordMic { get; set; } = false;
        public bool RecordCursor { get; set; } = true;
        public bool RecordReveal { get; set; } = true;           // 녹화가 끝나면 저장 폴더를 열고 파일을 선택
        public int RecordFps { get; set; } = 15;                 // MP4: 10 / 15 / 30
        public int RecordMaxSec { get; set; } = 120;             // 10~120
        public int RecordCountdown { get; set; } = 3;            // 시작 전 카운트다운(초), 0 = 바로 시작

        public string TextLanguage { get; set; } = "auto";       // 글자 복사: auto 또는 언어 태그(ko, en-US …)
        public bool TextJoinLines { get; set; } = false;         // 글자 복사: 줄바꿈 없이 한 줄로 복사

        public string AiProvider { get; set; } = "claude";       // claude / openai / gemini (키는 여기 저장하지 않는다)
        public string AiMode { get; set; } = "";                 // plan = 월 구독, api = API 키, 빈 값 = 자동
        public bool PersonalClaude { get; set; } = false;        // 본인 PC 전용: Claude 구독 연결
        public bool TransWithImage { get; set; } = false;        // 번역: false = 글자만 보냄, true = 그림도 함께 보냄
        public bool AiBest { get; set; } = false;                // false = 빠르고 저렴, true = 더 정확
        public Dictionary<string, DateTime> NoticeUntil { get; set; } = new Dictionary<string, DateTime>();   // 유의사항을 닫아 둔 기한 (UTC)

        public bool AutoStart { get; set; } = false;
        public bool CloseToTray { get; set; } = true;
        public bool FirstRunDone { get; set; } = false;
        public bool AutoUpdate { get; set; } = true;
        public string LastUpdateCheck { get; set; } = "";

        public Dictionary<string, string> Hotkeys { get; set; } = DefaultHotkeys();

        public static Dictionary<string, string> DefaultHotkeys() => new Dictionary<string, string>
        {
            { "full", "Ctrl+Alt+PrtSc" },
            { "monitor", "Ctrl+Alt+M" },
            { "mouse", "Ctrl+Alt+P" },
            { "window", "Ctrl+Alt+W" },
            { "region", "Ctrl+Alt+A" },
            { "scrollAuto", "Ctrl+Alt+S" },
            { "scrollManual", "Ctrl+Alt+Shift+S" },
            { "delay", "Ctrl+Alt+D" },
            { "repeat", "Ctrl+Alt+R" },
            { "record", "Ctrl+Alt+V" },
            { "recordStop", "Ctrl+Alt+Shift+V" },
        };

        // ---------- 저장/불러오기 ----------
        [JsonIgnore] public static AppSettings Current { get; private set; } = new AppSettings();

        public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "찰칵");
        public static string TempRoot => Path.Combine(DataDir, "Temp");
        static string FilePath => Path.Combine(DataDir, "settings.json");

        static JsonSerializerOptions Opt()
        {
            var o = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            o.Converters.Add(new JsonStringEnumConverter());
            return o;
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Opt());
                    if (s != null) Current = s;
                }
            }
            catch { Current = new AppSettings(); }   // 깨진 설정은 기본값으로 복구
            Current.Validate();
        }

        public void Save()
        {
            try
            {
                Validate();
                Directory.CreateDirectory(DataDir);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opt()));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch { }
        }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(SaveFolder)) SaveFolder = new AppSettings().SaveFolder;
            if (DelaySeconds < 1 || DelaySeconds > 60) DelaySeconds = 3;
            if (!(RepeatIntervalSec >= 0.05) || RepeatIntervalSec > 60) RepeatIntervalSec = 0.5;
            if (!(RepeatDurationSec >= 1) || RepeatDurationSec > 3600) RepeatDurationSec = 30;
            if (MaxRepeatFrames < 10 || MaxRepeatFrames > 5000) MaxRepeatFrames = 600;
            if (SoundVolume < 0 || SoundVolume > 100) SoundVolume = 80;
            if (string.IsNullOrWhiteSpace(SoundName) || !(SoundName == "custom" || SoundName == "beepshot" || SoundName == "shot" || SoundName == "burst" || SoundName == "soft")) SoundName = "beepshot";
            if (RecordFps != 10 && RecordFps != 15 && RecordFps != 30) RecordFps = 15;
            if (RecordMaxSec < 10 || RecordMaxSec > 120) RecordMaxSec = 120;
            if (RecordCountdown < 0 || RecordCountdown > 10) RecordCountdown = 3;
            if (NoticeUntil == null) NoticeUntil = new Dictionary<string, DateTime>();
            if (AiProvider != "claude" && AiProvider != "openai" && AiProvider != "gemini") AiProvider = "claude";
            if (Hotkeys == null) Hotkeys = DefaultHotkeys();
            foreach (var kv in DefaultHotkeys())
                if (!Hotkeys.ContainsKey(kv.Key)) Hotkeys[kv.Key] = kv.Value;
        }
    }
}
