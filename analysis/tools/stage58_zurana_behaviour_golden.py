"""Захват и выход из жидкости: настоящие GC:10077570/10077640/100770F0, x87 0x27F."""
import hashlib
import json
import struct
import sys
from pathlib import Path

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ECX, UC_X86_REG_EDX, UC_X86_REG_ESP  # noqa: E402

e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
server = e.make_object(vt_name='server')
targets = [e.make_object(vt_name='target') for _ in range(2)]
behaviour = e.alloc(256)
e.wr(behaviour + 8, core)
e.wr(core + 544, owner)
e.wr(core + 564, server)
e.wrvec(owner + 216, [0, 0, 0])
for index, target in enumerate(targets, 10):
    e.wr(target + 312, index)
e.place_list(core, 1044, 20, [e.kb_record(core, i) for i in [10, 11]])


def arg(n):
    return e.rd(e.uc.reg_read(UC_X86_REG_ESP) + 4 + n * 4)


def position(emu):
    output = emu.uc.reg_read(UC_X86_REG_ECX)
    target = emu.uc.reg_read(UC_X86_REG_EDX)
    emu.wrvec(output, emu.rdvec(target + 216))
    return (output, 0)


e.hook_fn(0x100A2D10, lambda emu: (targets[arg(0) - 10], 4), argc=1)
e.hook_fn(0x100A2250, position, argc=0, fastcall=True)
samples = []
for state in [0, 1, 3]:
    for distance in [0, 47.999, 48, 48.001, 51.999, 52, 52.001, 399.999, 400, 400.001]:
        for axis in range(3):
            delta = [0, 0, 0]; delta[axis] = distance
            e.wrvec(targets[0] + 216, delta)
            delta = list(e.rdvec(targets[0] + 216))
            e.wrvec(targets[1] + 216, [1000, 0, 0])
            e.uc.mem_write(behaviour + 72, bytes([state]))
            grab = e.call(0x10077570, behaviour, [0, 0, 0])
            start = e.call(0x10077640, behaviour, []) & 255
            samples.append(dict(state=state, delta=delta, grab=grab, start=start))

velocity = []
e.vt_handle('core', 35, lambda emu: (1, 8), argc=2)
e.vt_handle('server', 46, lambda emu: (velocity.append(list(emu.rdvec(arg(1)))) or 1, 8), argc=2)
e.vt_handle('server', 59, lambda emu: (0x20, 8), argc=2)
e.hook_fn(0x1008C050, lambda emu: (0, 0), argc=0)
liquid = []
e.wr(core + 1120, 1)
for distance in [0, 1.999, 2, 2.001, 3, 10]:
    for axis in range(3):
        delta = [0, 0, 0]; delta[axis] = distance
        e.wrvec(owner + 280, delta)
        delta = list(e.rdvec(owner + 280))
        e.wr(behaviour + 68, 4)
        velocity.clear()
        e.call(0x100770F0, behaviour, [])
        liquid.append(dict(delta=delta, velocity=list(velocity)))

client_data = e.alloc(1800)
e.hook_fn(0x10146170, lambda emu: (client_data, 0), argc=0)


def look_angle(emu):
    output = emu.uc.reg_read(UC_X86_REG_ECX)
    emu.wrvec(output, [0, 0, look])
    return (output, 0)


e.hook_fn(0x100A3350, look_angle, argc=0, fastcall=True)
body_heading = []
for body in [-2, -.75, -.5, -.25, 0, .25, .5, .75, 2]:
    for look in [-.51, -.5, -.49, 0, .49, .5, .51, 2]:
        for factor in [.1, .3]:
            # Входы сохраняются как float; результат получен исполнением x87-кода DLL.
            body, look, factor = [struct.unpack('<f', struct.pack('<f', value))[0] for value in [body, look, factor]]
            e.wrf(client_data + 1600, body)
            e.call(0x100A7610, core, [struct.unpack('<I', struct.pack('<f', factor))[0]])
            body_heading.append(dict(body=body, look=look, factor=factor, result=e.rdf(client_data + 1600)))

output = Path('tests/Reclave.Engine.Tests/Fixtures/ZuranaBehaviour.json')
data = (json.dumps(dict(functions=['GC:10077570', 'GC:10077640', 'GC:100770F0', 'GC:100A7610'], fpcw='0x27F', grabs=samples, liquid=liquid, bodyHeading=body_heading), separators=(',', ':')) + '\n').encode()
output.write_bytes(data)
print(f'{len(samples) + len(liquid) + len(body_heading)} native cases; sha256={hashlib.sha256(data).hexdigest()}')
