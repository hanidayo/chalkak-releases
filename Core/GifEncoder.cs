using System;
using System.Collections.Generic;
using System.IO;

namespace Chalkak
{
    /// <summary>
    /// 외부 라이브러리 없이 만드는 GIF 인코더. 전체 프레임에서 256색 팔레트를 하나 뽑고(중앙값 분할),
    /// 바뀐 부분만 저장해서 용량을 줄인다.
    /// </summary>
    internal static class GifEncoder
    {
        /// <param name="frames">프레임마다 BGRA 바이트(폭*높이*4)를 돌려주는 함수</param>
        public static void Encode(string path, int frameCount, Func<int, byte[]> frames, int w, int h, int delayCs)
        {
            if (frameCount <= 0) throw new InvalidOperationException("프레임이 없어요.");
            var lut = BuildPalette(frameCount, frames, w, h, out byte[] palette);

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' });
                bw.Write((ushort)w); bw.Write((ushort)h);
                bw.Write((byte)0xF7); bw.Write((byte)0); bw.Write((byte)0);          // 전역 팔레트 256색
                bw.Write(palette);
                bw.Write(new byte[] { 0x21, 0xFF, 0x0B });                           // 반복 재생
                bw.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                bw.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });

                byte[] prev = null;
                Pending pend = null;
                int pendDelay = 0;
                for (int f = 0; f < frameCount; f++)
                {
                    byte[] bgra = frames(f);
                    var cur = new byte[w * h];
                    for (int i = 0, p = 0; i < cur.Length; i++, p += 4)
                        cur[i] = lut[((bgra[p + 2] >> 3) << 10) | ((bgra[p + 1] >> 3) << 5) | (bgra[p] >> 3)];

                    if (prev == null)
                    {
                        pend = new Pending { X = 0, Y = 0, W = w, H = h, Transparent = false, Data = Lzw(cur) };
                        pendDelay = delayCs;
                        prev = cur;
                        continue;
                    }

                    int minX = w, minY = h, maxX = -1, maxY = -1;
                    for (int y = 0; y < h; y++)
                    {
                        int row = y * w;
                        for (int x = 0; x < w; x++)
                        {
                            if (cur[row + x] != prev[row + x])
                            {
                                if (x < minX) minX = x; if (x > maxX) maxX = x;
                                if (y < minY) minY = y; if (y > maxY) maxY = y;
                            }
                        }
                    }
                    if (maxX < 0) { pendDelay += delayCs; continue; }                // 달라진 게 없으면 앞 프레임을 더 오래 보여 줌

                    Flush(bw, pend, pendDelay);
                    int sw = maxX - minX + 1, sh = maxY - minY + 1;
                    var sub = new byte[sw * sh];
                    for (int y = 0; y < sh; y++)
                        for (int x = 0; x < sw; x++)
                        {
                            int a = (minY + y) * w + minX + x;
                            sub[y * sw + x] = cur[a] == prev[a] ? (byte)255 : cur[a];  // 255 = 투명(앞 화면 유지)
                        }
                    pend = new Pending { X = minX, Y = minY, W = sw, H = sh, Transparent = true, Data = Lzw(sub) };
                    pendDelay = delayCs;
                    prev = cur;
                }
                Flush(bw, pend, pendDelay);
                bw.Write((byte)0x3B);
            }
        }

        class Pending { public int X, Y, W, H; public bool Transparent; public byte[] Data; }

        static void Flush(BinaryWriter bw, Pending p, int delayCs)
        {
            if (p == null) return;
            delayCs = Math.Max(2, Math.Min(65535, delayCs));
            bw.Write(new byte[] { 0x21, 0xF9, 0x04 });
            bw.Write((byte)(0x04 | (p.Transparent ? 1 : 0)));                       // 처리 방법 1(그대로 두기) + 투명 여부
            bw.Write((ushort)delayCs);
            bw.Write((byte)255);
            bw.Write((byte)0);
            bw.Write((byte)0x2C);
            bw.Write((ushort)p.X); bw.Write((ushort)p.Y); bw.Write((ushort)p.W); bw.Write((ushort)p.H);
            bw.Write((byte)0);
            bw.Write((byte)8);                                                      // LZW 최소 코드 크기
            int pos = 0;
            while (pos < p.Data.Length)
            {
                int n = Math.Min(255, p.Data.Length - pos);
                bw.Write((byte)n);
                bw.Write(p.Data, pos, n);
                pos += n;
            }
            bw.Write((byte)0);
        }

        // ------------------------------------------------------------------ 팔레트
        class Box { public List<int> Keys = new List<int>(); public long Count; }

        static byte[] BuildPalette(int frameCount, Func<int, byte[]> frames, int w, int h, out byte[] palette)
        {
            var hist = new int[32768];
            int samples = Math.Min(frameCount, 12);
            for (int s = 0; s < samples; s++)
            {
                int fi = samples == 1 ? 0 : s * (frameCount - 1) / (samples - 1);
                byte[] b = frames(fi);
                for (int i = 0; i + 3 < b.Length; i += 16)                           // 4픽셀마다 하나씩
                    hist[((b[i + 2] >> 3) << 10) | ((b[i + 1] >> 3) << 5) | (b[i] >> 3)]++;
            }

            var first = new Box();
            for (int k = 0; k < 32768; k++) if (hist[k] > 0) { first.Keys.Add(k); first.Count += hist[k]; }
            var boxes = new List<Box> { first };
            while (boxes.Count < 255)
            {
                Box best = null;
                foreach (var bx in boxes) if (bx.Keys.Count > 1 && (best == null || bx.Count > best.Count)) best = bx;
                if (best == null) break;

                int rMin = 31, rMax = 0, gMin = 31, gMax = 0, bMin = 31, bMax = 0;
                foreach (int k in best.Keys)
                {
                    int r = k >> 10, g = (k >> 5) & 31, b2 = k & 31;
                    if (r < rMin) rMin = r; if (r > rMax) rMax = r;
                    if (g < gMin) gMin = g; if (g > gMax) gMax = g;
                    if (b2 < bMin) bMin = b2; if (b2 > bMax) bMax = b2;
                }
                int axis = 0;                                                       // 0=R 1=G 2=B (가장 넓은 축)
                int rr = rMax - rMin, gr = gMax - gMin, br = bMax - bMin;
                if (gr >= rr && gr >= br) axis = 1; else if (br >= rr && br >= gr) axis = 2;
                int a = axis;
                best.Keys.Sort((x, y) =>
                {
                    int vx = a == 0 ? x >> 10 : a == 1 ? (x >> 5) & 31 : x & 31;
                    int vy = a == 0 ? y >> 10 : a == 1 ? (y >> 5) & 31 : y & 31;
                    return vx.CompareTo(vy);
                });
                long half = best.Count / 2, acc = 0;
                int cut = best.Keys.Count / 2;
                for (int i = 0; i < best.Keys.Count; i++)
                {
                    acc += hist[best.Keys[i]];
                    if (acc >= half) { cut = i + 1; break; }
                }
                if (cut < 1) cut = 1;
                if (cut > best.Keys.Count - 1) cut = best.Keys.Count - 1;

                var lo = new Box(); var hi = new Box();
                for (int i = 0; i < best.Keys.Count; i++)
                {
                    var tgt = i < cut ? lo : hi;
                    tgt.Keys.Add(best.Keys[i]); tgt.Count += hist[best.Keys[i]];
                }
                boxes.Remove(best); boxes.Add(lo); boxes.Add(hi);
            }

            palette = new byte[768];
            var pr = new int[256]; var pg = new int[256]; var pb = new int[256];
            int n = 0;
            foreach (var bx in boxes)
            {
                if (bx.Keys.Count == 0 || n >= 255) continue;
                double sr = 0, sg = 0, sb = 0, tot = 0;
                foreach (int k in bx.Keys)
                {
                    double c = hist[k];
                    sr += (k >> 10) * c; sg += ((k >> 5) & 31) * c; sb += (k & 31) * c; tot += c;
                }
                int r5 = (int)Math.Round(sr / tot), g5 = (int)Math.Round(sg / tot), b5 = (int)Math.Round(sb / tot);
                pr[n] = (r5 << 3) | (r5 >> 2); pg[n] = (g5 << 3) | (g5 >> 2); pb[n] = (b5 << 3) | (b5 >> 2);
                palette[n * 3] = (byte)pr[n]; palette[n * 3 + 1] = (byte)pg[n]; palette[n * 3 + 2] = (byte)pb[n];
                n++;
            }
            if (n == 0) n = 1;

            var lut = new byte[32768];
            for (int k = 0; k < 32768; k++)
            {
                int r5 = k >> 10, g5 = (k >> 5) & 31, b5 = k & 31;
                int r = (r5 << 3) | (r5 >> 2), g = (g5 << 3) | (g5 >> 2), b = (b5 << 3) | (b5 >> 2);
                int bestI = 0, bestD = int.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    int dr = r - pr[i], dg = g - pg[i], db = b - pb[i];
                    int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;                 // 눈에 민감한 초록에 가중치
                    if (d < bestD) { bestD = d; bestI = i; }
                }
                lut[k] = (byte)bestI;
            }
            return lut;
        }

        // ------------------------------------------------------------------ LZW
        class BitSink
        {
            public readonly MemoryStream Ms = new MemoryStream();
            int cur, nbits;
            public void Write(int code, int size)
            {
                cur |= code << nbits;
                nbits += size;
                while (nbits >= 8) { Ms.WriteByte((byte)(cur & 0xFF)); cur >>= 8; nbits -= 8; }
            }
            public void Finish() { if (nbits > 0) { Ms.WriteByte((byte)(cur & 0xFF)); cur = 0; nbits = 0; } }
        }

        static byte[] Lzw(byte[] px)
        {
            const int Clear = 256, Eoi = 257;
            var sink = new BitSink();
            var dict = new Dictionary<int, int>();
            int next = 258, bits = 9;
            sink.Write(Clear, bits);
            int prefix = px[0];
            for (int i = 1; i < px.Length; i++)
            {
                int c = px[i];
                int key = (prefix << 8) | c;
                int code;
                if (dict.TryGetValue(key, out code)) { prefix = code; continue; }
                sink.Write(prefix, bits);
                if (next >= (1 << bits) && bits < 12) bits++;
                if (next < 4096) { dict[key] = next++; }
                else { sink.Write(Clear, bits); dict.Clear(); next = 258; bits = 9; }
                prefix = c;
            }
            sink.Write(prefix, bits);
            if (next >= (1 << bits) && bits < 12) bits++;
            sink.Write(Eoi, bits);
            sink.Finish();
            return sink.Ms.ToArray();
        }
    }
}
