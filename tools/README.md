# 第三方组件（构建期获取，运行时旁挂）

本目录存放程序依赖的两个命令行工具。**它们没有被提交到版本库**（yt-dlp 约 17 MB、精简 ffmpeg 约 5.7 MB，
且 GitHub 单文件限制 100 MB、不建议把二进制放进仓库），请用下面的脚本自动获取：

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-tools.ps1
```

脚本会下载并放置：

| 文件 | 固定版本来源 | 说明 |
|---|---|---|
| `tools\yt-dlp.exe` | [yt-dlp 2026.08.19](https://github.com/yt-dlp/yt-dlp/releases/download/2026.08.19/yt-dlp.exe) | 解析并下载 1000+ 站点的音视频流（Unlicense） |
| `tools\ffmpeg.exe`  | [精简 FFmpeg 7.1 LGPL 构建](tools/ffmpeg-minimal/SOURCES.md)（固定 Release asset `tools/ffmpeg-minimal-7.1-r3`） | 转码 / 裁剪 / 生成试听文件（仅含业务需要的编码器与滤镜，全静态链接，无 GPL 组件） |

已存在且大小正常时会跳过并校验 SHA-256，加 `-Force` 可强制重新下载。`build.ps1` 在缺少这两个文件时会自动调用本脚本，
并把校验后的两个工具复制到 `dist\tools/` 与薄 exe 一起发布；版本号与哈希在 `fetch-tools.ps1` 与
`src/Core/ToolManifest.cs` 两处保持一致，构建时会校验一致性以及工具文件本身的哈希。
精简 ffmpeg 的复现构建、上游源码哈希与许可说明见 `tools/ffmpeg-minimal/`，其 `ffmpeg -L` 许可原文保存在 `tools/LICENSE.FFmpeg.txt`。

运行时按以下顺序解析，全部要求 SHA-256 匹配（fail-closed，不联网下载）：
1. 环境变量 `MEDIA_AUDIO_EXTRACTOR_TOOLS_DIR` 指向的目录；
2. 与 `MediaAudioExtractor.exe` 同级的 `tools/` 目录；
3. 用户级共享缓存 `%LOCALAPPDATA%\MediaAudioExtractor\bin`（按工具哈希分版本，可跨程序版本复用）。

## 波形/预览缓存

程序在 `%LOCALAPPDATA%\MediaAudioExtractor\cache` 保存派生波形数据（峰值包络 + 单声道预览 WAV），
以源文件内容指纹为键，可用 `MEDIA_AUDIO_EXTRACTOR_CACHE_DIR` 或 `--preview-cache-dir` 覆盖；
`--warm-preview-cache <本地文件>` 预热、`--clear-preview-cache` 清理。
该目录可随时整体删除，不影响原始音频或导出结果。

## 许可证提示

- **yt-dlp**：The Unlicense（公有领域）。
 - **ffmpeg**：本项目自建精简 7.1 构建（不含 `--enable-gpl` / `--enable-version3` / `--enable-nonfree`），
   仅静态链接 LGPL 2.1+ 的 FFmpeg / libmp3lame / libmpg123 与 BSD-3-Clause 的 libopus，
   按 **LGPL 2.1 或更高版本**分发（许可原文见 `LICENSE.FFmpeg.txt`）。
   再分发发布目录（exe + `tools/`）时请按 LGPL 第 6 条随附许可文本、构建脚本与源码获取途径（见 `tools/ffmpeg-minimal/SOURCES.md`）。
- 本仓库自身的代码为 MIT，见根目录 `LICENSE`。
