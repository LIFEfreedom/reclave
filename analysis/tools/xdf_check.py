"""Validate the MOS DATAFILE2.0 layout hypothesis on every file of an install.

Node (0x30 bytes): char name[24]; int32 next, child, data_offset, data_size, user0, user1.
File header is a node too: name "MOS DATAFILE2.0", next = first root node.
Usage: python xdf_check.py "<Enclave dir>" [--tree FILE]
"""
import os
import struct
import sys

MAGIC = b"MOS DATAFILE2.0\0"
NODE = struct.Struct("<24s6i")


def read_node(buf, off):
    name, nxt, child, doff, dsize, u0, u1 = NODE.unpack_from(buf, off)
    return name.split(b"\0", 1)[0].decode("latin-1"), nxt, child, doff, dsize, u0, u1


def walk(buf, first, depth, out, seen):
    off = first
    while off:
        if off in seen:
            raise ValueError(f"cycle at {off:#x}")
        if off < 0 or off + NODE.size > len(buf):
            raise ValueError(f"node out of range {off:#x}")
        seen.add(off)
        name, nxt, child, doff, dsize, u0, u1 = read_node(buf, off)
        if dsize < 0 or doff < 0 or doff + dsize > len(buf):
            raise ValueError(f"data out of range in {name} at {off:#x}: {doff:#x}+{dsize:#x}")
        out.append((depth, off, name, doff, dsize, u0, u1, child != 0))
        if child:
            walk(buf, child, depth + 1, out, seen)
        off = nxt


def parse(path):
    with open(path, "rb") as f:
        buf = f.read()
    if not buf.startswith(MAGIC):
        return None
    hdr = read_node(buf, 0)
    out = []
    walk(buf, hdr[1], 0, out, set())
    return buf, hdr, out


def main(root, tree=None):
    if tree:
        buf, hdr, out = parse(tree)
        print(f"header: next={hdr[1]:#x} child={hdr[2]:#x} data={hdr[3]:#x} size={hdr[4]:#x} u0={hdr[5]:#x} u1={hdr[6]:#x}")
        for depth, off, name, doff, dsize, u0, u1, has_child in out:
            kind = "/" if has_child else ""
            print(f"{'  ' * depth}{name}{kind}  @{off:#x} data={doff:#x}+{dsize:#x} u0={u0:#x} u1={u1:#x}")
        return
    total = ok = 0
    stats = {}
    for dirpath, _, files in os.walk(root):
        for fn in files:
            path = os.path.join(dirpath, fn)
            with open(path, "rb") as f:
                if f.read(16) != MAGIC:
                    continue
            total += 1
            ext = os.path.splitext(fn)[1].lower()
            try:
                buf, hdr, out = parse(path)
                # data ranges must not overlap and nodes must not overlap data
                spans = sorted((d, d + s) for _, _, _, d, s, _, _, _ in out if s)
                for (a0, a1), (b0, b1) in zip(spans, spans[1:]):
                    if b0 < a1:
                        raise ValueError(f"overlapping data {a0:#x}-{a1:#x} / {b0:#x}-{b1:#x}")
                covered = sum(b - a for a, b in spans) + NODE.size * (len(out) + 1)
                s = stats.setdefault(ext, [0, 0, 0, set()])
                s[0] += 1
                s[1] += len(buf)
                s[2] += len(buf) - covered
                s[3].update(n for depth, _, n, *_ in out if depth == 0)
                ok += 1
            except Exception as e:  # noqa: BLE001 - report every broken file
                print(f"FAIL {path}: {e}")
    print(f"{ok}/{total} files parsed")
    for ext, (n, size, gap, roots) in sorted(stats.items()):
        print(f"{ext:6} files={n:4} bytes={size:11} unaccounted={gap:9} roots={','.join(sorted(roots))[:120]}")


if __name__ == "__main__":
    args = sys.argv[1:]
    if "--tree" in args:
        main(None, args[args.index("--tree") + 1])
    else:
        main(args[0])
