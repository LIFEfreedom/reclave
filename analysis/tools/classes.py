"""Class inventory of a module: MRTC registrations, RTTI inheritance and per-class slot overrides.

Needs IDA's dumps in analysis/ida/ (MODULE.dll.c, MODULE.dll.asm) and, for `slot` and `vtable`,
our batch export in analysis/work/ida/ (MODULE.dll.vtables.tsv, .funcs.tsv, .strings.tsv and the
module copy itself; analysis/tools/ida_export.py).

  python classes.py MODULE mrtc                 MRTC registrations: record, class, object size, flags,
                                                create function, MRTC parent, client statics
  python classes.py MODULE rtti                 RTTI inheritance: class, C++ base, all bases in order
  python classes.py MODULE tree ROOT [PREFIX]   indented tree under ROOT by C++ base, with object
                                                sizes; PREFIX is cut from the names
  python classes.py MODULE slot ROOT SLOT [--callees]
                                                every class under ROOT whose vtable SLOT differs
                                                from its C++ base: string literals and case labels
                                                of that function (slot 16 of CWObject = OnEvalKey)
  python classes.py MODULE vtable CLASS [--calls MODULE2 OFFSET]
                                                the primary vtable of CLASS: slot, byte offset,
                                                function, size, the most basic class of the chain
                                                with the same function, method names from the
                                                function's strings ("(CWorld_ServerCore::World_Load)
                                                ...", profiling scopes like "Object_Create"); with
                                                --calls, call sites in MODULE2 that reach the slot
                                                through a pointer at byte OFFSET of an object
                                                (`GameWorld vtable CWServer_P3 --calls GameClasses 480`:
                                                the server API as game objects use it)

The MRTC parent is the name a class registered with and may differ from its C++ base (69 of 228
classes in GameClasses.dll); `tree`, `slot` and `vtable` follow the C++ base.
"""
import os
import re
import struct
import sys
from collections import Counter, defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
IDA_HEADER = re.compile(r"^//----- \(([0-9A-F]{8})\) -+$")
DATA_STRING = re.compile(r'^(?:const )?(?:char|wchar_t) (\w+)\[\d*\] = L?"((?:[^"\\]|\\.)*)";')
ARG = r"(?:\([^()]*\))?&?(\w+)"
# record, "name", size, flags, create function, parent record
REG_CALL = re.compile(r"\b(sub_[0-9A-F]{8})\(" + ARG + r", \(int\)(a\w+), (\d+), (\d+), " + ARG + r", " + ARG + r"\)")
STATIC = re.compile(r"^\s+dword_[0-9A-F]{8} = \(int\)&?(\w+);")
GETTER_CALL = re.compile(r"^\s+v0 = (sub_[0-9A-F]{8})\(\);")
GETTER_RET = re.compile(r"^\s+return (?:\([^()]*\))?&?(\w+);")
R2 = re.compile(r"^\?\?_R2(.+?)@@8 dd offset (\S+)")
DD = re.compile(r"^\s*dd offset (\?\?_R1\S+)")
R1 = re.compile(r"^\?\?_R1[0-9A-Z]*@?\?0[0-9A-Z]*@[0-9A-Z]*@(.+?)@@8$")
REF = re.compile(r"\b(a(?!\d+\b)[A-Z0-9]\w*)\b")
CASE = re.compile(r"^\s+case (0x[0-9A-F]+u?|-?\d+u?|'.+?'):")
CALL = re.compile(r"\b(sub_[0-9A-F]{8})\(")
# method names in strings: "(Class::Method) text", "Class::Method" and profiling scopes "Object_Create"
QUALIFIED = re.compile(r"\((\w+)::(\w+)\)|^(\w+)::(\w+)")
SCOPE = re.compile(r"^[A-Z][a-z][A-Za-z0-9]*_[A-Z][A-Za-z0-9_]*[a-z][A-Za-z0-9_]*$")
BODY_HEADER = re.compile(r"^(?://----- \(|// ==== )([0-9A-F]{8})", re.M)


def path(module, folder, suffix):
    base = module if module.lower().endswith((".dll", ".exe")) else module + ".dll"
    p = os.path.join(ROOT, folder, base + suffix)
    if not os.path.exists(p):
        sys.exit(f"missing {p}")
    return p


def load_c(module):
    """IDA C dump: string table (name -> text) and function bodies by address."""
    with open(path(module, "ida", ".c"), encoding="latin-1") as f:
        lines = [line.rstrip("\r\n") for line in f]
    data, starts = {}, []
    for i, line in enumerate(lines):
        if not starts:
            m = DATA_STRING.match(line)
            if m:
                data[m.group(1)] = m.group(2)
        m = IDA_HEADER.match(line)
        if m:
            starts.append((m.group(1), i))
    bodies = {}
    for k, (ea, i) in enumerate(starts):
        end = starts[k + 1][1] if k + 1 < len(starts) else len(lines)
        bodies[ea] = lines[i:end]
    return lines, data, bodies


def norm(label):
    return re.sub(r"^(unk|dword|off|byte)_", "", label)


def mrtc(module):
    """Registrations: calls of one constructor with a class-name string as the 2nd argument."""
    lines, data, bodies = load_c(module)
    calls = [(i, m) for i, line in enumerate(lines) for m in [REG_CALL.search(line)]
             if m and "__thiscall" not in line and m.group(3) in data]
    if not calls:
        return []
    regfn = Counter(m.group(1) for _, m in calls).most_common(1)[0][0]
    getters = {}
    for ea, body in bodies.items():
        if len(body) >= 5 and body[1].endswith("()") and body[2] == "{" and body[4] == "}":
            r = GETTER_RET.match(body[3])
            if r:
                getters["sub_" + ea] = r.group(1)
    rows = []
    for i, m in calls:
        if m.group(1) != regfn:
            continue
        _, rec, name, size, flags, create, parent = m.groups()
        if parent == "v0":
            for k in range(i - 1, max(i - 8, 0), -1):
                g = GETTER_CALL.match(lines[k])
                if g:
                    parent = getters.get(g.group(1), g.group(1))
                    break
        statics = []
        for line in lines[i + 1:i + 17]:
            s = STATIC.match(line)
            if not s:
                break
            statics.append(s.group(1))
        rows.append([norm(rec), data[name], int(size), int(flags), create, norm(parent), statics])
    names = {r[0]: r[1] for r in rows}
    for r in rows:
        r[5] = names.get(r[5], r[5])
    return rows


def rtti(module):
    """Base class arrays (??_R2) from the listing: [(class, [bases in order])]."""
    rows, cur = [], None
    with open(path(module, "ida", ".asm"), encoding="latin-1") as f:
        for line in f:
            line = line.rstrip("\r\n")
            m = R2.match(line)
            if m:
                cur = (m.group(1), [])
                rows.append(cur)
                continue
            if cur is not None:
                d = DD.match(line)
                if d:
                    r1 = R1.match(d.group(1))
                    cur[1].append(r1.group(1) if r1 else d.group(1))
                else:
                    cur = None
    return rows


def module_dword(module):
    """Reads dwords by virtual address from the module copy next to our batch export, or None."""
    base = module if module.lower().endswith((".dll", ".exe")) else module + ".dll"
    p = os.path.join(ROOT, "work", "ida", base)
    if not os.path.exists(p):
        return None
    with open(p, "rb") as f:
        data = f.read()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    nsec = struct.unpack_from("<H", data, pe + 6)[0]
    optsize = struct.unpack_from("<H", data, pe + 20)[0]
    image = struct.unpack_from("<I", data, pe + 24 + 28)[0]
    sections = [struct.unpack_from("<IIII", data, pe + 24 + optsize + 40 * i + 8) for i in range(nsec)]

    def dword(va):
        rva = va - image
        for vsize, vaddr, rawsize, rawptr in sections:
            if vaddr <= rva < vaddr + max(vsize, rawsize) and rva - vaddr + 4 <= rawsize:
                return struct.unpack_from("<I", data, rawptr + rva - vaddr)[0]
        return None

    return dword


def primary_vtables(module):
    """Class -> slots of its primary vtable. The TSV lists vtables by address, and with multiple
    inheritance a secondary one comes first; the primary is the one whose RTTI locator (the dword
    before the vtable) has offset 0. Without the module copy the longest vtable is taken."""
    dword = module_dword(module)
    best = {}
    with open(path(module, os.path.join("work", "ida"), ".vtables.tsv"), encoding="utf-8") as f:
        for line in f:
            ea, cls, slots = line.rstrip("\n").split("\t")
            slots = slots.split()
            col = dword(int(ea, 16) - 4) if dword else None
            primary = col is None or dword(col + 4) == 0
            key = (primary, len(slots))
            if cls not in best or key > best[cls][0]:
                best[cls] = (key, slots)
    return {cls: slots for cls, (_, slots) in best.items()}


def tree(module, root, prefix):
    size = {r[1]: r[2] for r in mrtc(module)}
    kids = defaultdict(list)
    for cls, bases in rtti(module):
        if bases:
            kids[bases[0]].append(cls)

    def show(c, depth):
        name = c[len(prefix):] if prefix and c.startswith(prefix) and c != root else c
        print("  " * depth + f"- {name}" + (f" ({size[c]})" if c in size else ""))
        for k in sorted(kids.get(c, []), key=lambda x: (not kids.get(x), x)):
            show(k, depth + 1)

    show(root, 0)


def slot(module, root, index, with_callees):
    _, data, bodies = load_c(module)
    base = {cls: bases[0] for cls, bases in rtti(module) if bases}
    vt = primary_vtables(module)

    def chain(c):
        out = []
        while c and c not in out:
            out.append(c)
            c = base.get(c)
        return out

    for cls in sorted(vt, key=lambda c: (len(chain(c)), c)):
        if root not in chain(cls) or len(vt[cls]) <= index:
            continue
        p = base.get(cls)
        own = vt[cls][index]
        if cls != root and p in vt and len(vt[p]) > index and vt[p][index] == own:
            continue
        strs, cases, calls = [], [], []
        for line in bodies.get(own, []):
            for r in REF.findall(line):
                if r in data and data[r] not in strs:
                    strs.append(data[r])
            c = CASE.match(line)
            if c:
                cases.append(c.group(1))
            calls += [x for x in CALL.findall(line) if x not in calls]
        print(f"== {cls} < {' < '.join(chain(cls)[1:4])}  {own}  lines={len(bodies.get(own, []))}")
        if strs:
            print("   strings: " + " | ".join(strs))
        if cases:
            print("   cases: " + " ".join(cases))
        if with_callees and calls:
            print("   calls: " + " ".join(calls))


def method_names(module):
    """Function address -> method names found in the strings it uses (our export's strings.tsv)."""
    names = defaultdict(set)
    with open(path(module, os.path.join("work", "ida"), ".strings.tsv"), encoding="utf-8") as f:
        for line in f:
            parts = line.rstrip("\n").split("\t", 2)
            if len(parts) < 3:
                continue
            m = QUALIFIED.search(parts[2])
            name = (m.group(1) or m.group(3)) + "::" + (m.group(2) or m.group(4)) if m else (
                parts[2] if SCOPE.match(parts[2]) else None)
            if name:
                for user in parts[1].split(","):
                    if user and not user.startswith("d"):      # d = a data reference
                        names[user].add(name)
    return names


def count_calls(module, offset):
    """Call sites per vtable byte offset through the pointer at byte OFFSET of an object:
    `(**((_DWORD **)x + OFFSET/4) + n))(*((_DWORD *)x + OFFSET/4), …`, the same with
    `(x + OFFSET)`, and through a local that holds the pointer."""
    base = module if module.lower().endswith((".dll", ".exe")) else module + ".dll"
    ours = os.path.join(ROOT, "work", "ida", base + ".c")
    with open(ours if os.path.exists(ours) else path(module, "ida", ".c"), encoding="latin-1") as f:
        text = f.read()
    field = r"\*\(\(_DWORD \*\)\w+ \+ %d\)|\*\(_DWORD \*\)\(\w+ \+ %d\)" % (offset // 4, offset)
    direct = re.compile(r"\+ (\d+)\)\)\( ?(?:%s)" % field)
    local = re.compile(r"(\w+) = (?:%s);" % field)
    counts = Counter()
    starts = [m.start() for m in BODY_HEADER.finditer(text)] + [len(text)]
    for a, b in zip(starts, starts[1:]):
        body = re.sub(r"\s+", " ", text[a:b])
        counts.update(int(n) for n in direct.findall(body))
        for v in set(local.findall(body)):
            v = re.escape(v)
            counts.update(int(n) for n in re.findall(r"\(\*\(_DWORD \*\)%s \+ (\d+)\)\)\( ?%s\b" % (v, v), body))
    return counts


def vtable(module, cls, calls):
    vt = primary_vtables(module)
    if cls not in vt:
        sys.exit(f"no vtable for {cls}")
    base = {c: bases[0] for c, bases in rtti(module) if bases}
    chain = [cls]
    while chain[-1] in base and base[chain[-1]] not in chain:
        chain.append(base[chain[-1]])
    sizes = {}
    with open(path(module, os.path.join("work", "ida"), ".funcs.tsv"), encoding="utf-8") as f:
        for line in f:
            ea, size, _ = line.rstrip("\n").split("\t")
            sizes[ea] = int(size)
    names = method_names(module)
    counts = count_calls(*calls) if calls else None
    for i, ea in enumerate(vt[cls]):
        owner = next(c for c in reversed(chain) if c == cls or (len(vt.get(c, [])) > i and vt[c][i] == ea))
        row = [str(i), f"+{4 * i}", ea, str(sizes.get(ea, 0)), owner]
        if counts is not None:
            row.append(str(counts.get(4 * i, 0)))
        row.append(", ".join(sorted(names.get(ea, ()))))
        print("\t".join(row))


def main(argv):
    if len(argv) < 2:
        sys.exit(__doc__)
    module, cmd = argv[0], argv[1]
    if cmd == "mrtc":
        for rec, name, size, flags, create, parent, statics in mrtc(module):
            print(f"{rec}\t{name}\t{size}\t{flags}\t{create}\t{parent}\t{len(statics)}\t{' '.join(statics)}")
    elif cmd == "rtti":
        for cls, bases in rtti(module):
            print(f"{cls}\t{bases[0] if bases else ''}\t{' > '.join(bases)}")
    elif cmd == "tree" and len(argv) > 2:
        tree(module, argv[2], argv[3] if len(argv) > 3 else "")
    elif cmd == "slot" and len(argv) > 3:
        slot(module, argv[2], int(argv[3]), "--callees" in argv)
    elif cmd == "vtable" and len(argv) > 2:
        k = argv.index("--calls") if "--calls" in argv else None
        vtable(module, argv[2], (argv[k + 1], int(argv[k + 2])) if k else None)
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main(sys.argv[1:])
