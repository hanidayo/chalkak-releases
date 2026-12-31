using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Chalkak
{
    /// <summary>그림에서 읽은 글자를 보여 주고, 고치거나 일부/전체를 복사하는 창</summary>
    public partial class TextWindow : ChromeWindow
    {
        BitmapSource image;
        int run;                    // 가장 마지막 요청만 화면에 반영한다

        internal TextWindow(Window owner)
        {
            InitializeComponent();
            Owner = owner;
            JoinSwitch.IsChecked = AppSettings.Current.TextJoinLines;
            BuildLanguages();
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
            Closed += (s, e) => { run++; image = null; };
        }

        void BuildLanguages()
        {
            var langs = TextReader.Languages();
            if (langs.Count > 0 && !langs.Exists(l => l.Tag.StartsWith("ko", StringComparison.OrdinalIgnoreCase)))
            {
                var add = new Button { Content = "한국어 추가 방법", Style = (Style)FindResource("PillButton"), Padding = new Thickness(12, 4, 12, 4) };
                add.Click += (s, e) => ShowHelp("이 PC에는 한국어 글자 인식이 없어서 한글을 잘못 읽을 수 있어요." + HowToInstall, true);
                LangHost.Child = add;
                return;
            }
            if (langs.Count < 2) { LangHost.Visibility = Visibility.Collapsed; return; }
            string cur = AppSettings.Current.TextLanguage;
            if (!langs.Exists(l => l.Tag == cur)) cur = "auto";
            langs.Insert(0, new TextReader.Lang { Tag = "auto", Name = "자동" });
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var l in langs)
            {
                string tag = l.Tag;
                var rb = new RadioButton { Content = l.Name, GroupName = "ocrLang", IsChecked = tag == cur, Style = (Style)FindResource("SegButton") };
                rb.Checked += (s, e) =>
                {
                    AppSettings.Current.TextLanguage = tag;
                    AppSettings.Current.Save();
                    if (image != null) Read(image, partial);
                };
                row.Children.Add(rb);
            }
            LangHost.Child = row;
        }

        const string HowToInstall = "\n\nWindows 설정 > 시간 및 언어 > 언어 및 지역에서 한국어와 영어를 추가해 주세요. " +
            "이미 있다면 언어 옆 … > 언어 옵션에서 ‘광학 문자 인식’을 설치하면 돼요.\n\n설치한 뒤 이 창을 닫고 ‘글자 복사’를 다시 눌러 주세요.";

        bool partial;

        internal async void Read(BitmapSource img, bool isPart)
        {
            image = img; partial = isPart;
            int id = ++run;
            HelpPanel.Visibility = Visibility.Collapsed;
            Box.Visibility = Visibility.Visible;
            Box.Text = "";
            Box.IsEnabled = false;
            StatusText.Text = "글자를 읽는 중…";
            try
            {
                string text = await TextReader.ReadAsync(img, AppSettings.Current.TextLanguage);
                if (id != run) return;
                Box.IsEnabled = true;
                Box.Text = text;
                StatusText.Text = text.Trim().Length == 0 ? "읽은 글자가 없어요" : (isPart ? "선택한 영역에서 읽었어요" : "그림 전체에서 읽었어요");
                if (text.Length > 0) Box.Focus();
            }
            catch (TextReader.NoLanguageException ex)
            {
                if (id != run) return;
                ShowHelp(ex.Message + HowToInstall, true);
            }
            catch (Exception ex)
            {
                if (id != run) return;
                ShowHelp(ex.Message, false);
            }
        }

        internal void ShowText(string text, string status)
        {
            run++; image = null;
            HelpPanel.Visibility = Visibility.Collapsed;
            Box.Visibility = Visibility.Visible; Box.IsEnabled = true;
            Box.Text = text; StatusText.Text = status;
        }

        void ShowHelp(string text, bool settings)
        {
            StatusText.Text = Box.Text.Length > 0 ? "" : "글자를 읽지 못했어요";
            Box.Visibility = Visibility.Collapsed;
            HelpText.Text = text;
            HelpBtn.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            HelpPanel.Visibility = Visibility.Visible;
        }

        void Help_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); } catch { }
        }

        void Box_TextChanged(object sender, TextChangedEventArgs e) { UpdateCopy(); }
        void Box_SelectionChanged(object sender, RoutedEventArgs e) { UpdateCopy(); }

        void UpdateCopy()
        {
            if (CopyBtn == null) return;
            CopyBtn.IsEnabled = Box.Text.Length > 0;
            CopyBtn.Content = Box.SelectionLength > 0 ? "선택한 글자 복사" : "전체 복사";
        }

        void Join_Click(object sender, RoutedEventArgs e)
        {
            AppSettings.Current.TextJoinLines = JoinSwitch.IsChecked == true;
            AppSettings.Current.Save();
        }

        void Copy_Click(object sender, RoutedEventArgs e)
        {
            bool part = Box.SelectionLength > 0;
            string text = part ? Box.SelectedText : Box.Text;
            if (JoinSwitch.IsChecked == true) text = TextReader.JoinLines(text);
            if (text.Length == 0) return;
            for (int i = 0; i < 10; i++)
            {
                try { Clipboard.SetDataObject(text, true); Toast.Show(part ? "선택한 글자를 복사했어요" : "글자를 모두 복사했어요", TextReader.JoinLines(text)); return; }
                catch { System.Threading.Thread.Sleep(40); }
            }
            Toast.Show("복사하지 못했어요", "다른 프로그램이 클립보드를 사용 중이에요.");
        }
    }
}
