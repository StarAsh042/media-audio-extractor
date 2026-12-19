using System;

namespace MediaAudioExtractor
{
    /// <summary>GUI、CLI 与引擎共用的边界值。</summary>
    internal static class Limits
    {
        /// <summary>有效选区的最短长度（秒）。等于 0.05 秒是有效的，短于它才拒绝。</summary>
        public const double MinClipSeconds = 0.05;

        /// <summary>淡入/淡出允许的最大秒数。</summary>
        public const double MaxFadeSeconds = 30.0;

        public static bool IsValidClipDuration(double seconds)
        {
            return seconds >= MinClipSeconds;
        }
    }
}
