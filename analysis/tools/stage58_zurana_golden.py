"""Стадии Zurana: исполнение GC:10083050, FPCW=0x27F, службы мира подменены."""
import hashlib
import json
import sys
from pathlib import Path

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ESP  # noqa: E402

e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
server = e.make_object(vt_name='server')
player = e.make_object(vt_name='player')
copying = e.make_object(vt_name='copying')
stages = [e.make_object(vt_name='stage') for _ in range(5)]
e.wr(core + 544, owner)
e.wr(core + 564, server)
for i, obj in enumerate(stages):
    e.wr(obj + 312, i + 10)
e.wrvec(owner + 216, [0, 0, 0])
tick = 0
lookups = 0
has_player = True
messages = []
destroyed = []
placed = []


def arg(n):
    return e.rd(e.uc.reg_read(UC_X86_REG_ESP) + 4 + n * 4)


def find(emu):
    global lookups
    lookups += 1
    return (player if has_player else 0, 12) if lookups == 1 else (copying, 12)


def message(emu):
    pointer = arg(0)
    messages.append([emu.rd(pointer), emu.rdi(pointer + 4), emu.rdi(pointer + 12)])
    return (1, 4)


def world_message(emu):
    pointer = arg(0)
    messages.append([emu.rd(pointer), emu.rdi(pointer + 4), arg(1)])
    return (1, 8)


def place(emu):
    placed.append([arg(0), list(emu.rdvec(arg(1)))])
    return (1, 8)


def destroy(emu):
    destroyed.append(arg(0))
    return (1, 4)


e.hook_fn(0x1000D65A, lambda emu: (0, 4), argc=1)  # Имена разрешает служба find.
e.hook_fn(0x100AD2F0, find, argc=3)
e.hook_fn(0x100AC1B0, lambda emu: (0, 12), argc=3)
e.vt_handle('owner', 25, message, argc=1)
e.vt_handle('copying', 25, message, argc=1)
e.vt_handle('server', 9, lambda emu: tick)
e.vt_handle('server', 194, world_message, argc=2)
e.vt_handle('server', 40, place, argc=2)
e.vt_handle('server', 184, destroy, argc=1)

samples = []
for stage in range(7):
    for gap in [0, 1, 10, 11, 12, 100]:
        for present in [0, 1, 3, 15, 31]:
            for delta in [None, [100, 0, 20], [3, 4, -50], [-40, 17, 200], [0, 0, 100]]:
                tick = 100 + gap
                has_player = delta is not None
                if has_player:
                    e.wrvec(player + 216, delta)
                for i, obj in enumerate(stages):
                    e.wr(core + 2652 + i * 4, obj if present & (1 << i) else 0)
                e.wr(core + 2672, stage)
                e.wr(core + 2676, 100)
                messages.clear(); destroyed.clear(); placed.clear(); lookups = 0
                e.call(0x10083050, core, [77, 0, 0x400])
                samples.append(dict(stage=stage, gap=gap, present=present, player=delta,
                                    result=e.rd(core + 2672), last=e.rd(core + 2676),
                                    messages=list(messages), destroyed=list(destroyed), placed=list(placed)))

output = Path('tests/Reclave.Engine.Tests/Fixtures/Zurana.json')
data = (json.dumps(dict(function='GC:10083050', fpcw='0x27F', stages=samples), separators=(',', ':')) + '\n').encode()
output.write_bytes(data)
print(f'{len(samples)} native cases; sha256={hashlib.sha256(data).hexdigest()}')
