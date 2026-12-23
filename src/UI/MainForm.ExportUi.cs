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
