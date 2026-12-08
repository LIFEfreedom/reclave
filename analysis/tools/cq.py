"""Query tool over Hex-Rays pseudocode dumps, one function at a time.

Reads both dump styles: IDA's File > Produce C file (analysis/ida/*.c, functions start with
`//----- (ADDR) ---`) and our ida_export.py (analysis/work/ida/*.c, `// ==== ADDR name`).
MODULE is a path or a module name: `GameWorld` resolves to work/ida/GameWorld.dll.c when our
export exists (vtable methods are named there), else to ida/GameWorld.dll.c.

  python cq.py MODULE fn ADDR|NAME        print a function
  python cq.py MODULE at LINE             print the function that contains a line of the dump
  python cq.py MODULE grep REGEX [MAX]    functions whose body matches, with the first matching line
  python cq.py MODULE refs ADDR|NAME      functions that mention a function by name
  python cq.py MODULE str REGEX           string literals matching REGEX and the functions using them
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
IDA_HEADER = re.compile(r"^//----- \(([0-9A-F]{8})\) -+$")
OUR_HEADER = re.compile(r"^// ==== ([0-9A-F]{8}) (\S+)")
NAME = re.compile(r"([A-Za-z_$?@][\w$?@:~]*)\(")
STRING = re.compile(r'"((?:[^"\\]|\\.)*)"')
# IDA's C file declares most literals as data: char aClassname_11[10] = "CLASSNAME"; // weak
DATA_STRING = re.compile(r'^(?:const )?(?:char|wchar_t) (\w+)\[\d*\] = L?"((?:[^"\\]|\\.)*)";')
DATA = {}


def resolve(module):
    if os.path.exists(module):
        return module
    base = module if module.lower().endswith((".dll", ".exe")) else module + ".dll"
    for folder in (os.path.join(ROOT, "work", "ida"), os.path.join(ROOT, "ida")):
        path = os.path.join(folder, base + ".c")
        if os.path.exists(path):
            return path
    sys.exit(f"no pseudocode for {module}")


def load(path):
    """Functions as (address, name, first line, lines); line numbers are 1-based."""
    with open(path, encoding="latin-1") as f:
        lines = [line.rstrip("\r\n") for line in f]
    funcs = []
    for i, line in enumerate(lines):
        if not funcs:
            m = DATA_STRING.match(line)
            if m:
                DATA[m.group(1)] = m.group(2)
                continue
        m = IDA_HEADER.match(line)
        if m:
            sig = lines[i + 1] if i + 1 < len(lines) else ""
            n = NAME.search(sig)
            funcs.append([int(m.group(1), 16), n.group(1) if n else f"sub_{m.group(1)}", i])
            continue
        m = OUR_HEADER.match(line)
        if m:
            funcs.append([int(m.group(1), 16), m.group(2), i])
    out = []
    for k, (ea, name, start) in enumerate(funcs):
        end = funcs[k + 1][2] if k + 1 < len(funcs) else len(lines)
        body = lines[start:end]
        while body and not body[-1].strip():
            body.pop()
        out.append((ea, name, start + 1, body))
    return out


def find(funcs, key):
    key = key.strip()
    try:
        ea = int(key.removeprefix("sub_").removeprefix("0x"), 16)
    except ValueError:
        ea = None
    hits = [f for f in funcs if f[0] == ea or f[1] == key]
    if not hits:
        hits = [f for f in funcs if key.lower() in f[1].lower()]
    return hits


def main(argv):
    if len(argv) < 3:
        sys.exit(__doc__)
    funcs = load(resolve(argv[0]))
    cmd, arg = argv[1], argv[2]
    if cmd == "fn":
        hits = find(funcs, arg)
        for ea, name, line, body in hits[:5]:
            print(f"// line {line}: {ea:08X} {name}")
            print("\n".join(body))
            print()
        if len(hits) > 5:
            print(f"... {len(hits) - 5} more: " + ", ".join(h[1] for h in hits[5:30]))
    elif cmd == "at":
        n = int(arg)
        for ea, name, line, body in funcs:
            if line <= n < line + len(body):
                print(f"// line {line}: {ea:08X} {name}")
                print("\n".join(body))
                break
    elif cmd == "grep":
        rx = re.compile(arg)
        limit = int(argv[3]) if len(argv) > 3 else 200
        count = 0
        for ea, name, line, body in funcs:
            for j, text in enumerate(body[1:], 1):
                if rx.search(text):
                    print(f"{ea:08X} {name:40} {line + j:7}  {text.strip()[:150]}")
                    count += 1
                    break
            if count >= limit:
                break
    elif cmd == "refs":
        targets = {f[1] for f in find(funcs, arg)} or {arg}
        rx = re.compile(r"\b(" + "|".join(re.escape(t) for t in targets) + r")\b")
        for ea, name, line, body in funcs:
            if name in targets:
                continue
            for j, text in enumerate(body[1:], 1):
                if rx.search(text) and not text.lstrip().startswith("//"):
                    print(f"{ea:08X} {name:40} {line + j:7}  {text.strip()[:150]}")
                    break
    elif cmd == "str":
        rx = re.compile(arg)
        labels = {label: s for label, s in DATA.items() if rx.search(s)}
        label_rx = re.compile(r"\b(" + "|".join(map(re.escape, labels)) + r")\b") if labels else None
        for ea, name, line, body in funcs:
            for j, text in enumerate(body[1:], 1):
                if text.lstrip().startswith("//"):
                    continue
                for s in STRING.findall(text):
                    if rx.search(s):
                        print(f"{ea:08X} {name:40} {line + j:7}  \"{s[:120]}\"")
                for label in label_rx.findall(text) if label_rx else []:
                    print(f"{ea:08X} {name:40} {line + j:7}  {label} = \"{labels[label][:100]}\"")
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main(sys.argv[1:])
