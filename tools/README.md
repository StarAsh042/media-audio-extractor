# 第三方组件（构建期获取，运行时旁挂）

本目录存放程序依赖的两个命令行工具。**它们没有被提交到版本库**（体积过大：yt-dlp 约 17 MB、ffmpeg 约 84 MB，
且 GitHub 单文件限制 100 MB、不建议把二进制放进仓库），请用下面的脚本自动获取：

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-tools.ps1
```

脚本会下载并放置：

| 文件 | 固定版本来源 | 说明 |
|---|---|---|
| `tools\yt-dlp.exe` | [yt-dlp 2026.08.19](https://github.com/yt-dlp/yt-dlp/releases/download/2026.08.19/yt-dlp.exe) | 解析并下载 1000+ 站点的音视频流（Unlicense） |
| `tools\ffmpeg.exe`  | [gyan.dev ffmpeg 7.1 essentials](https://www.gyan.dev/ffmpeg/builds/) | 转码 / 裁剪 / 生成试听文件（GPL 构建） |

已存在且大小正常时会跳过并校验 SHA-256，加 `-Force` 可强制重新下载。`build.ps1` 在缺少这两个文件时会自动调用本脚本，
并把校验后的两个工具复制到 `dist\tools/` 与薄 exe 一起发布；版本号与哈希在 `fetch-tools.ps1` 与
`src/Core/ToolManifest.cs` 两处保持一致，构建时会校验一致性以及工具文件本身的哈希。

运行时按以下顺序解析，全部要求 SHA-256 匹配（fail-closed，不联网下载）：
1. 环境变量 `MEDIA_AUDIO_EXTRACTOR_TOOLS_DIR` 指向的目录；
2. 与 `MediaAudioExtractor.exe` 同级的 `tools/` 目录；
3. 用户级共享缓存 `%LOCALAPPDATA%\MediaAudioExtractor\bin`（按工具哈希分版本，可跨程序版本复用）。

## 许可证提示

- **yt-dlp**：The Unlicense（公有领域）。
- **ffmpeg**：gyan.dev 的 essentials 构建启用了 x264/x265 等 GPL 组件，属于 **GPL**。
  如果你要再分发发布目录（exe + `tools/`），请一并遵守 GPL（提供对应源码或获取途径）。
- 本仓库自身的代码为 MIT，见根目录 `LICENSE`。
