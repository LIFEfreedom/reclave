"""Exact parser for MOS surface records (CXW_Surface) of Enclave (MXR.dll).

Covers every `SURFACES` entry of every BSPMODEL in all `.xw` worlds and `CompiledSurfaces.xsu`.
Each entry holds `user0` top-level surfaces written back to back (loader: sub_10034BA0).
Every byte is consumed by the readers below; any leftover/overrun is reported.

Readers follow MXR.dll code (addresses of the original functions):
  CXW_Surface::Read            10039E10  (u16 version 0x0102/0x0200/0x0201/0x0202)
  CXW_SurfaceSequence::Read    100323B0  (u16 version 0x0100)
  CXW_SurfaceKeyFrame::Read    10039930  (u16 version 0x0100..0x0103)
  CXR_MediumDesc::Read         100E5C60  (i32 version 0x0100/0x0102/0x0103)
  CXW_SurfaceLayer::Read       10038EE0  (i32 version 0x0100..0x0103)
  CXW_LayerOperation::Read     10037CD0  (20 bytes + u32 n + n floats)
  CStr::Read                   1000FDDA  (i32 len, bit31 = UTF-16; chars padded to 4 characters)
  CKeyContainer::Read          MCCDyn.dll 100347E0 (i32 n; n x (i32 len, len+1 bytes) x 2)

Usage: python surf_dump.py [Sbz1 dir] [--dump NAME] [--eval NAME SECONDS]
"""
import glob
import os
import struct
import sys
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import xdf_check as xdf  # noqa: E402
from bsp_probe import models  # noqa: E402

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Enclave\Sbz1'

# ---- keyword tables from the text parsers (bit i = 1 << i, "$$$" = unused/internal) ----------
# CXW_Surface::ParseContainer_Surface 100341E0, FLAGS -> +8
SURF_FLAGS = ['lighting', 'transparent', 'invisible', 'reflection', 'delete', 'needdiffuse',
              'needspecular', 'neednormals', 'nocull', 'sky', 'nodynamiclight', 'nowallmark',
              'nolightmap', '$chain(0x2000)', '$keys(0x4000)', '$$$(0x8000)', 'needreflectionmap',
              'needrefractionmap', 'nofog', 'subdivision', 'needtangents', '$$$(0x200000)',
              '$generated(0x400000)', 'keepallversions']
SURF_OPTIONS = ['simple0', 'simple1', 'simple2', 'simple3', 'hq0', 'hq1', 'hq2', 'hq3']  # +40
SURF_REQUIREMENTS = ['dualtex', 'trippletex', 'quadtex']  # +42
# CXW_SurfaceLayer::ParseContainer 10038040
LAYER_FLAGS = ['mappingscale', 'lighting', 'detail', 'nozwrite', 'alphacompare', 'omni',
               '$$$(0x40)', 'diralpha', 'specular', 'pow2', 'pow4', 'pow8', 'pow16', 'transparent',
               'group', 'invisible', 'nofog', 'forcefogblack', 'forcefogcolor', 'forcefogalpha',
               'bump', 'mappingreference', '$$$(0x400000)', 'nocolorwrite', 'noalphawrite']
RASTERMODE = ['replace', 'alphablend', 'lightmapblend', 'mul', 'add', 'alphaadd', 'alphamul',
              'mul2', 'muladd', 'one_alpha', 'one_invalpha', 'destalphablend']  # +29
TEXENV = ['mul', 'blend', 'decal', 'add', 'sub']  # +38
COMPARE = ['$$$(0)', 'never', 'less', 'equal', 'lessequal', 'greater', 'notequal',
           'greaterequal', 'always']  # ZFUNC +39, ALPHAFUNC +40
MAPPING = ['texcoord', '$$$(1)', 'env', 'warp', '$$$(4)', '$$$(5)', 'env2', 'proj']  # +28
# CXW_LayerOperation component mask (+2), parser 100379B0
OP_COMPONENTS = ['x', 'y', 'z', 'nx', 'ny', 'nz', 'u', 'v', 'w', 'b', 'g', 'r', 'a', 'attrib']
# CXR_MediumDesc::ParseKey 100E5700, MEDIUM_FLAGS
MEDIUM_FLAGS = ['solid', 'physsolid', 'playersolid', 'glass', 'camerasolid', 'liquid',
                '$$$(0x40)', 'rain', 'air', 'vis', 'dualsided', 'fog', 'litfog', 'invisible',
                'clipfog', 'navigation', 'addfog', 'fognotess', 'sky', 'navgridflags', 'nomerge',
                'nostructuremerge', 'depthfog']


def flag_names(value, table):
    out = [name for i, name in enumerate(table) if value & (1 << i)]
    rest = value & ~((1 << len(table)) - 1)
    if rest:
        out.append(hex(rest))
    return '|'.join(out) or '0'


def enum_name(value, table):
    return table[value] if 0 <= value < len(table) else f'#{value}'


class ParseError(Exception):
    pass


class Reader:
    def __init__(self, buf, pos, end):
        self.buf, self.pos, self.end = buf, pos, end

    def take(self, n):
        if self.pos + n > self.end:
            raise ParseError(f'overrun: need {n} at {self.pos:#x}, end {self.end:#x}')
        b = self.buf[self.pos:self.pos + n]
        self.pos += n
        return b

    def u8(self):
        return self.take(1)[0]

    def u16(self):
        return struct.unpack('<H', self.take(2))[0]

    def i16(self):
        return struct.unpack('<h', self.take(2))[0]

    def u32(self):
        return struct.unpack('<I', self.take(4))[0]

    def i32(self):
        return struct.unpack('<i', self.take(4))[0]

    def f32(self):
        return struct.unpack('<f', self.take(4))[0]

    def vec3(self):
        return struct.unpack('<3f', self.take(12))

    def cstr(self):
        """CStr::Read 1000FDDA: i32 n (bit 31 = wide), then (n+3)&~3 chars (x2 bytes if wide)."""
        raw = self.u32()
        wide, n = raw >> 31, raw & 0x7FFFFFFF
        if n == 0:
            return ''
        if n > 0x10000:
            raise ParseError(f'string length {n} at {self.pos - 4:#x}')
        padded = (n + 3) & ~3
        if wide:
            data = self.take(2 * padded)
            return data[:2 * n].decode('utf-16-le')
        data = self.take(padded)
        return data[:n].decode('latin-1')

    def keys(self):
        """CKeyContainer::Read (MCCDyn 100347E0): i32 count; per key name, value: i32 len + len+1 bytes."""
        count = self.i32()
        if not 0 <= count <= 4096:
            raise ParseError(f'key count {count} at {self.pos - 4:#x}')
        out = []
        for _ in range(count):
            pair = []
            for _ in range(2):
                n = self.i32()
                if not 0 <= n <= 0x10000:
                    raise ParseError(f'key string length {n} at {self.pos - 4:#x}')
                s = self.take(n + 1)
                pair.append(s[:n].decode('latin-1'))
            out.append(tuple(pair))
        return out


def read_op(r):
    """CXW_LayerOperation, reader 10037CD0: 20 raw bytes, u32 count, count x f32 (params)."""
    head = r.take(20)
    b0, b1, comps = struct.unpack_from('<BBH', head, 0)
    name = head[4:20].split(b'\0', 1)[0].decode('latin-1')
    n = r.u32()
    if n > 256:
        raise ParseError(f'op param count {n} at {r.pos - 4:#x}')
    params = struct.unpack(f'<{n}f', r.take(4 * n))
    return {'b0': b0, 'b1': b1, 'components': comps, 'name': name, 'params': params,
            'head_tail': head[4 + len(name):20]}


def read_layer(r, stats):
    """CXW_SurfaceLayer::Read 10038EE0. In-memory layout (0x38 bytes):
    +0 char[24] texture, +24 u32 flags, +28 u8 mapping, +29 u8 rastermode, +32 u32 color,
    +36 u8 texcoord, +37 u8 ?, +38 u8 texenv, +39 u8 zfunc, +40 u8 alphafunc, +41 u8 alpharef,
    +44 texture id (runtime), +48 TThinArray<CXW_LayerOperation>, +52 op count."""
    ver = r.i32()
    stats['layer_version'][hex(ver)] += 1
    L = {'version': ver, 'texcoord': 0, 'b37': 0, 'texenv': 0, 'zfunc': 4, 'alphafunc': 7,
         'alpharef': 128, 'ops': []}
    if ver in (0x100, 0x101):
        L['flags'] = r.u16()
        L['mapping'] = r.u8()
        L['rastermode'] = r.u8()
        L['color'] = r.u32()
        if ver == 0x101:
            (L['texcoord'], L['b37'], L['texenv'], L['zfunc'], L['alphafunc'],
             L['alpharef']) = r.take(6)
        L['discarded'] = r.take(16 + 16)
    elif ver == 0x102:
        L['flags'] = r.u32()
        L['mapping'] = r.u8()
        L['rastermode'] = r.u8()
        L['color'] = r.u32()
        L['texcoord'], L['b37'], L['texenv'], L['zfunc'], L['alphafunc'], L['alpharef'] = r.take(6)
        L['discarded'] = r.take(16 + 16)
        L['ops'] = [read_op(r) for _ in range(r.u16())]
    elif ver == 0x103:
        L['flags'] = r.u32()
        L['mapping'], L['rastermode'] = r.take(2)
        L['color'] = r.u32()
        L['texcoord'], L['b37'], L['texenv'], L['zfunc'], L['alphafunc'], L['alpharef'] = r.take(6)
        L['ops'] = [read_op(r) for _ in range(r.u16())]
    else:
        raise ParseError(f'unsupported layer version {ver:#x} at {r.pos - 4:#x}')
    L['texture'] = r.cstr()
    if len(L['texture']) >= 24:
        raise ParseError(f'texture name too long: {L["texture"]!r}')
    return L


def read_medium(r, stats):
    """CXR_MediumDesc::Read 100E5C60 (in-memory 100 bytes)."""
    ver = r.i32()
    stats['medium_version'][hex(ver)] += 1
    M = {'version': ver, 'csgpriority': 0.0, 'fogresolution': 0}
    if ver == 0x103:
        M['csgpriority'] = r.f32()          # +4
    elif ver not in (0x100, 0x102):
        raise ParseError(f'unsupported medium version {ver:#x} at {r.pos - 4:#x}')
    M['flags'] = r.u32()                    # +0
    M['density'] = r.f32()                  # +8
    M['thickness'] = r.f32()                # +12
    M['color'] = r.u32()                    # +16
    M['velocity'] = r.vec3()                # +20
    M['rotpivot'] = r.vec3()                # +32
    M['rotaxis'] = r.vec3()                 # +44
    M['rotation'] = r.f32()                 # +56
    M['fogplane'] = r.vec3() + (r.f32(),)   # +60 normal, +72 d
    M['fogdensity'] = r.f32()               # +76
    M['fogattenuation'] = r.f32()           # +80 (stored as 1/MEDIUM_FOGATTENUATION)
    M['fogcolor'] = r.u32()                 # +84
    if ver != 0x100:
        M['fogresolution'] = r.u32()        # +88
    M['user1'] = r.u32()                    # +92
    M['user2'] = r.u32()                    # +96
    return M


def read_keyframe(r, stats):
    """CXW_SurfaceKeyFrame::Read 10039930. In-memory (0xC4): +8 layers, +16 duration,
    +20 1/duration, +24 CStr fogmask, +36/+40 polygonoffset, +44 friction, +48 elasticy,
    +52 materialtype, +56 user0..3, +72 user0f..3f, +88 CXR_MediumDesc."""
    ver = r.u16()
    stats['keyframe_version'][hex(ver)] += 1
    K = {'version': ver, 'duration': 0.1, 'polygonoffset': (1.0, 0.0)}
    if ver not in (0x100, 0x101, 0x102, 0x103):
        raise ParseError(f'unsupported keyframe version {ver:#x} at {r.pos - 2:#x}')
    if ver == 0x103:
        K['polygonoffset'] = (r.f32(), r.f32())
    if ver >= 0x101:
        K['duration'] = r.f32()
    K['fogmask'] = r.cstr()
    K['friction'] = r.f32()
    K['elasticy'] = r.f32()
    K['materialtype'] = r.u32()
    K['user'] = struct.unpack('<4I', r.take(16))
    K['userf'] = struct.unpack('<4f', r.take(16))
    K['medium'] = read_medium(r, stats)
    n = r.i32()
    nold = r.i32() if ver == 0x100 else 0
    if not 0 <= n <= 64 or not 0 <= nold <= 64:
        raise ParseError(f'layer count {n}/{nold} at {r.pos:#x}')
    K['layers'] = [read_layer(r, stats) for _ in range(n)]
    K['discarded_layers'] = [read_layer(r, stats) for _ in range(nold)]
    return K


def read_sequence(r, stats):
    """CXW_SurfaceSequence::Read 100323B0. +16 repeat start frame, +20 repeat end frame,
    +24/+28 times at those frames (recomputed by 10030E50), keyframes."""
    ver = r.u16()
    stats['sequence_version'][hex(ver)] += 1
    if ver != 0x100:
        raise ParseError(f'unsupported sequence version {ver:#x} at {r.pos - 2:#x}')
    S = {'version': ver, 'rep_start': r.i32(), 'rep_end': r.i32(), 'time_start': r.f32(),
         'time_end': r.f32()}
    n = r.i32()
    if not 0 <= n <= 4096:
        raise ParseError(f'keyframe count {n} at {r.pos - 4:#x}')
    S['keyframes'] = [read_keyframe(r, stats) for _ in range(n)]
    return S


def read_surface(r, stats, depth=0):
    """CXW_Surface::Read 10039E10. In-memory (0x44): +8 flags, +12 CStr name, +20 CStr nodename,
    +28 controller, +32 occlusionmask, +36 f32 draworder, +40 u16 options, +42 u16 requirements,
    +44 smoothgroup, +48 f32 smoothangle, +52 sequences, +60 next surface, +64 keys."""
    start = r.pos
    ver = r.u16()
    stats['surface_version'][hex(ver)] += 1
    S = {'version': ver, 'offset': start, 'keys': [], 'next': None, 'controller': 0,
         'occlusionmask': 0, 'draworder': 0.0, 'options': 0, 'requirements': 0,
         'smoothgroup': 0, 'smoothangle': 30.0, 'sequences': []}
    if ver == 0x202:
        S['flags'] = r.u32()
        S['name'] = r.cstr()
        S['nodename'] = r.cstr()
        S['controller'] = r.u32()
        S['occlusionmask'] = r.u32()
        S['draworder'] = r.f32()
        S['options'] = r.u16()
        S['requirements'] = r.u16()
        S['smoothgroup'] = r.u32()
        S['smoothangle'] = r.f32()
        n = r.i32()
        if not 0 <= n <= 256:
            raise ParseError(f'sequence count {n} at {r.pos - 4:#x}')
        S['sequences'] = [read_sequence(r, stats) for _ in range(n)]
        if S['flags'] & 0x4000:
            S['keys'] = r.keys()
        if S['flags'] & 0x2000:
            S['next'] = read_surface(r, stats, depth + 1)
    elif ver in (0x200, 0x201):
        S['flags'] = r.u32()
        S['name'] = r.cstr()
        S['nodename'] = r.cstr()
        S['controller'] = r.u32()
        n = r.i32()
        S['sequences'] = [read_sequence(r, stats) for _ in range(n)]
        if ver == 0x201:
            S['keys'] = r.keys()
    elif ver == 0x102:
        S['flags'] = r.u32()
        S['name'] = r.cstr()
        S['nodename'] = r.cstr()
        nlayers, nold = r.i16(), r.i16()
        K = {'version': 'v0102', 'layers': [read_layer(r, stats) for _ in range(nlayers)]}
        K['discarded_layers'] = [read_layer(r, stats) for _ in range(nold)]
        K['friction'] = r.f32()
        K['discard0'] = r.u32()
        K['elasticy'] = r.f32()
        K['discard1'] = r.u32(), r.u32()
        K['medium'] = read_medium(r, stats)
        S['sequences'] = [{'version': 'v0102', 'rep_start': 0, 'rep_end': 0, 'keyframes': [K]}]
        S['keys'] = r.keys()
    else:
        raise ParseError(f'unsupported surface version {ver:#x} at {start:#x}')
    S['size'] = r.pos - start
    return S


def parse_entry(buf, off, size, count, stats):
    """sub_10034BA0: `count` top-level surfaces back to back."""
    r = Reader(buf, off, off + size)
    out = [read_surface(r, stats) for _ in range(count)]
    return out, (off + size) - r.pos


def chain(surface):
    s = surface
    while s is not None:
        yield s
        s = s['next']


def seq_times(q):
    """CXW_SurfaceSequence::Init 10030E50: clamp repeat frames, sum durations."""
    n = len(q['keyframes'])
    rs, re_ = max(q['rep_start'], 0), max(q['rep_end'], 0)
    if n:
        rs, re_ = min(rs, n - 1), min(re_, n - 1)
        if rs == re_:
            rs = re_ = 0
    t0 = sum(k['duration'] for k in q['keyframes'][:rs])
    t1 = sum(k['duration'] for k in q['keyframes'][:re_])
    return rs, re_, t0, t1


NORMAL_OPS = {'wave', 'genenv', 'genenv2', 'genreflection', 'gencolorviewn', 'genalphalava',
              'nv20_genenv', 'nv20_fresnel'}  # OnInitSurface sets surface flag 0x80 (neednormals)


def check_invariants(S, bad):
    """Relations that CXW_Surface::Init (10036760) and operator OnInitSurface (slot 12)
    establish at load time; the compiler wrote the post-Init state, so they must hold in files."""
    f = S['flags']
    polyofs = lit = spec = diff = bump = False
    req_low = 0
    ops = set()
    for q in S['sequences']:
        rs, re_, t0, t1 = seq_times(q)
        if abs(t0 - q['time_start']) > 1e-4 or abs(t1 - q['time_end']) > 1e-4:
            bad['sequence time_start/time_end != recomputed (10030E50)'] += 1
        for K in q['keyframes']:
            if K.get('polygonoffset', (1.0, 0.0)) != (1.0, 0.0):
                polyofs = True
            group = 0
            for L in reversed(K['layers']):
                group = group + 1 if L['flags'] & 0x4000 else 0
                if L['b37'] != group:
                    bad['layer +37 != count of trailing group layers'] += 1
                req_low |= (1 if group >= 1 else 0) | (2 if group >= 2 else 0) | \
                           (4 if group >= 3 else 0) | (8 if group >= 4 else 0)
            for L in K['layers']:
                if L['flags'] & 2:
                    lit = True
                    if L['flags'] & 0x100:
                        spec = True
                    else:
                        diff = True
                if L['flags'] & 0x100000:
                    bump = True
                    if not L['flags'] & 0x8000:
                        bad['bump layer without invisible 0x8000'] += 1
                for o in L['ops']:
                    ops.add(o['name'].lower())
                    if o['b0'] != 0:
                        bad['op byte0 != 0'] += 1
    if polyofs != bool(f & 0x8000):
        bad['surface 0x8000 <> keyframe polygonoffset != (1,0)'] += 1
    if bump != bool(f & 0x200000):
        bad['surface 0x200000 <> bump layer'] += 1
    if lit and not f & 1:
        bad['lit layer but surface lacks 0x1'] += 1
    if diff and not f & 0x20:
        bad['diffuse-lit layer but surface lacks 0x20'] += 1
    if spec and not f & 0x40:
        bad['specular-lit layer but surface lacks 0x40'] += 1
    if ops & NORMAL_OPS and not f & 0x80:
        bad['normal-generating op but surface lacks 0x80'] += 1
    req = S['requirements']
    expect = req_low | (0x10 if 'genreflection' in ops else 0) | \
        (0x20 if ops & {'nv20_genenv', 'nv20_fresnel'} else 0) | (0x200 if 'multitxt' in ops else 0)
    if req != expect:
        bad['requirements != recomputed from groups/ops'] += 1
    if bool(f & 0x4000) != bool(S['keys']):
        bad['0x4000 <> key container'] += 1
    nxt = S['next']
    if nxt is not None and nxt['name'].upper() != S['name'].upper():
        bad['chained surface with another name'] += 1


def sources(game):
    worlds = sorted(glob.glob(os.path.join(game, 'Worlds', '**', '*.xw'), recursive=True))
    for path in worlds:
        buf, hdr, nodes = xdf.parse(path)
        for i, m in enumerate(models(buf, nodes)):
            if 'SURFACES' in m:
                d, s, u0, u1 = m['SURFACES']
                yield path, i, buf, d, s, u0, u1
    xsu = os.path.join(game, 'surfaces', 'CompiledSurfaces.xsu')
    buf, hdr, nodes = xdf.parse(xsu)
    for depth, noff, name, d, s, u0, u1, has_child in nodes:
        if name == 'SURFACES':
            yield xsu, -1, buf, d, s, u0, u1


# ---- reference rendering rules (code facts; see report_surfaces.md) -------------------------------
# CRC blend enum -> GL factor: RndrGL.dll 10012CA0 (D3DBLEND order)
CRC_BLEND = {1: 'ZERO', 2: 'ONE', 3: 'SRC_COLOR', 4: 'ONE_MINUS_SRC_COLOR', 5: 'SRC_ALPHA',
             6: 'ONE_MINUS_SRC_ALPHA', 7: 'DST_ALPHA', 8: 'ONE_MINUS_DST_ALPHA', 9: 'DST_COLOR',
             10: 'ONE_MINUS_DST_COLOR', 11: 'SRC_ALPHA_SATURATE'}
# layer RASTERMODE -> (src, dst) CRC blend enums: RndrGL.dll 10012E10; 0 = blending off
RASTER_BLEND = {1: (5, 6), 2: (1, 4), 3: (9, 1), 4: (2, 2), 5: (5, 2), 6: (9, 6), 7: (9, 3),
                8: (9, 2), 9: (2, 5), 10: (2, 6), 11: (7, 8), 12: (7, 2)}
# ZFUNC / ALPHAFUNC value -> GL compare: RndrGL.dll 10012D20 (anything else -> LEQUAL)
GL_COMPARE = {1: 'NEVER', 2: 'LESS', 3: 'EQUAL', 4: 'LEQUAL', 5: 'GREATER', 6: 'NOTEQUAL',
              7: 'GEQUAL', 8: 'ALWAYS'}
# TEXENV -> GL texture env mode: RndrGL.dll 10016FB3 table 10017330
GL_TEXENV = {0: 'MODULATE', 1: 'BLEND', 2: 'DECAL', 3: 'MODULATE', 4: 'MODULATE', 5: 'COMBINE'}


def select_variant(surface, options=0x10, caps=0x17):
    """CXW_Surface::GetSurface 100317D0. options = XR_SURFOPTIONS (default 16 = hq0, 10081480),
    caps = engine surface caps (1007DDD0). Chain elements whose requirements are not a subset of
    caps are skipped; exact options match wins, else fewest differing bits in the low 8 bits;
    ties keep the first; if nothing qualifies, the first element is used."""
    best, best_d = None, 32
    for s in chain(surface):
        if caps & s['requirements'] != s['requirements']:
            continue
        diff = (options ^ s['options']) & 0xFFFF
        if diff == 0:
            return s
        d = bin(diff & 0xFF).count('1')
        if d < best_d:
            best, best_d = s, d
    return best or surface


def sequence_sample(q, t):
    """CXW_SurfaceSequence 10031360: -> (frame index, seconds into frame)."""
    kfs = q['keyframes']
    if not kfs:
        return 0, 0.0
    rs, re_, t0, t1 = seq_times(q)
    total = sum(k['duration'] for k in kfs)
    frame, tl = 0, t
    if rs or re_:
        if t > t0:
            tl = (t - t0) % (t1 - t0) if t1 > t0 else 0.0
            frame = rs
    elif t >= total:
        return len(kfs) - 1, 0.0
    while tl > kfs[frame]['duration'] and frame + 1 < len(kfs):
        tl -= kfs[frame]['duration']
        frame += 1
    if tl > kfs[frame]['duration']:
        tl -= kfs[frame]['duration']
    return frame, tl


def lerp_color(a, b, t):
    """CPixel32 lerp 100310F0 (called from 1003AE50): per byte A + ((w * (B - A)) >> 8), w = int(t*255)."""
    w = int(t * 255)
    out = 0
    for s in (0, 8, 16, 24):
        ca, cb = (a >> s) & 255, (b >> s) & 255
        out |= ((ca + ((w * (cb - ca)) >> 8)) & 255) << s
    return out


def evaluate_layers(q, t):
    """Sequence interpolation 10031530 -> keyframe lerp 1003B160 -> layer lerp 1003AE50.
    Returns the list of evaluated layers (dicts) for time t (seconds)."""
    kfs = q['keyframes']
    f, tl = sequence_sample(q, t)
    a = kfs[f]
    if len(kfs) < 2 or tl == 0.0:
        return [dict(L) for L in a['layers']]
    u = tl / a['duration'] if a['duration'] else 0.0
    b = kfs[min(f + 1, len(kfs) - 1)]
    out = []
    for i, La in enumerate(a['layers']):
        Lb = b['layers'][i] if i < len(b['layers']) else La
        L = dict(La)                      # flags, rastermode, z/alpha funcs, texture: from frame A
        L['color'] = lerp_color(La['color'], Lb['color'], u)
        w = int(u * 255)
        L['alpharef'] = (La['alpharef'] + (((w * (Lb['alpharef'] - La['alpharef'])) & 0xFFFF) >> 8)) & 255
        if len(La['ops']) == len(Lb['ops']):
            L['ops'] = [dict(oa, params=tuple(pa + (pb - pa) * u for pa, pb in zip(oa['params'], ob['params'])))
                        if len(oa['params']) == len(ob['params']) else oa
                        for oa, ob in zip(La['ops'], Lb['ops'])]
        out.append(L)
    return out


def mat_mul(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]


def op_matrix(op, t):
    """Texture matrix of one UVW operator (row-vector convention, uv' = [u v w 1] * M).
    Scale 10029850, Offset 100294D0, Scroll 10029620, Rotate 1002AC00. None = not a UV op."""
    import math
    name, comps, p = op['name'].lower(), op['components'], list(op['params'])
    if not comps & 0x1C0:
        return None
    def take(default):
        return p.pop(0) if p else default
    I = [[1.0, 0, 0, 0], [0, 1.0, 0, 0], [0, 0, 1.0, 0], [0, 0, 0, 1.0]]
    if name in ('scale', 'offset', 'scroll'):
        base = 1.0 if name == 'scale' else 0.0
        v = [take(base) if comps & bit else base for bit in (0x40, 0x80, 0x100)]
        if name == 'scroll':
            wrap = [take(64.0) if comps & bit else 64.0 for bit in (0x40, 0x80, 0x100)]
            v = [(x * t) % w if w else x * t for x, w in zip(v, wrap)]
        m = [row[:] for row in I]
        if name == 'scale':
            m[0][0], m[1][1], m[2][2] = v
        else:
            m[3][0], m[3][1], m[3][2] = v
        return m
    if name == 'rotate':
        g = lambda i, d: op['params'][i] if len(op['params']) > i else d
        speed, phase = g(0, 1.0), g(1, 0.0)
        pivot = (g(2, 0.0), g(3, 0.0), g(4, 0.0))
        ax = [g(5, 0.0), g(6, 0.0), g(7, 1.0)]
        n = math.sqrt(sum(c * c for c in ax))
        if n > 1e-5:
            ax = [c / n for c in ax]
        x, y, z = ax
        ang = 2 * math.pi * (speed * t + phase)
        c, s, k = math.cos(ang), math.sin(ang), 1 - math.cos(ang)
        r = [[x * x * k + c, x * y * k - z * s, x * z * k + y * s, 0],
             [x * y * k + z * s, y * y * k + c, y * z * k - x * s, 0],
             [x * z * k - y * s, y * z * k + x * s, z * z * k + c, 0], [0, 0, 0, 1.0]]
        t0 = [row[:] for row in I]; t0[3][:3] = [-pivot[0], -pivot[1], -pivot[2]]
        t1 = [row[:] for row in I]; t1[3][:3] = list(pivot)
        return mat_mul(mat_mul(t0, r), t1)
    return None


def layer_matrix(L, t):
    """Ops are applied in list order: M = M_op0 * M_op1 * ... (Util::v10 10028F80 multiplies
    current * new, 10022520 is dest = this * m)."""
    m = [[1.0, 0, 0, 0], [0, 1.0, 0, 0], [0, 0, 1.0, 0], [0, 0, 0, 1.0]]
    for o in L['ops']:
        if o['b0']:
            continue                      # Render_Surface 100DCF30 skips ops with byte0 != 0
        om = op_matrix(o, t)
        if om:
            m = mat_mul(m, om)
    return m


def render_state(S, L):
    """Per-pass state from CXR_Util::Render_Surface 100DCF30 + RndrGL 10012E10."""
    lf = L['flags']
    src, dst = RASTER_BLEND.get(L['rastermode'], (2, 1))
    return {
        'blend': None if L['rastermode'] not in RASTER_BLEND else (CRC_BLEND[src], CRC_BLEND[dst]),
        'cull': not S['flags'] & 0x100,
        'zwrite': not lf & 0x8,
        'zfunc': GL_COMPARE.get(L['zfunc'], 'LEQUAL'),
        'alphatest': (GL_COMPARE.get(L['alphafunc'], 'LEQUAL'), L['alpharef']) if lf & 0x10 else None,
        'colorwrite': not lf & 0x800000,
        'alphawrite': not lf & 0x1000000,
        'lit': bool(lf & 0x2),
        'skip': bool(lf & 0x8000),
        'texenv': GL_TEXENV.get(L['texenv'], 'MODULATE'),
        'texcoordset': L['texcoord'],
    }


def fmt_layer(L):
    ops = '; '.join(f"{o['name']}[{flag_names(o['components'], OP_COMPONENTS)}]"
                    f"({','.join(f'{p:g}' for p in o['params'])})" for o in L['ops'])
    return (f"tex={L['texture']!r} flags={flag_names(L['flags'], LAYER_FLAGS)} "
            f"map={enum_name(L['mapping'], MAPPING)} rm={enum_name(L['rastermode'], RASTERMODE)} "
            f"color={L['color']:#010x} tc={L['texcoord']} b37={L['b37']} "
            f"texenv={enum_name(L['texenv'], TEXENV)} z={enum_name(L['zfunc'], COMPARE)} "
            f"afunc={enum_name(L['alphafunc'], COMPARE)} aref={L['alpharef']} ops=[{ops}]")


def dump_surface(S, indent=''):
    print(f"{indent}surface v{S['version']:#x} name={S['name']!r} node={S['nodename']!r} "
          f"flags={flag_names(S['flags'], SURF_FLAGS)} ctrl={S['controller']} "
          f"occl={S['occlusionmask']:#x} draworder={S['draworder']:g} "
          f"opt={flag_names(S['options'], SURF_OPTIONS)} "
          f"req={flag_names(S['requirements'], SURF_REQUIREMENTS)} "
          f"smooth={S['smoothgroup']}/{S['smoothangle']:g} size={S['size']}")
    for q in S['sequences']:
        print(f"{indent}  seq rep={q['rep_start']}..{q['rep_end']} "
              f"t={q.get('time_start', 0):g}..{q.get('time_end', 0):g} kf={len(q['keyframes'])}")
        for k in q['keyframes']:
            m = k['medium']
            print(f"{indent}    kf v{k['version']} dur={k.get('duration', 0):g} "
                  f"fogmask={k.get('fogmask', '')!r} polyofs={k.get('polygonoffset')} "
                  f"fric={k['friction']:g} elast={k['elasticy']:g} mat={k.get('materialtype')} "
                  f"user={k.get('user')} userf={k.get('userf')}")
            print(f"{indent}      medium v{m['version']:#x} flags={flag_names(m['flags'], MEDIUM_FLAGS)} "
                  f"dens={m['density']:g} thick={m['thickness']:g} color={m['color']:#010x} "
                  f"fogcolor={m['fogcolor']:#010x} fogdens={m['fogdensity']:g} "
                  f"fogatt={m['fogattenuation']:g} fogplane={m['fogplane']}")
            for L in k['layers']:
                print(f"{indent}      layer v{L['version']:#x} {fmt_layer(L)}")
            for L in k['discarded_layers']:
                print(f"{indent}      (discarded) {fmt_layer(L)}")
    if S['keys']:
        print(f"{indent}  keys {S['keys']}")
    if S['next']:
        dump_surface(S['next'], indent + '  -> ')


def eval_cli(game, name, t):
    """--eval NAME T: pick the variant (options 0x10, caps 0x17), evaluate at T seconds."""
    stats = {k: Counter() for k in ('surface_version', 'sequence_version', 'keyframe_version',
                                    'layer_version', 'medium_version')}
    for path, mi, buf, d, s, u0, u1 in sources(game):
        surfaces, _ = parse_entry(buf, d, s, u0, stats)
        for top in surfaces:
            if top['name'].upper() != name:
                continue
            S = select_variant(top)
            print(f'== {os.path.basename(path)} model {mi}: variant options={S["options"]:#x} '
                  f'requirements={S["requirements"]:#x} flags={flag_names(S["flags"], SURF_FLAGS)}')
            q = S['sequences'][min(0, len(S['sequences']) - 1)]
            print('   frame, seconds into frame:', sequence_sample(q, t))
            for L in evaluate_layers(q, t):
                print('   layer', L['texture'], f'color={L["color"]:#010x}', render_state(S, L))
                for row in layer_matrix(L, t):
                    print('      ', ' '.join(f'{x:9.4f}' for x in row))
            return
    print('not found:', name)


def main(argv):
    game = GAME
    dump = None
    args = list(argv)
    if '--dump' in args:
        i = args.index('--dump')
        dump = args[i + 1].upper()
        del args[i:i + 2]
    if '--eval' in args:
        i = args.index('--eval')
        name, t = args[i + 1].upper(), float(args[i + 2])
        del args[i:i + 3]
        return eval_cli(args[0] if args else game, name, t)
    if args:
        game = args[0]
    stats = {k: Counter() for k in ('surface_version', 'sequence_version', 'keyframe_version',
                                    'layer_version', 'medium_version')}
    dist = {k: Counter() for k in (
        'surface flag bits', 'layer flag bits', 'rastermode', 'mapping', 'texenv', 'zfunc',
        'alphafunc', 'alpharef', 'texcoord', 'b37', 'layers per keyframe', 'keyframes per sequence',
        'sequences per surface', 'chain length', 'op name', 'op components', 'op b0/b1',
        'op param count', 'medium flag bits', 'key names', 'options', 'requirements',
        'layer color', 'special textures', 'rep_start/rep_end', 'controller', 'occlusionmask',
        'draworder', 'nodename', 'fogmask', 'materialtype', 'op head tail nonzero',
        'first layer rastermode', 'surface flags (whole)', 'polygonoffset', 'duration'
    )}
    totals = Counter()
    bad = Counter()
    failures = []
    names = {}
    for path, mi, buf, d, s, u0, u1 in sources(game):
        totals['entries'] += 1
        totals['entries in xsu' if mi < 0 else 'entries in worlds'] += 1
        try:
            surfaces, left = parse_entry(buf, d, s, u0, stats)
        except ParseError as e:
            failures.append((path, mi, str(e)))
            continue
        if left:
            failures.append((path, mi, f'{left} bytes left over'))
        totals['bytes'] += s
        totals['surfaces (top level)'] += len(surfaces)
        totals['user0 sum'] += u0
        if u1:
            dist['surface flags (whole)'][f'entry user1={u1}'] += 1
        for top in surfaces:
            links = list(chain(top))
            dist['chain length'][len(links)] += 1
            if dump and top['name'].upper() == dump and dump not in names:
                names[dump] = True
                print(f'== {os.path.basename(path)} model {mi}')
                dump_surface(top)
            for S in links:
                totals['surface records (incl. chained)'] += 1
                check_invariants(S, bad)
                for b in range(32):
                    if S['flags'] & (1 << b):
                        dist['surface flag bits'][f'{1 << b:#x} {flag_names(1 << b, SURF_FLAGS)}'] += 1
                dist['surface flags (whole)'][flag_names(S['flags'], SURF_FLAGS)] += 1
                dist['sequences per surface'][len(S['sequences'])] += 1
                dist['options'][flag_names(S['options'], SURF_OPTIONS)] += 1
                dist['requirements'][flag_names(S['requirements'], SURF_REQUIREMENTS)] += 1
                dist['controller'][S['controller']] += 1
                dist['occlusionmask'][hex(S['occlusionmask'])] += 1
                dist['draworder'][S['draworder']] += 1
                dist['nodename'][S['nodename']] += 1
                for k, v in S['keys']:
                    dist['key names'][k] += 1
                for q in S['sequences']:
                    dist['keyframes per sequence'][len(q['keyframes'])] += 1
                    dist['rep_start/rep_end'][(q['rep_start'], q['rep_end'])] += 1
                    for K in q['keyframes']:
                        totals['keyframes'] += 1
                        dist['layers per keyframe'][len(K['layers'])] += 1
                        dist['fogmask'][K.get('fogmask', '')] += 1
                        dist['materialtype'][K.get('materialtype')] += 1
                        dist['polygonoffset'][K.get('polygonoffset')] += 1
                        dist['duration'][round(K.get('duration', 0), 4)] += 1
                        m = K['medium']
                        for b in range(32):
                            if m['flags'] & (1 << b):
                                dist['medium flag bits'][flag_names(1 << b, MEDIUM_FLAGS)] += 1
                        for li, L in enumerate(K['layers'] + K['discarded_layers']):
                            totals['layers'] += 1
                            if li == 0:
                                dist['first layer rastermode'][enum_name(L['rastermode'], RASTERMODE)] += 1
                            for b in range(32):
                                if L['flags'] & (1 << b):
                                    dist['layer flag bits'][f'{1 << b:#x} {flag_names(1 << b, LAYER_FLAGS)}'] += 1
                            dist['rastermode'][enum_name(L['rastermode'], RASTERMODE)] += 1
                            dist['mapping'][enum_name(L['mapping'], MAPPING)] += 1
                            dist['texenv'][enum_name(L['texenv'], TEXENV)] += 1
                            dist['zfunc'][enum_name(L['zfunc'], COMPARE)] += 1
                            dist['alphafunc'][enum_name(L['alphafunc'], COMPARE)] += 1
                            dist['alpharef'][L['alpharef']] += 1
                            dist['texcoord'][L['texcoord']] += 1
                            dist['b37'][L['b37']] += 1
                            dist['layer color'][f"{L['color']:#010x}"] += 1
                            if L['texture'].startswith('$') or L['texture'].upper().startswith('Z_'):
                                dist['special textures'][L['texture']] += 1
                            for o in L['ops']:
                                totals['ops'] += 1
                                dist['op name'][o['name']] += 1
                                dist['op components'][f"{o['name']} {flag_names(o['components'], OP_COMPONENTS)}"] += 1
                                dist['op b0/b1'][(o['b0'], o['b1'])] += 1
                                dist['op param count'][f"{o['name']} {len(o['params'])}"] += 1
                                if any(o['head_tail'][1:]):
                                    dist['op head tail nonzero'][o['head_tail'].hex()] += 1
    print('== totals')
    for k, v in totals.items():
        print(f'  {k}: {v}')
    for k, v in stats.items():
        print(f'  {k}: {dict(v)}')
    print(f'  failures (overrun / leftover / bad version): {len(failures)}')
    for f in failures[:30]:
        print('   ', f)
    print(f'  surface count == entry user0 in every entry: {totals["surfaces (top level)"] == totals["user0 sum"] and not failures}')
    print(f'  invariant violations (Init-derived checks): {sum(bad.values())}')
    for k, v in bad.most_common():
        print(f'    {v:6}  {k}')
    if dump:
        return
    for k, c in dist.items():
        items = c.most_common(40)
        print(f'== {k} ({len(c)} distinct)')
        for key, n in items:
            print(f'  {n:7}  {key}')


if __name__ == '__main__':
    main(sys.argv[1:])
