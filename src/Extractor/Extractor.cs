using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MediaAudioExtractor
{
    internal sealed class Extractor
    {
        public event Action<string> Log;
        public event Action<string> Status;
        public event Action<int> Progress;      // -1 = 不确定进度

        /// <summary>整段波形的包络桶数（约一桶一像素）。</summary>
        public const int PeakBuckets = 1400;

        // ============ 一、下载【完整音频】并生成试听 WAV ============
        public AudioSession DownloadWhole(string url, string outDir, string quality, string workDir,
                                          CancellationToken token,
                                          Action<double, float[], double> onProgress = null)
        {
            token.ThrowIfCancellationRequested();
            url = SourceInput.NormalizeOrThrow(url, EmitLog);
            token.ThrowIfCancellationRequested();
            Tools.Ensure();
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(workDir);
            Directory.CreateDirectory(outDir);

            string template = Path.Combine(workDir, "media.%(ext)s");
            string titleFile = Path.Combine(workDir, "title.txt");
            string args = "--no-warnings --newline --no-playlist --no-mtime" +
                          " --print-to-file " + CmdLine.Quote("%(title)s") + " " + CmdLine.Quote(titleFile) +
                          " --retries 10 --fragment-retries 10 --socket-timeout 20" +
                           " --ffmpeg-location " + CmdLine.Quote(Tools.FfmpegPath) +
                          " -f " + QualitySelector(quality) +
                          " -o " + CmdLine.Quote(template) + " " + CmdLine.Quote(url);

            EmitStatus("正在下载完整音频 …");
            int code = RunYtDlp(args, token);
            token.ThrowIfCancellationRequested();
            if (code != 0)
            {
                throw new InvalidOperationException("下载失败（yt-dlp 退出码 " + code +
                    "）。请检查网址是否正确，或该内容是否需要登录。");
            }

            string src = PickMediaFile(workDir);
            if (src == null)
            {
                EmitLog("工作目录内容：" + ListDir(workDir));
                throw new InvalidOperationException("没有找到下载到的音频文件。");
            }
            string title = ReadFirstLine(titleFile);
            if (string.IsNullOrEmpty(title)) { title = "audio"; }
            EmitLog("已下载音频：" + Path.GetFileName(src) + "（" + (new FileInfo(src).Length / 1024) + " KB）");
            EmitLog("标题：" + title);

            token.ThrowIfCancellationRequested();
            double dur = ProbeDuration(src, token);
            EmitLog("完整时长：" + Fmt.Len(dur) + "（" + dur.ToString("0.0") + " 秒）");
            token.ThrowIfCancellationRequested();
            if (dur < Limits.MinClipSeconds)
            {
                throw new InvalidOperationException("音频时长为 0，无法试听与裁剪。");
            }

            // 波形缓存 WAV：44.1k 单声道；超长音频降到 22.05k 以控制体积。
            // 解码与包络计算在同一次 ffmpeg 调用里完成，界面可边解码边画波形。
            int rate = dur > 900 ? 22050 : 44100;
            string wav = NewPreviewWavPath(workDir);
            EmitStatus("正在解码并绘制波形（" + rate / 1000 + " kHz 单声道）…");
            bool cacheHit;
            float[] peaks = DecodeWithPeaksCached(src, wav, rate, PeakBuckets, dur, token, onProgress,
                                                  out cacheHit);
            token.ThrowIfCancellationRequested();

            // 完整音频保存到用户目录（中文/空格路径由 .NET 处理，不交给外部程序）
            string srcExt = Path.GetExtension(src);
            string keepName = Naming.ExportFileName(title, "", srcExt, 120, "audio");
            string keepPath = Naming.UniquePath(Path.Combine(outDir, keepName));
            token.ThrowIfCancellationRequested();
            File.Copy(src, keepPath, false);
            EmitLog("完整音频已保存：" + keepPath);

            AudioSession s = new AudioSession();
            s.SourcePath = src;
            s.PreviewWav = wav;
            // 试听直接用源文件（立体声、原始采样率交给 ffmpeg 解码），
            // 预览 WAV 只作为波形缓存：它是单声道、超长音频还会降到 22.05 kHz，
            // 拿来试听会把立体声下混并损失高频。
            s.PlaybackPath = src;
            s.Title = title;
            s.Duration = dur;
            s.FormatNote = DetectFormatNote(src);
            s.Peaks = peaks;
            s.CacheHit = cacheHit;
            return s;
        }

        private static string QualitySelector(string quality)
        {
            if (quality == "low") { return "\"bestaudio[abr<=70]/bestaudio/best\""; }
            if (quality == "std") { return "\"bestaudio[abr<=128]/bestaudio/best\""; }
            return "bestaudio/best";
        }

        // ============ 一B、下载【完整视频】（不解码、不生成波形） ============
        public string DownloadVideo(string url, string outDir, string quality, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            url = SourceInput.NormalizeOrThrow(url, EmitLog);
            token.ThrowIfCancellationRequested();
            Tools.Ensure();
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(outDir);

            // 视频下载使用独立工作目录，绝不触碰当前音频会话的 session-* 目录
            using (Workspace ws = Workspace.CreateVideo())
            {
                string workDir = ws.Dir;
                string template = Path.Combine(workDir, "media.%(ext)s");
                string titleFile = Path.Combine(workDir, "title.txt");
                string args = "--no-warnings --newline --no-playlist --no-mtime" +
                              " --print-to-file " + CmdLine.Quote("%(title)s") + " " + CmdLine.Quote(titleFile) +
                              " --retries 10 --fragment-retries 10 --socket-timeout 20" +
                               " --ffmpeg-location " + CmdLine.Quote(Tools.FfmpegPath) +
                              " --merge-output-format mp4" +
                              " -f " + VideoQualitySelector(quality) +
                              " -o " + CmdLine.Quote(template) + " " + CmdLine.Quote(url);

                EmitStatus("正在下载视频 …");
                int code = RunYtDlp(args, token);
                token.ThrowIfCancellationRequested();
                if (code != 0)
                {
                    throw new InvalidOperationException("视频下载失败（yt-dlp 退出码 " + code +
                        "）。请检查网址是否正确，或该内容是否需要登录。");
                }

                string src = PickMediaFile(workDir);
                if (src == null)
                {
                    EmitLog("工作目录内容：" + ListDir(workDir));
                    throw new InvalidOperationException("没有找到下载到的视频文件。");
                }
                string title = ReadFirstLine(titleFile);
                if (string.IsNullOrEmpty(title)) { title = "video"; }
                EmitLog("已下载视频：" + Path.GetFileName(src) + "（" + (new FileInfo(src).Length / 1024) + " KB）");
                EmitLog("标题：" + title);

                // 完整视频保存到用户目录（中文/空格路径由 .NET 处理，不交给外部程序）
                string srcExt = Path.GetExtension(src);
                string keepName = Naming.ExportFileName(title, "", srcExt, 120, "video");
                string keepPath = Naming.UniquePath(Path.Combine(outDir, keepName));
                token.ThrowIfCancellationRequested();
                File.Copy(src, keepPath, false);
                EmitLog("视频已保存：" + keepPath);
                return keepPath;
            }
        }

        private static string VideoQualitySelector(string quality)
        {
            if (quality == "low") { return "\"bestvideo[height<=720]+bestaudio/bestvideo[height<=720]/best\""; }
            if (quality == "std") { return "\"bestvideo[height<=1080]+bestaudio/bestvideo[height<=1080]/best\""; }
            return "\"bestvideo+bestaudio/best\"";
        }

        /// <summary>
        /// 载入本地音频/视频文件：跳过 yt-dlp，也不复制原文件 ——
        /// 直接以原路径交给 ffmpeg / 播放器；生成的 WAV 仅作为「按区间快速读取波形」的缓存。
        /// </summary>
        public AudioSession LoadLocal(string path, string workDir, CancellationToken token,
                                      Action<double, float[], double> onProgress = null)
        {
            token.ThrowIfCancellationRequested();

            // 网络（UNC）路径会在载入时向该主机发起 SMB 连接，可能把本机 NTLM 凭据交给对方，
            // 因此直接拒绝，要求先复制到本地磁盘。
            if (SourceInput.IsUncPath(path))
            {
                throw new InvalidOperationException(
                    "不支持网络路径（\\\\ 开头）。载入它会向该地址发起 SMB 连接并可能泄露本机凭据；" +
                    "请先把文件复制到本地磁盘再载入。");
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("找不到本地文件：" + path, path);
            }
            Tools.Ensure();
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(workDir);

            string src = path;
            EmitStatus("正在载入本地文件 …");
            EmitProgress(-1);

            string title = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(title)) { title = "audio"; }
            EmitLog("本地文件：" + path + "（" + (new FileInfo(path).Length / 1024) + " KB）");
            EmitLog("标题：" + title);

            token.ThrowIfCancellationRequested();
            double dur = ProbeDuration(src, token);
            EmitLog("完整时长：" + Fmt.Len(dur) + "（" + dur.ToString("0.0") + " 秒）");
            token.ThrowIfCancellationRequested();
            if (dur < Limits.MinClipSeconds)
            {
                throw new InvalidOperationException("音频时长为 0，或无法识别该文件格式。");
            }

            // 波形缓存 WAV：与下载路径同规则，44.1k 单声道；超长音频降到 22.05k 以控制体积。
            int rate = dur > 900 ? 22050 : 44100;
            string wav = NewPreviewWavPath(workDir);
            EmitStatus("正在解码并绘制波形（" + rate / 1000 + " kHz 单声道）…");
            bool cacheHit;
            float[] peaks = DecodeWithPeaksCached(src, wav, rate, PeakBuckets, dur, token, onProgress,
                                                  out cacheHit);
            token.ThrowIfCancellationRequested();

            AudioSession s = new AudioSession();
            s.SourcePath = src;
            s.PreviewWav = wav;
            s.PlaybackPath = path;      // 试听直接用原文件
            s.Title = title;
            s.Duration = dur;
            s.FormatNote = DetectFormatNote(path);
            s.Peaks = peaks;
            s.CacheHit = cacheHit;
            return s;
        }

        /// <summary>
        /// 试听 WAV 使用唯一文件名：万一上一份仍被外部程序占用，
        /// 也不会因为无法覆盖而让新的载入失败。
        /// </summary>
        private static string NewPreviewWavPath(string workDir)
        {
            return Path.Combine(workDir, "preview-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".wav");
        }

        /// <summary>
        /// ffmpeg 生成试听文件失败时，依据 stderr 给出更贴近真实原因的提示。
        /// </summary>
        private static string PreviewFailHint(string note)
        {
            if (!string.IsNullOrEmpty(note) &&
                note.IndexOf("Permission denied", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "试听文件被其他程序占用，无法写入，请关闭占用它的程序后重试。";
            }
            return "请确认它是音频或视频文件。";
        }

        private static string DetectFormatNote(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext.Length > 1 ? ext.Substring(1) : ext;
        }

        // ============ 二、从本地文件裁剪出片段 ============
        public string CutLocalFile(string src, double start, double dur, string format,
                                   string outDir, string baseName, CancellationToken token)
        {
            return CutLocalFile(src, start, dur, ExportOptions.Defaults(format), outDir, baseName, token);
        }

        public string CutLocalFile(string src, double start, double dur, ExportOptions opts,
                                   string outDir, string baseName, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Limits.IsValidClipDuration(dur))
            {
                throw new InvalidOperationException(
                    "选区为空或过短：结束时间必须大于开始时间，且不短于 0.05 秒。");
            }
            if (opts == null) { throw new ArgumentException("缺少导出参数。"); }
            string optErr = opts.Validate(dur);
            if (optErr != null) { throw new ArgumentException(optErr); }
            AudioFormat fmt = AudioFormats.Require(opts.Format);
            Tools.Ensure();
            token.ThrowIfCancellationRequested();
            string ext = fmt.Id;
            Directory.CreateDirectory(outDir);

            // 每次导出使用独立临时目录：成功、失败、取消都会在 Dispose 时清理临时文件
            using (Workspace ws = Workspace.CreateExport())
            {
                string tmpOut = Path.Combine(ws.Dir, "export-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "." + ext);
                string note;
                EmitStatus("正在裁剪并转码 …");
                EmitProgress(-1);
                int code = RunExportFfmpeg(src, tmpOut, opts, (double?)start, (double?)dur, dur, token, out note);
                token.ThrowIfCancellationRequested();
                if (code != 0)
                {
                    throw new InvalidOperationException("裁剪失败（ffmpeg 退出码 " + code + "）。" +
                        (note.Length > 0 ? " " + note : ""));
                }
                if (!File.Exists(tmpOut))
                {
                    throw new InvalidOperationException("裁剪失败：没有生成输出文件。");
                }
                string name = Naming.PrepareBaseName(baseName, ext, "audio");
                string finalPath = Naming.UniquePath(Path.Combine(outDir, name + "." + ext));
                token.ThrowIfCancellationRequested();
                try
                {
                    File.Copy(tmpOut, finalPath, false);
                }
                catch (Exception)
                {
                    try { if (File.Exists(finalPath)) { File.Delete(finalPath); } } catch (Exception) { }
                    throw;
                }
                EmitLog("已保存：" + finalPath);
                return finalPath;
            }
        }

        /// <summary>记录本轮导出参数与 m4a 直通/重编码决策，再调用 ffmpeg。</summary>
        private int RunExportFfmpeg(string src, string dst, ExportOptions opts,
                                    double? ss, double? t, double clipDuration,
                                    CancellationToken token, out string note)
        {
            AudioFormat fmt = AudioFormats.Require(opts.Format);
            EmitLog("导出参数：格式 " + fmt.Id +
                    (fmt.HasBitrate ? "，码率 " + opts.EffectiveBitrateKbps + " kbps" : "，无损") +
                    "，滤镜：" + opts.DescribeFilters());
            if (fmt.Id == "m4a")
            {
                if (FfmpegArgs.UsesM4aCopy(src, opts))
                {
                    EmitLog("m4a：源为兼容格式且未启用滤镜，音频流直通复制。");
                }
                else if (opts.HasFilters && FfmpegArgs.IsM4aCompatibleSource(src))
                {
                    EmitLog("m4a：检测到滤镜，不再直通，强制重编码为 AAC（" +
                            opts.EffectiveBitrateKbps + " kbps）。");
                }
                else
                {
                    EmitLog("m4a：源不兼容直通（仅 .m4a/.mp4/.aac 且无滤镜可直通），重编码为 AAC（" +
                            opts.EffectiveBitrateKbps + " kbps）。");
                }
            }
            string args = FfmpegArgs.Build(src, dst, opts, ss, t, clipDuration);
            // -progress pipe:1：ffmpeg 按 key=value 输出机器可读进度，用于导出进度条；
            // -nostats 同时关掉 stderr 里的人类可读统计行，保持日志干净。
            return RunFfmpegWithProgress("-progress pipe:1 -nostats " + args, token, clipDuration, out note);
        }

        /// <summary>
        /// 与 <see cref="RunFfmpeg"/> 相同，但解析 stdout 上的 ffmpeg 进度块，
        /// 按片段时长换算百分比并通过 Progress 事件上报（0..100）。
        /// out_time_ms 的单位其实是微秒（ffmpeg 的历史命名），这里按微秒换算。
        /// </summary>
        private int RunFfmpegWithProgress(string args, CancellationToken token, double clipDuration, out string note)
        {
            StringBuilder sb = new StringBuilder();
            object gate = new object();
            double durSec = clipDuration > 0.05 ? clipDuration : 0;
            int lastPct = -1;
            Action<string> onOut = delegate(string line)
            {
                if (string.IsNullOrEmpty(line) || durSec <= 0) { return; }
                Match m = Regex.Match(line, @"^out_time_ms=(-?\d+)");
                if (!m.Success) { return; }
                long us;
                if (!long.TryParse(m.Groups[1].Value, NumberStyles.Integer,
                                   CultureInfo.InvariantCulture, out us)) { return; }
                double sec = us / 1000000.0;
                if (sec < 0) { sec = 0; }
                int pct = (int)Math.Round(sec / durSec * 100.0);
                if (pct < 0) { pct = 0; }
                if (pct > 100) { pct = 100; }
                if (pct == lastPct) { return; }
                lastPct = pct;
                EmitStatus("正在裁剪并转码 " + pct + "%");
                EmitProgress(pct);
            };
            Action<string> onErr = delegate(string line)
            {
                if (string.IsNullOrEmpty(line)) { return; }
                lock (sb)
                {
                    if (sb.Length < 2000) { sb.AppendLine(line); }
                }
                EmitLog("[ffmpeg] " + line);
            };
            int code = ProcessRunner.Run(Tools.FfmpegPath, args, token, onOut, onErr);
            lock (sb) { note = sb.ToString().Trim(); }
            return code;
        }

        // ============ 三、波形峰值 ============
        public float[] BuildPeaks(string wavPath, int buckets)
        {
            double seconds;
            return PeakReader.ReadPeaksFromWav(wavPath, buckets, out seconds);
        }

        /// <summary>
        /// 带持久化缓存的波形解码：命中时跳过 ffmpeg 全文件解码，仅物化预览 WAV；
        /// 未命中走原解码链并 best-effort 写入缓存（缓存故障绝不影响主流程）。
        /// </summary>
        public float[] DecodeWithPeaksCached(string src, string wavPath, int rate, int buckets,
                                             double duration, CancellationToken token,
                                             Action<double, float[], double> onProgress,
                                             out bool cacheHit)
        {
            cacheHit = false;
            string key = null;
            float[] cached;
            if (PreviewCache.TryGet(src, rate, buckets, duration, out cached, out key))
            {
                if (onProgress != null) { onProgress(duration, null, 0); }
                token.ThrowIfCancellationRequested();
                if (PreviewCache.Materialize(key, wavPath))
                {
                    cacheHit = true;
                    EmitLog("命中波形缓存，跳过 ffmpeg 全文件解码。");
                    if (onProgress != null) { onProgress(duration, cached, 1); }
                    return cached;
                }
            }

            float[] peaks = DecodeWithPeaks(src, wavPath, rate, buckets, duration, token, onProgress);
            try
            {
                string now = PreviewCache.ComputeKey(src, rate, buckets, duration);
                if (string.IsNullOrEmpty(key) || key == now)
                {
                    PreviewCache.Put(src, rate, buckets, duration, peaks, wavPath, now);
                }
            }
            catch (Exception) { }
            return peaks;
        }

        /// <summary>
        /// 后台预热：为长音频预先填充波形缓存。失败/取消均静默返回 false，不影响界面。
        /// </summary>
        public static bool WarmPreviewCache(string src, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(src) || !File.Exists(src)) { return false; }
            double dur = ProbeDuration(src, token);
            if (dur < Limits.MinClipSeconds) { return false; }
            int rate = dur > 900 ? 22050 : 44100;
            float[] cached;
            string key;
            if (PreviewCache.TryGet(src, rate, PeakBuckets, dur, out cached, out key)) { return true; }
            using (Workspace ws = Workspace.Create("warm"))
            {
                string wav = Path.Combine(ws.Dir, "preview.wav");
                Extractor ex = new Extractor();
                bool hit;
                ex.DecodeWithPeaksCached(src, wav, rate, PeakBuckets, dur, token, null, out hit);
                // DecodeWithPeaksCached 首次只负责填充缓存；回读校验确认条目确实可命中
                float[] check;
                return PreviewCache.TryGet(src, rate, PeakBuckets, dur, out check, out key);
            }
        }

        /// <summary>
        /// 一次 ffmpeg 调用同时做两件事：
        ///   · 把 16bit 单声道 PCM 写到 stdout —— 供「边解码边算包络」，实现渐进绘制
        ///   · 写出 WAV 文件 —— 供后续放大时按区间快速读取波形
        /// onProgress(duration, peaks, fraction)：开始时给 (dur, null, 0)。
        /// </summary>
        public float[] DecodeWithPeaks(string src, string wavPath, int rate, int buckets,
                                       double duration, CancellationToken token,
                                       Action<double, float[], double> onProgress)
        {
            token.ThrowIfCancellationRequested();
            if (buckets < 16) { buckets = 16; }
            float[] peaks = new float[buckets];
            long totalSamples = (long)Math.Max(1.0, duration * rate);

            if (onProgress != null) { onProgress(duration, null, 0); }

            string args = "-hide_banner -loglevel error -nostdin -y -i " + CmdLine.Quote(src) +
                          " -vn -ac 1 -ar " + rate + " -f s16le pipe:1" +
                          " -vn -ac 1 -ar " + rate + " -c:a pcm_s16le " + CmdLine.Quote(wavPath);

            ProcessStartInfo psi = new ProcessStartInfo(Tools.FfmpegPath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process p = new Process())
            {
                p.StartInfo = psi;
                StringBuilder errBuf = new StringBuilder();
                object errLock = new object();
                DataReceivedEventHandler errHandler = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) { return; }
                    lock (errLock)
                    {
                        if (errBuf.Length < 4000) { errBuf.AppendLine(e.Data); }
                    }
                };
                p.ErrorDataReceived += errHandler;
                try
                {
                    p.Start();
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                    throw new InvalidOperationException("无法启动解码进程：" + ex.Message);
                }

                using (token.Register(delegate { ProcessRunner.KillTreeAsync(p); }))
                {
                    try
                    {
                        // stderr 必须持续读走，否则管道写满会把 ffmpeg 卡死；
                        // 用 BeginErrorReadLine 异步读取，WaitForExit 后再读缓冲区，避免线程竞争。
                        p.BeginErrorReadLine();
                        Stream input = p.StandardOutput.BaseStream;
                        byte[] buf = new byte[1 << 16];
                        long done = 0;
                        long lastPost = -1000;
                        Stopwatch sw = Stopwatch.StartNew();

                        while (true)
                        {
                            if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                            int got;
                            try { got = input.Read(buf, 0, buf.Length); }
                            catch (Exception)
                            {
                                if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                                break;
                            }
                            if (got <= 0) { break; }

                            int frames = got / 2;
                            for (int k = 0; k < frames; k++)
                            {
                                int v = (short)(buf[k * 2] | (buf[k * 2 + 1] << 8));
                                int a = v < 0 ? -v : v;
                                long idx = done + k;
                                int b = (int)(idx * buckets / totalSamples);
                                if (b < 0) { b = 0; }
                                if (b >= buckets) { b = buckets - 1; }
                                float f = a / 32768f;
                                if (f > peaks[b]) { peaks[b] = f; }
                            }
                            done += frames;

                            if (onProgress != null && sw.ElapsedMilliseconds - lastPost >= 80)
                            {
                                lastPost = sw.ElapsedMilliseconds;
                                double frac = done / (double)totalSamples;
                                if (frac > 1) { frac = 1; }
                                onProgress(duration, (float[])peaks.Clone(), frac);
                            }
                        }

                        token.ThrowIfCancellationRequested();
                        if (!p.WaitForExit(10000))
                        {
                            if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                            ProcessRunner.KillTree(p);
                            try { p.WaitForExit(3000); } catch (Exception) { }
                            throw new InvalidOperationException("解码超时（ffmpeg 未在预期时间内结束）。");
                        }
                        // 无参 WaitForExit 确保异步 stderr 回调全部结束，避免并发读取 StringBuilder
                        p.WaitForExit();
                        token.ThrowIfCancellationRequested();
                        int code = p.ExitCode;
                        string note;
                        lock (errLock) { note = errBuf.ToString().Trim(); }
                        if (code != 0)
                        {
                            if (note.Length > 0) { EmitLog("ffmpeg: " + note); }
                            throw new InvalidOperationException("解码失败（ffmpeg 退出码 " + code + "）。" +
                                PreviewFailHint(note));
                        }
                        return peaks;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (InvalidOperationException) { throw; }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                        throw new InvalidOperationException("解码失败：" + ex.Message);
                    }
                    finally
                    {
                        // 若中途异常/取消，确保进程不会留在后台
                        try
                        {
                            if (!p.HasExited) { ProcessRunner.KillTreeAsync(p); }
                        }
                        catch (Exception) { }
                    }
                }
            }
        }

        // ============ 兼容旧版：一次性下载片段 ============
        public ExtractionResult Run(ExtractionRequest req, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (req == null) { throw new InvalidOperationException("缺少下载参数。"); }
            if (!string.IsNullOrEmpty(req.Url))
            {
                req.Url = SourceInput.NormalizeOrThrow(req.Url, EmitLog);
            }
            token.ThrowIfCancellationRequested();
            if (req.Duration > 0 && !Limits.IsValidClipDuration(req.Duration))
            {
                throw new InvalidOperationException("选区为空或过短：时长不短于 0.05 秒。");
            }
            if (req.Options == null) { req.Options = ExportOptions.Defaults("mp3"); }
            ExportOptions opts = req.Options;
            string optErr = opts.Validate(req.Duration > 0 ? req.Duration : double.PositiveInfinity);
            if (optErr != null) { throw new ArgumentException(optErr); }
            AudioFormat fmt = AudioFormats.Require(opts.Format);
            Tools.Ensure();
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(req.OutDir)) { req.OutDir = Environment.CurrentDirectory; }
            Directory.CreateDirectory(req.OutDir);

            using (Workspace ws = Workspace.CreateCli())
            {
                string tempDir = ws.Dir;
                bool wantSection = req.Duration > 0 && !req.NoSection;
                bool cutLater = req.Duration > 0 && req.NoSection;
                string template = Path.Combine(tempDir, "media.%(ext)s");
                string titleFile = Path.Combine(tempDir, "title.txt");
                string common =
                    "--no-warnings --newline --no-playlist --no-mtime" +
                    " --print-to-file " + CmdLine.Quote("%(title)s") + " " + CmdLine.Quote(titleFile) +
                    " --retries 10 --fragment-retries 10 --socket-timeout 20" +
                     " --ffmpeg-location " + CmdLine.Quote(Tools.FfmpegPath) +
                    " -f bestaudio/best -o " + CmdLine.Quote(template);

                EmitLog("临时目录：" + tempDir);
                int code = -1;
                if (wantSection)
                {
                    EmitStatus("正在下载音频片段 " + Fmt.Num(req.Start) + "s ~ " +
                               Fmt.Num(req.Start + req.Duration) + "s …");
                    string section = "*" + Fmt.Num(req.Start) + "-" + Fmt.Num(req.Start + req.Duration);
                    code = RunYtDlp(common + " --download-sections " + CmdLine.Quote(section) + " " + CmdLine.Quote(req.Url), token);
                }
                token.ThrowIfCancellationRequested();
                if (!wantSection || code != 0)
                {
                    if (wantSection && code != 0)
                    {
                        EmitLog("片段模式未成功（退出码 " + code + "），改为下载完整音频后再裁剪 …");
                        cutLater = true;
                        DeleteFilesIn(tempDir);
                    }
                    token.ThrowIfCancellationRequested();
                    EmitStatus("正在下载完整音频 …");
                    code = RunYtDlp(common + " " + CmdLine.Quote(req.Url), token);
                }
                token.ThrowIfCancellationRequested();
                if (code != 0)
                {
                    throw new InvalidOperationException("下载失败（yt-dlp 退出码 " + code +
                        "）。请检查网址是否正确，或该内容是否需要登录。");
                }

                string src = PickMediaFile(tempDir);
                if (src == null)
                {
                    EmitLog("临时目录内容：" + ListDir(tempDir));
                    throw new InvalidOperationException("没有找到下载到的音频文件。");
                }
                string title = ReadFirstLine(titleFile);
                if (string.IsNullOrEmpty(title)) { title = Path.GetFileNameWithoutExtension(src); }

                double clipDur = req.Duration > 0 ? req.Duration : ProbeDuration(src, token);
                token.ThrowIfCancellationRequested();
                string clipErr = opts.Validate(clipDur);
                if (clipErr != null) { throw new ArgumentException(clipErr); }

                string ext = fmt.Id;
                string fileName = Naming.ExportFileName(title, Naming.BuildSuffix(req.Start, req.Duration), ext, 120, "audio");
                string finalPath = Naming.UniquePath(Path.Combine(req.OutDir, fileName));
                string tmpOut = Path.Combine(tempDir, "output." + ext);

                EmitStatus("正在生成 " + ext.ToUpperInvariant() + " 文件 …");
                EmitProgress(-1);
                double? ss = cutLater ? (double?)req.Start : null;
                double? t = cutLater ? (double?)req.Duration : null;
                string note;
                int fc = RunExportFfmpeg(src, tmpOut, opts, ss, t, clipDur, token, out note);
                token.ThrowIfCancellationRequested();
                if (fc != 0)
                {
                    throw new InvalidOperationException("音频转码失败（ffmpeg 退出码 " + fc + "）。" +
                        (note.Length > 0 ? " " + note : ""));
                }
                if (!File.Exists(tmpOut))
                {
                    throw new InvalidOperationException("音频转码失败：没有生成输出文件。");
                }

                token.ThrowIfCancellationRequested();
                try
                {
                    File.Copy(tmpOut, finalPath, false);
                }
                catch (Exception)
                {
                    try { if (File.Exists(finalPath)) { File.Delete(finalPath); } } catch (Exception) { }
                    throw;
                }
                double dur = ProbeDuration(finalPath, token);
                EmitProgress(100);
                EmitLog("已保存：" + finalPath);
                return new ExtractionResult { FilePath = finalPath, Duration = dur };
            }
        }

        // ---------------- 内部实现 ----------------

        private static void DeleteFilesIn(string dir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    string n = Path.GetFileName(f);
                    if (string.Equals(n, ".lock", StringComparison.OrdinalIgnoreCase)) { continue; }
                    try { File.Delete(f); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        internal static string PickMediaFile(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { return null; }
            string[] exts = { ".m4a", ".mp4", ".aac", ".webm", ".opus", ".mp3", ".ogg", ".mka", ".wav", ".flac", ".mkv" };
            string best = null;
            long bestLen = -1;
            string[] files = Directory.GetFiles(dir);
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (string f in files)
                {
                    string fn = Path.GetFileName(f);
                    // 跳过本程序自己的缓存/临时文件，避免清理失败时被误选成本次下载结果
                    if (fn.StartsWith("preview-", StringComparison.OrdinalIgnoreCase)) { continue; }
                    if (fn.StartsWith("export-", StringComparison.OrdinalIgnoreCase)) { continue; }
                    if (fn.StartsWith("output.", StringComparison.OrdinalIgnoreCase)) { continue; }
                    if (string.Equals(fn, ".lock", StringComparison.OrdinalIgnoreCase)) { continue; }
                    string e = Path.GetExtension(f).ToLowerInvariant();
                    if (pass == 0)
                    {
                        bool ok = false;
                        for (int i = 0; i < exts.Length; i++) { if (exts[i] == e) { ok = true; break; } }
                        if (!ok) { continue; }
                    }
                    else if (e == ".part" || e == ".ytdl" || e == ".txt" || e == ".json" ||
                             e == ".description" || e == ".temp" || e == ".tmp" || e == ".lock" || e == "" ||
                             e == ".srt" || e == ".vtt" || e == ".ass" || e == ".lrc" ||
                             e == ".jpg" || e == ".jpeg" || e == ".png" || e == ".webp" ||
                             fn.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
                             fn.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    long len = new FileInfo(f).Length;
                    if (len > bestLen) { bestLen = len; best = f; }
                }
                if (best != null) { return best; }
            }
            return best;
        }

        private static string ListDir(string dir)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (string f in Directory.GetFiles(dir))
                {
                    sb.Append(Path.GetFileName(f)).Append(" (").Append(new FileInfo(f).Length).Append("B) ");
                }
                return sb.Length == 0 ? "（空）" : sb.ToString();
            }
            catch (Exception e) { return "读取失败：" + e.Message; }
        }

        private static string ReadFirstLine(string path)
        {
            try
            {
                if (!File.Exists(path)) { return null; }
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string s = lines[i].Trim();
                    if (s.Length > 0) { return s; }
                }
            }
            catch (Exception) { }
            return null;
        }

        private int RunYtDlp(string args, CancellationToken token)
        {
            return ProcessRunner.Run(Tools.YtDlpPath, args, token, OnYtDlpLine, OnYtDlpLine);
        }

        private int RunFfmpeg(string args, CancellationToken token, out string note)
        {
            StringBuilder sb = new StringBuilder();
            Action<string> onLine = delegate(string line)
            {
                if (string.IsNullOrEmpty(line)) { return; }
                lock (sb)
                {
                    if (sb.Length < 2000) { sb.AppendLine(line); }
                }
                EmitLog("[ffmpeg] " + line);
            };
            int code = ProcessRunner.Run(Tools.FfmpegPath, args, token, onLine, onLine);
            lock (sb) { note = sb.ToString().Trim(); }
            return code;
        }

        public int RunFfmpegPublic(string args, out string note, CancellationToken token = default(CancellationToken))
        {
            return RunFfmpeg(args, token, out note);
        }

        private void OnYtDlpLine(string line)
        {
            Match m = Regex.Match(line, @"^\[download\]\s+([0-9]{1,3}(?:\.[0-9]+)?)%");
            if (m.Success)
            {
                double pct;
                if (double.TryParse(m.Groups[1].Value, NumberStyles.Float,
                                    CultureInfo.InvariantCulture, out pct))
                {
                    int v = (int)Math.Round(pct);
                    if (v < 0) { v = 0; }
                    if (v > 100) { v = 100; }
                    EmitStatus("下载中 " + v + "%");
                    EmitProgress(v);
                    return;
                }
            }
            if (line.Trim().Length == 0) { return; }
            bool keep = !line.StartsWith("[download]")
                        || line.IndexOf("Destination", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("Merging", StringComparison.OrdinalIgnoreCase) >= 0;
            if (keep) { EmitLog(line); }
        }

        private void EmitLog(string s) { Action<string> h = Log; if (h != null) { h(s); } }
        private void EmitStatus(string s) { Action<string> h = Status; if (h != null) { h(s); } }
        private void EmitProgress(int p) { Action<int> h = Progress; if (h != null) { h(p); } }

        internal static double ProbeDuration(string path)
        {
            return ProbeDuration(path, CancellationToken.None);
        }

        internal static double ProbeDuration(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                StringBuilder err = new StringBuilder();
                object gate = new object();
                Action<string> onLine = delegate(string line)
                {
                    if (line == null) { return; }
                    lock (gate)
                    {
                        if (err.Length < 8000) { err.AppendLine(line); }
                    }
                };
                // 用统一 ProcessRunner：可取消、带 15 秒超时、持续读走 stdout/stderr
                ProcessRunner.Run(Tools.FfmpegPath, "-hide_banner -i " + CmdLine.Quote(path),
                                  token, null, onLine, 15000);
                token.ThrowIfCancellationRequested();
                string text;
                lock (gate) { text = err.ToString(); }
                Match m = Regex.Match(text, @"Duration:\s*(\d+):(\d{1,2}):(\d{1,2}(?:\.\d+)?)");
                if (m.Success)
                {
                    double h = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    double mi = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    double se = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    return h * 3600 + mi * 60 + se;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }
            return 0;
        }
    }
}
