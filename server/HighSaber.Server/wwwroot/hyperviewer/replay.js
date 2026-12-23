// Reads a replay (.bsor) and says where head and hands were at any time.

const EVENTS = ['good', 'bad', 'miss', 'bomb'];
const POSE = 7, FRAME = 3 * POSE;

export function readReplay(buffer) {
  const view = new DataView(buffer);
  let at = 0;
  const i32 = () => view.getInt32((at += 4) - 4, true), f32 = () => view.getFloat32((at += 4) - 4, true), flag = () => view.getUint8(at++) !== 0;
  const three = () => [f32(), f32(), f32()];
  const word = () => { const size = i32(); if (size < 0 || at + size > buffer.byteLength) throw new Error('This replay is damaged.'); return new TextDecoder().decode(new Uint8Array(buffer, (at += size) - size, size)); };
  const many = read => { const count = i32(); if (count < 0 || count > buffer.byteLength) throw new Error('This replay is damaged.'); return Array.from({ length: count }, read); };
  if (i32() !== 0x442d3d69 || view.getUint8(at++) !== 1) throw new Error('This isn\'t a replay.');

  const made = { info: {}, times: new Float32Array(0), poses: new Float32Array(0), notes: [], walls: [], heights: [], pauses: [] };
  while (at < buffer.byteLength) {
    const part = view.getUint8(at++);
    if (part === 0) {
      for (const name of ['version', 'gameVersion', 'timestamp', 'playerId', 'playerName']) made.info[name] = word();
      // Some recorders count letters instead of bytes in the name. What follows is short, so look for it
      while (at + 4 < buffer.byteLength && ![5, 6, 8].includes(view.getInt32(at, true))) at++;
      for (const name of ['platform', 'tracking', 'headset', 'controller', 'hash', 'song', 'mapper', 'difficulty']) made.info[name] = word();
      made.info.score = i32();
      for (const name of ['mode', 'environment', 'modifiers']) made.info[name] = word();
      made.info.jumpDistance = f32();
      made.info.leftHanded = flag();
      for (const name of ['height', 'startTime', 'failTime', 'speed']) made.info[name] = f32();
    } else if (part === 1) {
      const count = i32();
      if (count < 0 || at + count * 92 > buffer.byteLength) throw new Error('This replay is damaged.');
      made.times = new Float32Array(count);
      made.poses = new Float32Array(count * FRAME);
      for (let i = 0; i < count; i++) {
        made.times[i] = f32();
        at += 4;
        for (let k = 0; k < FRAME; k++) made.poses[i * FRAME + k] = f32();
      }
    } else if (part === 2) made.notes = many(() => {
      const note = { id: i32(), time: f32(), spawn: f32(), event: EVENTS[i32()] };
      if (note.event !== 'good' && note.event !== 'bad') return note;
      at += 4;
      note.cut = { speed: f32(), direction: three(), saber: i32(), timing: f32(), angleOff: f32(), point: three(), normal: three(), distance: f32(), angle: f32(), before: f32(), after: f32() };
      return note;
    });
    else if (part === 3) made.walls = many(() => ({ id: i32(), energy: f32(), time: f32(), spawn: f32() }));
    else if (part === 4) made.heights = many(() => ({ height: f32(), time: f32() }));
    else if (part === 5) made.pauses = many(() => { const seconds = Number(view.getBigInt64(at, true)); at += 8; return { seconds, time: f32() }; });
    // Newer parts, which the viewer doesn't use, come after the ones above
    else break;
  }
  return made;
}

/** Where a thrown or spun saber is at a time (section TRIK), or null while it is in the hand. Stretches are in time order. */
export function trickAt(stretches, time) {
  if (!stretches?.length) return null;
  let low = 0, high = stretches.length - 1;
  while (low < high) { const middle = low + high + 1 >> 1; if (stretches[middle].t[0] <= time) low = middle; else high = middle - 1; }
  const { t, p } = stretches[low];
  if (time < t[0] || time > t[t.length - 1]) return null;
  let a = 0, b = t.length - 1;
  while (b - a > 1) { const middle = a + b >> 1; if (t[middle] <= time) a = middle; else b = middle; }
  const span = t[b] - t[a], f = span > 0 ? (time - t[a]) / span : 0, A = a * 7, B = b * 7;
  const sign = p[A + 3] * p[B + 3] + p[A + 4] * p[B + 4] + p[A + 5] * p[B + 5] + p[A + 6] * p[B + 6] < 0 ? -1 : 1;
  const rotation = [3, 4, 5, 6].map(k => p[A + k] * (1 - f) + p[B + k] * f * sign), length = Math.hypot(...rotation) || 1;
  return { position: [0, 1, 2].map(k => p[A + k] * (1 - f) + p[B + k] * f), rotation: rotation.map(v => v / length) };
}

/** Head, left and right hand at a time in the song: each { position, rotation }, between two frames. */
export function posesAt({ times, poses }, time) {
  if (!times.length) return null;
  let low = 0, high = times.length - 1;
  while (high - low > 1) { const middle = low + high >> 1; if (times[middle] <= time) low = middle; else high = middle; }
  const span = times[high] - times[low], t = span > 0 ? Math.min(1, Math.max(0, (time - times[low]) / span)) : 0;
  return ['head', 'left', 'right'].reduce((made, name, i) => {
    const a = low * FRAME + i * POSE, b = high * FRAME + i * POSE, mix = (k, sign = 1) => poses[a + k] * (1 - t) + poses[b + k] * t * sign;
    // The short way around
    const sign = poses[a + 3] * poses[b + 3] + poses[a + 4] * poses[b + 4] + poses[a + 5] * poses[b + 5] + poses[a + 6] * poses[b + 6] < 0 ? -1 : 1;
    const rotation = [mix(3, sign), mix(4, sign), mix(5, sign), mix(6, sign)], length = Math.hypot(...rotation) || 1;
    made[name] = { position: [mix(0), mix(1), mix(2)], rotation: rotation.map(v => v / length) };
    return made;
  }, {});
}
