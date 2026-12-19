using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    internal sealed partial class MainForm
    {
        // ---------------- 第 3 步：导出 ----------------
        private void OnExport(object sender, EventArgs e)
        {
            if (_busy || _session == null) { return; }
            double s = _wave.SelStart;
            double en = _wave.SelEnd;
            if (!Limits.IsValidClipDuration(en - s))
            {
                ShowInputError("提示", "选区太短，请拖动操作杆选择更长的片段（最短 0.05 秒）。");
                return;
            }
            string outDir;
            if (!PrepareOutDir(out outDir)) { return; }

            string format = "mp3";
            if (_cmbFormat.SelectedIndex == 1) { format = "m4a"; }
            else if (_cmbFormat.SelectedIndex == 2) { format = "wav"; }

            string name = _txtName.Text.Trim();
            if (name.Length == 0) { name = "audio"; }

            StopPlayback();
            CancellationTokenSource cts = new CancellationTokenSource();
            BeginJob(cts, "export");
            _lblExportStatus.Text = "正在准备导出 …";
            AppendLog("=== 导出选区 " + Fmt.Num(s) + "s ~ " + Fmt.Num(en) + "s ，格式 " + format + " ===");

            string src = _session.SourcePath;
            Thread t = new Thread(new ThreadStart(delegate
            {
                JobExport(src, s, en - s, format, outDir, name, cts);
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void JobExport(string src, double start, double dur, string format,
                               string outDir, string name, CancellationTokenSource cts)
        {
            CancellationToken token = cts.Token;
            Extractor ex = new Extractor();
            ex.Status += delegate(string s2) { Post(delegate { _lblExportStatus.Text = s2; }); };
            ex.Log += delegate(string s2) { LogLine(s2); };

            string path = null;
            string errMsg = null;
            try
            {
                path = ex.CutLocalFile(src, start, dur, format, outDir, name, token);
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
                if (path != null)
                {
                    _lastFile = path;
                    _lastFileDir = outDir;
                    _lblExportStatus.Text = "✔ 已导出：" + path + "（" + realDur.ToString("0.00") + " 秒）";
                    AppendLog("✔ 导出完成，输出时长 " + realDur.ToString("0.00") + " 秒");
                }
                else if (cancelled)
                {
                    _lblExportStatus.Text = "已取消";
                    AppendLog("导出已取消。");
                }
                else
                {
                    _lblExportStatus.Text = "导出失败：" + errMsg;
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
