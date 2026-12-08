"""Эталоны DurzuSpawn из исходной DLL, FPCW=0x27F; службы мира подменены.

Запуск из корня: python analysis/tools/stage58_durzu_golden.py.
"""
import hashlib
import json
import math
import random
import struct
import sys
from pathlib import Path

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ECX, UC_X86_REG_EDX, UC_X86_REG_ESP  # noqa: E402

e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
boss = e.make_object(vt_name='boss')
server = e.make_object(vt_name='server')
attacker = e.make_object(vt_name='attacker')
rpg = e.alloc(0x400)
item = e.alloc(0x400)
e.wr(core + 544, owner)
e.wr(core + 564, server)
e.wr(owner + 312, 1)
e.wr(boss + 312, 2)
e.vt_handle('core', 73, lambda emu: (1, 4), argc=1)


def arg(n):
    return e.rd(e.uc.reg_read(UC_X86_REG_ESP) + 4 + 4 * n)


def position(emu):
    output = emu.uc.reg_read(UC_X86_REG_ECX)
    obj = emu.uc.reg_read(UC_X86_REG_EDX)
    emu.wrvec(output, emu.rdvec(obj + 216))
    return output


e.hook_fn(0x100A2250, position, argc=0, fastcall=True)
e.hook_fn(0x100A0B10, lambda emu: (boss if arg(0) == 2 else attacker if arg(0) == 3 else 0, 4), argc=1)
e.hook_fn(0x10081AA0, lambda emu: 2)
e.hook_fn(0x100B4740, lambda emu: (1, 4), argc=1)
e.hook_fn(0x100AC1B0, lambda emu: (0, 12), argc=3)
e.hook_fn(0x10152020, lambda emu: rpg)
e.hook_fn(0x100CE1F0, lambda emu: (item, 4), argc=1)
e.hook_fn(0x10146170, lambda emu: e.alloc(0xC00))
e.hook_fn(0x1009F170, lambda emu: 0)
e.hook_fn(0x1009EC00, lambda emu: (0, 8), argc=2)
e.vt_handle('owner', 25, lambda emu: (5, 4), argc=1)
e.vt_handle('server', 194, lambda emu: (1, 8), argc=2)
e.vt_handle('server', 59, lambda emu: (0x100, 8), argc=2)
e.vt_handle('server', 184, lambda emu: (1, 4), argc=1)
e.vt_handle('server', 181, lambda emu: (1, 4), argc=1)
e.vt_handle('server', 46, lambda emu: (1, 8), argc=2)
e.wr(core + 2664, e.make_vtable('empty', 32))
e.wr(core + 2672, e.rd(core + 2664))
e.hook_fn(0x10005C8A, lambda emu: (0, 8), argc=2)
e.hook_fn(0x10004E3A, lambda emu: 0, argc=0, fastcall=True)  # Пустые имена эффектов.
e.hook_fn(0x10005C9A, lambda emu: 0, argc=0, fastcall=True)

damaged = 0


def damage_data(emu):
    global damaged
    damaged = arg(0)
    return (emu.uc.reg_read(UC_X86_REG_ECX), 36)


e.hook_fn(0x10015560, damage_data, argc=9)
e.hook_fn(0x100157F0, lambda emu: (1, 12), argc=3)
rng = random.Random(0x5805)
blast = []
for delta in [[n, 0, 0] for n in [0, 50, 100, 100.001, 199.999, 200, 250, 399.99, 400, 500]] + [[rng.uniform(-400, 400) for _ in range(3)] for _ in range(90)]:
    e.wrvec(owner + 216, [0, 0, 0]); e.wrvec(boss + 216, delta); e.wr(core + 2660, 2)
    damaged = 0
    e.call(0x10083C10, core, [])
    blast.append(dict(delta=e.rdvec(boss + 216), damage=damaged))

flight = []
for velocity in [[20, 0, 0], [10, 10, 0], [3, 4, 5], [0, -20, 0]]:
    for delta in [[500 * math.cos(a), 500 * math.sin(a), z] for a in [0, .1, .4, .45, .46, 1, 2] for z in [0, 10, 200]]:
        e.wr(core + 2640, 1); e.wr(core + 2660, 2)
        e.wrvec(core + 2644, velocity)
        e.wrvec(owner + 216, [0, 0, 0]); e.wrvec(owner + 280, [-1, 0, 0])
        e.wrvec(boss + 216, delta)
        e.call(0x10083E30, core, [0])
        flight.append(dict(velocity=velocity, delta=e.rdvec(boss + 216), result=e.rdvec(core + 2644)))

freeze = []
for cold in [False, True]:
    for equipped_cold in [False, True]:
        for frozen in [False, True]:
            for forward in [[1, 0, 0], [0, 1, 0], [.6, .8, .4]]:
                e.uc.mem_write(core + 2640, bytes(44))
                e.uc.mem_write(core + 2680, bytes([int(frozen)]))
                e.wr(core + 2500, 600); e.wrf(core + 2656, 20)
                e.wr(core + 2664, e.make_vtable('empty', 32)); e.wr(core + 2672, e.rd(core + 2664))
                e.wr(item + 352, 2 if equipped_cold else 0)
                e.wrvec(attacker + 168, forward); e.wrvec(attacker + 216, [-50, 0, 0]); e.wrvec(owner + 216, [0, 0, 0])
                e.call(0x100837B0, core, [3, 0, 2 if cold else 1])
                freeze.append(dict(cold=cold, equippedCold=equipped_cold, frozenBefore=frozen,
                                   forward=forward, frozen=bool(e.uc.mem_read(core + 2680, 1)[0]),
                                   flying=bool(e.uc.mem_read(core + 2640, 1)[0]), life=e.rdi(core + 2500), velocity=e.rdvec(core + 2644)))

boss_cold = []
for phase in [0, 1, 2, 4]:
    for cold in [False, True]:
        for equipped_cold in [False, True]:
            e.wr(core + 2640, phase); e.wr(item + 352, 2 if equipped_cold else 0)
            e.call(0x10080E00, core, [3, 0, 2 if cold else 1])
            boss_cold.append(dict(phase=phase, cold=cold, equippedCold=equipped_cold, result=e.rd(core + 2640), wait=e.rdi(core + 2648)))

quake = []
weapon = e.alloc(0x100)
e.wr(weapon, e.make_vtable('quake', 25)); e.wr(weapon + 8, core); e.wr(weapon + 12, item)
wait = False
e.hook_fn(0x100A7710, lambda emu: int(wait))
e.vt_handle('quake', 16, lambda emu: ('st0d', 600., 4), argc=1)
e.vt_handle('quake', 17, lambda emu: ('st0d', 256., 4), argc=1)
for delta in [[n, 0, 0] for n in [-700, -600, -500, -300, -256, -255.999, 0, 255.999, 256, 599.999, 600, 700]] + [[rng.uniform(-650, 650) for _ in range(3)] for _ in range(50)]:
    for forward in [[1, 0, 0], [0, 1, 0], [-1, 0, 0]]:
        for wait in [False, True]:
            e.wrvec(owner + 216, [0, 0, 0]); e.wrvec(owner + 168, forward); e.wrvec(boss + 216, delta)
            rating = e.call(0x10093290, weapon, [boss])
            quake.append(dict(delta=e.rdvec(boss + 216), forward=forward, wait=wait, rating=rating))

liquid = []
behaviour = e.alloc(0x100)
e.wr(behaviour + 8, core)
e.wr(core + 1796, e.make_vtable('durzu_move', 8))
e.vt_handle('durzu_move', 0, lambda emu: 0)
stopped = False
started = 0
checks = 0
launched = False


def stop_move(emu):
    global stopped
    stopped = True
    return (0, 12)


def animation_message(emu):
    global started
    started = emu.rd(arg(0) + 4)
    return (5, 4)


def medium(emu):
    global checks
    checks += 1
    return (0x100, 8)


def velocity(emu):
    global launched
    launched = emu.rdvec(arg(1)) == (0., 0., 50.)
    return (1, 8)


e.hook_fn(0x1008BFF0, stop_move, argc=3)
e.vt_handle('owner', 25, animation_message, argc=1)
e.vt_handle('server', 59, medium, argc=2)
e.vt_handle('server', 46, velocity, argc=2)
for animation in [0, 125, 126, 128, 129, 130, 131]:
    for remaining in [-10, -9, 0, 1, 2, 5]:
        for dz in [-2, 0, 2]:
            for dx in [0, 2]:
                for tick in [9, 10]:
                    e.wr(behaviour + 68, 1); e.wr(behaviour + 76, animation); e.wr(behaviour + 80, remaining)
                    e.wr(core + 1120, tick)
                    e.wrvec(owner + 216, [0, 0, 0]); e.wrvec(owner + 280, [-dx, 0, -dz])
                    stopped = launched = False; started = checks = 0
                    e.call(0x100711A0, behaviour, [])
                    liquid.append(dict(animation=animation, wait=remaining, position=[0, 0, 0], previous=[-dx, 0, -dz], tick=tick,
                                       result=e.rd(behaviour + 76), remaining=e.rdi(behaviour + 80), started=started,
                                       stopped=stopped, checkMedium=checks != 0, launched=launched))

# 10081510: остывание лавы — this+2644 и время поверхностей MODEL0 (cd+1820) по здоровью.
cooling = []
character = e.alloc(0xC00)
health_attribute = e.alloc(16)
max_attribute = e.alloc(16)
e.hook_fn(0x1014BC30, lambda emu: owner, argc=0, fastcall=True)
e.hook_fn(0x1005A2A0, lambda emu: health_attribute)
e.hook_fn(0x10084120, lambda emu: max_attribute)
e.hook_fn(0x10146170, lambda emu: character)
e.vt_handle('owner', 25, lambda emu: (5, 4), argc=1)
e.vt_handle('server', 194, lambda emu: (1, 8), argc=2)


def cool(phase, scale, health, maximum, immortal, time=0.):
    e.wr(core + 2640, phase); e.wrf(core + 2644, scale); e.wr(core + 2516, immortal); e.wr(core + 2648, 3)
    e.wrw(health_attribute + 2, health & 0xFFFF); e.wrw(max_attribute + 2, maximum & 0xFFFF)
    e.wrf(character + 1820, time); e.wr(character + 12, 0)
    e.call(0x10081510, core, [0])
    return dict(phase=phase, scale=struct.unpack('<I', struct.pack('<f', scale))[0], health=health, maximum=maximum,
                immortal=immortal, time=struct.unpack('<I', struct.pack('<f', time))[0],
                resultPhase=e.rd(core + 2640), resultScale=e.rd(core + 2644), resultTime=e.rd(character + 1820),
                dirty=(e.rd(character + 12) & 0x20) != 0)


# Бой целиком: 2 000 здоровья теряются ударами гномов, шкала догоняет по 0,001 за такт.
scale, time, health = 1., 0., 2000
for tick in range(700):
    if tick in (5, 120, 130, 400):
        health -= 500
    if tick == 600:
        health = 11
    if tick == 300:
        health += 200
    row = cool(0, scale, health, 2000, 1, time)
    cooling.append(row)
    scale = struct.unpack('<f', struct.pack('<I', row['resultScale']))[0]
    time = struct.unpack('<f', struct.pack('<I', row['resultTime']))[0]
    if row['resultPhase'] != 0:
        break
for phase in [0, 1, 2, 4]:
    for health in [10, 11, 12, 2000]:
        cooling.append(cool(phase, .85, health, 2000, 1, 1.5))
for _ in range(120):
    maximum = rng.choice([100, 1000, 2000, 2500])
    cooling.append(cool(0, rng.uniform(.6, 1.1), rng.randint(0, maximum), maximum, rng.choice([1, 99]), rng.choice([0., 3.])))

result = dict(source='GameClasses.dll, FPCW=0x27F; мир/выходные действия подменены', blast=blast, flight=flight, freeze=freeze, bossCold=boss_cold, quake=quake, liquid=liquid, cooling=cooling)
path = Path('tests/Reclave.Engine.Tests/Fixtures/Durzu.json')
path.write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f'{len(blast) + len(flight) + len(freeze) + len(boss_cold) + len(quake) + len(liquid) + len(cooling)} случаев, SHA-256 {hashlib.sha256(path.read_bytes()).hexdigest()}')
