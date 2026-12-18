#!/usr/bin/env bash
# Packages the macOS arm64 release and runs the binaries from the extracted ZIP.
#   bash .github/package-macos.sh <archive.zip> <publish output> <built content> <minimal FFmpeg>
set -euo pipefail

ARCHIVE="${1:?the output ZIP}"
PUBLISH="${2:?the output of publish-checked.ps1 -Rid osx-arm64}"
CONTENT="${3:?the folder with Layer.xnb}"
FFMPEG="${4:?the output of tools/ffmpeg/build-minimal.sh}"

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
NAME="$(basename "$ARCHIVE" .zip)"
STAGE="$WORK/stage/$NAME"

mkdir -p "$STAGE/Content"
# Downloaded workflow artifacts need their execute bits restored.
install -m 755 "$PUBLISH/reclave" "$FFMPEG/ffmpeg" "$STAGE"
install -m 644 "$PUBLISH/libSDL2-2.0.0.dylib" "$PUBLISH/libopenal.dylib" "$STAGE"
install -m 644 "$CONTENT/Layer.xnb" "$STAGE/Content"
install -m 644 "$FFMPEG/ffmpeg-LICENSE.txt" "$FFMPEG/ffmpeg-README.txt" LICENSE README.md THIRD-PARTY-NOTICES.txt "$STAGE"
PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
NOTICES="$(find "$PACKAGES/runtime.osx-arm64.microsoft.dotnet.ilcompiler" -name THIRD-PARTY-NOTICES.TXT -type f | sort -V | tail -n 1)"
install -m 644 "$NOTICES" "$STAGE/DOTNET-THIRD-PARTY-NOTICES.txt"

ditto -c -k --norsrc --keepParent "$STAGE" "$WORK/archive.zip"
ditto -x -k "$WORK/archive.zip" "$WORK/unpacked"
UNPACKED="$WORK/unpacked/$NAME"
cmp "$CONTENT/Layer.xnb" "$UNPACKED/Content/Layer.xnb"

# Fail if any binary demands a newer macOS than the release supports.
for file in reclave ffmpeg libSDL2-2.0.0.dylib libopenal.dylib; do
  min_os="$(xcrun vtool -arch arm64 -show-build "$UNPACKED/$file" | awk '$1 == "minos" { print $2 }')"
  if [[ -z "$min_os" || "$(printf '%s\n' "$min_os" 15.0 | sort -V | tail -n 1)" != 15.0 ]]; then
    echo "$file requires macOS ${min_os:-unknown}; expected macOS 15.0 or earlier" >&2
    exit 1
  fi
  echo "$file requires macOS $min_os"
done

export RECLAVE_NO_MESSAGEBOX=1
"$UNPACKED/ffmpeg" -hide_banner -version | sed -n 1p
"$UNPACKED/reclave" --help | sed -n 1p
code=0
message="$("$UNPACKED/reclave" --game "$UNPACKED" 2>&1)" || code=$?
if [[ $code != 1 || "$message" != *"No Enclave install at"* ]]; then
  echo "reclave without an install exited with $code: $message" >&2
  exit 1
fi

mv "$WORK/archive.zip" "$ARCHIVE"
