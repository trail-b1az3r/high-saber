# Reads the meshes of a binary FBX into plain lists: corners, normals, uv and triangles per material
import struct, zlib, sys, json
def read(path):
    b = open(path, 'rb').read(); ver = struct.unpack_from('<I', b, 23)[0]; wide = ver >= 7500
    def node(at):
        if wide: end, n, plen = struct.unpack_from('<QQQ', b, at); at += 24
        else: end, n, plen = struct.unpack_from('<III', b, at); at += 12
        if end == 0: return None, at
        ln = b[at]; at += 1; name = b[at:at+ln].decode(); at += ln
        props = []
        for _ in range(n):
            t = chr(b[at]); at += 1
            if t in 'YCIFDL':
                f = {'Y':'<h','C':'<?','I':'<i','F':'<f','D':'<d','L':'<q'}[t]; v = struct.unpack_from(f, b, at)[0]; at += struct.calcsize(f); props.append(v)
            elif t in 'fdlib':
                count, enc, clen = struct.unpack_from('<III', b, at); at += 12; raw = b[at:at+clen]; at += clen
                if enc: raw = zlib.decompress(raw)
                f = {'f':'f','d':'d','l':'q','i':'i','b':'?'}[t]; props.append(list(struct.unpack('<%d%s' % (count, f), raw)))
            elif t in 'SR':
                ln2 = struct.unpack_from('<I', b, at)[0]; at += 4; props.append(b[at:at+ln2]); at += ln2
        kids = []
        while at < end:
            k, at = node(at)
            if k is None: break
            kids.append(k)
        return {'name': name, 'props': props, 'kids': kids}, end
    at, top = 27, []
    while at < len(b) - 200:
        k, at2 = node(at)
        if k is None: break
        top.append(k); at = at2
    return top
def find(n, name): return [k for k in n['kids'] if k['name'] == name]
def mesh(path):
    top = read(path); objs = [t for t in top if t['name'] == 'Objects'][0]
    out = []
    for g in find(objs, 'Geometry'):
        v = find(g, 'Vertices')[0]['props'][0]; idx = find(g, 'PolygonVertexIndex')[0]['props'][0]
        ln = find(g, 'LayerElementNormal'); nor = find(ln[0], 'Normals')[0]['props'][0] if ln else None
        nmap = find(ln[0], 'MappingInformationType')[0]['props'][0] if ln else b''; nix = find(ln[0], 'NormalsIndex')[0]['props'][0] if ln and find(ln[0], 'NormalsIndex') else None
        lu = find(g, 'LayerElementUV'); uv = find(lu[0], 'UV')[0]['props'][0] if lu else None; uvi = find(lu[0], 'UVIndex')[0]['props'][0] if lu and find(lu[0], 'UVIndex') else None
        lm = find(g, 'LayerElementMaterial'); mats = find(lm[0], 'Materials')[0]['props'][0] if lm else None
        pts, nrm, uvs, tris = [], [], [], {}
        poly, pi, corner = [], 0, 0
        for raw in idx:
            last = raw < 0; vi = ~raw if last else raw
            pts.extend(v[vi*3:vi*3+3])
            if nor: k = corner if nmap == b'ByPolygonVertex' else vi; k = nix[k] if nix else k; nrm.extend(nor[k*3:k*3+3])
            if uv: k = uvi[corner] if uvi else corner; uvs.extend(uv[k*2:k*2+2])
            poly.append(corner); corner += 1
            if last:
                m = mats[pi] if mats and len(mats) > 1 else 0
                for j in range(1, len(poly) - 1): tris.setdefault(m, []).extend([poly[0], poly[j], poly[j+1]])
                poly = []; pi += 1
        out.append({'id': g['props'][0], 'name': g['props'][1].split(b'\x00')[0].decode(errors='replace'), 'points': pts, 'normals': nrm, 'uv': uvs, 'parts': [tris[k] for k in sorted(tris)]})
    return out, [m['props'][1].split(b'\x00')[0].decode(errors='replace') for m in find(objs, 'Material')], [ (m['props'][1].split(b'\x00')[0].decode(errors='replace'), [p['props'] for p in find(find(m,'Properties70')[0],'P') if p['props'][0] in (b'Lcl Scaling', b'Lcl Rotation', b'Lcl Translation')]) for m in find(objs, 'Model')]
if __name__ == '__main__':
    for p in sys.argv[1:]:
        ms, mats, models = mesh(p)
        for m in ms:
            xs = m['points']; lo = [min(xs[i::3]) for i in range(3)]; hi = [max(xs[i::3]) for i in range(3)]
            print(p.split('/')[-1], m['name'], 'corners', len(xs)//3, 'parts', [len(t)//3 for t in m['parts']], 'box', [round(a,3) for a in lo], [round(a,3) for a in hi])
        print('  materials', mats, 'models', models)
