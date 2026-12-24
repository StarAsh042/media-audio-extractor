# Build script: compile a thin GUI exe with the .NET Framework csc.exe.
# yt-dlp.exe and ffmpeg.exe are shipped side-by-side in dist\tools\ (not embedded),
# so application releases only change the small exe while sharing the tools cache.
# Usage: powershell -ExecutionPolicy Bypass -File build.ps1
#
# NOTE: keep this file ASCII-only. Windows PowerShell 5.1 reads BOM-less .ps1
# files as ANSI and would corrupt non-ASCII literals; csc.exe also mangles
# non-ASCII command line arguments. The exe is therefore built with an ASCII
# name and can be renamed afterwards (e.g. to a Chinese display name).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
$srcDir = Join-Path $root 'src'
$srcs = @(Get-ChildItem -Path $srcDir -Recurse -Filter '*.cs' | Sort-Object FullName | ForEach-Object { $_.FullName })
$asm  = Join-Path $root 'assets\app.manifest'
$ico  = Join-Path $root 'assets\icon.ico'
$yt   = Join-Path $root 'tools\yt-dlp.exe'
$ff   = Join-Path $root 'tools\ffmpeg.exe'
$out  = Join-Path $root 'dist\MediaAudioExtractor.exe'
$outTools = Join-Path $root 'dist\tools'
$uiDir = Join-Path $root 'assets\ui'
$uiRes = @()
if (Test-Path $uiDir) {
    $uiRes = @(Get-ChildItem -Path $uiDir -Filter '*.png' | Sort-Object Name | ForEach-Object {
        "/resource:$($_.FullName),ui/$($_.Name)"
    })
}

if ($srcs.Count -eq 0) { throw "no .cs source files under: $srcDir" }
foreach ($f in @($asm, $ico)) {
    if (-not (Test-Path $f)) { throw "missing file: $f" }
}

# Fetch pinned tools automatically when missing (binaries are not committed)
if (-not (Test-Path $yt) -or -not (Test-Path $ff)) {
    Write-Host 'tools\yt-dlp.exe / tools\ffmpeg.exe missing, fetching...' -ForegroundColor Yellow
    & (Join-Path $root 'tools\fetch-tools.ps1')
}
foreach ($f in @($yt, $ff)) {
    if (-not (Test-Path $f)) { throw "missing tool: $f (run tools\fetch-tools.ps1)" }
}

# Keep tools/fetch-tools.ps1 and src/Core/ToolManifest.cs as one contract:
# fail the build if either pinned version or SHA-256 drifts.
$fetchSrc = Get-Content -Path (Join-Path $root 'tools\fetch-tools.ps1') -Raw
$manifestSrc = Get-Content -Path (Join-Path $root 'src\Core\ToolManifest.cs') -Raw
$pairs = @(
    @('YtDlpVersion', '\$YtDlpVersion\s*=\s*''([^'']+)''', 'YtDlpVersion'),
    @('YtDlpSha256', '\$YtDlpSha256\s*=\s*''([^'']+)''', 'YtDlpSha256'),
    @('FfmpegVersion', '\$FfmpegTag\s*=\s*''([^'']+)''', 'FfmpegVersion'),
    @('FfmpegSha256', '\$FfmpegSha256\s*=\s*''([^'']+)''', 'FfmpegSha256')
)
foreach ($p in $pairs) {
    $m1 = [regex]::Match($fetchSrc, $p[1])
    $m2 = [regex]::Match($manifestSrc, 'const\s+string\s+' + $p[2] + '\s*=\s*"([^"]+)"')
    if (-not $m1.Success) { throw "missing pinned value in tools/fetch-tools.ps1: $($p[0])" }
    if (-not $m2.Success) { throw "missing pinned value in src/Core/ToolManifest.cs: $($p[2])" }
    if ($m1.Groups[1].Value -ne $m2.Groups[1].Value) {
        throw "tool manifest mismatch for $($p[0]): fetch-tools=$($m1.Groups[1].Value) vs ToolManifest=$($m2.Groups[1].Value)"
    }
}
foreach ($pair in @(@($yt, $manifestSrc, 'YtDlpSha256'), @($ff, $manifestSrc, 'FfmpegSha256'))) {
    $m = [regex]::Match($pair[1], 'const\s+string\s+' + $pair[2] + '\s*=\s*"([^"]+)"')
    $actual = (Get-FileHash -Path $pair[0] -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $m.Groups[1].Value.ToUpperInvariant()) {
        throw "tool hash mismatch for $($pair[0]): expected $($m.Groups[1].Value), actual $actual"
    }
}
New-Item -ItemType Directory -Force -Path (Split-Path $out), $outTools | Out-Null

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe' }

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    "/win32manifest:$asm",
    "/win32icon:$ico",
    '/reference:System.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    "/out:$out"
) + $uiRes + $srcs

Write-Host 'Compiling thin exe (tools are shipped side-by-side)...' -ForegroundColor Cyan
$sw = [Diagnostics.Stopwatch]::StartNew()
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
$sw.Stop()

Copy-Item -Path $yt -Destination (Join-Path $outTools 'yt-dlp.exe') -Force
Copy-Item -Path $ff -Destination (Join-Path $outTools 'ffmpeg.exe') -Force

$fi = Get-Item $out
$ver = $fi.VersionInfo.FileVersion
Write-Host ("OK: {0}  v{1}  ({2:N2} MB, {3:N1}s)" -f $fi.FullName, $ver, ($fi.Length / 1MB), $sw.Elapsed.TotalSeconds) -ForegroundColor Green
$toolsMB = ((Get-Item (Join-Path $outTools 'ffmpeg.exe')).Length + (Get-Item (Join-Path $outTools 'yt-dlp.exe')).Length) / 1MB
Write-Host ("OK: {0}  (yt-dlp + ffmpeg, {1:N1} MB)" -f $outTools, $toolsMB) -ForegroundColor Green
Write-Host 'Keep dist\MediaAudioExtractor.exe and dist\tools\ together, or set MEDIA_AUDIO_EXTRACTOR_TOOLS_DIR.' -ForegroundColor DarkGray
