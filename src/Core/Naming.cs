using System;
using System.IO;
using System.Text;

namespace MediaAudioExtractor
{
    internal static class Naming
    {
        /// <summary>导出文件名（含扩展名）的统一上限，避免在资源管理器里超出 255 字符。</summary>
        public const int MaxFileNameLength = 120;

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
            if (s.Length > MaxFileNameLength) { s = s.Substring(0, MaxFileNameLength).TrimEnd(' ', '.'); }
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

        /// <summary>若文件名已经带目标扩展名，先去掉，避免生成 abc.mp3.mp3。</summary>
        public static string StripExtension(string name, string ext)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(ext)) { return name; }
            string suffix = ext[0] == '.' ? ext : "." + ext;
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - suffix.Length);
            }
            return name;
        }

        /// <summary>清洗用户文件名：去掉非法字符、目标扩展名重复，并在为空时回退。</summary>
        public static string PrepareBaseName(string raw, string ext, string fallback)
        {
            string name = SanitizeName(raw);
            name = StripExtension(name, ext).Trim().TrimEnd('.');
            string e = string.IsNullOrEmpty(ext) ? "" : (ext[0] == '.' ? ext : "." + ext);
            int maxBase = MaxFileNameLength - e.Length;
            if (maxBase < 8) { maxBase = 8; }
            if (name.Length > maxBase) { name = name.Substring(0, maxBase).TrimEnd(' ', '.'); }
            if (name.Length == 0)
            {
                name = SanitizeName(fallback);
                if (name.Length == 0) { name = "audio"; }
                if (name.Length > maxBase) { name = name.Substring(0, maxBase).TrimEnd(' ', '.'); }
                if (name.Length == 0) { name = "audio"; }
            }
            if (IsReservedName(name)) { name = "_" + name; }
            return name;
        }

        /// <summary>标题 + 后缀 + 扩展名总长受限，避免在资源管理器里超出 255 字符。</summary>
        public static string ExportFileName(string title, string suffix, string ext, int maxLength)
        {
            return ExportFileName(title, suffix, ext, maxLength, "audio");
        }

        /// <summary>同上；标题清洗后为空时回退到 fallback（下载音频 audio / 下载视频 video）。</summary>
        public static string ExportFileName(string title, string suffix, string ext, int maxLength, string fallback)
        {
            string t = SanitizeName(title);
            string e = ext == null ? "" : (ext[0] == '.' ? ext : "." + ext);
            string s = suffix == null ? "" : suffix;
            int room = maxLength - e.Length - s.Length;
            if (room < 8) { room = 8; }
            if (t.Length > room) { t = t.Substring(0, room).TrimEnd(' ', '.'); }
            if (t.Length == 0)
            {
                t = SanitizeName(fallback);
                if (t.Length == 0) { t = "audio"; }
                if (t.Length > room) { t = t.Substring(0, room).TrimEnd(' ', '.'); }
                if (t.Length == 0) { t = "audio"; }
            }
            return t + s + e;
        }

        internal static string BuildSuffix(double start, double dur)
        {
            if (dur <= 0) { return "_完整音频"; }
            double a = Math.Round(Math.Max(0, start), 1, MidpointRounding.AwayFromZero);
            double b = Math.Round(Math.Max(0, start + dur), 1, MidpointRounding.AwayFromZero);
            if (b < a) { b = a; }
            return "_" + Fmt.Num(a) + "s-" + Fmt.Num(b) + "s";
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
