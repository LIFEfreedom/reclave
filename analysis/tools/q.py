"""Query tool over the IDA listing (functions, xrefs, strings, vtables).

  python q.py index                 build work/index.json from ida/Enclave.exe.asm
  python q.py fn NAME               print a function (with its chunks)
  python q.py callers NAME          functions that call/reference NAME
  python q.py callees NAME          direct calls, imports and strings of NAME
  python q.py str REGEX             strings matching REGEX and the functions using them
  python q.py vt REGEX              vtables whose label matches REGEX
  python q.py tree NAME [DEPTH]     call tree (direct calls only)
  python q.py byfn [WIDTH]          strings referenced by each function
  python q.py regcmd                console commands: registering function, name, handler
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASM = os.path.join(ROOT, "ida", "Enclave.exe.asm")
INDEX = os.path.join(ROOT, "work", "index.json")
STRINGS = os.path.join(ROOT, "work", "strings.tsv")

PROC = re.compile(r"^([A-Za-z_?@$][\w?@$]*)\s+proc\s+near")
ENDP = re.compile(r"^([A-Za-z_?@$][\w?@$]*)\s+endp")
CHUNK_START = re.compile(r"^; START OF FUNCTION CHUNK FOR ([\w?@$]+)")
CHUNK_END = re.compile(r"^; END OF FUNCTION CHUNK FOR ([\w?@$]+)")
CALL = re.compile(r"^\s*(call|jmp)\s+(?:(?:near|short)\s+ptr\s+)?(?:ds:)?([A-Za-z_?@$][\w?@$]*)\b")
REF = re.compile(r"\b(?:offset\s+)?((?:sub|loc|off|dword|word|byte|unk|stru|flt|dbl|qword|asc|a|\?\?_7|\?\?_R|nullsub|j)[\w?@$]*)")
VT_LABEL = re.compile(r"^(\?\?_7[\w?@$]+)\s+dd\s+offset\s+([\w?@$]+)")
VT_CONT = re.compile(r"^\s*dd\s+offset\s+([\w?@$]+)")
IMP = re.compile(r"__imp_([\w?@$]+)")
NOT_TARGETS = {"eax", "ebx", "ecx", "edx", "esi", "edi", "ebp", "esp", "dword", "word", "byte", "large", "short"}


def read_lines():
    with open(ASM, encoding="latin-1") as f:
        return [l.rstrip("\r\n") for l in f]


def load_strings():
    s = {}
    if os.path.exists(STRINGS):
        with open(STRINGS, encoding="utf-8") as f:
            for row in f:
                label, lineno, text = row.rstrip("\n").split("\t", 2)
                s[label] = text
    return s


def build():
    lines = read_lines()
    strings = load_strings()
    funcs = {}
    vtables = {}
    owner = [None] * (len(lines) + 1)
    cur = None
    chunk = None
    vt = None
    for i, line in enumerate(lines, 1):
        m = VT_LABEL.match(line)
        if m:
            vt = m.group(1)
            vtables[vt] = {"line": i, "slots": [m.group(2)]}
            continue
        if vt:
            m = VT_CONT.match(line)
            if m:
                vtables[vt]["slots"].append(m.group(1))
                continue
            vt = None
        m = PROC.match(line)
        if m:
            cur = m.group(1)
            funcs[cur] = {"start": i, "end": i, "chunks": [], "calls": [], "imports": [], "strings": [], "refs": []}
            owner[i] = cur
            continue
        m = CHUNK_START.match(line)
        if m:
            chunk = m.group(1)
            funcs.setdefault(chunk, {"start": 0, "end": 0, "chunks": [], "calls": [], "imports": [], "strings": [], "refs": []})
            funcs[chunk]["chunks"].append([i, i])
            continue
        m = CHUNK_END.match(line)
        if m and chunk:
            funcs[chunk]["chunks"][-1][1] = i
            chunk = None
            continue
        who = chunk or cur
        if who is None:
            continue
        owner[i] = who
        f = funcs[who]
        m = ENDP.match(line)
        if m and m.group(1) == cur and not chunk:
            f["end"] = i
            cur = None
            continue
        code = line.split(";", 1)[0]
        for imp in IMP.findall(code):
            if imp not in f["imports"]:
                f["imports"].append(imp)
        m = CALL.match(code)
        if m and m.group(2) not in NOT_TARGETS and not m.group(2).startswith(("__imp_", "loc_", "locret_")):
            if m.group(2) not in f["calls"]:
                f["calls"].append(m.group(2))
        for r in REF.findall(code):
            if r in strings:
                if r not in f["strings"]:
                    f["strings"].append(r)
            elif not r.startswith("loc_") and r not in f["refs"] and r not in f["calls"]:
                f["refs"].append(r)
    with open(INDEX, "w", encoding="utf-8") as out:
        json.dump({"funcs": funcs, "vtables": vtables}, out)
    print(f"{len(funcs)} functions, {len(vtables)} vtables -> {INDEX}")


def load():
    with open(INDEX, encoding="utf-8") as f:
        return json.load(f)


def cmd_fn(name):
    idx = load()
    f = idx["funcs"][name]
    lines = read_lines()
    for a, b in [[f["start"], f["end"]]] + f["chunks"]:
        if a:
            print(f"; ---- lines {a}-{b}")
            print("\n".join(lines[a - 1:b]))


def cmd_callers(name):
    idx = load()
    for fn, f in sorted(idx["funcs"].items()):
        kinds = [k for k in ("calls", "refs", "strings", "imports") if name in f[k]]
        if kinds:
            print(f"{fn}\t{f['start']}\t{','.join(kinds)}")
    for vt, v in idx["vtables"].items():
        if name in v["slots"]:
            print(f"{vt}\tslot {v['slots'].index(name)}")


def cmd_callees(name):
    idx = load()
    strings = load_strings()
    f = idx["funcs"][name]
    print(f"; {name} lines {f['start']}-{f['end']} chunks={f['chunks']}")
    print("calls:", " ".join(f["calls"]))
    print("imports:", " ".join(f["imports"]))
    print("refs:", " ".join(f["refs"]))
    for s in f["strings"]:
        print(f"str {s}: {strings.get(s, '')}")


def cmd_str(pattern):
    idx = load()
    strings = load_strings()
    rx = re.compile(pattern, re.I)
    users = {}
    for fn, f in idx["funcs"].items():
        for s in f["strings"]:
            users.setdefault(s, []).append(fn)
    for label, text in strings.items():
        if rx.search(text):
            print(f"{label}\t{text}\t<- {' '.join(sorted(users.get(label, [])))}")


def cmd_vt(pattern):
    idx = load()
    rx = re.compile(pattern)
    for vt, v in idx["vtables"].items():
        if rx.search(vt):
            print(f"{vt} (line {v['line']})")
            for n, s in enumerate(v["slots"]):
                print(f"  {n:3} +{n * 4:03X} {s}")


def cmd_byfn(width=90):
    idx = load()
    strings = load_strings()
    for fn, f in sorted(idx["funcs"].items(), key=lambda kv: kv[1]["start"]):
        seen = []
        for s in f["strings"]:
            t = strings.get(s, "")
            if t.lower().startswith("s:\\\\source") or t in seen:
                continue
            seen.append(t)
        if seen:
            print(f"{fn}: " + " | ".join(t[:int(width)] for t in seen))


def cmd_regcmd():
    strings = load_strings()
    fn, pushes = None, []
    for line in read_lines():
        m = PROC.match(line)
        if m:
            fn = m.group(1)
        m = re.match(r"^\s*push\s+offset\s+([\w?@$]+)", line)
        if m:
            pushes = (pushes + [m.group(1)])[-2:]
        if "RegCommand@CParser" in line and len(pushes) == 2 and pushes[1] in strings:
            print(f"{fn}\t{strings[pushes[1]]}\t{pushes[0]}")


def cmd_tree(name, depth=3):
    idx = load()
    seen = set()

    def walk(n, d, pad):
        f = idx["funcs"].get(n)
        extra = ""
        if f:
            extra = f"  [{len(f['calls'])} calls, {len(f['strings'])} str]"
        print(f"{pad}{n}{extra}")
        if not f or d == 0 or n in seen:
            return
        seen.add(n)
        for c in f["calls"]:
            walk(c, d - 1, pad + "  ")

    walk(name, int(depth), "")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    cmd, *args = sys.argv[1:]
    {"index": build, "fn": cmd_fn, "callers": cmd_callers, "callees": cmd_callees,
     "str": cmd_str, "vt": cmd_vt, "tree": cmd_tree, "byfn": cmd_byfn, "regcmd": cmd_regcmd}[cmd](*args)
