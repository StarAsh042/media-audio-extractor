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
    internal static class Naming
    {
        internal static string NormalizeFormat(string f)
        {
            if (f == null) { return "mp3"; }
            string s = f.Trim().ToLowerInvariant();
            if (s.StartsWith("m4a") || s.StartsWith("aac")) { return "m4a"; }
            if (s.StartsWith("wav")) { return "wav"; }
            return "mp3";
        }

        public static string SanitizeName(string name)
        {
            if (name == null) { return ""; }
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool ok = true;
                for (int j = 0; j < bad.Length; j++) { if (bad[j] == c) { ok = false; break; } }
                sb.Append(ok ? c : '_');
            }
            string s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length > 80) { s = s.Substring(0, 80).TrimEnd(' ', '.'); }
            // Windows 保留设备名（CON / NUL / COM1 …）即使带扩展名也不能作为文件名，
            // 写入会落到设备上或直接失败，这里统一加前缀避开。
            if (IsReservedName(s)) { s = "_" + s; }
            return s;
        }

        private static readonly string[] ReservedNames =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        /// <summary>判断是否为 Windows 保留设备名（忽略扩展名与尾部空格/点）。</summary>
        public static bool IsReservedName(string s)
        {
            if (string.IsNullOrEmpty(s)) { return false; }
            string b = s;
            int dot = b.IndexOf('.');
            if (dot >= 0) { b = b.Substring(0, dot); }
            b = b.TrimEnd(' ', '.');
            for (int i = 0; i < ReservedNames.Length; i++)
            {
                if (string.Equals(b, ReservedNames[i], StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        internal static string BuildSuffix(double start, double dur)
        {
            if (dur <= 0) { return "_完整音频"; }
            if (start <= 0) { return "_前" + Fmt.Num(dur) + "秒"; }
            return "_" + Fmt.Num(start) + "s-" + Fmt.Num(start + dur) + "s";
        }

        public static string UniquePath(string path)
        {
            if (!File.Exists(path)) { return path; }
            string dir = Path.GetDirectoryName(path);
            string baseName = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 1; i < 1000; i++)
            {
                string p = Path.Combine(dir, baseName + " (" + i + ")" + ext);
                if (!File.Exists(p)) { return p; }
            }
            return Path.Combine(dir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }
    }
}
