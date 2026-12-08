"""Dump the arrays of one BSPMODEL for manual decoding.

Usage: python bsp_probe.py <file.xw> <model index> [entry ...]
"""
import struct
import sys

import xdf_check as x


def models(buf, out):
    """Yield {name: (offset, size, u0, u1)} per BSPMODEL, in file order."""
    current = None
    depth_of_model = None
    for depth, off, name, doff, dsize, u0, u1, has_child in out:
        if name == "BSPMODEL" and has_child:
            if current is not None:
                yield current
            current, depth_of_model = {}, depth
            continue
        if current is not None:
            if depth <= depth_of_model:
                yield current
                current = None
            elif depth == depth_of_model + 1:
                current[name] = (doff, dsize, u0, u1)
    if current is not None:
        yield current


def main(path, index, *names):
    buf, hdr, out = x.parse(path)
    model = list(models(buf, out))[int(index)]
    for name, (doff, dsize, u0, u1) in model.items():
        if names and name not in names:
            continue
        print(f"== {name} count={u0} ver={u1:#x} size={dsize}")
        data = buf[doff:doff + dsize]
        width = dsize // u0 if u0 and dsize % u0 == 0 else 16
        for i in range(0, min(len(data), 8 * width), width):
            row = data[i:i + width]
            ints = struct.unpack_from(f"<{len(row) // 4}i", row) if len(row) % 4 == 0 else ()
            floats = struct.unpack_from(f"<{len(row) // 4}f", row) if len(row) % 4 == 0 else ()
            print(f"  {row.hex(' ')}")
            if ints:
                print("   i32:", ints)
                print("   f32:", tuple(round(f, 4) for f in floats))


if __name__ == "__main__":
    main(*sys.argv[1:])
