using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chalkak
{
    /// <summary>그림을 밖으로 보내기 직전에 띄우는 유의사항. 기능과 보내는 곳마다 따로 기억한다.</summary>
    internal class SendNotice : FloatWindow
    {
        bool send;
        int days;

        /// <returns>보내도 되면 true</returns>
        public static bool Confirm(Window owner, string feature, string company, BitmapSource image, string text = null)
        {
            string key = feature + ":" + company;
            var until = AppSettings.Current.NoticeUntil;
            if (IsSnoozed(until, key, DateTime.UtcNow)) return true;
            var w = new SendNotice(company, image, text) { Owner = owner };
            w.ShowDialog();
            if (!w.send) return false;
            if (w.days > 0) until[key] = DateTime.UtcNow.AddDays(w.days); else until.Remove(key);
            AppSettings.Current.Save();
            return true;
        }

        /// <summary>PC 시계를 뒤로 돌려도 일주일보다 길게 닫혀 있지 않게 한다.</summary>
        internal static bool IsSnoozed(Dictionary<string, DateTime> until, string key, DateTime now)
        {
            DateTime t;
            if (!until.TryGetValue(key, out t)) return false;
            t = t.ToUniversalTime();
            return t > now && t <= now.AddDays(7).AddMinutes(1);
        }

        internal SendNotice(string company, BitmapSource image, string text) : base(false, false)
        {
            ShowActivated = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var p = new StackPanel { Width = 400, Margin = new Thickness(28, 26, 28, 24) };
            p.Children.Add(new TextBlock { Text = (text == null ? "이 그림을 " : "이 글자를 ") + company + "에 보냅니다", FontSize = 18, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
            p.Children.Add(new TextBlock
            {
                Text = (text == null ? "" : "그림은 보내지 않고 아래 글자와 그 위치만 보내요. ") + "캡처에 이름, 연락처, 대화, 학생 정보가 있는지 확인해 주세요. 보낸 뒤에는 되돌릴 수 없습니다.",
                TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 8, 0, 16), Foreground = Res("TextSecondary")
            });
            p.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(18), Background = Res("Canvas"), Padding = new Thickness(12), Height = 190,
                Child = text == null ? new Image { Source = image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }
                    : (UIElement)new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(4, 2, 4, 2) } }
            });
            p.Children.Add(new TextBlock { Text = "이 안내 다시 보기", Margin = new Thickness(2, 18, 0, 8), Foreground = Res("TextSecondary") });
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var it in new[] { Tuple.Create("매번 확인", 0), Tuple.Create("하루 열지 않기", 1), Tuple.Create("일주일 열지 않기", 7) })
            {
                int d = it.Item2;
                var rb = new RadioButton { Content = it.Item1, GroupName = "snooze", IsChecked = d == 0, Style = (Style)Application.Current.FindResource("SegButton"), Padding = new Thickness(14, 6, 14, 6) };
                rb.Checked += (s, e) => days = d;
                seg.Children.Add(rb);
            }
            p.Children.Add(new Border { CornerRadius = new CornerRadius(19), Background = Res("FillSoft"), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Child = seg });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
            var no = new Button { Content = "취소", Style = (Style)Application.Current.FindResource("PillButton"), Padding = new Thickness(22, 8, 22, 8), IsCancel = true };
            var yes = new Button { Content = "보내기", Style = (Style)Application.Current.FindResource("PrimaryButton"), Padding = new Thickness(24, 8, 24, 8), Margin = new Thickness(8, 0, 0, 0) };
            no.Click += (s, e) => Close();
            yes.Click += (s, e) => { send = true; Close(); };
            row.Children.Add(no); row.Children.Add(yes);
            p.Children.Add(row);
            Content = p;
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
            Loaded += (s, e) => { Activate(); no.Focus(); };
        }

        static Brush Res(string k) { return (Brush)Application.Current.FindResource(k); }
    }
}
