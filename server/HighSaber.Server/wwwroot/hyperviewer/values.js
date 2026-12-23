// Values that change over time, the way Heck maps write them: points with easings, on tracks.
// Everything is asked for by time and keeps nothing, so jumping in the song shows the same as playing up to there.

const { PI, sin, cos, sqrt } = Math;
const ins = {
  Sine: t => 1 - cos(t * PI / 2), Quad: t => t ** 2, Cubic: t => t ** 3, Quart: t => t ** 4, Quint: t => t ** 5,
  Expo: t => t === 0 ? 0 : 2 ** (10 * (t - 1)), Circ: t => 1 - sqrt(Math.max(0, 1 - t * t)),
  Back: t => t ** 3 - t * sin(t * PI), Elastic: t => sin(13 * PI / 2 * t) * 2 ** (10 * (t - 1)), Bounce: t => 1 - bounce(1 - t),
};
function bounce(t) {
  if (t < 4 / 11) return 121 * t * t / 16;
  if (t < 8 / 11) return 363 / 40 * t * t - 99 / 10 * t + 17 / 5;
  if (t < 9 / 10) return 4356 / 361 * t * t - 35442 / 1805 * t + 16061 / 1805;
  return 54 / 5 * t * t - 513 / 25 * t + 268 / 25;
}
const easings = new Map([['easeLinear', t => t], ['easeStep', t => t < 1 ? 0 : 1]]);
for (const [name, ease] of Object.entries(ins)) {
  easings.set('easeIn' + name, ease);
  easings.set('easeOut' + name, t => 1 - ease(1 - t));
  easings.set('easeInOut' + name, t => t < .5 ? ease(2 * t) / 2 : 1 - ease(2 - 2 * t) / 2);
}
export const eased = (name, t) => (easings.get(name) ?? easings.get('easeLinear'))(t);

/** Unity's order: around z, then x, then y. Degrees in, [x, y, z, w] out. */
export function turn([x, y, z]) {
  const h = PI / 360, sx = sin(x * h), cx = cos(x * h), sy = sin(y * h), cy = cos(y * h), sz = sin(z * h), cz = cos(z * h);
  return [cy * sx * cz + sy * cx * sz, sy * cx * cz - cy * sx * sz, cy * cx * sz - sy * sx * cz, cy * cx * cz + sy * sx * sz];
}

const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);

export function slerp(a, b, t) {
  let dot = a.reduce((sum, v, i) => sum + v * b[i], 0);
  if (dot < 0) { b = b.map(v => -v); dot = -dot; }
  let one = 1 - t, two = t;
  if (dot < .9995) { const angle = Math.acos(dot), all = sin(angle); one = sin(one * angle) / all; two = sin(two * angle) / all; }
  const made = a.map((v, i) => v * one + b[i] * two), length = Math.hypot(...made);
  return made.map(v => v / length);
}

/** Values that come from the game while it is played. read(name, seconds) gives numbers, rotations as [x, y, z, w]. seconds(beat) is when that is. */
export const live = { time: 0, read: null, seconds: beat => beat };

/** The other way round than turn. */
function angles([x, y, z, w]) {
  const h = 180 / PI;
  return [Math.asin(Math.max(-1, Math.min(1, 2 * (w * x - y * z)))) * h, Math.atan2(2 * (x * z + w * y), 1 - 2 * (x * x + y * y)) * h, Math.atan2(2 * (x * y + w * z), 1 - 2 * (x * x + z * z)) * h];
}

/** One such value: "baseHeadPosition", with ".xz" for some of its numbers, and with ".s5" smoothed. The higher the number, the faster it follows. */
function base(text) {
  const [name, ...more] = text.split('.'), part = more.find(m => /^[xyzw]+$/.test(m)), speed = +(more.find(m => /^s\d/.test(m))?.slice(1).replace('_', '.') ?? 0), turns = name.endsWith('Rotation');
  const picks = part && [...part].map(c => 'xyzw'.indexOf(c)), size = /Color/.test(name) ? 4 : /(Position|Rotation|Scale)$/.test(name) ? 3 : 1;
  const get = time => {
    let value = live.read?.(name, time) ?? (turns ? [0, 0, 0, 1] : Array(size).fill(0));
    if (speed) {
      // What it was shortly before counts too, less and less. The same moment gives the same, however it was reached
      const sum = value.map(() => 0), steps = 16;
      let all = 0;
      for (let i = 0; i < steps; i++) {
        const back = i / steps * 4, w = Math.exp(-back), v = i ? live.read?.(name, time - back / speed) ?? value : value, sign = turns && v.reduce((s, n, k) => s + n * value[k], 0) < 0 ? -1 : 1;
        v.forEach((n, k) => { sum[k] += n * w * sign; });
        all += w;
      }
      value = sum.map(n => n / all);
      if (turns) { const length = Math.hypot(...value) || 1; value = value.map(n => n / length); }
    }
    if (turns) value = angles(value);
    return picks ? picks.map(i => value[i] ?? 0) : value;
  };
  return { size: picks?.length ?? size, get };
}

const OPS = { opAdd: (a, b) => a + b, opSub: (a, b) => a - b, opMul: (a, b) => a * b, opDiv: (a, b) => b ? a / b : 0, opNone: a => a };
/** One point: numbers and live values, then its time, easing, and what else is done to the numbers, which can have the same done to it. */
function reading(row, size) {
  const parts = [], words = [], steps = [];
  let have = 0, time, alive = false;
  for (const v of row) {
    if (typeof v === 'number') { if (have < size) { parts.push([v]); have++; } else time ??= v; }
    else if (Array.isArray(v)) { const step = reading(v, size); if (step) { steps.push(step); alive ||= step.alive; } }
    else if (typeof v === 'string' && v.startsWith('base')) { const b = base(v); parts.push(b.get); have += b.size; alive = true; }
    else if (typeof v === 'string') words.push(v);
  }
  if (have < size) return null;
  const make = now => {
    let value = parts.flatMap(p => typeof p === 'function' ? p(now) : p).slice(0, size);
    for (const step of steps) { const other = step.make(now); value = value.map((v, i) => step.op(v, other[i])); }
    return value;
  };
  return { make, alive, time: time ?? 0, op: OPS[words.find(w => w in OPS)] ?? OPS.opNone, ease: words.find(w => w.startsWith('ease')), smooth: words.includes('splineCatmullRom') };
}

/** Points of `size` numbers. With turns, the numbers are degrees and come out as a quaternion. */
export class Points {
  constructor(given, size, turns = false) {
    // One value alone stays the same all the time
    const list = Array.isArray(given) ? given : [given], single = !list.some(Array.isArray) || !Array.isArray(list[0]) && list.some(v => typeof v === 'number' || typeof v === 'string' && v.startsWith('base'));
    this.turns = turns;
    this.alive = false;
    this.points = (single ? [list] : list.filter(Array.isArray)).map(row => {
      const read = reading(row, size);
      if (!read) throw new Error('This map has an animation that can\'t be read.');
      const { ease, smooth, time, alive, make } = read, all = now => turns ? turn(make(now)) : make(now);
      this.alive ||= alive;
      const point = { time: single ? 0 : time, ease, smooth };
      return Object.defineProperty(point, 'value', alive ? { get: () => all(live.moment ?? live.time) } : { value: all(0) });
    });
    if (!this.points.length) throw new Error('This map has an animation that can\'t be read.');
  }

  /** The end as it was at a beat: what takes no time keeps the live values of that moment. */
  kept(beat) {
    if (!this.alive) return this.points.at(-1).value;
    const before = live.moment;
    live.moment = live.seconds(beat);
    try { return this.points.at(-1).value; } finally { live.moment = before; }
  }

  at(time) {
    const p = this.points;
    if (time <= p[0].time) return p[0].value;
    if (time >= p.at(-1).time) return p.at(-1).value;
    let low = 0, high = p.length - 1;
    while (high - low > 1) { const middle = low + high >> 1; if (p[middle].time <= time) low = middle; else high = middle; }
    const a = p[low], b = p[high], span = b.time - a.time, t = eased(b.ease, span > 0 ? (time - a.time) / span : 1);
    if (this.turns) return slerp(a.value, b.value, t);
    if (!b.smooth) return mix(a.value, b.value, t);
    const before = (p[low - 1] ?? a).value, after = (p[high + 1] ?? b).value;
    return a.value.map((v, i) => {
      const w = b.value[i], o = before[i], n = after[i];
      return .5 * (2 * v + (w - o) * t + (2 * o - 5 * v + 4 * w - n) * t * t + (3 * v - o - 3 * w + n) * t ** 3);
    });
  }
}

/** How many numbers each animated property has. */
export const SIZES = { offsetPosition: 3, localRotation: 3, offsetWorldRotation: 3, scale: 3, position: 3, localPosition: 3, rotation: 3, definitePosition: 3, color: 4, dissolve: 1, dissolveArrow: 1, interactable: 1, time: 1 };
const TURNS = new Set(['localRotation', 'offsetWorldRotation', 'rotation']);

/** The last entry that began at or before the time. Entries are in order. */
function latest(entries, time) {
  let low = 0, high = entries.length;
  while (low < high) { const middle = low + high >> 1; if (entries[middle].start <= time) low = middle + 1; else high = middle; }
  return low - 1;
}

/** Everything that AnimateTrack and AssignPathAnimation do in a map. Times are in beats. */
export class Tracks {
  #animate = new Map();
  #paths = new Map();

  constructor(events, definitions = {}, problems = new Set()) {
    for (const event of [...events].sort((a, b) => a.b - b.b)) {
      const path = event.t === 'AssignPathAnimation';
      if (!path && event.t !== 'AnimateTrack') continue;
      const { track, duration = 0, easing, repeat = 0 } = event.d ?? {};
      for (const [property, size] of Object.entries(SIZES)) {
        let value = event.d?.[property];
        if (value === undefined) continue;
        if (typeof value === 'string') value = definitions[value] ?? (value.startsWith('base') ? [value] : undefined);
        let points = null;
        try { points = value == null ? null : new Points(value, size, TURNS.has(property)); } catch (e) { problems.add(e.message); continue; }
        for (const name of [track].flat()) {
          const all = path ? this.#paths : this.#animate, key = `${name}\n${property}`;
          if (!all.has(key)) all.set(key, []);
          all.get(key).push({ start: event.b, duration, easing, repeat, points });
        }
      }
    }
  }

  /** What a track's property is at a beat, or null when nothing has set it. */
  value(track, property, beat) {
    const entries = this.#animate.get(`${track}\n${property}`), entry = entries?.[latest(entries, beat)];
    if (!entry?.points) return null;
    if (!(entry.duration > 0)) return entry.points.kept(entry.start);
    const runs = (beat - entry.start) / entry.duration;
    return entry.points.at(eased(entry.easing, runs >= entry.repeat + 1 ? 1 : runs % 1));
  }

  /** The same for an object that is `life` (0 to 1) through its own path. A new path takes over from the old one bit by bit. */
  path(track, property, beat, life) {
    const entries = this.#paths.get(`${track}\n${property}`);
    if (!entries) return null;
    const index = latest(entries, beat), entry = entries[index];
    if (!entry) return null;
    const now = entry.points?.at(life) ?? null, before = entries[index - 1]?.points?.at(life) ?? null;
    const t = entry.duration > 0 ? Math.min(1, (beat - entry.start) / entry.duration) : 1;
    if (t >= 1 || !now || !before) return now;
    return (TURNS.has(property) ? slerp : mix)(before, now, eased(entry.easing, t));
  }
}
