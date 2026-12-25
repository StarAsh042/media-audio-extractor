using System;
using System.IO;

namespace MediaAudioExtractor
{
    internal static class PeakReader
    {
        public static float[] ReadPeaksFromWav(string path, int buckets, out double seconds)
        {
            bool ok;
            return ReadPeaksFromWav(path, buckets, out seconds, out ok);
        }

        public static float[] ReadPeaksFromWav(string path, int buckets, out double seconds, out bool ok)
        {
            return ReadPeaksRange(path, 0, -1, buckets, out seconds, out ok);
        }

        /// <summary>打开 16-bit PCM WAV 并定位数据区；供缓存校验复用。</summary>
        internal static bool OpenWav(string path, out FileStream fs, out int rate, out int channels,
                                     out long totalSamples, out long dataOffset)
        {
            fs = null; rate = 44100; channels = 1; totalSamples = 0; dataOffset = -1;
            try
            {
                fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                BinaryReader br = new BinaryReader(fs);
                if (new string(br.ReadChars(4)) != "RIFF") { return false; }
                br.ReadUInt32();
                if (new string(br.ReadChars(4)) != "WAVE") { return false; }
                int bits = 16;
                long dataLen = 0;
                bool fmtSeen = false;
                while (fs.Position + 8 <= fs.Length)
                {
                    string id = new string(br.ReadChars(4));
                    uint size = br.ReadUInt32();
                    if (id == "fmt ")
                    {
                        if (size < 16) { return false; }
                        int af = br.ReadUInt16();
                        channels = br.ReadUInt16();
                        rate = br.ReadInt32();
                        br.ReadInt32();
                        br.ReadUInt16();
                        bits = br.ReadUInt16();
                        long skip = (long)size - 16;
                        if (skip > 0) { fs.Seek(skip, SeekOrigin.Current); }
                        if (af != 1 || bits != 16) { return false; }
                        fmtSeen = true;
                    }
                    else if (id == "data")
                    {
                        dataOffset = fs.Position;
                        dataLen = size;
                        break;
                    }
                    else
                    {
                        fs.Seek((long)size + (size % 2), SeekOrigin.Current);
                    }
                }
                if (!fmtSeen || dataOffset < 0 || dataLen <= 0 || channels <= 0 || rate <= 0) { return false; }
                totalSamples = dataLen / (2L * channels);
                return totalSamples > 0;
            }
            catch (Exception)
            {
                if (fs != null) { try { fs.Dispose(); } catch (Exception) { } fs = null; }
                return false;
            }
        }

        /// <summary>
        /// 读取从 <paramref name="t0"/> 开始的一小段样本并混合为单声道（float −1..1），
        /// 返回实际读到的帧数与文件采样率。文件缺失/损坏或不是 16-bit PCM 时返回 0。
        /// 频谱分析等短窗读取用：每次独立打开文件，读一点就关，不占着试听 WAV。
        /// </summary>
        public static int ReadMonoSamples(string path, double t0, int count, float[] dst, out int rate)
        {
            rate = 0;
            if (dst == null || count <= 0) { return 0; }
            FileStream fs = null;
            int channels;
            long totalSamples, dataOffset;
            if (!OpenWav(path, out fs, out rate, out channels, out totalSamples, out dataOffset))
            {
                if (fs != null) { try { fs.Dispose(); } catch (Exception) { } }
                rate = 0;
                return 0;
            }
            try
            {
                long s0 = (long)(t0 * rate);
                if (s0 < 0) { s0 = 0; }
                if (s0 > totalSamples) { s0 = totalSamples; }
                long want = Math.Min(count, totalSamples - s0);
                if (want <= 0) { return 0; }
                fs.Seek(dataOffset + s0 * 2L * channels, SeekOrigin.Begin);
                int need = (int)(want * 2L * channels);
                byte[] buf = new byte[need];
                int got = 0;
                while (got < need)
                {
                    int n = fs.Read(buf, got, need - got);
                    if (n <= 0) { break; }
                    got += n;
                }
                int frames = got / (2 * channels);
                for (int i = 0; i < frames; i++)
                {
                    int sum = 0;
                    for (int c = 0; c < channels; c++)
                    {
                        int o = (i * channels + c) * 2;
                        sum += (short)(buf[o] | (buf[o + 1] << 8));
                    }
                    dst[i] = sum / (float)(channels * 32768.0);
                }
                return frames;
            }
            catch (Exception) { return 0; }
            finally
            {
                try { fs.Dispose(); } catch (Exception) { }
            }
        }

        /// <summary>
        /// 读取 [t0,t1] 区间的波形包络（t1&lt;=0 表示到结尾）。
        /// 峰值为绝对振幅 0..1（sample / 32768），不做区间归一化，保证整段/放大视图一致。
        /// ok 为 false 表示文件缺失/损坏/读取失败，调用方应保留旧包络而不是用全 0 覆盖。
        /// </summary>
        public static float[] ReadPeaksRange(string path, double t0, double t1, int buckets,
                                             out double totalSeconds)
        {
            bool ok;
            return ReadPeaksRange(path, t0, t1, buckets, out totalSeconds, out ok);
        }

        public static float[] ReadPeaksRange(string path, double t0, double t1, int buckets,
                                             out double totalSeconds, out bool ok)
        {
            totalSeconds = 0;
            ok = false;
            if (buckets < 16) { buckets = 16; }
            float[] peaks = new float[buckets];
            FileStream fs = null;
            int rate, channels;
            long totalSamples, dataOffset;
            if (!OpenWav(path, out fs, out rate, out channels, out totalSamples, out dataOffset))
            {
                if (fs != null) { try { fs.Dispose(); } catch (Exception) { } }
                return peaks;
            }
            try
            {
                totalSeconds = totalSamples / (double)rate;
                if (t0 < 0) { t0 = 0; }
                if (t1 <= 0 || t1 > totalSeconds) { t1 = totalSeconds; }
                long s0 = (long)(t0 * rate);
                long s1 = (long)(t1 * rate);
                if (s0 < 0) { s0 = 0; }
                if (s0 > totalSamples) { s0 = totalSamples; }
                if (s1 > totalSamples) { s1 = totalSamples; }
                long count = s1 - s0;
                if (count <= 0) { ok = true; return peaks; }

                fs.Seek(dataOffset + s0 * 2L * channels, SeekOrigin.Begin);
                int bufBytes = 1 << 16;
                byte[] buf = new byte[bufBytes];
                long done = 0;
                while (done < count)
                {
                    long leftSamples = count - done;
                    int want = (int)Math.Min(bufBytes, leftSamples * 2L * channels);
                    want -= want % (2 * channels);
                    if (want <= 0) { break; }
                    int got = fs.Read(buf, 0, want);
                    if (got <= 0) { break; }
                    int frames = got / (2 * channels);
                    if (frames <= 0) { break; }
                    for (int i = 0; i < frames; i++)
                    {
                        int a = 0;
                        for (int c = 0; c < channels; c++)
                        {
                            int o = (i * channels + c) * 2;
                            short v = (short)(buf[o] | (buf[o + 1] << 8));
                            int av = v < 0 ? -v : v;
                            if (av > a) { a = av; }
                        }
                        int b = (int)(((done + i) * (long)buckets) / count);
                        if (b < 0) { b = 0; }
                        if (b >= buckets) { b = buckets - 1; }
                        float f = a / 32768f;
                        if (f > peaks[b]) { peaks[b] = f; }
                    }
                    done += frames;
                }
                ok = true;
            }
            catch (Exception) { ok = false; }
            finally
            {
                try { fs.Dispose(); } catch (Exception) { }
            }
            return peaks;
        }
    }
}
