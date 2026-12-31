// An MP4 file of H.264 pictures and AAC sound, which phones play with their video chip and keep among their photos.

const text = s => Uint8Array.from(s, c => c.charCodeAt(0));
const u32 = (...values) => { const b = new Uint8Array(values.length * 4), v = new DataView(b.buffer); values.forEach((n, i) => v.setUint32(i * 4, n)); return b; };
const u16 = (...values) => { const b = new Uint8Array(values.length * 2), v = new DataView(b.buffer); values.forEach((n, i) => v.setUint16(i * 2, n)); return b; };
const size = parts => parts.reduce((s, p) => s + p.length, 0);
/** A box: its length, its name, then what is in it. */
const box = (name, ...parts) => { const inside = parts.flat(Infinity); return [u32(size(inside) + 8), text(name), ...inside]; };
const full = (name, version, flags, ...parts) => box(name, u32(version * 2 ** 24 + flags), ...parts);
const MATRIX = u32(0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000), MOVIE = 1000;

/** One after another as [how many, value], as the tables have them. */
function runs(values) {
  const all = [];
  for (const v of values) if (all.length && all.at(-1)[1] === v) all.at(-1)[0]++; else all.push([1, v]);
  return all;
}

/**
 * video: { chunks: [{ time (µs), key, data }], description }, in the order they were encoded. audio: null, or { chunks: [{ data }], description, delay, rate }, in
 * which delay is how many samples the encoder put before the song. duration: seconds. Gives a Blob.
 */
export function mp4({ width, height, fps, duration, video, audio }) {
  const tracks = [videoTrack({ width, height, fps, video }), ...(audio?.chunks.length ? [audioTrack(audio)] : [])];
  // A second of pictures, then the sound of that second, so that it can be played from anywhere without searching
  const pieces = [], next = tracks.map(() => 0);
  for (let until = 1; tracks.some((t, i) => next[i] < t.samples.length); until++) tracks.forEach((t, i) => {
    const from = next[i];
    while (next[i] < t.samples.length && t.starts[next[i]] < until * t.scale) next[i]++;
    if (next[i] > from) pieces.push({ track: t, from, to: next[i] });
  });
  const head = box('ftyp', text('isom'), u32(0x200), text('isomiso2avc1mp41')).flat(Infinity);
  const moov = start => {
    let at = start;
    for (const t of tracks) t.chunks = [];
    for (const { track, from, to } of pieces) { track.chunks.push({ at, count: to - from }); for (let i = from; i < to; i++) at += track.samples[i].length; }
    return box('moov',
      full('mvhd', 0, 0, u32(0, 0, MOVIE, Math.round(duration * MOVIE), 0x10000), u16(0x100, 0), u32(0, 0), MATRIX, u32(0, 0, 0, 0, 0, 0), u32(tracks.length + 1)),
      tracks.map((t, i) => trak(t, i + 1, duration))).flat(Infinity);
  };
  // Where the pictures begin depends on how long the index is, which doesn't depend on where they begin
  const index = moov(size(head) + size(moov(0)) + 8), data = pieces.flatMap(({ track, from, to }) => track.samples.slice(from, to));
  return new Blob([...head, ...index, u32(size(data) + 8), text('mdat'), ...data], { type: 'video/mp4' });
}

function trak(t, id, duration) {
  const { width = 0, height = 0 } = t, sound = !t.width, whole = Math.round(duration * MOVIE), last = t.starts.length ? t.starts.at(-1) + t.long : 0;
  return box('trak',
    full('tkhd', 0, 3, u32(0, 0, id, 0, whole, 0, 0), u16(0, 0, sound ? 0x100 : 0, 0), MATRIX, u32(width * 65536, height * 65536)),
    box('edts', full('elst', 0, 0, u32(1, whole, t.skip, 0x10000))),
    box('mdia',
      full('mdhd', 0, 0, u32(0, 0, t.scale, last), u16(0x55c4, 0)),
      full('hdlr', 0, 0, u32(0), text(sound ? 'soun' : 'vide'), u32(0, 0, 0), text('HyperViewer\0')),
      box('minf',
        sound ? full('smhd', 0, 0, u32(0)) : full('vmhd', 0, 1, u32(0, 0)),
        box('dinf', full('dref', 0, 0, u32(1), full('url ', 0, 1))),
        box('stbl',
          full('stsd', 0, 0, u32(1), t.kind),
          table('stts', runs(t.starts.map((s, i) => (t.starts[i + 1] ?? s + t.long) - s))),
          t.late?.some(Boolean) ? table('ctts', runs(t.late)) : [],
          t.keys ? full('stss', 0, 0, u32(t.keys.length, ...t.keys)) : [],
          full('stsc', 0, 0, u32(t.chunks.length), t.chunks.map((c, i) => u32(i + 1, c.count, 1))),
          full('stsz', 0, 0, u32(0, t.samples.length), t.samples.map(s => u32(s.length))),
          full('stco', 0, 0, u32(t.chunks.length), t.chunks.map(c => u32(c.at)))))));
}
const table = (name, rows) => full(name, 0, 0, u32(rows.length), rows.map(r => u32(...r)));

function videoTrack({ width, height, fps, video }) {
  // Pictures are stored in the order they are decoded, which isn't always the one they are shown in. None is shown before it is decoded
  const scale = fps * 1000, shown = video.chunks.map(c => Math.round(c.time * scale / 1e6)), starts = [...shown].sort((a, b) => a - b), skip = Math.max(0, ...starts.map((s, i) => s - shown[i]));
  return {
    width, height, scale, starts, skip, long: 1000, samples: video.chunks.map(c => c.data), late: shown.map((s, i) => s + skip - starts[i]), keys: video.chunks.flatMap((c, i) => c.key ? [i + 1] : []),
    kind: box('avc1', u16(0, 0, 0, 1), new Uint8Array(16), u16(width, height), u32(0x480000, 0x480000, 0), u16(1), new Uint8Array(32), u16(0x18, 0xffff), box('avcC', video.description)),
  };
}

/**
 * What an AAC decoder has to know, two bytes or a few more. Safari gives it inside of the elements around it, as Apple's encoder does: each a number, a
 * length of 7 bits a byte, and what is in it.
 */
export function aacAbout(bytes) {
  // The bytes themselves never begin with the number of such an element
  if (bytes[0] !== 3 && bytes[0] !== 4) return bytes;
  for (let at = 0; at < bytes.length;) {
    const id = bytes[at++];
    let long = 0, b;
    do { b = bytes[at++]; long = long * 128 + (b & 127); } while (b & 128);
    if (id === 5) return bytes.slice(at, at + long);
    if (id === 3) { const more = bytes[at + 2]; at += 3 + (more & 128 ? 2 : 0) + (more & 64 ? 1 + bytes[at + 3 + (more & 128 ? 2 : 0)] : 0) + (more & 32 ? 2 : 0); } else at += id === 4 ? 13 : long;
  }
  // AAC-LC, 48 kHz, stereo
  return Uint8Array.of(0x11, 0x90);
}

function audioTrack({ chunks, description, delay, rate }) {
  // MPEG-4's own way to say what the sound is: elements with a number and a length
  const part = (id, ...inside) => { const b = inside.flat(Infinity); return [Uint8Array.of(id, size(b)), ...b]; };
  const about = part(3, u16(1), Uint8Array.of(0), part(4, Uint8Array.of(0x40, 0x15, 0, 0, 0), u32(0, 0), part(5, aacAbout(description))), part(6, Uint8Array.of(2)));
  return { scale: rate, starts: chunks.map((_, i) => i * 1024), skip: delay, long: 1024, samples: chunks.map(c => c.data), kind: box('mp4a', u16(0, 0, 0, 1), u32(0, 0), u16(2, 16, 0, 0), u32(rate * 65536), full('esds', 0, 0, about)) };
}
