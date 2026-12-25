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

            // ---------------- 纯逻辑：RESPONSE 对数频率刻度 ----------------
            RunCase(report, "KxPaint.Response 频率刻度映射", delegate
            {
                True(KxPaint.ResponseTicksHz.Length == 5, "5 个关键刻度");
                Eq("20", KxPaint.ResponseTickLabel(20), "20 Hz 标签");
                Eq("100", KxPaint.ResponseTickLabel(100), "100 Hz 标签");
                Eq("1k", KxPaint.ResponseTickLabel(1000), "1 kHz 标签");
                Eq("5k", KxPaint.ResponseTickLabel(5000), "5 kHz 标签");
                Eq("20k", KxPaint.ResponseTickLabel(20000), "20 kHz 标签");
                Eq(0.0, KxPaint.ResponseT(20), "20 Hz 在左端");
                Eq(1.0, KxPaint.ResponseT(20000), "20 kHz 在右端");
                True(Math.Abs(KxPaint.ResponseT(100) - 0.2330) < 1e-3, "100 Hz 位置");
                True(Math.Abs(KxPaint.ResponseT(1000) - 0.5663) < 1e-3, "1 kHz 位置在中点右侧");
                True(Math.Abs(KxPaint.ResponseT(5000) - 0.7993) < 1e-3, "5 kHz 位置");
                double prev = 0;
                for (int i = 0; i < SpectrumTap.Bands; i++)
                {
                    double hz = KxPaint.ResponseBandCenterHz(i);
                    double t = KxPaint.ResponseT(hz);
                    True(hz > prev, "频段中心频率递增 #" + i);
                    True(t >= 0 && t <= 1, "频段位置在 0..1 #" + i);
                    prev = hz;
                }
                True(KxPaint.ResponseBandCenterHz(0) > SpectrumTap.BandLowHz, "首段中心高于 20 Hz");
                True(KxPaint.ResponseBandCenterHz(SpectrumTap.Bands - 1) < SpectrumTap.BandHighHz, "末段中心低于 20 kHz");
            });

            // ---------------- 纯逻辑：格式表 / 导出参数校验 ----------------
            RunCase(report, "AudioFormats 统一格式表", delegate
            {
                True(AudioFormats.All.Length == 5, "5 种格式");
                True(ReferenceEquals(AudioFormats.Find("MP3"), AudioFormats.All[0]), "大小写不敏感查找");
                True(ReferenceEquals(AudioFormats.Find("  flac "), AudioFormats.All[3]), "首尾空白与精确匹配");
                True(AudioFormats.Find("aac") == null, "不再模糊匹配 aac 前缀");
                True(AudioFormats.Find("wavx") == null, "不再模糊匹配 wav 前缀");
                bool threw = false;
                try { AudioFormats.Require("ogg"); }
                catch (ArgumentException) { threw = true; }
                True(threw, "未知格式 Require 抛 ArgumentException");
                Eq("128 / 192 / 320", AudioFormats.All[0].BitrateChoices(), "mp3 码率选项");
                Eq("128 / 192 / 256", AudioFormats.All[1].BitrateChoices(), "m4a 码率选项");
                True(!AudioFormats.All[2].HasBitrate, "wav 无码率");
                True(!AudioFormats.All[3].HasBitrate, "flac 无码率");
                Eq("64 / 96 / 128 / 160", AudioFormats.All[4].BitrateChoices(), "opus 码率选项");
                Eq("128", AudioFormats.All[4].DefaultBitrate.ToString(), "opus 默认 128");
                Eq("mp3（有损 MP3）", AudioFormats.DisplayNames()[0], "界面显示名");
                True(AudioFormats.UnknownFormatMessage("ogg").Contains("不支持的输出格式"), "未知格式提示明确");
            });

            RunCase(report, "ExportOptions 校验与描述", delegate
            {
                ExportOptions mp3 = ExportOptions.Defaults("mp3");
                Eq("mp3", mp3.Format, "默认格式");
                Eq(192, mp3.BitrateKbps, "mp3 默认码率");
                Eq(192, mp3.EffectiveBitrateKbps, "有效码率");
                True(mp3.UsesBitrate && !mp3.HasFilters, "默认无滤镜");
                mp3.BitrateKbps = 320;
                True(mp3.Validate(5) == null, "mp3 320 有效");
                mp3.BitrateKbps = 256;
                True(mp3.Validate(5) != null, "mp3 256 拒绝");

                ExportOptions m4a = ExportOptions.Defaults("m4a");
                Eq(192, m4a.EffectiveBitrateKbps, "m4a 默认 192");
                m4a.BitrateKbps = 256;
                True(m4a.Validate(5) == null, "m4a 256 有效");
                m4a.BitrateKbps = 320;
                True(m4a.Validate(5) != null, "m4a 320 拒绝");

                ExportOptions wav = ExportOptions.Defaults("wav");
                True(!wav.UsesBitrate && wav.BitrateKbps == 0, "wav 无码率");
                Eq(0, wav.EffectiveBitrateKbps, "wav 有效码率 0");
                wav.BitrateKbps = 192;
                True(wav.Validate(5) != null, "wav 设置码率拒绝");

                ExportOptions flac = ExportOptions.Defaults("flac");
                True(flac.Validate(5) == null && flac.EffectiveBitrateKbps == 0, "flac 无损有效");

                ExportOptions opus = ExportOptions.Defaults("opus");
                Eq(128, opus.EffectiveBitrateKbps, "opus 默认 128");
                opus.BitrateKbps = 160;
                True(opus.Validate(5) == null, "opus 160 有效");
                opus.BitrateKbps = 192;
                True(opus.Validate(5) != null, "opus 192 拒绝");

                ExportOptions bad = ExportOptions.Defaults("ogg");
                True(bad.Validate(5) != null && bad.Validate(5).Contains("不支持的输出格式"), "未知格式拒绝");

                ExportOptions gain = ExportOptions.Defaults("mp3");
                gain.GainDb = 24;
                True(gain.Validate(5) == null, "增益 +24 边界");
                gain.GainDb = -24;
                True(gain.Validate(5) == null, "增益 -24 边界");
                gain.GainDb = 24.1;
                True(gain.Validate(5) != null, "增益超上限拒绝");
                gain.GainDb = double.NaN;
                True(gain.Validate(5) != null, "增益 NaN 拒绝");
                gain.GainDb = double.PositiveInfinity;
                True(gain.Validate(5) != null, "增益 Infinity 拒绝");

                ExportOptions fade = ExportOptions.Defaults("mp3");
                fade.FadeInSec = 2;
                fade.FadeOutSec = 3;
                True(fade.Validate(5) == null, "淡入+淡出=时长 边界有效");
                True(fade.Validate(4.9) != null, "淡入+淡出超过时长拒绝");
                fade.FadeInSec = 30;
                fade.FadeOutSec = 0;
                True(fade.Validate(30) == null, "淡入 30 秒边界有效");
                True(fade.Validate(29.9) != null, "淡入超过时长拒绝");
                fade.FadeInSec = 30.1;
                True(fade.Validate(60) != null, "淡入超过 30 秒拒绝");
                fade.FadeInSec = -0.1;
                fade.FadeOutSec = 0;
                True(fade.Validate(5) != null, "淡入负数拒绝");
                fade.FadeInSec = 0;
                fade.FadeOutSec = 30.1;
                True(fade.Validate(60) != null, "淡出超过 30 秒拒绝");
                fade.FadeOutSec = -1;
                True(fade.Validate(60) != null, "淡出负数拒绝");

                ExportOptions all = ExportOptions.Defaults("m4a");
                all.LowCut = true;
                all.GainDb = 3;
                all.Loudnorm = true;
                all.FadeInSec = 1.5;
                all.FadeOutSec = 2;
                True(all.HasFilters, "任一滤镜启用");
                Eq("低切 80Hz / 增益 +3 dB / 响度标准化 -16 LUFS / 淡入 1.5 秒 / 淡出 2 秒",
                   all.DescribeFilters(), "滤镜摘要");
                Eq("无", ExportOptions.Defaults("mp3").DescribeFilters(), "无滤镜摘要");
            });

            // ---------------- 纯逻辑：FfmpegArgs 组合 ----------------
            RunCase(report, "FfmpegArgs 格式/码率矩阵", delegate
            {
                string dst = "C:\\out\\clip.bin";
                ExportOptions mp3 = ExportOptions.Defaults("mp3");
                string a = FfmpegArgs.Build("C:\\in\\a.wav", dst, mp3, 1, 2, 2);
                True(a.Contains("-c:a libmp3lame -b:a 192k"), "mp3 默认 192k");
                True(!a.Contains("-ar 48000") && !a.Contains("-af "), "无滤镜不重采样");
                mp3.BitrateKbps = 128;
                True(FfmpegArgs.Build("a.wav", dst, mp3, 0, 2, 2).Contains("-b:a 128k"), "mp3 128k");
                mp3.BitrateKbps = 320;
                True(FfmpegArgs.Build("a.wav", dst, mp3, 0, 2, 2).Contains("-b:a 320k"), "mp3 320k");

                ExportOptions wav = ExportOptions.Defaults("wav");
                string w = FfmpegArgs.Build("a.wav", dst, wav, 0, 2, 2);
                True(w.Contains("-c:a pcm_s16le") && !w.Contains("-b:a"), "wav 无损 PCM 无码率");
                ExportOptions flac = ExportOptions.Defaults("flac");
                string fl = FfmpegArgs.Build("a.wav", dst, flac, 0, 2, 2);
                True(fl.Contains("-c:a flac") && !fl.Contains("-b:a"), "flac 无损无码率");
                ExportOptions opus = ExportOptions.Defaults("opus");
                True(FfmpegArgs.Build("a.wav", dst, opus, 0, 2, 2).Contains("-c:a libopus -b:a 128k"), "opus 默认 128k");
                opus.BitrateKbps = 64;
                True(FfmpegArgs.Build("a.wav", dst, opus, 0, 2, 2).Contains("-b:a 64k"), "opus 64k");
                opus.BitrateKbps = 160;
                True(FfmpegArgs.Build("a.wav", dst, opus, 0, 2, 2).Contains("-b:a 160k"), "opus 160k");

                ExportOptions m4a = ExportOptions.Defaults("m4a");
                True(FfmpegArgs.UsesM4aCopy("C:\\in\\song.m4a", m4a), ".m4a 无滤镜可直通");
                True(FfmpegArgs.Build("C:\\in\\song.M4A", dst, m4a, 0, 2, 2).Contains("-c:a copy"), ".M4A 大小写直通");
                True(FfmpegArgs.UsesM4aCopy("song.mp4", m4a), ".mp4 无滤镜可直通");
                True(FfmpegArgs.Build("song.mp4", dst, m4a, 0, 2, 2).Contains("-c:a copy"), ".mp4 直通参数");
                True(FfmpegArgs.UsesM4aCopy("song.aac", m4a), ".aac 无滤镜可直通");
                True(FfmpegArgs.Build("song.aac", dst, m4a, 0, 2, 2).Contains("-c:a copy"), ".aac 直通参数");
                True(!FfmpegArgs.UsesM4aCopy("song.mp3", m4a), ".mp3 不可直通");
                string wa = FfmpegArgs.Build("song.wav", dst, m4a, 0, 2, 2);
                True(wa.Contains("-c:a aac -b:a 192k") && !wa.Contains("-c:a copy"), "不兼容源转 AAC");
                m4a.BitrateKbps = 128;
                True(FfmpegArgs.Build("song.mp3", dst, m4a, 0, 2, 2).Contains("-b:a 128k"), "m4a 128k");
                m4a.BitrateKbps = 256;
                True(FfmpegArgs.Build("song.mp3", dst, m4a, 0, 2, 2).Contains("-b:a 256k"), "m4a 256k");

                // 任一滤镜都必须取消 m4a 直通
                m4a.BitrateKbps = 192;
                ExportOptions low = ExportOptions.Defaults("m4a"); low.LowCut = true;
                ExportOptions vol = ExportOptions.Defaults("m4a"); vol.GainDb = 3;
                ExportOptions loud = ExportOptions.Defaults("m4a"); loud.Loudnorm = true;
                ExportOptions fin = ExportOptions.Defaults("m4a"); fin.FadeInSec = 1;
                ExportOptions fout = ExportOptions.Defaults("m4a"); fout.FadeOutSec = 1;
                ExportOptions[] fs = new ExportOptions[] { low, vol, loud, fin, fout };
                for (int i = 0; i < fs.Length; i++)
                {
                    True(!FfmpegArgs.UsesM4aCopy("song.m4a", fs[i]), "有滤镜取消直通 #" + i);
                    string fa = FfmpegArgs.Build("song.m4a", dst, fs[i], 0, 2, 2);
                    True(fa.Contains("-c:a aac -b:a 192k") && !fa.Contains("-c:a copy"), "有滤镜转 AAC #" + i);
                }
                True(loud.FadeInSec == 0 && FfmpegArgs.Build("song.m4a", dst, loud, 0, 2, 2).Contains("-ar 48000"),
                     "loudnorm 重采样 48k");
                True(low.LowCut && !FfmpegArgs.Build("song.m4a", dst, low, 0, 2, 2).Contains("-ar 48000"),
                     "非 loudnorm 不额外重采样");

                // 校验失败时 Build 抛 ArgumentException
                ExportOptions bad = ExportOptions.Defaults("mp3");
                bad.BitrateKbps = 256;
                bool threw = false;
                try { FfmpegArgs.Build("a.wav", dst, bad, 0, 2, 2); }
                catch (ArgumentException) { threw = true; }
                True(threw, "非法码率抛异常");
                ExportOptions badFade = ExportOptions.Defaults("mp3");
                badFade.FadeInSec = 1.5;
                badFade.FadeOutSec = 1.5;
                threw = false;
                try { FfmpegArgs.Build("a.wav", dst, badFade, 0, 2, 2); }
                catch (ArgumentException) { threw = true; }
                True(threw, "淡入淡出超选区抛异常");
            });

            RunCase(report, "FfmpegArgs 滤镜链顺序与淡出时间", delegate
            {
                ExportOptions all = ExportOptions.Defaults("mp3");
                all.BitrateKbps = 320;
                all.LowCut = true;
                all.GainDb = 3;
                all.Loudnorm = true;
                all.FadeInSec = 1.5;
                all.FadeOutSec = 2.5;
                string ffargs = FfmpegArgs.Build("C:\\music\\a b.wav", "C:\\out\\x.mp3", all, 10, 12, 12);
                string expect =
                    "-hide_banner -loglevel error -nostdin -y -ss 10 -t 12 " +
                    "-i \"C:\\music\\a b.wav\" -vn " +
                    "-af \"highpass=f=80,volume=3dB,loudnorm=I=-16:TP=-1.5:LRA=11," +
                    "afade=t=in:st=0:d=1.5,afade=t=out:st=9.5:d=2.5\" " +
                    "-c:a libmp3lame -b:a 320k -ar 48000 \"C:\\out\\x.mp3\"";
                Eq(expect, ffargs, "固定滤镜链顺序与参数");

                ExportOptions one = ExportOptions.Defaults("mp3");
                one.GainDb = -6;
                string g = FfmpegArgs.Build("a.wav", "b.mp3", one, null, null, 10);
                Eq("-hide_banner -loglevel error -nostdin -y -i \"a.wav\" -vn " +
                   "-af \"volume=-6dB\" -c:a libmp3lame -b:a 192k \"b.mp3\"", g, "无裁剪 + 负增益");

                ExportOptions fo = ExportOptions.Defaults("mp3");
                fo.FadeOutSec = 2.5;
                string f = FfmpegArgs.Build("a.wav", "b.mp3", fo, 0, 10, 10);
                True(f.Contains("-af \"afade=t=out:st=7.5:d=2.5\""), "淡出起点 = 时长 - 淡出: " + f);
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

            // ---------------- 纯逻辑：工具清单与 fail-closed ----------------
            RunCase(report, "ToolManifest / fail-closed", delegate
            {
                Eq(64, ToolManifest.YtDlpSha256.Length, "yt-dlp SHA-256 长度");
                Eq(64, ToolManifest.FfmpegSha256.Length, "ffmpeg SHA-256 长度");
                Eq(ToolManifest.YtDlpSha256, Tools.YtDlpSha256ForTest, "yt-dlp 清单一致");
                Eq(ToolManifest.FfmpegSha256, Tools.FfmpegSha256ForTest, "ffmpeg 清单一致");
                string tmp = NewTempDir();
                try
                {
                    File.WriteAllText(Path.Combine(tmp, "yt-dlp.exe"), "not a real tool");
                    File.WriteAllText(Path.Combine(tmp, "ffmpeg.exe"), "not a real tool");
                    string prev = Environment.GetEnvironmentVariable(Tools.ToolsDirEnvVar);
                    try
                    {
                        Environment.SetEnvironmentVariable(Tools.ToolsDirEnvVar, tmp);
                        bool threw = false;
                        try { Tools.Ensure(); }
                        catch (InvalidOperationException e)
                        {
                            threw = true;
                            True(e.Message.Contains(ToolManifest.YtDlpSha256), "错误信息含期望 SHA-256");
                        }
                        True(threw, "篡改工具目录必须 fail-closed");
                        threw = false;
                        try { Tools.InstallToCache(tmp); }
                        catch (InvalidOperationException) { threw = true; }
                        True(threw, "--install-tools 拒绝未校验工具");
                    }
                    finally { Environment.SetEnvironmentVariable(Tools.ToolsDirEnvVar, prev); }
                }
                finally { try { Directory.Delete(tmp, true); } catch (Exception) { } }
            });

            // ---------------- 纯逻辑：持久化波形缓存淘汰与降级 ----------------
            RunCase(report, "缓存：Prune 淘汰与锁保护", delegate
            {
                string root = NewTempDir();
                string prev = SetCacheDir(root);
                try
                {
                    DateTime baseTime = DateTime.UtcNow.AddDays(-35);
                    for (int i = 0; i < 10; i++)
                    {
                        MakeDummyEntry(root, "key" + i.ToString("D2"), baseTime.AddMinutes(i));
                    }
                    string locked = Path.Combine(root, "key02");
                    string lockFile = Path.Combine(locked, ".lock");
                    using (FileStream fs = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite,
                                                          FileShare.None))
                    {
                        PreviewCache.Prune();
                        True(Directory.Exists(locked), "被锁定的条目不得被淘汰");
                        True(Directory.GetDirectories(root).Length <= 9, "淘汰至上限附近");
                        string k0 = Path.Combine(root, "key00");
                        string detail = Directory.Exists(k0)
                            ? ("key00 访问时间 " + Directory.GetLastAccessTimeUtc(k0).ToString("o") +
                               "，期望 < " + DateTime.UtcNow.AddDays(-30).ToString("o"))
                            : "key00 已删除";
                        True(!Directory.Exists(Path.Combine(root, "key00")),
                             "最旧未锁定条目已淘汰（剩余 " + Directory.GetDirectories(root).Length +
                             " 条，" + detail + "）");
                    }
                    PreviewCache.Prune();
                    True(Directory.GetDirectories(root).Length <= 8, "释放锁后收敛到 8 条以内");
                }
                finally
                {
                    SetCacheDir(prev);
                    try { Directory.Delete(root, true); } catch (Exception) { }
                }
            });

            RunCase(report, "缓存：坏目录降级与 Clear", delegate
            {
                string root = NewTempDir();
                string badFile = Path.Combine(root, "not-a-dir");
                File.WriteAllText(badFile, "x");
                string prev = SetCacheDir(badFile);
                try
                {
                    float[] p;
                    string k;
                    True(!PreviewCache.TryGet(root, 22050, 256, 1.0, out p, out k), "坏目录 TryGet 返回 false");
                    PreviewCache.Put(root, 22050, 256, 1.0, new float[256], root, null);
                    PreviewCache.Prune();
                    Eq(0, PreviewCache.Clear(), "坏目录 Clear 返回 0");
                }
                finally { SetCacheDir(prev); try { Directory.Delete(root, true); } catch (Exception) { } }

                string good = NewTempDir();
                prev = SetCacheDir(good);
                try
                {
                    MakeDummyEntry(good, "aaaa", DateTime.UtcNow);
                    MakeDummyEntry(good, "bbbb", DateTime.UtcNow);
                    Eq(2, PreviewCache.Clear(), "Clear 删除 2 个条目");
                    Eq(0, Directory.GetDirectories(good).Length, "Clear 后目录为空");
                }
                finally { SetCacheDir(prev); try { Directory.Delete(good, true); } catch (Exception) { } }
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

                string mediaDir = NewTempDir();
                try
                {
                    string wav = Path.Combine(mediaDir, "tone.wav");
                    int rate = 44100;
                    short[] data = new short[rate * 2];
                    for (int i = 0; i < data.Length; i++)
                    {
                        double t = i / (double)rate;
                        data[i] = (short)Math.Round(12000.0 * Math.Sin(2.0 * Math.PI * 440.0 * t));
                    }
                    WriteWav(wav, rate, 1, data);

                    string m4aFromWav = null;
                    RunCase(report, "媒体：各格式导出与时长", delegate
                    {
                        Tools.Ensure();
                        Extractor ex = new Extractor();
                        string outDir = Path.Combine(mediaDir, "formats");
                        Directory.CreateDirectory(outDir);
                        for (int i = 0; i < AudioFormats.All.Length; i++)
                        {
                            AudioFormat fmt = AudioFormats.All[i];
                            ExportOptions opts = ExportOptions.Defaults(fmt.Id);
                            string p = ex.CutLocalFile(wav, 0.2, 1.2, opts, outDir, "fmt-" + fmt.Id,
                                                       CancellationToken.None);
                            True(File.Exists(p), fmt.Id + " 输出存在");
                            True(p.EndsWith("." + fmt.Id, StringComparison.OrdinalIgnoreCase), fmt.Id + " 扩展名");
                            double d = Extractor.ProbeDuration(p);
                            True(Math.Abs(d - 1.2) < 0.4, fmt.Id + " 时长 1.2 附近: " + d);
                            if (fmt.Id == "m4a") { m4aFromWav = p; }
                        }

                        // 源本身就是 m4a 且无滤镜 → 走直通复制
                        True(m4aFromWav != null && FfmpegArgs.UsesM4aCopy(m4aFromWav, ExportOptions.Defaults("m4a")),
                             "生成的 m4a 满足直通条件");
                        StringBuilder logs = new StringBuilder();
                        Extractor ex2 = new Extractor();
                        ex2.Log += delegate(string s) { logs.AppendLine(s); };
                        ExportOptions m4a = ExportOptions.Defaults("m4a");
                        string copyOut = ex2.CutLocalFile(m4aFromWav, 0.1, 0.5, m4a, outDir, "m4a-copy",
                                                          CancellationToken.None);
                        True(File.Exists(copyOut), "m4a 直通输出存在");
                        double cd = Extractor.ProbeDuration(copyOut);
                        True(Math.Abs(cd - 0.5) < 0.4, "m4a 直通时长 0.5 附近: " + cd);
                        True(logs.ToString().Contains("直通复制"), "日志说明 m4a 直通");
                    });

                    RunCase(report, "媒体：滤镜组合与 m4a 强制 AAC", delegate
                    {
                        Tools.Ensure();
                        string outDir = Path.Combine(mediaDir, "filters");
                        Directory.CreateDirectory(outDir);
                        for (int i = 0; i < AudioFormats.All.Length; i++)
                        {
                            AudioFormat fmt = AudioFormats.All[i];
                            ExportOptions opts = ExportOptions.Defaults(fmt.Id);
                            opts.LowCut = true;
                            opts.GainDb = 3;
                            opts.Loudnorm = true;
                            opts.FadeInSec = 0.2;
                            opts.FadeOutSec = 0.3;
                            StringBuilder logs = new StringBuilder();
                            Extractor ex = new Extractor();
                            ex.Log += delegate(string s) { logs.AppendLine(s); };
                            string p = ex.CutLocalFile(wav, 0.0, 2.0, opts, outDir, "filt-" + fmt.Id,
                                                       CancellationToken.None);
                            True(File.Exists(p), fmt.Id + " 滤镜输出存在");
                            double d = Extractor.ProbeDuration(p);
                            True(Math.Abs(d - 2.0) < 0.5, fmt.Id + " 滤镜后时长 2.0 附近: " + d);
                            True(!logs.ToString().Contains("-c:a copy"), fmt.Id + " 无直通残留");
                        }

                        // 兼容源 + 滤镜：m4a 必须强制重编码 AAC，并在日志说明
                        ExportOptions force = ExportOptions.Defaults("m4a");
                        force.LowCut = true;
                        StringBuilder flogs = new StringBuilder();
                        Extractor exf = new Extractor();
                        exf.Log += delegate(string s) { flogs.AppendLine(s); };
                        string fp = exf.CutLocalFile(m4aFromWav, 0.0, 0.8, force, outDir, "m4a-filtered",
                                                     CancellationToken.None);
                        True(File.Exists(fp), "带滤镜的 m4a 源导出成功");
                        double fd = Extractor.ProbeDuration(fp);
                        True(Math.Abs(fd - 0.8) < 0.4, "带滤镜 m4a 时长 0.8 附近: " + fd);
                        True(flogs.ToString().Contains("强制重编码为 AAC"), "日志说明 m4a 有滤镜改走 AAC");
                    });

                    RunCase(report, "媒体：本地载入解码与波形峰值", delegate
                    {
                        Tools.Ensure();
                        Extractor ex = new Extractor();
                        string[] sources = new string[] { wav, m4aFromWav };
                        for (int i = 0; i < sources.Length; i++)
                        {
                            string src = sources[i];
                            double dur = Extractor.ProbeDuration(src);
                            True(dur > 0.5, Path.GetExtension(src) + " 时长探测: " + dur);
                            string outWav = Path.Combine(mediaDir, "decode-" + i + ".wav");
                            float[] peaks = ex.DecodeWithPeaks(src, outWav, 22050, 256, dur,
                                                               CancellationToken.None, null);
                            True(peaks != null && peaks.Length == 256, "峰值数组 256 桶");
                            bool anyPeak = false;
                            for (int k = 0; k < peaks.Length; k++)
                            {
                                if (peaks[k] > 0.001f) { anyPeak = true; break; }
                            }
                            True(anyPeak, "峰值非全零");
                            True(File.Exists(outWav) && new FileInfo(outWav).Length > 44, "解码 WAV 非空");
                            float[] rebuilt = ex.BuildPeaks(outWav, 256);
                            True(rebuilt != null && rebuilt.Length == 256, "WAV 重读峰值 256 桶");
                        }

                        // 试听播放器走 -f s16le pipe:1 流式解码，同样依赖 s16le 复用器
                        string[] probeSrcs = new string[] { wav, m4aFromWav };
                        for (int i = 0; i < probeSrcs.Length; i++)
                        {
                            string cmd = "-hide_banner -loglevel error -nostdin -ss 0 -t 0.2" +
                                         " -i " + CmdLine.Quote(probeSrcs[i]) + " -vn -ar 22050 -f s16le pipe:1";
                            bool gotPcm = false;
                            int code = ProcessRunner.Run(Tools.FfmpegPath, cmd, CancellationToken.None,
                                delegate(string line) { if (line != null) { gotPcm = true; } }, null);
                            Eq(0, code, "流式 PCM 解码退出码 " + Path.GetExtension(probeSrcs[i]));
                            True(gotPcm, "流式 PCM 有输出 " + Path.GetExtension(probeSrcs[i]));
                        }
                    });

                    string cacheRoot = NewTempDir();
                    string cachePrev = SetCacheDir(cacheRoot);
                    try
                    {
                        RunCase(report, "缓存：命中一致性与内容指纹", delegate
                        {
                            Tools.Ensure();
                            Extractor ex = new Extractor();
                            double dur = Extractor.ProbeDuration(wav);
                            string w1 = Path.Combine(mediaDir, "cache-1.wav");
                            string w2 = Path.Combine(mediaDir, "cache-2.wav");
                            bool h1, h2;
                            float[] p1 = ex.DecodeWithPeaksCached(wav, w1, 22050, 256, dur,
                                                                  CancellationToken.None, null, out h1);
                            int hitBefore = PreviewCache.Hits;
                            float[] p2 = ex.DecodeWithPeaksCached(wav, w2, 22050, 256, dur,
                                                                  CancellationToken.None, null, out h2);
                            True(!h1, "首次解码未命中");
                            True(h2, "同内容再次载入命中缓存");
                            Eq(hitBefore + 1, PreviewCache.Hits, "命中计数递增");
                            Eq(256, p1.Length, "首次峰值 256 桶");
                            Eq(256, p2.Length, "命中峰值 256 桶");
                            for (int i = 0; i < 256; i++)
                            {
                                if (Math.Abs(p1[i] - p2[i]) > 1e-6)
                                { throw new Exception("峰值逐桶误差超限 @ " + i); }
                            }
                            byte[] b1 = File.ReadAllBytes(w1);
                            byte[] b2 = File.ReadAllBytes(w2);
                            Eq(b1.Length, b2.Length, "缓存 WAV 字节数一致");
                            for (int i = 0; i < b1.Length; i++)
                            {
                                if (b1[i] != b2[i]) { throw new Exception("缓存 WAV 字节不一致 @ " + i); }
                            }
                        });

                        RunCase(report, "缓存：篡改与损坏降级", delegate
                        {
                            Tools.Ensure();
                            Extractor ex = new Extractor();
                            double dur = Extractor.ProbeDuration(wav);
                            string key = PreviewCache.ComputeKey(wav, 22050, 256, dur);
                            string entry = Path.Combine(cacheRoot, key);
                            True(Directory.Exists(entry), "缓存条目存在");

                            byte[] raw = File.ReadAllBytes(Path.Combine(entry, "peaks.bin"));
                            // 写入 NaN：只翻转首个最低位字节仍可能是合法浮点，无法保证检出
                            raw[0] = 0x00; raw[1] = 0x00; raw[2] = 0xC0; raw[3] = 0x7F;
                            File.WriteAllBytes(Path.Combine(entry, "peaks.bin"), raw);
                            float[] p; string k;
                            True(!PreviewCache.TryGet(wav, 22050, 256, dur, out p, out k), "篡改 peaks.bin 被拒绝");
                            True(!Directory.Exists(entry), "损坏条目已移除");
                            bool h;
                            float[] rebuilt = ex.DecodeWithPeaksCached(wav, Path.Combine(mediaDir, "cache-3.wav"),
                                                                       22050, 256, dur, CancellationToken.None,
                                                                       null, out h);
                            True(!h && rebuilt.Length == 256, "损坏后回退直接解码并重建缓存");

                            entry = Path.Combine(cacheRoot, PreviewCache.ComputeKey(wav, 22050, 256, dur));
                            using (FileStream fs = new FileStream(Path.Combine(entry, "preview.wav"),
                                                                  FileMode.Open, FileAccess.Write))
                            { fs.SetLength(100); }
                            True(!PreviewCache.TryGet(wav, 22050, 256, dur, out p, out k), "截断 WAV 被拒绝");

                            entry = Path.Combine(cacheRoot, PreviewCache.ComputeKey(wav, 22050, 256, dur));
                            Directory.CreateDirectory(entry);
                            File.WriteAllText(Path.Combine(entry, "meta.txt"), "key=wrong\nffmpeg=bad");
                            True(!PreviewCache.TryGet(wav, 22050, 256, dur, out p, out k), "篡改 meta.txt 被拒绝");
                        });

                        RunCase(report, "缓存：异路径同内容命中与 mtime 失效", delegate
                        {
                            Tools.Ensure();
                            Extractor ex = new Extractor();
                            double dur = Extractor.ProbeDuration(wav);
                            bool seeded;
                            ex.DecodeWithPeaksCached(wav, Path.Combine(mediaDir, "cache-seed.wav"),
                                                     22050, 256, dur, CancellationToken.None, null, out seeded);
                            True(!seeded, "异路径用例先建立基准缓存");
                            string copy = Path.Combine(mediaDir, "cache-copy.wav");
                            File.Copy(wav, copy, true);
                            File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(wav));
                            Eq(PreviewCache.ComputeKey(wav, 22050, 256, dur),
                               PreviewCache.ComputeKey(copy, 22050, 256, dur), "异路径同内容指纹一致");
                            bool h;
                            ex.DecodeWithPeaksCached(copy, Path.Combine(mediaDir, "cache-4.wav"),
                                                     22050, 256, dur, CancellationToken.None, null, out h);
                            True(h, "异路径同内容命中缓存");
                            File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(wav).AddSeconds(10));
                            True(PreviewCache.ComputeKey(wav, 22050, 256, dur) !=
                                 PreviewCache.ComputeKey(copy, 22050, 256, dur), "修改 mtime 后指纹变化");
                            ex.DecodeWithPeaksCached(copy, Path.Combine(mediaDir, "cache-5.wav"),
                                                     22050, 256, dur, CancellationToken.None, null, out h);
                            True(!h, "修改 mtime 后未命中");
                        });

                        RunCase(report, "缓存：后台预热", delegate
                        {
                            Tools.Ensure();
                            True(PreviewCache.Clear() >= 0, "清空测试缓存目录");
                            double dur = Extractor.ProbeDuration(wav);
                            int warmRate = dur > 900 ? 22050 : 44100;
                            int buckets = Extractor.PeakBuckets;
                            True(Extractor.WarmPreviewCache(wav, CancellationToken.None), "预热成功");
                            bool h;
                            Extractor ex = new Extractor();
                            float[] p = ex.DecodeWithPeaksCached(wav, Path.Combine(mediaDir, "cache-6.wav"),
                                                                 warmRate, buckets, dur, CancellationToken.None,
                                                                 null, out h);
                            True(h && p.Length == buckets, "预热后直接命中");
                        });
                    }
                    finally
                    {
                        SetCacheDir(cachePrev);
                        try { Directory.Delete(cacheRoot, true); } catch (Exception) { }
                    }

                    RunCase(report, "媒体：取消导出无残留", delegate
                    {
                        Tools.Ensure();
                        string outDir = Path.Combine(mediaDir, "cancel");
                        Directory.CreateDirectory(outDir);
                        string root = Workspace.RootDir;
                        int before = Directory.Exists(root) ? Directory.GetDirectories(root).Length : 0;
                        CancellationTokenSource cts = new CancellationTokenSource();
                        Extractor exc = new Extractor();
                        // 第一条日志（导出参数）出现在工作区已创建、ffmpeg 尚未启动时；
                        // 在此取消即可覆盖「取消后清理工作区、不产出成品」的路径。
                        exc.Log += delegate(string s) { cts.Cancel(); };
                        bool threw = false;
                        try
                        {
                            exc.CutLocalFile(wav, 0.0, 1.0, ExportOptions.Defaults("mp3"), outDir, "cancel", cts.Token);
                        }
                        catch (OperationCanceledException) { threw = true; }
                        finally { cts.Dispose(); }
                        True(threw, "取消应抛 OperationCanceledException");
                        Eq(0, Directory.GetFiles(outDir).Length, "输出目录无残留文件");
                        int after = Directory.Exists(root) ? Directory.GetDirectories(root).Length : 0;
                        Eq(before, after, "工作区目录已清理");
                    });
                }
                finally
                {
                    try { if (Directory.Exists(mediaDir)) { Directory.Delete(mediaDir, true); } } catch (Exception) { }
                }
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

        private static void Eq(int expect, int actual, string label)
        {
            if (expect != actual)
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

        private static string SetCacheDir(string dir)
        {
            string prev = Environment.GetEnvironmentVariable("MEDIA_AUDIO_EXTRACTOR_CACHE_DIR");
            Environment.SetEnvironmentVariable("MEDIA_AUDIO_EXTRACTOR_CACHE_DIR", dir);
            return prev;
        }

        private static string MakeDummyEntry(string root, string key, DateTime access)
        {
            string d = Path.Combine(root, key);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "meta.txt"), "key=" + key);
            File.WriteAllBytes(Path.Combine(d, "preview.wav"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(d, "peaks.bin"), new byte[4]);
            File.WriteAllText(Path.Combine(d, ".lock"), "lock");
            Directory.SetLastAccessTimeUtc(d, access);
            return d;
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
