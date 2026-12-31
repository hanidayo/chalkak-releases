using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
#if CHALKAK_SHARE
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
#endif

namespace Chalkak
{
    /// <summary>
    /// 그림 속 글자 읽기. Windows 에 들어 있는 글자 인식(Windows.Media.Ocr)만 쓰므로 그림이 PC 밖으로 나가지 않는다.
    /// </summary>
    internal static class TextReader
    {
        /// <summary>읽은 한 줄과 그림 안의 위치(픽셀)</summary>
        public class Line { public Rect Box; public string Text; }

        public class Lang { public string Tag; public string Name; }

        /// <summary>글자 인식을 쓸 수 있는 언어가 이 PC 에 없을 때</summary>
        public class NoLanguageException : Exception
        {
            public NoLanguageException(string message) : base(message) { }
        }

#if CHALKAK_SHARE
        /// <summary>이 PC 에 설치된 글자 인식 언어</summary>
        public static List<Lang> Languages()
        {
            try { return OcrEngine.AvailableRecognizerLanguages.Select(l => new Lang { Tag = l.LanguageTag, Name = ShortName(l) }).ToList(); }
            catch { return new List<Lang>(); }
        }

        static string ShortName(Language l)
        {
            if (Is(l.LanguageTag, "ko")) return "한국어";
            if (Is(l.LanguageTag, "en")) return "영어";
            if (Is(l.LanguageTag, "ja")) return "일본어";
            return l.DisplayName;
        }

        static bool Is(string tag, string lang)
        {
            return tag != null && (tag.Equals(lang, StringComparison.OrdinalIgnoreCase) || tag.StartsWith(lang + "-", StringComparison.OrdinalIgnoreCase));
        }

        /// <param name="image">Freeze 된 그림</param>
        /// <param name="tag">언어 태그. "auto" 면 한국어와 영어 중 알맞은 쪽</param>
        public static async Task<List<Line>> ReadLinesAsync(BitmapSource image, string tag)
        {
            var langs = OcrEngine.AvailableRecognizerLanguages.ToList();
            if (langs.Count == 0) throw new NoLanguageException("이 PC에 글자 인식 언어가 설치되어 있지 않아요.");

            var picked = langs.FirstOrDefault(l => l.LanguageTag == tag);
            if (picked != null) return await Task.Run(() => ReadWith(image, picked));

            var ko = langs.FirstOrDefault(l => Is(l.LanguageTag, "ko"));
            var en = langs.FirstOrDefault(l => Is(l.LanguageTag, "en"));
            if (ko == null) return await Task.Run(() => ReadWith(image, en ?? langs[0]));

            var lines = await Task.Run(() => ReadWith(image, ko));
            if (en == null) return lines;
            string text = Join(lines);
            int hangul = text.Count(c => c >= 0xAC00 && c <= 0xD7A3);
            int latin = text.Count(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'));
            if (hangul * 10 >= hangul + latin && hangul > 0) return lines;     // 한글이 10% 이상이면 한국어 결과를 쓴다
            var eng = await Task.Run(() => ReadWith(image, en));            // 한글이 거의 없으면 영어로 읽는 편이 정확하다
            return eng.Count == 0 ? lines : eng;
        }

        static async Task<List<Line>> ReadWith(BitmapSource image, Language lang)
        {
            var engine = OcrEngine.TryCreateFromLanguage(lang);
            if (engine == null) throw new NoLanguageException(lang.DisplayName + " 글자 인식을 시작하지 못했어요.");
            int max = (int)Math.Min(OcrEngine.MaxImageDimension, 4000u);

            // 화면 글씨는 작아서 두 배로 키우면 더 잘 읽는다. 너무 넓은 그림은 한도에 맞춰 줄인다.
            double scale = image.PixelWidth * 2 <= max ? 2.0 : Math.Min(1.0, (double)max / image.PixelWidth);
            BitmapSource src = image;
            if (scale != 1.0) src = new TransformedBitmap(src, new ScaleTransform(scale, scale));
            src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            src.Freeze();
            int w = Math.Min(src.PixelWidth, max), h = src.PixelHeight;

            // 스크롤 캡처처럼 긴 그림은 조금씩 겹치게 나눠 읽고, 겹친 부분은 한쪽 것만 쓴다.
            const int Overlap = 200;
            bool noSpace = Is(lang.LanguageTag, "ja") || Is(lang.LanguageTag, "zh");
            var lines = new List<Line>();
            for (int top = 0; ;)
            {
                int bottom = Math.Min(h, top + max);
                bool last = bottom >= h;
                using (var bmp = Slice(src, top, w, bottom - top))
                {
                    var result = await engine.RecognizeAsync(bmp);
                    foreach (var l in result.Lines)
                    {
                        if (l.Words.Count == 0) continue;
                        double y = top + l.Words.Average(x => x.BoundingRect.Y + x.BoundingRect.Height / 2);
                        if (top > 0 && y < top + Overlap / 2) continue;
                        if (!last && y >= bottom - Overlap / 2) continue;
                        Rect box = Rect.Empty;
                        foreach (var x in l.Words) box.Union(new Rect(x.BoundingRect.X / scale, (x.BoundingRect.Y + top) / scale, x.BoundingRect.Width / scale, x.BoundingRect.Height / scale));
                        lines.Add(new Line { Box = box, Text = noSpace ? string.Concat(l.Words.Select(x => x.Text)) : l.Text });
                    }
                }
                if (last) break;
                top = bottom - Overlap;
            }
            return lines;
        }

        static SoftwareBitmap Slice(BitmapSource src, int top, int w, int h)
        {
            int ow = Math.Max(w, 64), oh = Math.Max(h, 64);                   // 너무 작은 그림은 인식기가 거부하므로 여백을 둔다
            var px = new byte[ow * oh * 4];
            for (int i = 0; i < px.Length; i++) px[i] = 255;
            src.CopyPixels(new Int32Rect(0, top, w, h), px, ow * 4, 0);
            return SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(px), BitmapPixelFormat.Bgra8, ow, oh, BitmapAlphaMode.Premultiplied);
        }
#else
        public static List<Lang> Languages() { return new List<Lang>(); }
        public static Task<List<Line>> ReadLinesAsync(BitmapSource image, string tag)
        {
            throw new NotSupportedException("이 빌드에는 글자 읽기 기능이 들어 있지 않아요.");
        }
#endif

        public static async Task<string> ReadAsync(BitmapSource image, string tag) { return Join(await ReadLinesAsync(image, tag)); }
        static string Join(List<Line> lines) { return string.Join("\r\n", lines.Select(l => l.Text)); }

        /// <summary>줄바꿈을 없애고 한 줄로 잇는다.</summary>
        public static string JoinLines(string text)
        {
            var sb = new StringBuilder();
            foreach (var part in (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim();
                if (t.Length == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(t);
            }
            return sb.ToString();
        }
    }
}
