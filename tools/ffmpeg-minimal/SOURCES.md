# 精简 FFmpeg 构建来源与复现说明

本目录的构建脚本用于生成随程序分发的精简版 `ffmpeg.exe`。发布包中的二进制由
GitHub Actions 工作流 `.github/workflows/ffmpeg-minimal.yml` 构建，发布到固定 Release
tag `tools/ffmpeg-minimal-7.1-r3`（asset `ffmpeg.exe`，6,012,928 字节，SHA-256
`C319F3CF3EB2367E0DABF0DACB718D7923880DEE538B549E4EC70D6796337CF6`）；
`tools/fetch-tools.ps1` 只从该固定 asset 下载并校验，不从不可信来源获取。

## 上游源码

| 组件 | 版本 | 来源 | SHA-256 |
|---|---|---|---|
| FFmpeg | 7.1 | https://ffmpeg.org/releases/ffmpeg-7.1.tar.xz | `40973d44970dbc83ef302b0609f2e74982be2d85916dd2ee7472d30678a7abe6` |
| lame（libmp3lame 4.1）+ mpg123 | MSYS2 UCRT64 包 `mingw-w64-ucrt-x86_64-lame`、`mingw-w64-ucrt-x86_64-mpg123` | https://repo.msys2.org/mingw/ucrt64/ | 以 MSYS2 包签名验证 |
| opus（libopus） | MSYS2 UCRT64 包 `mingw-w64-ucrt-x86_64-opus` | https://repo.msys2.org/mingw/ucrt64/ | 以 MSYS2 包签名验证 |

MSYS2 工具链：`msys2/setup-msys2@v2.35.0`（commit `44f5200f40cc9c28b5d3fdc83540783f92d61f5e`），
`msystem: UCRT64`，安装 `gcc`、`make`、`nasm`、`pkgconf`、`lame`、`mpg123`、`opus`。

## 复现命令

```bash
# 在 MSYS2 UCRT64 shell 中，仓库根目录：
./tools/ffmpeg-minimal/build.sh /tmp/ffmpeg-out
```

脚本会校验 FFmpeg 源码 tarball 的 SHA-256，通过前置静态库目录强制链接 `libmp3lame.a`、
`libmpg123.a`、`libopus.a` 与 `libwinpthread.a`，执行 `configure --disable-everything` + 白名单
（完整参数见 `build.sh`），`make` 后进行四层门禁：LGPL 许可文本、业务编码器/滤镜齐全、
muxer/demuxer 在二进制中实际存在（CLI 格式 `s16le` 对应 configure 组件 `pcm_s16le`）、
无 MinGW 运行时 DLL 依赖；输出 `ffmpeg.exe`、`LICENSE.FFmpeg.txt`（即 `ffmpeg -L` 原文）
与 `buildconf.txt`。

## 许可与源码提供

构建不带 `--enable-gpl` / `--enable-version3` / `--enable-nonfree`，仅静态链接 LGPL 兼容的
`libmp3lame`（LGPL 2.1+）、`libmpg123`（LGPL 2.1+）与 BSD-3-Clause 的 `libopus`，
因此产物按 **LGPL 2.1 或更高版本**分发（以实际 `ffmpeg -L` 输出为准，见 `LICENSE.FFmpeg.txt`）。

按 LGPL 第 6 条，随发布包提供本说明、完整构建脚本与上游源码地址/哈希；如需对应 LGPL
库源码，可直接从上述固定版本地址获取，或用本脚本从相同源码与配置重建出等价二进制。
第三方声明见 `THIRD-PARTY-NOTICES.md`。
