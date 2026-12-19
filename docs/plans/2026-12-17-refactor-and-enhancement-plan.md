# 重构与增强实施计划（v2026-12-17）

> 状态：计划已定稿（仅计划文档，暂不实施；`src/`、构建脚本、CI 均未改动）
> 适用版本：v1.0.0 之后的下一个迭代
> 约束：C# 5 / .NET Framework 4.x / WinForms / `csc.exe` 编译；保持**单 exe 分发**、不引入第三方库

## 1. 已确认的方向

来自评审讨论的决策：

- 允许把 `src/MediaAudioExtractor.cs` 拆成多个 `.cs`，构建仍产出单个 exe。
- 正确性 bug 专项优先处理（工作目录隔离、取消竞态、UI 线程调度、自检退出码、URL/UNC 一致性、播放器状态机等）。
- 「下载视频」隐藏手势（连按三次 ↓）改为**带时间窗口**，并忽略按住方向键的自动重复。
- 体验增强聚焦：**更顺手的播放器 / 波形交互**。
- 导出增强聚焦：**更多输出格式与音视频滤镜**。
- 增加本地 `--selftest` 自检模式，并接入 CI。
- 明确的非目标（留待后续）：批量队列 / 多片段导出、Cookie/登录内容、代理、视频字幕/封面等下载增强、设置持久化、A-B 循环与倍速。
- 界面以 `retro-2b-kx9-field-radio`（v5）为产品 UI 目标稿（2026-12-19 确认）：**按概念稿重排主窗体**；静态材质采用**离线烘焙位图 + 动态元素 GDI+ 绘制（路线 C）**；接受 Poly Haven / ambientCG 的 **CC0 贴图用于离线烘焙**（不增加运行时依赖）。
- 主题固定为 **KX-9 单主题**（暗调军机风，不再跟随系统浅/深色）；`04 MONITOR` 的控件能映射真实功能的映射真实功能，不能映射的做静态装饰。
- 当前**只保留计划文档，暂不实施**；实施启动另行通知。

---

## 2. 目标与非目标

### 2.1 目标

1. 修复评审中确认的高优先级逻辑错误，尤其是会让用户白等、导出失败或误选文件的问题。
2. 拆分源码结构，消除 yt-dlp 调用、URL/路径校验、导出命名等重复实现，保持单 exe 构建。
3. 播放器与波形交互达到「可日常顺手使用」：真正的暂停/续播、精准定位、拖动不卡、可拖拽框选、快捷键、亚秒刻度。
4. 导出支持更多格式、码率与常用滤镜，GUI 与 CLI 行为一致。
5. 建立本地 `--selftest` 与更有效的 CI 门禁。

### 2.2 非目标

- 不实现批量 URL 队列、一条波形多片段导出、下载视频增强、登录/Cookie、代理。
- 不引入外部 NuGet / 测试框架 / 第三方音频库。
- 不改变「内置 yt-dlp + ffmpeg」与固定版本 + SHA-256 校验的安全约定。
- 不改变隐藏视频按钮的触发键（仍为 ↓），只增加时间窗口和自动重复防护。

---

## 3. 源码拆分方案

### 3.1 目标结构

保持命名空间 `MediaAudioExtractor` 不变，减少无谓的可见性改动。按职责拆分，约 18 个文件，不拆得过碎：

```
src/
├── AssemblyInfo.cs              # 程序集属性（现文件头）
├── Program.cs                   # Main 入口、隐藏模式分发（含 --selftest）
├── Core/
│   ├── Fmt.cs                   # 时间/数值格式化（修 Clock 截断）
│   ├── CmdLine.cs               # Quote()、参数转义
│   ├── SourceInput.cs           # UNC 判断、本地路径解析、URL 整理 IsSafeUrl/NormalizeMediaUrl
│   ├── Naming.cs                # SanitizeName、唯一路径、导出文件名（统一后缀规则）
│   └── DownGesture.cs           # 「连按 ↓」状态机（可注入时钟，便于单测）
├── Extractor/
│   ├── AudioSession.cs          # AudioSession、ExportFormat/ExportOptions 等数据模型
│   ├── Tools.cs                 # 组件解压与哈希校验（并发加固）
│   ├── ProcessRunner.cs         # 进程启动、行读取、取消杀进程树
│   ├── YtDlpRunner.cs           # 统一 yt-dlp 参数构建与下载（音频/视频/片段）
│   ├── Extractor.cs             # 业务编排：DownloadWhole/DownloadVideo/LoadLocal/CutLocalFile
│   ├── FfmpegArgs.cs            # 裁剪/转码/滤镜参数构建（可纯函数测试）
│   └── PeakReader.cs            # WAV 头解析、ReadPeaksRange/ReadPeaksFromWav
├── Media/
│   ├── IAudioPlayer.cs          # 播放器接口（新增 IsPaused/Resume）
│   ├── Player.cs                # 按格式选择后端与降级
│   ├── MciPlayer.cs             # WAV / MCI
│   └── WaveOutPlayer.cs         # ffmpeg → waveOut 流式播放
├── UI/
│   ├── Theme.cs
│   ├── FlatProgress.cs
│   ├── WaveformView.cs          # 波形绘制、选区、拖拽、快捷键辅助
│   ├── MainForm.cs              # 界面搭建、状态刷新、主题
│   ├── MainForm.Jobs.cs         # 下载/视频/导出任务与取消
│   ├── MainForm.Playback.cs     # 播放控制与 ticker
│   └── MainForm.ExportUi.cs     # 第 3 步控件（格式/码率/滤镜）
├── Cli.cs                       # 命令行模式
└── Diagnostics/
    ├── UiProbe.cs               # --dumpui/--uiauto/--themetest
    └── SelfTest.cs              # --selftest
```

### 3.2 构建脚本调整

- `build.ps1`：把单一 `$src` 改为收集 `src` 下全部 `*.cs`（`Get-ChildItem -Recurse -Filter *.cs | Sort-Object FullName`），其余参数、资源内嵌、图标、manifest 保持不变。
- 保持 `build.ps1` 纯 ASCII 注释与输出（PowerShell 5.1 解析要求）；`fetch-tools.ps1` 保持现有 UTF-8 BOM。
- 拆分阶段**只移动代码、不改行为**：先以现有 `--dumpui`、`--themetest`、`--uiauto` 做基线回归，再进入功能/修复改动。
- README「项目结构」、源码为多文件的说明同步更新；`README` 中「全部源码（单文件）」及相关措辞修正。

---

## 4. 阶段划分与工作项

按依赖与风险排序，每阶段独立提交、可单独验证。

### 阶段 0：源码拆分（行为不变）

- [ ] 按 3.1 建立目录与文件，移动类型；`MainForm` 用 `partial class` 拆为 4 个文件。
- [ ] `build.ps1` 支持多文件编译；验证输出仍为单文件 `dist/MediaAudioExtractor.exe`。
- [ ] 确认所有文件 UTF-8（`/codepage:65001`）编译通过，无新语法（禁用 `?.`、字符串插值、表达式体、`nameof` 等 C# 6+ 语法）。
- [ ] 基线自检：`--dumpui light/dark`、`--themetest`、一次本地 `--uiauto` 输出与拆分前一致（人工比对关键指标）。

**完成标准**：行为无变化，构建成功，基线自检通过。

---

### 阶段 1：正确性加固（P0/P1）

#### 1.1 任务级工作目录隔离（修「下载视频」破坏音频会话/误选旧文件）

问题回顾：
- `DownloadVideo` 复用并清空当前音频会话的 `WorkDir`，而 `OnDownloadVideo` 声称不触碰会话/播放器；
- `PickMediaFile` 可能选中残留的 `media.*`、`export_*.mp3`；
- 取消导出不清理临时文件；
- `Tools.ExtractEmbedded` 使用固定 `.tmp`、长度命中缓存，存在并发与缓存校验弱点。

方案：
- 新增 `Workspace` 概念：`%LOCALAPPDATA%\MediaAudioExtractor\work` 为根，每次任务/会话使用唯一子目录：
  - 音频会话：`session-<yyyyMMdd-HHmmss>-<guid8>\`（源文件、预览/波形缓存 WAV、title.txt）；
  - 视频下载任务：`video-<...>\`（独立于当前会话，不 `ResetWorkDir`）；
  - 导出临时：`export-<...>\` 或应用临时子目录，`finally` 中无论成功、失败、取消均尝试删除。
- 用 `.lock` 文件（独占打开）标记正在使用的目录；启动时/新任务时只清理可取得锁且超过保留期（如 24 小时）或已结束的目录，绝不删除活动会话。
  - GUI 切换/关闭会话后释放并清理旧会话目录；
  - CLI 一次性任务在 `finally` 清理；`--full` 保留输出提到的路径，由陈旧清理策略回收。
- `PickMediaFile` 只扫描本次任务自己的目录，保留对 `preview-*`、`title.txt`、`.part/.ytdl/.temp` 的过滤，并排除 `export-*`/`output.*`。
- 导出 `CutLocalFile` 的临时文件写入独立临时路径，取消/异常路径也要删除临时文件；成功后再 `File.Copy` 到最终路径（沿用现有中文路径处理）。
- `Tools.Ensure` / `ExtractEmbedded` 并发加固：
  - 命名互斥（如 `Local\MediaAudioExtractor.Tools`）保护首次解压；
  - 写入唯一临时文件名 `<exe>.<pid>.tmp`，哈希校验通过后原子移动；目标已存在时不删除正在运行的 exe，校验长度/哈希一致则复用；
  - 保留现有 SHA-256 固定值；可增加 hash stamp 文件避免每次启动重复哈希，同时避免仅凭长度误信损坏文件。

**验收**：
- 已载入下载音频/本地音频时点击「下载视频」，当前会话的 `SourcePath`/`PreviewWav` 仍存在，试听、缩放、导出全部正常；视频落到自己的输出文件。
- 取消导出后工作目录无 `export-*` 残留；残留旧 `media.*` 不会被当作本次结果。
- 逻辑单测覆盖 `PickMediaFile` 过滤规则。

#### 1.2 取消机制重构（消除竞态）

问题回顾：`_cancel` 在任务内部多次重置；`_cancelEngine` 在后台线程才赋值；`Process.Id` 在启动前访问；`Run()` fallback 忽略取消；成功路径不检查取消。

方案：
- 每个任务在 UI 线程创建独立的 `CancellationTokenSource`（.NET 4.0 已有 `System.Threading.CancellationToken`），在启动线程前赋给 `MainForm` 当前任务；引擎方法接收 `CancellationToken`，内部不再重置取消标志。
- 新增 `ProcessRunner` 统一执行外部进程：
  - 先 `Start()` 成功，再加锁登记 `Process`；注册 token 回调时若已取消立即终止；
  - 取消时终止进程树（保留 `taskkill /PID <pid> /T /F` 或后续 Job Object 替换），并确保只杀已启动的进程；
  - 读取 stdout/stderr 行回调，避免管道写满。
- 每次阶段切换前检查 `token.ThrowIfCancellationRequested()`：下载前、解码前、裁剪前、`Run()` 片段失败 fallback 前、成功收尾前；取消统一抛 `OperationCanceledException`。
- UI `OnCancel` 只调用当前任务的 `cts.Cancel()`，不存在空窗；结果回调以 `OperationCanceledException` 判定取消，不再依赖跨线程布尔标志。
- 清理逻辑放在 `finally`，取消时也释放工作区临时资源。

**验收**：
- 在任务刚启动、探测期间、下载中、解码中、导出中分别点击取消，均能快速中止且状态显示「已取消」。
- 取消后不会继续启动后续 yt-dlp/ffmpeg 进程；不会出现「已取消但后来完成」。
- 可注入测试/自检：连续快速启动+取消若干次无悬挂进程、无异常崩溃。

#### 1.3 UI 线程调度与启动顺序

方案：
- `PrepareTools` 改在窗体 `OnShown`（或 `OnHandleCreated` 一次触发）启动，不再在构造函数里排入线程池。
- `Post(Action)` 不再在 `BeginInvoke` 失败时当前线程直接执行：
  - 句柄可用时 `BeginInvoke`；
  - 句柄未建时入队，在 `OnHandleCreated` 统一 flush；
  - 已销毁/释放则丢弃（或写不依赖控件的日志文件）。
- 所有后台线程回调只允许通过 `Post` 更新控件；`AppendLog`、状态栏、`MessageBox` 一律在 UI 线程。

**验收**：
- 热启动（组件已缓存）连续启动 20 次无跨线程异常/崩溃。
- 关闭窗体时后台任务回调不会触发已释放控件。

#### 1.4 输入校验与 URL 整理统一

方案：
- 新增 `SourceInput.Resolve(raw)`（或等价 helper），GUI 与 CLI 共用：
  1. `Trim` 后先检测 UNC（包括 `\\`、`//`、`\\?\UNC\` 等 NET 路径形态），**在调用 `File.Exists` 之前**拒绝；
  2. 尝试本地文件（带引号路径去引号）；存在则返回 `LocalPath`；
  3. 否则调用 `NormalizeMediaUrl(raw)`，返回 `Url` 或明确错误原因。
- 引擎入口（`DownloadWhole`、`DownloadVideo`、`Run` 替代实现）内部先做 `NormalizeMediaUrl`，再执行 `IsSafeUrl`；GUI 不再提前重复整理（`OnDownload` 只传原文），CLI 与 GUI 得到完全一致的行为。
- `NormalizeMediaUrl` 修正：
  - 提取 URL 时剔除紧邻的中文标点/尾部标点（`，。！？；：、）】》」』”’` 等）与不成对的右括号；保留合法 query（`?p=2&vd_source=...`）；
  - 链接存在时不再对任意链接做 BV 子串替换；仅对裸 `BV`/`av` 输入（或明确 B 站 host 的 B 站链接）做编号识别与地址拼接；BV 正则加边界并校验长度/字符集；
  - 语言段剔除保持仅针对 B 站 `locale + 已知栏目` 组合；
  - 任何返回的 URL 必须通过 `IsSafeUrl`，否则返回 `null`，不再有「不安全仍返回」的分支；
  - 改写日志在引擎内统一输出（`已自动整理网址：原 → 新`）。
- CLI `--preview`、`--peaks`、`--cut` 也先过同一 UNC/路径检查，再访问文件。
- `OnPaste` 复用同一套 URL 提取/剪裁规则，不再维护第二份正则。

**验收（进入 `--selftest`）**：
- 分享文案含前后缀中文、末尾中文标点 → 提取干净 URL；
- 裸 BV / av 号 → 标准地址；带 `?p=2` 的 `/zh-Hans/video/BV...` → 去掉语言段且保留 query；
- 普通非 B 站链接里偶含 `BVxxxx` → 链接不被改写；
- 含双引号/空白/控制字符的 URL → 拒绝；`\\host\share` → 拒绝且不触发 SMB；
- GUI 与 CLI `--full` 对同一分享文案结果一致。

#### 1.5 界面状态与边界小修

- 合并 `UpdateSourceMode` 与 `UpdateUiState` 为单一 `RefreshUiState()`：输入变化时同步更新按钮文案、`_cmbQuality`、`_btnVideo.Enabled`、`_btnDownload`/其他控件状态，修复本地/网址切换时「下载视频」按钮启用状态不同步。
- 新增 `MinClipSeconds = 0.05` 常量，统一规则为「短于 0.05 秒无效」（即 `>= 0.05` 允许）；GUI 导出、拖动最小长度、引擎 `CutLocalFile`、CLI `--cut`、`--url` 全部复用；边界测试 0.05 通过、0.049 拒绝。
- `Fmt.Clock` 改为整数十分之一秒：`tenths = Round(max(0,s)*10)` 再拆 mm:ss.t，修复 2.3 → 00:02.2 的截断错误；补单测（2.3、59.99、3599.96、0、负数）。
- 统一 `Naming`：
  - `DownloadWhole`/`DownloadVideo` 标题清洗后为空时回退 `audio`/`video`，避免生成 `.m4a` 隐藏文件；
  - 用户输入文件名若已带当前目标扩展名则先剥离，避免 `abc.mp3.mp3`；
  - 默认文件名与截断长度统一到一处（标题 + 后缀总长不超过上限）；
  - GUI 与 CLI 统一后缀规则；旧一次性 `--url` 的文件名改为与 GUI 一致（`_完整音频` / `_<start>s-<end>s`），在 CHANGELOG 注明。
- 任务开始时复位波形位置/选区标签/导出状态显示，避免失败后残留旧值；`OnOpenFolder` 在保存位置变化后不沿用过期 `_lastFile`（记录最近导出文件与目录的对应关系或重置）。
- 玩转面板边界：`OnSelectionNumbers` 在最短边界与最大时长间的行为补测试（确保不抛异常）。

#### 1.6 波形包络一致性

- 统一峰值为**绝对振幅**（0..1，sample/32768）：去掉 `ReadPeaksRange` 末尾按区间最大值归一化的逻辑；整段与放大视图切换不再跳变。
- `ReadPeaksRange` 返回失败标志（文件缺失/损坏/读取异常）时，UI 保留原包络或退回 `_fullPeaks`，而不是用全 0 数组覆盖导致波形消失。
- 修复 `DecodeWithPeaks` 成功判定：
  - 检查 `WaitForExit(timeout)` 返回值，超时则终止并报错，不把 `ExitCode` 异常当成 0；
  - stderr 线程使用明确同步（或改用 `BeginErrorReadLine` + 完成信号），避免超时后并发读 `StringBuilder`；
  - 取消时立即结束而不是等待超时。
- 可选加固：实际解码样本数与探测时长不一致时，按实际 WAV 帧数校正（或生成时记录真实总帧数）。

---

### 阶段 2：播放器与波形交互

#### 2.1 「下载视频」隐藏手势时间窗口

- 新增 `DownGesture` 纯状态机（`Press(nowMs, isRepeat) -> bool revealed`）：
  - 只有**窗口内连续三次有效 ↓**（建议默认 1.5 秒内，即每次与上一次间隔 ≤ 1500ms）才显示按钮；
  - 任何其他键或超时重置计数；`isRepeat`（来自 `ProcessCmdKey` 的 `msg.LParam` 重复位）不计入；
  - 仍然只观察、不吞键，不影响输入框光标移动。
- 在 `--selftest` 中测试时间窗口、重复键、其他键打断。
- 是否在日志中提示「连续按 ↓ 可显示下载视频」？保持隐藏特性，不加提示；仅解锁时记录日志。

#### 2.2 播放状态机：真正的暂停 / 续播 / 定位

接口调整：`IAudioPlayer` 增加 `bool IsPaused { get; }`、`void Resume()`；各后端实现：

- **MCI**：
  - `Pause()` 调用 `pause alias`，`Resume()` 调用 `resume alias`（失败则回退到按当前位置 `play from`）；
  - `Seek()` 在暂停时保持暂停（验证 MCI `seek` 在 paused 状态的行为；若不支持，记录挂起位置，`Resume()` 时从新位置开始）；
  - 增加 `_lastError`，把 open/play/pause/seek 的 MCI 失败通过 `LastError` 暴露给界面。
- **WaveOutPlayer**：
  - 状态明确区分 `Stopped / Playing / Paused / Seeking`；
  - `Pause()`：`waveOutPause`，记录当前精确位置（`PositionMs`）并同步给界面；
  - `Resume()`：`waveOutRestart`，**不重启 ffmpeg、不重建输出设备**；
  - 暂停中 `Seek(ms)`：不自动开始播放；仅记录新起点/标记待恢复位置，`Resume()` 时从该位置启动；或立即以新位置重建并保持 paused，但要求无声音泄漏；
  - 播放结束/范围试听结束时正确更新状态、位置和按钮文本；
  - 修复 `BufferFree`：按每块实际样本数（`got / 2`）判断可复用，保留 `WHDR_DONE` 兜底；
  - 读取并持续排空 ffmpeg `stderr`（异步/后台线程，仅保留末尾有限文本），解码失败或 `waveOutWrite` 失败时设置可读 `LastError`；
  - `Start` 失败路径确保设备/缓冲清理完整。
- **MainForm 播放控制**：
  - 维护暂停状态：暂停前/暂停时把 `_wave.Position` 精确同步为 `PositionMs / 1000`；
  - 播放按钮状态：`▶ 播放` / `⏸ 暂停` / `▶ 继续`；`UpdateTransportUi` 同步；
  - 播放到末尾后再点播放从 0 开始；仅选区试听结束停在选区末尾；
  - ticker 在暂停/停止时正确停止并刷新一次位置。
- **试听选区**：`OnAudition` 前若选区过短给出提示/禁用；范围到达终点后保持选区不变、位置落在终点。

#### 2.3 波形交互升级

- **点击 vs 拖动框选**：
  - 左键单击波形空白处：定位播放头（保持现有行为）；
  - 左键在空白处拖动（超过 4px 阈值）：创建新选区（起点=按下位置，终点=当前位置），避免与「拖动播放头」冲突；
  - 拖左右操作杆：调整起止；拖选区中间：整体平移（保持现有）；
  - 点击/拖动时更新光标样式反馈（Hand / SizeWE / SizeAll / IBeam 可选）。
- **拖动定位不卡顿**：
  - 拖动播放头期间只更新界面上的 `Position` 与时间标签，不发 Seek；鼠标松开时提交一次 Seek（单击则立即 Seek）；
  - 若仍在播放，提交 Seek 后从新位置继续播放；
  - 用自检计数器验证：拖动 60 步只产生 ≤1 次 Seek / 0 次额外解码进程。
- **选区精度与同步**：
  - 显示统一：数值框、选区时长标签、起止时间标签使用同一取整/格式规则（0.1s 精度），修复拖动后数值框与标签跳变/不一致；
  - 全选保留精确总时长，不因显示取整截掉尾部；导出使用真实选区值；
  - 起点/终点数值输入在越界时钳位但不崩溃（沿用并测试 `SetNumValue`）。
- **快捷键**（`ProcessCmdKey` 或 `IsInputKey`，避免干扰文本输入）：
  - `Space`：播放/暂停/继续（焦点在文本框/数字框/下拉框时让给控件）；
  - `←` / `→`：播放头 ±1 秒；`Shift+←/→`：±5 秒；`Ctrl+←/→`：±0.1 秒（焦点在可编辑输入框时除外）；
  - `Home` / `End`：播放头到开头/结尾（或视图开头/结尾，按入口行为明确）；
  - `I` / `O`：起点=播放头 / 终点=播放头；
  - `+` / `-` / `0`：放大/缩小/全览；`F`：聚焦选区；
  - 快捷键行为写入 README 使用说明。
- **刻度尺细化**：
  - `NiceStep` 增加 0.1 / 0.2 / 0.5 秒档；
  - 根据步长格式化标签（<1 秒显示 0.1 秒精度），按文字宽度跳过可能重叠的标签。
- **键盘焦点与细节**：
  - 明确设置 `TabIndex`，保证 Tab 顺序合理；波形控件保留可聚焦；
  - 波形上双击操作杆/选区？本阶段不做；保持操作简单。

**验收**：
- `--uiauto` 扩展打印/断言：播放→暂停→继续的位置连续性、暂停时 Seek 不恢复播放、波形拖动步数/Seek 次数、选区与数值同步、键盘操作可用。
- 本地手工验证 m4a/mp3 源（WaveOut 路径）与 wav 源（MCI 路径）行为一致。

---

### 阶段 3：导出格式与滤镜

#### 3.1 格式与码率

| 格式 | 编码/容器 | 码率选项 | 说明 |
|---|---|---|---|
| mp3 | `libmp3lame` | 128 / 192（默认）/ 320 kbps | 保留现有默认 192 |
| m4a | 源兼容且无滤镜时 `copy`；否则 AAC | 128 / 192（默认）/ 256 kbps | 直通条件：源为 `.m4a/.mp4/.aac` 且无滤镜；有滤镜强制重编码 |
| wav | `pcm_s16le` | 无 | 保持无损 PCM |
| flac | `flac` | 无 | 新增无损压缩格式，扩展名 `.flac` |
| opus | `libopus`（`.opus`） | 64 / 96 / 128（默认）/ 160 kbps | 新增高效有损格式；已确认内置 ffmpeg 支持 |

- 格式/扩展名由统一表驱动（不再用 `if/else` 链 + `NormalizeFormat` 的模糊前缀匹配）；未知格式报明确错误（CLI 退出码 2），而不是静默变成 mp3（或保留 CLI 兼容但给出警告，计划采用明确报错并更新 README）。
- 码率控件随格式动态启用/禁用和填充选项；wav/flac 时禁用。
- `ExportOptions` 数据模型统一承载 GUI 与 CLI 的所有导出参数。

#### 3.2 滤镜

已确认内置 ffmpeg 7.1 支持 `highpass`、`volume`、`loudnorm`、`afade` 等（`-filters` 已核对）：

- **低切（高通滤波）**：复选框，固定 80 Hz（去低频轰鸣/交流声）；CLI：`--lowcut 80`（0/缺省=关闭）。
- **音量增益**：-24 ~ +24 dB，步进 0.5/1 dB，默认 0；`volume=<x>dB`。
- **响度标准化**：复选框，单遍 `loudnorm=I=-16:TP=-1.5:LRA=11`；启用时输出统一重采样到 48 kHz（避免 loudnorm 的 192 kHz 中间采样率直接写入 wav/flac 造成体积膨胀）。
- **淡入 / 淡出**：秒数（0~30，0=关闭；`afade=t=in:st=0:d=...` / `afade=t=out:st=dur-fadeOut:d=...`）。
- 滤镜链顺序固定：`highpass → volume → loudnorm → afade(in) → afade(out)`；输入 `-ss/-t` 裁剪后应用，淡入淡出相对选区起止。
- 校验：
  - 淡入/淡出非负，且 `fadeIn + fadeOut <= 选区时长`（超过则报错，CLI 退出码 2）；
  - 非法增益/范围报错；
  - 任一滤镜启用 → 禁止 `m4a copy`，自动切换为 AAC 重编码，并在界面/日志说明。
- 滤镜与 `mp3/m4a/wav/flac/opus` 全部组合可用；不做降噪/变速等复杂滤镜（列为后续）。

#### 3.3 界面（第 3 步）

- 第 3 步 GroupBox 增高，改为两行布局：
  - 第一行：输出格式 [下拉] · 码率 [下拉] · 文件名 [输入] · ③ 导出选区 · 打开文件夹；
  - 第二行：滤镜：淡入 [数字] 秒 · 淡出 [数字] 秒 · 增益 [数字] dB · ☑ 低切 80Hz · ☑ 响度标准化；
  - 底部保留状态/选区摘要标签。
- 窗体 `ClientSize`/`MinimumSize` 相应调整（新增高度），确保默认/放大/最小尺寸下无越界、无重叠（`--dumpui` 验证；阶段 5 前仍沿用现有双主题截图，阶段 5 界面重排后按 KX-9 单主题统一重拍）。
- 主题系统自动覆盖新控件；数字框/下拉框的可读性一并检查（阶段 5 切换为 KX-9 单主题）。
- 导出按钮状态、取消按钮沿用统一状态机；导出进行中禁用格式/滤镜编辑。

#### 3.4 CLI

- 兼容现有参数：`--format mp3|m4a|wav|flac|opus`、新增 `--bitrate <kbps>`；
- 新滤镜参数：`--fade-in <秒>`、`--fade-out <秒>`、`--gain-db <dB>`、`--loudnorm`、`--lowcut <Hz>`；
- `--cut` 与 `--url` 一次性模式都支持；参数错误统一返回 2，并在帮助文本和 README 中列出；
- 注意与下载音质参数 `--quality` 区分命名，不复用。

**验收**：
- `--selftest` 覆盖 `FfmpegArgs` 组合（各格式 × 码率 × 滤镜、m4a 直通/重编码切换、滤镜链顺序、校验错误）；
- 离线媒体自测：由测试代码生成 2 秒正弦/静音 WAV → 用内置 ffmpeg 导出各格式，`ProbeDuration` 校验时长；滤镜组合验证退出码 0 与输出时长；
- GUI 手工验证：新布局、格式切换码率联动、滤镜导出、取消导出。

---

### 阶段 4：`--selftest` 与 CI

#### 4.1 `--selftest`（本地自检模式）

- 程序入口新增 `--selftest`（以及可选 `--selftest --media` 或 `--selftest-full` 跑媒体链路），不显示 UI，不需要网络；失败输出具体用例与期望/实际，退出码 0/1。
- 建议支持 `--selftest-out <path>` 写报告文件，控制台输出尽量复用 `Cli` 的 UTF-8/AttachConsole 方式。
- **纯逻辑用例**（默认 `--selftest`，速度快、不依赖解压组件）：
  - `Quote`：引号、引号前反斜杠、结尾反斜杠、空格、中文路径、空串；
  - `IsSafeUrl` / `NormalizeMediaUrl`：见 1.4 验收用例；含恶意注入字符；
  - `IsUncPath` / `ResolveLocalFile`：UNC 各种前缀拒绝；本地路径引号剥离；
  - `SanitizeName` / `IsReservedName` / 文件命名：非法字符、保留设备名、空标题回退、扩展名去重、超长截断；
  - `Fmt.Clock` / `Fmt.Num`：浮点边界值；
  - `DownGesture`：时间窗口、重复键、打断重置；
  - 峰值读取：内存/临时生成的小 WAV（PCM16 单声道/立体声）验证包络值、区间读取、缺失文件回退行为；
  - `ExportOptions` / `FfmpegArgs`：格式码率矩阵、滤镜顺序、校验失败；
  - `MinClipSeconds` 0.05/0.049 边界；`SetNumValue` 极端时长边界（避免 NumericUpDown 越界异常）。
- **媒体用例**（`--selftest --media`，需内置 ffmpeg，本地运行）：
  - `Tools.Ensure` 可用且哈希正确；
  - 代码生成短 WAV → 各格式导出 → 时长/文件存在校验；
  - 带淡入淡出/增益/响度/低切的导出成功；m4a 有滤镜时走 AAC；
  - 取消导出后无临时文件残留。

#### 4.2 CI（`.github/workflows/build.yml`）

- 继续 `Start-Process -Wait -PassThru` 获取退出码（GUI 子系统程序注意项保持不变）。
- 修正 `--dumpui` 退出码后，CI 真正断言布局检查：
  - `--dumpui`（浅色）与 `--dumpui`（深色）均退出 0；
  - `--themetest` 退出 0；
  - `--selftest`（纯逻辑）所有事件运行；
  - `--selftest --media` 在非 PR 的 push/手动触发时运行（遵守现有 PR 不执行外部二进制的策略；或由维护者确认后统一执行）。
- 失败时上传报告/截图为 artifact（可选但建议）。
- 可增加一个离线 `--uiauto` 用例（由测试代码生成本地 WAV，不需要外网）在非 PR 运行，回归「载入→选区→导出→二次载入」。

---

## 5. 文档与兼容性

- README 更新：
  - 项目结构（多个 `.cs`）；构建说明不变；
  - 功能列表：格式/码率/滤镜说明；m4a「直通」条件说明；快捷键列表；手势时间窗口；`--selftest` 用法；
  - 命令行参数表补齐 `--bitrate`、滤镜参数、`--selftest`；说明格式非法/滤镜校验错误的退出码；
  - 已知限制：「临时文件全 ASCII 路径」改为准确表述（或实现 ASCII 安全临时目录后保留）；
  - 更新界面截图（第 3 步布局变化；阶段 5 KX-9 界面重排后统一重拍为单套 KX-9 截图）。
- CHANGELOG 新增「未发布」变更条目（修复/新增/变更/测试）；合并原 1.0.0 下重复的「修复」小节（可选整理）。
- 兼容性注意：
  - 旧 `--url` 一次性模式文件名后缀规则将统一为 `_前...` → `_0s-15s` 风格（CHANGELOG 注明）；
  - 旧 `Run()` 内部类 `ExtractionRequest/Result` 移除，改由共享下载/导出组件实现，CLI 参数保持兼容（`--no-section` 保持）；
  - 原有自检模式 `--dumpui`/`--uiauto`/`--themetest` 参数格式保持兼容，仅修复退出码并追加新指标。

---

## 6. 验证矩阵

| 阶段 | 本地必跑 | CI |
|---|---|---|
| 0 拆分 | build、`--dumpui`、`--themetest`、本地 `--uiauto` | 同现有 |
| 1 正确性 | `--selftest`、`--dumpui`、`--themetest`、取消/视频隔离/URL 手测 | 加 `--selftest`、`--dumpui`（阶段 5 前仍跑双主题基线，阶段 5 起改为 KX-9 单主题） |
| 2 播放器/波形 | `--uiauto` 扩展指标、MCI/WaveOut 手测、快捷键手测 | 纯逻辑 selftest（2.1/状态机）；UI 自检 |
| 3 格式/滤镜 | `--selftest --media`、CLI 参数手测、GUI 布局手测 | 非 PR 跑媒体自检 |
| 4 收尾 | 全量 + README 步骤复跑 | 全部门禁 |
| 5 界面重排（第 8 节） | build、`--dumpui`（按主题方案）、`--themetest`、`--uiauto`、截图人工对照概念稿 | 同现有门禁 + 截图对比 |

每次提交前额外检查：
- 不误用 C# 6+ 语法（`csc.exe` 编译通过即验证）；
- 不破坏 PowerShell 5.1 编码约定（`build.ps1` 纯 ASCII）；
- 不新增第三方依赖；网络隔离下 `--selftest` 可用；
- 打包体积是否显著变化（opus/flac 等内置 ffmpeg 已包含，预计无变化）。

---

## 7. 风险与待确认默认值

| 项 | 计划默认值 | 备注 |
|---|---|---|
| 源码拆分粒度 | 见 3.1，约 18 个 `.cs` | 若希望更粗/更细可调整 |
| 隐藏手势窗口 | 1.5 秒内连续三次 ↓，忽略自动重复 | 可改 2 秒 |
| 选区最小长度 | `>= 0.05s` 有效（统一修 `<=` 分支） | 与现有文案「不短于 0.05」一致 |
| 格式集合 | mp3 / m4a / wav / flac / opus | 内置 ffmpeg 已确认支持全部编码器 |
| mp3 码率 | 128 / 192 / 320，默认 192 | |
| loudnorm | 单遍，-16 LUFS / TP -1.5 / LRA 11，输出 48 kHz | 双遍分析留后续 |
| 低切 | 80 Hz 可选 | |
| 淡入淡出 | 0~30 秒，不超过选区时长 | 超出报错而非静默截断 |
| `--url` 默认文件名 | 与 GUI 统一为 `_0s-15s` 风格 | 旧 `_前15秒` 不再使用，CHANGELOG 注明 |
| 媒体自检运行范围 | 本地随时可用；CI 非 PR 运行 | 遵守现有 PR `-NoRun` 策略 |
| 设置持久化 / 批量 / 多片段 | 本迭代不做 | 后续单独规划 |
| 视觉方向 | 已确认：KX-9 野战走纸记录仪 v5（第 8 节） | 作为产品 UI 目标稿；v5 按反馈放大中列走纸/波形区域（三列 320 / 780 / 292） |
| PBR 质感实现路线 | 已确认 C 混合：静态离线烘焙位图 + GDI+ 动态绘制 | 见 8.4 |
| CC0 外部贴图 | 已确认接受（仅离线烘焙使用，记录出处） | 不增加运行时依赖 |
| 产品 UI 改动范围 | 已确认按概念稿重排主窗体 | 同步更新 `--dumpui` 断言与 README 截图 |
| 主题策略 | 已确认方案 A：KX-9 单主题（不跟随系统浅/深色） | `--themetest` 改为校验对比度/可读性/资源完整性；README 单套截图 |
| `04 MONITOR` 控件 | 已确认：映射真实功能，不可映射的做静态装饰 | 见 8.5 映射表 |
| 实施启动 | 已确认：当前只保留计划文档，暂不实施 | 实施另行通知 |

> 实施顺序建议：0 → 1 → 2 → 3 → 4 → 5（阶段 5「KX-9 界面重排」见 8.5，放在阶段 2/3 功能形态稳定之后）；`--selftest` 基础用例随阶段 1 同步落地（先能验证再改后续），其余用例随阶段 2/3 增补，CI 在 `--dumpui` 退出码修好后立即强化。

---

## 8. 视觉方向与 PBR 材质（已确认，暂不实施）

> 本节为 UI 重绘/换肤的前置概念验证，不改变第 1–7 节的功能范围与单 exe / 零第三方库约束。

### 8.1 PBR 调研结论

- 理论来源：Burley《Physically Based Shading at Disney》(2012)、LearnOpenGL PBR Theory、Khronos glTF 2.0 metallic-roughness、Google Filament Materials Guide、Karis (2013) split-sum 环境 BRDF；公式文本已提取备查（`%TEMP%\disney_pbs_notes_v3.txt`、`filament_materials.txt`）。
- 采用的物理基础（概念烘焙引擎 `docs/plans/concepts/pbr-engine.js` v2 已实现）：
  - 能量守恒 BRDF：`f = kd·c/π + D·G·F / (4(N·V)(N·L))`；
  - GGX/Trowbridge-Reitz 法线分布 `D`（`α = roughness²`），Smith-Schlick 几何项 `G`，Schlick 菲涅尔 `F = F0 + (1−F0)(1−V·H)^5`；
  - 金属度工作流：`F0 = mix(0.04, baseColor, metallic)`；金属无漫反射；diffuse 用 Burley 视角修正；
  - 漆面/塑料清漆叠层 clearcoat（固定 F0=0.04 + 独立粗糙度，带能量衰减）；
  - 环境镜面用预过滤辐亮度 + Karis split-sum 近似（`envBRDF`），并按粗糙度衰减棚灯高光；
  - ACES filmic 色调映射 → sRGB 输出；透视视角向量（相机 `camZ=1450`）让边缘高光随位置变化。
- 关键结论：真实感来自「正确的 BRDF/能量守恒 + 粗糙度驱动的宽窄高光 + 清漆双层 + 正确贴图尺度」，而不是大面积叠噪点。旧概念稿显得假、脏、颗粒大的根因是 CSS 滤镜噪点 + 无能量守恒 + 高光尺度错误；v2 烘焙器逐项修复后，漆面、卡其搪瓷、拉丝铝框、塑料键、胶木、钢网、走纸已能读清各自材质。

### 8.2 开源与素材参考

- 代码/公式参考（只借鉴，不作为运行时依赖）：LearnOpenGL PBR 章节、Khronos glTF-Sample-Viewer 与 spec、Google Filament、three.js `MeshPhysicalMaterial`（clearcoat）、Poly Haven / ambientCG 贴图命名（Diffuse / nor_gl / Rough / arm）。
- 贴图素材：Poly Haven 与 ambientCG 均为 CC0，可用于**离线**烘焙概念图或预渲染位图；若进入 exe，需评估压缩后体积（1k 贴图每套约 1–3 MB）并保留出处说明（非必须但推荐）。

### 8.3 选定概念：KX-9 野战走纸记录仪（v5，`retro-2b`）

- 交付物：`docs/plans/concepts/retro-2b-kx9-field-radio.html`（依赖同目录 `pbr-engine.js`、`kx9-bake.js`、`kx9-ui.js`）、`retro-2b-kx9-field-radio.png`（1600×1000）、`retro-2b-kx9-field-radio-detail.png`（2×2 细节放大：Patch / LINE OUT + Output Trim + CH 1 通道条、喇叭罩、传输排与导出行、Monitor Level 旋钮与 Phones / Power 拨杆）。上一版 `retro-2-chart-recorder-pbr.*` 保留作备份，不覆盖。
- 版本记录：
  - v4（2026-12-19）：按反馈移除 `03 PATCH` 的锈红三芯连接器与粗黑线缆（原元素显得突兀，且线缆遮挡铭牌与底栏），改为 `LINE OUT` 读数窗 + `OUTPUT TRIM` 胶木旋钮 + 通道条。
  - **v5（2026-12-19）**：按反馈**放大中列走纸/波形区域**——三列面板由 372 / 648 / 372 调整为 **320 / 780 / 292**（中列占面板总宽 46.6% → 56.0%，走纸由 584×432 放大到 **712×432**，网格 12×12、波形采样 336 → 420 点）；中心传输排/导出排加宽至 732px（时间窗 236px、格式键 92px、TRIM 摘要右对齐到格式键右缘 956px、SCRUB 旋钮靠右）；左列内容宽 264px（Output Trim 旋钮 88px、铭牌 264px），右列内容宽 248px（双 VU 119×89、喇叭罩 224px、Monitor Level 旋钮 128px 且下移 10px 为刻度留白）；重拍主图与细节图。
- 整体：原创「太空歌剧风复古军用设备」，仅取气质，不使用任何既有 IP 的商标、徽标或素材；灰绿旧军漆机壳 + 卡其搪瓷内面板 + 拉丝铝框 + 深棕胶木 + 橄榄绿竖排 `DATA` 布标（左缘）。
- 布局（1600×1000 视口，机壳 1512×928 @(44,36)，三列面板 320 / 780 / 292，y 96..924）：
  - 左列（x 84..404，内容 264px）：`01 SOURCE`（文件名/时长/READY 显示窗 + `OPEN FILE` / `FROM URL`）、`02 SHAPING`（Fade In/Out、Peak Normalize、Loudnorm 拨杆）、`03 PATCH`（`LINE OUT` 读数窗：`BALANCED · 600 Ω`、`CH 1 · +4 dBu`、`48 kHz · 24-bit` + 琥珀电平条；`OUTPUT TRIM` 胶木旋钮 + 刻度 `−12 … 0 … +12 dB`；`CH 1` 通道条、`GND LIFT` 拨杆、`SIGNAL` 灯、`PIN 2 HOT · PIN 3 COLD` 注记）、264px 全宽铭牌。
  - 中列（x 424..1204，内容 732px）：`WAVEFORM / CHART` 页签 + 走纸带 712×432（打孔边、网格、墨线波形 + RMS 带、橙色 `TRIM 00:00–00:15` 括号、红色播放头 `00:12.4`）；下接传输排（REW / PLAY / STOP / FWD、236px 琥珀时间窗、右侧 80px SCRUB 小旋钮）与导出行（WAV / MP3 / FLAC / OPUS / M4A 分段键 92px、`LOUDNORM −16 LUFS · 48 kHz`、`TRIM 00:00–00:15`、大红 `EXPORT` 键）。
  - 右列（x 1228..1520，内容 248px）：`04 MONITOR`（双 VU 表 119×89、224px 细孔喇叭罩 + 漆圈、Monitor Level 胶木旋钮 128px + 刻度盘、Phones / Power 拨杆与指示灯、铭牌）。
  - 机壳顶栏 `KX-9 / FIELD CHART RECORDER`，底栏 `FIELD REPAIRABLE · SIGNAL SECTION 48 kHz / 24-bit` 与 `WEATHERPROOF CASE · DO NOT EXPOSE TO SALT SPRAY`，四角螺丝、面板拉丝铝框与接触阴影。
- 材质清单（`pbr-engine.js` 导出）：概念 v5 使用 `paintSurface`（军漆：微凹凸 + 簇状边缘掉漆露底漆/铝 + 积灰）、`framedPanel`（卡其搪瓷 + 拉丝铝框）、`plasticButton`（清晰 clearcoat 塑料键）、`bakeliteKnob`（三处：Output Trim / Scrub / Monitor Level，深棕胶木细条纹 + 清漆高光）、`speakerGrille`（漆圈 + 六角穿孔钢网）、`paperSheet`（哑光走纸 + 轻微翘曲）、`steelScrew`；引擎另保留 `panelConnector`（锈红滚花连接器）作为备用导出，v5 不参与渲染。
- 产品落地取舍：概念稿为纯静态 HTML + 离线烘焙；若进入 WinForms，所有外观都可退化为位图贴图 + GDI+ 自绘（不依赖 WebGL/GPU），所有文字标签仍由 GDI+ 绘制，保证清晰、可缩放与可本地化。

### 8.4 已确认决策（2026-12-19）

| 编号 | 事项 | 结论 | 落地要点 |
|---|---|---|---|
| V1 | 产品内 PBR 质感实现路线 | **C 混合**：静态离线烘焙位图 + GDI+ 动态绘制 | 面板/机壳/键帽/旋钮/喇叭罩/铭牌进 exe 资源；灯、时间、波形、按键按下态、VU 指针用 GDI+ 实时绘制 |
| V2 | CC0 外部贴图 | **接受**，仅离线烘焙使用 | 可在程序化基础上叠加 Poly Haven / ambientCG 扫描纹理；记录来源与 CC0 许可；不增加运行时依赖 |
| V3 | KX-9 概念稿 | **通过，作为产品 UI 目标稿**；v4 移除连接器与线缆，v5 放大中列走纸/波形区 | 以 `retro-2b-kx9-field-radio.*` v5 为准；后续细节调整在同一文件迭代 |
| V4 | 产品 UI 改动范围 | **按概念稿重排主窗体** | 同步更新 `--dumpui`、`--uiauto`、`--themetest` 与 README 截图 |
| V5 | 主题策略 | **方案 A：KX-9 单主题** | 固定暗调军机风，不再跟随系统浅/深色；`--themetest` 改为校验对比度/可读性/资源完整性；README 只保留一套截图 |
| V6 | `04 MONITOR` 旋钮/拨杆 | **映射真实功能，不可映射的做静态装饰** | 双 VU 指针由波形包络/播放电平驱动；Monitor Level 映射试听音量（若保留音量控制）；Phones/Power 能映射真实状态的才做成控件，否则静态；喇叭罩/铭牌静态 |

### 8.5 落地实施要点（阶段 5：KX-9 界面重排，放在阶段 2/3 功能形态稳定后）

- **资源流水线**：离线烘焙（概念稿脚本或离屏工具）导出静态 PNG → `assets/ui/` → 按现有方式内嵌进单 exe（预计 +0.5–2 MB）；提供 1x 与 2x 两套（或高分辨率源），按 DPI 缩放取图；`assets/ui/README.md` 记录生成脚本、分辨率、CC0 素材来源与许可。
- **布局映射与功能对应**（原则：可交互元素必须对应真实功能，纯装饰元素保持静态、不放假状态）：

| 概念区域 | 映射到 WinForms | 说明 |
|---|---|---|
| 机壳 / 三列面板 / 铭牌 / DATA 布标 / 螺丝 | 主窗体背景与分组面板（内嵌位图） | 背景静态图；窗口缩放时按锚定/重排策略处理，最小尺寸下不裁切关键控件 |
| `01 SOURCE` 显示窗 + `OPEN FILE` / `FROM URL` | 步骤 1 文件信息与打开/URL 按钮 | 显示窗展示文件名、格式/采样率/时长、就绪/下载状态；两个键帽按钮映射原打开与 URL 操作 |
| `02 SHAPING` 三拨杆 | 滤镜区（阶段 3 扩展为淡入/淡出秒数、增益、低切、响度、峰值归一化） | 概念稿只放了 3 个代表拨杆；落地需容纳全部滤镜参数（拨杆/微调数字框/小读数窗），阶段 3 前定稿 |
| 走纸带（`WAVEFORM / CHART` 页签） | `WaveformView` 重绘 | 纸色底 + 网格 + 墨线包络 + RMS 带 + 橙色选区括号（=TRIM）+ 红色播放头 + 刻度；保留阶段 2 的点击/拖动框选、拖柄、整体平移、快捷键与缩放 |
| 传输排（REW / PLAY / STOP / FWD、时间窗、SCRUB） | 播放控制与定位 | PLAY 红键在 播放/暂停/继续 间切换图标与标签；时间窗显示 `当前 / 总时长`；SCRUB 旋钮对应拖动定位（或选区微调） |
| 导出行（格式分段键、LOUDNORM 灯、TRIM 摘要、EXPORT） | 步骤 3 导出区 | 分段键映射格式选择；码率/文件名/导出路径等辅助控件以同风格行或弹出条补足（概念稿未画全）；EXPORT 大红键映射导出按钮 |
| `04 MONITOR`（双 VU、喇叭罩、Monitor Level、Phones/Power 灯、铭牌） | 监听/状态区 | 双 VU 指针由波形包络或播放电平驱动（GDI+ 动态）；Monitor Level 旋钮映射试听音量（若保留音量控制）；Phones/Power 拨杆与灯对应可映射的真实状态，不可映射的做静态装饰；喇叭罩与铭牌静态 |

- **主题策略：KX-9 单主题（方案 A，已确认）**：固定为当前暗调军机风，不再跟随系统浅/深色切换。现有 `Theme` 双主题改为单一 KX-9 调色板/资源集；`--dumpui` 只跑一套主题；`--themetest` 改为校验对比度、可读性与资源完整性（原「浅色/深色」输出项相应调整）；README 只保留一套新截图。
- **自检与文档**：`--dumpui` 更新为新布局边界断言（无重叠/无越界/最小尺寸可用）；`--uiauto` 适配新控件定位并回归播放、选区、导出链路；`--themetest` 按单主题调整；README 截图与功能说明重拍（单套）；CHANGELOG 记录 UI 重排与资源变化；确认产物仍为单 exe、无新增运行时依赖、C# 5 语法不变。

### 8.6 状态

- V1–V6 均已确认（见 8.4、§7）；当前**只保留计划文档，暂不实施**，实施启动时间另行通知。
- 计划阶段编号补充：原阶段 0–4 不变；新增**阶段 5：KX-9 界面重排**（见 8.5、第 6 节验证矩阵），排在阶段 2/3 功能形态稳定之后。
