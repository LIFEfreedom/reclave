"""Reference check of portal leaves, portals and PVS rows of every world (formats/pvs.md).

Decodes every PVS row of model 0 the way MXR.dll 100D8230 does and checks the invariants that
`xdfdump pvs-check` checks, so the two can be compared number by number.
Usage: python pvs_check.py "<Enclave dir>\\Sbz1\\Worlds"
"""
import collections
import os
import struct
import sys

import xdf_check as x
from bsp_probe import models

# PORTALLEAVES2, version 0x200: version, two fog fields, set, portal count, first portal, min, max,
# medium flags, medium, PVS offset, 0, PVS bits, 0, 8 bytes 0.
LEAF = struct.Struct("<HHHIHH3f3fIIIIHH8s")
# PORTALS: first vertex index, vertex count, (unread), user portal, plane, front node, back node, 2×(unread).
PORTAL = struct.Struct("<IBBHHHHHH")
NODE = struct.Struct("<HHHHIHH")


def bit(data, i):
    return (data[i >> 3] >> (i & 7)) & 1


def decode(data, start, nbits):
    """A 1 and three literal bits, or a 0, a 3-bit count c (low bit first) and a value: 2c + 2 copies."""
    out, p, base = [], 0, start * 8
    while p < nbits:
        if bit(data, base + p):
            out += [bit(data, base + p + k) for k in (1, 2, 3)]
            p += 4
        else:
            c = bit(data, base + p + 1) + 2 * bit(data, base + p + 2) + 4 * bit(data, base + p + 3)
            out += [bit(data, base + p + 4)] * (2 * c + 2)
            p += 5
    return out


def check(path, totals):
    buf, _, out = x.parse(path)
    model = next(models(buf, out))
    if "PVS" not in model:
        totals["worlds without PVS"] += 1
        return

    def array(name):
        offset, size, count, _ = model[name]
        return buf[offset:offset + size], count

    data, n = array("PORTALLEAVES2")
    leaves = [LEAF.unpack_from(data, i * LEAF.size) for i in range(n)]
    data, n = array("BSPNODES")
    nodes = [NODE.unpack_from(data, i * (len(data) // n)) for i in range(n)]
    data, n = array("PORTALS")
    portals = [PORTAL.unpack_from(data, i * PORTAL.size) for i in range(n)]
    pvs, _ = array("PVS")
    used = sorted({nd[6] for nd in nodes if nd[5] & 3 == 3})
    count = used[-1] + 1
    rows = {}
    for leaf in used:
        row = decode(pvs, leaves[leaf][14], leaves[leaf][16])
        totals["rows shorter than LeafCount"] += len(row) < count
        rows[leaf] = (row + [0] * count)[:count]
        totals["rows without their own leaf"] += not rows[leaf][leaf]
    for a in used:
        for b in used:
            if rows[a][b]:
                totals["visible pairs"] += 1
                totals["visible pairs: one way"] += not rows[b][a]
    for p in portals:
        front, back = nodes[p[5]], nodes[p[6]]
        if front[5] & 3 == 3 and back[5] & 3 == 3 and front[6] in rows and back[6] in rows:
            totals["portals between used leaves"] += 1
            totals["neighbours that do not see each other"] += not (rows[front[6]][back[6]] and rows[back[6]][front[6]])
    totals["worlds with PVS"] += 1
    totals["used leaves"] += len(used)


def main(root):
    totals = collections.Counter()
    for folder, _, files in os.walk(root):
        for name in sorted(files):
            if name.lower().endswith(".xw"):
                check(os.path.join(folder, name), totals)
    for key, value in sorted(totals.items()):
        print(f"{key:48s} {value:9d}")


if __name__ == "__main__":
    main(*sys.argv[1:])
