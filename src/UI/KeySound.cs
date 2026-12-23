using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  按键音：程序合成的短促塑料键「嗒」声（44.1kHz / 16-bit / 单声道）
    //
    //  · 不依赖外部音频文件，首次使用时合成一小段 WAV 并常驻内存
    //  · 通过 winmm PlaySound(SND_MEMORY | SND_ASYNC) 异步播放，
    //    不阻塞界面，也不会打断 waveOut 的正文播放
    //  · 双段击键：按下瞬间的高频触点 + 约 10.5ms 后的轻微回弹
    // ------------------------------------------------------------------
    internal static class KeySound
    {
        private const int SampleRate = 44100;
        private const double ClickPeak = 0.42;

        private const uint SND_ASYNC = 0x0001;
        private const uint SND_NODEFAULT = 0x0002;
        private const uint SND_MEMORY = 0x0004;

        [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

        // 按下瞬间的塑料键帽 / 机壳共鸣：频率 Hz、衰减时间常数 s、相对幅度
        private static readonly double[,] PrimaryModes = new double[,]
        {
            { 3200.0, 0.0018, 0.30 },   // 键帽触点脆响
            { 4700.0, 0.0010, 0.12 },
            { 1800.0, 0.0034, 0.26 },   // 塑料键帽本体
            { 1000.0, 0.0052, 0.22 },
            {  440.0, 0.0080, 0.14 },   // 键腔低频支撑
            {  230.0, 0.0110, 0.05 }
        };

        // 键帽回弹：略高、略轻、收得更快
        private static readonly double[,] BounceModes = new double[,]
        {
            { 3450.0, 0.0013, 0.28 },
            { 5000.0, 0.0008, 0.10 },
            { 1900.0, 0.0028, 0.24 },
            { 1080.0, 0.0042, 0.24 },
            {  470.0, 0.0068, 0.10 }
        };

        private static readonly byte[] ClickWav = BuildClickWav();
        private static readonly IntPtr ClickPtr = AllocClick(ClickWav);
        private static int _playCount;

        /// <summary>自检/探针：已触发按键音的次数。</summary>
        internal static int ProbePlayCount { get { return _playCount; } }

        internal static byte[] ProbeWavBytes { get { return BuildClickWav(); } }

        /// <summary>播放一次按键音；没有音频设备时系统会静默忽略，不抛异常。</summary>
        internal static void PlayClick()
        {
            _playCount++;
            try
            {
                PlaySound(ClickPtr, IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
            }
            catch (Exception) { }
        }

        private static IntPtr AllocClick(byte[] wav)
        {
            IntPtr mem = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, mem, wav.Length);
            // 进程内常驻，供 PlaySound 异步读取；生命周期到进程结束
            return mem;
        }

        private static byte[] BuildClickWav()
        {
            const double duration = 0.052;   // 52ms：短促、不拖尾
            int count = (int)Math.Round(SampleRate * duration);
            double[] mix = new double[count];
            uint seed = 0x51A7C0DEu;

            AddStrike(mix, 0.0, 1.0, PrimaryModes, 0.34, 0.0022, ref seed);
            AddStrike(mix, 0.0105, 0.30, BounceModes, 0.22, 0.0014, ref seed);

            // 70Hz 一阶高通：去掉直流与低频隆隆声
            double dt = 1.0 / SampleRate;
            double rc = 1.0 / (2.0 * Math.PI * 70.0);
            double a = rc / (rc + dt);
            double prevIn = 0.0, hp = 0.0;
            for (int i = 0; i < count; i++)
            {
                double x = mix[i];
                hp = a * (hp + x - prevIn);
                prevIn = x;
                mix[i] = hp;
            }

            // 末尾 4ms 余弦淡出，避免截断产生额外的咔哒声
            int fade = (int)(SampleRate * 0.004);
            if (fade > count) { fade = count; }
            for (int i = 0; i < fade; i++)
            {
                int idx = count - 1 - i;
                double k = i / (double)fade;
                mix[idx] *= 0.5 - 0.5 * Math.Cos(Math.PI * k);
            }

            double peak = 0.0;
            for (int i = 0; i < count; i++)
            {
                double v = Math.Abs(mix[i]);
                if (v > peak) { peak = v; }
            }
            double gain = peak > 1e-9 ? ClickPeak / peak : 0.0;

            byte[] pcm = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                double v = mix[i] * gain;
                if (v > 1.0) { v = 1.0; }
                else if (v < -1.0) { v = -1.0; }
                short s = (short)Math.Round(v * 32767.0);
                pcm[i * 2] = (byte)(s & 0xFF);
                pcm[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                bw.Write((uint)(36 + pcm.Length));
                bw.Write(new byte[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                bw.Write(new byte[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                bw.Write((uint)16);
                bw.Write((ushort)1);                    // PCM
                bw.Write((ushort)1);                    // mono
                bw.Write((uint)SampleRate);
                bw.Write((uint)(SampleRate * 2));       // byte rate
                bw.Write((ushort)2);                    // block align
                bw.Write((ushort)16);                   // bits per sample
                bw.Write(new byte[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                bw.Write((uint)pcm.Length);
                bw.Write(pcm);
                bw.Flush();
                return ms.ToArray();
            }
        }

        private static void AddStrike(double[] buf, double startSec, double gain,
                                      double[,] modes, double noiseAmp, double noiseTau,
                                      ref uint seed)
        {
            int start = (int)Math.Round(startSec * SampleRate);
            if (start >= buf.Length) { return; }
            int len = buf.Length - start;
            double dt = 1.0 / SampleRate;

            for (int m = 0; m < modes.GetLength(0); m++)
            {
                double f = modes[m, 0];
                double tau = modes[m, 1];
                double amp = modes[m, 2] * gain;
                double w = 2.0 * Math.PI * f;
                for (int i = 0; i < len; i++)
                {
                    double t = i * dt;
                    double env = Math.Exp(-t / tau) * (1.0 - Math.Exp(-t / 0.00012));
                    buf[start + i] += amp * env * Math.Sin(w * t);
                }
            }

            // 触点噪声：高通白噪脉冲，提供「嗒」的瞬态
            double prev = 0.0;
            for (int i = 0; i < len; i++)
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                double white = (seed & 0xFFFFFFu) / 8388607.5 - 1.0;
                double hpN = white - prev;
                prev = white;
                double t = i * dt;
                double env = Math.Exp(-t / noiseTau) * (1.0 - Math.Exp(-t / 0.00006));
                buf[start + i] += gain * noiseAmp * env * (white * 0.45 + hpN * 0.30);
            }
        }
    }
}
