"""Границы захода Wraith: исполняется GC10075E20, внешние проверки цели/LOS заданы явно."""
import hashlib
import json
import math
from pathlib import Path
import struct
import sys
sys.path.insert(0, 'analysis/work/ai')
from gcemu import GCEmu, GC_DLL
from unicorn.x86_const import UC_X86_REG_ECX, UC_X86_REG_ESP

e=GCEmu();core=e.make_core(size=0xB00);owner=e.make_object();target=e.make_object();behaviour=e.alloc(64)
e.wr(core+544,owner);e.wr(behaviour+8,core)
e.hook_fn(0x100A0B10,lambda e:(target,4),argc=1)
e.hook_fn(0x100A2C40,lambda e:(1,4),argc=1)
e.hook_fn(0x100A32E0,lambda e:(0,4),argc=1)
e.hook_fn(0x10085AA0,lambda e:core,argc=0)
e.vt_handle('core',17,lambda e:(1,4),argc=1)
sample=None
def center(e):
    dest=e.uc.reg_read(UC_X86_REG_ECX);e.wrvec(dest,sample['point']);return dest,0
def trace(e):
    esp=e.uc.reg_read(UC_X86_REG_ESP);dest=e.rd(esp+4)
    e.wrvec(dest,sample['point'] if sample['los'] else [float.fromhex('0x1.fffffep127')]*3)
    return dest,8
e.hook_fn(0x100A2250,center,argc=0)
e.hook_fn(0x100A8510,trace,argc=2)
f32=lambda v:struct.unpack('<f',struct.pack('<f',v))[0]
rows=[]
for radius in [100,200]:
    for distance in [radius*.5-.001,radius*.5,radius*.5+.001,radius]:
        for facing in [True,False]:
            for los in [True,False]:
                point=[f32(distance),0,88]
                direction=[distance/math.sqrt(distance*distance+36),0,6/math.sqrt(distance*distance+36)]
                previous=[f32(-direction[0]*(1 if facing else -1)),0,f32(82-direction[2]*(1 if facing else -1))]
                sample=dict(own=[0,0,82],previous=previous,forward=[1,0,0],target=[f32(distance),0,82],point=point,
                    radius=radius,turn=f32(math.pi/16),los=los)
                e.wrvec(owner+216,sample['own']);e.wrvec(owner+280,previous);e.wrvec(owner+168,sample['forward'])
                e.wrvec(target+216,sample['target']);e.wrf(core+2640,sample['turn']);e.wrf(behaviour+24,radius)
                sample['expected']=bool(e.call(0x10075E20,behaviour,[7])&255);rows.append(sample)
result=dict(entry='GC10075E20',moduleSha256=hashlib.sha256(Path(GC_DLL).read_bytes()).hexdigest(),
    fpcw='0x27F',substituted=['valid enemy and spotted: true','target center','LOS result'],rows=rows)
Path('tests/Reclave.Engine.Tests/Fixtures/WraithAttack.json').write_text(json.dumps(result,indent=2)+'\n')
print('original attack cases',len(rows))
