#!/usr/bin/env bash
# Stages the Linux x64 archive of a release and starts what it staged; the caller packs the folder.
#   bash .github/package-linux.sh <stage folder> <publish output> <built content> <minimal FFmpeg>
set -euo pipefail

STAGE="${1:?the stage folder}"
PUBLISH="${2:?the output of publish-checked.ps1 -Rid linux-x64}"
CONTENT="${3:?the folder with Layer.xnb}"
FFMPEG="${4:?the output of tools/ffmpeg/build-minimal.sh}"
# What README promises: glibc of Ubuntu 22.04. A newer build image would raise it unnoticed.
GLIBC_LIMIT=2.35
# And its libstdc++ (gcc 12).
GLIBCXX_LIMIT=3.4.30

mkdir -p "$STAGE/Content"
# The execute bit does not survive a workflow artifact, so it is set here.
install -m 755 "$PUBLISH/reclave" "$FFMPEG/ffmpeg" "$STAGE"
install -m 644 "$PUBLISH/libSDL2-2.0.so.0" "$PUBLISH/libopenal.so" "$STAGE"
install -m 644 "$CONTENT/Layer.xnb" "$STAGE/Content"
install -m 644 "$FFMPEG/ffmpeg-LICENSE.txt" "$FFMPEG/ffmpeg-README.txt" LICENSE README.md THIRD-PARTY-NOTICES.txt "$STAGE"
# NativeAOT compiles the .NET runtime into reclave; its notices come from the compiler package this
# build used.
PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
NOTICES="$(ls -d "$PACKAGES"/runtime.linux-x64.microsoft.dotnet.ilcompiler/*/THIRD-PARTY-NOTICES.TXT | sort -V | tail -n 1)"
install -m 644 "$NOTICES" "$STAGE/DOTNET-THIRD-PARTY-NOTICES.txt"

for file in reclave ffmpeg libSDL2-2.0.so.0 libopenal.so; do
  # On its own line: a file objdump cannot read ends the script with the reason.
  symbols="$(objdump -T "$STAGE/$file")"
  for limit in "GLIBC_$GLIBC_LIMIT" "GLIBCXX_$GLIBCXX_LIMIT"; do
    family="${limit%%_*}"
    # grep finds nothing in a file that asks for no version of it, and that is no error.
    needs="$({ grep -oE "\b${family}_[0-9.]+" <<< "$symbols" || true; } | sort -uV | tail -n 1)"
    echo "$file needs ${needs:-no $family}"
    if [[ -n "$needs" && "$(printf '%s\n' "$needs" "$limit" | sort -V | tail -n 1)" != "$limit" ]]; then
      echo "$file needs a newer $family than ${limit#*_}" >&2
      exit 1
    fi
  done
done

"$STAGE/ffmpeg" -hide_banner -version | sed -n 1p
"$STAGE/reclave" --help | sed -n 1p
# No install here: the game must say so and fail with 1, not crash.
code=0
message="$("$STAGE/reclave" --game "$STAGE" 2>&1)" || code=$?
if [[ $code != 1 || "$message" != *"No Enclave install at"* ]]; then
  echo "reclave without an install exited with $code: $message" >&2
  exit 1
fi
ls -lR "$STAGE"
