// What a map's light show says at each moment. arcviewer/environment.js has the lights themselves, and scenery.js those of a map's own shapes.
import { eased } from './values.js';
import { angleOf, fromGroups } from './groups.js';

const DEFAULTS = { envLeft: [.85, .085, .085], envRight: [.19, .68, 1], white: [1, 1, 1] };
// For maps with light groups. Event type and how many lights get events of their own: back lasers, rings, left lasers, right lasers, road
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

export class Lights {
  constructor(show, played, bpm, environment) {
    this.colors = { ...show.colors, ...played };
    this.boost = show.boost ?? [];
    this.lines = {};
    for (const [type, count] of Object.entries(COUNTS)) this.lines[type] = Array.from({ length: count }, () => []);
    this.turns = [];
    this.basics = show.basic ?? [];
    for (const e of show.basic ?? []) {
      if (this.lines[e.type]) { const all = this.lines[e.type]; for (const line of e.ids?.length ? new Set(e.ids.map(id => all[Math.abs(id - 1) % all.length])) : all) line.push(e); }
      else if (e.type === 8) this.turns.push(e);
    }
    if (show.groups?.some(g => g.kind === 'color')) {
      const { lines, turns, spins } = fromGroups(show, bpm, environment);
      this.lines = lines;
      this.spins = spins;
      this.grouped = true;
      this.turns = turns.map(t => ({ t, rotation: 45 }));
    }
    this.empty = !Object.values(this.lines).some(l => l.some(x => x.length));
  }

  #color(e, boosted) {
    if (e.color) return e.color;
    const v = e.value, name = v >= 9 ? 'white' : v >= 5 ? 'envLeft' : 'envRight', key = name === 'white' ? 'envWhite' : name;
    return (boosted && this.colors[key + 'Boost']) || this.colors[key] || DEFAULTS[name];
  }

  /** What a light shows: a colour with its strength as alpha. Flashes and fades last as long as ArcViewer's. */
  #now(line, time, boosted, calm) {
    const i = latest(line, time, e => e.t), e = line[i], next = line[i + 1];
    if (!e) return null;
    const kind = (e.value - 1) % 4, since = time - e.t, { gradient } = e;
    let [r, g, b, a = 1] = gradient ? blend(gradient.start, gradient.end, eased(gradient.easing, gradient.duration > 0 ? Math.min(1, since / gradient.duration) : 1)) : this.#color(e, boosted), strength = e.value === 0 ? 0 : (e.f ?? 1) * a;
    if (next && next.value > 0 && (next.value - 1) % 4 === 3) {
      const t = eased(next.easing ?? e.easing, Math.min(1, since / Math.max(.001, next.t - e.t))), [r2, g2, b2, a2 = 1] = this.#color(next, boosted), s2 = (next.f ?? 1) * a2;
      if (strength === 0) [r, g, b] = [r2, g2, b2];
      [r, g, b] = blend([r, g, b], [r2, g2, b2], t, (next.lerp ?? e.lerp) === 'HSV'); strength += (s2 - strength) * t;
    } else if (kind === 1 && !calm) strength *= 1 + .2 * (1 - Math.min(1, since / .6)) ** 3;
    else if (kind === 2) strength *= since < 1.5 ? 1.2 * 2 ** (-10 * since / 1.5) : 0;
    if (calm) strength = Math.min(strength, .5);
    return strength > .01 ? [r, g, b, strength] : null;
  }

  /** Where a map with light groups turns a laser of a side to. Null when it says nothing about that. count: how many lasers there are. */
  turned(event, index, count, time) {
    const lines = this.spins?.[event];
    return lines ? angleOf(lines[Math.floor(index % count * lines.length / count)], time) : null;
  }

  /** What a light of the map's own does: every event of its kind that means all lights, or this one. */
  lineOf(type, id) {
    return this.basics.filter(e => e.type === type && (!e.ids?.length || id !== undefined && e.ids.includes(id)));
  }
  /** What a light of an environment does. Theirs are counted from 1. */
  lineFor(type, id) {
    const lines = this.lines[type] ?? [];
    return this.grouped ? lines[(Math.max(1, id) - 1) % lines.length] ?? [] : this.lineOf(type, id);
  }
  show(line, time, calm) { return this.#now(line, time, this.boost[latest(this.boost, time, b => b.t)]?.on ?? false, calm); }
}
