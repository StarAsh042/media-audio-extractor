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
            }
            else
            {
                double pos = _wave.Position * 1000.0;
                if (pos >= _player.LengthMs - 50) { pos = 0; }
                _player.PlayFrom(pos);
                // 打开音频设备失败时不再静默（例如没有声卡、设备被独占）
                string err = _player.LastError;
                if (!string.IsNullOrEmpty(err)) { _lblDownStatus.Text = "⚠ " + err; }
                _ticker.Start();
            }
            UpdateTransportUi();
        }

        private void OnStop(object sender, EventArgs e)
        {
            StopPlayback();
            _wave.Position = 0;
            _wave.Invalidate();
            UpdateTimeLabel();
        }

        private void OnAudition(object sender, EventArgs e)
        {
            if (!_player.IsOpen) { return; }
            _player.PlayRange(_wave.SelStart * 1000.0, _wave.SelEnd * 1000.0);
            string err = _player.LastError;
            if (!string.IsNullOrEmpty(err)) { _lblDownStatus.Text = "⚠ " + err; }
            _ticker.Start();
            UpdateTransportUi();
        }

        private void OnWaveSeek(object sender, EventArgs e)
        {
            if (!_player.IsOpen) { return; }
            _player.Seek(_wave.Position * 1000.0);
            UpdateTimeLabel();
        }

        private void StopPlayback()
        {
            _ticker.Stop();
            try { _player.Stop(); } catch (Exception) { }
            UpdateTransportUi();
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (!_player.IsOpen) { _ticker.Stop(); return; }
            if (!_player.IsPlaying)
            {
                _ticker.Stop();
                UpdateTransportUi();
                return;
            }
            _wave.Position = _player.PositionMs / 1000.0;
            if (_wave.Position > _wave.Duration) { _wave.Position = _wave.Duration; }
            _wave.Invalidate();
            UpdateTimeLabel();
        }

        private void UpdateTransportUi()
        {
            _btnPlay.Text = _player.IsPlaying ? "⏸ 暂停" : "▶ 播放";
        }

        private void UpdateTimeLabel()
        {
            _lblTime.Text = Fmt.Clock(_wave.Position) + " / " + Fmt.Clock(_wave.Duration);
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
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) { seconds = 0; }
            decimal v = (decimal)Math.Round(seconds, 1);
            if (v < nu.Minimum) { v = nu.Minimum; }
            if (v > nu.Maximum) { v = nu.Maximum; }
            nu.Value = v;
        }

        private void OnWaveSelection(object sender, EventArgs e)
        {
            _syncing = true;
            SetNumValue(_numStart, _wave.SelStart);
            SetNumValue(_numEnd, _wave.SelEnd);
            _syncing = false;
            UpdateSelectionLabels();
        }

        private void OnSelectionNumbers(object sender, EventArgs e)
        {
            if (_syncing || !_wave.HasAudio) { return; }
            double a = (double)_numStart.Value;
            double b = (double)_numEnd.Value;
            if (a > b) { b = a + 0.1; }
            double dur = _wave.Duration;
            if (b > dur) { b = dur; }
            if (a < 0) { a = 0; }
            if (a > b) { a = b; }
            _syncing = true;
            SetNumValue(_numStart, a);
            SetNumValue(_numEnd, b);
            _syncing = false;
            a = (double)_numStart.Value;
            b = (double)_numEnd.Value;
            _wave.SelStart = a;
            _wave.SelEnd = b;
            _wave.Invalidate();
            UpdateSelectionLabels();
        }

        private void OnMarkStart(object sender, EventArgs e)
        {
            if (!_wave.HasAudio) { return; }
            double p = _wave.Position;
            if (p > _wave.SelEnd - 0.05) { p = Math.Max(0, _wave.SelEnd - 0.05); }
            _wave.SelStart = p;
            _wave.Invalidate();
            OnWaveSelection(null, EventArgs.Empty);
        }

        private void OnMarkEnd(object sender, EventArgs e)
        {
            if (!_wave.HasAudio) { return; }
            double p = _wave.Position;
            if (p < _wave.SelStart + 0.05) { p = Math.Min(_wave.Duration, _wave.SelStart + 0.05); }
            _wave.SelEnd = p;
            _wave.Invalidate();
            OnWaveSelection(null, EventArgs.Empty);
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
            _wave.Peaks = PeakReader.ReadPeaksRange(_session.PreviewWav, a, b, buckets, out total);
            _wave.PeakStart = a;
            _wave.PeakEnd = b;
            _wave.Invalidate();
        }

        private void UpdateSelectionLabels()
        {
            double len = _wave.SelEnd - _wave.SelStart;
            if (len < 0) { len = 0; }
            _lblSelLen.Text = "选区时长：" + Fmt.Num(len) + " 秒";
            _lblExportStatus.Text = "选区 " + Fmt.Clock(_wave.SelStart) + " ~ " + Fmt.Clock(_wave.SelEnd) +
                                    "（" + Fmt.Num(len) + " 秒）" +
                                    (_session != null ? "    源：" + _session.Title : "");
            UpdateDefaultName();
        }

        private void UpdateDefaultName()
        {
            if (_nameDirty) { return; }
            if (_session == null) { return; }
            string suffix;
            if (_wave.SelStart <= 0.001 && Math.Abs(_wave.SelEnd - _wave.Duration) < 0.05)
            {
                suffix = "_完整音频";
            }
            else
            {
                suffix = "_" + Fmt.Num(Math.Round(_wave.SelStart, 1)) + "s-" + Fmt.Num(Math.Round(_wave.SelEnd, 1)) + "s";
            }
            _settingName = true;
            _txtName.Text = Naming.SanitizeName(_session.Title) + suffix;
            _settingName = false;
        }

        private bool _settingName;

        private void OnNameChanged(object sender, EventArgs e)
        {
            if (!_settingName) { _nameDirty = true; }
        }
    }
}
