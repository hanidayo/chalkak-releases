using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Chalkak
{
    public partial class SettingsWindow : ChromeWindow
    {
        static SettingsWindow instance;
        readonly AppSettings S = AppSettings.Current;
        StackPanel card;
        readonly Dictionary<string, TextBlock> hotkeyStatus = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, TextBox> hotkeyBoxes = new Dictionary<string, TextBox>();
        TextBlock folderText;

        public static void ShowSingleton()
        {
            if (instance == null) { instance = new SettingsWindow(); instance.Show(); }
            if (instance.WindowState == WindowState.Minimized) instance.WindowState = WindowState.Normal;
            instance.Activate();
        }

        /// <summary>연결 탭을 바로 연다</summary>
        internal static void ShowConnect()
        {
            lastTab = 4;
            ShowSingleton();
            var tabs = instance.TabHost.Child as StackPanel;
            if (tabs != null) ((RadioButton)tabs.Children[4]).IsChecked = true;
        }

        SettingsWindow()
        {
            InitializeComponent();
            Build();
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            instance = null;
            S.Save();
            if (!S.CloseToTray) Dispatcher.BeginInvoke(new Action(() => App.Quit()));
        }

        // =============================================================== 구성
        static Brush Res(string k) { return (Brush)Application.Current.FindResource(k); }

        static int lastTab;
        static readonly string[] TabNames = { "일반", "캡처", "녹화", "소리", "연결", "단축키", "정보" };

        void Build()
        {
            string group = "settingsTabs";
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < TabNames.Length; i++)
            {
                int idx = i;
                var rb = new RadioButton { Content = TabNames[i], GroupName = group, Style = (Style)Application.Current.FindResource("TabButton"), Padding = new Thickness(16, 7, 16, 7) };
                rb.Checked += (s, e) => ShowTab(idx);
                if (i == lastTab) rb.IsChecked = true;
                sp.Children.Add(rb);
            }
            TabHost.CornerRadius = new CornerRadius(21);
            TabHost.Background = Res("CardBg");
            TabHost.Padding = new Thickness(4);
            TabHost.Child = sp;
        }

        void ShowTab(int i)
        {
            lastTab = i;
            Root.Children.Clear();
            hotkeyBoxes.Clear(); hotkeyStatus.Clear();
            switch (i)
            {
                case 0: BuildGeneral(); break;
                case 1: BuildCapture(); break;
                case 2: BuildRecord(); break;
                case 3: BuildSound(); break;
                case 4: BuildConnect(); break;
                case 5: BuildHotkeys(); break;
                default: BuildAbout(); break;
            }
        }

        void BuildGeneral()
        {
            Section("저장");
            folderText = new TextBlock { Text = S.SaveFolder, MaxWidth = 230, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Foreground = Res("TextSecondary"), ToolTip = S.SaveFolder };
            var folderBtn = SmallBtn("변경…"); folderBtn.Click += (s, e) => ChooseFolder();
            var openBtn = SmallBtn("열기"); openBtn.Margin = new Thickness(6, 0, 0, 0); openBtn.Click += (s, e) => ExplorerUtil.OpenFolder(S.SaveFolder);
            Row("저장 폴더", Horiz(folderText, folderBtn, openBtn), "캡처하면 이 폴더에 PNG로 자동 저장돼요.");
            Row("캡처 후 바로 편집 창 열기", Switch(S.ShowPreview, v => { S.ShowPreview = v; S.Save(); }), "끄면 편집 창 없이 저장만 하고 알림으로 알려줘요.");
            Row("마우스 커서 포함", Switch(S.IncludeCursor, v => { S.IncludeCursor = v; S.Save(); }), "영역 캡처는 정지된 화면에서 고르기 때문에 커서가 포함되지 않아요.");
            Row("파일 이름", Segmented(S.NameMode, new[] { Tuple.Create("프로그램명", NameMode.Program), Tuple.Create("창 제목", NameMode.Title) }, v => { S.NameMode = v; S.Save(); }),
                "창 캡처 이름: 이름_20261020_143025.png  (창 제목에 개인 정보가 있다면 ‘프로그램명’을 추천해요)");
            Row("전체 화면 범위", Segmented(S.FullScope, new[] { Tuple.Create("모든 모니터", FullScope.AllMonitors), Tuple.Create("주 모니터만", FullScope.PrimaryOnly) }, v => { S.FullScope = v; S.Save(); }));

            Section("시스템");
            Row("Windows 시작 시 자동 실행", Switch(S.AutoStart, v => { S.AutoStart = v; S.Save(); Autostart.Apply(v); }), "트레이에서 조용히 시작해요.");
            Row("설정 창을 닫아도 계속 실행", Switch(S.CloseToTray, v => { S.CloseToTray = v; S.Save(); }), "끄면 설정 창을 닫을 때 찰칵이 완전히 종료돼요.");
        }

        void BuildCapture()
        {
            Section("지연 캡처");
            Row("대기 시간", Stepper(S.DelaySeconds, 1, 60, 1, "0'초'", v => { S.DelaySeconds = (int)v; S.Save(); }));
            Row("캡처 대상", TargetSeg(S.DelayTarget, v => { S.DelayTarget = v; S.Save(); }), "시작할 때 대상이 정해지고, 카운트다운 중 Esc나 클릭으로 취소할 수 있어요.");

            Section("반복 캡처");
            Row("촬영 간격", Stepper(S.RepeatIntervalSec, 0.1, 10, 0.1, "0.0'초'", v => { S.RepeatIntervalSec = Math.Round(v, 2); S.Save(); }), "기본 0.5초");
            Row("총 촬영 시간", Stepper(S.RepeatDurationSec, 1, 600, 1, "0'초'", v => { S.RepeatDurationSec = v; S.Save(); }), "기본 30초. 끝나면 갤러리에서 필요한 사진만 골라 저장해요.");
            Row("캡처 대상", TargetSeg(S.RepeatTarget, v => { S.RepeatTarget = v; S.Save(); }));
            Row("비슷한 사진 묶기", Switch(S.GroupSimilar, v => { S.GroupSimilar = v; S.Save(); }), "묶어도 원본은 그대로예요. 펼치면 모든 사진을 볼 수 있어요.");
            Row("묶는 기준", Segmented(S.SimilarSensitivity, new[] { Tuple.Create("엄격", Sensitivity.Strict), Tuple.Create("보통", Sensitivity.Normal), Tuple.Create("느슨", Sensitivity.Loose) }, v => { S.SimilarSensitivity = v; S.Save(); }),
                "엄격: 작은 글자 변화도 따로 둬요 · 느슨: 더 많이 묶어요");
            Row("최대 촬영 수", Stepper(S.MaxRepeatFrames, 50, 2000, 50, "0'장'", v => { S.MaxRepeatFrames = (int)v; S.Save(); }), "메모리·디스크 보호를 위한 상한이에요.");
        }

        void BuildRecord()
        {
            Section("영상 녹화");
            Row("저장 형식", Segmented(S.RecordFormat, new[] { Tuple.Create("MP4", RecordFormat.Mp4), Tuple.Create("GIF", RecordFormat.Gif) }, v => { S.RecordFormat = v; S.Save(); }),
                "MP4: 화질·용량이 좋고 소리를 넣을 수 있어요.\nGIF: 메신저에서 바로 재생되지만 소리가 없고 최대 30초, 폭 800px로 줄어요.");
            Row("녹화 대상", TargetSeg(S.RecordTarget, v => { S.RecordTarget = v; S.Save(); }), "단축키를 누르면 대상이 정해지고 바로 녹화가 시작돼요. 다시 누르거나 ‘정지’를 누르면 저장돼요.");
            Row("시작 전 카운트다운", Stepper(S.RecordCountdown, 0, 10, 1, "0'초'", v => { S.RecordCountdown = (int)v; S.Save(); }), "대상을 고른 뒤 이 시간만큼 세고 나서 녹화를 시작해요. 0이면 바로 시작해요. 카운트다운 중 Esc나 클릭으로 취소할 수 있어요.");
            Row("최대 녹화 시간", Stepper(S.RecordMaxSec, 10, 120, 10, "0'초'", v => { S.RecordMaxSec = (int)v; S.Save(); }), "최대 2분. 시간이 다 되면 자동으로 멈춰요.");
            Row("프레임 속도 (MP4)", Segmented(S.RecordFps, new[] { Tuple.Create("10", 10), Tuple.Create("15", 15), Tuple.Create("30", 30) }, v => { S.RecordFps = v; S.Save(); }),
                "높을수록 부드럽지만 컴퓨터가 더 힘들어요. 보통은 15를 추천해요.");
            Row("녹화 후 폴더 열기", Switch(S.RecordReveal, v => { S.RecordReveal = v; S.Save(); }), "저장이 끝나면 저장 폴더가 열리고 방금 만든 파일이 선택돼요.");
            Row("마우스 커서 포함", Switch(S.RecordCursor, v => { S.RecordCursor = v; S.Save(); }));

            Section("녹화 소리 (MP4)");
            Row("시스템 소리 포함", Switch(S.RecordSystemAudio, v => { S.RecordSystemAudio = v; S.Save(); }), "영상·음악·게임 등 컴퓨터에서 나오는 소리를 같이 녹음해요.");
            Row("마이크 소리 포함", Switch(S.RecordMic, v => { S.RecordMic = v; S.Save(); }), "기본 마이크로 말하는 소리를 같이 녹음해요. 두 가지를 모두 켜면 섞여서 들어가요.");
        }

        void BuildSound()
        {
            Section("셔터 소리");
            Row("셔터 소리 사용", Switch(S.PlaySound, v => { S.PlaySound = v; S.Save(); }), "끄면 캡처할 때 소리가 나지 않아요.");

            var volLabel = new TextBlock { Width = 42, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Text = S.SoundVolume + "%" };
            var vol = new Slider { Minimum = 0, Maximum = 100, Width = 170, Value = S.SoundVolume, Style = (Style)Application.Current.FindResource("AppleSlider"), VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
            vol.ValueChanged += (s, e) => { S.SoundVolume = (int)Math.Round(vol.Value); volLabel.Text = S.SoundVolume + "%"; };
            vol.PreviewMouseLeftButtonUp += (s, e) => { S.Save(); Sound.Preview(); };
            vol.KeyUp += (s, e) => { S.Save(); Sound.Preview(); };
            Row("음량", Horiz(vol, volLabel), "찰칵 소리의 크기만 조절해요. (윈도우 전체 음량과는 별개예요)");

            Section("소리 종류");
            string group = "shutterSound";
            foreach (var p in Sound.Presets)
            {
                string id = p.Key;
                var rb = new RadioButton { Content = p.Value, GroupName = group, Style = (Style)Application.Current.FindResource("RadioRow"), IsChecked = S.SoundName == id };
                rb.Checked += (s, e) => { S.SoundName = id; S.Save(); Sound.Preview(); };
                var play = SmallBtn("▶ 듣기");
                play.Click += (s, e) => { string prev = S.SoundName; S.SoundName = id; Sound.Preview(); S.SoundName = prev; };
                Row(null, play, null, rb);
            }

            // 내 파일
            var customName = new TextBlock { Text = string.IsNullOrWhiteSpace(S.SoundCustomPath) ? "선택한 파일 없음" : System.IO.Path.GetFileName(S.SoundCustomPath), Foreground = Res("TextSecondary"), MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), ToolTip = S.SoundCustomPath };
            var customRb = new RadioButton { Content = "내 소리 파일 (.wav)", GroupName = group, Style = (Style)Application.Current.FindResource("RadioRow"), IsChecked = S.SoundName == "custom" };
            var pick = SmallBtn("파일 선택…");
            Action pickFile = () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "셔터 소리로 쓸 wav 파일", Filter = "WAV 소리 파일 (*.wav)|*.wav" };
                if (d.ShowDialog(this) != true) { if (string.IsNullOrWhiteSpace(S.SoundCustomPath)) RestoreSoundChoice(); return; }
                S.SoundCustomPath = d.FileName; S.SoundName = "custom"; S.Save();
                customName.Text = System.IO.Path.GetFileName(d.FileName); customName.ToolTip = d.FileName;
                customRb.IsChecked = true;
                Sound.Preview();
            };
            pick.Click += (s, e) => pickFile();
            customRb.Checked += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(S.SoundCustomPath)) { Dispatcher.BeginInvoke(pickFile); return; }
                S.SoundName = "custom"; S.Save(); Sound.Preview();
            };
            Row(null, Horiz(customName, pick), "wav 파일만 지원해요. 짧은 소리(1초 이내)가 좋아요.", customRb);

            var test = SmallBtn("▶ 지금 설정으로 듣기");
            test.Click += (s, e) => Sound.Preview();
            Row("", test);
        }

        void BuildConnect()
        {
            var p = AiProvider.Current;
            Section("사용할 AI");
            Row("AI 선택", Segmented(S.AiProvider, AiProvider.All.Select(x => Tuple.Create(x.Name, x.Id)).ToArray(), v => { S.AiProvider = v; S.Save(); RefreshConnect(); }),
                "번역에 쓸 AI예요. 언제든 바꿀 수 있어요.");
            if (p.PlanAllowed)
                Row("연결 방식", Segmented(p.UsePlan, new[] { Tuple.Create("월 구독", true), Tuple.Create("API 키", false) }, v => { S.AiMode = v ? "plan" : "api"; S.Save(); RefreshConnect(); }),
                    p.UsePlan ? "쓰고 있는 " + p.Name + " 구독의 사용량 안에서 번역해요." : "API 키로 쓴 만큼 요금을 내요.");
            Row("품질", Segmented(S.AiBest, new[] { Tuple.Create("빠르게", false), Tuple.Create("더 정확하게", true) }, v => { S.AiBest = v; S.Save(); }),
                p.UsePlan ? "‘더 정확하게’는 조금 느리고 구독 사용량을 더 써요." : "‘더 정확하게’는 조금 느리고 요금이 더 나와요.");

            Row("그림도 함께 보내기", Switch(S.TransWithImage, v => { S.TransWithImage = v; S.Save(); }),
                "평소에는 읽은 글자만 보내요. 게임 글꼴처럼 글자를 자꾸 잘못 읽을 때 켜면 AI가 그림을 보고 바로잡아요.");

            Section(p.UsePlan ? p.Name + " 구독 연결" : p.Name + " API 키");
            if (p.UsePlan) PlanRow(p); else KeyRow(p);

            Section("보내기 전 유의사항");
            var again = SmallBtn("다시 켜기");
            again.IsEnabled = S.NoticeUntil.Count > 0;
            again.Click += (s, e) => { S.NoticeUntil.Clear(); S.Save(); again.IsEnabled = false; };
            Row("유의사항 다시 켜기", again, "‘하루’나 ‘일주일 열지 않기’로 닫아 둔 안내를 다시 보여 줘요.");
        }

        void RefreshConnect() { Dispatcher.BeginInvoke(new Action(() => { if (lastTab == 4) ShowTab(4); })); }

        void PlanRow(AiProvider p)
        {
            string tool = PlanClient.ToolName(p);
            var status = new TextBlock { Text = "확인하는 중…", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
            var sp = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            sp.Children.Add(status);
            sp.Children.Add(new TextBlock
            {
                Text = "이 PC에 설치된 " + tool + "(" + p.Company + " 공식 프로그램)를 통해 써요. 로그인은 " + tool + "가 직접 하고, 찰칵은 로그인 정보를 보거나 저장하지 않아요.",
                FontSize = 11.5, Foreground = Res("TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 11)
            });
            var guide = SmallBtn(tool + " 설치 안내 ↗"); var login = SmallBtn("로그인"); var again = SmallBtn("상태 확인");
            login.Margin = again.Margin = new Thickness(0, 0, 6, 0);
            login.IsEnabled = false;
            sp.Children.Add(Horiz(again, login, guide));
            card.Children.Add(sp);
            Func<System.Threading.Tasks.Task> check = async () =>
            {
                again.IsEnabled = false; status.Text = "확인하는 중…";
                try
                {
                    var st = await PlanClient.CheckAsync(p);
                    login.IsEnabled = st != PlanClient.State.NotInstalled;
                    status.Text = st == PlanClient.State.Ready ? "구독으로 연결됐어요"
                        : st == PlanClient.State.SignedOut ? tool + " 로그인이 필요해요"
                        : st == PlanClient.State.NotPlan ? tool + "가 구독이 아닌 다른 방식으로 로그인되어 있어요. 구독 계정으로 다시 로그인해 주세요."
                        : tool + "를 먼저 설치해 주세요";
                }
                catch (Exception ex) { status.Text = ex is AiException ? ex.Message : tool + " 상태를 확인하지 못했어요"; login.IsEnabled = true; }
                again.IsEnabled = true;
            };
            again.Click += async (s, e) => await check();
            login.Click += (s, e) => { try { PlanClient.OpenLogin(p); status.Text = "열린 창에서 로그인을 마친 뒤 ‘상태 확인’을 눌러 주세요."; } catch { status.Text = "로그인 창을 열지 못했어요."; } };
            guide.Click += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PlanClient.GuidePage(p)) { UseShellExecute = true }); } catch { } };
            var _ = check();
        }

        void KeyRow(AiProvider p)
        {
            var status = new TextBlock { FontSize = 12, Foreground = Res("TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            var box = new PasswordBox { Style = (Style)Application.Current.FindResource("KeyBox"), Width = 230 };
            var save = SmallBtn("저장"); var test = SmallBtn("연결 시험"); var del = SmallBtn("삭제"); var get = SmallBtn("키 만들기 ↗");
            foreach (var b in new[] { save, test, del, get }) b.Margin = new Thickness(6, 0, 0, 0);
            save.IsEnabled = false;
            Action refresh = () =>
            {
                string m = KeyStore.Masked(p.Id);
                status.Text = m == null ? "키가 없어요" : "저장된 키  " + m;
                test.IsEnabled = del.IsEnabled = m != null;
            };
            box.PasswordChanged += (s, e) => save.IsEnabled = box.Password.Trim().Length > 0;
            save.Click += (s, e) =>
            {
                try { KeyStore.Save(p.Id, box.Password); box.Clear(); refresh(); }
                catch { status.Text = "키를 저장하지 못했어요."; }
            };
            test.Click += async (s, e) =>
            {
                test.IsEnabled = false; status.Text = "확인하는 중…";
                try { await AiClient.TestAsync(p, KeyStore.Load(p.Id) ?? ""); status.Text = "연결됐어요  " + KeyStore.Masked(p.Id); }
                catch (Exception ex) { status.Text = ex.Message; }
                test.IsEnabled = KeyStore.Has(p.Id);
            };
            del.Click += (s, e) => { try { KeyStore.Delete(p.Id); refresh(); } catch { status.Text = "키를 지우지 못했어요."; } };
            get.Click += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p.KeyPage) { UseShellExecute = true }); } catch { } };
            refresh();

            if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = Res("Separator"), Margin = new Thickness(18, 0, 18, 0) });
            var sp = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            sp.Children.Add(new TextBlock { Text = p.Name + "  ·  " + p.Company, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = p.Note, FontSize = 11.5, Foreground = Res("TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 9) });
            var line = Horiz(box, save, test, del); 
            sp.Children.Add(line);
            var foot = new DockPanel { LastChildFill = true };
            get.Margin = new Thickness(0, 6, 0, 0); DockPanel.SetDock(get, Dock.Right);
            foot.Children.Add(get); foot.Children.Add(status);
            sp.Children.Add(foot);
            card.Children.Add(sp);
        }

        void RestoreSoundChoice() { ShowTab(3); }

        void BuildHotkeys()
        {
            Section("캡처 단축키");
            AddHotkeyRow("full", "전체 화면");
            AddHotkeyRow("region", "영역 선택");
            AddHotkeyRow("window", "활성 창");
            AddHotkeyRow("mouse", "마우스가 있는 모니터");
            AddHotkeyRow("monitor", "모니터 선택");
            AddHotkeyRow("delay", "지연 캡처");
            AddHotkeyRow("repeat", "반복 캡처 시작/중지");
            AddHotkeyRow("record", "영상 녹화 시작 (녹화 중에 다시 누르면 중지)");
            AddHotkeyRow("recordStop", "영상 녹화 중지 (선택)");
            AddHotkeyRow("scrollAuto", "스크롤 캡처 (자동)");
            AddHotkeyRow("scrollManual", "스크롤 캡처 (수동)");
            var reset = SmallBtn("기본값으로 되돌리기");
            reset.Click += (s, e) => ResetHotkeys();
            Row("", reset, "칸을 클릭하고 원하는 키 조합을 누르세요. Backspace는 지정 해제, Esc는 취소예요.\n다른 프로그램이 이미 쓰는 조합은 ⚠ 로 표시돼요. 그래도 트레이 메뉴에서 실행할 수 있어요.");
        }

        void BuildAbout()
        {
            Section("찰칵");
            var ver = new TextBlock { Text = "버전 " + Updater.Current.ToString(2), VerticalAlignment = VerticalAlignment.Center, Foreground = Res("TextSecondary") };
            Row("현재 버전", ver);
            Row("업데이트 자동 확인", Switch(S.AutoUpdate, v => { S.AutoUpdate = v; S.Save(); }), "켜 두면 새 버전이 나왔을 때 알려줘요. 알림에서 ‘업데이트’를 누르면 받아서 다시 시작해요.");

            var status = new TextBlock { Text = string.IsNullOrEmpty(S.LastUpdateCheck) ? "" : "마지막 확인  " + S.LastUpdateCheck, Foreground = Res("TextSecondary"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var check = SmallBtn("지금 확인");
            Updater.Info pending = null;
            check.Click += async (s, e) =>
            {
                if (pending != null)
                {
                    check.IsEnabled = false; status.Text = "내려받는 중…";
                    await Updater.InstallAsync(pending);
                    check.IsEnabled = true;
                    return;
                }
                check.IsEnabled = false; status.Text = "확인하는 중…";
                var info = await Updater.CheckAsync(true);
                check.IsEnabled = true;
                if (info != null)
                {
                    pending = info;
                    status.Text = "새 버전 " + info.Version.ToString(2) + " 이 있어요";
                    check.Content = "지금 업데이트";
                }
                else status.Text = "마지막 확인  " + S.LastUpdateCheck;
            };
            Row("새 버전 확인", Horiz(status, check));

            var data = SmallBtn("열기");
            data.Click += (s, e) => ExplorerUtil.OpenFolder(AppSettings.DataDir);
            Row("설정·기록 폴더", data, "설정 파일과 오류 기록이 들어 있어요.");

            Root.Children.Add(new TextBlock
            {
                Text = "찰칵 · 가볍고 예쁜 화면 캡처", Foreground = Res("TextTertiary"), FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0)
            });
        }

        // =============================================================== 빌더
        void Section(string title)
        {
            Root.Children.Add(new TextBlock
            {
                Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = Res("TextSecondary"),
                Margin = new Thickness(18, Root.Children.Count == 0 ? 10 : 20, 0, 7)
            });
            card = new StackPanel();
            var b = new Border { Style = (Style)Application.Current.FindResource("PuffCard"), Child = card, Padding = new Thickness(0, 4, 0, 1) };
            Root.Children.Add(b);
        }

        void Row(string label, UIElement control, string desc = null, UIElement leftControl = null)
        {
            if (card.Children.Count > 0)
                card.Children.Add(new Border { Height = 1, Background = Res("Separator"), Margin = new Thickness(18, 0, 18, 0) });
            var g = new Grid { Margin = new Thickness(18, 12, 16, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            if (leftControl != null) left.Children.Add(leftControl);
            if (!string.IsNullOrEmpty(label)) left.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(desc))
                left.Children.Add(new TextBlock { Text = desc, FontSize = 11.5, Foreground = Res("TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            g.Children.Add(left);
            var right = new ContentControl { Content = control, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Focusable = false, IsTabStop = false };
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            card.Children.Add(g);
        }

        static Button SmallBtn(string text)
        {
            return new Button { Content = text, Style = (Style)Application.Current.FindResource("PillButton"), Padding = new Thickness(12, 5, 12, 5) };
        }

        static StackPanel Horiz(params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) sp.Children.Add(i);
            return sp;
        }

        static ToggleButton Switch(bool value, Action<bool> set)
        {
            var t = new ToggleButton { Style = (Style)Application.Current.FindResource("AppleSwitch"), IsChecked = value };
            t.Click += (s, e) => set(t.IsChecked == true);
            return t;
        }

        static FrameworkElement Segmented<T>(T current, Tuple<string, T>[] items, Action<T> set)
        {
            string group = Guid.NewGuid().ToString();
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var it in items)
            {
                var v = it.Item2;
                var rb = new RadioButton { Content = it.Item1, GroupName = group, Style = (Style)Application.Current.FindResource("SegButton"), IsChecked = EqualityComparer<T>.Default.Equals(v, current) };
                rb.Checked += (s, e) => set(v);
                sp.Children.Add(rb);
            }
            return new Border { CornerRadius = new CornerRadius(18), Background = (Brush)Application.Current.FindResource("FillSoft"), Padding = new Thickness(3), Child = sp };
        }

        static FrameworkElement TargetSeg(CaptureTarget cur, Action<CaptureTarget> set)
        {
            return Segmented(cur, new[]
            {
                Tuple.Create("전체 화면", CaptureTarget.Full), Tuple.Create("마우스 모니터", CaptureTarget.MouseMonitor),
                Tuple.Create("활성 창", CaptureTarget.ActiveWindow), Tuple.Create("영역", CaptureTarget.Region)
            }, set);
        }

        static FrameworkElement Stepper(double value, double min, double max, double step, string fmt, Action<double> set)
        {
            double cur = value;
            var label = new TextBlock { Width = 70, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            Action refresh = () => label.Text = cur.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);
            var minus = SmallBtn("−"); var plus = SmallBtn("＋");
            minus.Padding = new Thickness(12, 4, 12, 4); plus.Padding = new Thickness(12, 4, 12, 4);
            minus.Click += (s, e) => { cur = Math.Max(min, Math.Round(cur - step, 3)); refresh(); set(cur); };
            plus.Click += (s, e) => { cur = Math.Min(max, Math.Round(cur + step, 3)); refresh(); set(cur); };
            refresh();
            return Horiz(minus, label, plus);
        }

        void ChooseFolder()
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "저장할 폴더를 선택하세요", InitialDirectory = S.SaveFolder };
            if (d.ShowDialog(this) == true)
            {
                S.SaveFolder = d.FolderName;
                S.Save();
                folderText.Text = S.SaveFolder;
                folderText.ToolTip = S.SaveFolder;
            }
        }

        // =============================================================== 단축키
        void AddHotkeyRow(string id, string label)
        {
            var box = new TextBox { Style = (Style)Application.Current.FindResource("FlatTextBox"), IsReadOnly = true, Width = 190, Cursor = Cursors.Hand, TextAlignment = TextAlignment.Center, IsReadOnlyCaretVisible = false };
            var status = new TextBlock { Text = "", Width = 22, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("Danger"), FontWeight = FontWeights.Bold };
            hotkeyBoxes[id] = box; hotkeyStatus[id] = status;
            ShowHotkey(id);
            box.GotKeyboardFocus += (s, e) => { box.Text = "키 조합을 누르세요…"; };
            box.LostKeyboardFocus += (s, e) => ShowHotkey(id);
            box.PreviewKeyDown += (s, e) => OnHotkeyKey(id, e);
            Row(label, Horiz(box, status));
        }

        void ShowHotkey(string id)
        {
            string t;
            S.Hotkeys.TryGetValue(id, out t);
            hotkeyBoxes[id].Text = string.IsNullOrWhiteSpace(t) ? "지정 안 함" : t;
            bool ok = !App.Hotkeys.Status.ContainsKey(id) || App.Hotkeys.Status[id];
            hotkeyStatus[id].Text = ok ? "" : "⚠";
            hotkeyStatus[id].ToolTip = ok ? null : "다른 프로그램이 이미 쓰고 있어서 등록하지 못했어요. 다른 조합을 지정하거나 트레이 메뉴를 사용하세요.";
        }

        void OnHotkeyKey(string id, KeyEventArgs e)
        {
            e.Handled = true;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift ||
                k == Key.LWin || k == Key.RWin || k == Key.None || k == Key.ImeProcessed) return;
            var mods = Keyboard.Modifiers;
            if (k == Key.Escape && mods == ModifierKeys.None) { Keyboard.ClearFocus(); this.Focus(); ShowHotkey(id); return; }
            if ((k == Key.Back || k == Key.Delete) && mods == ModifierKeys.None) { Apply(id, ""); return; }
            bool isFn = k >= Key.F1 && k <= Key.F24;
            if (mods == ModifierKeys.None && !isFn && k != Key.Snapshot) { hotkeyBoxes[id].Text = "Ctrl · Alt · Shift 와 함께 눌러 주세요"; return; }
            string text = HotkeyText.ToText(mods, k);
            foreach (var kv in S.Hotkeys)
                if (kv.Key != id && string.Equals(kv.Value, text, StringComparison.OrdinalIgnoreCase))
                { hotkeyBoxes[id].Text = "이미 다른 동작에서 사용 중이에요"; return; }
            Apply(id, text);
        }

        void Apply(string id, string text)
        {
            S.Hotkeys[id] = text;
            S.Save();
            App.Hotkeys.ReloadAll();
            Keyboard.ClearFocus();
            this.Focus();
            foreach (var key in hotkeyBoxes.Keys.ToList()) ShowHotkey(key);
        }

        void ResetHotkeys()
        {
            S.Hotkeys = AppSettings.DefaultHotkeys();
            S.Save();
            App.Hotkeys.ReloadAll();
            foreach (var key in hotkeyBoxes.Keys.ToList()) ShowHotkey(key);
        }
    }
}
