using System;

namespace MediaAudioExtractor
{
    /// <summary>
    /// 固定版本的第三方工具清单：与 tools/fetch-tools.ps1 保持一致，
    /// build.ps1 会在编译前校验两处版本与哈希完全相同。
    /// 运行时只接受 SHA-256 匹配的二进制（fail-closed，绝不联网获取）。
    /// </summary>
    internal static class ToolManifest
    {
        public const string YtDlpVersion = "2026.08.19";
        public const string YtDlpSha256 = "66674953FE251B89F4D08C5F0E35E0728679BD67AB3D7D05C0562AF101DD3E7A";
        public const string FfmpegVersion = "tools/ffmpeg-minimal-7.1-r3";
        public const string FfmpegSha256 = "C319F3CF3EB2367E0DABF0DACB718D7923880DEE538B549E4EC70D6796337CF6";

        public static string ExpectedHash(string name)
        {
            if (name != null && name.StartsWith("yt-dlp", StringComparison.OrdinalIgnoreCase))
            { return YtDlpSha256; }
            if (name != null && name.StartsWith("ffmpeg", StringComparison.OrdinalIgnoreCase))
            { return FfmpegSha256; }
            return null;
        }
    }
}
