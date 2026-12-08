"""Эталоны фаз, интервала, выбора оружия и атаки Vatar из оригинальной DLL.

Перемещение/выбор и службы мира подменены; решения о фазах исполняет DLL.
Запуск из корня: python analysis/tools/stage58_vatar_golden.py.
"""
import hashlib
import json
import sys
from pathlib import Path

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ESP

e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
server = e.make_object(vt_name='server')
behaviour = e.alloc(0x200)
e.wr(behaviour + 8, core)
e.wr(core + 544, owner)
e.wr(core + 564, server)
e.wr(core + 1796, e.make_vtable('device', 4))
e.vt_handle('device', 2, lambda emu: 0, argc=0)
e.vt_handle('core', 73, lambda emu: (1, 4), argc=1)
e.vt_handle('core', 64, lambda emu: 0, argc=0)
e.vt_handle('owner', 25, lambda emu: (0, 4), argc=1)
e.vt_handle('server', 167, lambda emu: (0, 4), argc=1)
# Не приобретаем цель: сценарные фазы не требуют игрока.
e.hook_fn(0x100AD2F0, lambda emu: (0, 12), argc=3)
e.hook_fn(0x1000D65A, lambda emu: (0, 4), argc=1)
e.hook_fn(0x10146170, lambda emu: 0)
e.hook_fn(0x1008BFF0, lambda emu: (0, 12), argc=3)
e.hook_fn(0x100730B0, lambda emu: 0)  # Прибытие проверяется интеграционно.
e.hook_fn(0x10073360, lambda emu: (0xFFFFFFFF, 4), argc=1)

phases = []
for phase in [1, 2, 3, 4]:
    for wait in [-2, -1, 0, 1, 2, 8, 20, 30, 100]:
        for recovery in [0, 1, 2, 20]:
            for selected in [False, True]:
                e.uc.mem_write(behaviour + 68, bytes(116))
                e.wr(behaviour + 156, phase)
                e.wr(behaviour + 112, wait)
                e.wr(behaviour + 136, recovery)
                e.wr(behaviour + 176, 7)
                e.wr(behaviour + 180, 9)
                e.uc.mem_write(behaviour + 142, bytes([selected]))
                e.wr(behaviour + 84, 7 if selected else -1)
                e.call(0x10074350, behaviour, [])
                phases.append(dict(phase=phase, wait=wait, recovery=recovery, selected=selected,
                                   result=e.rdi(behaviour + 156), remaining=e.rdi(behaviour + 112),
                                   nextRecovery=e.rdi(behaviour + 136)))

intervals = []
for minimum, spread in [(100, 100), (40, 20), (0, 0), (60, -20), (-20, 80)]:
    for seed in range(40):
        e.rand_seed = seed
        e.wr(behaviour + 128, minimum)
        e.wr(behaviour + 132, spread)
        e.call(0x100728E0, behaviour, [])
        draw = e.rand_draws[-1]
        intervals.append(dict(minimum=minimum, spread=spread, fraction=draw * 0.000030518509,
                              result=e.rdi(behaviour + 100)))

target = e.make_object(vt_name='target')
weapon = e.alloc(0x100)
personality = e.make_object(vt_name='personality')
e.wr(core + 1040, personality)
e.wrvec(owner + 216, (0, 0, 0))
commands = []
wait_value = 0
ranged_ready = False

def command(emu):
    stack = emu.uc.reg_read(UC_X86_REG_ESP)
    assert emu.rd(stack + 4) == 4
    commands.append(emu.rd(stack + 8))
    return 1, 8

e.hook_fn(0x1008C1A0, command, argc=2)
e.hook_fn(0x100A7710, lambda emu: wait_value)
e.hook_fn(0x10092140, lambda emu: weapon)
# Слот11 личности получает уже проверенные в общем ядре оценку/порог/терпение.
e.vt_handle('personality', 11, lambda emu: (int(ranged_ready), 8), argc=2)
weapons, attacks = [], []
distances = [0, 119, 120, 189.999, 190, 190.001, 500, 799, 960, 961]
for distance in distances:
    e.wrvec(target + 216, (distance, 0, 0))
    # Позиции объектов — float32, сравнение расстояния исполняет x87 DLL.
    position = e.rdvec(target + 216)[0]
    for wait_value in [-1, 0, 8]:
        for needed in [False, True]:
            for seed in range(12):
                e.rand_seed = seed * 7919
                before = len(e.rand_draws)
                commands.clear()
                e.wr(behaviour + 144, target)
                e.uc.mem_write(behaviour + 141, bytes([needed]))
                e.call(0x10073E80, behaviour, [target])
                weapons.append(dict(distance=position, wait=wait_value, needed=needed,
                                    draw=e.rand_draws[-1] if len(e.rand_draws) > before else 0,
                                    result=commands[-1] if commands else 0))
    for melee, ranged_ready in [(True, False), (False, False), (False, True)]:
        e.wr(weapon + 16, 11 if melee else 35)
        for approaching in [False, True]:
            for tick in [12, 13, 26]:
                for seed in range(10):
                    e.rand_seed = seed * 7919
                    before = len(e.rand_draws)
                    e.wr(core + 1120, tick)
                    e.uc.mem_write(behaviour + 152, bytes([approaching]))
                    result = e.call(0x10073F80, behaviour, [target]) & 255
                    attacks.append(dict(distance=position, melee=melee, rangedReady=ranged_ready,
                                        approaching=approaching, tick=tick,
                                        draw=e.rand_draws[-1] if len(e.rand_draws) > before else 0,
                                        result=bool(result), moving=bool(e.rdb(behaviour + 152))))

recoveries = []
item = e.alloc(0x100)
e.hook_fn(0x10073F80, lambda emu: (1, 4), argc=1)
e.uc.ctl_remove_cache(0x10073F80, 0x10074071)
e.hook_fn(0x100A7610, lambda emu: (0, 4), argc=1)
e.hook_fn(0x1008E940, lambda emu: item)
e.vt_handle('core', 41, lambda emu: (1, 4), argc=1)
e.wrvec(target + 216, (100, 0, 0))
for item_type in [1, 2, 3, 4, 8, 99]:
    for melee in [False, True]:
        e.wr(behaviour + 72, 0)
        e.wr(behaviour + 156, 0)
        e.wr(weapon + 16, 11 if melee else 35)
        e.wr(item + 60, item_type)
        e.call(0x10074080, behaviour, [target])
        recoveries.append(dict(itemType=item_type, melee=melee, phase=e.rdi(behaviour + 156), result=e.rdi(behaviour + 136)))

data = (json.dumps(dict(phases=phases, intervals=intervals, weapons=weapons, attacks=attacks, recoveries=recoveries), ensure_ascii=False, indent=2) + '\n').encode('utf-8')
Path('tests/Reclave.Engine.Tests/Fixtures/Vatar.json').write_bytes(data)
print(f'Vatar: {len(phases)} phases + {len(intervals)} intervals + {len(weapons)} weapons + {len(attacks)} attacks + {len(recoveries)} recoveries; SHA256={hashlib.sha256(data).hexdigest()}')
