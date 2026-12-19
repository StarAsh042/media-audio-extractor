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
    internal static class SourceInput
    {
        public static bool IsUncPath(string s)
        {
            if (string.IsNullOrEmpty(s)) { return false; }
            string t = s.Trim();
            return t.StartsWith("\\\\") || t.StartsWith("//");
        }

        public static string ResolveLocalFile(string input)
        {
            if (string.IsNullOrEmpty(input)) { return null; }
            string s = input.Trim().Trim('"').Trim();
            if (s.Length == 0) { return null; }
            // UNC 路径直接按「不是本地文件」处理，绝不能走到 File.Exists
            if (IsUncPath(s)) { return null; }
            try
            {
                if (File.Exists(s)) { return Path.GetFullPath(s); }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// 校验用户提供的网址是否可安全地交给 yt-dlp。
        /// 只允许 http / https 开头，且不含双引号、空白与控制字符 ——
        /// 这些字符能突破引号边界变成额外参数。注意 `&amp;` `%` 是合法 URL 字符，不能一刀切禁掉。
        /// </summary>
        public static bool IsSafeUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) { return false; }
            string s = url.Trim();
            if (!(s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                  s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) { return false; }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || char.IsWhiteSpace(c) || char.IsControl(c)) { return false; }
            }
            return true;
        }

        // B 站网页版会把界面语言写进路径：/zh-Hans/video/BV... 、/en-US/video/BV... 。
        // yt-dlp 没有对应的解析器，这种地址只能落到通用解析器上，结果是「下载到一个 html」并直接失败，
        // 用户看到的是「下载失败」，其实粘的地址没错。这里把它改回标准地址；参数（?p= / ?vd_source= 等）原样保留。
        private static readonly string[] LocaleSegments =
            { "zh-Hans", "zh-MO", "zh-TW", "zh-CN", "zh-HK", "en-US", "pt-BR", "zh" };
        private static readonly string[] BiliPathWords =
            { "video", "favlist", "favorite", "space", "list", "bangumi", "medialist", "read", "opus", "channel", "collections" };

        /// <summary>
        /// 把用户粘贴的文本整理成 yt-dlp 能直接用的网址：
        /// 先从分享文案里挑出 http / https 链接（地址常常被中文包裹），
        /// 再补 bilibili 视频号（BV / av）——手机端分享的 b23.tv 短链、甚至只给一个裸 BV 号也认，
        /// 最后去掉站点写进路径的语言段（/zh-Hans/video/… → /video/…）。
        /// 找不到任何可用网址时返回 null。
        /// </summary>
        public static string NormalizeMediaUrl(string raw)
        {
            if (string.IsNullOrEmpty(raw)) { return null; }
            string s = raw.Trim();
            Match m = Regex.Match(s, @"https?://[^\s""'<>]+");
            bool hasLink = m.Success;
            if (hasLink) { s = m.Value; }

            // BV / av 视频号：短链（b23.tv）或分享文案里只有裸编号时，拼成标准地址。
            // 已经是 /video/ 形式的地址不动它（多 P 的 ?p= 参数要原样保留，交给下面的语言段处理）。
            if (!Regex.IsMatch(s, @"/video/", RegexOptions.IgnoreCase))
            {
                Match bv = Regex.Match(s, @"BV[0-9A-Za-z]{5,12}");
                Match av = Regex.Match(s, @"(?:^|[^A-Za-z0-9])av(\d{1,12})", RegexOptions.IgnoreCase);
                if (bv.Success) { s = "https://www.bilibili.com/video/" + bv.Value + "/"; }
                else if (av.Success && (Regex.IsMatch(s, @"bilibili\.com|b23\.tv", RegexOptions.IgnoreCase) || !hasLink))
                {
                    s = "https://www.bilibili.com/video/av" + av.Groups[1].Value + "/";
                }
            }

            if (!IsSafeUrl(s)) { return hasLink ? s : null; }

            // 去掉 B 站路径里的语言段（只认「语言段 + 已知栏目」的组合，避免误伤正常地址）
            Match l = Regex.Match(s,
                @"^(https?://(?:www\.|m\.)?bilibili\.com)/([A-Za-z][A-Za-z0-9-]{1,7})/",
                RegexOptions.IgnoreCase);
            if (l.Success)
            {
                string seg = l.Groups[2].Value;
                string tail = s.Substring(l.Index + l.Length);
                bool segIsLocale = false;
                for (int i = 0; i < LocaleSegments.Length; i++)
                {
                    if (string.Equals(seg, LocaleSegments[i], StringComparison.OrdinalIgnoreCase)) { segIsLocale = true; break; }
                }
                bool tailIsPath = false;
                for (int i = 0; i < BiliPathWords.Length; i++)
                {
                    if (tail.StartsWith(BiliPathWords[i], StringComparison.OrdinalIgnoreCase)) { tailIsPath = true; break; }
                }
                if (segIsLocale && tailIsPath)
                {
                    s = l.Groups[1].Value + "/" + tail;
                }
            }
            return s;
        }
    }
}
