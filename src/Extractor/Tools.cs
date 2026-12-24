using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  第三方命令行工具（yt-dlp / ffmpeg）：按清单校验后使用，不联网下载
    //  解析顺序：MEDIA_AUDIO_EXTRACTOR_TOOLS_DIR -> exe 旁挂 tools/ -> 用户级哈希化共享缓存
    // ------------------------------------------------------------------
    internal static class Tools
    {
        private static readonly object Sync = new object();
        private static string _dir;
        private static string _ytDlpPath;
        private static string _ffmpegPath;

        public const string ToolsDirEnvVar = "MEDIA_AUDIO_EXTRACTOR_TOOLS_DIR";

        public static string Dir { get { Ensure(); return _dir; } }
        public static string YtDlpPath { get { Ensure(); return _ytDlpPath; } }
        public static string FfmpegPath { get { Ensure(); return _ffmpegPath; } }

        internal static string YtDlpSha256ForTest { get { return ToolManifest.YtDlpSha256; } }
        internal static string FfmpegSha256ForTest { get { return ToolManifest.FfmpegSha256; } }

        internal static string CacheDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MediaAudioExtractor", "bin");
            }
        }

        public static void Ensure()
        {
            if (_dir != null) { return; }
            lock (Sync)
            {
                if (_dir != null) { return; }
                // 多个进程/多个自检实例可能同时解析：用命名互斥保护。
                bool owned = false;
                using (Mutex mutex = new Mutex(false, @"Local\MediaAudioExtractor.Tools"))
                {
                    try
                    {
                        try { owned = mutex.WaitOne(TimeSpan.FromMinutes(2)); }
                        catch (AbandonedMutexException) { owned = true; }
                        if (!owned)
                        {
                            throw new InvalidOperationException("等待工具目录准备超时，请稍后重试。");
                        }
                        _dir = ResolveDir();
                    }
                    finally
                    {
                        if (owned) { try { mutex.ReleaseMutex(); } catch (Exception) { } }
                    }
                }
            }
        }

        private static string ResolveDir()
        {
            // 1) 显式覆盖：只接受该目录，不回退其它来源，也不写缓存。
            string overrideDir = Environment.GetEnvironmentVariable(ToolsDirEnvVar);
            if (!string.IsNullOrEmpty(overrideDir))
            {
                string overrideHint = "请确认 " + ToolsDirEnvVar + " 指向的目录包含匹配版本的 yt-dlp.exe 与 ffmpeg.exe。";
                RequireVerified("环境变量 " + ToolsDirEnvVar + " 指向的目录",
                                Path.Combine(overrideDir, "yt-dlp.exe"),
                                Path.Combine(overrideDir, "ffmpeg.exe"), overrideHint);
                return Path.GetFullPath(overrideDir);
            }

            // 2) 与 exe 同级的 tools/：便携发布形态，直接使用，不复制（避免 101 MB 双份占用）。
            string appDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string sideDir = Path.Combine(appDir, "tools");
            string sideYt = Path.Combine(sideDir, "yt-dlp.exe");
            string sideFf = Path.Combine(sideDir, "ffmpeg.exe");
            if (File.Exists(sideYt) || File.Exists(sideFf))
            {
                string sideHint = "旁挂组件与程序清单不一致，请重新解压完整发布包（保持 exe 与 tools\\ 同级），" +
                                  "或使用 " + ToolsDirEnvVar + " 指向已校验的工具目录。";
                RequireVerified("程序旁挂目录 " + sideDir, sideYt, sideFf, sideHint);
                return sideDir;
            }

            // 3) 用户级共享缓存：按工具哈希分版本，跨程序版本复用。
            string cacheDir = CacheDir;
            if (Directory.Exists(cacheDir))
            {
                string cachedYt = FindCachedTool(cacheDir, "yt-dlp", ToolManifest.YtDlpSha256);
                string cachedFf = FindCachedTool(cacheDir, "ffmpeg", ToolManifest.FfmpegSha256);
                if (cachedYt != null && cachedFf != null)
                {
                    _ytDlpPath = cachedYt;
                    _ffmpegPath = cachedFf;
                    return cacheDir;
                }
                // 旧命名缓存存在但不匹配时明确报错，不覆盖（避免破坏其它共存版本）。
                string legacyYt = Path.Combine(cacheDir, "yt-dlp.exe");
                string legacyFf = Path.Combine(cacheDir, "ffmpeg.exe");
                if (File.Exists(legacyYt) || File.Exists(legacyFf))
                {
                    RequireVerified("共享缓存 " + cacheDir, legacyYt, legacyFf,
                                    "旧缓存与当前程序清单不一致；请运行 --cli --install-tools 安装匹配版本的工具，" +
                                    "或设置 " + ToolsDirEnvVar + "。程序不会覆盖或联网下载未校验的工具。");
                }
            }

            throw new InvalidOperationException(
                "找不到匹配版本的 yt-dlp / ffmpeg（不联网自动下载）。请将发布包中的 tools\\ 目录放在 exe 同级，" +
                "或运行 --cli --install-tools 安装到共享缓存，" +
                "或设置环境变量 " + ToolsDirEnvVar + " 指向已校验的工具目录。");
        }

        private static string FindCachedTool(string cacheDir, string name, string expect)
        {
            string[] candidates = new string[] {
                Path.Combine(cacheDir, CachedName(name, expect)),
                Path.Combine(cacheDir, name + ".exe")   // 兼容旧命名缓存
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                string actual = "";
                if (IsVerified(candidates[i], expect, out actual)) { return candidates[i]; }
            }
            return null;
        }

        internal static string CachedName(string name, string sha256)
        {
            return name + "-" + sha256.Substring(0, 12).ToUpperInvariant() + ".exe";
        }

        /// <summary>
        /// 将已校验的工具复制到用户级共享缓存（按哈希命名），供多份程序共用；不联网。
        /// </summary>
        internal static void InstallToCache(string sourceDir)
        {
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                throw new InvalidOperationException("工具目录不存在：" + sourceDir);
            }
            string ytSrc = Path.Combine(sourceDir, "yt-dlp.exe");
            string ffSrc = Path.Combine(sourceDir, "ffmpeg.exe");
            string hint = "请提供与程序清单 SHA-256 一致的 yt-dlp.exe 与 ffmpeg.exe。";
            CheckFile("指定目录 " + sourceDir, ytSrc, ToolManifest.YtDlpSha256, hint);
            CheckFile("指定目录 " + sourceDir, ffSrc, ToolManifest.FfmpegSha256, hint);
            Directory.CreateDirectory(CacheDir);

            bool owned = false;
            using (Mutex mutex = new Mutex(false, @"Local\MediaAudioExtractor.Tools"))
            {
                try
                {
                    try { owned = mutex.WaitOne(TimeSpan.FromMinutes(2)); }
                    catch (AbandonedMutexException) { owned = true; }
                    if (!owned)
                    {
                        throw new InvalidOperationException("等待工具目录准备超时，请稍后重试。");
                    }
                    CopyVerified(ytSrc, Path.Combine(CacheDir, CachedName("yt-dlp", ToolManifest.YtDlpSha256)),
                                 ToolManifest.YtDlpSha256);
                    CopyVerified(ffSrc, Path.Combine(CacheDir, CachedName("ffmpeg", ToolManifest.FfmpegSha256)),
                                 ToolManifest.FfmpegSha256);
                }
                finally
                {
                    if (owned) { try { mutex.ReleaseMutex(); } catch (Exception) { } }
                }
            }
        }

        private static void CopyVerified(string src, string dest, string expect)
        {
            string actual = "";
            if (IsVerified(dest, expect, out actual)) { return; }
            string tmp = dest + "." + Process.GetCurrentProcess().Id + "." +
                         Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (FileStream fin = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (FileStream fout = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[1 << 20];
                    int n;
                    while ((n = fin.Read(buf, 0, buf.Length)) > 0) { fout.Write(buf, 0, n); }
                }
                actual = Sha256File(tmp);
                if (!string.Equals(actual, expect, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "复制 " + Path.GetFileName(src) + " 后 SHA-256 校验失败（期望 " + expect + "，实际 " + actual + "）。");
                }
                if (File.Exists(dest)) { File.Delete(dest); }
                File.Move(tmp, dest);
                WriteStamp(dest + ".sha256", dest, expect);
            }
            finally
            {
                try { if (File.Exists(tmp)) { File.Delete(tmp); } } catch (Exception) { }
            }
        }

        private static void RequireVerified(string source, string ytPath, string ffPath, string hint)
        {
            CheckFile(source, ytPath, ToolManifest.YtDlpSha256, hint);
            CheckFile(source, ffPath, ToolManifest.FfmpegSha256, hint);
            _ytDlpPath = ytPath;
            _ffmpegPath = ffPath;
        }

        private static void CheckFile(string source, string path, string expect, string hint)
        {
            string name = Path.GetFileName(path);
            if (!File.Exists(path))
            {
                throw new InvalidOperationException(source + " 缺少 " + name + "。" + hint);
            }
            string actual = "";
            if (!IsVerified(path, expect, out actual))
            {
                throw new InvalidOperationException(
                    name + " 校验失败（来源：" + source + "）\n  期望 SHA-256: " + expect +
                    "\n  实际 SHA-256: " + actual + "\n" + hint);
            }
            WriteStamp(path + ".sha256", path, expect);
        }

        /// <summary>先尝试 stamp 快路径，否则完整 SHA-256 校验；不匹配时返回实际哈希。</summary>
        private static bool IsVerified(string path, string expect, out string actual)
        {
            actual = "";
            if (!File.Exists(path)) { return false; }
            if (StampMatches(path + ".sha256", path, expect)) { return true; }
            try { actual = Sha256File(path); }
            catch (Exception) { return false; }
            if (!string.Equals(actual, expect, StringComparison.OrdinalIgnoreCase)) { return false; }
            WriteStamp(path + ".sha256", path, expect);
            return true;
        }

        private static bool StampMatches(string stamp, string file, string expect)
        {
            try
            {
                if (!File.Exists(stamp) || !File.Exists(file)) { return false; }
                string[] parts = File.ReadAllText(stamp).Trim().Split('|');
                if (parts.Length < 3) { return false; }
                if (!string.Equals(parts[0], expect, StringComparison.OrdinalIgnoreCase)) { return false; }
                FileInfo fi = new FileInfo(file);
                if (parts[1] != fi.Length.ToString()) { return false; }
                if (parts[2] != fi.LastWriteTimeUtc.Ticks.ToString()) { return false; }
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void WriteStamp(string stamp, string file, string expect)
        {
            try
            {
                FileInfo fi = new FileInfo(file);
                File.WriteAllText(stamp, expect + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks,
                                  new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        /// <summary>计算文件的 SHA-256（大写十六进制）。</summary>
        public static string Sha256File(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) { sb.Append(hash[i].ToString("X2")); }
                return sb.ToString();
            }
        }
    }
}