using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    /// <summary>
    /// 本地自检模式（隐藏入口）：--selftest [--media] [--selftest-out 报告路径]
    /// 默认只跑纯逻辑用例（不依赖内置组件、不需要网络）；--media 追加媒体链路用例。
    /// </summary>
    internal static class SelfTest
    {
        private static readonly List<string> Failures = new List<string>();
        private static int _passed;
        private static int _failed;

        public static int Run(string[] args)
        {
            Cli.PrepareConsole();
            Failures.Clear();
            _passed = 0;
            _failed = 0;
            bool media = HasFlag(args, "--media");
            string reportPath = OptVal(args, "--selftest-out");
            StringBuilder report = new StringBuilder();
            report.AppendLine("MediaAudioExtractor v" + Program.AppVersion + " --selftest" +
                              (media ? " --media" : ""));

            // ---------------- 纯逻辑：命令行转义 ----------------
            RunCase(report, "CmdLine.Quote", delegate
            {
                Eq("\"\"", CmdLine.Quote(null), "null");
                Eq("\"\"", CmdLine.Quote(""), "空串");
                Eq("\"a b\"", CmdLine.Quote("a b"), "空格");
                Eq("\"中文 路径\"", CmdLine.Quote("中文 路径"), "中文路径");
                Eq("\"\\\"\"", CmdLine.Quote("\""), "单个双引号");
                Eq("\"a\\\\\\\"b\"", CmdLine.Quote("a\\\"b"), "引号前反斜杠翻倍");
                Eq("\"C:\\dir\\\\\"", CmdLine.Quote("C:\\dir\\"), "结尾反斜杠翻倍");
            });

            // ---------------- 纯逻辑：格式化 ----------------
            RunCase(report, "Fmt.Clock / Fmt.Num", delegate
            {
                Eq("00:02.3", Fmt.Clock(2.3), "2.3");
                Eq("01:00.0", Fmt.Clock(59.99), "59.99");
                Eq("60:00.0", Fmt.Clock(3599.96), "3599.96");
                Eq("00:00.0", Fmt.Clock(0), "0");
                Eq("00:00.0", Fmt.Clock(-5), "负数");
                Eq("00:01.5", Fmt.Clock(1.45), "1.45 四舍五入");
                Eq("192", Fmt.Num(192), "整数");
                Eq("15.5", Fmt.Num(15.5), "一位小数");
                Eq("0.25", Fmt.Num(0.25), "两位小数");
            });

            // ---------------- 纯逻辑：选区最短时长边界 ----------------
            RunCase(report, "Limits.MinClipSeconds", delegate
            {
                Eq("0.05", Limits.MinClipSeconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), "常量");
                True(Limits.IsValidClipDuration(0.05), "0.05 应有效");
                True(!Limits.IsValidClipDuration(0.049), "0.049 应拒绝");
                True(!Limits.IsValidClipDuration(0), "0 应拒绝");
                True(!Limits.IsValidClipDuration(-1), "负数应拒绝");
            });

            // ---------------- 纯逻辑：命名 ----------------
            RunCase(report, "Naming", delegate
            {
                Eq("a_b", Naming.SanitizeName("a/b"), "非法字符");
                Eq("", Naming.SanitizeName("..."), "仅点号");
                Eq("_CON", Naming.SanitizeName("CON"), "保留名 CON");
                Eq("_nul", Naming.SanitizeName("nul"), "保留名 NUL 小写");
                True(Naming.IsReservedName("com1.txt"), "COM1.txt 是保留名");
                True(!Naming.IsReservedName("console"), "console 不是保留名");
                Eq("abc", Naming.PrepareBaseName("abc.mp3", "mp3", "audio"), "剥离重复扩展名");
                Eq("abc", Naming.PrepareBaseName("abc.MP3", ".mp3", "audio"), "大小写不敏感剥离扩展名");
                Eq("audio", Naming.PrepareBaseName("   ", "mp3", "audio"), "空名回退");
                Eq("audio.m4a", Naming.ExportFileName("", "", ".m4a", 120, "audio"), "空标题回退 audio");
                Eq("abc.mp3", Naming.ExportFileName("abc", "", "mp3", 120, "audio"), "扩展名补点");
                string longName = Naming.ExportFileName(new string('长', 300), "_0s-15s", ".flac", 120, "audio");
                True(longName.Length <= 120, "总长度受限: " + longName.Length);
                True(longName.EndsWith("_0s-15s.flac", StringComparison.Ordinal), "保留后缀与扩展名");
                Eq("_完整音频", Naming.BuildSuffix(0, 0), "完整音频后缀");
                Eq("_0s-15s", Naming.BuildSuffix(0, 15), "0s-15s 后缀");
                Eq("_3.5s-8s", Naming.BuildSuffix(3.5, 4.5), "小数后缀");
                Eq("audio.mp3", Path.GetFileName(Naming.UniquePath(Path.Combine(Path.GetTempPath(), "不存在的目录_mae", "audio.mp3"))), "唯一路径原样");
            });

            // ---------------- 纯逻辑：输入解析 / URL 整理 ----------------
            RunCase(report, "SourceInput.Unc", delegate
            {
                True(SourceInput.IsUncPath(@"\\host\share"), @"\\host\share");
                True(SourceInput.IsUncPath("//host/share/a.mp3"), "//host/share");
                True(SourceInput.IsUncPath(@"\\?\UNC\host\share\a"), @"\\?\UNC");
                True(SourceInput.IsUncPath(@"\??\UNC\host\share\a"), @"\??\UNC");
                True(SourceInput.IsUncPath("  \"\\\\host\\share\"  "), "带引号 UNC");
                True(!SourceInput.IsUncPath(@"C:\Music\a.mp3"), "本地盘符");
                True(!SourceInput.IsUncPath(@"\\?\C:\Music\a.mp3"), @"\\?\C:");
                True(!SourceInput.IsUncPath(@"https://example.com/a"), "网址");
                True(SourceInput.ResolveLocalFile(@"\\host\share\a.mp3") == null, "UNC 不是本地文件");
            });

            RunCase(report, "SourceInput.Url", delegate
            {
                Eq("https://www.bilibili.com/video/BV1xx411c7mD?p=2",
                   SourceInput.ExtractUrl("【标题】https://www.bilibili.com/video/BV1xx411c7mD?p=2，快来看）"), "中文包裹与尾部标点");
                Eq("https://b23.tv/abc", SourceInput.ExtractUrl("看这个 https://b23.tv/abc。"), "短链尾部句号");
                Eq("https://example.com/a(b)", SourceInput.ExtractUrl("(见 https://example.com/a(b))"), "成对括号保留");
                Eq("https://www.bilibili.com/video/BV1xx411c7mD/",
                   SourceInput.NormalizeMediaUrl("BV1xx411c7mD"), "裸 BV");
                Eq("https://www.bilibili.com/video/av170001/",
                   SourceInput.NormalizeMediaUrl("av170001"), "裸 av");
                Eq("https://www.bilibili.com/video/BV1xx411c7mD?p=2&vd_source=abc",
                   SourceInput.NormalizeMediaUrl("https://www.bilibili.com/zh-Hans/video/BV1xx411c7mD?p=2&vd_source=abc"),
                   "去语言段保留 query");
                Eq("https://example.com/watch?q=BV1xx411c7mD",
                   SourceInput.NormalizeMediaUrl("https://example.com/watch?q=BV1xx411c7mD"),
                   "非 B 站链接内的 BV 不改写");
                Eq("https://www.bilibili.com/video/BV1xx411c7mD",
                   SourceInput.NormalizeMediaUrl("【分享】https://www.bilibili.com/video/BV1xx411c7mD，"), "分享文案整理");
                True(SourceInput.NormalizeMediaUrl("not a url") == null, "纯文本拒绝");
                True(!SourceInput.IsSafeUrl("https://example.com/a\"b"), "含双引号拒绝");
                True(!SourceInput.IsSafeUrl("https://example.com/a b"), "含空白拒绝");
                True(!SourceInput.IsSafeUrl("https://example.com/a\nb"), "含控制字符拒绝");
                True(!SourceInput.IsSafeUrl("file:///C:/a.mp3"), "非 http(s) 拒绝");
                True(SourceInput.IsSafeUrl("https://example.com/a?x=1&y=%20"), "合法 query 通过");

                ResolvedSource bad = SourceInput.Resolve(@"\\host\share\a.mp3");
                True(bad.Error != null && bad.LocalPath == null && bad.Url == null, "Resolve 拒绝 UNC");
                ResolvedSource txt = SourceInput.Resolve("这不是网址也不是文件");
                True(txt.Error != null, "Resolve 拒绝纯文本");
                ResolvedSource url = SourceInput.Resolve("【标题】https://b23.tv/abc，");
                True(url.Url == "https://b23.tv/abc" && url.Error == null, "Resolve 整理分享网址");
            });

            // ---------------- 纯逻辑：PickMediaFile 过滤 ----------------
            RunCase(report, "Extractor.PickMediaFile", delegate
            {
                string dir = NewTempDir();
                try
                {
                    File.WriteAllBytes(Path.Combine(dir, "preview-1.wav"), new byte[100000]);
                    File.WriteAllBytes(Path.Combine(dir, "export-abc.mp3"), new byte[100000]);
                    File.WriteAllBytes(Path.Combine(dir, "output.mp3"), new byte[100000]);
                    File.WriteAllBytes(Path.Combine(dir, ".lock"), new byte[10]);
                    File.WriteAllBytes(Path.Combine(dir, "title.txt"), new byte[100]);
                    File.WriteAllBytes(Path.Combine(dir, "media.webm.part"), new byte[100000]);
                    File.WriteAllBytes(Path.Combine(dir, "media.ytdl"), new byte[100000]);
                    File.WriteAllBytes(Path.Combine(dir, "big.tmp"), new byte[100000]);
                    File.WriteAllBytes(Path.Combine(dir, "cover.jpg"), new byte[100000]);
                    string real = Path.Combine(dir, "media.m4a");
                    File.WriteAllBytes(real, new byte[2048]);
                    Eq(real, Extractor.PickMediaFile(dir), "忽略缓存/临时/非媒体文件");
                    File.WriteAllBytes(Path.Combine(dir, "old.flac"), new byte[4000]);
                    File.Delete(real);
                    Eq(Path.Combine(dir, "old.flac"), Extractor.PickMediaFile(dir), "无候选媒体时选有效扩展名");
                    Directory.Delete(dir, true);
                    True(Extractor.PickMediaFile(dir) == null, "目录缺失返回 null");
                }
                finally
                {
                    try { if (Directory.Exists(dir)) { Directory.Delete(dir, true); } } catch (Exception) { }
                }
            });

            // ---------------- 纯逻辑：PeakReader ----------------
            RunCase(report, "PeakReader 绝对振幅/区间/失败标志", delegate
            {
                string dir = NewTempDir();
                try
                {
                    string mono = Path.Combine(dir, "mono.wav");
                    const int rate = 8000;
                    short[] data = new short[rate];   // 1 秒
                    for (int i = 0; i < rate; i++) { data[i] = 16384; }      // 前半段 0.5
                    for (int i = rate / 2; i < rate; i++) { data[i] = 4096; } // 后半段 0.125
                    WriteWav(mono, rate, 1, data);

                    double sec;
                    bool ok;
                    float[] full = PeakReader.ReadPeaksFromWav(mono, 100, out sec, out ok);
                    True(ok, "整段读取 ok");
                    True(Math.Abs(sec - 1.0) < 0.001, "时长 1.0");
                    True(Math.Abs(full[10] - 0.5f) < 1e-4, "前半段 0.5: " + full[10]);
                    True(Math.Abs(full[80] - 0.125f) < 1e-4, "后半段绝对振幅 0.125 不归一化: " + full[80]);

                    double sec2;
                    bool ok2;
                    float[] part = PeakReader.ReadPeaksRange(mono, 0.5, 1.0, 20, out sec2, out ok2);
                    True(ok2 && part.Length == 20, "区间读取 ok");
                    True(Math.Abs(part[10] - 0.125f) < 1e-4, "区间读取同为绝对振幅 0.125: " + part[10]);

                    double sec3;
                    bool ok3;
                    PeakReader.ReadPeaksFromWav(Path.Combine(dir, "missing.wav"), 20, out sec3, out ok3);
                    True(!ok3, "缺失文件 ok=false");

                    string stereo = Path.Combine(dir, "stereo.wav");
                    short[] st = new short[rate * 2];
                    for (int i = 0; i < rate; i++)
                    {
                        st[i * 2] = 8192;          // 左 0.25
                        st[i * 2 + 1] = -16384;    // 右 -0.5
                    }
                    WriteWav(stereo, rate, 2, st);
                    double sec4;
                    bool ok4;
                    float[] sp = PeakReader.ReadPeaksFromWav(stereo, 20, out sec4, out ok4);
                    True(ok4, "立体声读取 ok");
                    True(Math.Abs(sp[5] - 0.5f) < 1e-4, "立体声取声道最大绝对值 0.5: " + sp[5]);
                }
                finally
                {
                    try { if (Directory.Exists(dir)) { Directory.Delete(dir, true); } } catch (Exception) { }
                }
            });

            // ---------------- 纯逻辑：连按三次 ↓ 手势时间窗口 ----------------
            RunCase(report, "DownGesture 窗口/重复键/打断", delegate
            {
                DownGesture g = new DownGesture();
                True(!g.Press(0, false), "第 1 次不触发");
                True(!g.Press(500, false), "第 2 次不触发");
                True(g.Press(1500, false), "1.5 秒窗口内第 3 次触发");
                True(g.Revealed, "解锁状态");
                True(!g.Press(1600, false), "解锁后只返回一次");

                DownGesture rep = new DownGesture();
                True(!rep.Press(0, false), "按住首击计数");
                True(!rep.Press(100, true), "自动重复不计入");
                True(!rep.Press(200, true), "自动重复不推进计时");
                True(rep.Count == 1, "重复键后计数仍为 1: " + rep.Count);
                // 自动重复之后（超过窗口）重新按：应与上次有效按键间隔 1600 > 1500 被重置
                True(!rep.Press(1600, false), "超时重置不触发");
                True(rep.Count == 1, "超时后重新从 1 计: " + rep.Count);

                DownGesture brk = new DownGesture();
                True(!brk.Press(0, false), "1");
                True(!brk.Press(300, false), "2");
                brk.OtherKey();
                True(brk.Count == 0, "其他键打断清零");
                True(!brk.Press(400, false), "打断后重新 1");
                True(!brk.Press(600, false), "重新 2");
                True(brk.Press(800, false), "重新第 3 次触发");

                DownGesture outWin = new DownGesture();
                True(!outWin.Press(0, false), "a");
                True(!outWin.Press(1000, false), "b");
                True(!outWin.Press(2501, false), "b 到 c 超过 1500ms 重置，不触发");
                True(outWin.Count == 1, "超窗口后计数为 1: " + outWin.Count);
            });

            // ---------------- 纯逻辑：0.1 秒统一取整 / 数值框边界 ----------------
            RunCase(report, "Fmt.Tenths / SetNumValue 边界", delegate
            {
                Eq("1.5", Fmt.One(1.45), "1.45 四舍五入到一位小数");
                Eq("1.4", Fmt.One(1.44), "1.44");
                Eq("0.0", Fmt.One(double.NaN), "NaN");
                Eq(1.5, Fmt.Tenths(1.45), "Tenths 1.45");
                Eq(0.0, Fmt.Tenths(double.PositiveInfinity), "Infinity");

                using (NumericUpDown nu = new NumericUpDown())
                {
                    nu.DecimalPlaces = 1;
                    nu.Minimum = 0;
                    nu.Maximum = 6.0m;
                    MainForm.SetNumValue(nu, 6.04);
                    Eq(6.0m, nu.Value, "接近上限 6.04 钳位到 6.0 不抛异常");
                    MainForm.SetNumValue(nu, 99999);
                    Eq(6.0m, nu.Value, "超大值钳位");
                    MainForm.SetNumValue(nu, -5);
                    Eq(0.0m, nu.Value, "负值钳位下限");
                    MainForm.SetNumValue(nu, 1.45);
                    Eq(1.5m, nu.Value, "1.45→1.5");
                    MainForm.SetNumValue(nu, double.NaN);
                    Eq(0.0m, nu.Value, "NaN 回退 0");
                    MainForm.SetNumValue(nu, 1e30);
                    Eq(6.0m, nu.Value, "1e30 不溢出");
                }
            });

            // ---------------- 纯逻辑：刻度尺步长与标签 ----------------
            RunCase(report, "WaveformView.NiceStep / TickLabel", delegate
            {
                Eq(0.1, WaveformView.NiceStep(0.8, 900), "亚秒档 0.1");
                Eq(0.2, WaveformView.NiceStep(2.0, 900), "0.2 档");
                Eq(0.5, WaveformView.NiceStep(4.0, 900), "0.5 档");
                Eq(60.0, WaveformView.NiceStep(600, 900), "分钟档");
                Eq("00:00.2", WaveformView.TickLabel(0.2, 0.1), "亚秒标签显示 0.1s 精度");
                Eq("01:05", WaveformView.TickLabel(65, 10), "整秒标签");
            });

            // ---------------- 纯逻辑：取消检查 ----------------
            RunCase(report, "CancellationToken 预取消", delegate
            {
                CancellationTokenSource cts = new CancellationTokenSource();
                cts.Cancel();
                bool threw = false;
                string tmpOut = Path.Combine(Path.GetTempPath(), "mae-selftest-never");
                try
                {
                    new Extractor().CutLocalFile("nonexistent.wav", 0, 10, "mp3", tmpOut, "x", cts.Token);
                }
                catch (OperationCanceledException) { threw = true; }
                True(threw, "预取消应抛 OperationCanceledException");
                True(!Directory.Exists(tmpOut), "取消时不应创建输出目录/工作区");
                cts.Dispose();
            });

            // ---------------- 纯逻辑：Workspace 生命周期 ----------------
            RunCase(report, "Workspace 创建/清理/保留", delegate
            {
                Workspace ws = Workspace.CreateExport();
                string dir = ws.Dir;
                True(Directory.Exists(dir), "创建目录");
                True(File.Exists(Path.Combine(dir, ".lock")), "独占锁文件");
                ws.Dispose();
                True(!Directory.Exists(dir), "Dispose 清理目录");

                Workspace keep = Workspace.Create("selftest", true);
                string kdir = keep.Dir;
                keep.Dispose();
                True(Directory.Exists(kdir), "Keep=true 保留目录");
                try { Directory.Delete(kdir, true); } catch (Exception) { }
            });

            // ---------------- 媒体链路（--media） ----------------
            if (media)
            {
                RunCase(report, "媒体：内置组件与 ffmpeg", delegate
                {
                    Tools.Ensure();
                    True(File.Exists(Tools.FfmpegPath), "ffmpeg 存在");
                    True(File.Exists(Tools.YtDlpPath), "yt-dlp 存在");
                    Eq(Tools.YtDlpSha256ForTest, Tools.Sha256File(Tools.YtDlpPath), "yt-dlp SHA-256");
                    Eq(Tools.FfmpegSha256ForTest, Tools.Sha256File(Tools.FfmpegPath), "ffmpeg SHA-256");
                });
            }

            string text = report.ToString() + "通过 " + _passed + " / " + (_passed + _failed) +
                          (_failed == 0 ? "（全部通过）" : "（失败 " + _failed + "）") + Environment.NewLine;
            if (Failures.Count > 0)
            {
                text += "失败列表：" + Environment.NewLine;
                for (int i = 0; i < Failures.Count; i++) { text += "  - " + Failures[i] + Environment.NewLine; }
            }
            try { Console.Write(text); } catch (Exception) { }
            if (!string.IsNullOrEmpty(reportPath))
            {
                try { File.WriteAllText(reportPath, text, new UTF8Encoding(false)); }
                catch (Exception) { }
            }
            return _failed == 0 ? 0 : 1;
        }

        // 媒体用例需要访问 Tools 内部的期望哈希；通过只读访问器暴露，避免复制常量。
        // （Tools 内部新增两个 internal 只读属性，见 Tools.cs。）

        private static void RunCase(StringBuilder report, string name, Action body)
        {
            try
            {
                body();
                _passed++;
                report.AppendLine("  [PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Failures.Add(name + ": " + ex.Message);
                report.AppendLine("  [FAIL] " + name + ": " + ex.Message);
            }
        }

        private static void Eq(string expect, string actual, string label)
        {
            if (!string.Equals(expect, actual, StringComparison.Ordinal))
            {
                throw new Exception(label + " 期望 [" + expect + "] 实际 [" + actual + "]");
            }
        }

        private static void Eq(double expect, double actual, string label)
        {
            if (double.IsNaN(actual) || Math.Abs(expect - actual) > 1e-9)
            {
                throw new Exception(label + " 期望 [" + expect + "] 实际 [" + actual + "]");
            }
        }

        private static void Eq(decimal expect, decimal actual, string label)
        {
            if (expect != actual)
            {
                throw new Exception(label + " 期望 [" + expect + "] 实际 [" + actual + "]");
            }
        }

        private static void True(bool cond, string label)
        {
            if (!cond) { throw new Exception(label); }
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        private static string OptVal(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    string v = args[i + 1];
                    return string.IsNullOrEmpty(v) ? null : v;
                }
            }
            return null;
        }

        private static string NewTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "mae-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void WriteWav(string path, int rate, int channels, short[] samples)
        {
            int dataBytes = samples.Length * 2;
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)channels);
                bw.Write(rate);
                bw.Write(rate * channels * 2);
                bw.Write((short)(channels * 2));
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < samples.Length; i++) { bw.Write(samples[i]); }
            }
        }
    }
}
