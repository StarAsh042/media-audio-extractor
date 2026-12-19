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
                ExtractEmbedded("yt-dlp.exe", Path.Combine(dir, "yt-dlp.exe"));
                ExtractEmbedded("ffmpeg.exe", Path.Combine(dir, "ffmpeg.exe"));
                _dir = dir;
            }
        }

        /// <summary>
        /// 内置组件的 SHA-256，与 tools/fetch-tools.ps1 里固定的版本一致。
        /// 用于确认「解压出来的就是内嵌的那一份」。
        /// </summary>
        private const string YtDlpSha256 = "66674953FE251B89F4D08C5F0E35E0728679BD67AB3D7D05C0562AF101DD3E7A";
        private const string FfmpegSha256 = "2CE797A0F88D7F067180338FB227F7B1928EA727BD9A4D7A1D022F7C52AF71A3";

        private static void ExtractEmbedded(string resourceName, string dest)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null)
                {
                    throw new InvalidOperationException("程序缺少内置组件：" + resourceName);
                }
                FileInfo fi = new FileInfo(dest);
                if (fi.Exists && fi.Length == s.Length) { return; }

                string tmp = dest + ".tmp";
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[1 << 20];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { fs.Write(buf, 0, n); }
                }

                // 校验刚写出来的字节确实是内嵌的那一份（防解压损坏 / 磁盘出错）。
                // 只在「本次真的解压了」时才计算哈希，所以不会拖慢日常启动。
                string expect = resourceName.StartsWith("yt-dlp", StringComparison.OrdinalIgnoreCase)
                              ? YtDlpSha256 : FfmpegSha256;
                string actual = Sha256File(tmp);
                if (!string.Equals(actual, expect, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(tmp); } catch (Exception) { }
                    throw new InvalidOperationException(
                        "内置组件 " + resourceName + " 校验失败（期望 " + expect + "，实际 " + actual + "）。" +
                        "请重新下载本程序。");
                }

                if (File.Exists(dest)) { File.Delete(dest); }
                File.Move(tmp, dest);
            }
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
