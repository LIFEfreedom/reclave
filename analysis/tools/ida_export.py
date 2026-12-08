"""IDAPython: export a module for text search (run by idat in batch mode).

    idat -A -L<log> -S"ida_export.py <out_dir>" <module.dll>

Writes into <out_dir> (keep it under analysis/work/, it is derived from the original):
  <module>.c          Hex-Rays pseudocode of every function
  <module>.funcs.tsv  address, size, name
  <module>.strings.tsv  string address, users (function addresses), text
  <module>.vtables.tsv  vtable address, class (from MSVC RTTI), slot addresses
"""

import os
import sys

import ida_auto
import ida_bytes
import ida_funcs
import ida_hexrays
import ida_name
import ida_nalt
import ida_pro
import ida_segment
import idautils
import idc


def out_path(out_dir, suffix):
    base = os.path.splitext(ida_nalt.get_root_filename())[0]
    return os.path.join(out_dir, base + suffix)


def export_funcs(out_dir):
    with open(out_path(out_dir, ".dll.funcs.tsv"), "w", encoding="utf-8") as f:
        for ea in idautils.Functions():
            fn = ida_funcs.get_func(ea)
            f.write(f"{ea:08X}\t{fn.end_ea - fn.start_ea}\t{idc.get_func_name(ea)}\n")


def export_strings(out_dir):
    with open(out_path(out_dir, ".dll.strings.tsv"), "w", encoding="utf-8") as f:
        for s in idautils.Strings():
            users = set()
            for x in idautils.XrefsTo(s.ea):
                fn = ida_funcs.get_func(x.frm)
                users.add(f"{fn.start_ea:08X}" if fn else f"d{x.frm:08X}")
            text = str(s).replace("\t", "\\t").replace("\n", "\\n").replace("\r", "\\r")
            f.write(f"{s.ea:08X}\t{','.join(sorted(users))}\t{text}\n")


def read_cstr(ea):
    out = bytearray()
    while len(out) < 512:
        b = ida_bytes.get_byte(ea + len(out))
        if b == 0:
            break
        out.append(b)
    return out.decode("latin-1")


def export_vtables(out_dir):
    """MSVC RTTI: vtable[-1] -> CompleteObjectLocator -> TypeDescriptor (name at +8)."""
    rdata = [s for s in (ida_segment.getnseg(i) for i in range(ida_segment.get_segm_qty()))
             if s and ida_segment.get_segm_name(s) in (".rdata", ".data")]
    text = ida_segment.get_segm_by_name(".text")
    rows = []
    for seg in rdata:
        ea = seg.start_ea
        while ea + 8 <= seg.end_ea:
            col = ida_bytes.get_dword(ea)
            first = ida_bytes.get_dword(ea + 4)
            if text and text.start_ea <= first < text.end_ea and ida_bytes.get_dword(col) == 0:
                td = ida_bytes.get_dword(col + 12)
                name = read_cstr(td + 8) if td else ""
                if name.startswith(".?AV") or name.startswith(".?AU"):
                    slots = []
                    p = ea + 4
                    while True:
                        v = ida_bytes.get_dword(p)
                        if not (text.start_ea <= v < text.end_ea):
                            break
                        if p != ea + 4 and ida_bytes.has_xref(ida_bytes.get_flags(p)):
                            break
                        slots.append(v)
                        p += 4
                    cls = name[4:].split("@@")[0]
                    rows.append((ea + 4, cls, slots))
                    offset = ida_bytes.get_dword(col + 4)
                    vt_name = f"vt_{cls}" if offset == 0 else f"vt_{cls}_{offset:X}"
                    ida_name.set_name(ea + 4, vt_name, ida_name.SN_NOWARN | ida_name.SN_FORCE)
                    for i, v in enumerate(slots):
                        cur = idc.get_func_name(v)
                        if cur.startswith("sub_"):
                            ida_name.set_name(v, f"{cls}__v{i:02X}_{v:08X}",
                                              ida_name.SN_NOWARN | ida_name.SN_FORCE)
            ea += 4
    with open(out_path(out_dir, ".dll.vtables.tsv"), "w", encoding="utf-8") as f:
        for ea, cls, slots in rows:
            f.write(f"{ea:08X}\t{cls}\t{' '.join(f'{v:08X}' for v in slots)}\n")


def export_pseudocode(out_dir):
    if not ida_hexrays.init_hexrays_plugin():
        print("ida_export: no decompiler")
        return
    with open(out_path(out_dir, ".dll.c"), "w", encoding="utf-8") as f:
        for ea in idautils.Functions():
            name = idc.get_func_name(ea)
            try:
                cf = ida_hexrays.decompile(ea)
                f.write(f"// ==== {ea:08X} {name}\n{cf}\n\n")
            except Exception as e:  # noqa: BLE001 - keep going over bad functions
                f.write(f"// ==== {ea:08X} {name} FAILED: {e}\n\n")


def main():
    out_dir = idc.ARGV[1] if len(idc.ARGV) > 1 else os.getcwd()
    os.makedirs(out_dir, exist_ok=True)
    ida_auto.auto_wait()
    export_vtables(out_dir)
    ida_auto.auto_wait()
    export_funcs(out_dir)
    export_strings(out_dir)
    export_pseudocode(out_dir)
    print("ida_export: done")


main()
ida_pro.qexit(0)
