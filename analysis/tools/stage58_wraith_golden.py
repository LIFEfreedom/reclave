"""Эталоны оригинального Wraith и RPG-перезарядки при игровом FPU 0x27F.

Запуск из корня с локальным GCEmu и GameClasses.dll:
  python analysis/tools/stage58_wraith_golden.py
Формулы и ветки выполняет DLL. Поиск объектов, RPG-запросы, инвентарный
контакт, взгляд и выходные действия подменены; полный мир не эмулируется.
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
target = e.make_object(vt_name='target')
server = e.make_object(vt_name='server')
cd = e.alloc(0x100)
e.place_list(cd, 28, 4, [bytes(4)] * 6)
inventory = e.rd(e.rd(cd + 32) + 24)
point = e.alloc(12)
e.wr(core + 544, owner)
e.wr(core + 564, server)
e.wr(owner + 312, 5)
e.wr(target + 312, 7)
e.wr(core + 1760, e.make_vtable('look', 1))
e.vt_handle('look', 0, lambda emu: 0)
e.hook_fn(0x100A0B10, lambda emu: (target, 4), argc=1)
e.hook_fn(0x10152020, lambda emu: cd, argc=0)
max_speed = 7.0
e.hook_fn(0x100A06E0, lambda emu: ('st0f', max_speed, 0), argc=0)
velocity = None


def set_velocity(emu):
    global velocity
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    velocity = list(emu.rdvec(emu.rd(esp + 8)))
    return (1, 8)


e.vt_handle('server', 44, set_velocity, argc=2)
e.wr(owner + 308, 0x10000000)
e.wr(core + 1796, e.make_vtable('move', 1))
e.vt_handle('move', 0, lambda emu: 1)
e.vt_handle('core', 73, lambda emu: (1, 4), argc=1)
e.vt_direct(e.rd(core), 12, 0x10085BE0)
move_point = None
move_speed = None


def move_to_point(emu):
    global move_point, move_speed
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    move_point = list(emu.rdvec(emu.rd(esp + 4)))
    move_speed = emu.rdf(esp + 8)
    return (1, 8)


e.vt_handle('core', 35, move_to_point, argc=2)
rng = random.Random(0x5801)
records = {'awareness': [], 'velocity': [], 'turn': [], 'halfSphere': [], 'randomFlight': [], 'approach': [], 'dive': [], 'kamikaze': [], 'reload': [], 'contactBox': []}
for distance in [0, 199.999, 200, 200.001]:
    for motion in [0, .09999, .1, .10001, 1, 3.99999, 4, 4.00001, 8]:
        for wait in [0, 1]:
            position = [f32(distance), 0, 0]
            previous = [f32(position[0] - motion), 0, 0]
            e.wrf(core + 1056, 200)
            e.wrvec(owner + 216, [0, 0, 0])
            e.wrvec(target + 216, position)
            e.wrvec(target + 280, previous)
            e.wrw(inventory + 22, wait)
            actual = bool(e.call(0x100860E0, core, [target]))
            records['awareness'].append(dict(position=position, previous=previous,
                                             range=200, wait=wait, expected=actual))

for origin, goal in [([0, 0, 0], [0, 0, 0]), ([10, -20, 80], [10, -20, 100]),
                     ([0, 0, 80], [100, 40, 120])] + [
    ([f32(rng.uniform(-500, 500)) for _ in range(3)],
     [f32(rng.uniform(-500, 500)) for _ in range(3)]) for _ in range(20)]:
    for speed in [-1, 0, 3, 7, 20]:
        e.wrvec(owner + 216, origin)
        e.wrvec(point, goal)
        e.call(0x10086720, core, [point, bits(speed)])
        records['velocity'].append(dict(origin=origin, goal=goal, speed=speed,
                                       limit=max_speed, expected=velocity))

turn_cases = [([0, 0, 0], [1, 0, 0], [x, y, z])
              for x, y, z in [(100, 0, 0), (100, 19.8, 0), (100, 20, 0),
                              (0, 100, 0), (1, 1, 0), (-100, 0, 0), (0, 0, 0)]]
turn_cases += [([0, 0, 0], [0, 0, 1], [-100, 0, 0]),
               ([0, 0, 0], [0, 1, 0], [0, -100, 0])]
turn_cases += [([f32(rng.uniform(-100, 100)) for _ in range(3)],
                [f32(rng.uniform(-8, 8)) for _ in range(3)],
                [f32(rng.uniform(-100, 100)) for _ in range(3)]) for _ in range(35)]
for origin, motion, goal, turn in [(o, m, g, f32(t)) for o, m, g in turn_cases
                                  for t in [3.141592653589793 / 16,
                                            137 * 3.141592653589793 / 3600,
                                            17 * 3.141592653589793 / 3600]]:
    for stationary in [False, True]:
        previous = origin if stationary else [f32(a - b) for a, b in zip(origin, motion)]
        forward = [1, 0, 0] if stationary else [0, 1, 0]
        e.wrvec(owner + 216, origin)
        e.wrvec(owner + 280, previous)
        e.wrvec(owner + 168, forward)
        e.wrvec(point, goal)
        e.wrf(core + 2640, turn)
        cone = bool(e.call(0x10086810, core, [point]) & 255)
        circle = bool(e.call(0x100869C0, core, [point, bits(7)]) & 255)
        center = list(e.rdvec(core + 2644)) if circle else None
        axis = list(e.rdvec(core + 2656)) if circle else None
        e.wrvec(core + 1172, [f32(3.4028234663852886e38)] * 3)
        e.wrf(core + 2672, -1)
        e.wr(core + 2668, 0)
        e.call(0x10086EB0, core, [point, bits(7), 0])
        first_speed = move_speed
        e.call(0x10086EB0, core, [point, bits(7), 0])
        records['turn'].append(dict(origin=origin, previous=previous, forward=forward,
                                   goal=goal, turn=turn, speed=7, cone=cone, circle=circle,
                                   center=center, axis=axis, stepPoint=move_point, firstSpeed=first_speed))

generator = e.alloc(0x74)
matrix = e.alloc(64)
for radius in [7, 35, 100, 200]:
    for spacing in [32, 48]:
        for heading in [0, .7, -2.4]:
            c, s = f32(math.cos(heading)), f32(math.sin(heading))
            values = [c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 10, -20, 80, 1]
            for i, value in enumerate(values):
                e.wrf(matrix + 4 * i, value)
            e.call(0x1008A3F0, generator, [])
            # Р15: +92 читается до инициализации; определённый ноль задаёт полусферу .25.
            e.wrf(generator + 92, 0)
            e.call(0x1008A5A0, generator, [matrix, bits(radius), bits(spacing), bits(.25)])
            points = []
            while e.rdb(generator + 16):
                assert len(points) < 4096
                e.call(0x1008B870, generator, [point])
                points.append(list(e.rdvec(point)))
            records['halfSphere'].append(dict(matrix=values, radius=radius, spacing=spacing, points=points))

for heading in [0, .7, -2.4]:
    c, s = f32(math.cos(heading)), f32(math.sin(heading))
    values = [c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 10, -20, 80, 1]
    for radius in [35, 100, 200]:
        for seed in [1, 17, 12345]:
            for i, value in enumerate(values):
                e.wrf(matrix + 4 * i, value)
            state, turns = seed, []
            for _ in range(3):
                state = (state * 214013 + 2531011) & 0xFFFFFFFF
                turns.append(f32(((state >> 16) & 0x7FFF) * e.rdf(0x101A8988) * .0625))
            e.rand_seed = seed
            e.wr(core + 568, 0)
            e.call(0x10085E60, core, [point, matrix, bits(radius), bits(.0625), bits(48), bits(.25)])
            records['randomFlight'].append(dict(matrix=values, radius=radius, turns=turns, expected=list(e.rdvec(point))))

# Оригинальные переходы; подменены запросы мира и выходные действия.
behaviour = e.alloc(44)
e.wr(behaviour + 8, core)
e.wr(behaviour + 32, 7)
e.hook_fn(0x100A2C40, lambda emu: (1, 4), argc=1)
e.hook_fn(0x100A32E0, lambda emu: (cd, 4), argc=1)
e.vt_handle('core', 17, lambda emu: (1, 4), argc=1)
e.vt_handle('core', 33, lambda emu: (0, 4), argc=1)
weapon = e.make_object(vt_name='transitionWeapon')
e.hook_fn(0x10092140, lambda emu: weapon, argc=0)
rating = 0
wait = 0
e.hook_fn(0x100A7710, lambda emu: wait, argc=0)
e.vt_handle('transitionWeapon', 8, lambda emu: (rating, 4), argc=1)
action = None


def record_move(emu):
    global action
    esp = emu.uc.reg_read(UC_X86_REG_ESP)
    p = list(emu.rdvec(emu.rd(esp + 4)))
    action = 'continue' if p == [f32(3.4028234663852886e38)] * 3 else 'retarget'
    return (1, 12)


def record_action(name):
    def invoke(emu):
        global action
        action = name
        return 0
    return invoke


e.vt_handle('core', 40, record_move, argc=3)
e.vt_handle('core', 64, record_action('stop'))
e.hook_fn(0x10075CB0, record_action('dive'), argc=0)
origin = [0, 0, 80]
e.wrvec(owner + 216, origin)
e.wrvec(owner + 44, [-10, -10, 80])
e.wrvec(owner + 56, [10, 10, 100])
for x in [0, 20, 60]:
    target_position, target_point = [x, 0, 80], [x, 0, 90]
    e.wrvec(target + 216, target_position)
    e.wrvec(target + 44, [x - 16, -16, 80])
    e.wrvec(target + 56, [x + 16, 16, 100])
    for goal in [[f32(3.4028234663852886e38)] * 3, [7.99, 0, 80], [8, 0, 80], [8.01, 0, 80], [30, 0, 90], target_point]:
        goal = [f32(v) for v in goal]
        for wait in [0, 1]:
            for rating in [0, 100]:
                e.wr(behaviour + 28, 2)
                e.wrvec(core + 1172, goal)
                e.wrw(inventory + 22, wait)
                action = None
                e.call(0x10075F90, behaviour, [])
                records['approach'].append(dict(origin=origin, targetPosition=target_position,
                    targetPoint=target_point, goal=goal, wait=wait, rating=rating, action=action))

del e.fn_hooks[0x10075CB0]
e.hook_fn(0x100762C0, record_action('wander'), argc=0)
for distance in [0, 15.999, 16, 16.001, 100]:
    for axis in range(3):
        goal = origin.copy()
        goal[axis] = f32(goal[axis] + distance)
        e.wr(behaviour + 28, 3)
        e.wrvec(core + 1172, goal)
        action = None
        e.call(0x10075CB0, behaviour, [])
        records['dive'].append(dict(origin=origin, goal=goal, action=action))

e.hook_fn(0x1009EC60, lambda emu: 1, argc=0)
e.hook_fn(0x100A04D0, lambda emu: 0, argc=0)
for attacks in [-1, 0, 1, 2, 3]:
    for wait in [0, 1, 2, 20]:
        e.wr(core + 2676, attacks)
        e.wr(core + 2680, 0)
        e.wr(core + 2500, -1)
        e.wr(core + 2504, 0)
        e.wrw(inventory + 22, wait)
        e.call(0x10086200, core, [])
        records['kamikaze'].append(dict(attacks=attacks, wait=wait,
            remaining=e.rdi(core + 2676), armed=e.rdi(core + 2500) == 0 and e.rdi(core + 2504) == 1000))

# Оригинальный Char OnRefresh обновляет предметы до своего уменьшения wait.
rpg = e.alloc(0x100)
e.place_list(rpg, 28, 4, [bytes(4)] * 11)
attributes = e.rd(e.rd(rpg + 32) + 24)
e.wrw(attributes, 100)
e.wrw(attributes + 2, 100)
e.wrw(attributes + 4, 100)
e.wrw(attributes + 6, 100)
refresh_hit = False
inventory_refreshes = 0


def refresh_inventory(emu):
    global inventory_refreshes
    if inventory_refreshes == 0 and refresh_hit and emu.rdw(attributes + 22) == 0:
        emu.wrw(attributes + 20, 20)
        emu.wrw(attributes + 22, 20)
    inventory_refreshes += 1
    return (1, 12)


inventories = [e.make_object(vt_name='reloadInventory') for _ in range(4)]
e.vt_handle('reloadInventory', 16, refresh_inventory, argc=3)
e.place_list(rpg, 20, 4, [struct.pack('<I', item) for item in inventories])
e.hook_fn(0x100CCE30, lambda emu: (0, 12), argc=3)
for refresh_hit in [False, True]:
    for initial_wait in [0, 1, 2, 20]:
        e.wrw(attributes + 20, initial_wait)
        e.wrw(attributes + 22, initial_wait)
        inventory_refreshes = 0
        e.call(0x100CE5E0, rpg, [0, matrix, 5])
        records['reload'].append(dict(hit=refresh_hit, wait=initial_wait, after=e.rdw(attributes + 22), refreshes=inventory_refreshes))

# Оригинальная оптимизация AABB: глубокое перекрытие не даёт IsHit для статического контакта.
sys.path.insert(0, 'analysis/work/nav')
import numpy as np  # noqa: E402
from emu import Emu as WorldEmu  # noqa: E402

world_emu = WorldEmu(np.zeros((1, 1, 1), dtype=np.uint8), (0, 0, 0), fpcw=0x27F)
vectors = [world_emu.alloc(12) for _ in range(6)]
collision = world_emu.alloc(0x90)
entry = 0x0E100300
# userpurge ABI: eax=Anew, edx=Bold, ebx=Bnew; стек=Aold,sizeA,sizeB,unused,info.
code = b'\xB8' + struct.pack('<I', vectors[1]) + b'\xBA' + struct.pack('<I', vectors[2]) + b'\xBB' + struct.pack('<I', vectors[3])
for value in [collision, 0, vectors[5], vectors[4], vectors[0]]:
    code += b'\x68' + struct.pack('<I', value)
code += b'\xE8' + struct.pack('<i', 0x100A2F30 - (entry + len(code) + 5)) + b'\xC3'
world_emu.uc.mem_write(entry, code)
for axis, reach in enumerate([24, 24, 18]):
    for gap in [-2, -1, -.999, -.5, -.001, 0, .001, 1]:
        for sign in [-1, 1]:
            own, other = [0, 0, 80], [0, 0, 80]
            other[axis] = f32(other[axis] + sign * (reach + gap))
            values = [own, own, other, other, [8, 8, 8], [16, 16, 10]]
            for pointer, value in zip(vectors, values):
                world_emu.uc.mem_write(pointer, struct.pack('<3f', *value))
            world_emu.uc.mem_write(collision, bytes(0x90))
            world_emu.wr(collision, 8)
            hit = bool(world_emu.call(entry, 0, []) & 255)
            contact = bool(world_emu.rd(collision) & 1)
            records['contactBox'].append(dict(own=own, other=other, sizeA=values[4], sizeB=values[5],
                overlap=hit, contact=contact, distance=struct.unpack('<f', world_emu.uc.mem_read(collision + 8, 4))[0] if contact else None))

result = dict(sourceSha256=hashlib.sha256(Path(GC_DLL).read_bytes()).hexdigest(),
              worldSha256=hashlib.sha256(Path('analysis/work/ida/GameWorld.dll').read_bytes()).hexdigest(),
              fpcw='0x27F', addresses=['100860E0', '10086720', '10086810', '100869C0', '1008A5A0', '1008B870',
                                     '10085E60', '10075F90', '10075CB0', '10086200', '100CE5E0', 'GW:100A2F30'], **records)
output = Path('tests/Reclave.Engine.Tests/Fixtures/Wraith.json')
output.write_text(json.dumps(result, indent=2, allow_nan=False) + '\n', encoding='utf-8')
print(', '.join(f'{name}={len(items)}' for name, items in records.items()))
