"""Validate the CompiledTextures.xtc layout hypothesis (IMAGEDIRECTORY5 + TEXTURES).

Directory entry: int32 a, int32 b, str name (int32 len + chars padded to 4), int32 c, int32 mips,
int32 d, int32 e, int32 flags, int32 width, int32 height, int32 format, int32 offset, 18 bytes props.
Texture record at offset: int32 mipOffset[mips]; each mip = 40-byte header + data.
Usage: python xtc_check.py <CompiledTextures.xtc>
"""
import struct
import sys
from collections import Counter

import xdf_check as x

buf, hdr, out = x.parse(sys.argv[1])
ent = {name: (doff, dsize, u0, u1) for _, _, name, doff, dsize, u0, u1, _ in out}
ddir, dsize, count, _ = ent["IMAGEDIRECTORY5"]
tex_off, tex_size, _, _ = ent["TEXTURES"]

entries = []
p = ddir
for i in range(count):
    a, b, n = struct.unpack_from("<iii", buf, p)
    name = buf[p + 12:p + 12 + n].decode("latin-1")
    q = p + 12 + ((n + 3) & ~3)
    c, mips, d, e, flags, w, h, fmt, off = struct.unpack_from("<9i", buf, q)
    props = buf[q + 36:q + 54]
    entries.append(dict(a=a, b=b, name=name, c=c, mips=mips, d=d, e=e, flags=flags, w=w, h=h, fmt=fmt, off=off, props=props))
    p = q + 54
print(f"directory: parsed {len(entries)} entries, consumed {p - ddir} of {dsize} bytes")

fields = Counter()
per_format = {}
mip_hdr_fields = Counter()
errors = []
ordered = sorted(entries, key=lambda t: t["off"])
expected = tex_off
for t in ordered:
    if t["off"] != expected:
        errors.append(f"{t['name']}: record at {t['off']:#x}, expected {expected:#x}")
    offs = struct.unpack_from(f"<{t['mips']}i", buf, t["off"])
    pos = t["off"] + 4 * t["mips"]
    for level, mo in enumerate(offs):
        if mo != pos:
            errors.append(f"{t['name']} mip {level}: at {mo:#x}, expected {pos:#x}")
            break
        # 24-byte mip header: 0x200, storage, payload size, width, height, format; payload follows.
        version, storage, payload, mw, mhh, mfmt = struct.unpack_from("<6i", buf, mo)
        sub = struct.unpack_from("<4i", buf, mo + 24) if storage == 0x5000 else None
        key = (hex(storage), hex(mfmt), sub[0] if sub else None)
        mip_hdr_fields[(version, key)] += 1
        if level == 0:
            pixels = payload - (16 if storage == 0x5000 else 0)
            per_format.setdefault(key, Counter())[round(pixels / (mw * mhh), 3)] += 1
            if (mw, mhh) != (t["w"], t["h"]) or payload != t["flags"] or mfmt != t["fmt"]:
                errors.append(f"{t['name']}: mip0 {mw}x{mhh} fmt {mfmt:#x} payload {payload:#x} vs directory")
        pos = mo + 24 + payload
    expected = pos
    for k in ("a", "b", "c", "d", "e"):
        fields[(k, t[k])] += 1
print(f"textures end at {expected:#x}, TEXTURES data ends at {tex_off + tex_size:#x}")
print("errors:", len(errors), errors[:5])
print("directory field values:", sorted(fields.items(), key=lambda kv: (kv[0][0], -kv[1]))[:40])
for key, v in sorted(per_format.items(), key=lambda kv: -sum(kv[1].values())):
    print(f"(storage, format, dxt-subtype) {key}: textures={sum(v.values())} bytes/pixel of mip0={dict(v.most_common(4))}")
print("mip header versions:", Counter(v for v, _ in mip_hdr_fields.elements()))
print("props samples:", Counter(t["props"].hex() for t in entries).most_common(6))
