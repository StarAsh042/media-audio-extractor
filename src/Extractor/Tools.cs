using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  内置组件（yt-dlp / ffmpeg）：首次使用时解压到本地缓存目录
    // ------------------------------------------------------------------
    internal static class Tools
    {
        private static readonly object Sync = new object();
        private static string _dir;

        public static string Dir { get { Ensure(); return _dir; } }
        public static string YtDlpPath { get { return Path.Combine(Dir, "yt-dlp.exe"); } }
        public static string FfmpegPath { get { return Path.Combine(Dir, "ffmpeg.exe"); } }

        public static void Ensure()
        {
            if (_dir != null) { return; }
            lock (Sync)
            {
                if (_dir != null) { return; }
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MediaAudioExtractor", "bin");
                Directory.CreateDirectory(dir);

                // 首次解压可能有多个进程/多个自检实例同时开始：用命名互斥保护。
                bool owned = false;
                using (Mutex mutex = new Mutex(false, @"Local\MediaAudioExtractor.Tools"))
                {
                    try
                    {
                        try { owned = mutex.WaitOne(TimeSpan.FromMinutes(2)); }
                        catch (AbandonedMutexException) { owned = true; }
                        if (!owned)
                        {
                            throw new InvalidOperationException("等待内置组件准备超时，请稍后重试。");
                        }
                        ExtractEmbedded("yt-dlp.exe", Path.Combine(dir, "yt-dlp.exe"));
                        ExtractEmbedded("ffmpeg.exe", Path.Combine(dir, "ffmpeg.exe"));
                    }
                    finally
                    {
                        if (owned) { try { mutex.ReleaseMutex(); } catch (Exception) { } }
                    }
                }
                _dir = dir;
            }
        }

        /// <summary>
        /// 内置组件的 SHA-256，与 tools/fetch-tools.ps1 里固定的版本一致。
        /// 用于确认「解压出来的就是内嵌的那一份」。
        /// </summary>
        private const string YtDlpSha256 = "66674953FE251B89F4D08C5F0E35E0728679BD67AB3D7D05C0562AF101DD3E7A";
        private const string FfmpegSha256 = "2CE797A0F88D7F067180338FB227F7B1928EA727BD9A4D7A1D022F7C52AF71A3";

        internal static string YtDlpSha256ForTest { get { return YtDlpSha256; } }
        internal static string FfmpegSha256ForTest { get { return FfmpegSha256; } }

        private static string ExpectedHash(string resourceName)
        {
            return resourceName.StartsWith("yt-dlp", StringComparison.OrdinalIgnoreCase)
                 ? YtDlpSha256 : FfmpegSha256;
        }

        private static void ExtractEmbedded(string resourceName, string dest)
        {
            string expect = ExpectedHash(resourceName);
            string stamp = dest + ".sha256";
            if (File.Exists(dest) && StampMatches(stamp, dest, expect)) { return; }

            if (File.Exists(dest))
            {
                // 没有可信 stamp 时至少完整哈希一次；不能用「长度相同」冒充校验。
                string actualExisting = "";
                try { actualExisting = Sha256File(dest); }
                catch (Exception) { }
                if (string.Equals(actualExisting, expect, StringComparison.OrdinalIgnoreCase))
                {
                    WriteStamp(stamp, dest, expect);
                    return;
                }
            }

            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null)
                {
                    throw new InvalidOperationException("程序缺少内置组件：" + resourceName);
                }

                string tmp = dest + "." + Process.GetCurrentProcess().Id + "." +
                             Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
                try
                {
                    using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[1 << 20];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0) { fs.Write(buf, 0, n); }
                    }

                    // 校验刚写出来的字节确实是内嵌的那一份（防解压损坏 / 磁盘出错）。
                    string actual = Sha256File(tmp);
                    if (!string.Equals(actual, expect, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            "内置组件 " + resourceName + " 校验失败（期望 " + expect + "，实际 " + actual + "）。" +
                            "请重新下载本程序。");
                    }

                    if (File.Exists(dest))
                    {
                        try { File.Delete(dest); }
                        catch (Exception ex)
                        {
                            throw new InvalidOperationException(
                                "无法替换正在使用的内置组件 " + resourceName + "：" + ex.Message);
                        }
                    }
                    File.Move(tmp, dest);
                    WriteStamp(stamp, dest, expect);
                }
                finally
                {
                    try { if (File.Exists(tmp)) { File.Delete(tmp); } } catch (Exception) { }
                }
            }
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
