# 获取旁挂组件：yt-dlp.exe 与精简 LGPL ffmpeg.exe
# 用法: powershell -ExecutionPolicy Bypass -File tools\fetch-tools.ps1 [-Force] [-NoRun]
#
# 说明：这两个二进制不纳入版本库（合计约 23 MB），构建前用本脚本获取。
#
# 安全约定：
#   · 下载地址**固定到具体版本 / 固定 Release asset**（不再用 latest），保证可复现；
#   · 下载后与解压后都**校验 SHA-256**，不匹配立即中止。
#     上游若发布了新版本，这里会失败并提示更新 —— 这是刻意的「fail closed」，
#     避免悄悄换成一个未经审阅的二进制。
#   · -NoRun 只下载与校验、不执行这些二进制（CI 上处理不可信 PR 时使用）。
param(
    [switch]$Force,
    [switch]$NoRun
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$tools = Split-Path -Parent $MyInvocation.MyCommand.Definition
$ytdlp = Join-Path $tools 'yt-dlp.exe'
$ffmpeg = Join-Path $tools 'ffmpeg.exe'

# ---- 固定版本与校验值（升级时同步改这四处，并重新跑一次本脚本核对） ----
$YtDlpVersion = '2026.08.19'
$YtDlpSha256 = '66674953FE251B89F4D08C5F0E35E0728679BD67AB3D7D05C0562AF101DD3E7A'
$FfmpegTag = 'tools/ffmpeg-minimal-7.1-r2'
$FfmpegSha256 = 'DF5F625D8C0DC017C4FB9A0475F10FAD48AC8B59BF8F7748AD0A5F3CCE1171C6'

$YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/download/$YtDlpVersion/yt-dlp.exe"
$FfmpegUrl = "https://github.com/StarAsh042/media-audio-extractor/releases/download/$FfmpegTag/ffmpeg.exe"

function Get-Sha256([string]$path) {
    return (Get-FileHash -Path $path -Algorithm SHA256).Hash.ToUpperInvariant()
}

function Assert-Hash([string]$path, [string]$expect, [string]$what) {
    $actual = Get-Sha256 $path
    if ($actual -ne $expect.ToUpperInvariant()) {
        # 注意：-f 的优先级高于 +，必须给整个拼接加括号，否则占位符不会被替换
        $msg = ("{0} 校验失败`n  期望: {1}`n  实际: {2}`n" +
                "请确认下载源是否被篡改；若是上游发布了新版本，请更新本脚本里固定的版本号与校验值。") `
               -f $what, $expect, $actual
        throw $msg
    }
    Write-Host ("[校验] {0} SHA-256 匹配" -f $what) -ForegroundColor Green
}

function Test-Ready([string]$path, [int]$minMB) {
    if (-not (Test-Path $path)) { return $false }
    return ((Get-Item $path).Length / 1MB) -ge $minMB
}

Write-Host '== 获取内置组件 ==' -ForegroundColor Cyan

# ---------- yt-dlp ----------
if ((Test-Ready $ytdlp 5) -and -not $Force) {
    Assert-Hash $ytdlp $YtDlpSha256 'yt-dlp.exe（已存在）'
    Write-Host ("[跳过] yt-dlp.exe 已存在且校验通过 ({0:N1} MB)" -f ((Get-Item $ytdlp).Length / 1MB)) -ForegroundColor DarkGray
} else {
    Write-Host ("[下载] yt-dlp.exe {0} ..." -f $YtDlpVersion) -ForegroundColor Yellow
    Invoke-WebRequest -Uri $YtDlpUrl -OutFile "$ytdlp.download" -UseBasicParsing -TimeoutSec 600
    Assert-Hash "$ytdlp.download" $YtDlpSha256 'yt-dlp.exe'
    Move-Item "$ytdlp.download" $ytdlp -Force
    Write-Host ("[完成] yt-dlp.exe ({0:N1} MB)" -f ((Get-Item $ytdlp).Length / 1MB)) -ForegroundColor Green
}

# ---------- ffmpeg（精简 LGPL 静态构建，固定 Release asset） ----------
if ((Test-Ready $ffmpeg 4) -and -not $Force) {
    Assert-Hash $ffmpeg $FfmpegSha256 'ffmpeg.exe（已存在）'
    Write-Host ("[跳过] ffmpeg.exe 已存在且校验通过 ({0:N1} MB)" -f ((Get-Item $ffmpeg).Length / 1MB)) -ForegroundColor DarkGray
} else {
    Write-Host ("[下载] ffmpeg {0} 精简 LGPL 构建（约 6 MB）..." -f $FfmpegTag) -ForegroundColor Yellow
    Invoke-WebRequest -Uri $FfmpegUrl -OutFile "$ffmpeg.download" -UseBasicParsing -TimeoutSec 600
    Assert-Hash "$ffmpeg.download" $FfmpegSha256 'ffmpeg.exe'
    Move-Item "$ffmpeg.download" $ffmpeg -Force
    Write-Host ("[完成] ffmpeg.exe ({0:N1} MB)" -f ((Get-Item $ffmpeg).Length / 1MB)) -ForegroundColor Green
}

# ---------- 自检 ----------
if ($NoRun) {
    Write-Host '[跳过] -NoRun：已按要求不执行这些二进制' -ForegroundColor DarkGray
} else {
    & $ytdlp --version | ForEach-Object { Write-Host "yt-dlp 版本: $_" }
    & $ffmpeg -hide_banner -version | Select-Object -First 1 | ForEach-Object { Write-Host "ffmpeg: $_" }
}
Write-Host '组件就绪，可以运行 build.ps1 了。' -ForegroundColor Cyan
