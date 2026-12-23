using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  播放器：winmm MCI（waveaudio），支持定位 / 区间播放 / 暂停续播
    // ------------------------------------------------------------------
    internal sealed class MciPlayer : IDisposable, IAudioPlayer
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int mciSendString(string command, StringBuilder ret, int retLen, IntPtr hwnd);

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool mciGetErrorString(int err, StringBuilder buf, int len);

        private const string Alias = "maepreview";
        private bool _open;
        private bool _paused;
        private double _pendingSeekMs = -1;
        private string _lastError = "";

        public bool IsOpen { get { return _open; } }
        public bool IsPaused { get { return _open && _paused; } }
        public double LengthMs { get; private set; }
        /// <summary>最近一次 open/play/pause/resume/seek 的失败原因（成功时为空串）。</summary>
        public string LastError { get { return _lastError; } }

        private static int Raw(string cmd, out string ret)
        {
            StringBuilder sb = new StringBuilder(256);
            int r = mciSendString(cmd, sb, sb.Capacity, IntPtr.Zero);
            ret = sb.ToString();
            return r;
        }

        private static string ErrorText(int code)
        {
            StringBuilder sb = new StringBuilder(256);
            mciGetErrorString(code, sb, sb.Capacity);
            string s = sb.ToString();
            return s.Length > 0 ? s : ("MCI 错误 " + code);
        }

        /// <summary>打开 WAV；成功返回 null，失败返回错误说明。</summary>
        public string Open(string wavPath)
        {
            Close();
            _lastError = "";
            string ret;
            int r = Raw("open \"" + wavPath + "\" type waveaudio alias " + Alias, out ret);
            if (r != 0)
            {
                _lastError = ErrorText(r);
                return _lastError;
            }
            _open = true;
            Raw("set " + Alias + " time format milliseconds", out ret);
            double len = 0;
            if (Raw("status " + Alias + " length", out ret) == 0)
            {
                double.TryParse(ret.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out len);
            }
            LengthMs = len;
            return null;
        }

        public double PositionMs
        {
            get
            {
                if (!_open) { return 0; }
                string ret;
                double v = 0;
                if (Raw("status " + Alias + " position", out ret) == 0)
                {
                    double.TryParse(ret.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
                }
                return v;
            }
        }

        // MCI 不提供逐声道电平：返回 -1，界面回退到波形包络估算
        public double MeterLeft { get { return -1; } }
        public double MeterRight { get { return -1; } }

        public bool IsPlaying
        {
            get
            {
                if (!_open) { return false; }
                string ret;
                if (Raw("status " + Alias + " mode", out ret) != 0) { return false; }
                return ret.Trim() == "playing";
            }
        }

        public void PlayFrom(double ms)
        {
            if (!_open) { return; }
            int m = (int)Math.Max(0, ms);
            string ret;
            Raw("stop " + Alias, out ret);
            Raw("seek " + Alias + " to " + m, out ret);
            int r = Raw("play " + Alias + " from " + m, out ret);
            if (r != 0) { _lastError = ErrorText(r); return; }
            _paused = false;
            _pendingSeekMs = -1;
            _lastError = "";
        }

        public void PlayRange(double fromMs, double toMs)
        {
            if (!_open) { return; }
            int a = (int)Math.Max(0, fromMs);
            int b = (int)Math.Max(a + 50, toMs);
            string ret;
            Raw("stop " + Alias, out ret);
            Raw("seek " + Alias + " to " + a, out ret);
            int r = Raw("play " + Alias + " from " + a + " to " + b, out ret);
            if (r != 0) { _lastError = ErrorText(r); return; }
            _paused = false;
            _pendingSeekMs = -1;
            _lastError = "";
        }

        public void Pause()
        {
            if (!_open || _paused || !IsPlaying) { return; }
            string ret;
            int r = Raw("pause " + Alias, out ret);
            if (r != 0) { _lastError = ErrorText(r); return; }
            _paused = true;
            _lastError = "";
        }

        /// <summary>
        /// 从暂停状态继续。暂停期间若调用过 Seek，则从新位置重新 play，
        /// 否则先尝试 MCI 的 resume，失败时回退到按当前位置重新 play。
        /// </summary>
        public void Resume()
        {
            if (!_open || !_paused) { return; }
            string ret;
            if (_pendingSeekMs >= 0)
            {
                int m = (int)_pendingSeekMs;
                _pendingSeekMs = -1;
                Raw("stop " + Alias, out ret);
                int r = Raw("play " + Alias + " from " + m, out ret);
                if (r != 0) { _lastError = ErrorText(r); return; }
                _paused = false;
                _lastError = "";
                return;
            }
            int rr = Raw("resume " + Alias, out ret);
            if (rr != 0)
            {
                int m = (int)Math.Max(0, PositionMs);
                Raw("stop " + Alias, out ret);
                int r2 = Raw("play " + Alias + " from " + m, out ret);
                if (r2 != 0) { _lastError = ErrorText(r2); return; }
            }
            _paused = false;
            _lastError = "";
        }

        public void Stop()
        {
            if (!_open) { return; }
            string ret;
            Raw("stop " + Alias, out ret);
            Raw("seek " + Alias + " to 0", out ret);
            _paused = false;
            _pendingSeekMs = -1;
            _lastError = "";
        }

        public void Seek(double ms)
        {
            if (!_open) { return; }
            int m = (int)Math.Max(0, ms);
            string ret;
            if (_paused)
            {
                // 暂停时保持暂停：优先原地 seek，同时记下挂起位置，
                // Resume 时直接从该位置重新 play，兼容个别驱动 paused 下 seek 不生效的情况。
                int r = Raw("seek " + Alias + " to " + m, out ret);
                if (r != 0) { _lastError = ErrorText(r); return; }
                _pendingSeekMs = m;
                _lastError = "";
                return;
            }
            bool wasPlaying = IsPlaying;
            if (wasPlaying)
            {
                Raw("stop " + Alias, out ret);
                int r = Raw("play " + Alias + " from " + m, out ret);
                if (r != 0) { _lastError = ErrorText(r); return; }
            }
            else
            {
                int r = Raw("seek " + Alias + " to " + m, out ret);
                if (r != 0) { _lastError = ErrorText(r); return; }
            }
            _lastError = "";
        }

        public void Close()
        {
            if (!_open) { return; }
            string ret;
            Raw("stop " + Alias, out ret);
            Raw("close " + Alias, out ret);
            _open = false;
            _paused = false;
            _pendingSeekMs = -1;
        }

        /// <summary>音量 0..1；MCI 的 setaudio volume 取值 0..1000。</summary>
        public void SetVolume(double volume)
        {
            if (!_open) { return; }
            double v = volume;
            if (double.IsNaN(v) || double.IsInfinity(v)) { v = 1; }
            if (v < 0) { v = 0; }
            if (v > 1) { v = 1; }
            string ret;
            Raw("setaudio " + Alias + " volume to " +
                ((int)Math.Round(v * 1000)).ToString(CultureInfo.InvariantCulture), out ret);
        }

        public void Dispose() { Close(); }
    }
}
