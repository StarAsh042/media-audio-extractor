# 第三方组件声明（精简 FFmpeg 构建）

| 组件 | 许可 | 说明 |
|---|---|---|
| FFmpeg 7.1（裁剪构建） | GNU Lesser General Public License v2.1 或更高 | 完整许可文本见同目录 `LICENSE.FFmpeg.txt`（`ffmpeg -L` 原文） |
| libmp3lame（通过 MSYS2 `lame` 包链接） | GNU Lesser General Public License v2.1 或更高 | 用于 mp3 编码 |
| libmpg123（通过 MSYS2 `mpg123` 包静态链接） | GNU Lesser General Public License v2.1 或更高 | libmp3lame 4.x 静态链接所需 |
| libopus（通过 MSYS2 `opus` 包链接） | BSD 3-Clause | 用于 opus 编码 |

yt-dlp 的许可（The Unlicense）见 https://github.com/yt-dlp/yt-dlp ，不在本构建内。
本仓库自身代码为 MIT，见根目录 `LICENSE`。
