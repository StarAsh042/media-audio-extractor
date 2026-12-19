using System;
using System.Text;

namespace MediaAudioExtractor
{
    /// <summary>
    /// 导出参数统一模型：格式、码率与滤镜链（低切 → 增益 → 响度 → 淡入 → 淡出）。
    /// GUI 与 CLI 都通过它构造参数，FfmpegArgs 只读取它，不再各自拼接 if/else。
    /// </summary>
    internal sealed class ExportOptions
    {
        public const int MinBitrate = 32;
        public const int MaxBitrate = 512;
        public const double MinGainDb = -24.0;
        public const double MaxGainDb = 24.0;
        public const double MaxFadeSec = 30.0;
        public const int LowCutHz = 80;

        public string Format = "mp3";
        /// <summary>kbps；0 表示使用格式默认码率。无损格式必须为 0。</summary>
        public int BitrateKbps;
        public double FadeInSec;
        public double FadeOutSec;
        public double GainDb;
        public bool LowCut;
        public bool Loudnorm;

        public static ExportOptions Defaults(string format)
        {
            string s = format == null ? "" : format.Trim();
            if (s.Length == 0) { s = "mp3"; }
            ExportOptions o = new ExportOptions();
            o.Format = s.ToLowerInvariant();
            AudioFormat f = AudioFormats.Find(o.Format);
            if (f != null) { o.BitrateKbps = f.DefaultBitrate; }
            return o;
        }

        public bool HasFilters
        {
            get
            {
                return LowCut || Loudnorm ||
                       Math.Abs(GainDb) > 1e-9 ||
                       FadeInSec > 1e-9 || FadeOutSec > 1e-9;
            }
        }

        /// <summary>该格式是否支持/需要码率档位。</summary>
        public bool UsesBitrate
        {
            get
            {
                AudioFormat f = AudioFormats.Find(Format);
                return f != null && f.HasBitrate;
            }
        }

        /// <summary>解析后的实际码率（无损格式返回 0；未指定码率返回该格式默认值）。</summary>
        public int EffectiveBitrateKbps
        {
            get
            {
                AudioFormat f = AudioFormats.Find(Format);
                if (f == null || !f.HasBitrate) { return 0; }
                return BitrateKbps > 0 ? BitrateKbps : f.DefaultBitrate;
            }
        }

        /// <summary>
        /// 校验全部导出参数；通过返回 null，否则返回中文错误说明。
        /// clipDuration 为选区时长（秒，必须 &gt; 0），用于校验淡入 + 淡出不超过选区时长。
        /// </summary>
        public string Validate(double clipDuration)
        {
            AudioFormat f = AudioFormats.Find(Format);
            if (f == null) { return AudioFormats.UnknownFormatMessage(Format); }

            if (f.HasBitrate)
            {
                int kbps = BitrateKbps > 0 ? BitrateKbps : f.DefaultBitrate;
                if (!f.IsValidBitrate(kbps))
                {
                    return f.Id + " 码率仅支持 " + f.BitrateChoices() + " kbps（当前 " + kbps + "）。";
                }
            }
            else if (BitrateKbps != 0)
            {
                return f.Id + " 为无损格式，不支持设置码率（" + BitrateKbps + " kbps）。";
            }

            if (double.IsNaN(GainDb) || double.IsInfinity(GainDb) ||
                GainDb < MinGainDb - 1e-9 || GainDb > MaxGainDb + 1e-9)
            {
                return "音量增益必须在 " + Fmt.Num(MinGainDb) + " ~ " + Fmt.Num(MaxGainDb) + " dB 之间。";
            }
            if (double.IsNaN(FadeInSec) || double.IsInfinity(FadeInSec) ||
                FadeInSec < -1e-9 || FadeInSec > MaxFadeSec + 1e-9)
            {
                return "淡入时长必须在 0 ~ " + Fmt.Num(MaxFadeSec) + " 秒之间。";
            }
            if (double.IsNaN(FadeOutSec) || double.IsInfinity(FadeOutSec) ||
                FadeOutSec < -1e-9 || FadeOutSec > MaxFadeSec + 1e-9)
            {
                return "淡出时长必须在 0 ~ " + Fmt.Num(MaxFadeSec) + " 秒之间。";
            }
            if (FadeInSec > 1e-9 && FadeInSec > clipDuration + 1e-9)
            {
                return "淡入时长（" + Fmt.Num(FadeInSec) + " 秒）不能超过选区时长（" +
                       Fmt.Num(clipDuration) + " 秒）。";
            }
            if (FadeOutSec > 1e-9 && FadeOutSec > clipDuration + 1e-9)
            {
                return "淡出时长（" + Fmt.Num(FadeOutSec) + " 秒）不能超过选区时长（" +
                       Fmt.Num(clipDuration) + " 秒）。";
            }
            if (FadeInSec + FadeOutSec > clipDuration + 1e-6)
            {
                return "淡入 + 淡出（" + Fmt.Num(FadeInSec + FadeOutSec) + " 秒）不能超过选区时长（" +
                       Fmt.Num(clipDuration) + " 秒）。";
            }
            return null;
        }

        /// <summary>滤镜摘要（日志/界面提示用）。</summary>
        public string DescribeFilters()
        {
            if (!HasFilters) { return "无"; }
            StringBuilder sb = new StringBuilder();
            if (LowCut) { AppendPart(sb, "低切 " + LowCutHz + "Hz"); }
            if (Math.Abs(GainDb) > 1e-9) { AppendPart(sb, "增益 " + (GainDb > 0 ? "+" : "") + Fmt.Num(GainDb) + " dB"); }
            if (Loudnorm) { AppendPart(sb, "响度标准化 -16 LUFS"); }
            if (FadeInSec > 1e-9) { AppendPart(sb, "淡入 " + Fmt.Num(FadeInSec) + " 秒"); }
            if (FadeOutSec > 1e-9) { AppendPart(sb, "淡出 " + Fmt.Num(FadeOutSec) + " 秒"); }
            return sb.ToString();
        }

        private static void AppendPart(StringBuilder sb, string part)
        {
            if (sb.Length > 0) { sb.Append(" / "); }
            sb.Append(part);
        }
    }
}
