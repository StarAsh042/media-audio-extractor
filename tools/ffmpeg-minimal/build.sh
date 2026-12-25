#!/usr/bin/env bash
# Reproducible minimal FFmpeg (LGPL) build for Media Audio Extractor.
# Run inside MSYS2 UCRT64 shell:  ./tools/ffmpeg-minimal/build.sh <output-dir>
# Produces <output-dir>/ffmpeg.exe, <output-dir>/LICENSE.FFmpeg.txt and
# <output-dir>/buildconf.txt, then fails closed if the license or feature
# gate is not satisfied. No GPL-only components are enabled.
set -euo pipefail

FFMPEG_VERSION=7.1
FFMPEG_SHA256=40973d44970dbc83ef302b0609f2e74982be2d85916dd2ee7472d30678a7abe6
OUT_DIR="${1:?usage: build.sh <output-dir>}"
HERE="$(cd "$(dirname "$0")" && pwd)"
WORK="$(cygpath -u "${RUNNER_TEMP:-/tmp}")/mae-ffmpeg-minimal"

mkdir -p "$WORK" "$OUT_DIR"
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
cd "$WORK"

TAR="ffmpeg-${FFMPEG_VERSION}.tar.xz"
if [ ! -f "$TAR" ]; then
    curl -fsSL --retry 3 -o "$TAR" "https://ffmpeg.org/releases/$TAR"
fi
echo "$FFMPEG_SHA256  $TAR" | sha256sum -c -

rm -rf "ffmpeg-${FFMPEG_VERSION}"
tar -xf "$TAR"
cd "ffmpeg-${FFMPEG_VERSION}"

# MSYS2 ships both libmp3lame.a and libmp3lame.dll.a (same for opus).
# Put ONLY the static .a archives in a dedicated -L directory searched first,
# so -lmp3lame/-lopus/-lwinpthread resolve to static code instead of DLL imports.
LIB_DIR="$WORK/staticlibs"
mkdir -p "$LIB_DIR"
cp /ucrt64/lib/libmp3lame.a /ucrt64/lib/libmpg123.a /ucrt64/lib/libopus.a /ucrt64/lib/libwinpthread.a "$LIB_DIR/"

# --disable-everything removes all codecs/filters/demuxers/muxers/parsers/
# bsfs/protocols, then we whitelist exactly what the application and yt-dlp
# need. Internal auto-inserted filters (aresample/aformat/abuffer/...) must
# be listed explicitly or -af chains and -ar 48000 fail at runtime.
./configure \
    --prefix="$WORK/install" \
    --enable-static --disable-shared \
    --enable-ffmpeg --disable-ffplay --disable-ffprobe \
    --disable-autodetect \
    --disable-doc --disable-hwaccels --disable-devices \
    --disable-indevs --disable-outdevs --disable-debug \
    --disable-everything \
    --enable-libmp3lame --enable-libopus \
    --enable-encoder=aac,flac,libmp3lame,libopus,pcm_s16le \
    --enable-decoder=aac,ac3,eac3,alac,ape,dts,flac,mp2,mp3,opus,pcm_s16le,pcm_s24le,pcm_s32le,pcm_f32le,vorbis,wavpack,wmav2,wmalossless \
    --enable-demuxer=aac,ape,asf,avi,concat,dash,flac,flv,hls,image2,matroska,mov,mp3,mpegts,nut,ogg,wav,wv,s16le,webm \
    --enable-muxer=ipod,mp3,ogg,wav,flac,matroska,mpegts,s16le,null \
    --enable-filter=highpass,volume,loudnorm,afade,aresample,aformat,abuffer,abuffersink,anull,asetpts \
    --enable-protocol=file,pipe,http,https,tls,data,subfile \
    --enable-parser=aac,ac3,eac3,dts,flac,h264,hevc,mp3,opus,vp9,av1 \
    --enable-bsf=aac_adtstoasc,h264_mp4toannexb,hevc_mp4toannexb,extract_extradata \
    --pkg-config-flags=--static \
    --extra-ldflags="-L$LIB_DIR -static-libgcc -Wl,--as-needed" \
    --extra-libs='-lmpg123 -lshlwapi -Wl,-Bstatic -lwinpthread -Wl,-Bdynamic' || {
    echo "configure failed; errors from ffbuild/config.log:" >&2
    grep -n -i -E 'error:|failed|undefined reference|cannot find|not found' ffbuild/config.log | tail -40 >&2
    tail -20 ffbuild/config.log >&2
    exit 1
}

make -j"$(nproc)"

cp ffmpeg.exe "$OUT_DIR/ffmpeg.exe"
./ffmpeg.exe -hide_banner -version > "$OUT_DIR/buildconf.txt"
./ffmpeg.exe -hide_banner -L > "$OUT_DIR/LICENSE.FFmpeg.txt"
./ffmpeg.exe -hide_banner -buildconf >> "$OUT_DIR/buildconf.txt"

# Gate 1: LGPL only (no --enable-gpl / --enable-version3 / GPL v3 header).
# FFmpeg's LGPL 2.1 -L text wraps "GNU Lesser General Public\nLicense", so
# normalize whitespace before matching the license name.
head -n 12 "$OUT_DIR/LICENSE.FFmpeg.txt" | tr -d '\r' | tr '\n' ' ' | tr -s ' ' > "$WORK/license-head.txt"
grep -q "GNU Lesser General Public License" "$WORK/license-head.txt" || { echo "LGPL header missing"; exit 1; }
if grep -qE "either version 3 of the License|GNU General Public License|--enable-gpl|--enable-version3" "$WORK/license-head.txt" "$OUT_DIR/buildconf.txt"; then
    echo "GPL option detected in minimal build" >&2
    exit 1
fi

# Gate 2: all encoders and filters used by FfmpegArgs.cs must be present.
./ffmpeg.exe -hide_banner -encoders > "$WORK/encoders.txt"
./ffmpeg.exe -hide_banner -filters > "$WORK/filters.txt"
for e in aac flac libmp3lame libopus pcm_s16le; do
    grep -q " $e " "$WORK/encoders.txt" || { echo "missing encoder: $e" >&2; exit 1; }
done
for f in highpass volume loudnorm afade aresample aformat; do
    grep -q " $f " "$WORK/filters.txt" || { echo "missing filter: $f" >&2; exit 1; }
done

# Gate 3: standalone exe, no MinGW runtime DLL dependencies.
objdump -p "$OUT_DIR/ffmpeg.exe" | grep "DLL Name:" > "$WORK/dlls.txt"
if grep -qiE "lib(winpthread|gcc|ssp|mp3lame|opus|z|iconv)" "$WORK/dlls.txt"; then
    echo "unexpected runtime DLL dependency in minimal ffmpeg:" >&2
    cat "$WORK/dlls.txt" >&2
    exit 1
fi

echo "minimal ffmpeg gate passed:"
ls -l "$OUT_DIR/ffmpeg.exe"
sha256sum "$OUT_DIR/ffmpeg.exe"
head -n 5 "$OUT_DIR/LICENSE.FFmpeg.txt"
