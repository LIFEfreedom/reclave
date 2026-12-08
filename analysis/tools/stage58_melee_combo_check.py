"""Запрос позднего комбо: настоящие GC:100C3580/100C4140, фиктивный источник событий."""
import sys

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ECX  # noqa: E402

e = GCEmu()
melee = e.make_object(vt_name='melee')
server = e.make_object(vt_name='server')
sequence = e.make_object(vt_name='sequence')
event = e.alloc(36)
matrix = e.alloc(64)
clock = 1
sent = False


def find_event(emu):
    global sent
    if sent:
        return (0, 12)
    sent = True
    return (event, 12)


e.hook_fn(0x100D2E90, lambda emu: (0, 12), argc=3)
e.hook_fn(0x100D2C60, lambda emu: (clock, 4), argc=1)
e.hook_fn(0x100D0330, lambda emu: (sequence, 20), argc=5)
e.hook_fn(0x100D2780, lambda emu: (40, 12), argc=3)
e.hook_fn(0x100D2750, lambda emu: (0, 8), argc=2)
e.hook_fn(0x1002FAE0, lambda emu: (emu.uc.mem_write(emu.uc.reg_read(UC_X86_REG_ECX), bytes(76)) or 0, 0), argc=0)
e.vt_handle('sequence', 20, find_event, argc=3)
e.vt_handle('sequence', 19, lambda emu: (1, 4), argc=1)
e.vt_handle('server', 194, lambda emu: (0, 8), argc=2)

cases = 0
for elapsed in [4, 32, 200]:
    for kind, parameter in [(20, 0), (2, 1), (0, 1)]:
        for queued in [False, True]:
            e.wr(melee + 16, server)
            e.wr(melee + 300, 4)
            e.wr(melee + 396, 0)
            e.wr(melee + 400, 0)
            e.wr(melee + 660, 1)
            e.wr(melee + 392, 1)
            e.wr(melee + 460, 77)
            e.wr(melee + 524, 0)
            e.wr(melee + 756, 0)
            if queued:
                e.call(0x100C3580, melee, [0, 0, 0])
            clock = 1 + elapsed
            e.wrw(event + 30, kind)
            e.wrw(event + 32, parameter)
            sent = False
            e.call(0x100C4140, melee, [0, matrix, 1])
            assert e.rd(melee + 400) == int(queued), (elapsed, kind, queued)
            if queued:
                assert e.rd(melee + 124) == 77
            cases += 1
print(f'{cases} native melee combo cases passed (FPCW 0x27F)')
