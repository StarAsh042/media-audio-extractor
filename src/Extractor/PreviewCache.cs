using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MediaAudioExtractor
{
    /// <summary>
    /// 持久化波形/预览缓存：以源文件内容指纹为键，保存计算好的整段峰值包络与单声道 WAV。
    /// 缓存是可丢弃的派生数据：校验失败、目录不可写或空间不足时一律降级为直接解码，绝不阻塞载入。
    /// </summary>
    internal static class PreviewCache
    {
        private const int MaxEntries = 8;
        private const long MaxBytes = 2L * 1024 * 1024 * 1024;
        private const int TtlDays = 30;
        private const int EdgeBytes = 64 * 1024;
        private const string EnvDir = "MEDIA_AUDIO_EXTRACTOR_CACHE_DIR";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName,
                                                  IntPtr lpSecurityAttributes);

        /// <summary>缓存根目录；可用 MEDIA_AUDIO_EXTRACTOR_CACHE_DIR 覆盖（诊断/测试用）。</summary>
        public static string CacheDir
        {
            get
            {
                string overrideDir = Environment.GetEnvironmentVariable(EnvDir);
                if (!string.IsNullOrEmpty(overrideDir)) { return overrideDir; }
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MediaAudioExtractor", "cache");
            }
        }

        /// <summary>命中计数（自检用，验证命中时确实跳过了 ffmpeg 解码）。</summary>
        public static int Hits;
        public static int Misses;

        public static string ComputeKey(string src, int rate, int buckets, double duration)
        {
            FileInfo fi = new FileInfo(src);
            long len = fi.Length;
            long mtime = fi.LastWriteTimeUtc.Ticks;
            string head = rate.ToString(CultureInfo.InvariantCulture) + "|" +
                          buckets.ToString(CultureInfo.InvariantCulture) + "|" +
                          duration.ToString("R", CultureInfo.InvariantCulture) + "|" +
                          ToolManifest.FfmpegSha256 + "|" +
                          len.ToString(CultureInfo.InvariantCulture) + "|" +
                          mtime.ToString(CultureInfo.InvariantCulture);

            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                                                  1 << 16))
            {
                byte[] headBytes = Encoding.UTF8.GetBytes(head);
                sha.TransformBlock(headBytes, 0, headBytes.Length, null, 0);
                byte[] buf = new byte[EdgeBytes];
                int got = fs.Read(buf, 0, buf.Length);
                sha.TransformBlock(buf, 0, got, null, 0);
                if (len > EdgeBytes)
                {
                    long tail = EdgeBytes;
                    if (len < tail * 2) { tail = len - EdgeBytes; }
                    fs.Seek(len - tail, SeekOrigin.Begin);
                    int need = (int)tail;
                    int off = 0;
                    while (off < need)
                    {
                        int n = fs.Read(buf, off, need - off);
                        if (n <= 0) { break; }
                        off += n;
                    }
                    sha.TransformBlock(buf, 0, off, null, 0);
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").Substring(0, 32);
            }
        }

        public static bool TryGet(string src, int rate, int buckets, double duration,
                                  out float[] peaks, out string cacheKey)
        {
            peaks = null;
            cacheKey = null;
            try
            {
                cacheKey = ComputeKey(src, rate, buckets, duration);
                string entry = Path.Combine(CacheDir, cacheKey);
                string lockPath = Path.Combine(entry, ".lock");
                if (!Directory.Exists(entry)) { Misses++; return false; }
                FileStream fsLock = TryOpenLock(lockPath);
                if (fsLock == null) { Misses++; return false; }
                try
                {
                    if (ValidateEntry(entry, cacheKey, rate, buckets, duration, out peaks))
                    {
                        try { Directory.SetLastAccessTimeUtc(entry, DateTime.UtcNow); } catch (Exception) { }
                        Hits++;
                        return true;
                    }
                }
                finally
                {
                    try { fsLock.Dispose(); } catch (Exception) { }
                }
                Misses++;
                TryDeleteEntry(entry, lockPath);
                peaks = null;
                return false;
            }
            catch (Exception)
            {
                Misses++;
                peaks = null;
                return false;
            }
        }

        public static void Put(string src, int rate, int buckets, double duration,
                               float[] peaks, string wavPath, string cacheKey)
        {
            try
            {
                if (peaks == null || peaks.Length != buckets || !File.Exists(wavPath)) { return; }
                if (string.IsNullOrEmpty(cacheKey))
                { cacheKey = ComputeKey(src, rate, buckets, duration); }
                string root = CacheDir;
                Directory.CreateDirectory(root);
                string entry = Path.Combine(root, cacheKey);
                if (Directory.Exists(entry)) { return; }

                string tmp = Path.Combine(root, ".tmp-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmp);
                    StringBuilder meta = new StringBuilder();
                    meta.AppendLine("key=" + cacheKey);
                    meta.AppendLine("rate=" + rate.ToString(CultureInfo.InvariantCulture));
                    meta.AppendLine("buckets=" + buckets.ToString(CultureInfo.InvariantCulture));
                    meta.AppendLine("duration=" + duration.ToString("R", CultureInfo.InvariantCulture));
                    meta.AppendLine("ffmpeg=" + ToolManifest.FfmpegSha256);
                    meta.AppendLine("created=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                    File.WriteAllText(Path.Combine(tmp, "meta.txt"), meta.ToString(), Encoding.UTF8);

                    byte[] raw = new byte[peaks.Length * 4];
                    Buffer.BlockCopy(peaks, 0, raw, 0, raw.Length);
                    File.WriteAllBytes(Path.Combine(tmp, "peaks.bin"), raw);

                    string dstWav = Path.Combine(tmp, "preview.wav");
                    if (!CopyOrLinkWav(wavPath, dstWav))
                    {
                        TryDeleteEntry(tmp, null);
                        return;
                    }
                    float[] check;
                    if (!ValidateEntry(tmp, cacheKey, rate, buckets, duration, out check))
                    {
                        TryDeleteEntry(tmp, null);
                        return;
                    }
                    if (Directory.Exists(entry)) { TryDeleteEntry(entry, Path.Combine(entry, ".lock")); }
                    if (Directory.Exists(entry)) { TryDeleteEntry(tmp, null); return; }
                    Directory.Move(tmp, entry);
                    tmp = null;
                    try
                    {
                        using (FileStream fs = new FileStream(Path.Combine(entry, ".lock"),
                                                             FileMode.CreateNew, FileAccess.ReadWrite,
                                                             FileShare.None)) { }
                    }
                    catch (Exception) { }
                    Prune();
                }
                finally
                {
                    if (tmp != null) { TryDeleteEntry(tmp, null); }
                }
            }
            catch (Exception) { }
        }

        /// <summary>把缓存中的 WAV 硬链接/复制到工作目录；失败返回 false，由调用方回退直接解码。</summary>
        public static bool Materialize(string cacheKey, string destWavPath)
        {
            try
            {
                if (string.IsNullOrEmpty(cacheKey)) { return false; }
                string srcWav = Path.Combine(CacheDir, cacheKey, "preview.wav");
                if (!File.Exists(srcWav)) { return false; }
                if (File.Exists(destWavPath)) { File.Delete(destWavPath); }
                return CopyOrLinkWav(srcWav, destWavPath);
            }
            catch (Exception) { return false; }
        }

        private static bool CopyOrLinkWav(string src, string dst)
        {
            try
            {
                if (CreateHardLink(dst, src, IntPtr.Zero)) { return true; }
            }
            catch (Exception) { }
            try
            {
                File.Copy(src, dst, true);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool ValidateEntry(string entry, string key, int rate, int buckets,
                                          double duration, out float[] peaks)
        {
            peaks = null;
            try
            {
                string metaPath = Path.Combine(entry, "meta.txt");
                string wavPath = Path.Combine(entry, "preview.wav");
                string peaksPath = Path.Combine(entry, "peaks.bin");
                if (!File.Exists(metaPath) || !File.Exists(wavPath) || !File.Exists(peaksPath))
                { return false; }
                Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string[] lines = File.ReadAllLines(metaPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq > 0) { m[lines[i].Substring(0, eq).Trim()] = lines[i].Substring(eq + 1).Trim(); }
                }
                string v;
                double d;
                if (!m.TryGetValue("key", out v) || v != key) { return false; }
                if (!m.TryGetValue("rate", out v) || v != rate.ToString(CultureInfo.InvariantCulture))
                { return false; }
                if (!m.TryGetValue("buckets", out v) || v != buckets.ToString(CultureInfo.InvariantCulture))
                { return false; }
                if (!m.TryGetValue("ffmpeg", out v) || v != ToolManifest.FfmpegSha256) { return false; }
                if (!m.TryGetValue("duration", out v) ||
                    !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ||
                    Math.Abs(d - duration) > 0.01) { return false; }

                FileStream fs;
                int wavRate, channels;
                long totalSamples, dataOffset;
                if (!PeakReader.OpenWav(wavPath, out fs, out wavRate, out channels,
                                        out totalSamples, out dataOffset)) { return false; }
                long expected = (long)Math.Round(duration * rate);
                long wavBytes = new FileInfo(wavPath).Length - dataOffset;
                fs.Dispose();
                // ProbeDuration 只能解析到 0.01 秒，长音频下对应的采样数误差可达 rate*0.01；
                // 给 0.02 秒余量，字节数仍按实际采样数严格校验。
                long sampleTol = Math.Max(4L, (long)(rate * 0.02) + 4L);
                if (channels != 1 || wavRate != rate || Math.Abs(totalSamples - expected) > sampleTol ||
                    Math.Abs(wavBytes - totalSamples * 2L) > 2) { return false; }

                byte[] raw = File.ReadAllBytes(peaksPath);
                if (raw.Length != buckets * 4) { return false; }
                peaks = new float[buckets];
                Buffer.BlockCopy(raw, 0, peaks, 0, raw.Length);
                bool any = false;
                for (int i = 0; i < buckets; i++)
                {
                    float p = peaks[i];
                    if (float.IsNaN(p) || p < 0f || p > 1f) { peaks = null; return false; }
                    if (p > 0.001f) { any = true; }
                }
                if (duration > 0.5 && !any) { peaks = null; return false; }
                return true;
            }
            catch (Exception)
            {
                peaks = null;
                return false;
            }
        }

        private static FileStream TryOpenLock(string lockPath)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                                      FileShare.None, 1);
            }
            catch (Exception) { return null; }
        }

        private static void TryDeleteEntry(string entry, string lockPath)
        {
            try
            {
                if (lockPath != null)
                {
                    FileStream fs = TryOpenLock(lockPath);
                    if (fs == null) { return; }
                    try { fs.Dispose(); } catch (Exception) { }
                }
                Directory.Delete(entry, true);
            }
            catch (Exception) { }
        }

        /// <summary>按条目数、总字节数与 TTL 淘汰最旧且未被锁定的缓存条目。</summary>
        public static void Prune()
        {
            try
            {
                string root = CacheDir;
                if (!Directory.Exists(root)) { return; }
                string[] dirs = Directory.GetDirectories(root);
                List<string> entries = new List<string>();
                Dictionary<string, DateTime> accesses = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                for (int i = 0; i < dirs.Length; i++)
                {
                    string d = dirs[i];
                    string name = Path.GetFileName(d);
                    if (name.StartsWith(".tmp-", StringComparison.Ordinal))
                    {
                        TryDeleteEntry(d, null);
                        continue;
                    }
                    string lockPath = Path.Combine(d, ".lock");
                    // 先记录访问时间再探测锁：打开/创建 .lock 会刷新目录时间戳，污染淘汰顺序
                    accesses[d] = Directory.GetLastAccessTimeUtc(d);
                    FileStream fsLock = TryOpenLock(lockPath);
                    if (fsLock == null) { continue; }
                    try { fsLock.Dispose(); } catch (Exception) { }
                    string wav = Path.Combine(d, "preview.wav");
                    long bytes = File.Exists(wav) ? new FileInfo(wav).Length : 0;
                    entries.Add(d);
                    total += bytes;
                }
                entries.Sort(delegate(string a, string b)
                {
                    return accesses[a].CompareTo(accesses[b]);
                });
                DateTime cutoff = DateTime.UtcNow.AddDays(-TtlDays);
                for (int i = 0; i < entries.Count; i++)
                {
                    string d = entries[i];
                    bool newest = (i == entries.Count - 1);
                    bool expired = accesses[d] < cutoff;
                    if (expired || (!newest && (entries.Count > MaxEntries || total > MaxBytes)))
                    {
                        string wav = Path.Combine(d, "preview.wav");
                        if (File.Exists(wav)) { total -= new FileInfo(wav).Length; }
                        TryDeleteEntry(d, null);
                        entries.RemoveAt(i);
                        i--;
                    }
                }
            }
            catch (Exception) { }
        }

        public static int Clear()
        {
            int removed = 0;
            try
            {
                string root = CacheDir;
                if (!Directory.Exists(root)) { return 0; }
                string[] dirs = Directory.GetDirectories(root);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string d = dirs[i];
                    string lockPath = Path.Combine(d, ".lock");
                    if (Path.GetFileName(d).StartsWith(".tmp-", StringComparison.Ordinal))
                    { lockPath = null; }
                    FileStream fs = lockPath != null ? TryOpenLock(lockPath) : null;
                    if (lockPath != null && fs == null) { continue; }
                    if (fs != null) { try { fs.Dispose(); } catch (Exception) { } }
                    if (TryDeleteAndCount(d)) { removed++; }
                }
            }
            catch (Exception) { }
            return removed;
        }

        private static bool TryDeleteAndCount(string dir)
        {
            try { Directory.Delete(dir, true); return true; }
            catch (Exception) { return false; }
        }
    }
}
