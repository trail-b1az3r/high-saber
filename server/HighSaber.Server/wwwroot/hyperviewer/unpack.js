// The packings that Unity bundles and maps use.

/** LZ4 without a frame, as bundles and shaders have it. */
export function lz4(from, size) {
  const to = new Uint8Array(size);
  let at = 0, out = 0;
  while (at < from.length) {
    const token = from[at++];
    let count = token >> 4;
    if (count === 15) for (let more = 255; more === 255;) count += more = from[at++];
    to.set(from.subarray(at, at + count), out);
    at += count; out += count;
    if (at >= from.length) break;
    const back = from[at++] | from[at++] << 8;
    if (back === 0 || back > out) throw new Error('This file is damaged.');
    count = token & 15;
    if (count === 15) for (let more = 255; more === 255;) count += more = from[at++];
    count += 4;
    if (back >= count) to.copyWithin(out, out - back, out - back + count), out += count;
    else for (let i = 0; i < count; i++, out++) to[out] = to[out - back];
  }
  return to;
}

/** LZMA1 with its five bytes of settings in front, after the LZMA specification. */
export function lzma(from, size) {
  const settings = from[0], lc = settings % 9, lp = Math.floor(settings / 9) % 5, pb = Math.floor(settings / 45), to = new Uint8Array(size);
  const odds = count => new Uint16Array(count).fill(1024);
  const literal = odds(0x300 << lc + lp), isMatch = odds(192), isRep = odds(12), isRep0 = odds(12), isRep1 = odds(12), isRep2 = odds(12), isRep0Long = odds(192);
  const slots = [odds(64), odds(64), odds(64), odds(64)], special = odds(115), aligned = odds(16);
  const lengths = () => ({ choice: odds(2), low: Array.from({ length: 16 }, () => odds(8)), mid: Array.from({ length: 16 }, () => odds(8)), high: odds(256) });
  const matchLength = lengths(), repLength = lengths();
  let at = 5, range = 0xFFFFFFFF, code = 0, out = 0, state = 0, r0 = 0, r1 = 0, r2 = 0, r3 = 0;
  at++;
  for (let i = 0; i < 4; i++) code = (code << 8 | from[at++]) >>> 0;
  const bit = (p, i) => {
    const bound = (range >>> 11) * p[i];
    let got;
    if (code < bound) { range = bound; p[i] += 2048 - p[i] >> 5; got = 0; } else { range -= bound; code -= bound; p[i] -= p[i] >> 5; got = 1; }
    if (range < 0x1000000) { range = range * 256 >>> 0; code = (code << 8 | from[at++]) >>> 0; }
    return got;
  };
  const tree = (p, bits) => { let m = 1; for (let i = 0; i < bits; i++) m = m << 1 | bit(p, m); return m - (1 << bits); };
  const reverse = (p, bits, base = 0) => { let m = 1, value = 0; for (let i = 0; i < bits; i++) { const b = bit(p, base + m); m = m << 1 | b; value |= b << i; } return value; };
  const direct = bits => {
    let value = 0;
    while (bits--) {
      range >>>= 1;
      if (code >= range) { code -= range; value = value * 2 + 1; } else value *= 2;
      if (range < 0x1000000) { range = range * 256 >>> 0; code = (code << 8 | from[at++]) >>> 0; }
    }
    return value;
  };
  const length = (l, place) => bit(l.choice, 0) === 0 ? tree(l.low[place], 3) : bit(l.choice, 1) === 0 ? 8 + tree(l.mid[place], 3) : 16 + tree(l.high, 8);
  while (out < size) {
    const place = out & (1 << pb) - 1;
    if (bit(isMatch, (state << 4) + place) === 0) {
      const before = out ? to[out - 1] : 0, base = 0x300 * (((out & (1 << lp) - 1) << lc) + (before >> 8 - lc));
      let symbol = 1;
      if (state >= 7) {
        let match = to[out - r0 - 1];
        do {
          const m = match >> 7 & 1; match <<= 1;
          const b = bit(literal, base + (1 + m << 8) + symbol);
          symbol = symbol << 1 | b;
          if (m !== b) break;
        } while (symbol < 0x100);
      }
      while (symbol < 0x100) symbol = symbol << 1 | bit(literal, base + symbol);
      to[out++] = symbol;
      state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
      continue;
    }
    let count;
    if (bit(isRep, state) !== 0) {
      if (bit(isRep0, state) === 0) {
        if (bit(isRep0Long, (state << 4) + place) === 0) { state = state < 7 ? 9 : 11; to[out] = to[out - r0 - 1]; out++; continue; }
      } else {
        let distance;
        if (bit(isRep1, state) === 0) distance = r1;
        else { if (bit(isRep2, state) === 0) distance = r2; else { distance = r3; r3 = r2; } r2 = r1; }
        r1 = r0; r0 = distance;
      }
      count = length(repLength, place);
      state = state < 7 ? 8 : 11;
    } else {
      r3 = r2; r2 = r1; r1 = r0;
      count = length(matchLength, place);
      state = state < 7 ? 7 : 10;
      const slot = tree(slots[Math.min(count, 3)], 6);
      if (slot < 4) r0 = slot;
      else {
        const bits = (slot >> 1) - 1, start = (2 | slot & 1) * 2 ** bits;
        r0 = slot < 14 ? start + reverse(special, bits, start - slot) : start + direct(bits - 4) * 16 + reverse(aligned, 4);
      }
      if (r0 === 0xFFFFFFFF) break;
    }
    if (r0 >= out) throw new Error('This file is damaged.');
    for (count += 2; count > 0 && out < size; count--, out++) to[out] = to[out - r0 - 1];
  }
  return to;
}

const inflate = async bytes => new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(new DecompressionStream('deflate-raw'))).arrayBuffer());

/** The files of a zip by their name without folders, in small letters. Each is unpacked when it is asked for. */
export function unzip(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.length), files = new Map();
  let end = bytes.length - 22;
  while (end >= 0 && view.getUint32(end, true) !== 0x06054b50) end--;
  if (end < 0) throw new Error('This isn\'t a map file.');
  let at = view.getUint32(end + 16, true);
  for (let left = view.getUint16(end + 10, true); left > 0 && view.getUint32(at, true) === 0x02014b50; left--) {
    const method = view.getUint16(at + 10, true), packed = view.getUint32(at + 20, true), name = view.getUint16(at + 28, true), start = view.getUint32(at + 42, true);
    const path = new TextDecoder().decode(bytes.subarray(at + 46, at + 46 + name));
    files.set(path.split(/[\\/]/).at(-1).toLowerCase(), () => {
      const data = start + 30 + view.getUint16(start + 26, true) + view.getUint16(start + 28, true), part = bytes.subarray(data, data + packed);
      if (method !== 0 && method !== 8) throw new Error('This map is packed in a way that isn\'t supported.');
      return method === 0 ? Promise.resolve(part) : inflate(part);
    });
    at += 46 + name + view.getUint16(at + 30, true) + view.getUint16(at + 32, true);
  }
  return files;
}
