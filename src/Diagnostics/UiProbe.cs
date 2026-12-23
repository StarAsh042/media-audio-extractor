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
    // ------------------------------------------------------------------
    //  界面自检（隐藏模式）：--dumpui [截图路径] / --uiauto <网址> <目录> [格式] [截图]
    // ------------------------------------------------------------------
    internal static class UiProbe
    {
        private static int _layoutBad;

        public static int Run(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            _layoutBad = 0;
            string png = OptArg(args, 1);
            StringBuilder report = new StringBuilder();
            report.AppendLine("主题: KX-9 单主题（固定军机风，不随系统浅色/深色切换）");

            MainForm f = new MainForm();
            f.Silent = true;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.ShowInTaskbar = false;
            f.Show();
            Pump(2000);
            Snapshot(f, "初始尺寸 " + f.ClientSize.Width + " x " + f.ClientSize.Height, report);

            if (png != null) { Save(f, png, report); }

            // 帮助模式（F1）：高亮全部可交互区域，同时验证快捷键路径
            f.ProbeKey(Keys.F1);
            Pump(200);
            Snapshot(f, "帮助模式（F1）", report);
            if (png != null) { Save(f, System.IO.Path.ChangeExtension(png, ".help.png"), null); }
            f.ProbeKey(Keys.F1);
            Pump(100);

            f.Size = new Size(f.Width + 100, f.Height + 50);
            Pump(500);
            Snapshot(f, "放大后 " + f.ClientSize.Width + " x " + f.ClientSize.Height, report);

            f.Size = f.MinimumSize;
            Pump(500);
            Snapshot(f, "最小尺寸 " + f.ClientSize.Width + " x " + f.ClientSize.Height, report);

            // 小屏 / 高 DPI：窗口被系统钳制到比设计最小尺寸还小时，应出现滚动条而不是重叠
            f.MinimumSize = Size.Empty;
            f.Size = new Size(1000, 680);
            Pump(500);
            Snapshot(f, "小窗口（滚动） " + f.ClientSize.Width + " x " + f.ClientSize.Height, report);

            // 尺寸扫描：除最小/最大外，再多覆盖几档常见窗口尺寸
            KxCanvas canvas = null;
            foreach (Control top in f.Controls) { canvas = top as KxCanvas; if (canvas != null) { break; } }
            Size[] sweep = new Size[]
            {
                new Size(1240, 720), new Size(1300, 780), new Size(1400, 860),
                new Size(1500, 950), new Size(1600, 1000)
            };
            for (int i = 0; i < sweep.Length; i++)
            {
                f.Size = sweep[i];
                Pump(250);
                long ms = -1;
                if (canvas != null)
                {
                    using (Bitmap bmp = new Bitmap(Math.Max(1, canvas.Width), Math.Max(1, canvas.Height)))
                    {
                        Stopwatch paint = Stopwatch.StartNew();
                        canvas.DrawToBitmap(bmp, new Rectangle(0, 0, canvas.Width, canvas.Height));
                        paint.Stop();
                        ms = paint.ElapsedMilliseconds;
                    }
                }
                Snapshot(f, "扫描 " + sweep[i].Width + " x " + sweep[i].Height +
                            "（实际 " + f.ClientSize.Width + " x " + f.ClientSize.Height +
                            "，整帧绘制 " + ms + " ms）", report);
            }

            // 缩小后再放大：AutoScroll 的滚动位置不应残留
            f.Size = new Size(1000, 680);
            Pump(300);
            f.Size = new Size(1400, 900);
            Pump(300);
            Snapshot(f, "缩小后再放大 " + f.ClientSize.Width + " x " + f.ClientSize.Height, report);

            f.Close();
            Emit(report.ToString(), png);
            return _layoutBad == 0 ? 0 : 1;
        }

        // 端到端：下载完整音频 → 设置选区 → 试听/快捷键/拖动 → 导出 → 校验
        public static int RunAuto(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string url = args.Length > 1 ? args[1] : "";
            string outDir = args.Length > 2 ? args[2] : Environment.CurrentDirectory;
            int quality = args.Length > 3 ? ParseInt(args[3], 0) : 0;
            string png = OptArg(args, 4);
            string themeArg = args.Length > 5 ? args[5] : null;
            if (themeArg == "dark") { Theme.Force = true; }
            else if (themeArg == "light") { Theme.Force = false; }
            double selA = 0, selB = 0;      // 载入后按时长自适应，见「第 2 步」之前
            StringBuilder sb = new StringBuilder();
            bool okExtra = true;

            MainForm f = new MainForm();
            f.Silent = true;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.ShowInTaskbar = false;
            f.Show();
            Pump(1500);

            f.ProbeFill(url, outDir, quality);
            Stopwatch boot = Stopwatch.StartNew();
            while (!f.ProbeDownloadEnabled && boot.ElapsedMilliseconds < 60000)
            {
                Application.DoEvents();
                Thread.Sleep(50);
            }
            sb.AppendLine("【第 1 步】点击下载完整音频（等待组件就绪 " +
                          (boot.ElapsedMilliseconds / 1000.0).ToString("0.0") + " 秒）");

            Stopwatch sw = Stopwatch.StartNew();
            f.ProbeClickDownload();
            // 载入过程中采样波形进度，验证「边解码边画」
            double firstFrac = -1, firstFracMs = -1, maxFrac = 0;
            bool midShot = false;
            int ticks = 0;
            while (f.ProbeBusy && sw.ElapsedMilliseconds < 600000)
            {
                Application.DoEvents();
                Thread.Sleep(40);
                ticks++;
                double fr = f.ProbeDecodedFraction;
                if (fr > 0.0001 && firstFrac < 0) { firstFrac = fr; firstFracMs = sw.ElapsedMilliseconds; }
                if (fr > maxFrac) { maxFrac = fr; }
                // 解码到约 35% 时留一张截图，作为「边解码边画」的视觉证据
                if (png != null && !midShot && fr >= 0.35)
                {
                    midShot = true;
                    Save(f, png + ".loading.png", new StringBuilder());
                }
            }
            Pump(600);
            double adur = f.ProbeDuration;
            sb.AppendLine("  耗时: " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " 秒");
            sb.AppendLine("  渐进绘制: 首次出现波形 " +
                          (firstFracMs < 0 ? "未出现" : "@" + (firstFracMs / 1000.0).ToString("0.0") + " 秒") +
                          "，最终进度 " + (maxFrac * 100).ToString("0") + "%（轮询 " + ticks + " 次）");
            sb.AppendLine("  忙碌已复位: " + (!f.ProbeBusy));
            sb.AppendLine("  状态: " + f.ProbeDownStatus);
            sb.AppendLine("  音频总时长: " + adur.ToString("0.00") + " 秒");
            sb.AppendLine("  试听文件: " + f.ProbeWavPath + "  存在=" +
                          (f.ProbeWavPath != null && File.Exists(f.ProbeWavPath)));
            sb.AppendLine("  波形峰值点数: " + (f.ProbePeaks == null ? 0 : f.ProbePeaks.Length));
            sb.AppendLine("  默认选区: " + f.ProbeSelStart.ToString("0.0") + " ~ " + f.ProbeSelEnd.ToString("0.0"));
            sb.AppendLine("  播放可用: " + f.ProbePlayEnabled);

            // ---------------- 阶段 2：播放 → 暂停 → 继续 / 暂停定位 ----------------
            if (f.ProbePlayEnabled && adur > 0.3)
            {
                sb.AppendLine("【第 1b 步】播放 → 暂停 → 继续 / 暂停定位");
                f.ProbeClickPlay();
                Pump(700);
                double posPlay = f.ProbePlayerPositionMs / 1000.0;
                sb.AppendLine("  播放 0.7 秒后播放器/界面位置: " + posPlay.ToString("0.00") + " / " +
                              f.ProbePosition.ToString("0.00") + " 秒，按钮: " + f.ProbePlayText);
                Check(sb, ref okExtra, f.ProbeIsPlaying && f.ProbePlayText == "⏸ 暂停",
                      "播放中按钮文本为「⏸ 暂停」");
                Check(sb, ref okExtra, posPlay > 0.35 && Math.Abs(f.ProbePosition - posPlay) < 0.2,
                      "播放推进且界面位置跟随");

                f.ProbeClickPlay();     // 暂停
                Pump(150);
                double pauseMs = f.ProbePlayerPositionMs;
                double pauseSec = pauseMs / 1000.0;
                sb.AppendLine("  暂停: paused=" + f.ProbeIsPaused + " playing=" + f.ProbeIsPlaying +
                              " 位置=" + pauseSec.ToString("0.00") + " 秒，按钮: " + f.ProbePlayText);
                Check(sb, ref okExtra, f.ProbeIsPaused && !f.ProbeIsPlaying && f.ProbePlayText == "▶ 继续",
                      "暂停后为暂停态且按钮为「▶ 继续」");
                Check(sb, ref okExtra, Math.Abs(f.ProbePosition - pauseSec) < 0.08,
                      "暂停时波形位置精确同步: wave=" + f.ProbePosition.ToString("0.000"));
                Pump(400);
                double stillMs = f.ProbePlayerPositionMs;
                Check(sb, ref okExtra, Math.Abs(stillMs - pauseMs) < 60 && f.ProbeIsPaused && !f.ProbeIsPlaying,
                      "暂停期间位置不再推进");

                double seekTarget = adur >= 3.0 ? 1.0 : Math.Max(0, Math.Round(adur * 0.25, 1));
                f.ProbeSeekTo(seekTarget);
                Pump(150);
                double pauseSeekSec = f.ProbePlayerPositionMs / 1000.0;
                sb.AppendLine("  暂停中 Seek 到 " + seekTarget.ToString("0.0") + " 秒: paused=" + f.ProbeIsPaused +
                              " playing=" + f.ProbeIsPlaying + " 位置=" + pauseSeekSec.ToString("0.00") +
                              " 秒，按钮: " + f.ProbePlayText);
                Check(sb, ref okExtra, f.ProbeIsPaused && !f.ProbeIsPlaying && f.ProbePlayText == "▶ 继续",
                      "暂停时 Seek 不自动恢复播放");
                Check(sb, ref okExtra, Math.Abs(pauseSeekSec - seekTarget) < 0.08, "暂停时 Seek 更新位置");

                f.ProbeClickPlay();     // 继续
                Pump(550);
                double resumeSec = f.ProbePlayerPositionMs / 1000.0;
                sb.AppendLine("  继续 0.55 秒后位置: " + resumeSec.ToString("0.00") +
                              " 秒，按钮: " + f.ProbePlayText +
                              "，播放器错误: [" + f.ProbePlayerError + "] 状态栏: " + f.ProbeDownStatus);
                Check(sb, ref okExtra, f.ProbeIsPlaying && f.ProbePlayText == "⏸ 暂停", "继续后恢复播放");
                Check(sb, ref okExtra, resumeSec > seekTarget + 0.2 && resumeSec < seekTarget + 2.2,
                      "继续后从 Seek 位置连续推进");

                f.ProbeClickStop();
                Pump(150);
                Check(sb, ref okExtra, !f.ProbeIsPlaying && !f.ProbeIsPaused && f.ProbePlayText == "▶ 播放" &&
                                      f.ProbePosition <= 0.01, "停止按钮复位状态与位置");
            }
            else
            {
                okExtra = false;
                sb.AppendLine("  播放不可用，跳过播放状态机检查。");
            }

            // 选区按时长自适应（取中间三分之一，与程序默认一致）。
            selA = Math.Round(adur / 3.0 * 10) / 10;
            selB = Math.Round(adur * 2.0 / 3.0 * 10) / 10;
            if (selB - selA < 0.2) { selA = 0; selB = Math.Min(adur, 1.0); }
            if (selB <= selA) { selB = selA + 0.1; }

            sb.AppendLine("【第 2 步】设置选区 " + selA + " ~ " + selB + " 秒");
            MainForm.SetNumValue(f.ProbeStartNum, selA);
            MainForm.SetNumValue(f.ProbeEndNum, selB);
            Pump(200);
            sb.AppendLine("  波形选区: " + f.ProbeSelStart.ToString("0.0") + " ~ " + f.ProbeSelEnd.ToString("0.0"));
            sb.AppendLine("  全览视图: " + f.ProbeViewStart.ToString("0.0") + " ~ " + f.ProbeViewEnd.ToString("0.0"));
            Check(sb, ref okExtra, Math.Abs(f.ProbeSelStart - selA) < 0.06 &&
                                  Math.Abs(f.ProbeSelEnd - selB) < 0.06,
                  "数值框设置选区与波形同步");

            sb.AppendLine("【第 2b 步】缩放");
            f.ProbeZoom(1.6, 8.5);
            Pump(150);
            sb.AppendLine("  放大后视图: " + f.ProbeViewStart.ToString("0.0") + " ~ " + f.ProbeViewEnd.ToString("0.0") +
                          "   包络区间: " + f.ProbePeakStart.ToString("0.0") + " ~ " + f.ProbePeakEnd.ToString("0.0"));

            // 平移热路径：模拟右键拖动（每个鼠标事件都会走 SetView → ViewChanged → 重算包络）
            sb.AppendLine("【第 2c 步】模拟平移 60 步（右键拖动热路径）");
            double panSpan = f.ProbeViewEnd - f.ProbeViewStart;
            double panStep = panSpan / 40.0;
            f.ProbeResetPeakReloadCount();
            Stopwatch swPan = Stopwatch.StartNew();
            f.ProbePan(60, panStep);
            swPan.Stop();
            sb.AppendLine("  视图跨度: " + panSpan.ToString("0.0") + " 秒   每步平移: " + panStep.ToString("0.00") + " 秒");
            sb.AppendLine("  耗时: " + swPan.ElapsedMilliseconds + " ms（" +
                          (swPan.ElapsedMilliseconds / 60.0).ToString("0.00") + " ms/步）");
            sb.AppendLine("  包络重算（读盘）次数: " + f.ProbePeakReloadCount + " / 60 步");

            f.ProbeFitSelection();
            Pump(150);
            sb.AppendLine("  聚焦选区后视图: " + f.ProbeViewStart.ToString("0.0") + " ~ " + f.ProbeViewEnd.ToString("0.0") +
                          "   包络区间: " + f.ProbePeakStart.ToString("0.0") + " ~ " + f.ProbePeakEnd.ToString("0.0"));
            f.ProbeFitAll();
            Pump(150);
            sb.AppendLine("  恢复全览: " + f.ProbeViewStart.ToString("0.0") + " ~ " + f.ProbeViewEnd.ToString("0.0"));
            f.ProbeFitSelection();
            Pump(150);

            // ---------------- 阶段 2：选区精度/显示同步、框选、刻度尺拖动、快捷键 ----------------
            sb.AppendLine("【第 2d 步】选区精度与显示同步 / 框选 / 刻度尺拖动");
            f.ProbeFitAll();
            Pump(100);
            double maxBox = Math.Floor(adur * 10.0) / 10.0;
            double fa = Math.Min(1.234, Math.Max(0.1, maxBox * 0.2));
            double fb = Math.Min(5.678, Math.Max(fa + 0.2, maxBox - 0.1));
            if (fb > maxBox) { fb = maxBox; }
            if (fb - fa < 0.2) { fa = Math.Max(0, Math.Round(maxBox * 0.3, 1)); fb = Math.Min(maxBox, fa + 0.5); }
            f.ProbeSetSelection(fa, fb);
            Pump(80);
            sb.AppendLine("  精确选区 " + fa.ToString("0.###") + " ~ " + fb.ToString("0.###") +
                          " -> 数值框 " + f.ProbeStartNum.Value.ToString("0.0") + " ~ " +
                          f.ProbeEndNum.Value.ToString("0.0") + "，标签: " + f.ProbeSelLenText);
            Check(sb, ref okExtra, Math.Abs((double)f.ProbeStartNum.Value - Fmt.Tenths(fa)) < 1e-6 &&
                                  Math.Abs((double)f.ProbeEndNum.Value - Fmt.Tenths(fb)) < 1e-6,
                  "数值框与选区同一 0.1 秒取整");
            Check(sb, ref okExtra, Math.Abs(f.ProbeSelStart - fa) < 1e-9 && Math.Abs(f.ProbeSelEnd - fb) < 1e-9,
                  "波形保留精确选区值（不被显示取整截断）");
            Check(sb, ref okExtra, f.ProbeSelLenText == "选区时长：" + Fmt.One(fb - fa) + " 秒",
                  "选区时长标签与数值框一致");
            string expStatus = "选区 " + Fmt.Clock(fa) + " ~ " + Fmt.Clock(fb) +
                               "（" + Fmt.One(fb - fa) + " 秒）";
            Check(sb, ref okExtra, f.ProbeExportStatusText.StartsWith(expStatus),
                  "选区状态标签一致: " + f.ProbeExportStatusText);

            // 空白处拖动框选新选区，不应触发 Seek
            f.ProbeFitAll();
            Pump(60);
            f.ProbeResetSeekCounters();
            double dragEnd = adur * 0.9;
            f.ProbeWaveLeftDrag(20, 0.02, dragEnd);
            Pump(100);
            sb.AppendLine("  拖动框选 0.02 -> " + dragEnd.ToString("0.0") + " 秒: " +
                          f.ProbeSelStart.ToString("0.00") + " ~ " + f.ProbeSelEnd.ToString("0.00") +
                          "，Seek=" + f.ProbeSeekCommitCount);
            Check(sb, ref okExtra, f.ProbeSelStart < 0.15 && Math.Abs(f.ProbeSelEnd - dragEnd) < 0.15,
                  "空白处拖动创建新选区");
            Check(sb, ref okExtra, f.ProbeWaveSeekRequestCount == 0 && f.ProbeSeekCommitCount == 0,
                  "框选不触发 Seek");
            Check(sb, ref okExtra, Math.Abs((double)f.ProbeStartNum.Value - Fmt.Tenths(f.ProbeSelStart)) < 1e-6 &&
                                  Math.Abs((double)f.ProbeEndNum.Value - Fmt.Tenths(f.ProbeSelEnd)) < 1e-6,
                  "框选后数值框同步");

            // 刻度尺拖动 60 步：只预览位置，松开提交 1 次 Seek
            f.ProbeFitAll();
            Pump(60);
            f.ProbeResetSeekCounters();
            double sFrom = adur * 0.2, sTo = adur * 0.8;
            f.ProbeScrubDrag(60, sFrom, sTo);
            Pump(200);
            sb.AppendLine("  刻度尺拖动 60 步: SeekRequested=" + f.ProbeWaveSeekRequestCount +
                          " 提交=" + f.ProbeSeekCommitCount + " 预览=" + f.ProbeWavePreviewCount +
                          " 终点=" + f.ProbePosition.ToString("0.00") + " 秒");
            Check(sb, ref okExtra, f.ProbeWaveSeekRequestCount == 1 && f.ProbeSeekCommitCount == 1,
                  "拖动 60 步只产生 1 次 Seek");
            Check(sb, ref okExtra, f.ProbeWavePreviewCount >= 60, "拖动过程持续更新位置预览");
            Check(sb, ref okExtra, Math.Abs(f.ProbePosition - sTo) < 0.1, "松开后播放头落在拖动终点");

            // 空白处单击：只提交一次 Seek
            f.ProbeFitAll();
            f.ProbeSetSelection(adur * 0.4, adur * 0.6);
            Pump(60);
            f.ProbeResetSeekCounters();
            f.ProbeWaveClick(adur * 0.2);
            Pump(100);
            sb.AppendLine("  空白处单击: SeekRequested=" + f.ProbeWaveSeekRequestCount +
                          " 提交=" + f.ProbeSeekCommitCount + " 位置=" + f.ProbePosition.ToString("0.00") + " 秒");
            Check(sb, ref okExtra, f.ProbeWaveSeekRequestCount == 1 && f.ProbeSeekCommitCount == 1 &&
                                  Math.Abs(f.ProbePosition - adur * 0.2) < 0.1,
                  "单击空白处定位播放头并只提交 1 次 Seek");

            sb.AppendLine("【第 2e 步】快捷键");
            f.ProbeFocusWave();
            f.ProbeKey(Keys.Home);
            Pump(60);
            Check(sb, ref okExtra, Math.Abs(f.ProbePosition) < 0.02, "Home 到开头");
            f.ProbeKey(Keys.Right);
            Pump(60);
            double afterRight = f.ProbePosition;
            Check(sb, ref okExtra, Math.Abs(afterRight - Math.Min(adur, 1.0)) < 0.08,
                  "→ +1 秒: " + afterRight.ToString("0.00"));
            f.ProbeKey(Keys.Control | Keys.Right);
            Pump(60);
            double afterCtrl = f.ProbePosition;
            Check(sb, ref okExtra, Math.Abs(afterCtrl - Math.Min(adur, afterRight + 0.1)) < 0.05,
                  "Ctrl+→ +0.1 秒: " + afterCtrl.ToString("0.00"));
            f.ProbeKey(Keys.Shift | Keys.Right);
            Pump(60);
            double afterShift = f.ProbePosition;
            Check(sb, ref okExtra, Math.Abs(afterShift - Math.Min(adur, afterCtrl + 5.0)) < 0.08,
                  "Shift+→ +5 秒: " + afterShift.ToString("0.00"));
            f.ProbeKey(Keys.End);
            Pump(60);
            Check(sb, ref okExtra, Math.Abs(f.ProbePosition - adur) < 0.02, "End 到结尾");
            f.ProbeKey(Keys.Left);
            Pump(60);
            Check(sb, ref okExtra, Math.Abs(f.ProbePosition - Math.Max(0, adur - 1.0)) < 0.08,
                  "← -1 秒: " + f.ProbePosition.ToString("0.00"));

            double pI = adur * 0.3;
            f.ProbeSeekTo(pI);
            Pump(50);
            f.ProbeKey(Keys.I);
            Pump(60);
            Check(sb, ref okExtra, Math.Abs(f.ProbeSelStart - pI) < 0.04 &&
                                  Math.Abs((double)f.ProbeStartNum.Value - Fmt.Tenths(f.ProbeSelStart)) < 1e-6,
                  "I：起点=播放头并同步数值框");
            double pO = adur * 0.7;
            f.ProbeSeekTo(pO);
            Pump(50);
            f.ProbeKey(Keys.O);
            Pump(60);
            Check(sb, ref okExtra, Math.Abs(f.ProbeSelEnd - pO) < 0.04 &&
                                  Math.Abs((double)f.ProbeEndNum.Value - Fmt.Tenths(f.ProbeSelEnd)) < 1e-6,
                  "O：终点=播放头并同步数值框");

            f.ProbeKey(Keys.D0);
            Pump(60);
            double span0 = f.ProbeViewEnd - f.ProbeViewStart;
            Check(sb, ref okExtra, Math.Abs(f.ProbeViewStart) < 0.02 && Math.Abs(f.ProbeViewEnd - adur) < 0.05,
                  "0：全览视图");
            f.ProbeKey(Keys.Oemplus);
            Pump(60);
            double spanIn = f.ProbeViewEnd - f.ProbeViewStart;
            Check(sb, ref okExtra, spanIn < span0 - 0.1, "+：放大: " + spanIn.ToString("0.00"));
            f.ProbeKey(Keys.OemMinus);
            Pump(60);
            double spanBack = f.ProbeViewEnd - f.ProbeViewStart;
            Check(sb, ref okExtra, spanBack > spanIn + 0.05, "-：缩小: " + spanBack.ToString("0.00"));
            f.ProbeKey(Keys.F);
            Pump(60);
            Check(sb, ref okExtra, (f.ProbeViewEnd - f.ProbeViewStart) < span0 - 0.05, "F：聚焦选区");
            sb.AppendLine("  快捷键导航: 全览跨度=" + span0.ToString("0.00") + " 放大后=" + spanIn.ToString("0.00") +
                          " 缩小后=" + spanBack.ToString("0.00") + " 聚焦后=" +
                          (f.ProbeViewEnd - f.ProbeViewStart).ToString("0.00"));

            // 空格：播放 / 暂停 / 继续
            f.ProbeKey(Keys.D0);
            f.ProbeSeekTo(0);
            f.ProbeFocusWave();
            Pump(60);
            f.ProbeKey(Keys.Space);
            Pump(500);
            sb.AppendLine("  空格播放 0.5 秒后: playing=" + f.ProbeIsPlaying + " paused=" + f.ProbeIsPaused +
                          " 位置=" + (f.ProbePlayerPositionMs / 1000.0).ToString("0.00") +
                          " 按钮=" + f.ProbePlayText + " 错误=[" + f.ProbePlayerError + "]");
            string spaceLog = "play=" + f.ProbeIsPlaying + " text=" + f.ProbePlayText +
                              " err=[" + f.ProbePlayerError + "]";
            Check(sb, ref okExtra, f.ProbeIsPlaying && f.ProbePlayText == "⏸ 暂停",
                  "空格：播放（" + spaceLog + "）");
            f.ProbeKey(Keys.Space);
            Pump(150);
            Check(sb, ref okExtra, f.ProbeIsPaused && f.ProbePlayText == "▶ 继续", "空格：暂停");
            double spPause = f.ProbePlayerPositionMs;
            f.ProbeKey(Keys.Space);
            Pump(450);
            Check(sb, ref okExtra, f.ProbeIsPlaying && f.ProbePlayText == "⏸ 暂停" &&
                                  f.ProbePlayerPositionMs > spPause + 100, "空格：继续");
            f.ProbeClickStop();
            Pump(150);

            // 播放中 Seek：保持播放并从新位置继续
            f.ProbeSeekTo(0);
            f.ProbeClickPlay();
            Pump(350);
            double seekT = adur * 0.4;
            if (seekT > adur - 0.6) { seekT = adur * 0.25; }
            f.ProbeSeekTo(seekT);
            Pump(650);
            double afterSeekPlay = f.ProbePlayerPositionMs / 1000.0;
            sb.AppendLine("  播放中 Seek 到 " + seekT.ToString("0.00") + " 秒，0.65 秒后位置: " +
                          afterSeekPlay.ToString("0.00") + " 秒，按钮: " + f.ProbePlayText +
                          " playing=" + f.ProbeIsPlaying + " 错误=[" + f.ProbePlayerError + "] 状态栏: " + f.ProbeDownStatus);
            Check(sb, ref okExtra, f.ProbeIsPlaying && f.ProbePlayText == "⏸ 暂停",
                  "播放中 Seek 保持播放（" + f.ProbePlayerError + "）");
            Check(sb, ref okExtra, afterSeekPlay > seekT + 0.1 && afterSeekPlay < seekT + 2.2,
                  "播放中 Seek 从新位置继续推进");
            f.ProbeClickStop();
            Pump(150);

            // 恢复导出用选区（快捷键/拖动测试改过选区）
            f.ProbeSetSelection(selA, selB);
            f.ProbeFitAll();
            Pump(80);

            // ---------------- 阶段 3：导出格式/码率联动 + 滤镜 ----------------
            sb.AppendLine("【第 3a 步】格式与码率联动、滤镜控件");
            Check(sb, ref okExtra, f.ProbeFormatId == "mp3" && f.ProbeBitrateKbps == 192 &&
                                  f.ProbeBitrateEnabled && f.ProbeBitrateOptionCount == 3,
                  "默认 mp3 / 192 kbps / 3 档可选");
            f.ProbeSelectFormat("wav");
            Pump(40);
            Check(sb, ref okExtra, f.ProbeFormatId == "wav" && !f.ProbeBitrateEnabled &&
                                  f.ProbeBitrateOptionCount == 1 && f.ProbeBitrateKbps == 0,
                  "切换 wav：码率下拉禁用显示无损");
            f.ProbeSelectFormat("flac");
            Pump(40);
            Check(sb, ref okExtra, f.ProbeFormatId == "flac" && !f.ProbeBitrateEnabled &&
                                  f.ProbeBitrateOptionCount == 1,
                  "切换 flac：码率下拉禁用");
            f.ProbeSelectFormat("opus");
            Pump(40);
            Check(sb, ref okExtra, f.ProbeFormatId == "opus" && f.ProbeBitrateEnabled &&
                                  f.ProbeBitrateOptionCount == 4 && f.ProbeBitrateKbps == 128,
                  "切换 opus：4 档码率默认 128 kbps");
            bool pickedOpus160 = f.ProbeSelectBitrate(160);
            Pump(30);
            Check(sb, ref okExtra, pickedOpus160 && f.ProbeBitrateKbps == 160, "opus 选择 160 kbps");
            f.ProbeSelectFormat("m4a");
            Pump(40);
            Check(sb, ref okExtra, f.ProbeFormatId == "m4a" && f.ProbeBitrateEnabled &&
                                  f.ProbeBitrateOptionCount == 3 && f.ProbeBitrateKbps == 192,
                  "切换 m4a：3 档码率默认 192 kbps");
            sb.AppendLine("  m4a 无滤镜摘要: " + f.ProbeExportStatusText);
            Check(sb, ref okExtra, f.ProbeExportStatusText.Contains("m4a"),
                  "状态栏说明 m4a 直通/重编码");
            double selLen = selB - selA;
            double fdSec = selLen >= 0.5 ? 0.1 : 0;
            f.ProbeSetFilters(fdSec, fdSec, 3.0, true, true);
            Pump(40);
            sb.AppendLine("  滤镜: 淡入=" + f.ProbeFadeInSec + "s 淡出=" + f.ProbeFadeOutSec +
                          "s 增益=" + f.ProbeGainDb + "dB 低切=" + f.ProbeLowCut +
                          " 响度=" + f.ProbeLoudnorm);
            sb.AppendLine("  滤镜状态: " + f.ProbeExportStatusText);
            Check(sb, ref okExtra, Math.Abs(f.ProbeFadeInSec - fdSec) < 1e-6 &&
                                  Math.Abs(f.ProbeFadeOutSec - fdSec) < 1e-6 &&
                                  Math.Abs(f.ProbeGainDb - 3.0) < 1e-6 &&
                                  f.ProbeLowCut && f.ProbeLoudnorm,
                  "滤镜控件读取一致");
            Check(sb, ref okExtra, f.ProbeExportStatusText.Contains("强制重编码") &&
                                  f.ProbeExportStatusText.Contains("滤镜：低切 80Hz"),
                  "m4a 启用滤镜后提示强制重编码 AAC");

            sb.AppendLine("【第 3 步】导出选区（m4a + 滤镜）");
            sw = Stopwatch.StartNew();
            f.ProbeClickExport();
            bool disabledDuringExport = !f.ProbeFormatControlEnabled && !f.ProbeFadeEnabled &&
                                        !f.ProbeLowCutControlEnabled && !f.ProbeExportEnabled;
            while (f.ProbeBusy && sw.ElapsedMilliseconds < 300000) { Application.DoEvents(); Thread.Sleep(40); }
            Pump(600);
            sb.AppendLine("  耗时: " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " 秒");
            sb.AppendLine("  状态: " + f.ProbeExportStatus);
            string file = f.ProbeOutFile;
            sb.AppendLine("  结果文件: " + (file == null ? "<无>" : file));
            bool exists = file != null && File.Exists(file);
            sb.AppendLine("  文件是否存在: " + exists);
            Check(sb, ref okExtra, disabledDuringExport, "导出进行中禁用格式/滤镜/导出按钮");
            Check(sb, ref okExtra, file != null && file.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase),
                  "导出结果为 .m4a");
            string expLog = f.ProbeLog;
            sb.AppendLine("  导出日志含参数: " + expLog.Contains("导出参数：格式 m4a") +
                          "，滤镜: " + expLog.Contains("滤镜：低切 80Hz / 增益 +3 dB / 响度标准化 -16 LUFS"));
            Check(sb, ref okExtra, expLog.Contains("导出参数：格式 m4a") &&
                                  expLog.Contains("滤镜：低切 80Hz / 增益 +3 dB / 响度标准化 -16 LUFS"),
                  "日志记录 m4a 导出参数与完整滤镜链");
            if (exists)
            {
                double d = Extractor.ProbeDuration(file);
                sb.AppendLine("  输出时长: " + d.ToString("0.00") + " 秒（期望 " + (selB - selA).ToString("0.0") + " 秒）");
                Check(sb, ref okExtra, Math.Abs(d - (selB - selA)) < 0.6,
                      "滤镜导出的输出时长与选区一致");
            }

            // 二次载入回归：验证「上一份试听 WAV 仍被 MCI 播放器占用」时，再次载入不会失败
            string second = args.Length > 6 ? args[6] : null;
            bool ok2 = true;
            if (second != null)
            {
                sb.AppendLine("【第 4 步】二次载入（回归：旧试听文件被占用时不应失败）");
                sb.AppendLine("  来源: " + second);
                f.ProbeFill(second, outDir, quality);
                Stopwatch sw2 = Stopwatch.StartNew();
                f.ProbeClickDownload();
                while (f.ProbeBusy && sw2.ElapsedMilliseconds < 300000) { Application.DoEvents(); Thread.Sleep(40); }
                Pump(600);
                sb.AppendLine("  耗时: " + (sw2.ElapsedMilliseconds / 1000.0).ToString("0.0") + " 秒");
                sb.AppendLine("  状态: " + f.ProbeDownStatus);
                sb.AppendLine("  音频总时长: " + f.ProbeDuration.ToString("0.00") + " 秒");
                sb.AppendLine("  试听可用: " + f.ProbePlayEnabled);
                ok2 = f.ProbeDuration > 0.05;
                sb.AppendLine("  二次载入: " + (ok2 ? "通过" : "失败"));
            }

            // 隐藏手势（真实 ProcessCmdKey 路径）：两次 ↓ 不应显示；其他键打断；三次 ↓ 显示
            sb.AppendLine("【隐藏手势】");
            bool v0 = f.ProbeVideoButtonVisible;
            f.ProbeKey(Keys.Down);
            f.ProbeKey(Keys.Down);
            Pump(50);
            bool v2 = f.ProbeVideoButtonVisible;
            f.ProbeKey(Keys.Up);
            f.ProbeKey(Keys.Down);
            f.ProbeKey(Keys.Down);
            Pump(50);
            bool vAfterUp = f.ProbeVideoButtonVisible;
            f.ProbeKey(Keys.Down);
            Pump(50);
            bool v3 = f.ProbeVideoButtonVisible;
            sb.AppendLine("  初始=" + v0 + " 两次↓=" + v2 + " 打断后两次↓=" + vAfterUp + " 连续三次↓=" + v3);
            Check(sb, ref okExtra, !v0 && !v2 && !vAfterUp && v3, "连按三次 ↓ 显示下载视频按钮（其他键打断重置）");

            sb.AppendLine("--- 日志 ---");
            sb.AppendLine(f.ProbeLog);

            if (png != null) { Save(f, png, report: sb); }
            f.Close();
            Emit(sb.ToString(), png);
            return (exists && ok2 && okExtra) ? 0 : 1;
        }

        private static void Check(StringBuilder sb, ref bool ok, bool cond, string label)
        {
            if (!cond) { ok = false; }
            sb.AppendLine("  检查[" + (cond ? "通过" : "失败") + "] " + label);
        }

        // 运行时主题切换自检：模拟系统广播 WM_SETTINGCHANGE
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public static int RunThemeTest(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string png = OptArg(args, 1);
            StringBuilder sb = new StringBuilder();
            bool ok = true;

            // 1) 单主题：系统深浅色与旧 light|dark 参数都不再影响调色板
            bool? saved = Theme.Force;
            Theme.Force = null;
            Theme baseT = Theme.Current();
            Theme.Force = false;
            Theme light = Theme.Current();
            Theme.Force = true;
            Theme dark = Theme.Current();
            Theme.Force = saved;
            bool single = baseT.FormBack == light.FormBack && light.FormBack == dark.FormBack &&
                          baseT.WaveBack == dark.WaveBack && baseT.Text == dark.Text;
            sb.AppendLine("单主题（不随系统/强制参数变化）: " + (single ? "是" : "否"));
            if (!single) { ok = false; }

            // 2) 对比度（WCAG 2.x 相对亮度）
            Theme t = Theme.Current();
            CheckContrast(sb, ref ok, "面板文字 / 卡其面板", t.Text, Kx9.Panel, 4.5);
            CheckContrast(sb, ref ok, "弱化文字 / 卡其面板", t.Muted, Kx9.Panel, 2.5);
            CheckContrast(sb, ref ok, "琥珀强调 / 液晶底", t.Accent, Kx9.Display, 4.5);
            CheckContrast(sb, ref ok, "液晶文字 / 液晶底", Kx9.DisplayText, Kx9.Display, 4.5);
            CheckContrast(sb, ref ok, "墨线 / 走纸", Kx9.Ink, Kx9.Paper, 4.5);
            CheckContrast(sb, ref ok, "键帽文字 / 键帽", Kx9.KeyText, Kx9.KeyBack, 4.5);
            CheckContrast(sb, ref ok, "红键文字 / 红键", Color.FromArgb(255, 240, 220), Kx9.PlayRed, 3.0);

            // 3) 资源完整性：主窗体渲染到内存位图，并确认 KX-9 自绘部件已就位
            MainForm f = new MainForm();
            f.Silent = true;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.ShowInTaskbar = false;
            f.Show();
            Pump(1200);
            int panels = 0, keys = 0, displays = 0;
            CountKx(f, ref panels, ref keys, ref displays);
            sb.AppendLine("界面部件: canvas=" + panels + "  输入控件=" + keys + "  波形=" + displays);
            if (panels < 1 || keys < 8 || displays < 1)
            {
                sb.AppendLine("  !! KX-9 部件数量不足");
                ok = false;
            }
            try
            {
                using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    sb.AppendLine("窗体离屏渲染: 成功 " + bmp.Width + " x " + bmp.Height);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("窗体离屏渲染: 失败 " + ex.Message);
                ok = false;
            }
            if (png != null) { Save(f, png, sb); }
            f.Close();
            sb.AppendLine("主题自检: " + (ok ? "全部通过" : "存在失败项"));
            Emit(sb.ToString(), png);
            return ok ? 0 : 1;
        }

        private static void CheckContrast(StringBuilder sb, ref bool ok, string label,
                                          Color fg, Color bg, double minRatio)
        {
            double ratio = Contrast(fg, bg);
            bool pass = ratio >= minRatio;
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "对比度 {0}: {1:0.00} : 1（要求 ≥ {2:0.0}）{3}",
                label, ratio, minRatio, pass ? "" : "  !! 不达标"));
            if (!pass) { ok = false; }
        }

        /// <summary>WCAG 相对亮度与对比度。</summary>
        private static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        private static double Luminance(Color c)
        {
            double r = Channel(c.R), g = Channel(c.G), b = Channel(c.B);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        private static double Channel(int v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        private static void CountKx(Control root, ref int panels, ref int keys, ref int displays)
        {
            if (root is KxCanvas) { panels++; }
            if (root is TextBox || root is ComboBox || root is NumericUpDown || root is CheckBox) { keys++; }
            if (root is WaveformView) { displays++; }
            foreach (Control c in root.Controls) { CountKx(c, ref panels, ref keys, ref displays); }
        }

        private static string C(Color c) { return c.R + "," + c.G + "," + c.B; }

        private static Control FindTagged(Control root, string tag)
        {
            if (Convert.ToString(root.Tag) == tag) { return root; }
            foreach (Control c in root.Controls)
            {
                Control r = FindTagged(c, tag);
                if (r != null) { return r; }
            }
            return null;
        }

        private static int ParseInt(string s, int def)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static void Save(Form f, string png, StringBuilder report)
        {
            try
            {
                using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                }
                if (report != null) { report.AppendLine("截图已保存: " + png); }
            }
            catch (Exception e) { if (report != null) { report.AppendLine("截图失败: " + e.Message); } }
        }

        /// <summary>
        /// 取可选路径参数：空串/空白按「未提供」处理。
        /// 否则 `--uiauto ... "" ""` 这种调用会写出 ".txt" 这类怪文件。
        /// </summary>
        private static string OptArg(string[] args, int index)
        {
            if (args.Length <= index) { return null; }
            string s = args[index];
            if (s == null) { return null; }
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        private static void Emit(string text, string png)
        {
            try
            {
                string path = string.IsNullOrEmpty(png) ? "ui.txt" : png + ".txt";
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception) { }
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch (Exception) { }
            Console.Write(text);
        }

        private static void Pump(int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                Thread.Sleep(25);
            }
        }

        private static void Snapshot(Form f, string title, StringBuilder sb)
        {
            float dpi = 96f;
            try { using (Graphics g = f.CreateGraphics()) { dpi = g.DpiX; } }
            catch (Exception) { }
            sb.AppendLine("=== " + title + " ===  font=" + f.Font.Name + "  dpi=" + dpi);
            foreach (Control top in f.Controls)
            {
                ScrollableControl sc = top as ScrollableControl;
                if (sc != null && sc.AutoScroll)
                {
                    sb.AppendLine("  [scroll] AutoScrollPosition=" + sc.AutoScrollPosition +
                                  " DisplayRectangle=" + sc.DisplayRectangle +
                                  " ClientSize=" + sc.ClientSize);
                }
            }
            foreach (Control top in f.Controls)
            {
                _layoutBad += SnapshotControl(top, f.ClientRectangle, sb);
            }
            sb.AppendLine(_layoutBad == 0 ? "检查结果: 全部通过（无越界/无重叠）" : ("检查结果: 发现 " + _layoutBad + " 处越界/重叠"));
            sb.AppendLine();
        }

        private static int SnapshotControl(Control c, Rectangle bounds, StringBuilder sb)
        {
            int bad = 0;
            Rectangle r = c.Bounds;
            bool scrollParent = c.Parent is ScrollableControl && ((ScrollableControl)c.Parent).AutoScroll;
            // 可滚动容器里允许超出可视区（滚动可达），只要求左上角不越界
            bool inside = scrollParent
                ? (r.Left >= 0 && r.Top >= 0)
                : (r.Left >= 0 && r.Top >= 0 && r.Right <= bounds.Width && r.Bottom <= bounds.Height);
            if (!inside) { bad++; }
            string text = c.Text == null ? "" : c.Text.Replace("\r", " ").Replace("\n", " ");
            if (text.Length > 26) { text = text.Substring(0, 26) + "…"; }
            sb.AppendFormat("{0}{1} {2,-26} [{3,4},{4,4},{5,4},{6,4}] enabled={7,-5} inside={8}",
                c.Parent is GroupBox ? "   └ " : "",
                c.GetType().Name, text, r.X, r.Y, r.Width, r.Height, c.Enabled, inside ? "yes" : "NO");
            sb.AppendLine();
            if (c.Controls.Count > 0 && !(c is UpDownBase) && !(c is ComboBox) && !(c is TextBoxBase))
            {
                foreach (Control kid in c.Controls)
                {
                    bad += SnapshotControl(kid, c.ClientRectangle, sb);
                }
            }
            Control[] kids = new Control[c.Controls.Count];
            c.Controls.CopyTo(kids, 0);
            for (int i = 0; i < kids.Length; i++)
            {
                for (int j = i + 1; j < kids.Length; j++)
                {
                    if (kids[i] is Label && kids[j] is Label) { continue; }
                    // 数值框摇杆是故意盖在系统上下箭头上的自绘子控件，不算布局重叠
                    if (kids[i] is KxRocker || kids[j] is KxRocker) { continue; }
                    if (kids[i].Bounds.IntersectsWith(kids[j].Bounds))
                    {
                        bad++;
                        sb.AppendLine("   !! 重叠(" + c.Text + "): " + kids[i].Text + " <-> " + kids[j].Text);
                    }
                }
            }
            return bad;
        }
    }
}
