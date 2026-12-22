// A stage for maps that don't bring their own, with the lights a map can switch. Any environment's lights are shown on this one.
import { lightOf, place } from './math.js';
import { eased, turn } from './values.js';
import { fromGroups } from './groups.js';

const DEFAULTS = { envLeft: [.85, .085, .085], envRight: [.19, .68, 1], white: [1, 1, 1] };
// Event type and how many lights it has: back lasers, rings, left lasers, right lasers, road
export const COUNTS = { 0: 10, 1: 40, 2: 5, 3: 5, 4: 16 };

const latest = (list, time, of) => { let low = 0, high = list.length; while (low < high) { const m = low + high >> 1; if (of(list[m]) <= time) low = m + 1; else high = m; } return low - 1; };

export class Lights {
  constructor(shapes, show, played, bpm) {
    this.shapes = shapes;
    this.colors = { ...show.colors, ...played };
    this.boost = show.boost ?? [];
    this.lines = {};
    for (const [type, count] of Object.entries(COUNTS)) this.lines[type] = Array.from({ length: count }, () => []);
    this.turns = [];
    this.speeds = { 12: [], 13: [] };
    let angle = 0;
    for (const e of show.basic ?? []) {
      if (this.lines[e.type]) { const all = this.lines[e.type]; for (const line of e.ids?.length ? new Set(e.ids.map(id => all[Math.abs(id - 1) % all.length])) : all) line.push(e); }
      else if (e.type === 8) this.turns.push({ t: e.t, from: angle, to: angle += e.rotation ?? 90, step: e.step ?? 5 });
      else if (this.speeds[e.type]) this.speeds[e.type].push({ t: e.t, speed: e.speed ?? e.value });
    }
    if (show.groups?.some(g => g.kind === 'color')) {
      const { lines, turns } = fromGroups(show, bpm);
      this.lines = lines;
      this.turns = turns.map((t, i) => ({ t, from: i * 45, to: i * 45 + 45, step: 5 }));
    }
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
    let [r, g, b, a = 1] = this.#color(e, boosted), strength = e.value === 0 ? 0 : (e.f ?? 1) * a;
    const kind = (e.value - 1) % 4, since = time - e.t;
    if (next && next.value > 0 && (next.value - 1) % 4 === 3) {
      const t = eased(next.easing ?? e.easing, Math.min(1, since / Math.max(.001, next.t - e.t))), [r2, g2, b2, a2 = 1] = this.#color(next, boosted), s2 = (next.f ?? 1) * a2;
      if (strength === 0) [r, g, b] = [r2, g2, b2];
      r += (r2 - r) * t; g += (g2 - g) * t; b += (b2 - b) * t; strength += (s2 - strength) * t;
    } else if (kind === 1 && !calm) strength *= 1 + .35 * Math.exp(-since * 6);
    else if (kind === 2) strength *= Math.exp(-since * 3);
    if (calm) strength = Math.min(strength, .5);
    return strength > .01 ? [r, g, b, strength] : null;
  }

  #speed(type, time) { const list = this.speeds[type], i = latest(list, time, e => e.t); return i < 0 ? { t: 0, speed: 0 } : list[i]; }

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

    const t = this.turns[latest(this.turns, time, e => e.t)], spun = t ? t.to - (t.to - t.from) * Math.exp(-(time - t.t) * 2.5) : 0, step = t?.step ?? 5;
    for (let ring = 0; ring < 10; ring++) for (let s = 0; s < 4; s++) {
      const angle = (spun + ring * step + s * 90) * Math.PI / 180, z = 14 + ring * 7, turned = turn([0, 0, angle * 180 / Math.PI]), far = 9;
      solid([Math.cos(angle) * far, Math.sin(angle) * far + 2, z], [.25, 10, .25], [.009, .007, .013, 0], turned);
      const c = this.#now(this.lines[1][ring * 4 + s], time, boosted, calm);
      if (c) bar([Math.cos(angle) * (far - .2), Math.sin(angle) * (far - .2) + 2, z], turned, [.09, 5, .09], c);
    }
    this.lines[0].forEach((line, i) => { const c = this.#now(line, time, boosted, calm); if (c) { const side = i % 2 ? 1 : -1, k = i >> 1; bar([side * (2 + k * 3.2), 0, 95], turn([0, 0, side * -(14 + k * 9)]), [.22, 90, .22], c); } });
    for (const [type, side, speed] of [[2, -1, 12], [3, 1, 13]]) {
      const { t: since, speed: fast } = calm ? { t: 0, speed: 0 } : this.#speed(speed, time);
      this.lines[type].forEach((line, i) => {
        const c = this.#now(line, time, boosted, calm);
        if (!c) return;
        const lean = fast ? (i * 37 % 90 - 45) + (time - since) * fast * 20 * (i % 2 ? 1 : -1) : 15 + i * 6;
        bar([side * (6 + i * 1.3), -2, 22 + i * 9], turn([0, 0, side * -lean]), [.1, 70, .1], c);
      });
    }
  }
}
