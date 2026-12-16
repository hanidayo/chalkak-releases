using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SD = System.Drawing;

namespace Chalkak
{
    /// <summary>녹화 중에 화면 아래에 뜨는 작은 표시줄. 녹화 화면에는 찍히지 않는다.</summary>
    internal class RecordHud : FloatWindow
    {
        public event Action StopClicked;
        readonly TextBlock title = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 14, Text = "녹화 중" };
        readonly TextBlock detail = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        readonly Button stop;
        readonly Func<double> elapsed;
        readonly double max;
        readonly MonitorInfo mon;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly string extra;

        public RecordHud(MonitorInfo mon, double maxSec, string extra, Func<double> elapsed)
        {
            this.mon = mon; this.max = maxSec; this.extra = extra; this.elapsed = elapsed;
            detail.Foreground = HudParts.Res("TextSecondary");
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(title);
            texts.Children.Add(detail);

            stop = HudParts.Btn("정지", "PrimaryButton", new Thickness(24, 0, 0, 0));
            stop.Click += (s, e) => { var h = StopClicked; if (h != null) h(); };

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 14, 16, 14) };
            row.Children.Add(HudParts.PulseDot());
            row.Children.Add(texts);
            row.Children.Add(stop);
            Content = row;

            Tick();
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        static string Fmt(double s) { int t = (int)s; return (t / 60).ToString("0") + ":" + (t % 60).ToString("00"); }

        void Tick()
        {
            double e = elapsed();
            detail.Text = Fmt(e) + " / " + Fmt(max) + (string.IsNullOrEmpty(extra) ? "" : "  ·  " + extra);
        }

        /// <summary>정지한 뒤 파일을 만드는 동안 보여 줄 문구.</summary>
        public void SetBusy(string text)
        {
            timer.Stop();
            title.Text = text;
            detail.Text = "잠시만 기다려 주세요";
            stop.IsEnabled = false;
        }

        public void PlaceAtBottom()
        {
            PlaceAnchored(mon.Bounds, (m, size) =>
            {
                var wa = WorkArea(mon);
                return new SD.Point(m.X + (m.Width - size.Width) / 2, wa.Bottom - size.Height - 12);
            });
        }

        public void Finish() { timer.Stop(); try { Close(); } catch { } }
    }
}
