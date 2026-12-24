// Turns the headset models listed in SOURCE.txt into what HyperViewer reads (wwwroot/hyperviewer/headsets/*.bin):
//   npm i @gltf-transform/core @gltf-transform/extensions @gltf-transform/functions meshoptimizer sharp
//   node convert.mjs <folder with the .glb files> <folder to write to> [names]
// Their pictures become colours of the corners, everything that isn't the headset is cut away, and the eyes are at the origin,
// looking along z, in metres.
import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
// The packages can be anywhere: NODE_PATH says where
const need = createRequire(process.env.PACKAGES ? process.env.PACKAGES + '/' : import.meta.url);
const { NodeIO } = need('@gltf-transform/core'), { ALL_EXTENSIONS } = need('@gltf-transform/extensions'), { metalRough } = need('@gltf-transform/functions'), { MeshoptSimplifier, MeshoptDecoder } = need('meshoptimizer'), sharp = need('sharp');

const MOST = 14000, turnX = a => ([x, y, z]) => [x, y * Math.cos(a) - z * Math.sin(a), y * Math.sin(a) + z * Math.cos(a)], turnY = a => ([x, y, z]) => [x * Math.cos(a) + z * Math.sin(a), y, z * Math.cos(a) - x * Math.sin(a)];
const grey = c => .3 * c[0] + .59 * c[1] + .11 * c[2];
/**
 * A Steam Frame, made here after pictures of it, as there is no model of it that may be used freely: a thin black visor with a
 * camera in each corner, a grey cushion, and a strap with the speakers in it and the battery at the back. In metres.
 */
function steamFrame() {
  const parts = [], part = (color, rough = .6) => { const made = { name: 'frame', corners: [], faces: [], factor: [...color, 1], metal: 0, rough, smooth: false }; parts.push(made); return made; };
  // A tube through rings of points; the last one can be closed
  const skin = (to, rings, closed = [false, false], around = true) => {
    const at = to.corners.length, n = rings[0].length;
    for (const ring of rings) for (const p of ring) to.corners.push({ p, n: [0, 0, 0], t: [0, 0] });
    for (let k = 0; k + 1 < rings.length; k++) for (let i = 0; i < (around ? n : n - 1); i++) { const a = at + k * n + i, b = at + k * n + (i + 1) % n; to.faces.push([a, b, b + n], [a, b + n, a + n]); }
    closed.forEach((yes, end) => { if (!yes) return; const ring = end ? rings.at(-1) : rings[0], from = at + (end ? (rings.length - 1) * n : 0), middle = to.corners.push({ p: [0, 1, 2].map(k => ring.reduce((sum, p) => sum + p[k], 0) / n), n: [0, 0, 0], t: [0, 0] }) - 1; for (let i = 0; i < n; i++) to.faces.push(end ? [from + i, from + (i + 1) % n, middle] : [from + (i + 1) % n, from + i, middle]); });
  };
  // A rounded rectangle, bent back towards its sides and with room for the nose
  const N = 72, ring = (w, h, z, bend, nose = 0, e = 5) => Array.from({ length: N }, (_, i) => { const a = -i / N * 2 * Math.PI, c = Math.cos(a), s = Math.sin(a), x = Math.sign(c) * Math.abs(c) ** (2 / e) * w / 2, y = Math.sign(s) * Math.abs(s) ** (2 / e) * h / 2; return [x, y + (y < 0 ? nose * Math.exp(-((x / .024) ** 2)) : 0), z - bend * (x / (w / 2)) ** 2]; });
  skin(part([.012, .012, .014], .12), [ring(.150, .072, .0705, .012, .006), ring(.164, .084, .069, .013, .008), ring(.172, .091, .065, .014, .010)], [true, false]);
  skin(part([.022, .022, .025], .5), [ring(.172, .091, .065, .014, .010), ring(.175, .094, .058, .014, .012), ring(.174, .094, .045, .014, .014), ring(.168, .091, .034, .012, .016)]);
  skin(part([.10, .10, .11], .95), [ring(.166, .090, .034, .012, .016), ring(.160, .094, .020, .020, .018), ring(.152, .092, .004, .034, .020), ring(.140, .080, .002, .036, .020), ring(.134, .070, .030, .012, .016)], [false, true]);
  // The cameras: glossy rounds with a ring
  for (const [x, y] of [[-.066, .032], [.066, .032], [-.052, -.031], [.052, -.031]]) for (const [r, z, c, rough] of [[.0072, .0705, [.05, .05, .055], .4], [.0052, .0712, [.004, .004, .010], .05]]) { const back = .0125 * (x / .078) ** 2, round = (radius, depth) => Array.from({ length: 20 }, (_, i) => [x + Math.cos(i * Math.PI / 10) * radius, y - Math.sin(i * Math.PI / 10) * radius, depth - back]); skin(part(c, rough), [round(r, z + .0006), round(r, z - .004)], [true, false]); }
  // The strap: a flat band around the head, higher where the speakers are and at the back
  const steps = 90, band = (from, to_, color, high, thick, rough, out = 0) => {
    const rings = [];
    for (let i = 0; i <= steps; i++) {
      const t = from + (to_ - from) * i / steps, a = t * Math.PI * 2, x = Math.sin(a), z = Math.cos(a), at = k => [x * (.082 + k), -.004 + .012 * (1 - z) / 2, z * (.098 + k) - .062], h = high(t) / 2, e = Math.min(1, Math.sin(i / steps * Math.PI) * 5 + .15);
      const inner = at(out), outer = at(out + thick * e), up = v => ([px, py, pz]) => [px, py + v, pz];
      rings.push([up(-h * .8)(inner), up(-h)(at(out + thick * e * .5)), up(-h * .8)(outer), up(h * .8)(outer), up(h)(at(out + thick * e * .5)), up(h * .8)(inner)]);
    }
    skin(part(color, rough), rings, [true, true]);
  };
  const bump = (t, at, wide) => Math.exp(-(((t - at) / wide) ** 2));
  band(.115, .885, [.075, .075, .082], t => .026 + .030 * (bump(t, .27, .045) + bump(t, .73, .045)) + .030 * bump(t, .5, .09), .007, .95);
  for (const s of [.27, .73]) band(s - .05, s + .05, [.02, .02, .023], () => .034, .010, .5, .004);
  band(.41, .59, [.018, .018, .02], () => .052, .020, .45, .003);
  return parts;
}
// wide: how wide its front is; ahead: how far that front is before the eyes; keep: which corners and materials stay; paint: other colours
const MODELS = {
  quest1: { wide: .193, ahead: .085 },
  quest2: { wide: .19, ahead: .08 },
  quest3: { wide: .184, ahead: .065 },
  quest3s: { wide: .19, ahead: .078 },
  questpro: { wide: .196, ahead: .07, turn: turnX(-.42) },
  cv1: { wide: .17, ahead: .085 },
  vive: { wide: .19, ahead: .095 },
  vivepro: { wide: .19, ahead: .09 },
  vivepro2: { from: 'vivepro', wide: .19, ahead: .09, paint: c => { const g = grey(c); return c[2] > c[0] * 1.3 ? [g * .22, g * .24, g * .28] : c.map(v => v * .8); } },
  index: { wide: .19, ahead: .085, turn: turnY(-Math.PI / 2) },
  steamframe: { made: steamFrame, wide: .175, ahead: .07 },
  beyond2: { from: 'beyond', wide: .143, ahead: .05 },
};
const CUTS = {};
try { Object.assign(CUTS, (await import(new URL('./cuts.mjs', import.meta.url))).default); } catch { /* None */ }

const line = v => v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4, screen = v => v <= .0031308 ? v * 12.92 : 1.055 * v ** (1 / 2.4) - .055;

async function read(file) {
  const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder }), doc = await io.read(file);
  await doc.transform(metalRough());
  const pictures = new Map(), picture = async t => { if (!t) return null; if (!pictures.has(t)) { const { data, info } = await sharp(t.getImage()).ensureAlpha().raw().toBuffer({ resolveWithObject: true }); pictures.set(t, { data, w: info.width, h: info.height }); } return pictures.get(t); };
  const parts = [];
  for (const node of doc.getRoot().listNodes()) {
    const mesh = node.getMesh();
    if (!mesh) continue;
    const m = node.getWorldMatrix(), flip = m[0] * (m[5] * m[10] - m[6] * m[9]) - m[4] * (m[1] * m[10] - m[2] * m[9]) + m[8] * (m[1] * m[6] - m[2] * m[5]) < 0;
    for (const p of mesh.listPrimitives()) {
      if (p.getMode() !== 4) continue;
      const points = p.getAttribute('POSITION'), normals = p.getAttribute('NORMAL'), material = p.getMaterial(), info = material?.getBaseColorTextureInfo(), uv = p.getAttribute('TEXCOORD_' + (info?.getTexCoord() ?? 0)), moved = info?.getExtension('KHR_texture_transform'), indices = p.getIndices();
      const count = points.getCount(), corners = [];
      for (let i = 0; i < count; i++) {
        const [x, y, z] = points.getElement(i, []), n = normals?.getElement(i, []) ?? [0, 0, 0], at = k => m[k] * x + m[k + 4] * y + m[k + 8] * z + m[k + 12];
        // Turned as the inverse transpose would, as far as evenly scaled models need it
        const way = [0, 1, 2].map(k => m[k] * n[0] + m[k + 4] * n[1] + m[k + 8] * n[2]), long = Math.hypot(...way) || 1;
        let t = uv?.getElement(i, []) ?? [0, 0];
        if (moved) { const s = moved.getScale(), o = moved.getOffset(); t = [t[0] * s[0] + o[0], t[1] * s[1] + o[1]]; }
        corners.push({ p: [at(0), at(1), at(2)], n: way.map(v => v / long), t });
      }
      const faces = [], list = indices ? indices.getArray() : Uint32Array.from({ length: count }, (_, i) => i);
      for (let i = 0; i + 2 < list.length; i += 3) faces.push(flip ? [list[i], list[i + 2], list[i + 1]] : [list[i], list[i + 1], list[i + 2]]);
      parts.push({ name: material?.getName() ?? '', corners, faces, factor: material?.getBaseColorFactor() ?? [1, 1, 1, 1], metal: material?.getMetallicFactor() ?? 0, rough: material?.getRoughnessFactor() ?? .6, mode: material?.getAlphaMode(), glass: Boolean(material?.getExtension('KHR_materials_transmission')), color: await picture(material?.getBaseColorTexture()), shine: await picture(material?.getMetallicRoughnessTexture()), smooth: Boolean(normals) });
    }
  }
  return parts;
}

const sample = (pic, [u, v]) => { const x = Math.floor((u - Math.floor(u)) * pic.w) % pic.w, y = Math.floor((v - Math.floor(v)) * pic.h) % pic.h, i = (y * pic.w + x) * 4; return [pic.data[i], pic.data[i + 1], pic.data[i + 2], pic.data[i + 3]].map(c => c / 255); };

/** Splits every edge that is too long in the middle, on both sides of it alike. */
function finer({ corners, faces }, longest) {
  for (let round = 0; round < 7; round++) {
    const made = new Map(), next = [];
    let any = false;
    const half = (a, b) => {
      const A = corners[a], B = corners[b];
      if (Math.hypot(...A.p.map((v, i) => v - B.p[i])) <= longest) return -1;
      const key = a < b ? a * 1e7 + b : b * 1e7 + a;
      if (!made.has(key)) { const mix = k => A[k].map((v, i) => (v + B[k][i]) / 2), n = mix('n'), l = Math.hypot(...n) || 1; made.set(key, corners.push({ p: mix('p'), n: n.map(v => v / l), t: mix('t') }) - 1); }
      any = true;
      return made.get(key);
    };
    for (const [a, b, c] of faces) {
      const x = half(a, b), y = half(b, c), z = half(c, a), cut = (x >= 0) + (y >= 0) + (z >= 0);
      if (!cut) next.push([a, b, c]);
      else if (cut === 3) next.push([a, x, z], [x, b, y], [z, y, c], [x, y, z]);
      else {
        // Turned so that the first edge is cut, and with two cut, the last one isn't
        const [p, q, r, s, t] = cut === 1 ? x >= 0 ? [a, b, c, x] : y >= 0 ? [b, c, a, y] : [c, a, b, z] : z < 0 ? [a, b, c, x, y] : x < 0 ? [b, c, a, y, z] : [c, a, b, z, x];
        if (cut === 1) next.push([p, s, r], [s, q, r]); else next.push([s, q, t], [p, s, t], [p, t, r]);
      }
    }
    faces = next;
    if (!any || faces.length > 900000) break;
  }
  return faces;
}

async function convert(name, folder, to) {
  const model = MODELS[name], cut = CUTS[name] ?? {}, turn = model.turn ?? (p => p), parts = model.made ? model.made() : await read(`${folder}/${model.from ?? name}.glb`), all = [];
  let low = [1e9, 1e9, 1e9], high = [-1e9, -1e9, -1e9];
  for (const part of parts) {
    for (const c of part.corners) { c.p = turn(c.p); c.n = turn(c.n); }
    if (cut.part && !cut.part(part)) continue;
    for (const f of part.faces) for (const i of f) part.corners[i].p.forEach((v, k) => { low[k] = Math.min(low[k], v); high[k] = Math.max(high[k], v); });
  }
  const size = high.map((v, i) => v - low[i]), share = p => p.map((v, i) => (v - low[i]) / size[i]), longest = Math.max(...size);
  for (const part of parts) {
    if (cut.part && !cut.part(part)) continue;
    if (!part.smooth) for (const [a, b, c] of part.faces) { const [A, B, C] = [a, b, c].map(i => part.corners[i].p), u = B.map((v, i) => v - A[i]), w = C.map((v, i) => v - A[i]), n = [u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0]]; for (const i of [a, b, c]) part.corners[i].n = part.corners[i].n.map((v, k) => v + n[k]); }
    const faces = part.color || part.shine ? finer(part, longest / 140) : part.faces;
    const looks = part.corners.map(c => {
      let color = part.factor.slice(0, 3), rough = part.rough, metal = part.metal, solid = part.factor[3];
      if (part.color) { const s = sample(part.color, c.t); color = color.map((v, i) => v * line(s[i])); solid *= s[3]; }
      if (part.shine) { const s = sample(part.shine, c.t); rough *= s[1]; metal *= s[2]; }
      if (part.glass) color = color.map(v => v * .12);
      color = color.map(v => screen(Math.min(1, v)));
      const raw = color;
      if (model.paint) color = model.paint(color);
      if (cut.paint) color = cut.paint(color, share(c.p), part);
      // Nothing real is as black as black
      color = color.map(v => .07 + v * .9);
      const l = Math.hypot(...c.n) || 1;
      return { p: c.p, n: c.n.map(v => v / l), color, raw, rough, metal, solid };
    });
    for (const f of faces) {
      const three = f.map(i => looks[i]);
      if (part.mode === 'MASK' && three.every(c => c.solid < .5) || part.mode === 'BLEND' && !part.glass && three.every(c => c.solid < .3)) continue;
      const middle = [0, 1, 2].map(k => (three[0].p[k] + three[1].p[k] + three[2].p[k]) / 3);
      if (cut.keep && !cut.keep(share(middle), [0, 1, 2].map(k => (three[0].raw[k] + three[1].raw[k] + three[2].raw[k]) / 3), part)) continue;
      all.push(three);
    }
  }
  // Corners that are the same become one
  const known = new Map(), corners = [], indices = [];
  low = [1e9, 1e9, 1e9]; high = [-1e9, -1e9, -1e9];
  for (const c of all.flat()) {
    const key = [...c.p.map(v => Math.round(v / longest * 20000)), ...c.n.map(v => Math.round(v * 12)), ...c.color.map(v => Math.round(v * 24))].join();
    if (!known.has(key)) { known.set(key, corners.push(c) - 1); c.p.forEach((v, k) => { low[k] = Math.min(low[k], v); high[k] = Math.max(high[k], v); }); }
    indices.push(known.get(key));
  }
  // Loose crumbs of a scan go
  let kept = indices;
  if (cut.crumbs) {
    const at = new Map(), up = corners.map((_, i) => i), root = i => { while (up[i] !== i) i = up[i] = up[up[i]]; return i; };
    corners.forEach((c, i) => { const key = c.p.map(v => Math.round(v / longest * 20000)).join(); if (at.has(key)) up[root(i)] = root(at.get(key)); else at.set(key, i); });
    for (let i = 0; i < indices.length; i += 3) { up[root(indices[i])] = root(indices[i + 1]); up[root(indices[i + 1])] = root(indices[i + 2]); }
    const many = new Map();
    for (let i = 0; i < indices.length; i += 3) many.set(root(indices[i]), (many.get(root(indices[i])) ?? 0) + 1);
    kept = [];
    for (let i = 0; i < indices.length; i += 3) if (many.get(root(indices[i])) >= cut.crumbs) kept.push(indices[i], indices[i + 1], indices[i + 2]);
    low = [1e9, 1e9, 1e9]; high = [-1e9, -1e9, -1e9];
    for (const i of kept) corners[i].p.forEach((v, k) => { low[k] = Math.min(low[k], v); high[k] = Math.max(high[k], v); });
  }
  await MeshoptSimplifier.ready;
  const places = new Float32Array(corners.flatMap(c => c.p.map((v, k) => (v - low[k]) / longest))), about = new Float32Array(corners.flatMap(c => [...c.n, ...c.color, c.rough]));
  const [less, off] = MeshoptSimplifier.simplifyWithAttributes(new Uint32Array(kept), places, 3, about, 7, [.15, .15, .15, .6, .6, .6, .1], null, Math.min(kept.length, MOST * 3), .02, ['Permissive', 'Prune'].filter(f => !cut.plain || f === 'Prune'));
  // Its real size: from how wide its front is
  const front = [];
  for (const i of less) { const { p } = corners[i]; if (p[2] > high[2] - (high[2] - low[2]) * .1) front.push(p); }
  const span = k => [Math.min(...front.map(p => p[k])), Math.max(...front.map(p => p[k]))], [left, right] = span(0), [under, over] = span(1), scale = model.wide / (right - left) * (cut.scale ?? 1), eye = [(left + right) / 2, (under + over) / 2 + (cut.up ?? 0) / scale, high[2] - model.ahead / scale];
  const used = new Map(), order = [];
  for (const i of less) if (!used.has(i)) { used.set(i, order.length); order.push(i); }
  if (order.length > 65535) throw new Error(name + ': too many corners');
  // In metres, x to the right of who wears it, and corners the other way around with that
  const RANGE = .4, out = Buffer.alloc(8 + order.length * 14 + less.length * 2);
  out.writeUInt32LE(order.length, 0); out.writeUInt32LE(less.length, 4);
  let at = 8;
  const place = c => [-(c.p[0] - eye[0]) * scale, (c.p[1] - eye[1]) * scale, (c.p[2] - eye[2]) * scale];
  for (const i of order) { for (const v of place(corners[i])) { out.writeInt16LE(Math.round(Math.max(-1, Math.min(1, v / RANGE)) * 32767), at); at += 2; } const c = corners[i]; for (const v of [-c.n[0], c.n[1], c.n[2]]) out.writeInt8(Math.round(v * 127), at++); for (const v of [...c.color, c.rough, c.metal]) out.writeUInt8(Math.round(Math.max(0, Math.min(1, v)) * 255), at++); }
  for (let i = 0; i < less.length; i += 3) for (const k of [0, 2, 1]) { out.writeUInt16LE(used.get(less[i + k]), at); at += 2; }
  writeFileSync(`${to}/${name}.bin`, out);
  const box = order.map(i => place(corners[i]));
  console.log(name, 'from', all.length, 'to', less.length / 3, 'triangles,', Math.round(out.length / 1024), 'KB, off', off.toFixed(4), 'box', [0, 1, 2].map(k => [Math.min(...box.map(p => p[k])), Math.max(...box.map(p => p[k]))].map(v => v.toFixed(3)).join('…')).join(' '));
}
const [folder, to, ...names] = process.argv.slice(2);
for (const name of names.length ? names : Object.keys(MODELS)) try { await convert(name, folder, to); } catch (e) { console.error(name, e); }
