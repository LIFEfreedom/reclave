"""PLAYER_SAFE: настоящие GC:100768B0/100A56D0, фиктивные устройства, x87 0x27F."""
import sys

sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu  # noqa: E402
from unicorn.x86_const import UC_X86_REG_ECX, UC_X86_REG_EDX, UC_X86_REG_ESP  # noqa: E402

e = GCEmu()
core = e.make_core(size=0xB00)
owner = e.make_object(vt_name='owner')
player = e.make_object(vt_name='player')
server = e.make_object(vt_name='server')
weapon = e.alloc(128)
behaviour = e.alloc(256)
e.wr(behaviour + 8, core)
e.wr(core + 544, owner)
e.wr(core + 564, server)
e.wr(core + 2032, e.make_vtable('animation', 5))
e.vt_direct(e.rd(core), 50, 0x100A56D0)
free = True
players = 1
gestures, sounds, looks, idle, shields, slots = [], [], [], [], [], []


def arg(n):
    return e.rd(e.uc.reg_read(UC_X86_REG_ESP) + 4 + n * 4)


def eye(emu):
    output = emu.uc.reg_read(UC_X86_REG_ECX)
    target = emu.uc.reg_read(UC_X86_REG_EDX)
    emu.wrvec(output, emu.rdvec(target + 216))
    return (output, 0)


def animation(emu):
    global free
    gestures.append([arg(i) for i in range(4)])
    free = arg(0) == 0
    return (0, 16)


e.vt_handle('animation', 0, lambda emu: (int(free), 0), argc=0)
e.vt_handle('core', 33, lambda emu: (looks.append(list(emu.rdvec(arg(0)))) or 0, 4), argc=1)
e.vt_handle('core', 49, lambda emu: (shields.append(arg(0)) or 0, 4), argc=1)
e.vt_handle('core', 64, lambda emu: (idle.append(True) or 0, 0), argc=0)
e.vt_handle('server', 218, lambda emu: (players, 0), argc=0)
e.vt_handle('server', 214, lambda emu: (slots.append(arg(0)) or player, 4), argc=1)
e.hook_fn(0x100928D0, lambda emu: (weapon, 0), argc=0)
e.hook_fn(0x100A22B0, eye, argc=0, fastcall=True)
e.hook_fn(0x1008C480, animation, argc=4)
e.hook_fn(0x1008C870, lambda emu: (sounds.append(arg(0)) or 0, 4), argc=1)

cases = 0
for weapon_class in [0, 1]:
    for distance in [127.999, 128, 128.001]:
        for seed in [1, 100, 1000, 12345, 54321]:
            for available in [False, True]:
                for injured in [False, True]:
                    free = available
                    e.rand_seed = seed
                    e.wr(core + 596, 0)
                    e.uc.mem_write(core + 2462, bytes([injured]))
                    e.wr(weapon + 16, weapon_class)
                    e.wrvec(player + 216, [distance, 0, 0])
                    for log in [gestures, sounds, looks, idle, shields, slots]:
                        log.clear()
                    e.reset_log()
                    e.call(0x100768B0, behaviour, [])
                    assert slots == [0] and len(looks) == len(idle) == 1
                    if not available or injured:
                        assert gestures == ([[0, 0xFFFFFFFF, 0, 0]] if injured else []), (available, injured, gestures)
                        assert not sounds and shields == [player]
                        assert not (e.rd(core + 596) & 0x10)
                    else:
                        fear = e.rand_draws[0] * 0.000030518509 < .5 and distance > 128
                        choice = e.rand_draws[1] * 0.000030518509
                        animation = ((254 if weapon_class == 1 else 252) + int(choice >= .5) if fear
                                     else (249 if weapon_class == 1 else 246)
                                     + (0 if choice < 1 / 3 else 1 if choice < 2 / 3 else 2))
                        assert gestures == [[animation, 60 if fear else 20, 0, 0]], (weapon_class, distance, seed, e.rand_draws, animation, gestures)
                        assert sounds == [6 if fear else 5] and not shields
                        assert e.rd(core + 596) & 0x10
                        free = False
                        e.call(0x100768B0, behaviour, [])
                        assert len(gestures) == len(sounds) == 1  # Удержание не перезапускает жест.
                        free = True
                        e.call(0x100768B0, behaviour, [])
                        assert gestures[-1] == [0, 0xFFFFFFFF, 0, 0]
                        assert not (e.rd(core + 596) & 0x10)
                        cases += 2
                    cases += 1

players = 0
for log in [gestures, sounds, looks, idle, slots]:
    log.clear()
e.call(0x100768B0, behaviour, [])
assert idle == [True] and not gestures and not sounds and not looks and not slots
cases += 1
message = e.alloc(48)
e.wr(message, 0x6300)
for parameter in [-1, 0, 1, 2]:
    e.wr(message + 4, parameter & 0xFFFFFFFF)
    assert e.call(0x10080BC0, core, [message]) == 1
    assert bytes(e.uc.mem_read(core + 2648, 1)) == bytes([parameter == 1])
    for usable in [False, True]:
        e.hook_fn(0x100A0EA0, lambda emu: (int(usable), 4), argc=1)
        assert bool(e.call(0x10080AB0, core, [player])) == (parameter == 1 and usable)
        cases += 1
print(f'{cases} native PLAYER_SAFE/shield cases passed (FPCW 0x27F, core slot 50 = 100A56D0)')
