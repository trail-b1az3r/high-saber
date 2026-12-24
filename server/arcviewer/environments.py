"""Turns ArcViewer's environments (Unity scenes, prefabs, materials and models) into what HyperViewer reads.

python3 environments.py ArcViewer/Assets server/HighSaber.Server/wwwroot/hyperviewer/arcviewer/environments

Needs PyYAML and Pillow. GPL 3.0, see LICENSE.
"""
import sys, re, os, json, math, copy
import yaml
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fbx
from ids import xxh
A, OUT = sys.argv[1], sys.argv[2]
Loader = yaml.CSafeLoader
guid = {}
for d, _, fs in os.walk(A):
    for f in fs:
        if f.endswith('.meta'):
            m = re.search(r'guid: (\w+)', open(d + '/' + f, errors='replace').read()); guid[m[1]] = os.path.relpath(d + '/' + f[:-5], A)
MASK = 0x7fffffffffffffff
cache = {}
def refs(o, f):
    if isinstance(o, dict):
        if 'fileID' in o and 'guid' not in o: o['fileID'] = f(o['fileID'])
        else: [refs(v, f) for v in o.values()]
    elif isinstance(o, list): [refs(v, f) for v in o]
def put(data, path, value, ref):
    keys = []
    for k in path.replace('.Array.data[', '.[').split('.'):
        m = re.match(r'(.*)\[(\d+)\]$', k)
        if m: keys += ([m[1]] if m[1] else []) + [int(m[2])]
        else: keys.append(k)
    if 'Array' in keys: 
        return
    o = data
    for i, k in enumerate(keys):
        last = i == len(keys) - 1
        if isinstance(o, list) and isinstance(k, int):
            while len(o) <= k: o.append({'fileID': 0} if last or True else 0)
        if last:
            old = o.get(k) if isinstance(o, dict) else o[k]
            if isinstance(old, dict) and 'fileID' in old: o[k] = dict(ref or {'fileID': 0})
            else: o[k] = float(value) if isinstance(old, (int, float)) and value not in (None, '') else value
        else:
            if isinstance(o, dict): o = o.setdefault(k, {})
            else: o = o[k]
def load(path):
    if path in cache: return cache[path]
    t = open(A + '/' + path).read(); objs = {}; insts = []; alias = {}
    parts = re.split(r'^--- !u!(\d+) &(-?\d+)( stripped)?\r?\n', t, flags=re.M)[1:]
    for k, i, st, b in zip(parts[::4], parts[1::4], parts[2::4], parts[3::4]):
        i = int(i); y = yaml.load(b, Loader); name = next(iter(y)); v = y[name]
        if st: alias[i] = (v['m_PrefabInstance']['fileID'], v['m_CorrespondingSourceObject']['fileID'])
        elif name == 'PrefabInstance': insts.append((i, v))
        else: objs[i] = (name, v)
    roots = {}
    for i, v in insts:
        src = guid.get(v['m_SourcePrefab']['guid'])
        if not src or not src.endswith('.prefab'): print('  skipped', src, file=sys.stderr); continue
        inner = copy.deepcopy(load(src)); to = lambda x, i=i: (x ^ i) & MASK if x else 0
        mod = v['m_Modification']
        for m in mod['m_Modifications']:
            target = inner.get(m['target']['fileID'])
            if target: put(target[1], m['propertyPath'], m['value'], m.get('objectReference'))
            # What it points to is named from outside
            if target and m.get('objectReference', {}).get('fileID'): m['objectReference']['outer'] = True
        gone = {r['fileID'] for r in (mod.get('m_RemovedComponents') or []) + (mod.get('m_RemovedGameObjects') or [])}
        for k, (n, d) in inner.items():
            if k in gone: continue
            refs(d, lambda x: to(x))
            if n in ('Transform', 'RectTransform') and not d['m_Father']['fileID']: d['m_Father'] = {'fileID': mod['m_TransformParent']['fileID']}; d['order'] = i
            objs[to(k)] = (n, d)
    fix = {i: ((s ^ p) & MASK) for i, (p, s) in alias.items()}
    for n, d in objs.values(): refs(d, lambda x: fix.get(x, x))
    cache[path] = objs
    return objs
# ---- numbers ----
def quat(q):
    x, y, z, w = (q[k] for k in 'xyzw'); l = math.sqrt(x*x+y*y+z*z+w*w) or 1; x, y, z, w = x/l, y/l, z/l, w/l
    return [[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]]
def euler(q):
    m = quat(q); x = math.asin(max(-1, min(1, -m[1][2])))
    if abs(m[1][2]) < .99999: return [math.degrees(v) for v in (x, math.atan2(m[0][2], m[2][2]), math.atan2(m[1][0], m[1][1]))]
    return [math.degrees(x), math.degrees(math.atan2(-m[2][0], m[0][0])), 0]
def trs(t):
    r = quat(t['m_LocalRotation']); s = [t['m_LocalScale'][k] for k in 'xyz']; p = [t['m_LocalPosition'][k] for k in 'xyz']
    return [[float(r[i][j]) * float(s[j]) for j in range(3)] + [float(p[i])] for i in range(3)]
def mul(a, b): return [[sum(a[i][k] * b[k][j] for k in range(3)) + (a[i][3] if j == 3 else 0) for j in range(4)] for i in range(3)]
ONE = [[1.,0,0,0],[0,1.,0,0],[0,0,1.,0]]
num = lambda v: (lambda r: int(r) if r == int(r) else r)(round(v, 4))
columns = lambda m: [num(m[i][j]) for j in range(4) for i in range(3)]
meshes = {}
def model(path, wanted):
    objects = [t for t in fbx.read(A + '/' + path) if t['name'] == 'Objects'][0]
    key = next(n for n in (g['props'][1].split(b'\0')[0].decode() for g in fbx.find(objects, 'Model')) if xxh(f'Type:Mesh->{n}0'.encode()) == wanted)
    if key in meshes: return key
    meta = open(A + '/' + path + '.meta').read(); scale = float(re.search(r'globalScale: ([\d.]+)', meta)[1])
    unit = 1
    if 'useFileScale: 1' in meta:
        top = fbx.read(A + '/' + path); g = [t for t in top if t['name'] == 'GlobalSettings'][0]
        unit = [p['props'][4] for p in fbx.find(fbx.find(g, 'Properties70')[0], 'P') if p['props'][0] == b'UnitScaleFactor'][0] / 100
    ms, _, _ = fbx.mesh(A + '/' + path)
    node = next(g['props'][0] for g in fbx.find(objects, 'Model') if g['props'][1].split(b'\0')[0].decode() == key)
    links = [c['props'] for t in fbx.read(A + '/' + path) if t['name'] == 'Connections' for c in t['kids']]
    m = next(m for m in ms if any(l[1] == m['id'] and l[2] == node for l in links)); at, pts, nor, idx = {}, [], [], []
    tris = [t for part in m['parts'] for t in part]
    for i in range(0, len(tris), 3):
        for c in (tris[i], tris[i+2], tris[i+1]):
            p = m['points'][c*3:c*3+3]; n = m['normals'][c*3:c*3+3]; l = math.sqrt(sum(v*v for v in n)) or 1
            corner = (num(-p[0]*scale*unit), num(p[1]*scale*unit), num(p[2]*scale*unit), round(-n[0]/l, 3), round(n[1]/l, 3), round(n[2]/l, 3))
            if corner not in at: at[corner] = len(pts) // 3; pts.extend(corner[:3]); nor.extend(corner[3:])
            idx.append(at[corner])
    meshes[key] = {'points': pts, 'normals': nor, 'indices': idx}
    return key
def shape(ref):
    if ref.get('guid', '').startswith('0000'): return {10202: 'cube', 10209: 'plane', 10210: 'quad', 10206: 'cylinder', 10207: 'sphere'}[ref['fileID']]
    p = guid.get(ref.get('guid'))
    return model(p, ref['fileID']) if p and p.endswith('.fbx') else None
looks, pictures = {}, {}
def look(g):
    path = guid[g]; key = os.path.basename(path)[:-4]
    if key in looks: return
    p = next(iter(yaml.load(re.split(r'^--- .*\n', open(A + '/' + path).read(), flags=re.M)[[i for i, x in enumerate(re.split(r'^--- .*\n', open(A + '/' + path).read(), flags=re.M)) if x.startswith('Material:')][0]], Loader).values()))
    f = {k: v for x in p['m_SavedProperties']['m_Floats'] for k, v in x.items()}; t = {k: v for x in p['m_SavedProperties']['m_TexEnvs'] for k, v in x.items()}
    out = {'shader': os.path.basename(guid[p['m_Shader']['guid']])[:-7]}
    for n, k, std in (('ambient', '_AmbientStrength', 1), ('reflects', '_ReflectionStrength', 1), ('lit', '_LightingStrength', 1), ('mult', '_ColorMult', 1), ('far', '_TextureDistance', 100), ('bumpFar', '_NormalDistance', 100), ('fogFrom', '_FogStartOffset', 0), ('fogScale', '_FogScale', 1), ('fogUp', '_FogHeightOffset', 0), ('fogHeight', '_FogHeightScale', 1)):
        out[n] = num(f.get(k, std))
    for n, k in (('picture', '_MainTex'), ('bump', '_NormalMap'), ('gloss', '_SpecularMap')):
        x = t.get(k)
        if x and x['m_Texture'].get('guid') in guid: 
            file = guid[x['m_Texture']['guid']]; pictures[os.path.basename(file)] = file
            out[n] = [os.path.basename(file)[:-4], num(x['m_Scale']['x']), num(x['m_Scale']['y']), num(x['m_Offset']['x']), num(x['m_Offset']['y'])]
    looks[key] = out
# What a piece is, from where it is in the scene: maps take away the game's own things by such kinds (Scenery in HyperViewer)
KINDS = [('BigRings', 'big'), ('Rings', 'small'), ('RotatingLasers', 'turning'), ('BackLasers', 'back'), ('BottomLasers', 'bottom'), ('TrackLasers', 'bottom'), ('Wires', 'neon'), ('Windows', 'windows'), ('Lasers', 'lasers'), ('Track', 'track'), ('Platform', 'side')]
def kind(path):
    for n in reversed(path):
        for part, k in KINDS:
            if n == part or part == 'Wires' and n.endswith('Wires') and n in ('SideWires', 'TrackWires', 'CeilingWires', 'FloorWires'): return k
    return 'side'
# ---- one environment ----
def scene(name):
    objs = load(f'_Scenes/Environments/{name}Environment.unity'); of = {}
    tr = {i: d for i, (n, d) in objs.items() if n in ('Transform', 'RectTransform')}
    by = {}
    for i, (n, d) in objs.items():
        if n not in ('GameObject',) and isinstance(d, dict) and 'm_GameObject' in d: by.setdefault(d['m_GameObject']['fileID'], []).append((i, n, d))
    script = lambda d: os.path.basename(guid.get(d['m_Script'].get('guid'), '?'))
    kids = {}
    for i, d in tr.items(): kids.setdefault(d['m_Father']['fileID'], []).append(i)
    rank = {}
    for i, d in tr.items():
        for k, c in enumerate(d.get('m_Children') or []): rank[c['fileID']] = k
    for l in kids.values(): l.sort(key=lambda i: rank.get(i, 1e9))
    lights, cores, glows = {}, {}, {}
    turners, zooms, rings = {}, {}, {}
    frames, items, shining, dark, spread, shade = [], [], {}, {}, [], []
    for i, (n, d) in objs.items():
        if n != 'MonoBehaviour': continue
        s, go = script(d), d['m_GameObject']['fileID']
        if s == 'LightHandler.cs' and d.get('m_Enabled', 1):
            l = [int(d['type']), int(d['id']), num(d['emissionMult']), num(d['glowMult'])]; cores[d['meshRenderer']['fileID']] = l; glows[d['glowRenderer']['fileID']] = l
        elif s in ('RotatingLaserHandler.cs', 'TunnelLaserHandler.cs', 'TunnelLaserController.cs'):
            for k, t in enumerate(d['targets']): turners[t['fileID']] = {'event': int(d['eventType']), 'index': k, 'axis': int(d['rotationAxis']), **({'step': num(d['step']), 'way': -1 if d['rotateClockwiseDefault'] else 1} if 'step' in d else {})}
        elif s == 'RingHandler.cs': rings[go] = {'ring': int(d['id']), 'big': int(d['bigRing'])}
        elif s == 'RingZoomHandler.cs': zooms[go] = num(d['firstRingPos'])
        elif s == 'LaserDataHandler.cs':
            for l in d['lasers']: 
                h = objs.get(l['fileID'])
                if h: shining[h[1]['m_GameObject']['fileID']] = [num(h[1][k]) for k in ('diffuseMult', 'diffuseBrightnessCap', 'diffuseFalloff', 'diffuseFalloffSteepness')] + [int(h[1]['type']), int(h[1]['id'])]
            for l in d['occlusionMarkers']:
                h = objs.get(l['fileID'])
                if h: dark[h[1]['m_GameObject']['fileID']] = [num(h[1][k]) for k in ('intensity', 'brightnessCap', 'falloff', 'falloffSteepness')]
        elif s not in ('MainSceneAutoLoad.cs', 'OcclusionMarker.cs'): print('  script', s)
    unknown = set()
    def walk(i, frame, m, zoom, path=()):
        t = tr[i]; go = t['m_GameObject']['fileID']; g = objs[go][1]; path += (g['m_Name'],)
        if not g['m_IsActive']: return
        move = {**turners.get(i, {}), **rings.get(go, {}), **({'zoom': zoom} if zoom else {})}
        if move:
            frames.append({'on': frame, 'before': columns(m), 'at': [num(t['m_LocalPosition'][k]) for k in 'xyz'], 'turned': [num(v) for v in euler(t['m_LocalRotation'])], 'size': [num(t['m_LocalScale'][k]) for k in 'xyz'], **move})
            frame, m = len(frames) - 1, ONE
        else: m = mul(m, trs(t))
        if go in shining: spread.append({'on': frame, 'm': columns(m), 'as': shining[go]})
        if go in dark: shade.append({'on': frame, 'm': columns(m), 'as': dark[go]})
        parts = by.get(go, [])
        filt = [d for _, n, d in parts if n == 'MeshFilter']
        for ri, n, d in parts:
            if n != 'MeshRenderer' or not d['m_Enabled'] or not filt: 
                if n == 'SpriteRenderer': unknown.add('sprite ' + g['m_Name'])
                continue
            s = shape(filt[0]['m_Mesh']); mat = os.path.basename(guid.get(d['m_Materials'][0].get('guid'), '?'))[:-4]
            if not s: unknown.add('mesh ' + str(filt[0]['m_Mesh'])); continue
            it = {'on': frame, 'shape': s, 'm': columns(m), 'look': mat, 'is': kind(path)}
            if ri in cores: it['light'] = cores[ri]
            if ri in glows: it['light'] = glows[ri]; it['glow'] = 1
            look(d['m_Materials'][0].get('guid'))
            if it['shape'] == 'cube' and 'light' not in it and mat not in ('Platform', 'DiffusePlatform'): unknown.add(mat)
            items.append(it)
        z = zooms.get(go)
        for k, c in enumerate(kids.get(i, [])): walk(c, frame, m, [z, k] if z is not None else None, path)
    for r in kids.get(0, []): walk(r, -1, ONE, None)
    looks = {}
    for it in items: looks[(it['look'], 'light' in it, 'glow' in it, it['shape'])] = looks.get((it['look'], 'light' in it, 'glow' in it, it['shape']), 0) + 1
    print(name, 'frames', len(frames), 'items', len(items), looks, unknown)
    print('   lasers that light walls', len(spread), 'dark', len(shade))
    return {'frames': frames, 'items': items, **({'spread': spread, 'shade': shade} if spread else {})}
names = 'Default Origins Triangle Nice BigMirror Dragons KDA Monstercat Panic Timbaland FitBeat LinkinPark Kaleidoscope'.split()
raw = open(A + '/_Scenes/Previewer.unity').read(); at = raw.index('  EnvironmentParameters:\n'); block = raw[at:raw.index('\n--- ', at)]
params = {p['EnvironmentName']: p for p in yaml.load(block, Loader)['EnvironmentParameters']}
os.makedirs(OUT, exist_ok=True)
for n in names:
    s = scene(n); p = params.get(n + 'Environment', {}); s['rules'] = {k: v for k, v in p.items() if k != 'EnvironmentName'}
    # Many pieces look and shine the same: the page groups them itself, the file only has to be small
    # The logos of bands and labels aren't ArcViewer's to give
    s['items'] = [i for i in s['items'] if not i['look'].endswith('Logo')]
    json.dump(s, open(f'{OUT}/{n}.json', 'w'), separators=(',', ':'))
for k in [k for k in looks if k.endswith('Logo')]: pictures.pop(looks.pop(k)['picture'][0] + '.png', None)
json.dump({'meshes': meshes, 'looks': looks}, open(f'{OUT}/shared.json', 'w'), separators=(',', ':'))
from PIL import Image
for n, f in pictures.items():
    i = Image.open(A + '/' + f); i.load()
    i = i.convert('RGBA' if 'A' in i.mode and i.getextrema()[-1][0] < 255 else 'RGB')
    if max(i.size) > 512: i = i.resize([max(1, round(v * 512 / max(i.size))) for v in i.size], Image.LANCZOS)
    i.save(OUT + '/' + n[:-4] + '.webp', quality=82 if n.startswith('concrete') else 95, lossless=not n.startswith('concrete'))
