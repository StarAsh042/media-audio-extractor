using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  播放器：winmm waveOut + 内置 ffmpeg 流式解码
    //
    //  为什么不用系统现成的播放能力：
    //    · MCI 的 waveaudio 设备只认 WAV —— 原文件若是 m4a / mp3 就打不开
    //    · WPF 的 MediaPlayer 实测打不开 m4a（它走 WMP 那套栈，MP4/AAC 支持不可靠）
    //  所以这里用「ffmpeg 解码 → stdout → waveOut 流式输出」：
    //  格式支持完全交给 ffmpeg（本来就要内置它），输出只依赖系统自带的 winmm，
    //  依然不引入任何第三方音频库。
    // ------------------------------------------------------------------
    internal sealed class WaveOutPlayer : IDisposable, IAudioPlayer
    {
        private const int Rate = 44100;                 // 统一输出 44.1kHz 立体声 16bit
        private const int Channels = 2;                 // 立体声：单声道下混会丢掉声像和左右差异
        private const int ChunkMs = 80;                 // 每块 80ms
        private const int ChunkSamples = Rate * ChunkMs / 1000;   // 每块帧数
        private const int ChunkBytes = ChunkSamples * 2 * Channels;
        private const int ChunkCount = 3;               // 三缓冲，避免块间断音
        private const int JoinTimeoutMs = 2000;

        private const uint WAVE_MAPPER = 0xFFFFFFFF;
        private const uint CALLBACK_NULL = 0;
        private const uint TIME_MS = 0x0001;
        private const uint TIME_SAMPLES = 0x0002;
        private const uint TIME_BYTES = 0x0004;
        private const uint WHDR_DONE = 0x00000001;

        private enum PlayState { Stopped = 0, Playing = 1, Paused = 2 }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        /// <summary>
        /// MMTIME 的真实布局是 wType(4) + 8 字节联合体 = **12 字节**
        /// （smpte / midi 成员决定了联合体为 8 字节）。只声明 8 字节并传 sizeof=8 时，
        /// waveOutGetPosition 返回 MMSYSERR_ERROR(1)，位置永远为 0。故补足尾部 4 字节。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct MMTIME
        {
            public uint wType;
            public uint val;
            public uint extra;
        }

        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr hwo, uint dev, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutPause(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutRestart(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutGetPosition(IntPtr hwo, ref MMTIME t, int size);
        [DllImport("winmm.dll")] private static extern int waveOutSetVolume(IntPtr hwo, uint volume);

        private string _path;
        private double _lengthMs;
        /// <summary>试听时附加的 ffmpeg 滤镜链（效果预览）；空表示原样播放。</summary>
        public string AudioFilter;
        private double _startMs;          // 本次播放的起点 / 停止后的停留位置（毫秒）
        private double _pausedPosMs;      // 暂停瞬间的位置
        private double _pendingSeekMs = -1; // 暂停中 Seek 的目标位置
        private string _lastError = "";
        private IntPtr _hwo = IntPtr.Zero;
        private IntPtr[] _bufs;           // 每块的数据内存
        private IntPtr[] _hdrs;           // 每块的 WAVEHDR
        private int _hdrSize;
        private Process _proc;
        private Thread _feeder;
        private System.Windows.Forms.Timer _rangeTimer;
        private double _rangeEndMs = -1;

        private volatile bool _stop;
        private volatile bool _eof;
        private volatile bool _failed;
        private volatile int _state;      // PlayState
        private volatile int _meterL;     // 最近一块 PCM 的左右声道峰值（0..32767）
        private volatile int _meterR;
        /// <summary>
        /// 每次 Start 自增。喂数线程启动时记下自己的代号，之后每次写缓冲前都核对一次；
        /// 一旦不相等就说明「这次播放已经被新的播放取代」，必须立刻退出，绝不能再去碰
        /// 已经易主的缓冲或设备句柄。
        /// </summary>
        private volatile int _generation;
        private long _written;            // 已送入设备的采样数（用 Interlocked 访问）

        public bool IsOpen { get { return _path != null; } }
        public double LengthMs { get { return _lengthMs; } }
        public string LastError { get { return _lastError; } }
        public double MeterLeft { get { return _meterL / 32768.0; } }
        public double MeterRight { get { return _meterR / 32768.0; } }
        public bool IsPaused { get { return _path != null && (PlayState)_state == PlayState.Paused; } }

        public double PositionMs
        {
            get
            {
                if (_path == null) { return 0; }
                PlayState st = (PlayState)_state;
                if (st == PlayState.Paused)
                {
                    return _pendingSeekMs >= 0 ? _pendingSeekMs : _pausedPosMs;
                }
                if (st == PlayState.Stopped) { return _startMs; }
                double played = PlayedSamples(_hwo);
                double ms = _startMs + played * 1000.0 / Rate;
                if (_rangeEndMs > 0 && ms > _rangeEndMs) { ms = _rangeEndMs; }
                if (_lengthMs > 0 && ms > _lengthMs) { ms = _lengthMs; }
                return ms;
            }
        }

        public bool IsPlaying
        {
            get
            {
                if ((PlayState)_state != PlayState.Playing || _failed) { return false; }
                if (_eof && PlayedSamples(_hwo) >= Interlocked.Read(ref _written)) { return false; }
                return true;
            }
        }

        public string Open(string path) { return Open(path, 0); }

        /// <summary>
        /// 只探测文件可读性与时长；真正解码在按下播放时才开始。
        /// durationHint &gt; 0 时直接采用（调用方已经知道时长），
        /// 避免在 UI 线程里再同步跑一次 ffmpeg 探测导致卡顿。
        /// </summary>
        public string Open(string path, double durationHint)
        {
            Close();
            _lastError = "";
            if (string.IsNullOrEmpty(path)) { _lastError = "未提供文件。"; return _lastError; }
            if (!File.Exists(path)) { _lastError = "找不到文件：" + path; return _lastError; }
            double dur = durationHint;
            if (dur <= 0.05) { dur = Extractor.ProbeDuration(path); }
            if (dur <= 0.05) { _lastError = "无法读取该文件（时长无效）。"; return _lastError; }
            _path = path;
            _lengthMs = dur * 1000.0;
            _startMs = 0;
            _state = (int)PlayState.Stopped;
            return null;
        }

        public void PlayFrom(double ms) { Start(ms, -1); }

        public void PlayRange(double fromMs, double toMs)
        {
            double a = Math.Max(0, fromMs);
            double b = toMs;
            if (_lengthMs > 0)
            {
                if (a > _lengthMs) { a = _lengthMs; }
                if (b > _lengthMs) { b = _lengthMs; }
            }
            if (b <= a + 1) { b = a + 50; }
            Start(a, b);
        }

        /// <summary>暂停：只暂停输出设备，不停止解码喂数线程。</summary>
        public void Pause()
        {
            if (_path == null || (PlayState)_state != PlayState.Playing) { return; }
            if (_hwo == IntPtr.Zero) { return; }
            double pos;
            try
            {
                if (waveOutPause(_hwo) != 0)
                {
                    _lastError = "暂停音频设备失败。";
                    return;
                }
                pos = _startMs + PlayedSamples(_hwo) * 1000.0 / Rate;
            }
            catch (Exception ex)
            {
                _lastError = "暂停音频设备失败：" + ex.Message;
                return;
            }
            if (_rangeEndMs > 0 && pos > _rangeEndMs) { pos = _rangeEndMs; }
            if (_lengthMs > 0 && pos > _lengthMs) { pos = _lengthMs; }
            if (pos < 0) { pos = 0; }
            _pausedPosMs = pos;
            _pendingSeekMs = -1;
            _state = (int)PlayState.Paused;
            _lastError = "";
        }

        /// <summary>
        /// 继续播放：正常情况下仅 waveOutRestart，不重启 ffmpeg、不重建设备；
        /// 若暂停期间 Seek 过，则从新位置重新起播（旧缓冲已静音丢弃，不会泄漏声音）。
        /// </summary>
        public void Resume()
        {
            if (_path == null || (PlayState)_state != PlayState.Paused) { return; }
            if (_pendingSeekMs >= 0)
            {
                double p = _pendingSeekMs;
                _pendingSeekMs = -1;
                Start(p, -1);
                return;
            }
            int r = -1;
            try { r = waveOutRestart(_hwo); } catch (Exception) { r = -1; }
            if (r != 0)
            {
                // 设备句柄失效等异常：按暂停位置重新起播兜底
                Start(_pausedPosMs, -1);
                return;
            }
            _state = (int)PlayState.Playing;
            _lastError = "";
        }

        public void Stop()
        {
            StopInternal();
            _startMs = 0;
        }

        public void Seek(double ms)
        {
            if (_path == null) { return; }
            double t = Math.Max(0, ms);
            if (_lengthMs > 0 && t > _lengthMs) { t = _lengthMs; }
            PlayState st = (PlayState)_state;
            if (st == PlayState.Paused)
            {
                // 暂停中只记录新位置，保持暂停；Resume 时才从该位置起播
                _pendingSeekMs = t;
                _lastError = "";
                return;
            }
            if (st == PlayState.Playing)
            {
                // 播放中定位：以新位置重建解码与设备，保持播放
                Start(t, -1);
                return;
            }
            _startMs = t;
            _lastError = "";
        }

        public void Close()
        {
            StopInternal();
            _path = null;
            _lengthMs = 0;
            _startMs = 0;
        }

        /// <summary>音量 0..1：左右声道打包为 0xFFFF 量程。</summary>
        public void SetVolume(double volume)
        {
            if (_hwo == IntPtr.Zero) { return; }
            double v = volume;
            if (double.IsNaN(v) || double.IsInfinity(v)) { v = 1; }
            if (v < 0) { v = 0; }
            if (v > 1) { v = 1; }
            uint ch = (uint)Math.Round(v * 0xFFFF);
            try { waveOutSetVolume(_hwo, (ch << 16) | ch); } catch (Exception) { }
        }

        public void Dispose() { Close(); }

        // ---------------- 内部 ----------------

        /// <summary>
        /// 设备已播放的采样数。
        /// 必须先把 MMTIME.wType 设成 TIME_SAMPLES —— 否则设备会按自己的默认格式返回
        /// （实测返回的是字节数），把字节当采样用会让播放头走得快一倍。
        /// </summary>
        private static long PlayedSamples(IntPtr hwo)
        {
            if (hwo == IntPtr.Zero) { return 0; }
            try
            {
                MMTIME t = new MMTIME();
                t.wType = TIME_SAMPLES;
                if (waveOutGetPosition(hwo, ref t, Marshal.SizeOf(typeof(MMTIME))) != 0) { return 0; }
                if (t.wType == TIME_BYTES) { return (long)t.val / (2 * Channels); }      // 16bit 立体声：4 字节/帧
                if (t.wType == TIME_MS) { return (long)(t.val * (Rate / 1000.0)); }       // 毫秒兜底
                return t.val;
            }
            catch (Exception) { return 0; }
        }

        /// <summary>
        /// 某块缓冲是否已播完、可以复用。
        /// 主判据是 waveOutGetPosition 的推进（按该块**实际样本数**判断，末块常不足一整块）；
        /// 该 API 在个别驱动上会恒返回 0，因此再用 WAVEHDR 的 WHDR_DONE 兜底。
        /// </summary>
        private static bool BufferFree(IntPtr hwo, IntPtr hdr, long startSample, int samples)
        {
            if (startSample < 0) { return true; }                 // 从未用过
            WAVEHDR h = (WAVEHDR)Marshal.PtrToStructure(hdr, typeof(WAVEHDR));
            if ((h.dwFlags & WHDR_DONE) != 0) { return true; }    // 驱动已交回
            int n = samples > 0 ? samples : ChunkSamples;
            return PlayedSamples(hwo) >= startSample + n;
        }

        private void StopInternal()
        {
            _stop = true;
            _generation++;              // 让仍在运行的喂数线程立刻失效
            _state = (int)PlayState.Stopped;
            _pausedPosMs = 0;
            _pendingSeekMs = -1;
            _rangeEndMs = -1;
            _meterL = 0;
            _meterR = 0;
            StopRangeTimer();

            // 先杀 ffmpeg：它一停，阻塞在读取上的喂数线程就会立刻返回
            if (_proc != null)
            {
                try { if (!_proc.HasExited) { _proc.Kill(); } } catch (Exception) { }
            }

            Thread f = _feeder;
            _feeder = null;
            bool exited = true;
            if (f != null)
            {
                try { exited = f.Join(JoinTimeoutMs); } catch (Exception) { }
            }

            if (exited)
            {
                if (_hwo != IntPtr.Zero)
                {
                    try { waveOutReset(_hwo); } catch (Exception) { }
                    if (_hdrs != null)
                    {
                        for (int i = 0; i < ChunkCount; i++)
                        {
                            if (_hdrs[i] != IntPtr.Zero)
                            {
                                try { waveOutUnprepareHeader(_hwo, _hdrs[i], _hdrSize); } catch (Exception) { }
                            }
                        }
                    }
                    try { waveOutClose(_hwo); } catch (Exception) { }
                    _hwo = IntPtr.Zero;
                }
                FreeBuffers();
            }
            else
            {
                // 喂数线程没能在超时内退出（例如驱动卡在 waveOutWrite 上）：
                // 绝不能释放它仍可能访问的非托管缓冲，宁可弃置这一组缓冲。
                _hwo = IntPtr.Zero;
                _bufs = null;
                _hdrs = null;
            }

            if (_proc != null)
            {
                try { _proc.Dispose(); } catch (Exception) { }
                _proc = null;
            }
            _eof = false;
            _failed = false;
            Interlocked.Exchange(ref _written, 0);
        }

        private void FreeBuffers()
        {
            if (_bufs != null)
            {
                for (int i = 0; i < ChunkCount; i++)
                {
                    if (_bufs[i] != IntPtr.Zero) { Marshal.FreeHGlobal(_bufs[i]); _bufs[i] = IntPtr.Zero; }
                }
                _bufs = null;
            }
            if (_hdrs != null)
            {
                for (int i = 0; i < ChunkCount; i++)
                {
                    if (_hdrs[i] != IntPtr.Zero) { Marshal.FreeHGlobal(_hdrs[i]); _hdrs[i] = IntPtr.Zero; }
                }
                _hdrs = null;
            }
        }

        private void Start(double fromMs, double toMs)
        {
            if (_path == null) { return; }
            StopInternal();
            _stop = false;
            _eof = false;
            _failed = false;
            Interlocked.Exchange(ref _written, 0);
            double start = Math.Max(0, fromMs);
            if (_lengthMs > 0 && start > _lengthMs) { start = _lengthMs; }
            _startMs = start;
            _pausedPosMs = 0;
            _pendingSeekMs = -1;
            _rangeEndMs = -1;
            _lastError = "";

            WAVEFORMATEX fmt = new WAVEFORMATEX();
            fmt.wFormatTag = 1;                       // WAVE_FORMAT_PCM
            fmt.nChannels = Channels;
            fmt.nSamplesPerSec = (uint)Rate;
            fmt.wBitsPerSample = 16;
            fmt.nBlockAlign = (ushort)(fmt.nChannels * fmt.wBitsPerSample / 8);
            fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;

            IntPtr hwo;
            if (waveOutOpen(out hwo, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL) != 0)
            {
                _lastError = "无法打开音频输出设备（可能没有可用声卡，或被其它程序独占）。";
                _state = (int)PlayState.Stopped;
                return;
            }
            _hwo = hwo;

            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            IntPtr[] bufs = new IntPtr[ChunkCount];
            IntPtr[] hdrs = new IntPtr[ChunkCount];
            _hdrSize = hdrSize;
            _bufs = bufs;
            _hdrs = hdrs;

            Process proc = null;
            try
            {
                for (int i = 0; i < ChunkCount; i++)
                {
                    bufs[i] = Marshal.AllocHGlobal(ChunkBytes);
                    hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                    WAVEHDR h = new WAVEHDR();
                    h.lpData = bufs[i];
                    h.dwBufferLength = (uint)ChunkBytes;
                    Marshal.StructureToPtr(h, hdrs[i], false);
                    waveOutPrepareHeader(hwo, hdrs[i], hdrSize);
                }

                string args = "-hide_banner -loglevel error -nostdin -ss " +
                              (start / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
                if (toMs > 0)
                {
                    double durSec = (toMs - start) / 1000.0;
                    if (durSec < 0.05) { durSec = 0.05; }
                    args += " -t " + durSec.ToString("0.###", CultureInfo.InvariantCulture);
                }
                args += " -i " + CmdLine.Quote(_path) + " -vn";
                if (!string.IsNullOrEmpty(AudioFilter))
                {
                    args += " -af " + CmdLine.Quote(AudioFilter);
                }
                args += " -ar " + Rate + " -f s16le pipe:1";

                ProcessStartInfo psi = new ProcessStartInfo(Tools.FfmpegPath, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                proc = Process.Start(psi);
            }
            catch (Exception ex)
            {
                _lastError = "无法启动解码进程：" + ex.Message;
                if (proc != null)
                {
                    try { if (!proc.HasExited) { proc.Kill(); } } catch (Exception) { }
                    try { proc.Dispose(); } catch (Exception) { }
                }
                StopInternal();
                return;
            }

            if (toMs > 0)
            {
                _rangeEndMs = Math.Max(start + 50, toMs);
                StartRangeTimer();
            }

            StringBuilder errTail = new StringBuilder();
            try
            {
                proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) { return; }
                    lock (errTail)
                    {
                        if (errTail.Length < 2000) { errTail.AppendLine(e.Data); }
                    }
                };
                proc.BeginErrorReadLine();
            }
            catch (Exception) { }

            _proc = proc;
            _state = (int)PlayState.Playing;

            int gen = ++_generation;
            Thread t = new Thread(delegate() { FeedLoop(gen, hwo, bufs, hdrs, proc, errTail); });
            t.IsBackground = true;
            _feeder = t;
            t.Start();
        }

        /// <summary>
        /// 喂数线程：从 ffmpeg 的 stdout 读 PCM，填进三块循环缓冲交给 waveOut。
        /// 缓冲与设备句柄都由本线程自己持有（启动时捕获），配合 generation 代号，
        /// 避免与下一次播放争用同一组资源。
        /// </summary>
        private void FeedLoop(int gen, IntPtr hwo, IntPtr[] bufs, IntPtr[] hdrs, Process proc, StringBuilder errTail)
        {
            byte[] data = new byte[ChunkBytes];
            long[] bufStart = new long[ChunkCount];
            int[] bufSamples = new int[ChunkCount];
            for (int i = 0; i < ChunkCount; i++) { bufStart[i] = -1; }
            int next = 0;
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));

            Stream input;
            try { input = proc.StandardOutput.BaseStream; }
            catch (Exception) { _eof = true; return; }

            while (!_stop && gen == _generation)
            {
                int i = next;
                if (!BufferFree(hwo, hdrs[i], bufStart[i], bufSamples[i]))
                {
                    Thread.Sleep(5);
                    continue;
                }

                int got;
                try { got = input.Read(data, 0, data.Length); }
                catch (Exception) { break; }
                if (got <= 0) { break; }
                got -= got % (2 * Channels);
                if (got <= 0) { continue; }

                // 已经过期（新的播放开始了）就立刻收手，绝不碰不属于自己的缓冲
                if (_stop || gen != _generation) { break; }

                Marshal.Copy(data, 0, bufs[i], got);

                // 真正的左右声道电平：直接取这一块立体声 PCM 的逐声道峰值，供 VU 表使用
                int peakL = 0, peakR = 0;
                for (int o = 0; o + 3 < got; o += 4)
                {
                    short sl = (short)(data[o] | (data[o + 1] << 8));
                    short sr = (short)(data[o + 2] | (data[o + 3] << 8));
                    int al = sl < 0 ? -sl : sl;
                    int ar = sr < 0 ? -sr : sr;
                    if (al > peakL) { peakL = al; }
                    if (ar > peakR) { peakR = ar; }
                }
                _meterL = peakL;
                _meterR = peakR;

                WAVEHDR h = (WAVEHDR)Marshal.PtrToStructure(hdrs[i], typeof(WAVEHDR));
                h.dwBufferLength = (uint)got;
                // 只能清 WHDR_DONE：WHDR_PREPARED 是 waveOutPrepareHeader 设的，
                // 一起清掉会让 waveOutWrite 直接失败（缓冲永远播不出来）。
                h.dwFlags = h.dwFlags & ~WHDR_DONE;
                Marshal.StructureToPtr(h, hdrs[i], false);

                int samples = got / (2 * Channels);   // 帧数

                // waveOutWrite 可能因「驱动已按位置播完、但头尚未交回」而返回
                // WAVERR_STILLPLAYING(33)（暂停/继续/重新起播附近实测偶发）。
                // 此时该块实际已播过，稍等后重试同一块即可，不能当成致命错误。
                const int WAVERR_STILLPLAYING = 33;
                int wr = 0;
                for (int attempt = 0; ; attempt++)
                {
                    if (attempt > 0)
                    {
                        if (_stop || gen != _generation) { break; }
                        if (attempt > 100) { break; }
                        Thread.Sleep(5);
                        WAVEHDR hr = (WAVEHDR)Marshal.PtrToStructure(hdrs[i], typeof(WAVEHDR));
                        hr.dwBufferLength = (uint)got;
                        hr.dwFlags = hr.dwFlags & ~WHDR_DONE;
                        Marshal.StructureToPtr(hr, hdrs[i], false);
                    }
                    wr = waveOutWrite(hwo, hdrs[i], hdrSize);
                    if (wr == 0 || wr != WAVERR_STILLPLAYING) { break; }
                }
                if (wr != 0)
                {
                    if (gen == _generation && !_stop)
                    {
                        _lastError = "写入音频设备失败（waveOutWrite）。";
                        _failed = true;
                    }
                    break;
                }

                bufSamples[i] = samples;
                bufStart[i] = Interlocked.Read(ref _written);
                Interlocked.Add(ref _written, samples);
                next = (i + 1) % ChunkCount;
            }

            if (gen == _generation && !_stop && !_failed)
            {
                int code = -1;
                try
                {
                    if (proc.WaitForExit(1500)) { code = proc.ExitCode; }
                }
                catch (Exception) { }
                if (code > 0 && gen == _generation && !_stop)
                {
                    string tail = "";
                    lock (errTail) { tail = errTail.ToString().Trim(); }
                    if (tail.Length > 500) { tail = tail.Substring(tail.Length - 500); }
                    int nl = tail.IndexOf('\n');
                    if (nl > 0) { tail = tail.Substring(0, nl).Trim(); }
                    _lastError = "解码失败" + (tail.Length > 0 ? "：" + tail : "（ffmpeg 退出码 " + code + "）。");
                }
            }
            _eof = true;
        }

        private void StartRangeTimer()
        {
            if (_rangeTimer == null)
            {
                _rangeTimer = new System.Windows.Forms.Timer();
                _rangeTimer.Interval = 40;
                _rangeTimer.Tick += delegate(object s, EventArgs e) { OnRangeTick(); };
            }
            _rangeTimer.Start();
        }

        private void StopRangeTimer()
        {
            if (_rangeTimer != null) { _rangeTimer.Stop(); }
        }

        /// <summary>选区试听：播到选区终点自动停下，位置停在终点。</summary>
        private void OnRangeTick()
        {
            if (_rangeEndMs <= 0) { StopRangeTimer(); return; }
            if ((PlayState)_state != PlayState.Playing) { return; }
            if (PositionMs >= _rangeEndMs - 1)
            {
                double end = _rangeEndMs;
                StopInternal();
                _startMs = end;
                _rangeEndMs = -1;
                StopRangeTimer();
            }
        }
    }
}
