using System;
using System.IO;
using System.Text.RegularExpressions;

namespace MediaAudioExtractor
{
    /// <summary>GUI / CLI 共用的输入解析结果。</summary>
    internal sealed class ResolvedSource
    {
        public string LocalPath;
        public string Url;
        public string Error;

        public bool IsLocal { get { return LocalPath != null; } }
        public bool IsUrl { get { return Url != null; } }
    }

    internal static class SourceInput
    {
        /// <summary>
        /// 是否为网络（UNC）路径。
        /// 必须在任何 File.Exists / ffmpeg 之前判断 —— 那些调用本身就会向该主机
        /// 发起 SMB 连接，可能把本机 NTLM 凭据交给对方。
        /// </summary>
        public static bool IsUncPath(string s)
        {
            if (string.IsNullOrEmpty(s)) { return false; }
            string t = s.Trim().Trim('"').Trim();
            if (t.Length == 0) { return false; }
            // \\?\UNC\host\share 与 \??\UNC\host\share 也是网络路径
            if (t.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase)) { return true; }
            // \\?\C:\... 与 \??\C:\... 是本地扩展路径，不是 UNC
            if (t.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith(@"\??\", StringComparison.OrdinalIgnoreCase)) { return false; }
            return t.StartsWith(@"\\", StringComparison.Ordinal) ||
                   t.StartsWith("//", StringComparison.Ordinal);
        }

        /// <summary>去掉资源管理器「复制为路径」带来的首尾引号与空白。</summary>
        public static string TrimPathQuotes(string input)
        {
            if (input == null) { return null; }
            return input.Trim().Trim('"').Trim();
        }

        /// <summary>判断输入是否为「已存在的本地文件」，是则返回完整路径，否则返回 null。</summary>
        public static string ResolveLocalFile(string input)
        {
            string s = TrimPathQuotes(input);
            if (string.IsNullOrEmpty(s)) { return null; }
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
        /// 统一解析输入：先拦 UNC，再判断本地文件，最后按分享文案/网址整理。
        /// 所有错误都放进 ResolvedSource.Error，GUI 与 CLI 不再各写一套。
        /// </summary>
        public static ResolvedSource Resolve(string raw)
        {
            ResolvedSource r = new ResolvedSource();
            if (raw == null || raw.Trim().Length == 0)
            {
                r.Error = "请输入视频网址，或选择一个本地音频、视频文件。";
                return r;
            }
            if (IsUncPath(raw))
            {
                r.Error = "不支持网络路径（\\\\ 开头）。载入它会向该地址发起 SMB 连接并可能泄露本机凭据；" +
                          "请先把文件复制到本地磁盘再载入。";
                return r;
            }
            string local = ResolveLocalFile(raw);
            if (local != null)
            {
                r.LocalPath = local;
                return r;
            }
            string url = NormalizeMediaUrl(raw);
            if (url == null)
            {
                r.Error = "请输入视频网址（以 http:// 或 https:// 开头），或选择一个本地音频、视频文件。";
                return r;
            }
            r.Url = url;
            return r;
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

        /// <summary>从分享文案里提取第一条 http(s) 链接，并去掉紧邻的中文/尾部标点。</summary>
        public static string ExtractUrl(string text)
        {
            if (string.IsNullOrEmpty(text)) { return null; }
            Match m = Regex.Match(text, @"https?://[^\s""'<>，。！？；：、）】》」』”’]+");
            if (!m.Success) { return null; }
            return TrimTrailingPunctuation(m.Value);
        }

        private static string TrimTrailingPunctuation(string s)
        {
            if (string.IsNullOrEmpty(s)) { return s; }
            while (s.Length > 0)
            {
                char c = s[s.Length - 1];
                bool trim = "，。！？；：、】》」』”’.,;:!?".IndexOf(c) >= 0;
                if (!trim)
                {
                    char open = '\0';
                    if (c == ')') { open = '('; }
                    else if (c == ']') { open = '['; }
                    else if (c == '}') { open = '{'; }
                    else if (c == '）') { open = '（'; }
                    if (open != '\0')
                    {
                        int closeCount = 0, openCount = 0;
                        for (int i = 0; i < s.Length; i++)
                        {
                            if (s[i] == c) { closeCount++; }
                            else if (s[i] == open) { openCount++; }
                        }
                        trim = closeCount > openCount;
                    }
                }
                if (!trim) { break; }
                s = s.Substring(0, s.Length - 1);
            }
            return s;
        }

        private static bool IsBilibiliHost(string s)
        {
            return Regex.IsMatch(s, @"^https?://(?:[^/]+\.)?(?:bilibili\.com|b23\.tv)(?:/|$)",
                                  RegexOptions.IgnoreCase);
        }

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
            string text = raw.Trim();
            string s = ExtractUrl(text);
            bool hasLink = s != null;
            if (!hasLink)
            {
                s = TrimPathQuotes(text);
                // 只有「没有链接」时才从裸文本里识别 BV / av 号。
                // 链接里偶然出现 BV 字样（例如搜索参数）不能被改写。
                Match bv = Regex.Match(s, @"(?:^|[^0-9A-Za-z])(BV[0-9A-Za-z]{10})(?![0-9A-Za-z])");
                Match av = Regex.Match(s, @"(?:^|[^0-9A-Za-z])av(\d{1,12})(?![0-9A-Za-z])",
                                       RegexOptions.IgnoreCase);
                if (bv.Success)
                {
                    s = "https://www.bilibili.com/video/" + bv.Groups[1].Value + "/";
                }
                else if (av.Success)
                {
                    s = "https://www.bilibili.com/video/av" + av.Groups[1].Value + "/";
                }
            }

            if (!IsSafeUrl(s)) { return null; }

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

        /// <summary>下载入口用：整理网址并在日志里说明改了什么（没改就原样返回）。</summary>
        public static string NormalizeOrThrow(string raw, Action<string> log)
        {
            if (string.IsNullOrEmpty(raw))
            {
                throw new InvalidOperationException("网址为空：请输入视频网址。");
            }
            if (IsUncPath(raw))
            {
                throw new InvalidOperationException(
                    "不支持网络路径（\\\\ 开头）。载入它会向该地址发起 SMB 连接并可能泄露本机凭据；" +
                    "请先把文件复制到本地磁盘再载入。");
            }
            string n = NormalizeMediaUrl(raw);
            if (n == null || !IsSafeUrl(n))
            {
                throw new InvalidOperationException(
                    "网址无效：只接受以 http:// 或 https:// 开头、且不含引号或空白的网址。");
            }
            if (log != null && !string.Equals(n, raw, StringComparison.Ordinal))
            {
                log("已自动整理网址：" + raw + "  →  " + n);
            }
            return n;
        }
    }
}
