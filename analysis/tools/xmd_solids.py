"""Count XMD hit bodies independently of the C# reader.

Usage: python analysis/tools/xmd_solids.py <Sbz1/Models>
"""

from collections import Counter, defaultdict
from pathlib import Path
from struct import unpack_from
import sys


def nodes(data, first):
    while first:
        name = data[first:first + 24].split(b"\0", 1)[0].decode("ascii")
        next_node, child, offset, size, user0, user1 = unpack_from("<6i", data, first + 24)
        yield name, child, offset, size, user0, user1
        first = next_node


def solids(path):
    data = path.read_bytes()
    if not data.startswith(b"MOS DATAFILE2.0\0"):
        return []
    root = unpack_from("<i", data, 24)[0]
    result = []
    for name, child, _, _, _, _ in nodes(data, root):
        if name != "EXTENDEDMODEL":
            continue
        for child_name, _, offset, size, count, _ in nodes(data, child):
            if child_name != "SOLIDS":
                continue
            at = offset
            end = offset + size
            for _ in range(count):
                version, planes, node, code = unpack_from("<HhHH", data, at)
                assert version == 0x100 and planes >= 0
                at += 8 + planes * 16
                result.append((node, code))
            assert at == end
        break
    return result


def main(root):
    models = Counter()
    bodies = Counter()
    codes = defaultdict(Counter)
    for path in Path(root).rglob("*.xmd"):
        found = solids(path)
        if found:
            folder = path.relative_to(root).parts[0]
            models[folder] += 1
            bodies[folder] += len(found)
            codes[folder].update(code for _, code in found)
    for folder in sorted(models, key=str.casefold):
        histogram = ", ".join(f"{code}: {count}" for code, count in sorted(codes[folder].items()))
        print(f"{folder}: {models[folder]} models, {bodies[folder]} bodies; {histogram}")


if __name__ == "__main__":
    main(sys.argv[1])
