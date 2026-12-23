using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MediaAudioExtractor
{
    internal static class FfmpegArgs
    {
        /// <summary>源音频容器能否在无滤镜时以 m4a 容器直接复制音频流。</summary>
        public static bool IsM4aCompatibleSource(string src)
        {
            string ext = Path.GetExtension(src);
            if (string.IsNullOrEmpty(ext)) { return false; }
            ext = ext.ToLowerInvariant();
            return ext == ".m4a" || ext == ".mp4" || ext == ".aac";
        }

        /// <summary>本次导出是否走 m4a 直通（兼容源且无任何滤镜）。</summary>
        public static bool UsesM4aCopy(string src, ExportOptions opts)
        {
            if (opts == null) { return false; }
            return string.Equals(opts.Format, "m4a", StringComparison.OrdinalIgnoreCase) &&
                   !opts.HasFilters && IsM4aCompatibleSource(src);
        }

        /// <summary>
        /// 滤镜链（不含引号）：低切 → 增益 → 响度标准化 → 淡入 → 淡出。
        /// clipDuration &gt; 0 时淡出按片段时长定位；试听 / 导出共用同一条链。
        /// 没有任何滤镜时返回 null。
        /// </summary>
        public static string BuildFilterChain(ExportOptions opts, double clipDuration)
        {
            if (opts == null) { return null; }
            List<string> chain = new List<string>();
            if (opts.LowCut)
            {
                chain.Add("highpass=f=" + ExportOptions.LowCutHz);
            }
            if (Math.Abs(opts.GainDb) > 1e-9)
            {
                chain.Add("volume=" + Fmt.Num(opts.GainDb) + "dB");
            }
            if (opts.Loudnorm)
            {
                chain.Add("loudnorm=I=-16:TP=-1.5:LRA=11");
            }
            if (opts.FadeInSec > 1e-9)
            {
                chain.Add("afade=t=in:st=0:d=" + Fmt.Num(opts.FadeInSec));
            }
            if (opts.FadeOutSec > 1e-9 && clipDuration > 0)
            {
                double st = clipDuration - opts.FadeOutSec;
                if (st < 0) { st = 0; }
                st = Math.Round(st, 3, MidpointRounding.AwayFromZero);
                chain.Add("afade=t=out:st=" + Fmt.Num(st) + ":d=" + Fmt.Num(opts.FadeOutSec));
            }
            return chain.Count == 0 ? null : string.Join(",", chain.ToArray());
        }

        /// <summary>
        /// 组装 ffmpeg 参数：
        /// 输入裁剪 -ss/-t → 滤镜链 highpass → volume → loudnorm → afade(in) → afade(out) →
        /// 编码参数（mp3/m4a/wav/flac/opus）→ loudnorm 时统一 -ar 48000。
        /// clipDuration 为选区/片段时长（秒），用于计算淡出起点。
        /// </summary>
        public static string Build(string src, string dst, ExportOptions opts,
                                   double? ss, double? t, double clipDuration)
        {
            if (opts == null) { throw new ArgumentException("缺少导出参数。"); }
            AudioFormat fmt = AudioFormats.Require(opts.Format);
            string verr = opts.Validate(clipDuration);
            if (verr != null) { throw new ArgumentException(verr); }
            if (double.IsNaN(clipDuration) || double.IsInfinity(clipDuration) || clipDuration <= 0)
            {
                throw new ArgumentException("选区时长无效。");
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("-hide_banner -loglevel error -nostdin -y ");
            if (ss.HasValue) { sb.Append("-ss ").Append(Fmt.Num(ss.Value)).Append(' '); }
            if (t.HasValue) { sb.Append("-t ").Append(Fmt.Num(t.Value)).Append(' '); }
            sb.Append("-i ").Append(CmdLine.Quote(src)).Append(" -vn ");

            string chain = BuildFilterChain(opts, clipDuration);
            if (chain != null)
            {
                sb.Append("-af ").Append(CmdLine.Quote(chain)).Append(' ');
            }

            if (fmt.Id == "mp3")
            {
                sb.Append("-c:a libmp3lame -b:a ").Append(opts.EffectiveBitrateKbps).Append("k ");
            }
            else if (fmt.Id == "m4a")
            {
                if (!opts.HasFilters && IsM4aCompatibleSource(src))
                {
                    sb.Append("-c:a copy ");
                }
                else
                {
                    sb.Append("-c:a aac -b:a ").Append(opts.EffectiveBitrateKbps).Append("k ");
                }
            }
            else if (fmt.Id == "wav")
            {
                sb.Append("-c:a pcm_s16le ");
            }
            else if (fmt.Id == "flac")
            {
                sb.Append("-c:a flac ");
            }
            else if (fmt.Id == "opus")
            {
                sb.Append("-c:a libopus -b:a ").Append(opts.EffectiveBitrateKbps).Append("k ");
            }
            else
            {
                throw new ArgumentException(AudioFormats.UnknownFormatMessage(opts.Format));
            }

            if (opts.Loudnorm) { sb.Append("-ar 48000 "); }
            sb.Append(CmdLine.Quote(dst));
            return sb.ToString();
        }
    }
}
