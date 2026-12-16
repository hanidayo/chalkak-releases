using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace Chalkak
{
    /// <summary>화면 영상 녹화 (MP4 / GIF). 한 번 누르면 시작, 다시 누르면 정지.</summary>
    internal static class Recorder
    {
        public static bool Active { get; private set; }
        static volatile bool stopRequested;
        public const int GifMaxSec = 30;
        const int GifFps = 10;
        const int GifMaxWidth = 800;

        public static void RequestStop() { stopRequested = true; }

        public static async Task Run()
        {
            var s = AppSettings.Current;
            var target = await CaptureService.ResolveTarget(s.RecordTarget);
            if (target == null) return;
            var rr = target.Rect();
            if (rr == null) return;
            var rect = rr.Value;
            rect.Intersect(ScreenGrab.VirtualScreen());
            rect.Width &= ~1; rect.Height &= ~1;                                    // H.264 는 짝수 크기만 가능
            if (rect.Width < 16 || rect.Height < 16) { Toast.Show("녹화할 영역이 너무 작아요"); return; }

            if (s.RecordCountdown > 0)
            {
                if (!await CountdownWindow.Run(s.RecordCountdown, target.Monitor.Bounds)) return;   // 카운트다운 중 취소
                await Task.Delay(150);
            }

            bool gif = s.RecordFormat == RecordFormat.Gif;
            string notes = null;
#if !CHALKAK_SHARE
            if (!gif) { gif = true; notes = "이 빌드는 MP4를 지원하지 않아 GIF로 녹화해요."; }
#endif
            double maxSec = gif ? Math.Min(s.RecordMaxSec, GifMaxSec) : s.RecordMaxSec;
            int fps = gif ? GifFps : s.RecordFps;

            string dir = Path.Combine(AppSettings.TempRoot, "rec", FileNaming.Stamp(DateTime.Now));
            Directory.CreateDirectory(dir);

            var clock = new Stopwatch();
            AudioTrackRecorder sys = null, mic = null;
            var audioNotes = new List<string>();
            if (!gif)
            {
                if (s.RecordSystemAudio)
                {
                    try { sys = AudioMixer.CreateSystem(clock); }
                    catch (Exception ex) { audioNotes.Add("시스템 소리를 사용할 수 없어요 (" + ex.Message + ")"); }
                }
                if (s.RecordMic)
                {
                    try { mic = AudioMixer.CreateMic(clock); }
                    catch (Exception ex) { audioNotes.Add("마이크를 사용할 수 없어요 (" + ex.Message + ")"); }
                }
            }
            string label = gif ? "GIF" : "MP4" + (sys != null ? " · 시스템 소리" : "") + (mic != null ? " · 마이크" : "");

            string stopKey;
            if (s.Hotkeys != null && s.Hotkeys.TryGetValue("record", out stopKey) && !string.IsNullOrWhiteSpace(stopKey)) label += "  ·  정지 " + stopKey;
            var hud = new RecordHud(target.Monitor, maxSec, label, () => clock.Elapsed.TotalSeconds);
            hud.StopClicked += RequestStop;
            hud.Show();
            hud.PlaceAtBottom();

            Active = true;
            stopRequested = false;
            var times = new List<double>();
            var files = new List<string>();
            double total = 0;
            string outPath = null;
            try
            {
                var queue = new BlockingCollection<Tuple<int, double, SD.Bitmap>>(6);
                var jpeg = SDI.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == SDI.ImageFormat.Jpeg.Guid);
                var jpegParams = new SDI.EncoderParameters(1);
                jpegParams.Param[0] = new SDI.EncoderParameter(SDI.Encoder.Quality, 88L);

                var writer = Task.Run(() =>
                {
                    foreach (var item in queue.GetConsumingEnumerable())
                    {
                        string f = Path.Combine(dir, "f" + item.Item1.ToString("D6") + ".jpg");
                        try { item.Item3.Save(f, jpeg, jpegParams); times.Add(item.Item2); files.Add(f); }
                        catch { }
                        item.Item3.Dispose();
                    }
                });

                clock.Start();
                if (sys != null) { try { sys.Start(); } catch (Exception ex) { audioNotes.Add("시스템 소리 녹음을 시작하지 못했어요 (" + ex.Message + ")"); sys = null; } }
                if (mic != null) { try { mic.Start(); } catch (Exception ex) { audioNotes.Add("마이크 녹음을 시작하지 못했어요 (" + ex.Message + ")"); mic = null; } }

                bool cursor = s.RecordCursor;
                var grabber = Task.Run(() =>
                {
                    double interval = 1.0 / fps;
                    int idx = 0;
                    while (!stopRequested && clock.Elapsed.TotalSeconds < maxSec)
                    {
                        double t = clock.Elapsed.TotalSeconds;
                        SD.Bitmap b;
                        try { b = ScreenGrab.Grab(rect, cursor); }
                        catch { Thread.Sleep(30); continue; }
                        queue.Add(Tuple.Create(idx, t, b));
                        idx++;
                        double wait = idx * interval - clock.Elapsed.TotalSeconds;
                        if (wait > 0.002) Thread.Sleep((int)(wait * 1000));
                    }
                    queue.CompleteAdding();
                });
                await grabber;
                total = clock.Elapsed.TotalSeconds;
                await writer;
                clock.Stop();

                if (sys != null) sys.Stop();
                if (mic != null) mic.Stop();

                hud.SetBusy("저장하는 중…");
                if (files.Count == 0) { Toast.Show("녹화된 화면이 없어요"); return; }

                // 실제 촬영 시각을 일정한 프레임 간격(fps)에 맞춰 고른다 (느려서 놓친 자리는 앞 화면을 반복)
                int outCount = Math.Max(1, (int)Math.Round(total * fps));
                var pick = new int[outCount];
                int pi = 0;
                for (int k = 0; k < outCount; k++)
                {
                    double tk = (double)k / fps;
                    while (pi + 1 < times.Count && times[pi + 1] <= tk) pi++;
                    pick[k] = pi;
                }

                int w = rect.Width, h = rect.Height;
                string folder = s.SaveFolder;
                Directory.CreateDirectory(folder);
                string stem = "녹화_" + FileNaming.Stamp(DateTime.Now);

                int cachedIdx = -1; byte[] cached = null;
                Func<int, int, int, byte[]> loadPicked = (k, ow, oh) =>
                {
                    int fi = pick[k];
                    if (fi == cachedIdx && cached != null && cached.Length == ow * oh * 4) return cached;
                    cached = LoadBgra(files[fi], ow, oh); cachedIdx = fi;
                    return cached;
                };

                bool done = false;
                if (!gif)
                {
                    outPath = FileNaming.UniquePath(folder, stem, ".mp4");
#if CHALKAK_SHARE
                    try
                    {
                        byte[] pcm = null;
                        if (sys != null || mic != null)
                        {
                            var tracks = new List<float[]>();
                            if (sys != null) tracks.Add(sys.Render48k(total));
                            if (mic != null) tracks.Add(mic.Render48k(total));
                            pcm = AudioMixer.MixToPcm16(tracks, (int)(total * 48000));
                        }
                        await Mp4Encoder.Encode(outPath, outCount, k => loadPicked(k, w, h), w, h, fps, pcm);
                        done = true;
                    }
                    catch (Exception ex)
                    {
                        try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
                        ErrorWindow.Show("MP4로 저장하지 못해서 GIF로 대신 저장해요", ex);
                        gif = true;
                        notes = "MP4 저장에 실패해서 GIF로 저장했어요.";
                    }
#endif
                }
                if (!done)
                {
                    // GIF: 폭을 줄이고 10fps 로 다시 고른다
                    int gfps = GifFps;
                    double gtotal = Math.Min(total, GifMaxSec);
                    int gcount = Math.Max(1, (int)Math.Round(gtotal * gfps));
                    var gpick = new int[gcount];
                    int gp = 0;
                    for (int k = 0; k < gcount; k++)
                    {
                        double tk = (double)k / gfps;
                        while (gp + 1 < times.Count && times[gp + 1] <= tk) gp++;
                        gpick[k] = gp;
                    }
                    double scale = Math.Min(1.0, (double)GifMaxWidth / w);
                    int gw = Math.Max(2, (int)(w * scale)), gh = Math.Max(2, (int)(h * scale));
                    outPath = FileNaming.UniquePath(folder, stem, ".gif");
                    int gCached = -1; byte[] gBytes = null;
                    var gpath = outPath;
                    await Task.Run(() => GifEncoder.Encode(gpath, gcount, k =>
                    {
                        int fi = gpick[k];
                        if (fi == gCached && gBytes != null) return gBytes;
                        gBytes = LoadBgra(files[fi], gw, gh); gCached = fi;
                        return gBytes;
                    }, gw, gh, 100 / gfps));
                }

                string pathShown = outPath;
                long size = new FileInfo(outPath).Length;
                string info = Path.GetFileName(outPath) + "  (" + Fmt(total) + ", " + (size / 1024.0 / 1024.0).ToString("0.0") + " MB)";
                string tail = notes ?? (audioNotes.Count > 0 ? audioNotes[0] : null);
                if (s.RecordReveal) ExplorerUtil.Reveal(pathShown);
                Toast.Show("녹화를 저장했어요", tail == null ? info : info + "\n" + tail, "폴더 열기", () => ExplorerUtil.Reveal(pathShown), 6000);
            }
            catch (Exception ex)
            {
                try { if (outPath != null && File.Exists(outPath) && new FileInfo(outPath).Length == 0) File.Delete(outPath); } catch { }
                ErrorWindow.Show("녹화 중 문제가 생겼어요", ex);
            }
            finally
            {
                Active = false;
                try { if (sys != null) sys.Stop(); } catch { }
                try { if (mic != null) mic.Stop(); } catch { }
                hud.Finish();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        static string Fmt(double s) { int t = (int)Math.Round(s); return (t / 60) + ":" + (t % 60).ToString("00"); }

        /// <summary>JPEG 프레임을 읽어 (필요하면 줄여서) 픽셀당 BGRA 4바이트로 돌려준다.</summary>
        static byte[] LoadBgra(string path, int w, int h)
        {
            using (var fs = File.OpenRead(path))
            using (var src = new SD.Bitmap(fs))
            using (var dst = new SD.Bitmap(w, h, SDI.PixelFormat.Format32bppArgb))
            {
                using (var g = SD.Graphics.FromImage(dst))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(src, new SD.Rectangle(0, 0, w, h));
                }
                var bd = dst.LockBits(new SD.Rectangle(0, 0, w, h), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
                try
                {
                    var bytes = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0 + y * bd.Stride, bytes, y * w * 4, w * 4);
                    return bytes;
                }
                finally { dst.UnlockBits(bd); }
            }
        }
    }
}
