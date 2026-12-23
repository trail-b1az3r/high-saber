// Unpacks ASTC, which phones and headsets read themselves and most computers don't. Written from the Khronos Data Format Specification.
// Colours of 8 bits only: a block that needs more comes out in one colour that can't be missed, as graphics cards do it.

// How many values a number can have: its plain bits, and what comes on top: three (t) or five (q) times as many
const LEVELS = [[1], [0, 't'], [2], [0, 'q'], [1, 't'], [3], [1, 'q'], [2, 't'], [4], [2, 'q'], [3, 't'], [5], [3, 'q'], [4, 't'], [6], [4, 'q'], [5, 't'], [7], [5, 'q'], [6, 't'], [8]].map(([bits, more]) => ({ bits, more }));
const sizeOf = (count, { bits, more }) => count * bits + (more === 't' ? Math.ceil(8 * count / 5) : more === 'q' ? Math.ceil(7 * count / 3) : 0);

/** Repeats the bits of a number until there are `wanted`. */
const repeat = (v, bits, wanted) => { let made = 0, left = wanted; while (left > 0) { made |= left >= bits ? v << left - bits : v >> bits - left; left -= bits; } return made; };
// Where the bits above the lowest go, highest first, and what each three or five is worth
const COLOR = { t: [null, [204, '000000000'], [93, 'b000b0bb0'], [44, 'cb000cbcb'], [22, 'dcb000dcb'], [11, 'edcb000ed'], [5, 'fedcb000f']], q: [null, [113, '000000000'], [54, 'b0000bb00'], [26, 'cb0000cbc'], [13, 'dcb0000dc'], [6, 'edcb0000e']] };
const WEIGHT = { t: [[0, 32, 63], [50, '0000000'], [23, 'b000b0b'], [11, 'cb000cb']], q: [[0, 16, 32, 47, 63], [28, '0000000'], [13, 'b0000b0']] };
/** What every value of a level stands for. */
function meanings({ bits, more }, table, width) {
  const all = [];
  for (let v = 0; v < (more ? more === 't' ? 3 : 5 : 1) << bits; v++) {
    if (!more) { all.push(repeat(v, bits, width)); continue; }
    if (!bits) { all.push(table[more][0]?.[v] ?? 0); continue; }
    const low = v & (1 << bits) - 1, high = v >> bits, [times, places] = table[more][bits], a = low & 1 ? (1 << width + 1) - 1 : 0;
    const spread = [...places].reduce((sum, c) => sum << 1 | (c === '0' ? 0 : low >> c.charCodeAt(0) - 97 & 1), 0);
    all.push(a & 1 << width - 1 | (high * times + spread ^ a) >> 2);
  }
  return Uint8Array.from(all);
}
const COLORS = LEVELS.map(l => l.bits || !l.more ? meanings(l, COLOR, 8) : null), WEIGHTS = LEVELS.slice(0, 12).map(l => meanings(l, WEIGHT, 6).map(v => v > 32 ? v + 1 : v));

const TRITS = Array.from({ length: 256 }, (_, T) => {
  let c, t3, t4;
  if ((T >> 2 & 7) === 7) { c = (T >> 5) << 2 | T & 3; t3 = t4 = 2; } else { c = T & 31; if ((T >> 5 & 3) === 3) { t4 = 2; t3 = T >> 7; } else { t4 = T >> 7; t3 = T >> 5 & 3; } }
  const one = c & 1, two = c >> 1 & 1, three = c >> 2 & 1, four = c >> 3 & 1;
  if ((c & 3) === 3) return [four << 1 | three & ~four, c >> 4, 2, t3, t4];
  if ((c >> 2 & 3) === 3) return [c & 3, 2, 2, t3, t4];
  return [two << 1 | one & ~two, c >> 2 & 3, c >> 4, t3, t4];
});
const QUINTS = Array.from({ length: 128 }, (_, Q) => {
  if ((Q >> 1 & 3) === 3 && !(Q >> 5)) { const o = Q & 1; return [4, 4, o << 2 | (Q >> 4 & 1 & ~o) << 1 | Q >> 3 & 1 & ~o]; }
  let c, q2;
  if ((Q >> 1 & 3) === 3) { q2 = 4; c = (Q >> 3 & 3) << 3 | (~(Q >> 5) & 3) << 1 | Q & 1; } else { q2 = Q >> 5; c = Q & 31; }
  return (c & 7) === 5 ? [c >> 3, 4, q2] : [c & 7, c >> 3, q2];
});

/** Numbers packed one after another. take(at) gives one bit. */
function unpack(take, from, count, level, to) {
  const { bits, more } = level, end = from + sizeOf(count, level);
  let at = from;
  const next = n => { let v = 0; for (let i = 0; i < n; i++, at++) if (at < end) v |= take(at) << i; return v; };
  if (!more) { for (let i = 0; i < count; i++) to[i] = next(bits); return; }
  const parts = more === 't' ? [2, 2, 1, 2, 1] : [3, 2, 2], low = [];
  for (let i = 0; i < count; i += parts.length) {
    let all = 0, shift = 0;
    for (let k = 0; k < parts.length; k++) { low[k] = next(bits); all |= next(parts[k]) << shift; shift += parts[k]; }
    const high = (more === 't' ? TRITS : QUINTS)[all];
    for (let k = 0; k < parts.length && i + k < count; k++) to[i + k] = high[k] << bits | low[k];
  }
}

/** Which of the parts of a block a point belongs to. */
function partOf(seed, x, y, count, small) {
  if (small) { x <<= 1; y <<= 1; }
  seed += (count - 1) * 1024;
  let r = seed;
  r ^= r >>> 15; r = r - (r << 17) >>> 0; r = r + (r << 7) >>> 0; r = r + (r << 4) >>> 0; r = (r ^ r >>> 5) >>> 0; r = r + (r << 16) >>> 0; r ^= r >>> 7; r ^= r >>> 3; r ^= r << 6; r = (r ^ r >>> 17) >>> 0;
  const one = seed & 1, wide = seed & 2 ? 4 : 5, other = count === 3 ? 6 : 5, first = one ? wide : other, second = one ? other : wide;
  const s = i => { const v = r >>> i * 4 & 15; return v * v >> (i & 1 ? second : first); };
  const a = s(0) * x + s(1) * y + (r >>> 14) & 63, b = s(2) * x + s(3) * y + (r >>> 10) & 63, c = count < 3 ? 0 : s(4) * x + s(5) * y + (r >>> 6) & 63, d = count < 4 ? 0 : s(6) * x + s(7) * y + (r >>> 2) & 63;
  return a >= b && a >= c && a >= d ? 0 : b >= c && b >= d ? 1 : c >= d ? 2 : 3;
}

const byte = v => v < 0 ? 0 : v > 255 ? 255 : v;
/** The two colours a part goes between, as eight numbers. Null when it takes more than 8 bits for each. */
function ends(mode, v) {
  // An offset takes a bit from its base
  const steps = n => { for (let i = 0; i < n; i += 2) { const base = v[i], off = v[i + 1]; v[i] = base >> 1 | off & 128; let o = off >> 1 & 63; if (o & 32) o -= 64; v[i + 1] = o; } };
  const contract = (r, g, b, a) => [r + b >> 1, g + b >> 1, b, a];
  switch (mode) {
    case 0: return [v[0], v[0], v[0], 255, v[1], v[1], v[1], 255];
    case 1: { const l = v[0] >> 2 | v[1] & 192, h = Math.min(255, l + (v[1] & 63)); return [l, l, l, 255, h, h, h, 255]; }
    case 4: return [v[0], v[0], v[0], v[2], v[1], v[1], v[1], v[3]];
    case 5: { steps(4); const h = byte(v[0] + v[1]); return [v[0], v[0], v[0], v[2], h, h, h, byte(v[2] + v[3])]; }
    case 6: case 10: return [v[0] * v[3] >> 8, v[1] * v[3] >> 8, v[2] * v[3] >> 8, mode === 6 ? 255 : v[4], v[0], v[1], v[2], mode === 6 ? 255 : v[5]];
    case 8: case 12: {
      const a = mode === 8 ? 255 : v[6], b = mode === 8 ? 255 : v[7];
      return v[1] + v[3] + v[5] >= v[0] + v[2] + v[4] ? [v[0], v[2], v[4], a, v[1], v[3], v[5], b] : [...contract(v[1], v[3], v[5], b), ...contract(v[0], v[2], v[4], a)];
    }
    case 9: case 13: {
      steps(mode === 9 ? 6 : 8);
      const a = mode === 9 ? 255 : v[6], b = mode === 9 ? 255 : v[6] + v[7], sums = [v[0] + v[1], v[2] + v[3], v[4] + v[5]];
      return (v[1] + v[3] + v[5] >= 0 ? [v[0], v[2], v[4], a, ...sums, b] : [...contract(...sums, b), ...contract(v[0], v[2], v[4], a)]).map(byte);
    }
    default: return null;
  }
}

/** How a block is laid out: its grid of weights, how finely they are kept, and whether there are two of each. Null when there is no such block. */
function gridOf(mode) {
  let fine = mode >> 4 & 1, high = mode >> 9 & 1, double = mode >> 10 & 1, b, wide, tall;
  const a = mode >> 5 & 3;
  if (mode & 3) {
    fine |= (mode & 3) << 1;
    b = mode >> 7 & 3;
    [wide, tall] = [[b + 4, a + 2], [b + 8, a + 2], [a + 2, b + 8], mode & 256 ? [(b & 1) + 2, a + 2] : [a + 2, (b & 1) + 6]][mode >> 2 & 3];
  } else {
    if (!(mode >> 2 & 3)) return null;
    fine |= (mode >> 2 & 3) << 1;
    b = mode >> 9 & 3;
    const kind = mode >> 7 & 3;
    if (kind === 3 && a > 1) return null;
    [wide, tall] = [[12, a + 2], [a + 2, 12], [a + 6, b + 6], a ? [10, 6] : [6, 10]][kind];
    if (kind === 2) double = high = 0;
  }
  return { wide, tall, double, level: fine - 2 + 6 * high };
}

/** Blocks of across × down points → RGBA. */
export function astc(from, width, height, across, down) {
  const to = new Uint8Array(width * height * 4), grids = new Map(), colors = new Uint8Array(24), raw = new Uint8Array(64), weights = new Uint8Array(128), spots = new Uint8Array(across * down), shares = [new Uint8Array(across * down), new Uint8Array(across * down)];
  const small = across * down < 31;
  let start = 0;
  const bit = at => from[start + (at >> 3)] >> (at & 7) & 1, back = at => bit(127 - at), number = (at, n) => { let v = 0; for (let i = 0; i < n; i++) v |= bit(at + i) << i; return v; };
  const fill = (bx, by, color) => { for (let y = by; y < Math.min(height, by + down); y++) for (let x = bx; x < Math.min(width, bx + across); x++) to.set(color, (y * width + x) * 4); }, WRONG = [255, 0, 255, 255];
  for (let by = 0; by < height; by += down) for (let bx = 0; bx < width; bx += across, start += 16) {
    const mode = number(0, 11);
    if ((mode & 511) === 508) { fill(bx, by, mode & 512 ? WRONG : [9, 11, 13, 15].map(i => from[start + i])); continue; }
    if (!grids.has(mode)) grids.set(mode, gridOf(mode));
    const grid = grids.get(mode), count = grid && grid.wide * grid.tall * (grid.double + 1), level = grid && LEVELS[grid.level], used = grid && sizeOf(count, level), parts = number(11, 2) + 1;
    if (!grid || count > 64 || used < 24 || used > 96 || grid.wide > across || grid.tall > down || parts === 4 && grid.double) { fill(bx, by, WRONG); continue; }
    let end = 128 - used, at = 17;
    const modes = [];
    if (parts === 1) modes.push(number(13, 4));
    else {
      at = 29;
      const first = number(23, 6);
      if (!(first & 3)) for (let i = 0; i < parts; i++) modes.push(first >> 2);
      else {
        const more = 3 * parts - 4;
        end -= more;
        const all = first | number(end, more) << 6;
        for (let i = 0; i < parts; i++) modes.push((all >> 2 + i & 1) + (first & 3) - 1 << 2 | all >> 2 + parts + 2 * i & 3);
      }
    }
    if (grid.double) end -= 2;
    const second = grid.double ? number(end, 2) : -1, values = modes.reduce((sum, m) => sum + (m >> 2) * 2 + 2, 0);
    let finest = 20;
    while (finest >= 4 && sizeOf(values, LEVELS[finest]) > end - at) finest--;
    if (values > 18 || finest < 4) { fill(bx, by, WRONG); continue; }
    unpack(bit, at, values, LEVELS[finest], colors);
    let k = 0;
    const lines = modes.map(m => { const n = (m >> 2) * 2 + 2, v = Array.from(colors.subarray(k, k += n), c => COLORS[finest][c]); return ends(m, v); });
    unpack(back, 0, count, level, raw);
    for (let i = 0; i < count; i++) weights[i] = WEIGHTS[grid.level][raw[i]];
    // Between the weights of the grid it goes evenly
    const { wide, tall } = grid, planes = grid.double + 1, stepX = Math.floor((1024 + (across >> 1)) / (across - 1)), stepY = Math.floor((1024 + (down >> 1)) / (down - 1));
    for (let y = 0; y < down; y++) for (let x = 0; x < across; x++) {
      const gx = stepX * x * (wide - 1) + 32 >> 6, gy = stepY * y * (tall - 1) + 32 >> 6, fx = gx & 15, fy = gy & 15, i = (gy >> 4) * wide + (gx >> 4), both = fx * fy + 8 >> 4;
      for (let p = 0; p < planes; p++) {
        const w = j => weights[j * planes + p] ?? 0;
        shares[p][y * across + x] = (w(i) * (16 - fx - fy + both) + (fx ? w(i + 1) * (fx - both) : 0) + (fy ? w(i + wide) * (fy - both) : 0) + (both ? w(i + wide + 1) * both : 0) + 8) >> 4;
      }
      spots[y * across + x] = 0;
    }
    if (parts > 1) { const seed = number(13, 10); for (let y = 0; y < down; y++) for (let x = 0; x < across; x++) spots[y * across + x] = partOf(seed, x, y, parts, small); }
    for (let y = 0; y < down && by + y < height; y++) for (let x = 0; x < across && bx + x < width; x++) {
      const i = y * across + x, line = lines[spots[i]] ?? [...WRONG, ...WRONG], o = ((by + y) * width + bx + x) * 4;
      for (let c = 0; c < 4; c++) { const w = shares[c === second ? 1 : 0][i]; to[o + c] = (line[c] * 257 * (64 - w) + line[4 + c] * 257 * w + 32 >> 6) >> 8; }
    }
  }
  return to;
}
