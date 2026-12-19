using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    internal sealed partial class MainForm
    {
        private string SelectedQuality()
        {
            if (_cmbQuality.SelectedIndex == 1) { return "std"; }
            if (_cmbQuality.SelectedIndex == 2) { return "low"; }
            return "best";
        }

        private void ShowInputError(string title, string message)
        {
            AppendLog("✘ " + message);
            if (!Silent)
            {
                MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool PrepareOutDir(out string outDir)
        {
            outDir = _txtOut.Text.Trim();
            if (outDir.Length == 0)
            {
                ShowInputError("提示", "请选择保存位置。");
                return false;
            }
            try
            {
                Directory.CreateDirectory(outDir);
                return true;
            }
            catch (Exception ex)
            {
                _lblDownStatus.Text = "无法使用该保存位置";
                ShowInputError("提示", "无法使用该保存位置：\n" + ex.Message);
                return false;
            }
        }

        private void BeginJob(CancellationTokenSource cts, string kind)
        {
            _jobCts = cts;
            _jobKind = kind;
            _busy = true;
            _barDown.Marquee = false;
            _barDown.Value = 0;
            RefreshUiState();
        }

        private void FinishJob(CancellationTokenSource cts)
        {
            if (cts == null) { return; }
            if (ReferenceEquals(_jobCts, cts))
            {
                _jobCts = null;
                _jobKind = null;
            }
            try { cts.Dispose(); } catch (Exception) { }
        }

        // ---------------- 第 1 步：下载完整音频 / 载入本地文件 ----------------
        private void OnDownload(object sender, EventArgs e)
        {
            if (_busy) { return; }

            // 输入可以是网址，也可以是本地音频/视频文件（拖拽、粘贴进来的路径同样走这里）
            // 统一交给 SourceInput.Resolve：先拦 UNC，再判断本地文件，最后按分享文案整理网址
            string raw = _txtUrl.Text.Trim();
            ResolvedSource rs = SourceInput.Resolve(raw);
            if (rs.Error != null)
            {
                ShowInputError("提示", rs.Error);
                return;
            }
            string outDir;
            if (!PrepareOutDir(out outDir)) { return; }

            string quality = SelectedQuality();
            bool local = rs.IsLocal;

            Workspace ws;
            try
            {
                ws = Workspace.CreateSession();
            }
            catch (Exception ex)
            {
                ShowInputError("错误", "无法创建临时工作目录：\n" + ex.Message);
                return;
            }

            // 换新会话：关闭旧播放器、释放旧会话工作目录；任务开始时复位波形/选区/导出状态
            CloseSession();
            _lastFile = null;
            _lastFileDir = null;

            CancellationTokenSource cts = new CancellationTokenSource();
            BeginJob(cts, "down");
            _lblDownStatus.Text = local ? "准备载入本地文件 …" : "准备下载完整音频 …";
            AppendLog(local ? "=== 载入本地文件 ===" : "=== 开始下载完整音频 ===");
            if (local)
            {
                AppendLog("文件：" + rs.LocalPath);
                AppendLog("保存位置（仅作第 3 步导出目录）：" + outDir);
            }
            else
            {
                AppendLog("网址：" + rs.Url);
                AppendLog("音质：" + _cmbQuality.Text + "    保存到：" + outDir);
            }

            // 网址把原始文本交给引擎，由引擎内部统一整理并记录「已自动整理网址」日志
            string input = local ? rs.LocalPath : raw;
            string localPath = local ? rs.LocalPath : null;
            Thread t = new Thread(new ThreadStart(delegate
            {
                JobDownload(input, localPath, outDir, quality, ws, cts);
            }));
            t.IsBackground = true;
            t.Start();
        }

        // ---------------- 第 1 步（视频）：下载完整视频（不做波形、不影响试听） ----------------
        private void OnDownloadVideo(object sender, EventArgs e)
        {
            if (_busy) { return; }

            // 下载视频只接受网址：本地文件本来就在硬盘上，走「下载完整音频」载入即可
            string raw = _txtUrl.Text.Trim();
            ResolvedSource rs = SourceInput.Resolve(raw);
            if (rs.Error != null)
            {
                ShowInputError("提示", rs.Error);
                return;
            }
            if (rs.IsLocal)
            {
                ShowInputError("提示",
                    "「下载视频」只支持网址；本地文件请用「① 载入本地文件」载入。");
                return;
            }
            string outDir;
            if (!PrepareOutDir(out outDir)) { return; }
            string quality = SelectedQuality();

            _lastFile = null;
            _lastFileDir = null;
            CancellationTokenSource cts = new CancellationTokenSource();
            BeginJob(cts, "video");
            _lblDownStatus.Text = "准备下载视频 …";
            AppendLog("=== 开始下载视频 ===");
            AppendLog("网址：" + rs.Url);
            AppendLog("画质：" + _cmbQuality.Text + "    保存到：" + outDir);

            Thread t = new Thread(new ThreadStart(delegate
            {
                JobDownloadVideo(raw, outDir, quality, cts);
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void JobDownloadVideo(string raw, string outDir, string quality, CancellationTokenSource cts)
        {
            CancellationToken token = cts.Token;
            Extractor ex = new Extractor();
            ex.Log += delegate(string s) { LogLine(s); };
            ex.Status += delegate(string s) { Post(delegate { _lblDownStatus.Text = s; }); };
            ex.Progress += delegate(int v) { Post(delegate { SetProgress(_barDown, v); }); };

            string path = null;
            string errMsg = null;
            try
            {
                path = ex.DownloadVideo(raw, outDir, quality, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception err) { errMsg = err.Message; }

            bool cancelled = token.IsCancellationRequested || (path == null && errMsg == null);
            bool posted = Post(delegate
            {
                if (_closing || IsDisposed)
                {
                    try { cts.Dispose(); } catch (Exception) { }
                    return;
                }
                _busy = false;
                FinishJob(cts);
                _barDown.Marquee = false;
                if (!cancelled && path != null)
                {
                    _barDown.Value = 100;
                    _lblDownStatus.Text = "视频下载完成";
                    _lastFile = path;
                    _lastFileDir = outDir;
                    AppendLog("✔ 视频已保存：" + path);
                }
                else if (cancelled)
                {
                    _lblDownStatus.Text = "已取消";
                    AppendLog("视频下载已取消。");
                }
                else
                {
                    _lblDownStatus.Text = "视频下载失败";
                    AppendLog("✘ 视频下载失败：" + errMsg);
                    if (!Silent)
                    {
                        MessageBox.Show(this, errMsg, "视频下载失败",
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

        private void JobDownload(string raw, string localPath, string outDir, string quality,
                                 Workspace ws, CancellationTokenSource cts)
        {
            CancellationToken token = cts.Token;
            bool local = localPath != null;
            Extractor ex = new Extractor();
            ex.Log += delegate(string s) { LogLine(s); };
            ex.Status += delegate(string s) { Post(delegate { _lblDownStatus.Text = s; }); };
            ex.Progress += delegate(int v) { Post(delegate { SetProgress(_barDown, v); }); };

            AudioSession session = null;
            string errMsg = null;
            try
            {
                // 解码过程中回调：先把波形区摆好，再随进度增量补画
                Action<double, float[], double> onProgress = delegate(double dur, float[] partial, double frac)
                {
                    if (partial == null) { Post(delegate { BeginProgressiveWave(dur); }); }
                    else { Post(delegate { UpdatePartialPeaks(partial, frac); }); }
                };
                session = local
                    ? ex.LoadLocal(localPath, ws.Dir, token, onProgress)
                    : ex.DownloadWhole(raw, outDir, quality, ws.Dir, token, onProgress);
            }
            catch (OperationCanceledException) { }
            catch (Exception err) { errMsg = err.Message; }

            bool cancelled = token.IsCancellationRequested || (session == null && errMsg == null);
            bool posted = Post(delegate
            {
                if (_closing || IsDisposed)
                {
                    if (session != null) { try { ws.Dispose(); } catch (Exception) { } }
                    else { try { ws.Dispose(); } catch (Exception) { } }
                    try { cts.Dispose(); } catch (Exception) { }
                    return;
                }
                _busy = false;
                FinishJob(cts);
                if (session != null && !cancelled)
                {
                    // 工作目录所有权移交给当前会话，下次换会话/关闭窗体时清理
                    if (_sessionWs != null) { try { _sessionWs.Dispose(); } catch (Exception) { } }
                    _sessionWs = ws;
                    FinishDownload(session, session.Peaks, local);
                }
                else
                {
                    try { ws.Dispose(); } catch (Exception) { }
                    _barDown.Marquee = false;
                    // BeginProgressiveWave 在解码开始时就把 HasAudio / Peaks 摆好了；
                    // 载入没成功就必须复位，否则界面会为「没载入成的文件」画出半截波形
                    ResetWaveUi();
                    if (cancelled)
                    {
                        _lblDownStatus.Text = "已取消";
                        AppendLog(local ? "载入已取消。" : "下载已取消。");
                    }
                    else
                    {
                        _lblDownStatus.Text = local ? "载入失败" : "下载失败";
                        AppendLog("✘ " + (local ? "载入失败：" : "下载失败：") + errMsg);
                        if (!Silent)
                        {
                            MessageBox.Show(this, errMsg, local ? "载入失败" : "下载失败",
                                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                    RefreshUiState();
                }
            });
            if (!posted)
            {
                try { ws.Dispose(); } catch (Exception) { }
                try { cts.Dispose(); } catch (Exception) { }
            }
        }

        /// <summary>
        /// 解码刚开始时调用：先把波形区按总时长摆好（含默认选区），
        /// 之后就能边解码边把波形从左往右画出来。
        /// 此时 _session 仍为 null，所以界面整体保持"忙碌"状态，不会误操作。
        /// </summary>
        private void BeginProgressiveWave(double dur)
        {
            if (!Limits.IsValidClipDuration(dur)) { return; }
            _wave.ResetView(dur);
            _wave.Peaks = new float[Extractor.PeakBuckets];
            _wave.DecodedFraction = 0;
            _wave.HasAudio = true;
            _wave.Position = 0;

            _syncing = true;
            decimal maxSec = (decimal)(Math.Floor(Math.Max(0.1, dur) * 10.0) / 10.0);
            if (maxSec < 0.1m) { maxSec = 0.1m; }
            _numStart.Maximum = maxSec;
            _numEnd.Maximum = maxSec;
            // 默认选区取整段时长的中间三分之一（与完成后的规则一致）
            double selA = dur / 3.0;
            double selB = dur * 2.0 / 3.0;
            if (selB - selA < 0.1) { selA = 0; selB = dur; }
            _wave.SelStart = selA;
            _wave.SelEnd = selB;
            SetNumValue(_numStart, selA);
            SetNumValue(_numEnd, selB);
            _syncing = false;

            _wave.Invalidate();
            UpdateSelectionLabels();
            UpdateTimeLabel();
        }

        /// <summary>解码进行中：把已解码部分的包络与进度刷到界面。</summary>
        private void UpdatePartialPeaks(float[] peaks, double fraction)
        {
            if (peaks == null) { return; }
            _wave.Peaks = peaks;
            _wave.DecodedFraction = fraction;
            _wave.Invalidate();

            int pct = (int)Math.Round(fraction * 100.0);
            if (pct < 0) { pct = 0; }
            if (pct > 100) { pct = 100; }
            SetProgress(_barDown, pct);
            _lblDownStatus.Text = "正在解码并绘制波形 " + pct + "%";
        }

        private void FinishDownload(AudioSession s, float[] peaks, bool local)
        {
            _session = s;
            _barDown.Marquee = false;
            _barDown.Value = 100;
            _lblDownStatus.Text = local ? "载入完成" : "下载完成";

            string error = _player.Open(s.PlaybackPath, s.Duration);
            _playerReady = (error == null);
            _playerError = error;
            if (error != null)
            {
                AppendLog("⚠ 试听不可用：" + error);
                _lblDownStatus.Text = local ? "已载入（试听不可用）" : "已下载（试听不可用）";
            }

            // 解码时已顺带算好包络；万一没有（旧路径）则补算一次
            if (peaks == null || peaks.Length == 0)
            {
                double sec;
                bool ok;
                float[] loaded = PeakReader.ReadPeaksFromWav(s.PreviewWav, Extractor.PeakBuckets, out sec, out ok);
                peaks = (ok && loaded != null) ? loaded : new float[Extractor.PeakBuckets];
            }
            _fullPeaks = peaks;
            _wave.Peaks = peaks;
            _wave.DecodedFraction = 1;
            _wave.ResetView(s.Duration);
            _wave.HasAudio = true;
            _wave.Position = 0;
            _syncing = true;
            // Maximum 向下取整到 0.1 秒：确保任何「一位小数」的取值都不会超过实际时长，
            // 避免 NumericUpDown.Value 因越界抛异常（详见 SetNumValue 注释）
            decimal maxSec = (decimal)(Math.Floor(Math.Max(0.1, s.Duration) * 10.0) / 10.0);
            if (maxSec < 0.1m) { maxSec = 0.1m; }
            _numStart.Maximum = maxSec;
            _numEnd.Maximum = maxSec;
            // 默认选区取「整段时长的中间三分之一」，以此为起点向两侧微调更顺手
            double selA = s.Duration / 3.0;
            double selB = s.Duration * 2.0 / 3.0;
            if (selB - selA < 0.1) { selA = 0; selB = s.Duration; }   // 极短音频退化为整段
            _wave.SelStart = selA;
            _wave.SelEnd = selB;
            SetNumValue(_numStart, selA);
            SetNumValue(_numEnd, selB);
            _syncing = false;
            _nameDirty = false;
            UpdateDefaultName();
            _wave.Invalidate();
            UpdateSelectionLabels();
            UpdateTimeLabel();

            _lblExportStatus.Text = (local ? "本地文件时长 " : "源文件时长 ") + Fmt.Clock(s.Duration) +
                                    "，格式 " + s.FormatNote + "。拖动波形上的黄色操作杆选择要裁剪的片段。";
            AppendLog("✔ 试听文件就绪，可播放并拖动选区。");
            RefreshUiState();
        }
    }
}
