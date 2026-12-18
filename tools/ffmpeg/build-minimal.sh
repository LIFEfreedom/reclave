#!/usr/bin/env bash
# Минимальный FFmpeg для роликов Bink (win-x64, linux-x64, osx-arm64, LGPL 2.1+).
#
# Собирает ffmpeg, который умеет ровно то, что просит Reclave.Media.BinkDecoder:
# читает .bik из файла, декодирует видео Bink 1 и звук Bink (DCT и RDFT), переводит кадры
# в RGBA, пересчитывает частоту и число каналов звука и пишет сырые кадры и PCM в pipe.
# Никаких --enable-gpl / --enable-version3 / --enable-nonfree и никаких внешних библиотек
# (--disable-autodetect), поэтому сборка остаётся под LGPL 2.1 или новее.
#
# Для win-x64 и linux-x64 нужна Ubuntu (локально в Docker или в CI) с пакетами
#   gcc nasm make xz-utils curl ca-certificates, для win-x64 ещё mingw-w64
# (gcc — компилятор хоста: configure собирает им свои вспомогательные программы).
# Для osx-arm64 нужны Mac с Apple Silicon и инструменты командной строки Xcode.
#   bash tools/ffmpeg/build-minimal.sh <каталог результата> [win-x64|linux-x64|osx-arm64]
# FFMPEG_TARBALL=<путь> берёт уже скачанный архив исходников вместо загрузки.
# linux-x64 собирайте на Ubuntu 22.04: программа требует glibc не старше той, с которой собрана.
#
# В каталоге результата: ffmpeg.exe или ffmpeg, ffmpeg-LICENSE.txt (текст LGPL 2.1),
# ffmpeg-README.txt (версия, хэш и строка configure) и архив исходников, который по LGPL
# раздаётся вместе с бинарником.
set -euo pipefail

VERSION=9.1
# Архив проверен по подписи ключа выпусков FFmpeg FCF9 86EA 15E6 E293 A564 4F10 B432 2F04 D676 58D8.
SHA256=1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433
TARBALL_NAME="ffmpeg-$VERSION.tar.xz"
URL="https://ffmpeg.org/releases/$TARBALL_NAME"

OUT="${1:?Укажите каталог результата}"
TARGET="${2:-win-x64}"
case "$TARGET" in
  win-x64)
    EXE=ffmpeg.exe
    COMPILER=x86_64-w64-mingw32-gcc
    TARGET_FLAGS=(
      --target-os=mingw32 --arch=x86_64 --enable-cross-compile --cross-prefix=x86_64-w64-mingw32-
      --extra-ldflags=-static
    )
    ;;
  linux-x64)
    EXE=ffmpeg
    COMPILER=gcc
    TARGET_FLAGS=(--target-os=linux --arch=x86_64)
    ;;
  osx-arm64)
    EXE=ffmpeg
    COMPILER=clang
    TARGET_FLAGS=(
      --target-os=darwin --arch=aarch64 --cc=clang
      --extra-cflags=-mmacosx-version-min=15.0 --extra-ldflags=-mmacosx-version-min=15.0
    )
    ;;
  *)
    echo "Неизвестная цель '$TARGET': win-x64, linux-x64 или osx-arm64" >&2
    exit 1
    ;;
esac
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

TARBALL="$WORK/$TARBALL_NAME"
if [[ -n "${FFMPEG_TARBALL:-}" ]]; then
  cp "$FFMPEG_TARBALL" "$TARBALL"
else
  curl -fsSL --retry 3 -o "$TARBALL" "$URL"
fi
if [[ "$TARGET" == osx-arm64 ]]; then
  echo "$SHA256  $TARBALL" | shasum -a 256 -c -
  JOBS="$(sysctl -n hw.logicalcpu)"
else
  echo "$SHA256  $TARBALL" | sha256sum -c -
  JOBS="$(nproc)"
fi
tar -xJf "$TARBALL" -C "$WORK"
cd "$WORK/ffmpeg-$VERSION"

# Компоненты по аргументам BinkDecoder:
#   -i file           -> протокол file, демультиплексор bink
#   -f rawvideo/s16le -> мультиплексоры rawvideo и pcm_s16le, протокол pipe
#   -pix_fmt rgba     -> кодер rawvideo и фильтр scale (yuv(a)420p -> rgba)
#   -acodec pcm_s16le -ar -ac -> кодер pcm_s16le и фильтр aresample
#   -ss после -i      -> фильтры trim/atrim (их, как и format/null, ffmpeg выбирает сам)
FLAGS=(
  "${TARGET_FLAGS[@]}"
  --enable-static --disable-shared
  --disable-autodetect --disable-everything --disable-network --disable-doc --disable-debug
  --disable-avdevice --disable-ffplay --disable-ffprobe
  --enable-protocol=file,pipe
  --enable-demuxer=bink
  --enable-decoder=bink,binkaudio_dct,binkaudio_rdft
  --enable-encoder=rawvideo,pcm_s16le
  --enable-muxer=rawvideo,pcm_s16le
  --enable-filter=scale,aresample,format,aformat,null,anull,trim,atrim
)
./configure "${FLAGS[@]}"
make -j"$JOBS" "$EXE"

# Сборка не должна тихо стать GPL: configure пишет лицензию в config.h.
grep -q '#define FFMPEG_LICENSE "LGPL version 2.1 or later"' config.h

cp "$EXE" "$OUT/$EXE"
cp COPYING.LGPLv2.1 "$OUT/ffmpeg-LICENSE.txt"
cp "$TARBALL" "$OUT/$TARBALL_NAME"
{
  echo "FFmpeg $VERSION, minimal $TARGET build for Reclave (Bink video only)."
  echo "License: GNU LGPL 2.1 or later (ffmpeg-LICENSE.txt)."
  echo "Source: $URL"
  echo "Source SHA256: $SHA256"
  echo "The same source archive is published next to this build ($TARBALL_NAME)."
  echo "Built by tools/ffmpeg/build-minimal.sh with $("$COMPILER" --version | head -n 1)."
  echo "configure ${FLAGS[*]}"
} > "$OUT/ffmpeg-README.txt"
ls -l "$OUT"
