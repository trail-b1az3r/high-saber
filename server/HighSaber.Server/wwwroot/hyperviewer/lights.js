// A stage for maps that don't bring their own, with the lights a map can switch. Any environment's lights are shown on this one.
import { lightOf, place } from './math.js';
import { eased, turn } from './values.js';
import { fromGroups } from './groups.js';

const DEFAULTS = { envLeft: [.85, .085, .085], envRight: [.19, .68, 1], white: [1, 1, 1] };
// Event type and how many lights it has: back lasers, rings, left lasers, right lasers, road
export const COUNTS = { 0: 10, 1: 40, 2: 5, 3: 5, 4: 16 };

const latest = (list, time, of) => { let low = 0, high = list.length; while (low < high) { const m = low + high >> 1; if (of(list[m]) <= time) low = m + 1; else high = m; } return low - 1; };

/** Between two colours, by their light or, as Chroma can, around the wheel. */
export function blend(a, b, t, wheel = false) {
  const between = (x, y) => x + (y - x) * t;
  if (!wheel) return a.map((v, i) => between(v, b[i] ?? 1));
  const hsv = ([r, g, b]) => { const most = Math.max(r, g, b), range = most - Math.min(r, g, b); return [range === 0 ? 0 : most === r ? ((g - b) / range / 6 + 1) % 1 : most === g ? (2 + (b - r) / range) / 6 : (4 + (r - g) / range) / 6, most ? range / most : 0, most]; };
  const [h1, s1, v1] = hsv(a), [h2, s2, v2] = hsv(b), h = between(h1, h2) * 6, s = between(s1, s2), v = between(v1, v2), at = n => { const k = (n + h) % 6; return v - v * s * Math.max(0, Math.min(k, 4 - k, 1)); };
  return [at(5), at(3), at(1)];
}

export const RINGS = 10;
const towards = (e, time) => e.to + (e.from - e.to) * Math.exp(-(time - e.t) * e.fast);

/** Per ring: where each event turns it to. One ring after the other begins, as fast as `prop` says. */
export function ringTurns(events) {
  let sum = 0;
  const all = events.map(e => { const turned = e.rotation ?? 90; sum += e.direction === 1 ? -turned : turned; return { e, sum }; });
  return Array.from({ length: RINGS }, (_, ring) => {
    const made = [];
    for (const { e, sum } of all) {
      const t = e.t + ring / (50 * Math.max(.02, e.prop ?? 1)), last = made.at(-1);
      // A faster one that came later has overtaken this one
      if (last && t < last.t) continue;
      made.push({ t, from: last ? towards(last, t) : 0, to: sum + ring * (e.step ?? 5), fast: Math.max(0, e.speed ?? 2.5) });
    }
    return made;
  });
}
export const ringAt = (list, time) => { const i = latest(list, time, e => e.t); return i < 0 ? 0 : towards(list[i], time); };

/** How far the rings are apart. Every event changes between near and far, or says it. */
function zoomsOf(events) {
  const made = [];
  events.forEach((e, i) => { const last = made.at(-1); made.push({ t: e.t, from: last ? towards(last, e.t) : 7, to: e.step !== undefined && e.step !== null ? Math.max(.5, Math.min(20, e.step)) : i % 2 ? 7 : 4, fast: Math.max(0, e.speed ?? 2) }); });
  return made;
}
const zoomAt = (list, time) => { const i = latest(list, time, e => e.t); return i < 0 ? 7 : towards(list[i], time); };

/** How the lasers of one side turn. side: -1 left, 1 right. An event puts them back to where they start, unless it says not to. */
export function laserTurns(events, side) {
  const made = [];
  for (const e of events) {
    const speed = e.speed ?? e.value, last = made.at(-1);
    made.push({ t: e.t, from: Array.from({ length: COUNTS[2] }, (_, i) => e.lock && last ? last.from[i] + (e.t - last.t) * last.rates[i] : speed ? i * 37 % 90 - 45 : 15 + i * 6),
      rates: Array.from({ length: COUNTS[2] }, (_, i) => speed * 20 * (e.direction === 1 ? side : e.direction === 0 ? -side : i % 2 ? 1 : -1)) });
  }
  return made;
}
export const laserAt = (list, i, time) => { const e = list[latest(list, time, e => e.t)]; return e ? e.from[i] + (time - e.t) * e.rates[i] : 15 + i * 6; };

export class Lights {
  constructor(shapes, show, played, bpm) {
    this.shapes = shapes;
    this.colors = { ...show.colors, ...played };
    this.boost = show.boost ?? [];
    this.lines = {};
    for (const [type, count] of Object.entries(COUNTS)) this.lines[type] = Array.from({ length: count }, () => []);
    this.turns = [];
    this.speeds = { 12: [], 13: [] };
    this.basics = show.basic ?? [];
    this.zooms = [];
    for (const e of show.basic ?? []) {
      if (e.type === 9) { this.zooms.push(e); continue; }
      if (this.lines[e.type]) { const all = this.lines[e.type]; for (const line of e.ids?.length ? new Set(e.ids.map(id => all[Math.abs(id - 1) % all.length])) : all) line.push(e); }
      else if (e.type === 8) this.turns.push(e);
      else if (this.speeds[e.type]) this.speeds[e.type].push(e);
    }
    if (show.groups?.some(g => g.kind === 'color')) {
      const { lines, turns } = fromGroups(show, bpm);
      this.lines = lines;
      this.turns = turns.map(t => ({ t, rotation: 45 }));
    }
    this.rings = ringTurns(this.turns);
    this.zooms = zoomsOf(this.zooms);
    this.lasers = { 12: laserTurns(this.speeds[12], -1), 13: laserTurns(this.speeds[13], 1) };
    this.empty = !Object.values(this.lines).some(l => l.some(x => x.length));
  }

  #color(e, boosted) {
    if (e.color) return e.color;
    const v = e.value, name = v >= 9 ? 'white' : v >= 5 ? 'envLeft' : 'envRight', key = name === 'white' ? 'envWhite' : name;
    return (boosted && this.colors[key + 'Boost']) || this.colors[key] || DEFAULTS[name];
  }

  /** What a light shows: a colour with its strength as alpha. */
  #now(line, time, boosted, calm) {
    const i = latest(line, time, e => e.t), e = line[i], next = line[i + 1];
    if (!e) return null;
    const kind = (e.value - 1) % 4, since = time - e.t, { gradient } = e;
    let [r, g, b, a = 1] = gradient ? blend(gradient.start, gradient.end, eased(gradient.easing, gradient.duration > 0 ? Math.min(1, since / gradient.duration) : 1)) : this.#color(e, boosted), strength = e.value === 0 ? 0 : (e.f ?? 1) * a;
    if (next && next.value > 0 && (next.value - 1) % 4 === 3) {
      const t = eased(next.easing ?? e.easing, Math.min(1, since / Math.max(.001, next.t - e.t))), [r2, g2, b2, a2 = 1] = this.#color(next, boosted), s2 = (next.f ?? 1) * a2;
      if (strength === 0) [r, g, b] = [r2, g2, b2];
      [r, g, b] = blend([r, g, b], [r2, g2, b2], t, (next.lerp ?? e.lerp) === 'HSV'); strength += (s2 - strength) * t;
    } else if (kind === 1 && !calm) strength *= 1 + .35 * Math.exp(-since * 6);
    else if (kind === 2) strength *= Math.exp(-since * 3);
    if (calm) strength = Math.min(strength, .5);
    return strength > .01 ? [r, g, b, strength] : null;
  }

  /** What a light of the map's own does: every event of its kind that means all lights, or this one. */
  lineOf(type, id) {
    return this.basics.filter(e => e.type === type && (!e.ids?.length || id !== undefined && e.ids.includes(id)));
  }
  show(line, time, calm) { return this.#now(line, time, this.boost[latest(this.boost, time, b => b.t)]?.on ?? false, calm); }

  add(painter, time, calm) {
    const { shapes } = this, boosted = this.boost[latest(this.boost, time, b => b.t)]?.on ?? false;
    const bar = (where, turned, size, color) => {
      const [r, g, b, s] = color, light = lightOf([r, g, b]), power = Math.min(s, 1.6), draw = (wide, look, material) => painter.put({ material, part: { start: 0, count: shapes.unit.count }, mesh: shapes.unit, matrix: place(where, turned, [size[0] * wide, size[1] * wide, size[2]]), order: 0, far: 1000 - where[2], own: new Map([['_Color', look]]) });
      draw(1, [light[0] * power * 1.5 + power * .3, light[1] * power * 1.5 + power * .3, light[2] * power * 1.5 + power * .3, Math.min(1, power)], shapes.shine);
    };
    const solid = (where, size, color, turned = [0, 0, 0, 1]) => painter.put({ material: shapes.body, part: { start: 0, count: shapes.unit.count }, mesh: shapes.unit, matrix: place(where, turned, size), order: 0, far: where[2], own: new Map([['_Color', color], ['_CutPlane', [0, 0, 0, 0]], ['_Shine', [.06, 0, 0, 0]]]) });

    solid([0, -.05, .3], [3, .1, 1.8], [.012, .009, .018, 0]);
    solid([0, -.3, 60], [3.2, .4, 112], [.006, .005, .009, 0]);
    this.lines[4].forEach((line, i) => { const c = this.#now(line, time, boosted, calm); if (c) { const side = i % 2 ? 1 : -1, k = i >> 1; bar([side * 1.66, -.05, 6 + k * 13], [0, 0, 0, 1], [.05, .05, 12], c); } });

    const apart = zoomAt(this.zooms, time);
    for (let ring = 0; ring < 10; ring++) for (let s = 0; s < 4; s++) {
      const angle = (ringAt(this.rings[ring], time) + s * 90) * Math.PI / 180, z = 14 + ring * apart, turned = turn([0, 0, angle * 180 / Math.PI]), far = 9;
      solid([Math.cos(angle) * far, Math.sin(angle) * far + 2, z], [.25, 10, .25], [.009, .007, .013, 0], turned);
      const c = this.#now(this.lines[1][ring * 4 + s], time, boosted, calm);
      if (c) bar([Math.cos(angle) * (far - .2), Math.sin(angle) * (far - .2) + 2, z], turned, [.09, 5, .09], c);
    }
    this.lines[0].forEach((line, i) => { const c = this.#now(line, time, boosted, calm); if (c) { const side = i % 2 ? 1 : -1, k = i >> 1; bar([side * (2 + k * 3.2), 0, 95], turn([0, 0, side * -(14 + k * 9)]), [.22, 90, .22], c); } });
    for (const [type, side, speed] of [[2, -1, 12], [3, 1, 13]]) {
      this.lines[type].forEach((line, i) => {
        const c = this.#now(line, time, boosted, calm);
        if (!c) return;
        const lean = calm ? 15 + i * 6 : laserAt(this.lasers[speed], i, time);
        bar([side * (6 + i * 1.3), -2, 22 + i * 9], turn([0, 0, side * -lean]), [.1, 70, .1], c);
      });
    }
  }
}
