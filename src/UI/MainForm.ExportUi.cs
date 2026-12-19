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
        // ---------------- 第 3 步：导出 ----------------
        private void OnExport(object sender, EventArgs e)
        {
            if (_busy || _session == null) { return; }
            double s = _wave.SelStart;
            double en = _wave.SelEnd;
            if (en - s < 0.05)
            {
                if (!Silent)
                {
                    MessageBox.Show(this, "选区太短，请拖动操作杆选择更长的片段。", "提示",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            string outDir = _txtOut.Text.Trim();
            try { Directory.CreateDirectory(outDir); }
            catch (Exception ex)
            {
                if (!Silent) { MessageBox.Show(this, "无法写入该目录：\n" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                return;
            }

            string format = "mp3";
            if (_cmbFormat.SelectedIndex == 1) { format = "m4a"; }
            else if (_cmbFormat.SelectedIndex == 2) { format = "wav"; }

            string name = _txtName.Text.Trim();
            if (name.Length == 0) { name = "audio"; }

            StopPlayback();
            _cancel = false;
            _busy = true;
            UpdateUiState();
            AppendLog("=== 导出选区 " + Fmt.Num(s) + "s ~ " + Fmt.Num(en) + "s ，格式 " + format + " ===");

            string src = _session.SourcePath;
            string wd = WorkDir;
            Thread t = new Thread(new ThreadStart(delegate { JobExport(src, s, en - s, format, outDir, name, wd); }));
            t.IsBackground = true;
            t.Start();
        }

        private void JobExport(string src, double start, double dur, string format,
                               string outDir, string name, string workDir)
        {
            Extractor ex = new Extractor();
            ex.Status += delegate(string s2) { Post(delegate { _lblExportStatus.Text = s2; }); };
            ex.Log += delegate(string s2) { LogLine(s2); };
            _cancelEngine = ex;
            try
            {
                string path = ex.CutLocalFile(src, start, dur, format, outDir, name, workDir);
                double real = Extractor.ProbeDuration(path);
                Post(delegate
                {
                    _busy = false;
                    _lastFile = path;
                    UpdateUiState();
                    _lblExportStatus.Text = "✔ 已导出：" + path + "（" + real.ToString("0.00") + " 秒）";
                    AppendLog("✔ 导出完成，输出时长 " + real.ToString("0.00") + " 秒");
                });
            }
            catch (Exception err)
            {
                bool cancelled = _cancel;
                Post(delegate
                {
                    _busy = false;
                    UpdateUiState();
                    if (cancelled)
                    {
                        _lblExportStatus.Text = "已取消";
                        AppendLog("导出已取消。");
                    }
                    else
                    {
                        _lblExportStatus.Text = "导出失败：" + err.Message;
                        AppendLog("✘ 导出失败：" + err.Message);
                        if (!Silent)
                        {
                            MessageBox.Show(this, err.Message, "导出失败",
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

        private Extractor _cancelEngine;
    }
}
