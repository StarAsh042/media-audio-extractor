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
        // ---------------- 第 1 步：下载完整音频 ----------------
        private void OnDownload(object sender, EventArgs e)
        {
            if (_busy) { return; }

            // 输入可以是网址，也可以是本地音频/视频文件（拖拽、粘贴进来的路径同样走这里）
            string raw = _txtUrl.Text.Trim();
            // UNC 路径要在这里就拦住：ResolveLocalFile 内部的 File.Exists 本身
            // 就会向对方主机发起 SMB 连接（可能泄露 NTLM 凭据）
            if (SourceInput.IsUncPath(raw))
            {
                AppendLog("✘ 已拒绝网络路径（\\\\ 开头）：载入它会向该地址发起 SMB 连接并可能泄露本机凭据。");
                if (!Silent)
                {
                    MessageBox.Show(this,
                        "不支持网络路径（\\\\ 开头）。\n" +
                        "载入它会向该地址发起 SMB 连接并可能泄露本机凭据；\n" +
                        "请先把文件复制到本地磁盘再载入。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            string localPath = SourceInput.ResolveLocalFile(raw);
            string url = null;
            if (localPath == null)
            {
                // 分享文案里常夹着中文、或只给 BV 号 / b23.tv 短链：先整理成标准网址
                string n = SourceInput.NormalizeMediaUrl(raw);
                if (n != null && SourceInput.IsSafeUrl(n)) { url = n; }
            }
            if (localPath == null && url == null)
            {
                if (!Silent)
                {
                    MessageBox.Show(this,
                        "请输入视频网址（以 http:// 或 https:// 开头），\n或选择一个本地音频、视频文件。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            string outDir = _txtOut.Text.Trim();
            if (outDir.Length == 0)
            {
                if (!Silent) { MessageBox.Show(this, "请选择保存位置。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                return;
            }
            try { Directory.CreateDirectory(outDir); }
            catch (Exception ex)
            {
                _lblDownStatus.Text = "无法使用该保存位置";
                if (!Silent)
                {
                    MessageBox.Show(this, "无法使用该保存位置：\n" + ex.Message, "提示",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            string quality = "best";
            if (_cmbQuality.SelectedIndex == 1) { quality = "std"; }
            else if (_cmbQuality.SelectedIndex == 2) { quality = "low"; }

            // 必须真正 Close 而不能只 Stop：MCI 打开 preview.wav 后会一直持有该文件句柄，
            // 不释放的话下一次载入时 ffmpeg 无法覆盖它（Permission denied → 退出码 -13）。
            StopPlayback();
            try { _player.Close(); } catch (Exception) { }
            _session = null;
            _playerReady = false;
            _wave.HasAudio = false;
            _wave.Peaks = null;
            _wave.Invalidate();
            _cancel = false;
            _busy = true;
            _barDown.Marquee = false;
            _barDown.Value = 0;
            UpdateUiState();
            AppendLog(localPath != null ? "=== 载入本地文件 ===" : "=== 开始下载完整音频 ===");
            if (localPath != null)
            {
                AppendLog("文件：" + localPath);
                AppendLog("保存位置（仅作第 3 步导出目录）：" + outDir);
            }
            else
            {
                AppendLog("网址：" + url);
                AppendLog("音质：" + _cmbQuality.Text + "    保存到：" + outDir);
            }

            string[] p = new string[] { url, localPath, outDir, quality };
            Thread t = new Thread(new ThreadStart(delegate { JobDownload(p[0], p[1], p[2], p[3]); }));
            t.IsBackground = true;
            t.Start();
        }

        // ---------------- 第 1 步（视频）：下载完整视频（不做波形、不影响试听） ----------------
        private void OnDownloadVideo(object sender, EventArgs e)
        {
            if (_busy) { return; }

            // 下载视频只接受网址：本地文件本来就在硬盘上，走「下载完整音频」载入即可
            string raw = _txtUrl.Text.Trim();
            // UNC 路径要在这里就拦住：File.Exists 本身就会向对方主机发起 SMB 连接
            if (SourceInput.IsUncPath(raw))
            {
                AppendLog("✘ 已拒绝网络路径（\\\\ 开头）：载入它会向该地址发起 SMB 连接并可能泄露本机凭据。");
                if (!Silent)
                {
                    MessageBox.Show(this,
                        "不支持网络路径（\\\\ 开头）。\n" +
                        "载入它会向该地址发起 SMB 连接并可能泄露本机凭据；\n" +
                        "请先把文件复制到本地磁盘再载入。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            // 分享文案里常夹着中文、或只给 BV 号 / b23.tv 短链：先整理成标准网址
            string url = SourceInput.NormalizeMediaUrl(raw);
            if (url == null)
            {
                if (!Silent)
                {
                    MessageBox.Show(this,
                        "请输入视频网址（以 http:// 或 https:// 开头，或 B 站 BV 号 / 分享文案）。\n" +
                        "「下载视频」只支持网址；本地文件请用「① 下载完整音频」载入。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            string outDir = _txtOut.Text.Trim();
            if (outDir.Length == 0)
            {
                if (!Silent) { MessageBox.Show(this, "请选择保存位置。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                return;
            }
            try { Directory.CreateDirectory(outDir); }
            catch (Exception ex)
            {
                _lblDownStatus.Text = "无法使用该保存位置";
                if (!Silent)
                {
                    MessageBox.Show(this, "无法使用该保存位置：\n" + ex.Message, "提示",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            string quality = "best";
            if (_cmbQuality.SelectedIndex == 1) { quality = "std"; }
            else if (_cmbQuality.SelectedIndex == 2) { quality = "low"; }

            // 不触碰 _session/_player/_wave：视频下载与试听互不干扰
            _cancel = false;
            _busy = true;
            _barDown.Marquee = false;
            _barDown.Value = 0;
            UpdateUiState();
            AppendLog("=== 开始下载视频 ===");
            AppendLog("网址：" + url);
            AppendLog("画质：" + _cmbQuality.Text + "    保存到：" + outDir);

            string[] p = new string[] { url, outDir, quality };
            Thread t = new Thread(new ThreadStart(delegate { JobDownloadVideo(p[0], p[1], p[2]); }));
            t.IsBackground = true;
            t.Start();
        }

        private void JobDownloadVideo(string url, string outDir, string quality)
        {
            Extractor ex = new Extractor();
            ex.Log += delegate(string s) { LogLine(s); };
            ex.Status += delegate(string s) { Post(delegate { _lblDownStatus.Text = s; }); };
            ex.Progress += delegate(int v) { Post(delegate { SetProgress(_barDown, v); }); };
            _cancelEngine = ex;
            try
            {
                string path = ex.DownloadVideo(url, outDir, quality, WorkDir);
                Post(delegate
                {
                    _busy = false;
                    _barDown.Marquee = false;
                    _barDown.Value = 100;
                    _lblDownStatus.Text = "视频下载完成";
                    _lastFile = path;
                    AppendLog("✔ 视频已保存：" + path);
                    UpdateUiState();
                });
            }
            catch (Exception err)
            {
                bool cancelled = _cancel;
                Post(delegate
                {
                    _busy = false;
                    _barDown.Marquee = false;
                    UpdateUiState();
                    if (cancelled)
                    {
                        _lblDownStatus.Text = "已取消";
                        AppendLog("视频下载已取消。");
                    }
                    else
                    {
                        _lblDownStatus.Text = "视频下载失败";
                        AppendLog("✘ 视频下载失败：" + err.Message);
                        if (!Silent)
                        {
                            MessageBox.Show(this, err.Message, "视频下载失败",
                                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                });
            }
            finally
            {
                _cancelEngine = null;
            }
        }

        private void JobDownload(string url, string localPath, string outDir, string quality)
        {
            Extractor ex = new Extractor();
            ex.Log += delegate(string s) { LogLine(s); };
            ex.Status += delegate(string s) { Post(delegate { _lblDownStatus.Text = s; }); };
            ex.Progress += delegate(int v) { Post(delegate { SetProgress(_barDown, v); }); };
            _cancelEngine = ex;
            try
            {
                bool local = localPath != null;
                // 解码过程中回调：先把波形区摆好，再随进度增量补画
                Action<double, float[], double> onProgress = delegate(double dur, float[] partial, double frac)
                {
                    if (partial == null) { Post(delegate { BeginProgressiveWave(dur); }); }
                    else { Post(delegate { UpdatePartialPeaks(partial, frac); }); }
                };
                AudioSession s = local
                    ? ex.LoadLocal(localPath, WorkDir, onProgress)
                    : ex.DownloadWhole(url, outDir, quality, WorkDir, onProgress);
                Post(delegate { FinishDownload(s, s.Peaks, local); });
            }
            catch (Exception err)
            {
                bool cancelled = _cancel;
                Post(delegate
                {
                    _busy = false;
                    _barDown.Marquee = false;
                    // BeginProgressiveWave 在解码开始时就把 HasAudio / Peaks 摆好了；
                    // 载入没成功就必须复位，否则界面会为「没载入成的文件」画出半截波形
                    _wave.HasAudio = false;
                    _wave.Peaks = null;
                    _wave.DecodedFraction = 1;
                    _wave.Invalidate();
                    UpdateUiState();
                    if (cancelled)
                    {
                        _lblDownStatus.Text = "已取消";
                        AppendLog("下载已取消。");
                    }
                    else
                    {
                        _lblDownStatus.Text = "下载失败";
                        AppendLog("✘ 下载失败：" + err.Message);
                        if (!Silent)
                        {
                            MessageBox.Show(this, err.Message, "下载失败",
                                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                });
            }
            finally
            {
                _cancelEngine = null;
            }
        }

        /// <summary>
        /// 解码刚开始时调用：先把波形区按总时长摆好（含默认选区），
        /// 之后就能边解码边把波形从左往右画出来。
        /// 此时 _session 仍为 null，所以界面整体保持"忙碌"状态，不会误操作。
        /// </summary>
        private void BeginProgressiveWave(double dur)
        {
            if (dur <= 0.05) { return; }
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
                peaks = PeakReader.ReadPeaksFromWav(s.PreviewWav, Extractor.PeakBuckets, out sec);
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
            _busy = false;
            UpdateUiState();
        }
    }
}
