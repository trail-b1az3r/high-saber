// Turns a Unity texture into something the GPU takes. Phones and headsets take their own packing as it is; for others it is unpacked here.

import { astc } from './astc.js';
import { uncrunch } from './crunch.js';

const CHANGES = [[2, 8], [5, 17], [9, 29], [13, 42], [18, 60], [24, 80], [33, 106], [47, 183]].map(([a, b]) => [a, b, -a, -b]);
const STEPS = [3, 6, 11, 16, 23, 32, 41, 64];
const ALPHA = [[-3, -6, -9, -15, 2, 5, 8, 14], [-3, -7, -10, -13, 2, 6, 9, 12], [-2, -5, -8, -13, 1, 4, 7, 12], [-2, -4, -6, -13, 1, 3, 5, 12], [-3, -6, -8, -12, 2, 5, 7, 11], [-3, -7, -9, -11, 2, 6, 8, 10], [-4, -7, -8, -11, 3, 6, 7, 10], [-3, -5, -8, -11, 2, 4, 7, 10],
  [-2, -6, -8, -10, 1, 5, 7, 9], [-2, -5, -8, -10, 1, 4, 7, 9], [-2, -4, -8, -10, 1, 3, 7, 9], [-2, -5, -7, -10, 1, 4, 6, 9], [-3, -4, -7, -10, 2, 3, 6, 9], [-1, -2, -3, -10, 0, 1, 2, 9], [-4, -6, -8, -9, 3, 5, 7, 8], [-3, -5, -7, -9, 2, 4, 6, 8]];

const byte = v => v < 0 ? 0 : v > 255 ? 255 : v;
const four = v => v << 4 | v, five = v => v << 3 | v >> 2, six = v => v << 2 | v >> 4, seven = v => v << 1 | v >> 6;

/** ETC2 with or without EAC alpha → plain RGBA. */
export function etc2(from, width, height, alpha = true) {
  const to = new Uint8Array(width * height * 4), palette = new Uint8Array(12);
  let at = 0;
  const put = (x, y, r, g, b) => { if (x < width && y < height) { const i = (y * width + x) * 4; to[i] = r; to[i + 1] = g; to[i + 2] = b; if (!alpha) to[i + 3] = 255; } };
  for (let by = 0; by < height; by += 4) for (let bx = 0; bx < width; bx += 4) {
    if (alpha) {
      const base = from[at], times = from[at + 1] >> 4, table = ALPHA[from[at + 1] & 15];
      const high = from[at + 2] << 16 | from[at + 3] << 8 | from[at + 4], low = from[at + 5] << 16 | from[at + 6] << 8 | from[at + 7];
      for (let i = 0; i < 16; i++) {
        const x = bx + (i >> 2), y = by + (i & 3), which = i < 8 ? high >> 21 - 3 * i & 7 : low >> 45 - 3 * i & 7;
        if (x < width && y < height) to[(y * width + x) * 4 + 3] = byte(base + table[which] * times);
      }
      at += 8;
    }
    const a = from[at], b = from[at + 1], c = from[at + 2], d = from[at + 3], high = from[at + 4] << 8 | from[at + 5], low = from[at + 6] << 8 | from[at + 7];
    at += 8;
    const index = i => (high >> i & 1) << 1 | low >> i & 1;
    const plain = (r1, g1, b1, r2, g2, b2) => {
      const one = CHANGES[d >> 5], two = CHANGES[d >> 2 & 7], flip = d & 1;
      for (let i = 0; i < 16; i++) {
        const x = i >> 2, y = i & 3, second = (flip ? y : x) > 1, change = (second ? two : one)[index(i)];
        put(bx + x, by + y, byte((second ? r2 : r1) + change), byte((second ? g2 : g1) + change), byte((second ? b2 : b1) + change));
      }
    };
    const painted = () => { for (let i = 0; i < 16; i++) { const k = index(i) * 3; put(bx + (i >> 2), by + (i & 3), palette[k], palette[k + 1], palette[k + 2]); } };
    const paint = (k, r, g, blue, change) => { palette[k * 3] = byte(r + change); palette[k * 3 + 1] = byte(g + change); palette[k * 3 + 2] = byte(blue + change); };
    if (!(d & 2)) { plain(four(a >> 4), four(b >> 4), four(c >> 4), four(a & 15), four(b & 15), four(c & 15)); continue; }
    const r = a >> 3, g = b >> 3, l = c >> 3, signed = v => (v & 7) - (v & 4) * 2, r2 = r + signed(a), g2 = g + signed(b), l2 = l + signed(c);
    if (r2 < 0 || r2 > 31) {
      const R1 = four((a >> 3 & 3) << 2 | a & 3), G1 = four(b >> 4), B1 = four(b & 15), R2 = four(c >> 4), G2 = four(c & 15), B2 = four(d >> 4), step = STEPS[(d >> 2 & 3) << 1 | d & 1];
      paint(0, R1, G1, B1, 0); paint(1, R2, G2, B2, step); paint(2, R2, G2, B2, 0); paint(3, R2, G2, B2, -step);
      painted();
    } else if (g2 < 0 || g2 > 31) {
      const h = [a >> 3 & 15, (a & 7) << 1 | b >> 4 & 1, (b >> 3 & 1) << 3 | (b & 3) << 1 | c >> 7, c >> 3 & 15, (c & 7) << 1 | d >> 7, d >> 3 & 15], one = h[0] << 8 | h[1] << 4 | h[2], two = h[3] << 8 | h[4] << 4 | h[5];
      const step = STEPS[(d & 4) | (d & 1) << 1 | (one >= two ? 1 : 0)], [R1, G1, B1, R2, G2, B2] = h.map(four);
      paint(0, R1, G1, B1, step); paint(1, R1, G1, B1, -step); paint(2, R2, G2, B2, step); paint(3, R2, G2, B2, -step);
      painted();
    } else if (l2 < 0 || l2 > 31) {
      const RO = six(a >> 1 & 63), GO = seven((a & 1) << 6 | b >> 1 & 63), BO = six((b & 1) << 5 | (c >> 3 & 3) << 3 | (c & 3) << 1 | d >> 7), RH = six((d >> 2 & 31) << 1 | d & 1);
      const e = high >> 8, f = high & 255, k = low >> 8, m = low & 255;
      const GH = seven(e >> 1), BH = six((e & 1) << 5 | f >> 3), RV = six((f & 7) << 3 | k >> 5), GV = seven((k & 31) << 2 | m >> 6), BV = six(m & 63);
      for (let y = 0; y < 4; y++) for (let x = 0; x < 4; x++) { const mix = (o, h, v) => byte(x * (h - o) + y * (v - o) + 4 * o + 2 >> 2); put(bx + x, by + y, mix(RO, RH, RV), mix(GO, GH, GV), mix(BO, BH, BV)); }
    } else plain(five(r), five(g), five(l), five(r2), five(g2), five(l2));
  }
  return to;
}

// Pictures for PC graphics cards, where the card can't read them itself
let packed = null;
/** Has to be done once before pictures are read. from: the file's bytes, only where there is no address to get it from. */
export const ready = async from => {
  if (packed) return;
  const { instance } = await WebAssembly.instantiate(from ?? await (await fetch(new URL('./bcdec/unpack.wasm', import.meta.url))).arrayBuffer());
  packed = instance.exports;
};

/** kind: 1 to 7 as in BC1 to BC7 → RGBA, for BC6H as half floats. */
export function bc(kind, from, width, height) {
  if (!packed) throw new Error('A picture of this map couldn\'t be unpacked.');
  const start = packed.start(), to = start + Math.ceil(from.length / 16) * 16, size = width * height * (kind === 6 ? 8 : 4), missing = to + size - packed.memory.buffer.byteLength;
  if (missing > 0) packed.memory.grow(Math.ceil(missing / 65536));
  new Uint8Array(packed.memory.buffer).set(from, start);
  packed.unpack(kind, start, to, width, height);
  return new Uint8Array(packed.memory.buffer).slice(to, to + size);
}

// Unity's number → our name, bytes for a block of 4×4 or for one point
const kinds = { 28: ['bc1', 8, true], 29: ['bc3', 16, true], 1: ['a8', 1], 2: ['argb4', 2], 3: ['rgb8', 3], 4: ['rgba8', 4], 5: ['argb8', 4], 7: ['rgb565', 2], 9: ['r16', 2], 10: ['bc1', 8, true], 12: ['bc3', 16, true], 13: ['rgba4', 2], 14: ['bgra8', 4], 17: ['rgba16f', 8], 24: ['bc6', 16, true], 25: ['bc7', 16, true], 26: ['bc4', 8, true], 27: ['bc5', 16, true], 34: ['etc2rgb', 8, true], 45: ['etc2rgb', 8, true], 47: ['etc2', 16, true], 62: ['rg8', 2], 63: ['r8', 1], 64: ['etc2rgb', 8, true], 65: ['etc2', 16, true] };
// ASTC has blocks of several sizes, all with 16 bytes
[4, 5, 6, 8, 10, 12].forEach((side, i) => { kinds[48 + i] = kinds[54 + i] = ['astc' + side, 16, side]; });

function spread(kind, from, width, height) {
  const count = width * height, to = new Uint8Array(count * 4), wide = from.length >= count * 2 ? (i => from[i * 2] | from[i * 2 + 1] << 8) : null;
  for (let i = 0, k = 0; i < count; i++, k += 4) {
    let r = 0, g = 0, b = 0, a = 255;
    if (kind === 'a8') { r = g = b = 255; a = from[i]; }
    else if (kind === 'rgb8') { r = from[i * 3]; g = from[i * 3 + 1]; b = from[i * 3 + 2]; }
    else if (kind === 'rg8') { r = from[i * 2]; g = from[i * 2 + 1]; }
    else if (kind === 'r16') r = from[i * 2 + 1];
    else if (kind === 'argb8') { a = from[k]; r = from[k + 1]; g = from[k + 2]; b = from[k + 3]; }
    else if (kind === 'bgra8') { b = from[k]; g = from[k + 1]; r = from[k + 2]; a = from[k + 3]; }
    else { const v = wide(i); if (kind === 'rgb565') { r = five(v >> 11); g = six(v >> 5 & 63); b = five(v & 31); } else if (kind === 'argb4') { a = four(v >> 12); r = four(v >> 8 & 15); g = four(v >> 4 & 15); b = four(v & 15); } else { r = four(v >> 12); g = four(v >> 8 & 15); b = four(v >> 4 & 15); a = four(v & 15); } }
    to[k] = r; to[k + 1] = g; to[k + 2] = b; to[k + 3] = a;
  }
  return to;
}

/** A Texture2D of a bundle on the GPU. */
export function readTexture(texture, bundle, gpu) {
  const { m_Width: width, m_Height: height, m_MipCount: mips, m_TextureSettings: look } = texture, found = kinds[texture.m_TextureFormat];
  if (!found) throw new Error(`A picture of this map has a format that isn't supported (${texture.m_TextureFormat}).`);
  const [kind, size, packed] = found, blocks = packed === true ? 4 : packed, bytes = texture.m_StreamData.path ? bundle.stream(texture.m_StreamData) : texture['image data'];
  // Without the right packing here, the smaller sizes aren't worth unpacking too
  const native = kind === 'etc2' ? gpu.can('etc2') : kind === 'bc1' || kind === 'bc3' ? gpu.can('bc') : kind.startsWith('astc') ? gpu.can(kind, width, height) : ['rgba8', 'r8', 'rgba16f'].includes(kind);
  // A cube has six faces of the same size, each with all its sizes
  const cube = texture.kind === 89, faces = cube ? 6 : 1;
  const levels = [], crunched = texture.m_TextureFormat >= 64 ? uncrunch(bytes, kind === 'etc2') : texture.m_TextureFormat === 28 || texture.m_TextureFormat === 29 ? uncrunch(bytes, kind === 'bc3', true) : null;
  let at = 0;
  const all = Array.from({ length: faces }, (_, face) => {
    const list = [], from = at;
    for (let i = 0; i < mips; i++) {
      const w = Math.max(1, width >> i), h = Math.max(1, height >> i), length = blocks ? Math.ceil(w / blocks) * Math.ceil(h / blocks) * size : w * h * size, part = crunched ? (cube ? crunched[i]?.[face] : crunched[i]) : bytes.subarray(at, at += length);
      if (!part || part.length < length) break;
      list.push(native ? part : kind === 'etc2' || kind === 'etc2rgb' ? etc2(part, w, h, kind === 'etc2') : kind.startsWith('astc') ? astc(part, w, h, blocks, blocks) : kind.startsWith('bc') ? bc(+kind[2], part, w, h) : spread(kind, part, w, h));
    }
    // The next face starts after all sizes of this one
    if (!crunched && cube) at = from + (bytes.length / faces);
    return list;
  });
  if (cube) {
    const shortest = Math.min(...all.map(l => l.length));
    if (!shortest) throw new Error('A picture of this map is damaged.');
    return gpu.texture({ width, height, kind: 'samplerCube', format: native ? kind : kind === 'bc6' ? 'rgba16f' : 'rgba8', srgb: texture.m_ColorSpace === 1 && !['r8', 'rgba16f', 'bc4', 'bc5', 'bc6'].includes(kind), levels: all.map(l => l.slice(0, shortest)), smooth: look.m_FilterMode !== 0, wrap: ['clamp', 'clamp'] });
  }
  levels.push(...all[0]);
  const sides = ['repeat', 'clamp', 'mirror', 'mirror'];
  return gpu.texture({ width, height, format: native ? kind : kind === 'bc6' ? 'rgba16f' : 'rgba8', srgb: texture.m_ColorSpace === 1 && !['r8', 'rgba16f', 'bc4', 'bc5', 'bc6'].includes(kind), levels, smooth: look.m_FilterMode !== 0, wrap: [sides[look.m_WrapU ?? look.m_WrapMode ?? 0], sides[look.m_WrapV ?? look.m_WrapMode ?? 0]] });
}
