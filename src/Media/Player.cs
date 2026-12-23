using System;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  播放器门面：按格式挑引擎，失败自动换另一条路。
    //  · WAV  → MCI（waveaudio，最稳）
    //  · 其它 → waveOut + ffmpeg（能直接播 m4a / mp3 等**原文件**，无需先转 WAV）
    // ------------------------------------------------------------------
    internal sealed class Player : IDisposable
    {
        private readonly MciPlayer _mci = new MciPlayer();
        private readonly WaveOutPlayer _wave = new WaveOutPlayer();
        private IAudioPlayer _active;

        public bool IsOpen { get { return _active != null && _active.IsOpen; } }
        public bool IsPlaying { get { return _active != null && _active.IsPlaying; } }
        public bool IsPaused { get { return _active != null && _active.IsPaused; } }
        public double LengthMs { get { return _active == null ? 0 : _active.LengthMs; } }
        public double PositionMs { get { return _active == null ? 0 : _active.PositionMs; } }
        public double MeterLeft { get { return _active == null ? -1 : _active.MeterLeft; } }
        public double MeterRight { get { return _active == null ? -1 : _active.MeterRight; } }
        public string LastError { get { return _active == null ? "" : _active.LastError; } }

        public string Open(string path) { return Open(path, 0); }

        /// <summary>durationHint &gt; 0 时直接采用，省掉一次同步的 ffmpeg 时长探测。</summary>
        public string Open(string path, double durationHint)
        {
            Close();
            bool wav = path != null && path.ToLowerInvariant().EndsWith(".wav");
            // 效果预览时必须走 waveOut（MCI 无法套滤镜），WAV 也一样
            if (wav && string.IsNullOrEmpty(PreviewFilter))
            {
                string e = _mci.Open(path);
                if (e == null) { _active = _mci; ApplyVolume(); return null; }
            }
            _wave.AudioFilter = PreviewFilter;
            string err = _wave.Open(path, durationHint);
            if (err == null) { _active = _wave; ApplyVolume(); return null; }
            if (!wav)
            {
                string e2 = _mci.Open(path);
                if (e2 == null) { _active = _mci; ApplyVolume(); return null; }
            }
            return err;
        }

        /// <summary>
        /// 试听滤镜链（效果预览）：非空时强制走 waveOut 并在每次起播时套用。
        /// 只影响试听，不改变播放位置映射（滤镜不改变时长）。
        /// </summary>
        public string PreviewFilter
        {
            get { return _previewFilter; }
            set
            {
                string v = value;
                if (!string.IsNullOrEmpty(v) && v.Trim().Length == 0) { v = null; }
                _previewFilter = string.IsNullOrEmpty(v) ? null : v;
                _wave.AudioFilter = _previewFilter;
            }
        }
        private string _previewFilter;

        public void PlayFrom(double ms) { if (_active != null) { _active.PlayFrom(ms); } }
        public void PlayRange(double a, double b) { if (_active != null) { _active.PlayRange(a, b); } }
        public void Pause() { if (_active != null) { _active.Pause(); } }
        public void Resume() { if (_active != null) { _active.Resume(); } }
        public void Stop() { if (_active != null) { _active.Stop(); } }
        public void Seek(double ms) { if (_active != null) { _active.Seek(ms); } }

        private double _volume = 1.0;

        /// <summary>当前试听音量 0..1；未打开播放器时记住，打开后自动应用。</summary>
        public double Volume { get { return _volume; } }

        public void SetVolume(double volume)
        {
            double v = volume;
            if (double.IsNaN(v) || double.IsInfinity(v)) { v = 1; }
            if (v < 0) { v = 0; }
            if (v > 1) { v = 1; }
            _volume = v;
            if (_active != null) { _active.SetVolume(v); }
        }

        private void ApplyVolume()
        {
            if (_active != null) { _active.SetVolume(_volume); }
        }

        public void Close()
        {
            try { _mci.Close(); } catch (Exception) { }
            try { _wave.Close(); } catch (Exception) { }
            _active = null;
        }

        public void Dispose() { Close(); }
    }
}
