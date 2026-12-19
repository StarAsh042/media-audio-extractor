using System;
using System.Collections.Generic;
using System.Text;

namespace MediaAudioExtractor
{
    /// <summary>一种输出格式的元数据：标识、显示名、允许的码率与默认码率。</summary>
    internal sealed class AudioFormat
    {
        public string Id;              // 扩展名 / CLI 标识（小写）
        public string DisplayName;     // 界面显示名称
        public string Note;            // 日志/说明用的简短描述
        public int[] Bitrates;         // kbps；空表示无损格式
        public int DefaultBitrate;     // kbps；无损格式为 0

        public bool HasBitrate { get { return Bitrates != null && Bitrates.Length > 0; } }

        public bool IsValidBitrate(int kbps)
        {
            if (!HasBitrate) { return false; }
            for (int i = 0; i < Bitrates.Length; i++)
            {
                if (Bitrates[i] == kbps) { return true; }
            }
            return false;
        }

        public string BitrateChoices()
        {
            if (!HasBitrate) { return "无（无损）"; }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Bitrates.Length; i++)
            {
                if (i > 0) { sb.Append(" / "); }
                sb.Append(Bitrates[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 输出格式统一表：格式 / 扩展名 / 编码 / 码率档位都只在这里定义，
    /// GUI、CLI、FfmpegArgs 与自检共用，不再用 if/else 链或模糊前缀匹配。
    /// </summary>
    internal static class AudioFormats
    {
        public static readonly AudioFormat[] All =
        {
            new AudioFormat
            {
                Id = "mp3", DisplayName = "mp3（有损 MP3）", Note = "libmp3lame",
                Bitrates = new int[] { 128, 192, 320 }, DefaultBitrate = 192
            },
            new AudioFormat
            {
                Id = "m4a", DisplayName = "m4a（AAC / 兼容源直通）", Note = "aac / copy",
                Bitrates = new int[] { 128, 192, 256 }, DefaultBitrate = 192
            },
            new AudioFormat
            {
                Id = "wav", DisplayName = "wav（无损 PCM）", Note = "pcm_s16le",
                Bitrates = new int[0], DefaultBitrate = 0
            },
            new AudioFormat
            {
                Id = "flac", DisplayName = "flac（无损压缩）", Note = "flac",
                Bitrates = new int[0], DefaultBitrate = 0
            },
            new AudioFormat
            {
                Id = "opus", DisplayName = "opus（高效有损）", Note = "libopus",
                Bitrates = new int[] { 64, 96, 128, 160 }, DefaultBitrate = 128
            }
        };

        /// <summary>按标识精确查找（忽略大小写与首尾空白）；未知格式返回 null。</summary>
        public static AudioFormat Find(string id)
        {
            if (id == null) { return null; }
            string s = id.Trim();
            if (s.Length == 0) { return null; }
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, s, StringComparison.OrdinalIgnoreCase)) { return All[i]; }
            }
            return null;
        }

        /// <summary>查找格式；未知格式抛 ArgumentException（CLI 映射为退出码 2）。</summary>
        public static AudioFormat Require(string id)
        {
            AudioFormat f = Find(id);
            if (f == null) { throw new ArgumentException(UnknownFormatMessage(id)); }
            return f;
        }

        public static string UnknownFormatMessage(string id)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < All.Length; i++)
            {
                if (i > 0) { sb.Append(" / "); }
                sb.Append(All[i].Id);
            }
            return "不支持的输出格式：" + (id == null ? "" : id) + "（可选 " + sb + "）。";
        }

        public static string[] DisplayNames()
        {
            string[] names = new string[All.Length];
            for (int i = 0; i < All.Length; i++) { names[i] = All[i].DisplayName; }
            return names;
        }
    }
}
