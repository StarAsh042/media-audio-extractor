using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  命令行模式
    // ------------------------------------------------------------------
    internal static class Cli
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleOutputCP(uint wCodePageID);

        internal static void PrepareConsole()
        {
            try
            {
                AttachConsole(-1);
                SetConsoleOutputCP(65001);
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch (Exception) { }
        }

        public static int Run(string[] args)
        {
            PrepareConsole();

            Dictionary<string, string> o = ParseArgs(args);

            string cacheDirOverride = Get(o, "preview-cache-dir");
            if (!string.IsNullOrEmpty(cacheDirOverride))
            {
                Environment.SetEnvironmentVariable("MEDIA_AUDIO_EXTRACTOR_CACHE_DIR", cacheDirOverride);
            }
            if (o.ContainsKey("clear-preview-cache"))
            {
                int removed = PreviewCache.Clear();
                Console.WriteLine("已清理波形缓存条目：" + removed + "  目录：" + PreviewCache.CacheDir);
                return 0;
            }
            if (o.ContainsKey("warm-preview-cache"))
            {
                string error;
                string src = ResolveLocalArg(Get(o, "warm-preview-cache"), out error);
                if (src == null) { Console.WriteLine("错误: " + error); return 2; }
                bool ready = Extractor.WarmPreviewCache(src, CancellationToken.None);
                Console.WriteLine(ready ? "波形缓存已就绪：" + src : "波形缓存未就绪：" + src);
                return ready ? 0 : 1;
            }
            if (o.ContainsKey("install-tools")) { return DoInstallTools(o); }
            if (o.ContainsKey("peaks")) { return DoPeaks(o); }
            if (o.ContainsKey("preview")) { return DoPreview(o); }
            if (o.ContainsKey("cut")) { return DoCut(o); }
            if (o.ContainsKey("full")) { return DoFull(o); }
            if (o.ContainsKey("url")) { return DoOneShot(o); }

            Console.WriteLine("视频音频提取器 v" + Program.AppVersion + " — 命令行模式");
            Console.WriteLine("  --cli --url <网址> --out <目录> [--start 0] [--dur 15] [--format mp3] [--no-section]");
            Console.WriteLine("         [--format mp3|m4a|wav|flac|opus] [--bitrate <kbps>]");
            Console.WriteLine("         [--fade-in <秒>] [--fade-out <秒>] [--gain-db <dB>] [--lowcut 80] [--loudnorm]");
            Console.WriteLine("  --cli --cut <本地文件> --out <目录> [--start 0] [--end 15] [--format mp3] [--name 名称]");
            Console.WriteLine("         [--bitrate <kbps>] [--fade-in <秒>] [--fade-out <秒>] [--gain-db <dB>] [--lowcut 80] [--loudnorm]");
            Console.WriteLine("  --cli --full --url <网址> --out <目录> [--quality best|std|low]");
            Console.WriteLine("  --cli --preview <本地文件> --wav <输出.wav> [--rate 44100]");
            Console.WriteLine("  --cli --peaks <wav> [--buckets 1000]");
            Console.WriteLine("  --install-tools [--tools-dir <目录>]  # 将已校验工具装入用户级共享缓存");
            Console.WriteLine("  --clear-preview-cache [--preview-cache-dir <目录>]  # 清理持久化波形缓存");
            Console.WriteLine("  --warm-preview-cache <本地文件> [--preview-cache-dir <目录>]  # 后台预热波形缓存");
            Console.WriteLine("  --selftest [--media] [--selftest-out <报告路径>]");
            Console.WriteLine("  格式与码率：mp3 128/192/320（默认 192）、m4a 128/192/256（兼容源且无滤镜可直通）、");
            Console.WriteLine("              wav、flac（无损，不支持 --bitrate）、opus 64/96/128/160（默认 128）kbps");
            Console.WriteLine("  退出码：0 成功 / 1 运行失败 / 2 参数或导出校验错误");
            return 2;
        }

        // ---- 下载完整音频 ----
        // ---- 安装已校验工具到共享缓存 ----
        private static int DoInstallTools(Dictionary<string, string> o)
        {
            string dir = Get(o, "tools-dir");
            if (string.IsNullOrEmpty(dir))
            {
                dir = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "tools");
            }
            try
            {
                Tools.InstallToCache(dir);
                Console.WriteLine("已安装到共享缓存：" + Tools.CacheDir);
                Console.WriteLine("  " + Tools.CachedName("yt-dlp", ToolManifest.YtDlpSha256));
                Console.WriteLine("  " + Tools.CachedName("ffmpeg", ToolManifest.FfmpegSha256));
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine("错误: " + e.Message);
                return 1;
            }
        }

        private static int DoFull(Dictionary<string, string> o)
        {
            string url = Get(o, "url");
            string outDir = Get(o, "out");
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(outDir))
            {
                Console.WriteLine("错误: --full 需要 --url 与 --out");
                return 2;
            }
            // --full 会打印工作目录里的试听 WAV / 源文件路径：保留该目录，交由陈旧清理回收
            using (Workspace ws = Workspace.CreateSession())
            {
                ws.Keep = true;
                try
                {
                    Directory.CreateDirectory(outDir);
                    Extractor ex = MakeEngine();
                    AudioSession s = ex.DownloadWhole(url, outDir, Get(o, "quality"), ws.Dir,
                                                      CancellationToken.None);
                    Console.WriteLine("标题: " + s.Title);
                    Console.WriteLine("完整时长: " + s.Duration.ToString("0.00") + " 秒");
                    Console.WriteLine("源文件: " + s.SourcePath);
                    Console.WriteLine("试听WAV: " + s.PreviewWav);
                    double secs;
                    float[] peaks = (s.Peaks != null && s.Peaks.Length > 0)
                                  ? s.Peaks
                                  : PeakReader.ReadPeaksFromWav(s.PreviewWav, Extractor.PeakBuckets, out secs);
                    double max = 0;
                    for (int i = 0; i < peaks.Length; i++) { if (peaks[i] > max) { max = peaks[i]; } }
                    Console.WriteLine("波形峰值点数: " + peaks.Length + " 最大=" + max.ToString("0.000"));
                    return 0;
                }
                catch (Exception e)
                {
                    Console.WriteLine("错误: " + e.Message);
                    return 1;
                }
            }
        }

        // ---- 从本地文件裁剪 ----
        private static int DoCut(Dictionary<string, string> o)
        {
            string raw = Get(o, "cut");
            string outDir = Get(o, "out");
            if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(outDir)) { Console.WriteLine("错误: --cut 需要 --out"); return 2; }
            string error;
            string src = ResolveLocalArg(raw, out error);
            if (src == null) { Console.WriteLine("错误: " + error); return 2; }

            double start;
            if (!TryReadDouble(o, "start", 0, out start, out error))
            {
                Console.WriteLine("错误: " + error);
                return 2;
            }
            if (start < 0) { Console.WriteLine("错误: --start 不能为负数。"); return 2; }

            double endVal = 0;
            bool hasEnd = o.ContainsKey("end");
            if (hasEnd && !TryReadDouble(o, "end", -1, out endVal, out error))
            {
                Console.WriteLine("错误: " + error);
                return 2;
            }
            double dur;
            if (!hasEnd || endVal <= 0)
            {
                if (!TryReadDouble(o, "dur", 15, out dur, out error))
                {
                    Console.WriteLine("错误: " + error);
                    return 2;
                }
                if (dur <= 0) { dur = 15; }
            }
            else
            {
                dur = endVal - start;
            }
            // 与 GUI / 引擎共享同一阈值：0.05 秒有效，短于它才拒绝
            if (!Limits.IsValidClipDuration(dur))
            {
                Console.WriteLine("错误: 选区为空或过短（--end 必须大于 --start，且不短于 " +
                                  Limits.MinClipSeconds.ToString(CultureInfo.InvariantCulture) + " 秒）。");
                return 2;
            }

            ExportOptions opts;
            if (!BuildExportOptions(o, dur, out opts, out error))
            {
                Console.WriteLine("错误: " + error);
                return 2;
            }

            string name = Get(o, "name");
            if (string.IsNullOrEmpty(name))
            {
                name = Path.GetFileNameWithoutExtension(src) + Naming.BuildSuffix(start, dur);
            }
            try
            {
                Extractor ex = MakeEngine();
                string p = ex.CutLocalFile(src, start, dur, opts, outDir, name,
                                           CancellationToken.None);
                double d = Extractor.ProbeDuration(p);
                Console.WriteLine("结果文件: " + p);
                Console.WriteLine("输出时长: " + d.ToString("0.00") + " 秒");
                return 0;
            }
            catch (ArgumentException e)
            {
                Console.WriteLine("错误: " + e.Message);
                return 2;
            }
            catch (Exception e)
            {
                Console.WriteLine("错误: " + e.Message);
                return 1;
            }
        }

        // ---- 生成试听 wav ----
        private static int DoPreview(Dictionary<string, string> o)
        {
            string raw = Get(o, "preview");
            string wav = Get(o, "wav");
            string error;
            string src = ResolveLocalArg(raw, out error);
            if (src == null) { Console.WriteLine("错误: " + error); return 2; }
            if (string.IsNullOrEmpty(wav)) { Console.WriteLine("错误: --preview 需要 --wav"); return 2; }
            int rate = (int)ParseDouble(Get(o, "rate"), 44100);
            if (rate <= 0) { rate = 44100; }
            try
            {
                string note;
                Extractor ex = MakeEngine();
                int code = ex.RunFfmpegPublic("-hide_banner -loglevel error -nostdin -y -i " + CmdLine.Quote(src) +
                                              " -vn -ac 1 -ar " + rate + " -c:a pcm_s16le " + CmdLine.Quote(wav),
                                              out note, CancellationToken.None);
                if (code != 0) { Console.WriteLine("错误: ffmpeg 退出码 " + code + " " + note); return 1; }
                Console.WriteLine("已生成: " + wav + " (" + new FileInfo(wav).Length / 1024 + " KB)");
                return 0;
            }
            catch (Exception e) { Console.WriteLine("错误: " + e.Message); return 1; }
        }

        // ---- 波形峰值 ----
        private static int DoPeaks(Dictionary<string, string> o)
        {
            string raw = Get(o, "peaks");
            string error;
            string wav = ResolveLocalArg(raw, out error);
            if (wav == null) { Console.WriteLine("错误: " + error); return 1; }
            int buckets = (int)ParseDouble(Get(o, "buckets"), 1000);
            double secs;
            bool ok;
            float[] peaks = PeakReader.ReadPeaksFromWav(wav, buckets, out secs, out ok);
            if (!ok) { Console.WriteLine("错误: 无法读取 WAV 文件 " + wav); return 1; }
            double max = 0, sum = 0;
            for (int i = 0; i < peaks.Length; i++) { if (peaks[i] > max) { max = peaks[i]; } sum += peaks[i]; }
            Console.WriteLine("点数=" + peaks.Length + "  时长=" + secs.ToString("0.00") + " 秒");
            Console.WriteLine("最大=" + max.ToString("0.000") + "  平均=" + (sum / peaks.Length).ToString("0.000"));
            StringBuilder bar = new StringBuilder();
            for (int i = 0; i < 80 && i < peaks.Length; i++)
            {
                int h = (int)(peaks[i * peaks.Length / 80] * 8);
                if (h < 0) { h = 0; }
                if (h > 8) { h = 8; }
                bar.Append(" .:-=+*#%@"[h]);
            }
            Console.WriteLine("波形示意: [" + bar + "]");
            return 0;
        }

        // ---- 旧版一次性片段 ----
        private static int DoOneShot(Dictionary<string, string> o)
        {
            string error;
            double start;
            if (!TryReadDouble(o, "start", 0, out start, out error))
            {
                Console.WriteLine("错误: " + error);
                return 2;
            }
            double dur;
            if (!TryReadDouble(o, "dur", 0, out dur, out error))
            {
                Console.WriteLine("错误: " + error);
                return 2;
            }
            if (start < 0) { Console.WriteLine("错误: --start 不能为负数。"); return 2; }
            if (dur < 0) { Console.WriteLine("错误: --dur 不能为负数。"); return 2; }
            if (dur > 0 && !Limits.IsValidClipDuration(dur))
            {
                Console.WriteLine("错误: --dur 不短于 " + Limits.MinClipSeconds.ToString(CultureInfo.InvariantCulture) + " 秒。");
                return 2;
            }

            ExportOptions opts;
            // 整段下载时片段实际时长要等下载后才能知道：先校验与时长无关的约束，Run 里再按真实时长复核
            if (!BuildExportOptions(o, dur > 0 ? dur : double.PositiveInfinity, out opts, out error))
            {
                Console.WriteLine("错误: " + error);
                return 2;
            }

            string outDir = Get(o, "out");
            if (string.IsNullOrEmpty(outDir)) { outDir = Environment.CurrentDirectory; }
            ExtractionRequest req = new ExtractionRequest();
            req.Url = Get(o, "url");
            req.OutDir = outDir;
            req.Start = start;
            req.Duration = dur;
            req.Options = opts;
            req.NoSection = o.ContainsKey("no-section");
            try
            {
                Directory.CreateDirectory(req.OutDir);
                Extractor ex = MakeEngine();
                ExtractionResult r = ex.Run(req, CancellationToken.None);
                Console.WriteLine("结果文件: " + r.FilePath);
                Console.WriteLine("输出时长: " + r.Duration.ToString("0.00") + " 秒");
                return 0;
            }
            catch (ArgumentException e)
            {
                Console.WriteLine("错误: " + e.Message);
                return 2;
            }
            catch (Exception e)
            {
                Console.WriteLine("错误: " + e.Message);
                return 1;
            }
        }

        /// <summary>
        /// 从命令行参数构造并校验统一导出参数模型。
        /// knownDuration 为已知选区时长；整段下载用 PositiveInfinity 先做范围校验。
        /// </summary>
        private static bool BuildExportOptions(Dictionary<string, string> o, double knownDuration,
                                               out ExportOptions opts, out string error)
        {
            opts = null;
            error = null;
            string format = Get(o, "format");
            if (format == null) { format = "mp3"; }
            if (format.Trim().Length == 0)
            {
                error = "--format 不能为空。";
                return false;
            }
            AudioFormat fmt = AudioFormats.Find(format);
            if (fmt == null)
            {
                error = AudioFormats.UnknownFormatMessage(format);
                return false;
            }

            ExportOptions e = new ExportOptions();
            e.Format = fmt.Id;
            e.BitrateKbps = fmt.HasBitrate ? fmt.DefaultBitrate : 0;
            if (o.ContainsKey("bitrate"))
            {
                string bs = Get(o, "bitrate");
                int bitrate;
                if (string.IsNullOrEmpty(bs) ||
                    !int.TryParse(bs.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out bitrate) ||
                    bitrate <= 0)
                {
                    error = "--bitrate 需要一个正整数（kbps）。";
                    return false;
                }
                if (!fmt.HasBitrate)
                {
                    error = "--format " + fmt.Id + " 为无损格式，不支持 --bitrate。";
                    return false;
                }
                e.BitrateKbps = bitrate;
            }

            double v;
            if (!TryReadDouble(o, "fade-in", 0, out v, out error)) { return false; }
            e.FadeInSec = v;
            if (!TryReadDouble(o, "fade-out", 0, out v, out error)) { return false; }
            e.FadeOutSec = v;
            if (!TryReadDouble(o, "gain-db", 0, out v, out error)) { return false; }
            e.GainDb = v;

            if (o.ContainsKey("lowcut"))
            {
                string ls = Get(o, "lowcut");
                double hz;
                if (string.IsNullOrEmpty(ls) ||
                    !double.TryParse(ls.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hz) ||
                    double.IsNaN(hz) || double.IsInfinity(hz))
                {
                    error = "--lowcut 需要一个数值（0 或 80）。";
                    return false;
                }
                if (Math.Abs(hz) < 1e-9) { e.LowCut = false; }
                else if (Math.Abs(hz - ExportOptions.LowCutHz) < 1e-9) { e.LowCut = true; }
                else
                {
                    error = "--lowcut 仅支持 0（关闭）或 " + ExportOptions.LowCutHz + " Hz。";
                    return false;
                }
            }

            if (o.ContainsKey("loudnorm"))
            {
                string ln = Get(o, "loudnorm");
                if (string.IsNullOrEmpty(ln)) { e.Loudnorm = true; }
                else
                {
                    string s = ln.Trim().ToLowerInvariant();
                    if (s == "1" || s == "true" || s == "on" || s == "yes") { e.Loudnorm = true; }
                    else if (s == "0" || s == "false" || s == "off" || s == "no") { e.Loudnorm = false; }
                    else
                    {
                        error = "--loudnorm 是无值开关（或 true/false）。";
                        return false;
                    }
                }
            }

            string verr = e.Validate(knownDuration);
            if (verr != null) { error = verr; return false; }
            opts = e;
            return true;
        }

        private static bool TryReadDouble(Dictionary<string, string> o, string key, double def,
                                          out double value, out string error)
        {
            value = def;
            error = null;
            if (!o.ContainsKey(key)) { return true; }
            string s = Get(o, key);
            double v;
            if (string.IsNullOrEmpty(s) ||
                !double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ||
                double.IsNaN(v) || double.IsInfinity(v))
            {
                error = "--" + key + " 需要一个有效数值（实际：" + (s == null ? "缺少值" : s) + "）。";
                return false;
            }
            value = v;
            return true;
        }

        /// <summary>CLI 本地文件参数：先拦 UNC（不触发 SMB），再去引号并要求文件存在。</summary>
        private static string ResolveLocalArg(string raw, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(raw))
            {
                error = "缺少文件路径参数。";
                return null;
            }
            if (SourceInput.IsUncPath(raw))
            {
                error = "不支持网络路径（\\\\ 开头），请先把文件复制到本地磁盘。";
                return null;
            }
            string p = SourceInput.ResolveLocalFile(raw);
            if (p == null)
            {
                error = "找不到文件 " + raw;
                return null;
            }
            return p;
        }

        private static Extractor MakeEngine()
        {
            Extractor ex = new Extractor();
            ex.Log += delegate(string s) { Console.WriteLine(s); };
            ex.Status += delegate(string s) { Console.WriteLine("[状态] " + s); };
            return ex;
        }

        private static double ParseDouble(string s, double def)
        {
            double v;
            if (string.IsNullOrEmpty(s)) { return def; }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static string Get(Dictionary<string, string> o, string key)
        {
            string v;
            return o.TryGetValue(key, out v) ? v : null;
        }

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            Dictionary<string, string> o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (!a.StartsWith("--")) { continue; }
                string key = a.Substring(2);
                string val = null;
                int eq = key.IndexOf('=');
                if (eq >= 0)
                {
                    val = key.Substring(eq + 1);
                    key = key.Substring(0, eq);
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                {
                    val = args[++i];
                }
                o[key] = val;
            }
            return o;
        }
    }
}
