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

/** Points of `size` numbers. With turns, the numbers are degrees and come out as a quaternion. */
export class Points {
  constructor(given, size, turns = false) {
    // One value alone stays the same all the time
    const rows = Array.isArray(given) ? given.some(Array.isArray) ? given.filter(Array.isArray) : [[...given.slice(0, size), 0]] : [[+given, 0]];
    this.turns = turns;
    this.points = rows.map(row => {
      const numbers = row.filter(v => typeof v === 'number'), words = row.filter(v => typeof v === 'string');
      if (numbers.length < size) throw new Error('This map has an animation that can\'t be read.');
      const value = numbers.slice(0, size);
      return { value: turns ? turn(value) : value, time: numbers[size] ?? 0, ease: words.find(w => w.startsWith('ease')), smooth: words.includes('splineCatmullRom') };
    });
    if (!this.points.length) throw new Error('This map has an animation that can\'t be read.');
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

  constructor(events, definitions = {}) {
    for (const event of [...events].sort((a, b) => a.b - b.b)) {
      const path = event.t === 'AssignPathAnimation';
      if (!path && event.t !== 'AnimateTrack') continue;
      const { track, duration = 0, easing, repeat = 0 } = event.d ?? {};
      for (const [property, size] of Object.entries(SIZES)) {
        let value = event.d?.[property];
        if (value === undefined) continue;
        if (typeof value === 'string') value = definitions[value];
        const points = value == null ? null : new Points(value, size, TURNS.has(property));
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
    let t = 1;
    if (entry.duration > 0) {
      const runs = (beat - entry.start) / entry.duration;
      t = runs >= entry.repeat + 1 ? 1 : runs % 1;
    }
    return entry.points.at(eased(entry.easing, t));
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
