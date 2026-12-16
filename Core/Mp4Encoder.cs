#if CHALKAK_SHARE
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace Chalkak
{
    /// <summary>Windows 기본 인코더(Media Foundation)로 H.264/AAC MP4 를 만든다. 별도 프로그램이 필요 없다.</summary>
    internal static class Mp4Encoder
    {
        static byte[] FlipRows(byte[] src, int w, int h)
        {
            int stride = w * 4;
            var dst = new byte[src.Length];
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(src, y * stride, dst, (h - 1 - y) * stride, stride);
            return dst;
        }

        public static async Task Encode(string path, int frameCount, Func<int, byte[]> frames, int w, int h, int fps, byte[] pcm48kStereo16)
        {
            bool hasAudio = pcm48kStereo16 != null && pcm48kStereo16.Length > 0;
            var vprops = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)w, (uint)h);
            vprops.FrameRate.Numerator = (uint)fps;
            vprops.FrameRate.Denominator = 1;
            var vdesc = new VideoStreamDescriptor(vprops);

            MediaStreamSource mss;
            if (hasAudio)
            {
                var adesc = new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(48000, 2, 16));
                mss = new MediaStreamSource(vdesc, adesc);
            }
            else mss = new MediaStreamSource(vdesc);
            mss.BufferTime = TimeSpan.Zero;
            mss.Duration = TimeSpan.FromSeconds((double)frameCount / fps);

            var gate = new object();
            int vi = 0;
            int apos = 0;
            const int audioChunk = 4800 * 4;                                        // 0.1초 분량(바이트)
            mss.SampleRequested += (sender, args) =>
            {
                lock (gate)
                {
                    try
                    {
                        var req = args.Request;
                        if (req.StreamDescriptor is VideoStreamDescriptor)
                        {
                            if (vi >= frameCount) { req.Sample = null; return; }
                            byte[] px = FlipRows(frames(vi), w, h);          // Media Foundation 은 BGRA 를 아래쪽 줄부터 읽어서 뒤집어 넘긴다
                            var sample = MediaStreamSample.CreateFromBuffer(CryptographicBuffer.CreateFromByteArray(px),
                                TimeSpan.FromTicks(vi * 10000000L / fps));
                            sample.Duration = TimeSpan.FromTicks(10000000L / fps);
                            req.Sample = sample;
                            vi++;
                        }
                        else
                        {
                            if (!hasAudio || apos >= pcm48kStereo16.Length) { req.Sample = null; return; }
                            int n = Math.Min(audioChunk, pcm48kStereo16.Length - apos);
                            var chunk = new byte[n];
                            Buffer.BlockCopy(pcm48kStereo16, apos, chunk, 0, n);
                            var sample = MediaStreamSample.CreateFromBuffer(CryptographicBuffer.CreateFromByteArray(chunk),
                                TimeSpan.FromTicks(apos / 4L * 10000000L / 48000));
                            sample.Duration = TimeSpan.FromTicks(n / 4L * 10000000L / 48000);
                            req.Sample = sample;
                            apos += n;
                        }
                    }
                    catch { args.Request.Sample = null; }
                }
            };

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Video.Width = (uint)w;
            profile.Video.Height = (uint)h;
            long bitrate = (long)w * h * fps / 8;                                   // 0.125 bit/픽셀
            profile.Video.Bitrate = (uint)Math.Max(1500000L, Math.Min(20000000L, bitrate));
            profile.Video.FrameRate.Numerator = (uint)fps;
            profile.Video.FrameRate.Denominator = 1;
            if (!hasAudio) profile.Audio = null;

            File.WriteAllBytes(path, new byte[0]);
            var file = await StorageFile.GetFileFromPathAsync(path);
            var transcoder = new MediaTranscoder();
            using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var prep = await transcoder.PrepareMediaStreamSourceTranscodeAsync(mss, stream, profile);
                if (!prep.CanTranscode)
                    throw new InvalidOperationException("MP4 인코딩을 시작하지 못했어요. (" + prep.FailureReason + ")");
                await prep.TranscodeAsync();
            }
        }
    }
}
#endif
