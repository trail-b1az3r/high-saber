// Turns a shader that was compiled for DirectX 11 back into text a browser can compile. Many maps only have a bundle for Windows.
// Registers hold bits without a kind, as on the graphics card they were made for: whole numbers here, seen as other numbers where they are used as such.

const AXES = 'xyzw', pick = list => list.map(i => AXES[i]).join('');
const kinds = { f: ['float', 'vec2', 'vec3', 'vec4'], i: ['int', 'ivec2', 'ivec3', 'ivec4'], u: ['uint', 'uvec2', 'uvec3', 'uvec4'] };
const vec = (kind, count) => kinds[kind][count - 1];
const TEMP = 0, INPUT = 1, OUTPUT = 2, INDEXED = 3, NUMBER = 4, SAMPLER = 6, RESOURCE = 7, BUFFER = 8, TABLE = 9, DEPTH = 12, NOTHING = 13;
const seen = { f: e => `intBitsToFloat(${e})`, i: e => e }, bits = new DataView(new ArrayBuffer(4));

/** Whole numbers and others written so that every compiler reads the same bits from them. */
function literal(word, kind) {
  bits.setInt32(0, word);
  if (kind === 'u') return `${word >>> 0}u`;
  if (kind === 'i') return word === -2147483648 ? '(-2147483647 - 1)' : word < 0 ? `(${word})` : `${word}`;
  let v = bits.getFloat32(0);
  if (Number.isNaN(v)) v = 0;
  v = Math.max(-3.4e38, Math.min(3.4e38, v));
  const text = String(v);
  return `${v < 0 ? '(' : ''}${/[.e]/.test(text) ? text : text + '.0'}${v < 0 ? ')' : ''}`;
}

/** What DirectX has and browsers don't. */
const HELP = {
  high: `int high(int a, int b) {
  uint x = uint(a), y = uint(b), xl = x & 65535u, xh = x >> 16u, yl = y & 65535u, yh = y >> 16u, m = xh * yl + ((xl * yl) >> 16u), n = xl * yh + (m & 65535u);
  return int(xh * yh + (m >> 16u) + (n >> 16u));
}
int highSigned(int a, int b) { return high(a, b) - (a < 0 ? b : 0) - (b < 0 ? a : 0); }
`,
  bits: `int bitsIn(int v) { int n = 0; for (int i = 0; i < 32; i++) n += (v >> i) & 1; return n; }
int firstLow(int v) { for (int i = 0; i < 32; i++) if (((v >> i) & 1) != 0) return i; return -1; }
int firstHigh(int v) { for (int i = 0; i < 32; i++) if (((v >> (31 - i)) & 1) != 0) return i; return -1; }
int firstSigned(int v) { return firstHigh(v < 0 ? ~v : v); }
int turnedBits(int v) { int n = 0; for (int i = 0; i < 32; i++) n |= ((v >> i) & 1) << (31 - i); return n; }
`,
};

class Stage {
  /** buffers: slot → [{ name, at, rows, columns, count, whole, matrix }], textures: slot → name */
  constructor({ code, buffers, textures }, fragment) {
    Object.assign(this, { buffers, textures, fragment, uniforms: new Map(), samplers: new Map(), dims: new Map(), body: [], locals: [], temps: 0, helps: new Set(), flat: new Set(), straight: new Set() });
    const view = this.view = new DataView(code.buffer, code.byteOffset, code.byteLength);
    if (view.getUint32(0, true) !== 0x43425844) throw new Error('This isn\'t a DirectX shader.');
    for (let i = 0, count = view.getUint32(28, true); i < count; i++) {
      const at = view.getUint32(32 + i * 4, true), name = String.fromCharCode(...code.subarray(at, at + 4)), size = view.getUint32(at + 4, true);
      if (/^ISG/.test(name)) this.inputs = this.#signature(at + 8, name, code);
      else if (/^OSG/.test(name)) this.outputs = this.#signature(at + 8, name, code);
      else if (/^SH(DR|EX)$/.test(name)) this.tokens = [at + 16, at + 8 + Math.min(size, view.getUint32(at + 12, true) * 4)];
    }
    if (!this.tokens) throw new Error('This shader has no program that can be read here.');
    this.#read();
  }

  #signature(at, kind, code) {
    const { view } = this, before = /[15]$/.test(kind) ? 4 : 0, each = kind.endsWith('1') ? 32 : before ? 28 : 24, list = [];
    for (let i = 0, count = view.getUint32(at, true); i < count; i++) {
      const p = at + 8 + i * each + before, word = k => view.getUint32(p + k * 4, true);
      let name = '';
      for (let c = at + word(0); code[c]; c++) name += String.fromCharCode(code[c]);
      list.push({ name: name.toUpperCase().replace(/\W/g, '_') + word(1), system: word(2), whole: word(3) === 1 || word(3) === 2, register: word(4), mask: [0, 1, 2, 3].filter(b => view.getUint8(p + 20) >> b & 1) });
    }
    return list;
  }

  #operand() {
    const { view } = this, next = () => { const v = view.getUint32(this.at, true); this.at += 4; return v; };
    let token = next();
    const size = [0, 1, 4][token & 3] ?? 4, how = token >> 2 & 3, o = { type: token >> 12 & 255, single: size === 1, index: [] };
    if (size === 4) {
      if (how === 0) o.mask = [0, 1, 2, 3].filter(i => token >> 4 + i & 1);
      else o.swizzle = how === 1 ? [0, 1, 2, 3].map(i => token >> 4 + i * 2 & 3) : Array(4).fill(token >> 4 & 3);
    } else o.swizzle = [0, 0, 0, 0];
    const deep = token >> 20 & 3, ways = [22, 25, 28].map(b => token >> b & 7);
    if (token >>> 31) { let more = next(); if ((more & 63) === 1) { const m = more >> 6 & 255; o.minus = m === 1 || m === 3; o.abs = m === 2 || m === 3; } while (more >>> 31) more = next(); }
    if (o.type === NUMBER) o.words = Array.from({ length: size }, () => next() | 0);
    for (let i = 0; i < deep; i++) {
      const way = ways[i], place = { base: way === 0 || way === 3 ? next() : 0 };
      if (way === 2 || way === 3) place.by = this.#operand();
      else if (way) throw new Error('This shader uses an address that isn\'t supported.');
      o.index.push(place);
    }
    return o;
  }

  #place({ base, by }) { return by ? `${this.#see(by, [0], 'i')} + ${base}` : base; }

  /** What a constant buffer holds at a row, as the names Unity gave it. */
  #constant(o, axes, kind) {
    const [{ base: slot }, { base: row, by }] = o.index, all = this.buffers.get(slot) ?? [];
    const parts = axes.map(axis => {
      const at = row * 16 + axis * 4;
      for (const p of all) {
        const rows = p.matrix ? p.rows : 1, deep = rows * 16 * Math.max(1, p.count), from = at - p.at;
        if (from < 0 || from >= (p.matrix || p.count ? deep : p.columns * 4)) continue;
        const inside = from >> 2, line = inside >> 2, column = p.matrix || p.count ? inside & 3 : inside;
        const list = p.matrix || p.count > 0, wide = p.matrix ? 4 : p.columns;
        if (column >= wide) continue;
        this.uniforms.set(p.name, `uniform ${vec(p.whole ? 'i' : 'f', wide)} ${p.name}${list ? `[${rows * Math.max(1, p.count)}]` : ''};`);
        return { name: list ? `${p.name}[${by ? this.#place({ base: line, by }) : line}]` : p.name, axis: column, wide, whole: p.whole };
      }
      if (by) throw new Error('This shader reads a list of values that has no name.');
      return null;
    });
    const count = axes.length, cast = (e, whole) => kind === 'f' ? whole ? `intBitsToFloat(${e})` : e : whole ? e : `floatBitsToInt(${e})`;
    const [first] = parts;
    if (first && parts.every(p => p && p.name === first.name)) return cast(first.wide === 1 ? count === 1 ? first.name : `${vec(first.whole ? 'i' : 'f', count)}(${first.name})` : `${first.name}.${pick(parts.map(p => p.axis))}`, first.whole);
    const each = parts.map(p => p ? cast(p.wide === 1 ? p.name : `${p.name}.${AXES[p.axis]}`, p.whole) : kind === 'f' ? '0.0' : '0');
    return count === 1 ? each[0] : `${vec(kind, count)}(${each.join(', ')})`;
  }

  #name(o) {
    const at = () => this.#place(o.index[0]);
    switch (o.type) {
      case TEMP: return `r${o.index[0].base}`;
      case INPUT: case OUTPUT: if (o.index[0].by) { if (o.type === OUTPUT) throw new Error('This shader picks its outputs by number, which isn\'t supported.'); this.picks = true; return `picked(${at()})`; } return `${o.type === INPUT ? 'v' : 'o'}${o.index[0].base}`;
      case INDEXED: return `x${o.index[0].base}[${this.#place(o.index[1])}]`;
      case TABLE: return `table[${at()}]`;
      default: throw new Error(`This shader uses something that isn't supported (${o.type}).`);
    }
  }

  /** A source as f (numbers), i or u (whole numbers), of the axes that are asked for. */
  #see(o, axes, kind) {
    if (kind === 'u') return `${vec('u', axes.length)}(${this.#see(o, axes, 'i')})`;
    const from = axes.map(a => o.swizzle ? o.swizzle[a] : a), count = axes.length;
    let e;
    if (o.type === NUMBER) {
      const each = from.map(a => literal(o.words[o.single ? 0 : a], kind));
      e = count === 1 ? each[0] : `${vec(kind, count)}(${each.join(', ')})`;
    } else if (o.type === BUFFER) e = this.#constant(o, from, kind);
    else e = seen[kind](`${this.#name(o)}.${pick(from)}`);
    if (o.abs) e = `abs(${e})`;
    return o.minus ? `(-${e})` : e;
  }

  #put(o, kind, e, clamped) {
    if (o.type === NOTHING) return;
    if (clamped) e = `clamp(${e}, 0.0, 1.0)`;
    if (kind === 'f') e = `floatBitsToInt(${e})`;
    if (kind === 'u') e = `${vec('i', o.mask?.length ?? 1)}(${e})`;
    this.body.push(o.type === DEPTH ? `depth = ${e};` : `${this.#name(o)}.${pick(o.mask)} = ${e};`);
  }

  #texture(o) {
    const slot = o.index[0].base, kind = this.dims.get(slot), name = this.textures.get(slot);
    if (!name || !kind) throw new Error('This shader reads a kind of picture that isn\'t supported.');
    this.samplers.set(name, `uniform ${kind} ${name};`);
    return { name, kind, axes: kind === 'sampler2D' ? [0, 1] : [0, 1, 2], flat: kind === 'sampler2D', steep: kind === 'sampler2DArray' ? [0, 1] : null };
  }

  #read() {
    const { view, body } = this, op = () => this.#operand(), line = text => body.push(text), end = this.tokens[1];
    this.at = this.tokens[0];
    while (this.at < end) {
      const start = this.at, token = view.getUint32(start, true), code = token & 2047;
      if (code === 53) {
        const size = view.getUint32(start + 4, true) * 4;
        // A table of numbers
        if (token >>> 11 === 3) { this.table = []; for (let p = start + 8; p < start + size; p += 4) this.table.push(literal(view.getInt32(p, true), 'i')); }
        this.at = start + Math.max(8, size);
        continue;
      }
      const stop = start + Math.max(1, token >>> 24 & 127) * 4, clamped = Boolean(token >> 13 & 1), when = token >> 18 & 1 ? '!=' : '==';
      this.at = start + 4;
      let offset = null;
      for (let more = token; more >>> 31; ) { more = view.getUint32(this.at, true); this.at += 4; if ((more & 63) === 1) offset = [9, 13, 17].map(b => (more >> b & 15) << 28 >> 28); }

      // One thing for every axis that is written
      const each = (count, from, to, make) => { const d = op(), axes = d.mask ?? [0], s = Array.from({ length: count }, () => this.#see(op(), axes, from)); this.#put(d, to, make(...s, axes.length), clamped); };
      // One number for all of them
      const same = (d, kind, e) => { const n = d.mask?.length ?? 1; this.#put(d, kind, n > 1 ? `${vec(kind, n)}(${e})` : e, clamped); };
      const compare = (kind, name, sign) => each(2, kind, 'i', (a, b, n) => n === 1 ? `(${a} ${sign} ${b} ? -1 : 0)` : `(-${vec('i', n)}(${name}(${a}, ${b})))`);
      const many = (count, axes) => { const d = op(); same(d, 'f', `dot(${this.#see(op(), axes, 'f')}, ${this.#see(op(), axes, 'f')})`); };
      const asked = () => `${this.#see(op(), [0], 'i')} ${when} 0`;
      const two = (kind, high, low) => { const a = op(), b = op(), s = [op(), op()], see = d => [...s.map(o => this.#see(o, d.mask, kind)), d.mask.length]; const lines = []; if (a.type !== NOTHING) lines.push([a, high(...see(a))]); if (b.type !== NOTHING) lines.push([b, low(...see(b))]); this.#both(lines, kind); };
      const sample = more => {
        const d = op(), place = op(), texture = op(), t = this.#texture(texture); op();
        const uv = this.#see(place, t.axes, 'f'), slide = offset && t.flat && offset.some(Boolean) ? `ivec2(${offset[0]}, ${offset[1]})` : null, extra = more?.(t) ?? [];
        const [name, args] = extra.length === 2 ? ['textureGrad', extra] : extra[0]?.lod ? ['textureLod', [extra[0].lod]] : ['texture', []], bias = extra[0]?.bias;
        this.#put(d, 'f', `${name}${slide ? 'Offset' : ''}(${[t.name, uv, ...args, ...slide ? [slide] : [], ...bias ? [bias] : []].join(', ')}).${pick(d.mask.map(a => texture.swizzle[a]))}`, clamped);
      };
      const shift = (kind, sign) => each(2, 'i', 'i', (a, b, n) => kind === 'u' ? `${vec('i', n)}(${vec('u', n)}(${a}) ${sign} ${vec('u', n)}(${b} & 31))` : `(${a} ${sign} ${vec('u', n)}(${b} & 31))`);

      switch (code) {
        case 0: each(2, 'f', 'f', (a, b) => `${a} + ${b}`); break;
        case 1: each(2, 'i', 'i', (a, b) => `${a} & ${b}`); break;
        case 2: line('break;'); break;
        case 3: line(`if (${asked()}) break;`); break;
        case 6: line(`case ${this.#see(op(), [0], 'i').replace(/[()]/g, '')}:`); break;
        case 7: line('continue;'); break;
        case 8: line(`if (${asked()}) continue;`); break;
        case 10: line('default:'); break;
        case 11: case 122: case 123: each(1, 'f', 'f', a => `dFdx(${a})`); break;
        case 12: case 124: case 125: each(1, 'f', 'f', a => `dFdy(${a})`); break;
        case 13: line(`if (${asked()}) discard;`); break;
        case 14: each(2, 'f', 'f', (a, b) => `${a} / ${b}`); break;
        case 15: many(2, [0, 1]); break;
        case 16: many(2, [0, 1, 2]); break;
        case 17: many(2, [0, 1, 2, 3]); break;
        case 18: line('} else {'); break;
        case 21: case 22: case 23: line('}'); break;
        case 24: compare('f', 'equal', '=='); break;
        case 25: each(1, 'f', 'f', a => `exp2(${a})`); break;
        case 26: each(1, 'f', 'f', a => `fract(${a})`); break;
        case 27: each(1, 'f', 'i', (a, n) => `${vec('i', n)}(${a})`); break;
        case 28: each(1, 'f', 'i', (a, n) => `${vec('i', n)}(${vec('u', n)}(max(${a}, 0.0)))`); break;
        case 29: compare('f', 'greaterThanEqual', '>='); break;
        case 30: each(2, 'i', 'i', (a, b) => `${a} + ${b}`); break;
        case 31: line(`if (${asked()}) {`); break;
        case 32: compare('i', 'equal', '=='); break;
        case 33: compare('i', 'greaterThanEqual', '>='); break;
        case 34: compare('i', 'lessThan', '<'); break;
        case 35: case 82: each(3, 'i', 'i', (a, b, c) => `${a} * ${b} + ${c}`); break;
        case 36: each(2, 'i', 'i', (a, b) => `max(${a}, ${b})`); break;
        case 37: each(2, 'i', 'i', (a, b) => `min(${a}, ${b})`); break;
        case 38: case 81: { this.helps.add('high'); two('i', (a, b, n) => this.#every(n, k => `${code === 38 ? 'highSigned' : 'high'}(${this.#axis(a, k, n)}, ${this.#axis(b, k, n)})`), (a, b) => `${a} * ${b}`); break; }
        case 39: compare('i', 'notEqual', '!='); break;
        case 40: each(1, 'i', 'i', a => `(-${a})`); break;
        case 41: shift('i', '<<'); break;
        case 42: shift('i', '>>'); break;
        case 43: each(1, 'i', 'f', (a, n) => `${vec('f', n)}(${a})`); break;
        case 45: { const d = op(), place = op(), r = op(), t = this.#texture(r); this.#put(d, 'f', `texelFetch(${t.name}, ${this.#see(place, t.axes, 'i')}, ${this.#see(place, [3], 'i')}).${pick(d.mask.map(a => r.swizzle[a]))}`); break; }
        case 47: each(1, 'f', 'f', a => `log2(${a})`); break;
        case 48: line('while (true) {'); break;
        case 49: compare('f', 'lessThan', '<'); break;
        case 50: each(3, 'f', 'f', (a, b, c) => `${a} * ${b} + ${c}`); break;
        case 51: each(2, 'f', 'f', (a, b) => `min(${a}, ${b})`); break;
        case 52: each(2, 'f', 'f', (a, b) => `max(${a}, ${b})`); break;
        case 54: { const d = op(), s = op(), kind = clamped || s.minus || s.abs ? 'f' : 'i'; this.#put(d, kind, this.#see(s, d.mask ?? [0], kind), clamped); break; }
        case 55: {
          const d = op(), [t, a, b] = [op(), op(), op()], axes = d.mask ?? [0], kind = clamped || [a, b].some(o => o.minus || o.abs) ? 'f' : 'i', one = axes.map(x => `(${this.#see(t, [x], 'i')} != 0 ? ${this.#see(a, [x], kind)} : ${this.#see(b, [x], kind)})`);
          this.#put(d, kind, axes.length === 1 ? one[0] : `${vec(kind, axes.length)}(${one.join(', ')})`, clamped);
          break;
        }
        case 56: each(2, 'f', 'f', (a, b) => `${a} * ${b}`); break;
        case 57: compare('f', 'notEqual', '!='); break;
        case 58: case 92: case 93: case 94: case 106: break;
        case 59: each(1, 'i', 'i', a => `~${a}`); break;
        case 60: each(2, 'i', 'i', (a, b) => `${a} | ${b}`); break;
        case 61: {
          const way = token >> 11 & 3, d = op(), level = this.#see(op(), [0], 'i'), r = op(), t = this.#texture(r);
          // Width, height, depth of a 3D picture (0 for others), and the number of sizes, which WebGL can't tell: 1
          const axes = d.mask.map(a => r.swizzle[a]), whole = axes.map(a => a < 2 || a === 2 && (t.kind === 'sampler3D' || t.kind === 'sampler2DArray') ? `textureSize(${t.name}, ${level}).${AXES[a]}` : a === 2 ? '0' : '1');
          const list = way === 2 ? whole : whole.map((w, i) => way === 1 && axes[i] < 2 ? `1.0 / float(${w})` : `float(${w})`), kind = way === 2 ? 'i' : 'f';
          this.#put(d, kind, list.length === 1 ? list[0] : `${vec(kind, list.length)}(${list.join(', ')})`);
          break;
        }
        case 62: line('return;'); break;
        case 63: line(`if (${asked()}) return;`); break;
        case 64: each(1, 'f', 'f', a => `roundEven(${a})`); break;
        case 65: each(1, 'f', 'f', a => `floor(${a})`); break;
        case 66: each(1, 'f', 'f', a => `ceil(${a})`); break;
        case 67: each(1, 'f', 'f', a => `trunc(${a})`); break;
        case 68: each(1, 'f', 'f', a => `inversesqrt(${a})`); break;
        case 69: sample(); break;
        // Compares with a shadow. There are none here
        case 70: case 71: { const d = op(); same(d, 'f', '1.0'); break; }
        case 72: sample(() => [{ lod: this.#see(op(), [0], 'f') }]); break;
        case 73: sample(t => [this.#see(op(), t.steep ?? t.axes, 'f'), this.#see(op(), t.steep ?? t.axes, 'f')]); break;
        case 74: sample(() => [{ bias: this.#see(op(), [0], 'f') }]); break;
        case 75: each(1, 'f', 'f', a => `sqrt(${a})`); break;
        case 76: line(`switch (${this.#see(op(), [0], 'i')}) {`); break;
        case 77: { const a = op(), b = op(), s = op(), lines = []; if (a.type !== NOTHING) lines.push([a, `sin(${this.#see(s, a.mask, 'f')})`]); if (b.type !== NOTHING) lines.push([b, `cos(${this.#see(s, b.mask, 'f')})`]); this.#both(lines, 'f', clamped); break; }
        case 78: two('u', (a, b) => `${a} / ${b}`, (a, b) => `${a} % ${b}`); break;
        case 79: compare('u', 'lessThan', '<'); break;
        case 80: compare('u', 'greaterThanEqual', '>='); break;
        case 83: each(2, 'u', 'u', (a, b) => `max(${a}, ${b})`); break;
        case 84: each(2, 'u', 'u', (a, b) => `min(${a}, ${b})`); break;
        case 85: shift('u', '>>'); break;
        case 86: each(1, 'u', 'f', (a, n) => `${vec('f', n)}(${a})`); break;
        case 87: each(2, 'i', 'i', (a, b) => `${a} ^ ${b}`); break;
        case 88: { const o = op(), kind = { 3: 'sampler2D', 5: 'sampler3D', 6: 'samplerCube', 8: 'sampler2DArray' }[token >> 11 & 31]; if (kind) this.dims.set(o.index[0].base, kind); break; }
        case 89: case 90: case 91: break;
        case 95: case 96: case 97: case 99: case 100: break;
        case 98: { const o = op(); const way = token >> 11 & 15; if (way === 1) this.flat.add(o.index[0].base); else if (way === 4 || way === 5 || way === 7) this.straight.add(o.index[0].base); break; }
        case 101: case 102: case 103: break;
        case 104: this.temps = view.getUint32(this.at, true); break;
        case 105: this.locals.push(`ivec4 x${view.getUint32(this.at, true)}[${view.getUint32(this.at + 4, true)}];`); break;
        // How far a picture would be made smaller here
        case 108: { const d = op(), place = op(), t = this.#texture(op()); op(); const uv = `${this.#see(place, [0, 1], 'f')} * vec2(textureSize(${t.name}, 0).xy)`; same(d, 'f', `max(0.0, 0.5 * log2(max(dot(dFdx(${uv}), dFdx(${uv})), dot(dFdy(${uv}), dFdy(${uv})))))`); break; }
        // The four points around a place, in the order DirectX gives them
        case 109: {
          const d = op(), place = op(), r = op(), t = this.#texture(r), which = AXES[op().swizzle?.[0] ?? 0], size = `vec2(textureSize(${t.name}, 0).xy)`, uv = this.#see(place, [0, 1], 'f'), far = t.axes.length > 2 ? `, ${this.#see(place, [2], 'f')}` : '';
          if (t.kind === 'samplerCube' || t.kind === 'sampler3D') throw new Error('This shader gathers from a kind of picture that isn\'t supported.');
          const spot = ([x, y]) => `textureLod(${t.name}, ${far ? 'vec3(' : ''}(floor(${uv} * ${size} - 0.5) + vec2(${x + (offset?.[0] ?? 0)}.5, ${y + (offset?.[1] ?? 0)}.5)) / ${size}${far ? far + ')' : ''}, 0.0).${which}`;
          this.#put(d, 'f', `vec4(${[[0, 1], [1, 1], [1, 0], [0, 0]].map(spot).join(', ')}).${pick(d.mask.map(a => r.swizzle[a]))}`, clamped);
          break;
        }
        case 130: case 131: { const d = op(), s = op(), axes = d.mask ?? [0]; this.#put(d, code === 130 ? 'i' : 'f', this.#every(axes.length, k => code === 130 ? `int(packHalf2x16(vec2(${this.#see(s, [axes[k]], 'f')}, 0.0)))` : `unpackHalf2x16(${this.#see(s, [axes[k]], 'u')}).x`, code === 130 ? 'i' : 'f')); break; }
        case 134: case 135: case 136: case 137: case 141: {
          const d = op(), s = op(), axes = d.mask ?? [0];
          this.helps.add('bits');
          this.#put(d, 'i', this.#every(axes.length, k => `${{ 134: 'bitsIn', 135: 'firstHigh', 136: 'firstLow', 137: 'firstSigned', 141: 'turnedBits' }[code]}(${this.#see(s, [axes[k]], 'i')})`));
          break;
        }
        case 139: each(3, 'i', 'i', (w, o, a, n) => this.#every(n, k => { const [x, y, z] = [w, o, a].map(e => this.#axis(e, k, n)); return `((${x} & 31) == 0 ? 0 : (${z} << max(0, 32 - (${x} & 31) - (${y} & 31))) >> (32 - (${x} & 31)))`; })); break;
        // Swaps two where asked
        case 142: {
          const a = op(), b = op(), t = op(), s = [op(), op()], one = (d, [x, y]) => this.#every(d.mask.length, k => `(${this.#see(t, [d.mask[k]], 'i')} != 0 ? ${this.#see(y, [d.mask[k]], 'i')} : ${this.#see(x, [d.mask[k]], 'i')})`);
          this.#both([[a, one(a, s)], [b, one(b, [s[1], s[0]])]].filter(([d]) => d.type !== NOTHING), 'i');
          break;
        }
        // Lists that only a program of the game could fill. A map can't, so they are empty
        case 161: case 162: break;
        case 165: case 167: { const d = op(); same(d, 'i', '0'); break; }
        case 129: each(1, 'f', 'f', a => `1.0 / ${a}`); break;
        // Groups of bits: how many, from where, out of or into what
        case 138: each(3, 'i', 'i', (w, o, a, n) => `${vec('i', n)}((${vec('u', n)}(${a}) >> ${vec('u', n)}(${o} & 31)) & ((${vec('u', n)}(1) << ${vec('u', n)}(${w} & 31)) - ${vec('u', n)}(1)))`); break;
        case 140: each(4, 'i', 'i', (w, o, a, b, n) => { const u = vec('u', n), mask = `(((${u}(1) << ${u}(${w} & 31)) - ${u}(1)) << ${u}(${o} & 31))`; return `${vec('i', n)}((${u}(${a}) << ${u}(${o} & 31)) & ${mask} | ${u}(${b}) & ~${mask})`; }); break;
        default: throw new Error(`This shader uses a command that isn't supported (${code}).`);
      }
      this.at = stop;
    }
    if (body.at(-1) === 'return;') body.pop();
  }

  #axis(e, k, n) { return n === 1 ? e : `(${e}).${AXES[k]}`; }
  #every(n, make, kind = 'i') { const all = Array.from({ length: n }, (_, k) => make(k)); return n === 1 ? all[0] : `${vec(kind, n)}(${all.join(', ')})`; }

  /** Two results of one command: both see what was there before. */
  #both(lines, kind, clamped) {
    if (lines.length === 1) { this.#put(lines[0][0], kind, lines[0][1], clamped); return; }
    this.body.push('{');
    lines.forEach(([d, e], i) => this.body.push(`${vec(kind, d.mask.length)} both${i} = ${e};`));
    lines.forEach(([d], i) => this.#put(d, kind, `both${i}`, clamped));
    this.body.push('}');
  }

  get registers() { return [...new Set(this.inputs.map(i => i.register))].filter(r => r < 64); }

  shade() {
    const temps = this.temps ? [`ivec4 ${Array.from({ length: this.temps }, (_, i) => `r${i} = ivec4(0)`).join(', ')};`] : [];
    if (this.table) temps.push(`ivec4 table[${this.table.length / 4}] = ivec4[${this.table.length / 4}](${Array.from({ length: this.table.length / 4 }, (_, i) => `ivec4(${this.table.slice(i * 4, i * 4 + 4).join(', ')})`).join(', ')});`);
    const picks = this.picks ? `ivec4 picked(int i) {\n${this.registers.map(r => `if (i == ${r}) return v${r};`).join('\n')}\nreturn ivec4(0);\n}\n` : '';
    return `${[...this.helps].map(h => HELP[h]).join('')}${picks}void shade() {\n${[...temps, ...this.locals, ...this.body].join('\n')}\n}\n`;
  }
}

/** Both parts of a shader → one text, as the rest of the viewer takes it. attributes: the names a mesh can have. */
export function translate(vertex, fragment, attributes) {
  const from = new Stage(vertex, false), to = new Stage(fragment, true), head = [[], []], first = [], last = [], begin = [], end = [];
  const POSITION = 1, VERTEX = 6, INSTANCE = 8, FRONT = 9;
  const flat = new Set(to.inputs.filter(i => to.flat.has(i.register) || i.whole).map(i => i.name));
  for (const o of from.outputs) if (o.whole) flat.add(o.name);
  // Evenly across the screen instead of along the surface: times the distance here, and divided by it there
  const straight = new Set(to.inputs.filter(i => to.straight.has(i.register) && !flat.has(i.name)).map(i => i.name));

  for (const i of from.inputs) {
    const put = e => first.push(`v${i.register}.${pick(i.mask)} = ${e}.${pick(i.mask.map((_, k) => k))};`);
    if (i.system === VERTEX) first.push(`v${i.register}.${pick(i.mask)} = int(gl_VertexID);`);
    else if (i.system === INSTANCE || !attributes.includes('in_' + i.name)) first.push(`v${i.register}.${pick(i.mask)} = ${i.mask.length > 1 ? `ivec${i.mask.length}(0)` : '0'};`);
    else { head[0].push(`in vec4 in_${i.name};`); put(i.whole ? `ivec4(in_${i.name})` : `floatBitsToInt(in_${i.name})`); }
  }
  const shared = new Set();
  for (const o of from.outputs) {
    const mask = pick(o.mask), short = pick(o.mask.map((_, k) => k));
    // Upside down and from far to near, as DirectX has it
    if (o.system === POSITION) last.push(`vec4 place = intBitsToFloat(o${o.register});`, 'gl_Position = vec4(place.x, -place.y, place.w - 2.0 * place.z, place.w);');
    else if (!o.system) {
      shared.add(o.name);
      head[0].push(flat.has(o.name) ? `flat out ivec4 vs_${o.name};` : `out vec4 vs_${o.name};`);
      last.push(`vs_${o.name} = ${flat.has(o.name) ? 'ivec4(0)' : 'vec4(0.0)'};`, `vs_${o.name}.${short} = ${flat.has(o.name) ? '' : 'intBitsToFloat'}(o${o.register}.${mask})${straight.has(o.name) ? ` * intBitsToFloat(o${from.outputs.find(p => p.system === POSITION)?.register ?? o.register}.w)` : ''};`);
    }
  }
  for (const i of to.inputs) {
    const mask = pick(i.mask), short = pick(i.mask.map((_, k) => k));
    if (i.system === POSITION) begin.push(`v${i.register} = floatBitsToInt(vec4(gl_FragCoord.xy, 1.0 - gl_FragCoord.z, 1.0 / gl_FragCoord.w));`);
    else if (i.system === FRONT) begin.push(`v${i.register}.${mask} = gl_FrontFacing ? -1 : 0;`);
    else if (shared.has(i.name)) {
      head[1].push(flat.has(i.name) ? `flat in ivec4 vs_${i.name};` : `in vec4 vs_${i.name};`);
      begin.push(`v${i.register}.${mask} = ${flat.has(i.name) ? '' : 'floatBitsToInt'}(vs_${i.name}.${short}${straight.has(i.name) ? ' * gl_FragCoord.w' : ''});`);
    } else begin.push(`v${i.register}.${mask} = ${i.mask.length > 1 ? `ivec${i.mask.length}(0)` : '0'};`);
  }
  const target = to.outputs.find(o => /^SV_TARGET0$/.test(o.name));
  if (target) { head[1].push('layout(location = 0) out vec4 SV_Target0;'); end.push(`SV_Target0 = intBitsToFloat(o${target.register});`); }
  if (to.body.some(l => l.startsWith('depth = '))) { head[1].push('int depth = 0;'); end.push('gl_FragDepth = 1.0 - intBitsToFloat(depth);'); }

  const part = (stage, i, before, after) => {
    const out = [...new Set(stage.outputs.map(o => o.register))].filter(r => r < 64);
    return [...stage.uniforms.values(), ...stage.samplers.values(), ...head[i], ...stage.registers.map(r => `ivec4 v${r} = ivec4(0);`), ...out.map(r => `ivec4 o${r} = ivec4(0);`)].join('\n')
      + `\n${stage.shade()}void main() {\n${before.join('\n')}\nshade();\n${after.join('\n')}\n}\n`;
  };
  return `#ifdef VERTEX\n${part(from, 0, first, last)}#endif\n#ifdef FRAGMENT\n${part(to, 1, begin, end)}#endif\n`;
}
