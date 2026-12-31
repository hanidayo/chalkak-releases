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
                ed.Width = ed.MinWidth; await Task.Delay(500);
                Shot(ed, Path.Combine(dir, "editor-min.png"));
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
            }
            catch (Exception ex) { Say(ex.ToString()); bad++; }
            Say(bad == 0 ? "ALL PASS" : "FAILED " + bad);
            log.Close();
            Environment.Exit(bad == 0 ? 0 : 1);
        }
    }
}
#endif
