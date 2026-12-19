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
    //  时间格式化 / 小工具
    // ------------------------------------------------------------------
    internal static class Fmt
    {
        public static string Num(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.0005)
            {
                return ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
            }
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>统一取整到 0.1 秒（四舍五入，与 Fmt.Clock / 数值框 / 选区标签一致）。</summary>
        public static double Tenths(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) { return 0; }
            return Math.Round(seconds, 1, MidpointRounding.AwayFromZero);
        }

        /// <summary>一位小数秒字符串（0.0 精度）。</summary>
        public static string One(double seconds)
        {
            return Tenths(seconds).ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static string Clock(double seconds)
        {
            if (seconds < 0) { seconds = 0; }
            // 先整体取整到十分之一秒，再拆分分钟/秒/十分位。
            // 旧实现用 (int) 截断整数秒、再单独截断小数位，2.3 会显示成 00:02.2。
            double rounded = Tenths(seconds);
            long tenths = (long)Math.Round(rounded * 10.0, MidpointRounding.AwayFromZero);
            if (tenths < 0) { tenths = 0; }
            long total = tenths / 10;
            long m = total / 60;
            long s = total % 60;
            return m.ToString("00") + ":" + s.ToString("00") + "." + (tenths % 10).ToString("0");
        }

        public static string Len(double seconds)
        {
            int total = (int)Math.Round(seconds);
            return (total / 60).ToString("00") + ":" + (total % 60).ToString("00");
        }
    }
}
