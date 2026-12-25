# 视频音频提取器 · Media Audio Extractor

**v2.0.0** ｜ 作者 **StarAsh042** ｜ 许可 **MIT**

> 一个免安装、便携的 Windows 界面程序：粘贴视频网址（或直接选择本地音频/视频文件）→ 获取整段音频 → 在波形上拖动操作杆试听选取起止 → 裁剪导出。
> 随包附带 yt-dlp 与精简 LGPL 版 ffmpeg（旁挂 `tools/` 目录，不内嵌进 exe），不依赖 Python / Node / 系统 PATH；界面为固定的 **KX-9 野战走纸记录仪** 军机风格（单主题，不跟随系统明暗）。
>
> A portable Windows GUI tool: paste a video URL (or open a local audio/video file),
> fetch the full audio track, pick a start/end range by dragging handles on the waveform, then export the clip.
> yt-dlp and ffmpeg ship side-by-side in `tools/` — no Python/Node required. The UI uses a fixed KX-9 field chart recorder theme.

---

## 界面

KX-9 单主题（固定军机风，不跟随系统明暗）：

![KX-9 界面](docs/images/screenshot-kx9.png)

## 功能

- **三步流程**：① 获取完整音频（下载网址，或载入本地文件）→ ② 波形试听与选区 → ③ 裁剪导出
- **本地文件**：网址栏也可直接填本地音频/视频路径，支持**把文件拖进窗口**、粘贴路径（含资源管理器「复制为路径」带的引号）；跳过下载直接进入波形选区，且不会多复制一份完整音频
- **下载视频（隐藏功能）**：在窗口里 **1.5 秒内连按三次 ↓**（按住不放的自动重复不计），第 1 步会出现「下载视频」按钮 —— 按网址直接下载完整视频（内置 ffmpeg 合并为 mp4），不生成波形、不影响试听流程；音质档同样生效（对应画质上限：省流量 ≤720p / 标准 ≤1080p / 最好 不限）
- **分享文案自动整理**：粘贴 B 站分享文本会自动提取其中的链接；只有裸 **BV 号 / av 号** 也能识别并拼回标准网址；还会自动剔除 `/zh-Hans/` 这类**语言段**（yt-dlp 没有该路径的站点解析器，不剔除会下载失败），整理前后的对照会写进日志
- **边解码边画波形**：解码与包络计算在同一次 ffmpeg 调用里完成，波形随解码进度**从左往右长出来**（长音频实测 0.5 秒内就能看到波形，而不是干等十几秒），进度条同步显示百分比，界面全程可响应
- **持久化波形/预览缓存**：载入过的音频会按「源文件内容指纹 + 采样率 + 桶数 + ffmpeg 哈希」把峰值包络与单声道预览 WAV 存入 `%LOCALAPPDATA%\MediaAudioExtractor\cache`，再次载入直接命中（42 分钟 m4a 实测热载入约 0.3 秒，冷载入约 8 秒），跳过整段 ffmpeg 解码；输入超过 5 分钟且空闲时会在后台自动预热。缓存损坏、不可写或空间不足时自动降级为直接解码，绝不阻塞载入
- **波形选区**：黄色左右操作杆拖动即可选取起止；拖选区中间整体平移；空白处**单击**定位播放头、**按住拖动**（超过 4px）框选新选区；在底部刻度尺上拖动只预览位置、松手才定位一次
- **默认选区**：载入后自动选中**总时长的中间三分之一**，以此为起点向两侧微调更顺手（极短音频则退化为整段）
- **精确到 0.1 秒**：起始/结束数值框与波形双向同步；支持「起点=播放头 / 终点=播放头」
- **缩放到细节**：滚轮缩放、右键拖动平移、一键「聚焦选区」「全览」；放大后按可视区间重算高分辨率波形包络
- **可试听**：播放 / 暂停 / 继续 / 停止 / **只播放当前选区**；暂停中定位不会自动恢复播放，继续时从新位置起播；试听**直接播放原文件**（WAV 走系统 MCI，m4a / mp3 等走「内置 ffmpeg + waveOut」），无需第三方音频库
- **快捷键**：空格播放/暂停/继续，←/→ 移动播放头，I/O 设选区起止，+/-/0/F 缩放与聚焦（详见下文）
- **音质可选**：最好音质（自动）/ 标准（≤128 kbps）/ 省流量（≤64 kbps）
- **输出格式与码率**：`mp3`（128 / 192 / 320 kbps，默认 192）、`m4a`（128 / 192 / 256 kbps，默认 192）、`wav` 与 `flac`（无损，无码率）、`opus`（64 / 96 / 128 / 160 kbps，默认 128）；码率下拉随格式自动启用/禁用。`m4a` 仅在源为 `.m4a/.mp4/.aac` 且未启用滤镜时直通复制（不转码），其余情况重编码为 AAC
- **滤镜**：低切（高通 80 Hz）、音量增益（−24 ~ +24 dB）、响度标准化（单遍 −16 LUFS / TP −1.5 / LRA 11，输出 48 kHz）、淡入 / 淡出（0 ~ 30 秒，不超过选区时长）；顺序固定为 `低切 → 增益 → 响度标准化 → 淡入 → 淡出`，滤镜与全部格式可组合，启用滤镜会强制 `m4a` 重编码为 AAC
- **KX-9 单主题界面**：固定枪灰军机风（枪灰拉丝金属面板、象牙走纸波形、砖红选中/动作键、胶木旋钮、VU 表），不随系统浅色/深色切换；无系统标题栏，顶部空白可拖动，固定尺寸（不可缩放、不可最大化），右上角为帮助 `?` / 最小化 / 关闭键。静态材质按统一左上主光做 PBR 风格处理（受光渐变、倒角高光、内凹/接触阴影、微划痕颗粒与泛光），以内嵌离线烘焙位图（喇叭罩、金属颗粒与纸纤维纹理，缺失时回退程序化绘制）与 GDI+ 程序化绘制混合并缓存，波形 / 表针 / 指示灯实时绘制；输入框井框、数值框微调摇杆、音质/码率循环选择器与日志滚动条均为画布自绘；可交互元素悬停高亮，按 `F1` 或点 `?` 进入帮助模式；按钮 / 选择器 / 开关按下时带合成的机械键按键音，按类型区分音色（分段键、开关、选择器、主操作键、指示灯各不相同；禁用件不发声）
- **面板即操作**：`MONITOR LEVEL` 旋钮 = 试听音量，`PHONES` 灯点击静音，`OUTPUT TRIM` 旋钮 = 导出增益，`SCRUB` 旋钮拖动定位，导出时 EXPORT 面板底缘显示实时进度条，「效果预览」键在波形上叠加处理后的包络并让试听套用同一滤镜链；双 VU 表（真实左右声道电平）与 `RESPONSE` 频谱由真实播放位置、包络与频谱驱动，`POWER` / `SIGNAL` 灯由任务状态驱动
- **中文友好**：中文标题、中文/含空格路径都不会出错（内部临时文件全部走 ASCII 路径）
- **1000+ 站点**：由 yt-dlp 提供解析能力（B 站 / YouTube 等）
- **命令行模式**：便于批量与脚本调用，见下文

## 快速开始

### 方式一：直接使用构建好的发布目录

```
dist\MediaAudioExtractor.exe
dist\tools\yt-dlp.exe
dist\tools\ffmpeg.exe
```

保持 `MediaAudioExtractor.exe` 与 `tools/` 在同一目录，双击运行即可（Windows 10 / 11，依赖系统自带的 .NET Framework 4.x）。

> exe 本身不到 1 MB，两个工具合计约 23 MB（yt-dlp 17 MB + 精简静态 ffmpeg 5.7 MB）随包分发、完全离线可用；运行时按「环境变量 `MEDIA_AUDIO_EXTRACTOR_TOOLS_DIR` → 同级 `tools/` → 用户级共享缓存 `%LOCALAPPDATA%\MediaAudioExtractor\bin`」的顺序查找，只接受 SHA-256 匹配的二进制（不联网下载）。
> 旁挂工具直接使用、不复制到缓存，避免双份磁盘占用；如需让多个独立拷贝的 exe 共享一份工具，可运行 `MediaAudioExtractor.exe --cli --install-tools [--tools-dir <目录>]` 安装到共享缓存（按工具哈希分版本）。

### 方式二：从源码构建

```powershell
git clone https://github.com/StarAsh042/media-audio-extractor.git
cd media-audio-extractor

# 1) 获取第三方组件（二进制不入库，脚本固定版本并校验 SHA-256）
powershell -ExecutionPolicy Bypass -File tools\fetch-tools.ps1

# 2) 编译（输出薄 exe dist\MediaAudioExtractor.exe < 1 MB + dist\tools\ 约 23 MB）
 powershell -ExecutionPolicy Bypass -File build.ps1
```

- 编译器使用 Windows 自带的 `csc.exe`（.NET Framework 4.x），**无需安装 Visual Studio / .NET SDK**。
- `build.ps1` 在缺少 `tools\yt-dlp.exe` 或 `tools\ffmpeg.exe` 时会自动调用 `fetch-tools.ps1`。
  - `fetch-tools.ps1` **固定到具体版本并校验 SHA-256**（当前为 yt-dlp `2026.08.19`、精简 ffmpeg `tools/ffmpeg-minimal-7.1-r3`）。
  上游若发布新版本，脚本会校验失败并提示更新 —— 这是刻意的 fail-closed，避免悄悄换用未经审阅的二进制。
  升级时同步改脚本顶部那四个变量与 `src/Core/ToolManifest.cs` 的对应常量（`build.ps1` 会校验两处一致）；`-NoRun` 可只下载校验、不执行它们。
- 源码为 **C# 5** 语法（兼容自带编译器）：请勿使用字符串插值、`?.`、表达式体成员等新语法。

## 使用说明

### 第 1 步 · 获取完整音频

| 控件 | 说明 |
|---|---|
| 网址/文件 | 网址：支持 B 站、YouTube 等 1000+ 站点，可直接粘贴分享文本（自动提取链接，B 站裸 BV 号 / av 号也能识别；`/zh-Hans/` 这类语言段会被自动剔除）。本地文件：填**本地音频/视频文件的完整路径**即可；把文件或链接**直接拖进窗口**、或用「粘贴链接/路径」按钮都行 |
| 音质 | 最好音质（自动）/ 标准（≤128 kbps）/ 省流量（≤64 kbps）；用于「下载视频」时是画质上限（最好=不限、标准=≤1080p、省流量=≤720p）。**本地文件模式下自动置灰**（不适用） |
| 保存位置 | 网址模式：完整音频保存到该目录，文件名取视频标题。本地文件模式：不再复制一份完整音频，该目录仅作为第 3 步的导出目录 |
| ① 下载完整音频 / 载入本地文件 | 按钮文案随输入自动切换：网址则下载音轨、本地文件则直接载入 → 生成试听文件 → 解析波形；下载中可随时「取消」 |
| 下载视频（默认隐藏） | **1.5 秒内连按三次 ↓** 显示。只接受网址（含裸 BV / av 号），按所选音质档下载完整视频并用内置 ffmpeg 合并成 mp4，存到「保存位置」、文件名取视频标题；完成后「打开文件夹」可直接定位。它不进入波形流程，也不影响第 2、3 步 |

### 第 2 步 · 试听与选取片段

| 控件 | 说明 |
|---|---|
| 波形区 | 走纸墨线波形 + 网格/时间刻度；**琥珀色左右操作杆**调整起止；拖选区中间整体平移；空白处单击定位播放头、按住拖动（超过 4px）框选新选区；底部刻度尺拖动只预览、松手定位 |
| ▶ 播放 / ⏸ 暂停 / ▶ 继续 / ■ 停止 / 试听选区 | 按钮随播放状态切换；播放到末尾后再点播放从头开始；试听选区只播放当前选区，到末尾停在选区终点 |
| － 缩小 / ＋ 放大 / 全览 | 缩放视图（也可**滚轮**缩放、**按住右键拖动**平移） |
| 起点=播放头 / 终点=播放头 | 把当前播放位置设为选区起点 / 终点 |
| 起始 / 结束 | 精确到 0.1 秒的数值微调，与波形操作杆双向同步 |
| 全选 / 聚焦选区 / 回到开头 | 选中整段 / 视图放大到选区 / 播放头归零 |

**快捷键**（焦点在文本框、数字框或下拉框时让给控件，不抢占输入）：

| 按键 | 作用 |
|---|---|
| `Space` | 播放 / 暂停 / 继续（焦点在按钮上时等同点击该按钮） |
| `←` / `→` | 播放头左/右移动 1 秒 |
| `Shift + ←/→` | 播放头左/右移动 5 秒 |
| `Ctrl + ←/→` | 播放头左/右移动 0.1 秒 |
| `Home` / `End` | 播放头跳到开头 / 结尾 |
| `I` / `O` | 选区起点 = 当前播放头 / 选区终点 = 当前播放头 |
| `+` / `-` | 放大 / 缩小波形视图 |
| `0` | 全览波形 |
| `F` | 聚焦到当前选区 |

### 第 3 步 · 裁剪并保存选区

选择输出格式与码率、文件名（默认自动带标题与起止秒数），按需设置滤镜（低切 80 Hz、增益、响度标准化、淡入/淡出秒数），再点「③ 导出选区」；
「打开文件夹」可直接定位到成品。导出进行中格式/滤镜/码率等编辑控件会暂时禁用。文件名示例：

```
胖东来也能Asmr…晚安！_46s-93s.mp3      # 默认选区 = 总时长的中间三分之一
胖东来也能Asmr…晚安！_60s-68s.m4a
胖东来也能Asmr…晚安！_完整音频.flac
```

> `m4a` 源为 `.m4a/.mp4/.aac` 且所有滤镜关闭时直接复制音频流（速度快且无损）；开启任一滤镜时自动改为 AAC 重编码，状态标签会注明「直通」或「重编码 AAC」。
> 淡入、淡出各自不得大于选区时长，且两者之和不得超过选区时长；超出或码率不在该格式档位内时会给出提示（命令行返回退出码 2）。

## 命令行模式

```powershell
# 一次性下载并裁剪片段（快速通道：只下载所需的那几秒）
视频音频提取器.exe --cli --url <网址> --out <目录> [--start 0] [--dur 15] [--format mp3] [--no-section]
        [--format mp3|m4a|wav|flac|opus] [--bitrate <kbps>]
        [--fade-in <秒>] [--fade-out <秒>] [--gain-db <dB>] [--lowcut 80] [--loudnorm]

# 只下载完整音频（对应第 1 步）
视频音频提取器.exe --cli --full --url <网址> --out <目录> [--quality best|std|low]

# 从本地文件裁剪（对应第 3 步）
视频音频提取器.exe --cli --cut <本地文件> --out <目录> [--start 0] [--end 15] [--format mp3] [--name 名称]
        [--bitrate <kbps>] [--fade-in <秒>] [--fade-out <秒>] [--gain-db <dB>] [--lowcut 80] [--loudnorm]

# 其它工具
视频音频提取器.exe --cli --preview <本地文件> --wav <输出.wav> [--rate 44100]
视频音频提取器.exe --cli --peaks <wav> [--buckets 1000]
视频音频提取器.exe --cli --install-tools [--tools-dir <目录>]   # 将已校验工具装入共享缓存
视频音频提取器.exe --warm-preview-cache <本地文件> [--preview-cache-dir <目录>]  # 预热波形缓存
视频音频提取器.exe --clear-preview-cache [--preview-cache-dir <目录>]            # 清理波形缓存
```

| 参数 | 说明 |
|---|---|
| `--start` / `--end` | 起止秒数（`--end` 为绝对时间，`--dur` 为时长） |
| `--dur` | 省略或为 `0` 表示整段音频 |
| `--no-section` | 不使用「只下载所需片段」的快速通道，改为整段下载后再裁剪（少数站点/网络下更稳） |
| `--quality` | `best` / `std` / `low`，仅 `--full` 使用 |
| `--format` | `mp3`（默认）/ `m4a` / `wav` / `flac` / `opus`；未知格式报错（退出码 2） |
| `--bitrate` | 仅用于 `--cut` 与一次性 `--url` 模式；必须为所选格式的档位：mp3 128/192/320、m4a 128/192/256、opus 64/96/128/160；wav/flac 不支持 |
| `--fade-in` / `--fade-out` | 淡入 / 淡出秒数（0 ~ 30，默认 0）；各自不得大于选区时长且两者之和不超过选区时长 |
| `--preview-cache-dir` | 覆盖波形缓存目录（默认 `%LOCALAPPDATA%\MediaAudioExtractor\cache`，亦可用环境变量 `MEDIA_AUDIO_EXTRACTOR_CACHE_DIR`） |
| `--gain-db` | 音量增益（−24 ~ +24 dB，默认 0） |
| `--lowcut` | 低切高通：`80`（Hz）开启，`0` 或省略关闭 |
| `--loudnorm` | 无值开关；开启单遍响度标准化（−16 LUFS / TP −1.5 / LRA 11），输出 48 kHz |

退出码：`0` 成功，`1` 运行失败，`2` 参数错误或导出参数校验失败（未知格式、码率档位不匹配、滤镜超范围、淡入淡出超过选区时长等）。

## 工作原理

1. **下载**：`yt-dlp -f <音质选择> -o media.%(ext)s`；标题用 `--print-to-file` 单独取得。
   「下载视频」用同一套骨架加 `--merge-output-format mp4` 与画质格式（如 `bestvideo[height<=720]+bestaudio`），
   由内置 ffmpeg 合并视/音轨为 mp4（B 站等分离流站点必须合并，单文件站点直接落盘）。
   一次性片段模式还会用 `--download-sections` 只从 CDN 拉取所需的那几秒（比整段下载快一个数量级）。
   临时文件全部使用 ASCII 路径，成品再由 .NET 复制到目标目录 —— 中文标题、中文/含空格路径都不会出错。
2. **试听**：直接用**原文件**播放 —— WAV 走 winmm **MCI**，其余格式（m4a / mp3 / …）走
   「内置 ffmpeg 解码 → `waveOut` 流式输出」。两条路都支持精确定位与「播放 A~B 区间」，
   且不需要任何第三方音频库。
   （之所以不用 WPF 的 `MediaPlayer`：实测它打不开 m4a，那套栈对 MP4/AAC 支持不可靠。）
3. **波形**：解码时**顺带**算包络 —— 一次 ffmpeg 调用同时把 PCM 写到管道（供边解码边画）和写成 WAV
   （供放大时按区间快速读取）。因此波形是**渐进**出现的：长音频实测 0.5 秒内就能看到波形开始生长，
   而不是干等到解码结束。放大时只读取可视区间重算，兼顾细节与流畅度。
4. **裁剪与滤镜**：ffmpeg `-ss/-t` 裁剪后按需应用滤镜链（`highpass` 80 Hz → `volume` → `loudnorm` −16 LUFS → `afade` in → `afade` out；响度标准化时输出 48 kHz）。
   编码：mp3 用 `libmp3lame`，m4a 在源为 `.m4a/.mp4/.aac` 且无滤镜时 `-c:a copy` 直通、否则 AAC，wav 用 `pcm_s16le`，flac 用 `flac`，opus 用 `libopus`。
5. **界面**：KX-9 单主题（固定枪灰军机风，不跟随系统明暗）。面板 / 机壳 / 键帽 / 旋钮等静态材质由 GDI+
   程序化绘制并缓存为位图，叠加内嵌离线烘焙贴图（`assets/ui/grille.png` 喇叭罩、`metal-grain.png` 金属颗粒、
   `paper-fiber.png` 纸纤维，缺失时回退程序化纹理；零外部资源、零第三方依赖）；波形、VU 表针、指示灯、
   时间窗等动态元素实时绘制；标题栏用 `DwmSetWindowAttribute` 固定为深色。

## 参与开发

> **给外部贡献者的重要说明**
>
> `main` 分支受保护，且仅维护者可直接推送。
> **请向 `dev` 分支提交 Pull Request；直接向 `main` 提交的 PR 大概率不会受理。**

推荐流程：

1. Fork 本仓库到你自己账号
2. 从 `dev` 分支切出特性分支（`git checkout -b feature/xxx`）
3. 提交改动并推送到你的 Fork
4. 向本仓库的 **`dev` 分支** 开 Pull Request，等待 CI 通过与合并

分支流向：`feature/xxx` → `dev`（日常集成）→ `main`（发布版本）

---

## 项目结构

```
media-audio-extractor/
├── src/
│   ├── Core/                      # 纯逻辑：格式/导出选项/命名/来源校验/格式化/手势/命令行转义
│   ├── Extractor/                 # 下载与导出引擎、ffmpeg 参数、波形峰值读取、工作区、内置组件
│   ├── Media/                     # 播放器门面、MCI（WAV）、waveOut + ffmpeg（mp3/m4a/…）
│   ├── UI/                        # 主窗体（布局/导出/播放/任务）、波形控件、主题、进度条
│   ├── Diagnostics/               # 自检：SelfTest（--selftest）、UiProbe（--dumpui/--uiauto/--themetest）
│   ├── Cli.cs / Program.cs        # 命令行入口与模式分发
│   └── AssemblyInfo.cs
├── assets/
│   ├── app.manifest               # DPI 感知 / 权限 / 兼容性声明
│   ├── icon.ico                   # 程序图标（多尺寸）
│   ├── gen_icon.py                # 图标生成脚本（Pillow）
│   └── ui/                        # 内嵌 UI 离线烘焙位图（喇叭罩、金属颗粒、纸纤维贴图）
├── tools/
│   ├── fetch-tools.ps1            # 下载 yt-dlp / ffmpeg（二进制不入库）
│   ├── ffmpeg-minimal/            # 精简 LGPL FFmpeg 的复现构建脚本与来源说明
│   ├── LICENSE.FFmpeg.txt         # 精简 ffmpeg 的 LGPL 许可原文（ffmpeg -L）
│   └── README.md                  # 组件来源与许可证
├── docs/images/                   # README 截图
├── build.ps1                      # 一键构建（薄 exe + dist\tools\ 旁挂，校验版本与哈希）
├── dist/                          # 构建产物（已 gitignore）
├── CHANGELOG.md
├── LICENSE                        # MIT
└── README.md
```

## 自检模式（隐藏）

程序内置了无人值守自检，便于在 CI 或改动后快速回归：

```powershell
MediaAudioExtractor.exe --selftest [--selftest-out 报告.txt]     # 纯逻辑用例（不依赖内置组件/网络）
MediaAudioExtractor.exe --selftest --media                      # 追加媒体链路用例（需旁挂/缓存 ffmpeg，不联网）
MediaAudioExtractor.exe --dumpui  shot.png [light|dark]   # 离屏渲染并校验控件越界/重叠（主题参数仅为兼容保留）
MediaAudioExtractor.exe --themetest shot.png              # 校验单主题一致性、文字对比度与自绘部件完整性
MediaAudioExtractor.exe --uiauto "来源" "输出目录" 0 shot.png [light|dark] [第二个来源]
                                                          # 自动点击：载入 → 播放 → 缩放 → 平移 → 选区 → 导出
                                                          # 「平移」一步会输出 耗时/步 与 包络重算次数，
                                                          # 用于回归拖动手感（正常应为 0 次重算）
                                                          # 给了「第二个来源」会再载入一次，
                                                          # 用于回归「二次载入」（旧试听文件被占用）
```

「来源」既可以是网址，也可以是本地文件路径（自检全程无需外网，可配合本地 HTTP 服务使用）。

CI（`.github/workflows/build.yml`）每次 push / PR 都会运行：`--selftest`（纯逻辑）、`--dumpui`、`--themetest`；
`--selftest --media` 只在非 PR 的 push / 手动触发时运行（PR 来自不可信分支，只下载校验组件、不执行它们）。
任一步失败都会把报告与截图作为 artifact 上传。

## 已知限制

- 需要系统安装 .NET Framework 4.x（Windows 10 / 11 默认自带）。
- 载入会生成一份临时 WAV 作为**波形缓存**（约 5 MB/分钟，超长音频自动降到 22.05 kHz），存放于 `%LOCALAPPDATA%\MediaAudioExtractor\work`，下次载入时自动清理。它只用于按区间快速读取波形，**试听不经过它**（试听直接播源文件）。
- 试听为「原文件直出」，但 m4a / mp3 等走 ffmpeg 实时解码为 44.1 kHz 立体声再输出；**导出文件按所选格式/码率编码**（m4a 在源兼容且无滤镜时直通复制，启用任一滤镜会强制重编码为 AAC；wav/flac 保持无损）。
- 1080P 及以上画质需要 B 站大会员，但音轨匿名即可获取，不影响本工具使用；「下载视频」选「标准 / 最好」时若账号无大会员，yt-dlp 会自动退到可下载的最高档（匿名通常为 720p）。
- 「下载视频」只支持网址（含裸 BV / av 号）；本地文件请走「① 下载完整音频」载入后裁剪。
- 需要登录才能访问的内容请在浏览器中确认可播放；本工具暂不支持传入 Cookie。
- **不支持网络（UNC）路径**：`\\主机\共享\...` 形式的输入会被拒绝 —— 载入它会向该地址发起 SMB 连接并可能把本机 NTLM 凭据交给对方。请先把文件复制到本地磁盘再载入。

## 许可证

本仓库代码以 **MIT License** 发布，见 [LICENSE](LICENSE)。

内置的第三方组件：

- [yt-dlp](https://github.com/yt-dlp/yt-dlp) —— The Unlicense
 - [FFmpeg](https://ffmpeg.org/)（[精简 LGPL 7.1 构建](tools/ffmpeg-minimal/SOURCES.md)）—— **LGPL 2.1 或更高版本**（许可原文见 [LICENSE.FFmpeg.txt](tools/LICENSE.FFmpeg.txt)）

若你要再分发发布目录（exe + `tools/`），请按 LGPL 第 6 条随附许可文本、构建脚本与源码获取途径（详见 [SOURCES.md](tools/ffmpeg-minimal/SOURCES.md) 与 [THIRD-PARTY-NOTICES.md](tools/ffmpeg-minimal/THIRD-PARTY-NOTICES.md)）。
