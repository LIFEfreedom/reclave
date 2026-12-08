"""Эталоны движения Flyer/Dragon из GameClasses.dll при FPCW=0x27F.

Запуск из корня: python analysis/tools/stage58_flyer_golden.py.
Мир, устройства и выход MoveTowards подменены; формулы/ветки исполняет DLL.
Локальный стенд GCEmu и DLL находятся в игнорируемом analysis/work/.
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
from unicorn.x86_const import UC_X86_REG_ESP  # noqa: E402


def f32(value):
    return struct.unpack('<f', struct.pack('<f', value))[0]


def bits(value):
    return struct.unpack('<I', struct.pack('<f', value))[0]


e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
point = e.alloc(12)
e.wr(core + 544, owner)
e.wr(core + 1760, e.make_vtable('look', 1))
e.vt_handle('look', 0, lambda emu: 0)
e.wr(core + 1796, e.make_vtable('move', 1))
move_free = True
e.vt_handle('move', 0, lambda emu: int(move_free))
allowed = True
e.vt_handle('core', 73, lambda emu: (int(allowed), 4), argc=1)
e.vt_direct(e.rd(core), 12, 0x10084540)
e.vt_handle('core', 64, lambda emu: 0)
e.hook_fn(0x100A1610, lambda emu: (0, 16), argc=4)
limit = 7.0
e.hook_fn(0x100A06E0, lambda emu: ('st0f', limit, 0), argc=0)
movement = None
steering = None
move_speed = None


def output_move(emu):
    global movement
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    movement = list(emu.rdvec(esp + 4))
    return (1, 12)


def output_point(emu):
    global steering, move_speed
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    steering = list(emu.rdvec(emu.rd(esp + 4)))
    move_speed = emu.rdf(esp + 8)
    return (1, 8)


e.hook_fn(0x1008BFF0, output_move, argc=3)
e.vt_handle('core', 35, output_point, argc=2)
rng = random.Random(0x5802)
records = {'movement': [], 'steering': [], 'lifecycle': []}
origins_goals = [([0, 0, 80], p) for p in [[100, 0, 80], [-100, 0, 80], [0, 0, 180],
    [0, 0, -20], [100, 20, 81], [-100, 20, 81], [1, 1, 200], [1, 1, -200]]]
origins_goals += [([f32(rng.uniform(-500, 500)) for _ in range(3)],
    [f32(rng.uniform(-500, 500)) for _ in range(3)]) for _ in range(25)]
for origin, goal in origins_goals:
    for look in [[0, 0, 0], [0, .125, -.25], [0, -.2, .7]]:
        for speed in [-3, -1, 0, 3, 7, 20]:
            e.wrvec(owner + 216, origin)
            e.wrvec(point, goal)
            e.wrvec(core + 1784, look)
            e.call(0x100845F0, core, [point, bits(speed)])
            records['movement'].append(dict(origin=origin, goal=goal, look=look,
                speed=speed, limit=limit, expected=movement))

invalid = [f32(3.4028234663852886e38)] * 3
cases = [([0, 0, 80], [1, 0, 0], [x, y, z]) for x, y, z in
    [(100, 0, 80), (100, 19.8, 80), (100, 20, 80), (0, 100, 80), (1, 1, 80),
     (-100, 0, 80), (0, 0, 80), (0, 0, 200), (1, 1, 80.5), (1, 1, 79.5)]]
cases += [([f32(rng.uniform(-100, 100)) for _ in range(3)],
    [f32(rng.uniform(-8, 8)) for _ in range(3)],
    [f32(rng.uniform(-100, 100)) for _ in range(3)]) for _ in range(20)]
for origin, motion, goal in cases:
    for stationary in [False, True]:
        previous = origin if stationary else [f32(a - b) for a, b in zip(origin, motion)]
        forward = [1, 0, 0]
        for turns, side, tick in [(0, invalid, 1), (100, invalid, 99), (101, invalid, 101),
                                 (101, [0, 1, 0], 99), (101, [0, -1, 0], 101), (101, [0, 1, 0], 100)]:
            for speed in [1, 7]:
                e.wrvec(owner + 216, origin)
                e.wrvec(owner + 280, previous)
                e.wrvec(owner + 168, forward)
                e.wrvec(point, goal)
                e.wrvec(core + 1172, goal)
                e.wrvec(core + 2676, side)
                e.wrf(core + 2672, speed)
                e.wrf(core + 2640, f32(math.pi / 16))
                e.wr(core + 2668, turns)
                e.wr(core + 1120, tick)
                result = e.call(0x10085160, core, [point, bits(speed), 0]) & 255
                records['steering'].append(dict(origin=origin, previous=previous, forward=forward,
                    goal=goal, speed=speed, turn=f32(math.pi / 16), tick=tick, turns=turns, side=side,
                    result=bool(result), expected=steering, moveSpeed=move_speed,
                    afterTurns=e.rd(core + 2668), afterSide=list(e.rdvec(core + 2676))))

for allowed, move_free, fresh_goal, speed in [(a, m, g, s) for a in [False, True]
                                           for m in [False, True] for g in [False, True] for s in [1, 7]]:
    origin, goal = [0, 0, 80], [0, 100, 80]
    e.wrvec(owner + 216, origin)
    e.wrvec(owner + 280, [-1, 0, 80])
    e.wrvec(owner + 168, [1, 0, 0])
    e.wrvec(point, goal if fresh_goal else invalid)
    e.wrvec(core + 1172, [10, 100, 80])
    e.wrvec(core + 2676, [0, 1, 0])
    e.wrf(core + 2672, 7)
    e.wrf(core + 2640, f32(math.pi / 16))
    e.wr(core + 2668, 101)
    e.wr(core + 1120, 101)
    result = e.call(0x10085160, core, [point, bits(speed), 0]) & 255
    records['lifecycle'].append(dict(allowed=allowed, moveFree=move_free, freshGoal=fresh_goal,
        speed=speed, result=bool(result), afterSpeed=e.rdf(core + 2672),
        afterTurns=e.rd(core + 2668), afterSide=list(e.rdvec(core + 2676)),
        afterGoal=list(e.rdvec(core + 1172))))

result = dict(sourceSha256=hashlib.sha256(Path(GC_DLL).read_bytes()).hexdigest(), fpcw='0x27F',
    addresses=['100845F0', '10085160', '10084AC0', '10084540'], **records)
Path('tests/Reclave.Engine.Tests/Fixtures/Flyer.json').write_text(
    json.dumps(result, indent=2, allow_nan=False) + '\n', encoding='utf-8')
print(', '.join(f'{name}={len(items)}' for name, items in records.items()))
