// Pictures packed small a second time ("crunched"): lists of colours and patterns, and which block takes which → blocks of ETC2,
// or of DXT1 and DXT5 for those made on Windows.

const LENGTHS = [17, 18, 19, 20, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15, 16];

class Bits {
  constructor(bytes, at, size) { this.bytes = bytes; this.at = at * 8; this.end = (at + size) * 8; }

  read(count) {
    let v = 0;
    for (; count > 0; count--, this.at++) v = v << 1 | (this.at < this.end ? this.bytes[this.at >> 3] >> 7 - (this.at & 7) & 1 : 0);
    return v;
  }

  /** A list of codes, short ones for what comes often. */
  codes() {
    const count = this.read(14);
    if (!count) return null;
    const own = new Uint8Array(21), sizes = [];
    for (let i = 0, n = this.read(5); i < n; i++) own[LENGTHS[i]] = this.read(3);
    const first = tree(own);
    while (sizes.length < count) {
      const v = this.next(first);
      if (v < 17) sizes.push(v);
      else {
        const [bits, least] = [[3, 3], [7, 11], [2, 3], [6, 7]][v - 17], of = v < 19 ? 0 : sizes.at(-1) ?? 0;
        for (let left = this.read(bits) + least; left > 0; left--) sizes.push(of);
      }
    }
    return tree(sizes.slice(0, count));
  }

  next({ counts, order }) {
    let code = 0, first = 0, at = 0;
    for (let size = 1; size < counts.length; size++) {
      code |= this.read(1);
      if (code - first < counts[size]) return order[at + code - first];
      at += counts[size];
      first = first + counts[size] << 1;
      code <<= 1;
    }
    throw new Error('A picture of this map is damaged.');
  }
}

function tree(sizes) {
  const counts = new Uint16Array(18), order = [];
  for (const s of sizes) if (s) counts[s]++;
  for (let size = 1; size < 18; size++) sizes.forEach((s, i) => { if (s === size) order.push(i); });
  return { counts, order };
}

/** The sizes of a crunched picture as blocks of ETC2, or of DXT1 and DXT5 (dxt), the biggest first. alpha: whether it has some. */
export function uncrunch(bytes, alpha, dxt = false) {
  if (dxt) return uncrunchDxt(bytes, alpha);
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), three = at => view.getUint16(at) << 8 | bytes[at + 2];
  if (view.getUint16(0) !== 0x4878) throw new Error('A picture of this map is damaged.');
  const width = view.getUint16(12), height = view.getUint16(14), levels = bytes[16], list = at => ({ count: view.getUint16(at + 6), bits: new Bits(bytes, three(at), three(at + 3)) });
  const tables = new Bits(bytes, three(67), view.getUint16(65)), near = tables.codes(), colorSteps = tables.codes(), colorPatterns = tables.codes(), alphaSteps = alpha ? tables.codes() : null, alphaPatterns = alpha ? tables.codes() : null;

  // Three colours of 5 bits, and how much a pattern changes them
  const colors = [], { count, bits } = list(33), codes = bits.codes(), now = [0, 0, 0, 0];
  for (let i = 0; i < count; i++) colors.push(now.forEach((v, k) => { now[k] = v + bits.next(codes) & 31; }) ?? [...now]);

  // 16 points from dark to bright. ETC2 goes down the columns first, and the halves of a block are side by side or one over the other
  const patterns = list(41), forms = patterns.bits.codes(), shades = new Uint8Array(16), marks = [];
  for (let i = 0; i < patterns.count; i++) {
    for (let k = 0; k < 16; k += 2) { const v = patterns.bits.next(forms); shades[k] ^= v & 3; shades[k + 1] ^= v >> 2; }
    marks.push([0, 1].map(over => {
      let high = 0, low = 0;
      for (let p = 0; p < 16; p++) { const s = shades[over ? (p & 3) * 4 + (p >> 2) : p]; if (s < 2) high |= 1 << p; if (s === 0 || s === 3) low |= 1 << p; }
      return [high >> 8, high & 255, low >> 8, low & 255];
    }));
  }

  const bases = [], alphas = [];
  if (alpha) {
    const ends = list(49), steps = ends.bits.codes(), shapes = list(57), kinds = shapes.bits.codes(), depth = new Uint8Array(16);
    for (let i = 0, a = 0, b = 0; i < ends.count; i++) bases.push([a = a + ends.bits.next(steps) & 255, b = b + ends.bits.next(steps) & 255]);
    for (let i = 0; i < shapes.count; i++) {
      for (let k = 0; k < 16; k += 2) { const v = shapes.bits.next(kinds); depth[k] ^= v & 7; depth[k + 1] ^= v >> 3; }
      alphas.push([0, 1].map(over => {
        const out = new Uint8Array(6);
        for (let p = 0; p < 16; p++) { const d = depth[over ? (p & 3) * 4 + (p >> 2) : p], v = d < 4 ? 3 - d : d; for (let b = 0; b < 3; b++) if (v >> 2 - b & 1) { const at = p * 3 + b; out[at >> 3] |= 128 >> (at & 7); } }
        return out;
      }));
    }
  }

  const faces = bytes[17] || 1;
  return Array.from({ length: levels }, (_, level) => {
    const wide = Math.ceil(Math.max(1, width >> level) / 4), high = Math.ceil(Math.max(1, height >> level) / 4), size = alpha ? 16 : 8, start = view.getUint32(70 + level * 4);
    const bits = new Bits(bytes, start, (level + 1 < levels ? view.getUint32(74 + level * 4) : bytes.length) - start), row = Array.from({ length: wide + 1 & ~1 }, () => ({ color: 0, base: 0, color2: 0, base2: 0, below: 0 }));
    let color = 0, base = 0, corner = 0, cornerBase = 0;
    // The faces of a cube one after the other, each picked up where the one before left off
    const all = Array.from({ length: faces }, () => {
    const out = new Uint8Array(wide * high * size);
    for (let y = 0; y < (high + 1 & ~1); y++) for (let x = 0; x < row.length; x++) {
      // Blocks can take their colours from the one before, above, or above that. Two rows are told at once
      const above = row[x];
      let how = above.below;
      if (!(y & 1)) { const v = bits.next(near); how = v & 3 | v >> 2 & 12; above.below = v >> 2 & 3 | v >> 4 & 12; }
      const from = how & 3, halves = how >> 2;
      if (from === 0) { color = (color + bits.next(colorSteps)) % count; if (alpha) base = (base + bits.next(alphaSteps)) % bases.length; }
      else if (from === 3) { color = corner; base = cornerBase; }
      else if (from === 2) { color = above.color; base = above.base; }
      above.color = color;
      above.base = base;
      const a = colors[color], pattern = marks[bits.next(colorPatterns)], shape = alpha ? alphas[bits.next(alphaPatterns)] : null;
      if (halves) color = (color + bits.next(colorSteps)) % count;
      corner = above.color2;
      cornerBase = above.base2;
      above.color2 = color;
      above.base2 = base;
      if (x >= wide || y >= high) continue;
      const b = colors[color], over = halves >> 1 ^ 1, close = [0, 1, 2].every(i => a[i] + 3 >= b[i] && b[i] + 4 >= a[i]);
      let at = (y * wide + x) * size;
      if (alpha) { out.set(bases[base], at); out.set(shape[over], at + 2); at += 8; }
      for (let i = 0; i < 3; i++) out[at + i] = close ? a[i] << 3 | b[i] - a[i] & 7 : a[i] << 3 & 240 | b[i] >> 1;
      out[at + 3] = (a[3] & 7) << 5 | (b[3] & 7) << 2 | close << 1 | over;
      out.set(pattern[over], at + 4);
    }
    return out;
    });
    return faces > 1 ? all : all[0];
  });
}

// The other way round from DXT's order: 0 and 1 are the ends, 2 and 3 (and up to 7 for alpha) lie between
const DXT1 = [0, 2, 3, 1], DXT5 = [0, 2, 3, 4, 5, 6, 7, 1];

function uncrunchDxt(bytes, alpha) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), three = at => view.getUint16(at) << 8 | bytes[at + 2];
  if (view.getUint16(0) !== 0x4878) throw new Error('A picture of this map is damaged.');
  const width = view.getUint16(12), height = view.getUint16(14), levels = bytes[16], list = at => ({ count: view.getUint16(at + 6), bits: new Bits(bytes, three(at), three(at + 3)) });
  const tables = new Bits(bytes, three(67), view.getUint16(65)), near = tables.codes(), colorSteps = tables.codes(), colorPatterns = tables.codes(), alphaSteps = alpha ? tables.codes() : null, alphaPatterns = alpha ? tables.codes() : null;

  // Two colours of 5, 6 and 5 bits, each part told as a step from the one before
  const ends = list(33), fives = ends.bits.codes(), sixes = ends.bits.codes(), colors = new Uint32Array(ends.count);
  for (let i = 0, r0 = 0, g0 = 0, b0 = 0, r1 = 0, g1 = 0, b1 = 0; i < ends.count; i++) {
    r0 = r0 + ends.bits.next(fives) & 31; g0 = g0 + ends.bits.next(sixes) & 63; b0 = b0 + ends.bits.next(fives) & 31;
    r1 = r1 + ends.bits.next(fives) & 31; g1 = g1 + ends.bits.next(sixes) & 63; b1 = b1 + ends.bits.next(fives) & 31;
    colors[i] = (b0 | g0 << 5 | r0 << 11 | b1 << 16 | g1 << 21 | r1 << 27) >>> 0;
  }
  const patterns = list(41), forms = patterns.bits.codes(), shades = new Uint8Array(16), marks = new Uint32Array(patterns.count);
  for (let i = 0; i < patterns.count; i++) {
    for (let k = 0; k < 16; k += 2) { const v = patterns.bits.next(forms); shades[k] ^= v & 3; shades[k + 1] ^= v >> 2; }
    let m = 0;
    for (let p = 0; p < 16; p++) m |= DXT1[shades[p]] << p * 2;
    marks[i] = m >>> 0;
  }
  const bases = [], shapes = [];
  if (alpha) {
    const a = list(49), steps = a.bits.codes(), s = list(57), kinds = s.bits.codes(), depth = new Uint8Array(16);
    for (let i = 0, x = 0, y = 0; i < a.count; i++) bases.push([x = x + a.bits.next(steps) & 255, y = y + a.bits.next(steps) & 255]);
    for (let i = 0; i < s.count; i++) {
      for (let k = 0; k < 16; k += 2) { const v = s.bits.next(kinds); depth[k] ^= v & 7; depth[k + 1] ^= v >> 3; }
      const out = new Uint8Array(6);
      for (let p = 0; p < 16; p++) { const v = DXT5[depth[p]], at = p * 3; out[at >> 3] |= v << (at & 7) & 255; if ((at & 7) > 5) out[(at >> 3) + 1] |= v >> 8 - (at & 7); }
      shapes.push(out);
    }
  }

  const faces = bytes[17] || 1;
  return Array.from({ length: levels }, (_, level) => {
    const wide = Math.ceil(Math.max(1, width >> level) / 4), high = Math.ceil(Math.max(1, height >> level) / 4), size = alpha ? 16 : 8, start = view.getUint32(70 + level * 4);
    const bits = new Bits(bytes, start, (level + 1 < levels ? view.getUint32(74 + level * 4) : bytes.length) - start), row = Array.from({ length: wide + 1 & ~1 }, () => ({ color: 0, base: 0, below: 0 }));
    let color = 0, base = 0, group = 0;
    const all = Array.from({ length: faces }, () => {
    const out = new Uint8Array(wide * high * size), put = new DataView(out.buffer);
    for (let y = 0; y < (high + 1 & ~1); y++) for (let x = 0; x < row.length; x++) {
      // One code says, for a square of four blocks, where each takes its colours from: a step on, the block before, or the one above
      const here = row[x];
      if (!(y & 1) && !(x & 1)) group = bits.next(near);
      let from;
      if (y & 1) from = here.below;
      else { from = group & 3; group >>= 2; here.below = group & 3; group >>= 2; }
      if (from === 0) {
        color = (color + bits.next(colorSteps)) % colors.length;
        if (alpha) base = (base + bits.next(alphaSteps)) % bases.length;
        here.color = color; here.base = base;
      } else if (from === 1) { here.color = color; here.base = base; }
      else { color = here.color; base = here.base; }
      const pattern = marks[bits.next(colorPatterns)], shape = alpha ? shapes[bits.next(alphaPatterns)] : null;
      if (x >= wide || y >= high) continue;
      let at = (y * wide + x) * size;
      if (alpha) { out[at] = bases[base][0]; out[at + 1] = bases[base][1]; out.set(shape, at + 2); at += 8; }
      put.setUint32(at, colors[color], true);
      put.setUint32(at + 4, pattern, true);
    }
    return out;
    });
    return faces > 1 ? all : all[0];
  });
}
