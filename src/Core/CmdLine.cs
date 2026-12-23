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
    internal static class CmdLine
    {
        /// <summary>
        /// 按 Windows 命令行规则（CommandLineToArgvW）给单个参数加引号并转义。
        ///
        /// .NET Framework 没有 ProcessStartInfo.ArgumentList，只能手工拼命令行，
        /// 所以必须做对：**反斜杠只有在引号前才需要翻倍**，结尾的连续反斜杠也要翻倍。
        /// 只把参数塞进一对双引号是不够的 —— 内容里的 `"` 会直接突破引号边界，
        /// 让调用方多解析出一个参数（例如给 yt-dlp 注入 `--exec`）。
        /// </summary>
        public static string Quote(string arg)
        {
            if (arg == null) { arg = ""; }
            StringBuilder sb = new StringBuilder(arg.Length + 8);
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\') { backslashes++; continue; }
                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);   // 引号前的反斜杠翻倍，并转义引号本身
                    sb.Append('"');
                    backslashes = 0;
                    continue;
                }
                if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
                sb.Append(c);
            }
            if (backslashes > 0) { sb.Append('\\', backslashes * 2); }   // 结尾反斜杠翻倍，避免吃掉收尾引号
            sb.Append('"');
            return sb.ToString();
        }
    }
}
