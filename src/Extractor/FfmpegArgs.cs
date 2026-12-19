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
    internal static class FfmpegArgs
    {
        public static string Build(string src, string dst, string ext, double? ss, double? t)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("-hide_banner -loglevel error -nostdin -y ");
            if (ss.HasValue) { sb.Append("-ss ").Append(Fmt.Num(ss.Value)).Append(' '); }
            if (t.HasValue) { sb.Append("-t ").Append(Fmt.Num(t.Value)).Append(' '); }
            sb.Append("-i ").Append(CmdLine.Quote(src)).Append(" -vn ");
            if (ext == "wav")
            {
                sb.Append("-c:a pcm_s16le ");
            }
            else if (ext == "m4a")
            {
                string se = Path.GetExtension(src) == null ? "" : Path.GetExtension(src).ToLowerInvariant();
                if (se == ".m4a" || se == ".mp4" || se == ".aac") { sb.Append("-c:a copy "); }
                else { sb.Append("-c:a aac -b:a 192k "); }
            }
            else
            {
                sb.Append("-c:a libmp3lame -b:a 192k ");
            }
            sb.Append(CmdLine.Quote(dst));
            return sb.ToString();
        }
    }
}
