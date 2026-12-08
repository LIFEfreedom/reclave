"""Parse OBJECTATTRIBS (serialized registry trees, one per object) in every .xw of an install.

Node: uint16 a, uint16 b, int32 keyLen + key (padded to 4), int32 valueLen + value (padded to 4),
uint16 childCount, children. Usage: python objattr_check.py "<Enclave dir>" [--classes] [--keys CLASS]
"""
import os
import struct
import sys
from collections import Counter, defaultdict

import xdf_check as x


def read_str(buf, p):
    n, = struct.unpack_from("<i", buf, p)
    if n < 0 or p + 4 + n > len(buf):
        raise ValueError(f"bad string length {n} at {p:#x}")
    s = buf[p + 4:p + 4 + n].decode("latin-1")
    return s, p + 4 + ((n + 3) & ~3)


def read_node(buf, p, end, headers):
    a, b = struct.unpack_from("<HH", buf, p)
    headers[(a, b)] += 1
    key, p = read_str(buf, p + 4)
    value, p = read_str(buf, p)
    count, = struct.unpack_from("<H", buf, p)
    p += 2
    children = []
    for _ in range(count):
        child, p = read_node(buf, p, end, headers)
        children.append(child)
    if p > end:
        raise ValueError("node runs past the entry")
    return (key, value, children), p


def main(root, mode=None, arg=None):
    headers = Counter()
    classes = Counter()
    class_worlds = defaultdict(set)
    keys = defaultdict(Counter)
    files = objects = 0
    for dirpath, _, names in os.walk(root):
        for fn in names:
            if not fn.lower().endswith(".xw"):
                continue
            buf, hdr, out = x.parse(os.path.join(dirpath, fn))
            for _, _, name, d, s, u0, u1, _ in out:
                if name != "OBJECTATTRIBS":
                    continue
                p, end = d, d + s
                for i in range(u0):
                    (key, value, children), p = read_node(buf, p, end, headers)
                    cls = next((v for k, v, _ in children if k.upper() == "CLASSNAME"), "?")
                    classes[cls] += 1
                    class_worlds[cls].add(fn)
                    for k, v, _ in children:
                        keys[cls][k] += 1
                    objects += 1
                if p != end:
                    raise ValueError(f"{fn}: {end - p} bytes left after {u0} objects")
                files += 1
    print(f"{files} files, {objects} objects, node headers {dict(headers)}, {len(classes)} classes")
    if mode == "--classes":
        for cls, n in classes.most_common():
            print(f"{n:6} {cls:40} worlds={len(class_worlds[cls])}")
    elif mode == "--keys":
        for k, n in keys[arg].most_common():
            print(f"{n:6} {k}")


if __name__ == "__main__":
    main(*sys.argv[1:4])
