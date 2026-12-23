using System;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  频谱取样：把试听 WAV 的一小段 PCM 做 FFT，汇总成对数频段能量，
    //  供 MONITOR 列的 RESPONSE 铭牌显示当前音频的低 / 中 / 高频分布。
    //
    //  · 只读 16-bit PCM 的试听 WAV，纯计算、无状态
    //  · 频段按听感等宽（对数）排列：20 Hz ~ 20 kHz，共 Bands 段
    //  · 幅度为线性值（满幅正弦 ≈ 1），归一化与平滑由调用方负责
    // ------------------------------------------------------------------
    internal static class SpectrumTap
    {
        /// <summary>对数频段数量（RESPONSE 曲线上的采样点）。</summary>
        public const int Bands = 28;
        /// <summary>FFT 窗长：44.1kHz 下约 46ms，兼顾低频分辨率与瞬态响应。</summary>
        public const int FftSize = 2048;

        private const double BandLowHz = 20.0;
        private const double BandHighHz = 20000.0;

        /// <summary>
        /// 取样 <paramref name="sec"/> 时刻的频段幅度（线性）。
        /// 音频尚未载入 / 读取失败时返回 false，<paramref name="bands"/> 保持不变。
        /// </summary>
        public static bool SampleAt(string wavPath, double sec, float[] bands)
        {
            if (bands == null || bands.Length != Bands) { return false; }
            float[] frame = new float[FftSize];
            int rate;
            int got = PeakReader.ReadMonoSamples(wavPath, sec, FftSize, frame, out rate);
            if (got <= 0 || rate <= 0) { return false; }
            double[] power = new double[Bands];
            Accumulate(frame, got, rate, power);
            for (int i = 0; i < Bands; i++) { bands[i] = (float)Math.Sqrt(power[i]); }
            return true;
        }

        /// <summary>
        /// 整段平均频谱：在 [0,duration] 上均匀取 <paramref name="windows"/> 个窗做功率平均。
        /// 用于没有播放时显示这份音频整体的音色分布。
        /// </summary>
        public static bool Average(string wavPath, double duration, float[] bands, int windows)
        {
            if (bands == null || bands.Length != Bands) { return false; }
            if (duration <= 0) { return false; }
            if (windows < 8) { windows = 8; }
            double[] power = new double[Bands];
            float[] frame = new float[FftSize];
            int ok = 0;
            for (int i = 0; i < windows; i++)
            {
                double sec = duration * (i + 0.5) / windows;
                int rate;
                int got = PeakReader.ReadMonoSamples(wavPath, sec, FftSize, frame, out rate);
                if (got <= 0 || rate <= 0) { continue; }
                Accumulate(frame, got, rate, power);
                ok++;
            }
            if (ok == 0) { return false; }
            for (int i = 0; i < Bands; i++) { bands[i] = (float)Math.Sqrt(power[i] / ok); }
            return true;
        }

        /// <summary>一个窗的功率累加到各对数频段（不足的样本补零）。</summary>
        private static void Accumulate(float[] frame, int got, int rate, double[] power)
        {
            double[] re = new double[FftSize];
            double[] im = new double[FftSize];
            // 周期 Hann 窗：压低频谱泄漏，主瓣宽度换频率分辨率
            for (int i = 0; i < FftSize; i++)
            {
                double w = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / FftSize);
                re[i] = (i < got ? frame[i] : 0f) * w;
            }
            Fft(re, im);

            double binHz = rate / (double)FftSize;
            double ratio = BandHighHz / BandLowHz;
            double nyquist = rate * 0.5;
            for (int b = 0; b < Bands; b++)
            {
                double f0 = BandLowHz * Math.Pow(ratio, b / (double)Bands);
                double f1 = BandLowHz * Math.Pow(ratio, (b + 1) / (double)Bands);
                if (f0 >= nyquist) { break; }
                if (f1 > nyquist) { f1 = nyquist; }
                int k0 = (int)Math.Ceiling(f0 / binHz);
                int k1 = (int)Math.Floor(f1 / binHz);
                if (k1 < k0) { k1 = k0; }   // 低频段窄于一个 bin：取最近的那根
                if (k0 < 1) { k0 = 1; }      // 跳过直流
                double max = 0;
                for (int k = k0; k <= k1 && k < FftSize / 2; k++)
                {
                    double m = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                    if (m > max) { max = m; }
                }
                // Hann 窗下，幅度 A 的正弦在峰值 bin 上约为 A·N/4
                double amp = 4.0 * max / FftSize;
                power[b] += amp * amp;
            }
        }

        /// <summary>原地迭代基 2 FFT（数组长度必须是 2 的幂）。</summary>
        private static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) { j ^= bit; }
                j ^= bit;
                if (i < j)
                {
                    double tr = re[i]; re[i] = re[j]; re[j] = tr;
                    double ti = im[i]; im[i] = im[j]; im[j] = ti;
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                double wlenR = Math.Cos(ang);
                double wlenI = Math.Sin(ang);
                int half = len / 2;
                for (int i = 0; i < n; i += len)
                {
                    double wr = 1.0, wi = 0.0;
                    for (int j = 0; j < half; j++)
                    {
                        int u = i + j;
                        int v = u + half;
                        double vr = re[v] * wr - im[v] * wi;
                        double vi = re[v] * wi + im[v] * wr;
                        re[v] = re[u] - vr;
                        im[v] = im[u] - vi;
                        re[u] += vr;
                        im[u] += vi;
                        double nwr = wr * wlenR - wi * wlenI;
                        wi = wr * wlenI + wi * wlenR;
                        wr = nwr;
                    }
                }
            }
        }
    }
}
