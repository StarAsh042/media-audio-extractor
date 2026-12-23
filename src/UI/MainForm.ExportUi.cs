using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    internal sealed partial class MainForm
    {
        // ---------------- 第 3 步：导出参数联动 ----------------
        private AudioFormat SelectedFormat()
        {
            int idx = _cmbFormat == null ? 0 : _cmbFormat.SelectedIndex;
            if (idx < 0 || idx >= AudioFormats.All.Length) { idx = 0; }
            return AudioFormats.All[idx];
        }

        private void PopulateBitrateChoices(int preferredKbps)
        {
            AudioFormat f = SelectedFormat();
            _bitrateChoices = f.HasBitrate ? f.Bitrates : new int[0];
            _cmbBitrate.BeginUpdate();
            try
            {
                _cmbBitrate.Items.Clear();
                if (!f.HasBitrate)
                {
                    _cmbBitrate.Items.Add("无损");
                    _cmbBitrate.SelectedIndex = 0;
                }
                else
                {
                    int sel = 0;
                    for (int i = 0; i < f.Bitrates.Length; i++)
                    {
                        _cmbBitrate.Items.Add(f.Bitrates[i] + " kbps");
                        if (preferredKbps > 0 && f.Bitrates[i] == preferredKbps) { sel = i; }
                        else if (preferredKbps <= 0 && f.Bitrates[i] == f.DefaultBitrate) { sel = i; }
                    }
                    _cmbBitrate.SelectedIndex = sel;
                }
            }
            finally
            {
                _cmbBitrate.EndUpdate();
            }
        }

        private int SelectedBitrateKbps()
        {
            int idx = _cmbBitrate == null ? -1 : _cmbBitrate.SelectedIndex;
            if (_bitrateChoices == null || idx < 0 || idx >= _bitrateChoices.Length) { return 0; }
            return _bitrateChoices[idx];
        }

        private ExportOptions ReadExportOptions()
        {
            ExportOptions o = new ExportOptions();
            AudioFormat f = SelectedFormat();
            o.Format = f.Id;
            o.BitrateKbps = f.HasBitrate ? SelectedBitrateKbps() : 0;
            o.FadeInSec = (double)_numFadeIn.Value;
            o.FadeOutSec = (double)_numFadeOut.Value;
            o.GainDb = (double)_numGain.Value;
            o.LowCut = _chkLowCut.Checked;
            o.Loudnorm = _chkLoudnorm.Checked;
            return o;
        }

        private void OnFormatChanged(object sender, EventArgs e)
        {
            if (_cmbFormat.SelectedIndex < 0) { return; }
            PopulateBitrateChoices(0);
            SyncFormatKeys();
            if (_session != null) { UpdateSelectionLabels(); }
            RefreshUiState();
        }

        private void OnExportOptionChanged(object sender, EventArgs e)
        {
            if (_session != null) { UpdateSelectionLabels(); }
            ApplyPreviewFilter(false);
            UpdateFxPreview();
        }

        // ---------------- 效果预览（波形叠加 + 试听滤镜） ----------------

        /// <summary>效果预览开关：波形叠加处理后包络，并让试听套用同一滤镜链。</summary>
        private void ToggleFxPreview()
        {
            _fxPreview = !_fxPreview;
            bool wasOpen = _player != null && _player.IsOpen;
            if (_player != null && (_player.IsPlaying || _player.IsPaused)) { StopPlayback(); }
            ApplyPreviewFilter(false);
            if (wasOpen && _session != null)
            {
                string err = _player.Open(_session.PlaybackPath, _session.Duration);
                _playerReady = err == null;
                if (err != null) { SetDownStatus("⚠ 试听不可用：" + err); }
                RefreshUiState();
            }
            UpdateFxPreview();
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        /// <summary>
        /// 把当前滤镜链同步给试听播放器。range = true 时按选区时长补上淡入淡出
        /// （试听选区与导出完全一致）；普通播放只预览低切 / 增益 / 响度。
        /// </summary>
        private void ApplyPreviewFilter(bool range)
        {
            if (_player == null) { return; }
            if (!_fxPreview) { _player.PreviewFilter = null; return; }
            ExportOptions o = ReadExportOptions();
            double clip = range && _wave.SelEnd > _wave.SelStart ? _wave.SelEnd - _wave.SelStart : 0;
            _player.PreviewFilter = FfmpegArgs.BuildFilterChain(o, clip);
        }

        /// <summary>
        /// 按当前滤镜把包络缩放（增益 / 响度）并叠上选区内的淡入淡出，
        /// 交给波形控件与原始包络叠加显示。响度标准化为估计电平（预览用）。
        /// </summary>
        private void UpdateFxPreview()
        {
            if (_wave == null) { return; }
            float[] src = _wave.Peaks;
            if (!_fxPreview || src == null || src.Length == 0 || _wave.Duration <= 0)
            {
                _wave.FxPreview = false;
                _wave.FxPeaks = null;
                _wave.Invalidate();
                return;
            }
            double ps = _wave.PeakStart, pe = _wave.PeakEnd;
            if (pe <= ps) { pe = ps + 1; }
            float[] fx = new float[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                double t = ps + (i + 0.5) / src.Length * (pe - ps);
                double v = src[i] * FxEnvelopeAt(t);
                if (v < 0) { v = 0; }
                if (v > 1) { v = 1; }
                fx[i] = (float)v;
            }
            _wave.FxPeaks = fx;
            _wave.FxPreview = true;
            _wave.Invalidate();
        }

        /// <summary>
        /// 效果预览在时刻 t 的整体电平系数：增益 × 响度（估计）× 选区内淡入淡出。
        /// 波形叠加、表针定位预览共用，保证「看到的」与「听到的」一致。
        /// </summary>
        private double FxEnvelopeAt(double t)
        {
            if (!_fxPreview) { return 1.0; }
            ExportOptions o = ReadExportOptions();
            double v = Math.Pow(10.0, o.GainDb / 20.0) * LoudnormPreviewGain(o);
            double a = _wave.SelStart, b = _wave.SelEnd;
            if (b > a)
            {
                if (o.FadeInSec > 1e-9 && t >= a && t < a + o.FadeInSec)
                {
                    v *= Math.Min(1.0, (t - a) / o.FadeInSec);
                }
                if (o.FadeOutSec > 1e-9 && t > b - o.FadeOutSec && t <= b)
                {
                    v *= Math.Min(1.0, (b - t) / o.FadeOutSec);
                }
            }
            return v;
        }

        /// <summary>
        /// RESPONSE 频谱的逐段权重：低切按二阶巴特沃斯高通幅频响应衰减低频段，
        /// 增益 / 响度为整体电平（频谱图按最大值归一化，只影响形状的部分才看得出来）。
        /// 效果预览关闭时返回 null。
        /// </summary>
        private float[] FxSpectrumWeights()
        {
            if (!_fxPreview) { return null; }
            ExportOptions o = ReadExportOptions();
            int n = SpectrumTap.Bands;
            float[] w = new float[n];
            for (int i = 0; i < n; i++)
            {
                double f = 20.0 * Math.Pow(1000.0, (i + 0.5) / n);
                double hp = 1.0;
                if (o.LowCut)
                {
                    double x = f / ExportOptions.LowCutHz;
                    hp = (x * x) / Math.Sqrt(1.0 + x * x * x * x);
                }
                w[i] = (float)hp;
            }
            return w;
        }

        /// <summary>
        /// 响度标准化的预览增益：由选区（无选区则整段）包络估计 RMS，
        /// 折算到 -16 LUFS 附近的静态增益并限幅 ±18 dB。
        /// 真实导出是单遍动态 loudnorm，预览只求「量级接近」。
        /// </summary>
        private double LoudnormPreviewGain(ExportOptions o)
        {
            if (!o.Loudnorm || _wave == null) { return 1.0; }
            float[] pk = _wave.Peaks;
            if (pk == null || pk.Length == 0) { return 1.0; }
            double ps = _wave.PeakStart, pe = _wave.PeakEnd;
            if (pe <= ps) { pe = ps + 1; }
            double a = Math.Min(_wave.SelStart, _wave.SelEnd);
            double b = Math.Max(_wave.SelStart, _wave.SelEnd);
            if (b - a < 0.05) { a = ps; b = pe; }
            if (a < ps) { a = ps; }
            if (b > pe) { b = pe; }
            double sum = 0;
            int cnt = 0;
            for (int i = 0; i < pk.Length; i++)
            {
                double t = ps + (i + 0.5) / pk.Length * (pe - ps);
                if (t < a || t > b) { continue; }
                double v = pk[i];
                sum += v * v;
                cnt++;
            }
            if (cnt == 0) { return 1.0; }
            // 峰值包络 → 近似 RMS（音乐典型波峰因数约 10 dB），再当作 LUFS 估计
            double rms = Math.Max(Math.Sqrt(sum / cnt) * 0.32, 1e-4);
            double lufs = 20.0 * Math.Log10(rms) - 0.5;
            double gainDb = -16.0 - lufs;
            if (gainDb < -18.0) { gainDb = -18.0; }
            if (gainDb > 18.0) { gainDb = 18.0; }
            return Math.Pow(10.0, gainDb / 20.0);
        }

        // ---------------- 第 3 步：导出 ----------------
        private void OnExport(object sender, EventArgs e)
        {
            if (_busy || _session == null) { return; }
            double s = _wave.SelStart;
            double en = _wave.SelEnd;
            double dur = en - s;
            if (!Limits.IsValidClipDuration(dur))
            {
                ShowInputError("提示", "选区太短，请拖动操作杆选择更长的片段（最短 0.05 秒）。");
                return;
            }
            ExportOptions opts = ReadExportOptions();
            string optErr = opts.Validate(dur);
            if (optErr != null)
            {
                ShowInputError("提示", optErr);
                return;
            }
            string outDir;
            if (!PrepareOutDir(out outDir)) { return; }
            AudioFormat fmt = AudioFormats.Require(opts.Format);

            string name = _txtName.Text.Trim();
            if (name.Length == 0) { name = "audio"; }

            StopPlayback();
            CancellationTokenSource cts = new CancellationTokenSource();
            BeginJob(cts, "export");
            SetExportProgress(0);
            SetExportStatus("正在准备导出 …");
            AppendLog("=== 导出选区 " + Fmt.Num(s) + "s ~ " + Fmt.Num(en) + "s ，格式 " + fmt.Id +
                      (fmt.HasBitrate ? " / " + opts.EffectiveBitrateKbps + " kbps" : " / 无损") +
                      "，滤镜：" + opts.DescribeFilters() + " ===");

            string src = _session.SourcePath;
            Thread t = new Thread(new ThreadStart(delegate
            {
                JobExport(src, s, dur, opts, outDir, name, cts);
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void JobExport(string src, double start, double dur, ExportOptions opts,
                               string outDir, string name, CancellationTokenSource cts)
        {
            CancellationToken token = cts.Token;
            Extractor ex = new Extractor();
            ex.Status += delegate(string s2) { Post(delegate { SetExportStatus(s2); }); };
            ex.Progress += delegate(int v) { Post(delegate { SetExportProgress(v); }); };
            ex.Log += delegate(string s2) { LogLine(s2); };

            string path = null;
            string errMsg = null;
            try
            {
                path = ex.CutLocalFile(src, start, dur, opts, outDir, name, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception err) { errMsg = err.Message; }

            double real = 0;
            if (path != null)
            {
                try { real = Extractor.ProbeDuration(path); } catch (Exception) { }
            }
            bool cancelled = path == null && (token.IsCancellationRequested || errMsg == null);
            double realDur = real;
            bool posted = Post(delegate
            {
                if (_closing || IsDisposed)
                {
                    try { cts.Dispose(); } catch (Exception) { }
                    return;
                }
                _busy = false;
                FinishJob(cts);
                if (path != null) { SetExportProgress(100); } else { HideExportProgress(); }
                if (path != null)
                {
                    _lastFile = path;
                    _lastFileDir = outDir;
                    SetExportStatus("✔ 已导出：" + path + "（" + realDur.ToString("0.00") + " 秒）");
                    AppendLog("✔ 导出完成，输出时长 " + realDur.ToString("0.00") + " 秒");
                }
                else if (cancelled)
                {
                    SetExportStatus("已取消");
                    AppendLog("导出已取消。");
                }
                else
                {
                    SetExportStatus("导出失败：" + errMsg);
                    AppendLog("✘ 导出失败：" + errMsg);
                    if (!Silent)
                    {
                        MessageBox.Show(this, errMsg, "导出失败",
                                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                RefreshUiState();
            });
            if (!posted)
            {
                try { cts.Dispose(); } catch (Exception) { }
            }
        }
    }
}
