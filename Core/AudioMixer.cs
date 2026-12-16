using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Chalkak
{
    /// <summary>
    /// 소리 한 줄(시스템 소리 루프백 또는 마이크)을 영상과 같은 시계로 받아 둔다.
    /// 시스템 소리는 아무것도 재생하지 않을 때 데이터가 오지 않으므로, 시각 차이만큼 무음을 채워 영상과 길이를 맞춘다.
    /// </summary>
    internal class AudioTrackRecorder
    {
        readonly IWaveIn cap;
        readonly Stopwatch clock;
        readonly MemoryStream data = new MemoryStream();          // float32 스테레오(L,R 교대)
        readonly object gate = new object();
        readonly int rate, channels, bits;
        readonly bool isFloat;
        long frames;
        bool stopped;

        public AudioTrackRecorder(IWaveIn capture, Stopwatch clock)
        {
            cap = capture;
            this.clock = clock;
            var f = cap.WaveFormat;
            if (f.Encoding == WaveFormatEncoding.Extensible)
            {
                try { f = ((WaveFormatExtensible)f).ToStandardWaveFormat(); } catch { }
            }
            rate = Math.Max(8000, f.SampleRate);
            channels = Math.Max(1, f.Channels);
            bits = f.BitsPerSample;
            isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat;
            cap.DataAvailable += OnData;
        }

        public void Start() { cap.StartRecording(); }

        public void Stop()
        {
            lock (gate) { if (stopped) return; stopped = true; }
            try { cap.StopRecording(); } catch { }
            Thread.Sleep(120);
            try { cap.Dispose(); } catch { }
        }

        float Sample(byte[] b, int pos)
        {
            if (isFloat && bits == 32) return BitConverter.ToSingle(b, pos);
            if (bits == 16) return BitConverter.ToInt16(b, pos) / 32768f;
            if (bits == 24) return (((b[pos + 2] << 24) | (b[pos + 1] << 16) | (b[pos] << 8)) >> 8) / 8388608f;
            if (bits == 32) return BitConverter.ToInt32(b, pos) / 2147483648f;
            return 0f;
        }

        void OnData(object sender, WaveInEventArgs e)
        {
            lock (gate)
            {
                if (stopped) return;
                int bytesPer = bits / 8;
                int frameBytes = bytesPer * channels;
                if (frameBytes <= 0) return;
                int n = e.BytesRecorded / frameBytes;
                if (n <= 0) return;

                double startSec = clock.Elapsed.TotalSeconds - (double)n / rate;   // 이 조각이 시작된 시각
                long want = (long)(startSec * rate);
                if (want > frames + rate / 50) Silence(want - frames);              // 20ms 넘게 비면 무음으로 채움

                var buf = new float[n * 2];
                for (int i = 0; i < n; i++)
                {
                    int p = i * frameBytes;
                    float l = Sample(e.Buffer, p);
                    float r = channels > 1 ? Sample(e.Buffer, p + bytesPer) : l;
                    buf[i * 2] = l; buf[i * 2 + 1] = r;
                }
                var raw = new byte[buf.Length * 4];
                Buffer.BlockCopy(buf, 0, raw, 0, raw.Length);
                data.Write(raw, 0, raw.Length);
                frames += n;
            }
        }

        void Silence(long count)
        {
            var z = new byte[Math.Min(count, 48000) * 8];
            while (count > 0)
            {
                long c = Math.Min(count, 48000);
                data.Write(z, 0, (int)(c * 8));
                count -= c; frames += c;
            }
        }

        /// <summary>총 길이(초)에 맞춰 무음을 덧붙이고 48kHz 스테레오 float 로 변환해 돌려준다.</summary>
        public float[] Render48k(double totalSec)
        {
            long srcFrames;
            float[] src;
            lock (gate)
            {
                long want = (long)(totalSec * rate);
                if (want > frames) Silence(want - frames);
                srcFrames = data.Length / 8;
                src = new float[srcFrames * 2];
                Buffer.BlockCopy(data.GetBuffer(), 0, src, 0, (int)(srcFrames * 8));
            }
            int outFrames = (int)(totalSec * 48000);
            var outp = new float[outFrames * 2];
            if (srcFrames == 0) return outp;
            double step = (double)rate / 48000.0;
            for (int o = 0; o < outFrames; o++)
            {
                double pos = o * step;
                long i0 = (long)pos;
                float fr = (float)(pos - i0);
                long i1 = Math.Min(i0 + 1, srcFrames - 1);
                if (i0 >= srcFrames) i0 = srcFrames - 1;
                outp[o * 2] = src[i0 * 2] + (src[i1 * 2] - src[i0 * 2]) * fr;
                outp[o * 2 + 1] = src[i0 * 2 + 1] + (src[i1 * 2 + 1] - src[i0 * 2 + 1]) * fr;
            }
            return outp;
        }
    }

    internal static class AudioMixer
    {
        public static AudioTrackRecorder CreateSystem(Stopwatch clock) { return new AudioTrackRecorder(new WasapiLoopbackCapture(), clock); }
        public static AudioTrackRecorder CreateMic(Stopwatch clock) { return new AudioTrackRecorder(new WasapiCapture(), clock); }

        /// <summary>여러 줄을 더해 16비트 스테레오 PCM(48kHz)으로 만든다.</summary>
        public static byte[] MixToPcm16(List<float[]> tracks, int outFrames)
        {
            var pcm = new byte[outFrames * 4];
            for (int i = 0; i < outFrames * 2; i++)
            {
                float v = 0f;
                foreach (var t in tracks) if (i < t.Length) v += t[i];
                if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                short s = (short)Math.Round(v * 32767f);
                pcm[i * 2] = (byte)(s & 0xFF);
                pcm[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            return pcm;
        }
    }
}
