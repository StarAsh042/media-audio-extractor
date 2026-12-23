using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MediaAudioExtractor
{
    /// <summary>按键音音色：按按钮类型区分，同一类按钮声音一致。</summary>
    internal enum KeySoundKind
    {
        Plastic = 0,   // 普通塑料键：顶栏、缩放/标记、传输小键、粘贴/浏览…
        Segment,       // 分段键：WAVEFORM / CHART、格式 MP3 / M4A / …
        Toggle,        // 开关：低切、响度标准化
        Selector,      // 循环选择器：音质、码率
        Action,        // 主操作键：播放、试听、下载、导出
        Lamp           // 指示灯：PHONES
    }

    // ------------------------------------------------------------------
    //  按键音：程序合成的短促机械键声（44.1kHz / 16-bit / 单声道）
    //
    //  · 不依赖外部音频文件，首次用到某类音色时合成一小段 WAV 并常驻内存
    //  · 通过 winmm PlaySound(SND_MEMORY | SND_ASYNC) 异步播放，
    //    不阻塞界面，也不会打断 waveOut 的正文播放
    //  · 每类按钮有自己的音色（见 KeySoundKind）：分段键更轻更高、
    //    开关更闷更长、选择器带金属定位感、主操作键更沉、指示灯最轻
    // ------------------------------------------------------------------
    internal static class KeySound
    {
        private const int SampleRate = 44100;

        private const uint SND_ASYNC = 0x0001;
        private const uint SND_NODEFAULT = 0x0002;
        private const uint SND_MEMORY = 0x0004;

        [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

        /// <summary>一种音色的合成参数。</summary>
        private sealed class Spec
        {
            public double Duration = 0.052;
            public double[,] Primary;
            public double PrimaryNoise = 0.34;
            public double PrimaryNoiseTau = 0.0022;
            public double BounceDelay = 0.0105;
            public double BounceGain = 0.30;
            public double[,] Bounce;
            public double BounceNoise = 0.22;
            public double BounceNoiseTau = 0.0014;
            public double HighpassHz = 70;
            public double Peak = 0.42;
            public uint Seed = 0x51A7C0DEu;
        }

        private sealed class Voice
        {
            public byte[] Wav;
            public IntPtr Ptr;
        }

        // 各音色的模态表：频率 Hz、衰减时间常数 s、相对幅度
        private static readonly Spec[] Specs = BuildSpecs();
        private static readonly Voice[] Voices = new Voice[Specs.Length];
        private static readonly object Gate = new object();
        private static int _playCount;
        private static KeySoundKind _lastKind;

        /// <summary>自检/探针：已触发按键音的总次数与最近一次的音色。</summary>
        internal static int ProbePlayCount { get { return _playCount; } }
        internal static KeySoundKind ProbeLastKind { get { return _lastKind; } }

        /// <summary>自检/探针：普通塑料键的 WAV 字节。</summary>
        internal static byte[] ProbeWavBytes { get { return ProbeWavBytesOf(KeySoundKind.Plastic); } }

        /// <summary>自检/探针：指定音色的 WAV 字节（每次重新合成，便于校验格式与差异）。</summary>
        internal static byte[] ProbeWavBytesOf(KeySoundKind kind)
        {
            int i = (int)kind;
            if (i < 0 || i >= Specs.Length) { i = 0; }
            return BuildWav(Specs[i]);
        }

        /// <summary>播放一次按键音；没有音频设备时系统会静默忽略，不抛异常。</summary>
        internal static void PlayClick(KeySoundKind kind)
        {
            _playCount++;
            _lastKind = kind;
            try
            {
                Voice v = VoiceFor(kind);
                if (v != null)
                {
                    PlaySound(v.Ptr, IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
                }
            }
            catch (Exception) { }
        }

        private static Voice VoiceFor(KeySoundKind kind)
        {
            int i = (int)kind;
            if (i < 0 || i >= Voices.Length) { i = 0; }
            if (Voices[i] != null) { return Voices[i]; }
            lock (Gate)
            {
                if (Voices[i] == null)
                {
                    Voice v = new Voice();
                    v.Wav = BuildWav(Specs[i]);
                    v.Ptr = Marshal.AllocHGlobal(v.Wav.Length);
                    Marshal.Copy(v.Wav, 0, v.Ptr, v.Wav.Length);
                    // 进程内常驻，供 PlaySound 异步读取；生命周期到进程结束
                    Voices[i] = v;
                }
                return Voices[i];
            }
        }

        private static Spec[] BuildSpecs()
        {
            Spec[] all = new Spec[(int)KeySoundKind.Lamp + 1];

            // 普通塑料键：清脆的键帽触点 + 轻微回弹（基准音色）
            Spec plastic = new Spec();
            plastic.Primary = new double[,]
            {
                { 3200.0, 0.0018, 0.30 },   // 键帽触点脆响
                { 4700.0, 0.0010, 0.12 },
                { 1800.0, 0.0034, 0.26 },   // 塑料键帽本体
                { 1000.0, 0.0052, 0.22 },
                {  440.0, 0.0080, 0.14 },   // 键腔低频支撑
                {  230.0, 0.0110, 0.05 }
            };
            plastic.Bounce = new double[,]
            {
                { 3450.0, 0.0013, 0.28 },
                { 5000.0, 0.0008, 0.10 },
                { 1900.0, 0.0028, 0.24 },
                { 1080.0, 0.0042, 0.24 },
                {  470.0, 0.0068, 0.10 }
            };
            all[(int)KeySoundKind.Plastic] = plastic;

            // 分段键：更小更薄的键帽，声音更短、更高、更干净
            Spec segment = new Spec();
            segment.Duration = 0.034;
            segment.Primary = new double[,]
            {
                { 4000.0, 0.0011, 0.32 },
                { 5400.0, 0.0007, 0.12 },
                { 2300.0, 0.0020, 0.24 },
                { 1350.0, 0.0032, 0.16 },
                {  560.0, 0.0055, 0.07 }
            };
            segment.PrimaryNoise = 0.26;
            segment.PrimaryNoiseTau = 0.0015;
            segment.BounceDelay = 0.0075;
            segment.BounceGain = 0.20;
            segment.Bounce = new double[,]
            {
                { 4300.0, 0.0009, 0.26 },
                { 5700.0, 0.0006, 0.10 },
                { 2500.0, 0.0016, 0.20 },
                { 1450.0, 0.0026, 0.14 }
            };
            segment.BounceNoise = 0.16;
            segment.BounceNoiseTau = 0.0010;
            segment.HighpassHz = 120;
            segment.Peak = 0.36;
            segment.Seed = 0x2C91E4A7u;
            all[(int)KeySoundKind.Segment] = segment;

            // 开关：跷板式两段行程，声音更闷更长，第二段更明显
            Spec toggle = new Spec();
            toggle.Duration = 0.078;
            toggle.Primary = new double[,]
            {
                { 2600.0, 0.0022, 0.20 },
                { 1500.0, 0.0042, 0.30 },
                {  900.0, 0.0065, 0.24 },
                {  380.0, 0.0125, 0.16 }
            };
            toggle.PrimaryNoise = 0.20;
            toggle.PrimaryNoiseTau = 0.0026;
            toggle.BounceDelay = 0.021;
            toggle.BounceGain = 0.38;
            toggle.Bounce = new double[,]
            {
                { 2100.0, 0.0018, 0.24 },
                { 1200.0, 0.0036, 0.28 },
                {  720.0, 0.0060, 0.22 },
                {  320.0, 0.0110, 0.12 }
            };
            toggle.BounceNoise = 0.18;
            toggle.BounceNoiseTau = 0.0020;
            toggle.HighpassHz = 60;
            toggle.Peak = 0.44;
            toggle.Seed = 0x77B31A0Du;
            all[(int)KeySoundKind.Toggle] = toggle;

            // 选择器：带金属定位感的短促「嗒」，高频多、尾巴短
            Spec selector = new Spec();
            selector.Duration = 0.042;
            selector.Primary = new double[,]
            {
                { 4500.0, 0.0010, 0.26 },
                { 5800.0, 0.0006, 0.10 },
                { 2600.0, 0.0019, 0.22 },
                { 1700.0, 0.0030, 0.16 },
                {  760.0, 0.0050, 0.09 }
            };
            selector.PrimaryNoise = 0.24;
            selector.PrimaryNoiseTau = 0.0013;
            selector.BounceDelay = 0.008;
            selector.BounceGain = 0.18;
            selector.Bounce = new double[,]
            {
                { 4900.0, 0.0008, 0.24 },
                { 6200.0, 0.0005, 0.08 },
                { 2900.0, 0.0015, 0.20 },
                { 1900.0, 0.0024, 0.14 }
            };
            selector.BounceNoise = 0.14;
            selector.BounceNoiseTau = 0.0009;
            selector.HighpassHz = 160;
            selector.Peak = 0.34;
            selector.Seed = 0x1F6D83B5u;
            all[(int)KeySoundKind.Selector] = selector;

            // 主操作键：更大更厚的键帽，低频更足、尾巴稍长，像重型按钮
            Spec action = new Spec();
            action.Duration = 0.080;
            action.Primary = new double[,]
            {
                { 2900.0, 0.0018, 0.26 },
                { 4200.0, 0.0010, 0.10 },
                { 1650.0, 0.0038, 0.28 },
                {  860.0, 0.0070, 0.28 },
                {  330.0, 0.0160, 0.20 },
                {  165.0, 0.0280, 0.08 }
            };
            action.PrimaryNoise = 0.32;
            action.PrimaryNoiseTau = 0.0026;
            action.BounceDelay = 0.0130;
            action.BounceGain = 0.34;
            action.Bounce = new double[,]
            {
                { 3100.0, 0.0014, 0.26 },
                { 4500.0, 0.0008, 0.09 },
                { 1750.0, 0.0030, 0.24 },
                {  920.0, 0.0058, 0.24 },
                {  360.0, 0.0120, 0.12 }
            };
            action.BounceNoise = 0.20;
            action.BounceNoiseTau = 0.0018;
            action.HighpassHz = 50;
            action.Peak = 0.48;
            action.Seed = 0x63C0B47Fu;
            all[(int)KeySoundKind.Action] = action;

            // 指示灯：最轻的一下高频「叮」，几乎没有低频
            Spec lamp = new Spec();
            lamp.Duration = 0.026;
            lamp.Primary = new double[,]
            {
                { 5200.0, 0.0008, 0.30 },
                { 6800.0, 0.0005, 0.12 },
                { 3300.0, 0.0014, 0.20 }
            };
            lamp.PrimaryNoise = 0.10;
            lamp.PrimaryNoiseTau = 0.0008;
            lamp.BounceDelay = 0.006;
            lamp.BounceGain = 0.12;
            lamp.Bounce = new double[,]
            {
                { 5600.0, 0.0006, 0.24 },
                { 7200.0, 0.0004, 0.08 },
                { 3600.0, 0.0011, 0.16 }
            };
            lamp.BounceNoise = 0.08;
            lamp.BounceNoiseTau = 0.0006;
            lamp.HighpassHz = 300;
            lamp.Peak = 0.26;
            lamp.Seed = 0x48A25C17u;
            all[(int)KeySoundKind.Lamp] = lamp;

            return all;
        }

        private static byte[] BuildWav(Spec spec)
        {
            int count = (int)Math.Round(SampleRate * spec.Duration);
            double[] mix = new double[count];
            uint seed = spec.Seed;

            AddStrike(mix, 0.0, 1.0, spec.Primary, spec.PrimaryNoise, spec.PrimaryNoiseTau, ref seed);
            AddStrike(mix, spec.BounceDelay, spec.BounceGain, spec.Bounce, spec.BounceNoise, spec.BounceNoiseTau, ref seed);

            // 一阶高通：去掉直流与低频隆隆声
            double dt = 1.0 / SampleRate;
            double rc = 1.0 / (2.0 * Math.PI * spec.HighpassHz);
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
            double gain = peak > 1e-9 ? spec.Peak / peak : 0.0;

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
            if (start >= buf.Length || modes == null) { return; }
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
