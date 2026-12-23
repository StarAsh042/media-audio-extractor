using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MediaAudioExtractor
{
    internal sealed partial class MainForm
    {
        // ---------------- 播放控制 ----------------
        private void OnPlayPause(object sender, EventArgs e)
        {
            if (!_player.IsOpen) { return; }
            if (_player.IsPlaying)
            {
                _player.Pause();
                string err = _player.LastError;
                if (!string.IsNullOrEmpty(err))
                {
                    SetDownStatus("⚠ " + err);
                }
                else
                {
                    // 暂停瞬间把界面位置精确同步到播放器暂停位置
                    _vuPreviewUntil = 0;
                    _specMode = 2;   // 频谱停在暂停位置
                    SyncWaveToPlayerPosition();
                    _ticker.Stop();
                }
                UpdateTransportUi();
                return;
            }
            if (_player.IsPaused)
            {
                _player.Resume();
                string errResume = _player.LastError;
                if (!string.IsNullOrEmpty(errResume))
                {
                    SetDownStatus("⚠ " + errResume);
                }
                else if (_player.IsPlaying)
                {
                    _vuPreviewUntil = 0;
                    if (!_ticker.Enabled) { _ticker.Start(); }
                    UpdateVu();
                }
                UpdateTransportUi();
                return;
            }
            double pos = _wave.Position * 1000.0;
            if (pos >= _player.LengthMs - 50) { pos = 0; }
            if (pos < 0) { pos = 0; }
            ApplyPreviewFilter(false);
            _player.PlayFrom(pos);
            // 打开音频设备失败时不再静默（例如没有声卡、设备被独占）
            string err2 = _player.LastError;
            if (!string.IsNullOrEmpty(err2)) { SetDownStatus("⚠ " + err2); }
            if (_player.IsPlaying)
            {
                _vuPreviewUntil = 0;
                _ticker.Start();
                UpdateVu();
            }
            UpdateTransportUi();
        }

        private void OnStop(object sender, EventArgs e)
        {
            StopPlayback();
            _wave.Position = 0;
            _wave.Invalidate();
            UpdateTimeLabel();
            UpdateTransportUi();
        }

        private void OnAudition(object sender, EventArgs e)
        {
            if (!_player.IsOpen) { return; }
            double len = _wave.SelEnd - _wave.SelStart;
            if (!Limits.IsValidClipDuration(len))
            {
                SetDownStatus("选区太短（至少 0.05 秒），无法试听");
                return;
            }
            _wave.Position = _wave.SelStart;
            _wave.Invalidate();
            UpdateTimeLabel();
            ApplyPreviewFilter(true);
            _player.PlayRange(_wave.SelStart * 1000.0, _wave.SelEnd * 1000.0);
            string err = _player.LastError;
            if (!string.IsNullOrEmpty(err)) { SetDownStatus("⚠ " + err); }
            else if (_player.IsPlaying)
            {
                _vuPreviewUntil = 0;
                if (!_ticker.Enabled) { _ticker.Start(); }
                UpdateVu();
            }
            UpdateTransportUi();
        }

        private void OnWaveSeek(object sender, EventArgs e)
        {
            UpdateTimeLabel();
            _wave.Invalidate();
            if (!_player.IsPlaying) { VuPreviewAtPosition(); }
            if (!_player.IsOpen) { return; }
            _seekCommitCount++;
            _player.Seek(_wave.Position * 1000.0);
            string err = _player.LastError;
            if (!string.IsNullOrEmpty(err)) { SetDownStatus("⚠ " + err); }
            // 播放中提交 Seek 后继续播放（后端 Seek 会保持播放状态）
            if (_player.IsPlaying && !_ticker.Enabled) { _ticker.Start(); }
            UpdateTransportUi();
        }

        /// <summary>把波形播放头设置到指定秒数并提交一次 Seek（保持暂停/播放状态）。</summary>
        private void SeekTo(double seconds)
        {
            if (_session == null || !_wave.HasAudio) { return; }
            double dur = _wave.Duration;
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) { return; }
            if (seconds < 0) { seconds = 0; }
            if (seconds > dur) { seconds = dur; }
            seconds = Math.Round(seconds, 3, MidpointRounding.AwayFromZero);
            _wave.Position = seconds;
            OnWaveSeek(null, EventArgs.Empty);
        }

        /// <summary>把界面播放头同步为播放器当前位置。</summary>
        private void SyncWaveToPlayerPosition()
        {
            if (!_player.IsOpen) { return; }
            double sec = _player.PositionMs / 1000.0;
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) { sec = 0; }
            if (_wave.Duration > 0 && sec > _wave.Duration) { sec = _wave.Duration; }
            _wave.Position = sec;
            _wave.Invalidate();
            UpdateTimeLabel();
        }

        private void StopPlayback()
        {
            _ticker.Stop();
            _vuPreviewUntil = 0;
            _specMode = 0;   // 停止后 RESPONSE 回到整段平均频谱
            try { _player.Stop(); } catch (Exception) { }
            UpdateTransportUi();
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (!_player.IsOpen) { _ticker.Stop(); return; }
            if (!_player.IsPlaying)
            {
                _ticker.Stop();
                _vuPreviewUntil = 0;
                if (_specMode == 1) { _specMode = 2; }   // 自然播完后频谱停在末位置
                // 播放自然结束 / 选区试听到达终点 / 播放失败：同步最终位置并刷新一次
                SyncWaveToPlayerPosition();
                string err = _player.LastError;
                if (!string.IsNullOrEmpty(err)) { SetDownStatus("⚠ " + err); }
                UpdateTransportUi();
                return;
            }
            double sec = _player.PositionMs / 1000.0;
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) { sec = 0; }
            if (_wave.Duration > 0 && sec > _wave.Duration) { sec = _wave.Duration; }
            _wave.Position = sec;
            _wave.Invalidate();
            UpdateTimeLabel();
        }

        private void UpdateTransportUi()
        {
            string want;
            if (!_player.IsOpen) { want = "▶ 播放"; }
            else if (_player.IsPlaying) { want = "⏸ 暂停"; }
            else if (_player.IsPaused) { want = "▶ 继续"; }
            else { want = "▶ 播放"; }
            if (_playLabel != want) { _playLabel = want; if (_canvas != null) { _canvas.Invalidate(); } }
        }

        private void UpdateTimeLabel()
        {
            SetTimeText(Fmt.Clock(_wave.Position) + " / " + Fmt.Clock(_wave.Duration));
            UpdateVu();
        }

        // ---------------- 选区 ----------------

        /// <summary>
        /// 安全地给 NumericUpDown 赋值。
        /// NumericUpDown.Value 越界会抛 ArgumentOutOfRangeException（**不会**自动钳位到边界），
        /// 而 Maximum 是未取整的真实时长、赋值前又做了 Math.Round(...,1) 取整，
        /// 两者相差一个进位就会让「把选区拖到音频末尾」直接崩溃（如时长 1865.97 秒 → 取整得 1866.0）。
        /// 故所有赋值统一走这里，先取整再钳位到 [Minimum, Maximum]。
        /// </summary>
        internal static void SetNumValue(NumericUpDown nu, double seconds)
        {
            double r = Fmt.Tenths(seconds);   // NaN/Infinity → 0；统一 0.1 秒四舍五入
            decimal v;
            if (r <= (double)nu.Minimum) { v = nu.Minimum; }
            else if (r >= (double)nu.Maximum) { v = nu.Maximum; }
            else { v = (decimal)r; }
            nu.Value = v;
        }

        private void OnWaveSelection(object sender, EventArgs e)
        {
            _syncing = true;
            SetNumValue(_numStart, _wave.SelStart);
            SetNumValue(_numEnd, _wave.SelEnd);
            _syncing = false;
            UpdateSelectionLabels();
            UpdateFxPreview();
        }

        private void OnSelectionNumbers(object sender, EventArgs e)
        {
            if (_syncing || !_wave.HasAudio) { return; }
            double dur = Math.Max(0, _wave.Duration);
            double maxVal = Math.Min(dur, (double)_numStart.Maximum);
            if (maxVal < 0) { maxVal = 0; }
            double a = (double)_numStart.Value;
            double b = (double)_numEnd.Value;
            if (double.IsNaN(a) || double.IsInfinity(a)) { a = 0; }
            if (double.IsNaN(b) || double.IsInfinity(b)) { b = 0; }
            a = Fmt.Tenths(a);
            b = Fmt.Tenths(b);
            if (a < 0) { a = 0; }
            if (b < 0) { b = 0; }
            if (a > maxVal) { a = maxVal; }
            if (b > maxVal) { b = maxVal; }

            if (a > b)
            {
                if (a >= maxVal - 0.0001) { b = maxVal; a = Math.Max(0, Fmt.Tenths(maxVal - 0.1)); }
                else { b = Math.Min(maxVal, Fmt.Tenths(a + 0.1)); }
            }
            if (b - a < Limits.MinClipSeconds && maxVal >= Limits.MinClipSeconds)
            {
                if (a + 0.1 <= maxVal + 0.0001) { b = Math.Min(maxVal, Fmt.Tenths(a + 0.1)); }
                else { a = Math.Max(0, Fmt.Tenths(b - 0.1)); }
            }

            _syncing = true;
            SetNumValue(_numStart, a);
            SetNumValue(_numEnd, b);
            _syncing = false;
            // 数值框按一位小数取整后再钳位一次，保证选区永远落在 [0, 时长] 内且不越界/不倒置
            a = Math.Min(maxVal, (double)_numStart.Value);
            b = Math.Min(maxVal, (double)_numEnd.Value);
            if (b < a) { b = a; }
            if (b <= 0) { a = 0; b = 0; }
            _wave.SelStart = a;
            _wave.SelEnd = b;
            _wave.Invalidate();
            UpdateSelectionLabels();
        }

        private void OnMarkStart(object sender, EventArgs e)
        {
            MarkStartAtPosition();
        }

        private void OnMarkEnd(object sender, EventArgs e)
        {
            MarkEndAtPosition();
        }

        private bool MarkStartAtPosition()
        {
            if (!_wave.HasAudio) { return false; }
            double dur = _wave.Duration;
            double min = Limits.MinClipSeconds;
            double p = _wave.Position;
            if (p < 0) { p = 0; }
            if (p > dur) { p = dur; }
            if (dur >= min && p > dur - min) { p = dur - min; }
            _wave.SelStart = p;
            if (_wave.SelEnd < p + min) { _wave.SelEnd = Math.Min(dur, p + min); }
            if (_wave.SelEnd < _wave.SelStart) { _wave.SelEnd = _wave.SelStart; }
            _wave.Invalidate();
            OnWaveSelection(null, EventArgs.Empty);
            return true;
        }

        private bool MarkEndAtPosition()
        {
            if (!_wave.HasAudio) { return false; }
            double dur = _wave.Duration;
            double min = Limits.MinClipSeconds;
            double p = _wave.Position;
            if (p < 0) { p = 0; }
            if (p > dur) { p = dur; }
            if (dur >= min && p < min) { p = min; }
            _wave.SelEnd = p;
            if (_wave.SelStart > p - min) { _wave.SelStart = Math.Max(0, p - min); }
            if (_wave.SelEnd < _wave.SelStart) { _wave.SelEnd = _wave.SelStart; }
            _wave.Invalidate();
            OnWaveSelection(null, EventArgs.Empty);
            return true;
        }

        private void OnSelectAll(object sender, EventArgs e)
        {
            if (!_wave.HasAudio) { return; }
            _wave.SelStart = 0;
            _wave.SelEnd = _wave.Duration;
            _wave.Invalidate();
            OnWaveSelection(null, EventArgs.Empty);
        }

        private void OnGoStart(object sender, EventArgs e)
        {
            StopPlayback();
            _wave.Position = 0;
            if (_player.IsOpen) { _player.Seek(0); }
            _wave.Invalidate();
            UpdateTimeLabel();
        }

        // ---------------- 缩放 / 平移 ----------------
        private void OnZoomIn(object sender, EventArgs e)
        {
            _wave.ZoomAt(1.6, (_wave.ViewStart + _wave.ViewEnd) / 2.0);
        }

        private void OnZoomOut(object sender, EventArgs e)
        {
            _wave.ZoomAt(1.0 / 1.6, (_wave.ViewStart + _wave.ViewEnd) / 2.0);
        }

        private void OnFitAll(object sender, EventArgs e)
        {
            _wave.FitAll();
        }

        private void OnFitSelection(object sender, EventArgs e)
        {
            _wave.FitSelection();
        }

        /// <summary>当前包络是否覆盖可视区间。</summary>
        private bool PeaksCoverView(double dur)
        {
            return _wave.PeakStart <= _wave.ViewStart + 0.001 &&
                   _wave.PeakEnd >= _wave.ViewEnd - 0.001;
        }

        /// <summary>退回整段包络（常驻内存，无需读盘）。</summary>
        private void UseFullPeaks(double dur)
        {
            _wave.Peaks = _fullPeaks;
            _wave.PeakStart = 0;
            _wave.PeakEnd = dur;
            UpdateFxPreview();
        }

        /// <summary>当前用的是否为整段包络。</summary>
        private bool IsFullPeaks(double dur)
        {
            return _wave.PeakStart <= 0.001 && _wave.PeakEnd >= dur - 0.001;
        }

        /// <summary>
        /// 视图变化后按可视区间重算高分辨率波形包络。
        ///
        /// ⚠ 平移时本方法会被**每个鼠标移动事件**调用，因此绝不能在这里无脑读盘：
        /// 跨度几十秒时一次重算要几十毫秒（实测 75 秒跨度约 94 ms/步），会直接拖垮拖动手感。
        /// 处理策略见下面四步。
        /// </summary>
        private void OnWaveViewChanged(object sender, EventArgs e)
        {
            if (_session == null || _fullPeaks == null) { return; }
            double dur = _session.Duration <= 0 ? 1 : _session.Duration;

            // 1) 交互进行中（右键平移 / 拖动操作杆）：一律不读盘。
            //    现有包络是按「绝对时间」映射到像素的，位置依然正确，只是分辨率可能偏低；
            //    若它已覆盖不到可视区间，就退回常驻内存的整段包络。
            if (_wave.IsInteracting)
            {
                if (!PeaksCoverView(dur)) { UseFullPeaks(dur); }
                _wave.Invalidate();
                return;
            }

            double span = _wave.ViewEnd - _wave.ViewStart;

            // 2) 整段（或跨度过大）：直接用常驻的整段包络，同样无需读盘
            if ((_wave.ViewStart <= 0.001 && _wave.ViewEnd >= dur - 0.001) || span > 120)
            {
                UseFullPeaks(dur);
                _wave.Invalidate();
                return;
            }

            // 3) 已缓存的区间包络既覆盖当前视图、分辨率也够用 → 命中缓存，不重算。
            //    只看「覆盖」是不够的：缩放进来的视图虽然落在缓存区间内，但可用的桶数
            //    会随之变少，必须同时校验「可视区间内至少有约一桶一像素」。
            if (!IsFullPeaks(dur) && PeaksCoverView(dur))
            {
                double cachedSpan = Math.Max(0.001, _wave.PeakEnd - _wave.PeakStart);
                int have = _wave.Peaks == null ? 0 : _wave.Peaks.Length;
                int need = Math.Max(400, _wave.ClientSize.Width);
                double usable = have * (span / cachedSpan);
                if (usable >= need * 0.9)
                {
                    _wave.Invalidate();
                    return;
                }
            }

            // 4) 重算：前后各留 50% 余量，使小幅平移 / 缩放能命中缓存（第 3 步）
            double margin = span * 0.5;
            double a = Math.Max(0, _wave.ViewStart - margin);
            double b = Math.Min(dur, _wave.ViewEnd + margin);
            int width = Math.Max(400, _wave.ClientSize.Width);
            int buckets = (int)Math.Round(width * ((b - a) / Math.Max(0.001, span)));
            if (buckets < 400) { buckets = 400; }
            if (buckets > 12000) { buckets = 12000; }
            double total;
            _peakReloadCount++;
            bool ok;
            float[] loaded = PeakReader.ReadPeaksRange(_session.PreviewWav, a, b, buckets, out total, out ok);
            if (ok && loaded != null && loaded.Length > 0)
            {
                _wave.Peaks = loaded;
                _wave.PeakStart = a;
                _wave.PeakEnd = b;
                UpdateFxPreview();
            }
            else
            {
                // 读盘失败（文件缺失/损坏/被占用）时保留整段包络，不能用全 0 数组覆盖导致波形消失
                if (_fullPeaks != null && _fullPeaks.Length > 0) { UseFullPeaks(dur); }
            }
            _wave.Invalidate();
        }

        private void UpdateSelectionLabels()
        {
            double len = _wave.SelEnd - _wave.SelStart;
            if (len < 0) { len = 0; }
            SetSelLenText("选区时长：" + Fmt.One(len) + " 秒");
            StringBuilder sb = new StringBuilder();
            sb.Append("选区 ").Append(Fmt.Clock(_wave.SelStart)).Append(" ~ ").Append(Fmt.Clock(_wave.SelEnd))
              .Append("（").Append(Fmt.One(len)).Append(" 秒）");
            if (_session != null) { sb.Append("    源：").Append(_session.Title); }
            ExportOptions opts = ReadExportOptions();
            sb.Append("    滤镜：").Append(opts.DescribeFilters());
            if (string.Equals(opts.Format, "m4a", StringComparison.OrdinalIgnoreCase))
            {
                if (opts.HasFilters)
                {
                    sb.Append("（启用滤镜：m4a 强制重编码 AAC）");
                }
                else if (_session != null && FfmpegArgs.IsM4aCompatibleSource(_session.SourcePath))
                {
                    sb.Append("（m4a 直通）");
                }
                else
                {
                    sb.Append("（m4a 重编码 AAC）");
                }
            }
            SetExportStatus(sb.ToString());
            UpdateDefaultName();
        }

        private void UpdateDefaultName()
        {
            if (_nameDirty) { return; }
            if (_session == null) { return; }
            bool full = _wave.SelStart <= 0.001 && _wave.SelEnd >= _wave.Duration - 0.05;
            string suffix = full
                ? Naming.BuildSuffix(0, 0)
                : Naming.BuildSuffix(_wave.SelStart, Math.Max(0, _wave.SelEnd - _wave.SelStart));
            // 通过 ExportFileName 统一截断「标题 + 后缀 + 扩展名」总长；预留最长扩展名 .flac
            string withExt = Naming.ExportFileName(_session.Title, suffix, ".flac", Naming.MaxFileNameLength, "audio");
            _settingName = true;
            _txtName.Text = Naming.StripExtension(withExt, ".flac");
            _settingName = false;
        }

        private bool _settingName;

        private void OnNameChanged(object sender, EventArgs e)
        {
            if (!_settingName) { _nameDirty = true; }
        }
    }
}
