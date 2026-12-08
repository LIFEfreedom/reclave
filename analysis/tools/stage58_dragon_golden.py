"""Эталоны диапазона/оценки Dragon из GC:100943D0/100942B0, FPCW=0x27F.

Запуск из корня: python analysis/tools/stage58_dragon_golden.py.
Подменены связанное ядро, RPG wait и диапазоны предмета; формулы исполняет DLL.
Игнорируемый стенд GCEmu и оригинальная DLL находятся в analysis/work/.
"""
import hashlib
import json
import math
import random
import struct
import sys
from pathlib import Path

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu, GC_DLL  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ECX, UC_X86_REG_EDX, UC_X86_REG_ESP  # noqa: E402


def f32(value):
    return struct.unpack('<f', struct.pack('<f', value))[0]


e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
target = e.make_object(vt_name='target')
weapon = e.alloc(100)
vt = e.make_vtable('weapon', 21)
e.wr(weapon, vt)
e.wr(weapon + 8, core)
e.wr(weapon + 12, e.alloc(100))
e.wr(core + 544, owner)
e.vt_handle('core', 73, lambda emu: (1, 4), argc=1)
e.vt_direct(vt, 12, 0x100943D0)
e.vt_direct(vt, 16, 0x1008F030)
wait = 0
e.hook_fn(0x100A7710, lambda emu: int(wait))
rng = random.Random(0x5804)
records = []
cases = [[x, 0, 0] for x in [0, .001, 999.999, 1000, 1000.001, 1599.999, 1600, 1600.001]]
cases += [[500 * math.cos(a), 500 * math.sin(a), z] for a in [0, .1, .45, .451, .7, 1, math.pi]
          for z in [0, 80, -80]]
cases += [[rng.uniform(-1800, 1800) for _ in range(3)] for _ in range(50)]
for kind in [18, 19]:
    e.wrf(weapon + 52, 1000 if kind == 18 else 1600)
    e.vt_direct(vt, 17, 0x1008F040 if kind == 18 else 0x1008F050)
    for delta in cases:
        delta = [f32(n) for n in delta]
        for forward in [[1, 0, 0], [.9, .4358899, .3], [-1, 0, 0]]:
            forward = [f32(n) for n in forward]
            e.wrvec(owner + 168, forward)
            e.wrvec(owner + 216, [0, 0, 0])
            e.wrvec(target + 216, delta)
            in_range = bool(e.call(0x100943D0, weapon, [target]) & 255)
            for wait, cooldown in [(0, 0), (1, 0), (0, 2)]:
                e.wr(weapon + 56, cooldown)
                rating = e.call(0x100942B0, weapon, [target])
                records.append(dict(weapon=kind, forward=forward, delta=delta, wait=wait,
                                    cooldown=cooldown, inRange=in_range, rating=rating))
behaviour = e.alloc(0x88)
server = e.make_object(vt_name='server')
rail = e.make_object(vt_name='rail')
e.wr(core + 564, server)
e.wr(behaviour + 8, core)
e.wr(behaviour + 72, 1)
e.vt_handle('server', 167, lambda emu: (rail, 4), argc=1)
e.hook_fn(0x10092140, lambda emu: weapon)
e.hook_fn(0x1017863D, lambda emu: 0)  # RTTI handler excluded; gate still uses the current weapon.


def own_position(emu):
    output = emu.uc.reg_read(UC_X86_REG_ECX)
    obj = emu.uc.reg_read(UC_X86_REG_EDX)
    emu.wrvec(output, emu.rdvec(obj + 216))
    return output


e.hook_fn(0x100A1FE0, own_position, argc=0, fastcall=True)
gate_hit = False


def rating_gate(emu):
    global gate_hit
    gate_hit = True
    return (0, 4)


e.vt_handle('weapon', 8, rating_gate, argc=1)
gates = []
gate_cases = [[500 * math.cos(a), 500 * math.sin(a), 500 * math.tan(p * math.tau)]
              for a in [0, .79, .795, .8, 1.2, math.pi] for p in [-.201, -.2, -.199, 0, .049, .05, .051]]
gate_cases += [[rng.uniform(-1200, 1200) for _ in range(3)] for _ in range(50)]
for delta in gate_cases:
    delta = [f32(n) for n in delta]
    for forward in [[1, 0, 0], [.7, .7141428, .4], [-1, 0, 0]]:
        forward = [f32(n) for n in forward]
        e.wrvec(rail + 168, forward)
        e.wrvec(owner + 216, [0, 0, 0])
        e.wrvec(target + 216, delta)
        e.wr(behaviour + 84, 999)
        gate_hit = False
        e.call(0x1006FE20, behaviour, [target])
        gates.append(dict(forward=forward, delta=delta, allowed=gate_hit))
e.vt_handle('weapon', 8, lambda emu: (33, 4), argc=1)
fire_count = 0
look = None


def fire(emu):
    global fire_count
    fire_count += 1
    return (1, 4)


def turn(emu):
    global look
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    look = [emu.rdf(esp + 8), emu.rdf(esp + 4)]  # Pitch, yaw: native slot60 arguments are yaw, pitch.
    return (1, 12)


e.vt_handle('core', 41, fire, argc=1)
e.vt_handle('core', 60, turn, argc=3)
aims = []
for delta in [[500, 20, -100], [500, -20, 20], [200, 100, 0], [1600, 0, -500]]:
    for seed in [1, 10, 47, 0x581]:
        for blocked, aimed in [(True, False), (True, True), (False, False), (False, True)]:
            e.wrvec(rail + 168, [1, 0, 0])
            e.wrvec(owner + 216, [0, 0, 0])
            e.wrvec(target + 216, delta)
            e.wrb(behaviour + 120, blocked)
            e.wrb(behaviour + 121, aimed)
            e.wr(behaviour + 80, 0)
            e.wr(behaviour + 84, 999)
            e.rand_seed = seed
            e.rand_draws.clear()
            fire_count = 0
            look = None
            e.call(0x1006FE20, behaviour, [target])
            jittered = [f32(n + draw * .000030518509 * 32 - 16) for n, draw in zip(delta, e.rand_draws)]
            aims.append(dict(delta=delta, seed=seed, blocked=blocked, aimed=aimed, point=jittered, look=look,
                             fires=fire_count, afterAimed=bool(e.rdb(behaviour + 121)), turnPause=e.rdi(behaviour + 80)))
out = Path('tests/Reclave.Engine.Tests/Fixtures/Dragon.json')
e.wr(core + 1796, e.make_vtable('move', 1))
move_free = True
e.vt_handle('move', 0, lambda emu: int(move_free))
messages = []
placed = None
query_time = None
path_time = .5
next_matrix = None


def eye(emu):
    output = emu.rd(emu.uc.reg_read(UC_X86_REG_ESP) + 4)
    emu.wrvec(output, emu.rdvec(owner + 216))
    return (output, 4)


def send(emu):
    global query_time
    msg = emu.rd(emu.uc.reg_read(UC_X86_REG_ESP) + 4)
    code = emu.rd(msg)
    messages.append(code)
    if code == 0x210:
        emu.wrf(emu.rd(msg + 40), path_time)
    elif code == 0x204:
        query_time = emu.rdf(emu.rd(msg + 4))
        output = emu.rd(msg + 8)
        for i, value in enumerate(next_matrix):
            emu.wrf(output + 4 * i, value)
    return (1, 8)


def place(emu):
    global placed
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    placed = list(emu.rdvec(emu.rd(esp + 8)))
    return (1, 8)


e.vt_handle('core', 14, eye, argc=1)
e.vt_handle('server', 194, send, argc=2)
e.vt_handle('server', 40, place, argc=2)
rails = []
for origin in [[0, 0, 80], [100, 200, 300]]:
    for forward in [[1, 0, 0], [.8, .6, 0], [.6, .6, .5291503], [-.8, .6, 0]]:
        next_matrix = [*forward, 0, 0, 1, 0, 0, 0, 0, 1, 0, 500, 600, 700, 1]
        for move_free in [False, True]:
            for pause in [0, 20]:
                e.wrvec(owner + 216, origin)
                e.wr(behaviour + 80, pause)
                e.wr(behaviour + 72, 1)
                messages = []
                placed = look = query_time = None
                e.call(0x10070230, behaviour, [])
                rails.append(dict(origin=origin, forward=[f32(n) for n in forward], moveFree=move_free,
                                  pause=pause, messages=messages, placed=placed, look=look, queryTime=query_time))
payload = dict(source='GameClasses.dll', sha256=hashlib.sha256(Path(GC_DLL).read_bytes()).hexdigest(),
               fpcw='0x27F', weapons=records, gates=gates, aims=aims, rails=rails)
out.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f'{len(records)} weapon + {len(gates)} gate + {len(aims)} aim + {len(rails)} rail samples; sha256={hashlib.sha256(out.read_bytes()).hexdigest()}')
