#!/usr/bin/env bash
# Inventory of the engine modules: exports and RTTI class names -> work/exports_*.txt, work/rtti_*.txt
# Usage: analysis/tools/modules.sh "<Enclave install dir>"
set -euo pipefail
G="${1:-/c/Program Files (x86)/Steam/steamapps/common/Enclave}"
W="$(cd "$(dirname "$0")/.." && pwd)/work"
mkdir -p "$W"
for f in Enclave.exe MCCDyn.dll MSystem.dll MXR.dll RndrD3D8.dll RndrGL.dll Sbz1/GameWorld.dll Sbz1/GameClasses.dll; do
  b=$(basename "$f")
  objdump -p "$G/$f" | sed -n '/\[Ordinal\/Name Pointer\] Table/,/^$/p' | awk 'NR>2 && NF>=4 {print $NF}' > "$W/exports_$b.txt"
  strings -a -n 6 "$G/$f" | grep -oE '^\.\?A[VU][A-Za-z0-9_@?$]+@@$' | sort -u > "$W/rtti_$b.txt"
  printf '%-18s %9s bytes  exports=%5d  rtti=%4d\n' "$b" "$(stat -c %s "$G/$f")" \
    "$(wc -l < "$W/exports_$b.txt")" "$(wc -l < "$W/rtti_$b.txt")"
done
