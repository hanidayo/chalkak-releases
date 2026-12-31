#if CHALKAK_TEST
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chalkak
{
    /// <summary>GitHub 의 시험용 빌드에서만 들어간다 (-p:SelfTest=true). 배포판에는 포함되지 않는다.</summary>
    internal static class SelfTest
    {
        static StreamWriter log;
        static void Say(string s) { log.WriteLine(s); log.Flush(); }

        static BitmapSource Page(string[] lines, int w, int h, double size)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                for (int i = 0; i < lines.Length; i++)
                    dc.DrawText(new FormattedText(lines[i], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI, Malgun Gothic"), size, Brushes.Black, 1.0), new Point(30, 20 + i * size * 2));
            }
            var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); r.Render(dv); r.Freeze(); return r;
        }

        static void Shot(Window w, string path)
        {
            w.UpdateLayout();
            var r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            r.Render(w); r.Freeze(); ImageUtil.WritePng(r, path);
        }

        class Fake : System.Net.Http.HttpMessageHandler
        {
            public int Count; public string LastUrl, LastBody; public int Status = 200; public string Answer = "";
            protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage r, System.Threading.CancellationToken c)
            {
                Count++; LastUrl = r.RequestUri.ToString(); LastBody = r.Content == null ? "" : await r.Content.ReadAsStringAsync();
                await Task.Delay(700);
                string q = System.Text.Json.JsonSerializer.Serialize(Answer), host = r.RequestUri.Host, body;
                if (host.Contains("anthropic")) body = "{\"content\":[{\"type\":\"thinking\",\"thinking\":\"x\"},{\"type\":\"text\",\"text\":" + q + "}]}";
                else if (host.Contains("openai")) body = "{\"output\":[{\"type\":\"reasoning\",\"summary\":[]},{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":" + q + "}]}]}";
                else body = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":" + q + "}]}}]}";
                return new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)Status) { Content = new System.Net.Http.StringContent(Status == 200 ? body : "secret-key-1234567890") };
            }
        }

        static void Click(System.Windows.Controls.Button b) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }

        static System.Collections.Generic.IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                if (c is T) yield return (T)c;
                foreach (var x in Find<T>(c)) yield return x;
            }
        }

        static async Task Plan(string dir, Action<string, bool> check, BitmapSource img, System.Collections.Generic.List<TextReader.Line> lines)
        {
            var S = AppSettings.Current; var claude = AiProvider.Get("claude"); var codex = AiProvider.Get("openai");
            S.PersonalClaude = false; S.AiMode = "plan";
            check("claude plan hidden in public build", !claude.UsePlan && codex.UsePlan && !AiProvider.Get("gemini").UsePlan);
            S.PersonalClaude = true; S.AiMode = "";
            check("existing key keeps api", !claude.UsePlan);
            S.AiMode = "plan";
            // 실제 프로그램 (로그인 안 된 상태)
            foreach (var p in new[] { claude, codex })
            {
                var st = await PlanClient.CheckAsync(p); string m = "";
                try { await PlanClient.AskAsync(p, "hi", AiClient.ToJpeg(img)); } catch (AiException ex) { m = ex.Message; }
                check("real " + p.Id + ": " + PlanClient.Find(p) + " " + st + " / " + m, st == PlanClient.State.SignedOut && m.Contains("로그인이 필요"));
            }
            // 가짜 프로그램 (성공)
            string bin = Path.Combine(dir, "fake bin"); Directory.CreateDirectory(bin);
            File.WriteAllText(Path.Combine(bin, "fake.js"), @"
const fs=require('fs');const a=process.argv.slice(2);const inp=(a[0]=='auth'||a[0]=='login')?'':fs.readFileSync(0,'utf8');
fs.writeFileSync(__dirname+'/last.json',JSON.stringify({a,inp:inp.slice(-3000),cwd:fs.readdirSync('.'),key:process.env.ANTHROPIC_API_KEY||''}));
const ko=JSON.stringify([{lines:[0],ko:'잊힌 신전'}]);
if(a[0]=='auth')console.log(JSON.stringify({loggedIn:true,authMethod:'claude.ai'}));
else if(a[0]=='login')console.error('Logged in using ChatGPT');
else if(a[0]=='exec')fs.writeFileSync(a[a.indexOf('-o')+1],ko);
else console.log(JSON.stringify({type:'result',is_error:false,result:ko}));");
            foreach (var n in new[] { "claude", "codex" }) File.WriteAllText(Path.Combine(bin, n + ".cmd"), "@node \"%~dp0fake.js\" %*\r\n");
            PlanClient.TestDir = bin; Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "must-not-leak");
            foreach (var p in new[] { claude, codex })
            {
                var st = await PlanClient.CheckAsync(p);
                var b = await Translator.RunAsync(img, lines, p);
                string last = File.ReadAllText(Path.Combine(bin, "last.json"));
                Say("  " + last.Substring(0, 520));
                check("text only " + p.Id, !last.Contains("base64") && !last.Contains("capture.jpg") && last.Contains("[60,"));
                S.TransWithImage = true; await Translator.RunAsync(img, lines, p); S.TransWithImage = false;
                string last2 = File.ReadAllText(Path.Combine(bin, "last.json"));
                check("with image " + p.Id, last2.Contains("The image is a screenshot") && (p.Id == "claude" || last2.Contains("capture.jpg")));
                check("fake " + p.Id, st == PlanClient.State.Ready && b.Count == 1 && b[0].Text == "잊힌 신전" && last.Contains("Forgotten Temple") && !last.Contains("must-not-leak"));
            }
            check("temp cleaned", !Directory.EnumerateFileSystemEntries(Path.Combine(AppSettings.TempRoot, "ai")).Any());
            S.AiProvider = "claude"; SettingsWindow.ShowConnect(); await Task.Delay(2500);
            var sw = Application.Current.Windows.OfType<SettingsWindow>().First();
            Shot(sw, Path.Combine(dir, "plan.png")); sw.Close();
            PlanClient.TestDir = null; S.PersonalClaude = false;
        }

        static async Task Translation(string dir, Action<string, bool> check)
        {
            var S = AppSettings.Current;
            var fake = new Fake(); AiClient.UseFake(fake);
            string key = "secret-key-1234567890";
            foreach (var p in AiProvider.All) KeyStore.Delete(p.Id);
            check("no key", !KeyStore.Has("claude"));
            foreach (var p in AiProvider.All)
            {
                KeyStore.Save(p.Id, "  " + key + "\n"); S.AiProvider = p.Id;
                fake.Answer = "ok " + p.Id;
                check("ask " + p.Id + " " + fake.LastUrl, await AiClient.AskAsync(p, KeyStore.Load(p.Id), "hi", new byte[] { 1 }) == "ok " + p.Id && fake.LastBody.Contains("AQ=="));
                check("key not in url/body " + p.Id, !fake.LastUrl.Contains(key) && !fake.LastBody.Contains(key));
                foreach (int st in new[] { 400, 401, 404, 429, 500 })
                {
                    fake.Status = st; string m = "";
                    try { await AiClient.TestAsync(p, key); } catch (AiException ex) { m = ex.Message; }
                    if (m == "" || m.Contains("secret")) check("error text " + st, false);
                }
                fake.Status = 200;
            }
            S.Save();
            check("key encrypted, masked", KeyStore.Load("claude") == key && KeyStore.Masked("claude") == "•••• 7890"
                && !Directory.GetFiles(AppSettings.DataDir, "*", SearchOption.AllDirectories).Any(f => System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(f)).Contains(key)));

            var now = DateTime.UtcNow; var d = new System.Collections.Generic.Dictionary<string, DateTime> { { "a", now.AddDays(1) }, { "b", now.AddDays(7) } };
            check("snooze", SendNotice.IsSnoozed(d, "a", now) && !SendNotice.IsSnoozed(d, "a", now.AddDays(1.01)) && SendNotice.IsSnoozed(d, "b", now.AddDays(6)) && !SendNotice.IsSnoozed(d, "b", now.AddDays(7.01))
                && !SendNotice.IsSnoozed(d, "b", now.AddDays(-3)) && !SendNotice.IsSnoozed(d, "c", now));

            // 게임 화면처럼 어두운 배경 그림
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 32, 48)), null, new Rect(0, 0, 900, 420));
                Action<string, double, double, double, Brush> put = (t, x, y, z, b) => dc.DrawText(new FormattedText(t, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), z, b, 1.0), new Point(x, y));
                put("The Forgotten Temple", 60, 40, 34, Brushes.Gold);
                put("The old gate opens only when the three seals are", 60, 120, 20, Brushes.White);
                put("broken. Find the keeper before nightfall.", 60, 150, 20, Brushes.White);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(180, 60, 50)), null, new Rect(60, 260, 220, 56));
                put("Start Quest", 110, 272, 22, Brushes.White);
            }
            var r = new RenderTargetBitmap(900, 420, 96, 96, PixelFormats.Pbgra32); r.Render(dv); r.Freeze();
            string file = Path.Combine(dir, "sample2.png"); ImageUtil.WritePng(r, file);
            var lines = await TextReader.ReadLinesAsync(r, "auto");
            foreach (var l in lines) Say("  " + l.Box + " " + l.Text);
            check("boxes", lines.Count == 4 && Math.Abs(lines[0].Box.X - 62) < 8 && lines[0].Box.Y > 40 && lines[0].Box.Bottom < 90);

            await Plan(dir, check, r, lines);
            S.AiProvider = "gemini"; S.AiMode = ""; S.NoticeUntil.Clear();
            fake.Answer = "```json\n[{\"lines\":[0],\"ko\":\"잊힌 신전\"},{\"lines\":[1,2],\"ko\":\"오래된 문은 세 개의 봉인이 모두 깨져야만 열린다. 해가 지기 전에 수호자를 찾아라.\"},{\"lines\":[3,99],\"ko\":\"퀘스트 시작\"}]\n```";
            EditorWindow.Open(file); await Task.Delay(1200);
            var ed = Application.Current.Windows.OfType<EditorWindow>().Last();
            int before = fake.Count;
            Func<string, Task<SendNotice>> notice = async n => { for (int i = 0; i < 60; i++) { await Task.Delay(100); var w = Application.Current.Windows.OfType<SendNotice>().FirstOrDefault(); if (w != null && w.IsLoaded) return w; } throw new Exception("no notice " + n); };
            Func<SendNotice, string, System.Windows.Controls.Button> btn = (w, t) => Find<System.Windows.Controls.Button>(w).First(b => (string)b.Content == t);

            var wait = notice("cancel"); Click(ed.TransBtn);
            var sn = await wait; await Task.Delay(400); Shot(sn, Path.Combine(dir, "notice.png"));
            Click(btn(sn, "취소")); await Task.Delay(600);
            check("cancel sends nothing", fake.Count == before && S.NoticeUntil.Count == 0);

            wait = notice("send"); Click(ed.TransBtn);
            sn = await wait; Find<System.Windows.Controls.RadioButton>(sn).ElementAt(1).IsChecked = true;
            Click(btn(sn, "보내기")); await Task.Delay(200);
            Click(ed.TransBtn); Click(ed.TransBtn); await Task.Delay(2500);
            check("no image in request", !fake.LastBody.Contains("inline_data") && fake.LastBody.Contains("Forgotten Temple"));
            check("one request " + (fake.Count - before), fake.Count == before + 1);
            check("snoozed per company", S.NoticeUntil.Count == 1 && S.NoticeUntil.ContainsKey("translate-text:Google"));
            Shot(ed, Path.Combine(dir, "translated.png"));
            check("toggle", (string)ed.TransBtn.Content == "원본 보기");
            Click(ed.TransBtn); check("toggle off", (string)ed.TransBtn.Content == "번역 보기" && fake.Count == before + 1);
            Click(ed.TransBtn); ed.OpenText(); await Task.Delay(500);
            check("copy translated", Application.Current.Windows.OfType<TextWindow>().Last().Box.Text.StartsWith("잊힌 신전"));

            SettingsWindow.ShowConnect(); await Task.Delay(900);
            var sw = Application.Current.Windows.OfType<SettingsWindow>().First();
            Shot(sw, Path.Combine(dir, "connect.png"));
            ((System.Windows.Controls.RadioButton)((System.Windows.Controls.StackPanel)sw.TabHost.Child).Children[0]).IsChecked = true;
            await Task.Delay(400); Shot(sw, Path.Combine(dir, "general.png"));
            Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("Themes/Dark.xaml", UriKind.Relative) };
            await Task.Delay(500); Shot(ed, Path.Combine(dir, "dark.png"));
            foreach (var p in AiProvider.All) KeyStore.Delete(p.Id);
        }

        public static async void Run(string dir)
        {
            Directory.CreateDirectory(dir);
            log = new StreamWriter(Path.Combine(dir, "log.txt"));
            int bad = 0;
            Action<string, bool> check = (name, ok) => { Say((ok ? "PASS " : "FAIL ") + name); if (!ok) bad++; };
            try
            {
                var langs = TextReader.Languages();
                Say("languages: " + string.Join(", ", langs.Select(l => l.Tag)));
                var en = Page(new[] { "Settings and privacy", "Press the button to continue", "Total 1234" }, 900, 200, 16);
                string t = await TextReader.ReadAsync(en, "auto"); Say(t);
                check("english", t.Contains("Press the button to continue") && t.Contains("1234"));
                check("line breaks", t.Split('\n').Length == 3);
                check("join", !TextReader.JoinLines(t).Contains("\n") && TextReader.JoinLines(t).Contains("privacy Press"));

                var many = Enumerable.Range(100, 260).Select(i => "Row number " + i).ToArray();
                t = await TextReader.ReadAsync(Page(many, 700, 260 * 40 + 60, 20), "auto");
                var got = t.Split(new[] { "\r\n" }, StringSplitOptions.None);
                check("long image: " + got.Length + " lines, " + many.Count(m => got.Count(g => g == m) == 1) + " exact once",
                    got.Length == 260 && many.Count(m => got.Count(g => g == m) == 1) >= 250);

                t = await TextReader.ReadAsync(Page(new string[0], 20, 12, 10), "auto"); check("tiny blank", t == "");

                var mixed = Page(new[] { "찰칵으로 캡처한 화면의 글자", "Press the button to continue", "오늘 회의는 오후 3시입니다" }, 900, 200, 18);
                t = await TextReader.ReadAsync(mixed, "auto"); Say(t);
                if (langs.Any(l => l.Tag.StartsWith("ko"))) check("korean", t.Replace(" ", "").Contains("오늘회의는오후3시입니다"));

                string file = Path.Combine(dir, "sample.png"); ImageUtil.WritePng(mixed, file);
                EditorWindow.Open(file);
                await Task.Delay(1500);
                var ed = Application.Current.Windows.OfType<EditorWindow>().First();
                Shot(ed, Path.Combine(dir, "editor.png"));
                ed.OpenText();
                await Task.Delay(4000);
                var tw = Application.Current.Windows.OfType<TextWindow>().First();
                Shot(tw, Path.Combine(dir, "text.png"));
                check("window text", tw.Box.Text.Length > 10);
                tw.Box.Select(0, 5); tw.CopyBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(300);
                check("copy selection", Clipboard.GetText() == tw.Box.SelectedText);
                tw.Box.Select(0, 0); tw.JoinSwitch.IsChecked = true;
                tw.CopyBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(300);
                check("copy all joined", Clipboard.GetText() == TextReader.JoinLines(tw.Box.Text));
                App.Hotkeys = new HotkeyManager();
                await Translation(dir, check);
            }
            catch (Exception ex) { Say(ex.ToString()); bad++; }
            Say(bad == 0 ? "ALL PASS" : "FAILED " + bad);
            log.Close();
            Environment.Exit(bad == 0 ? 0 : 1);
        }
    }
}
#endif
