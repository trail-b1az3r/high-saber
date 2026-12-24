// The light groups of v3 and v4 maps, played on the viewer's stage. Every group gets lights of its own and keeps its timing, colours
// and brightness. Groups that turn their lights turn the stage's lasers. How single lights move isn't shown.
import { COUNTS } from './lights.js';
import { GROUPS } from './stages.js';
import { eased } from './values.js';

const PLACES = [4, 1, 0, 2, 3], MOST = 40000;
const EASINGS = [null, ...['Quad', 'Sine', 'Cubic', 'Quart', 'Quint', 'Expo', 'Circ', 'Back', 'Elastic', 'Bounce'].flatMap(n => ['easeIn', 'easeOut', 'easeInOut'].map(way => way + n))];
[EASINGS[100], EASINGS[101], EASINGS[102]] = ['easeInOutBack', 'easeInOutElastic', 'easeInOutBounce'];

/** What a filter means out of `size` lights, in steps: lights of a chunk come together. */
export function stepsOf(f, size) {
  const chunks = f.chunks > 0 ? Math.min(f.chunks, size) : size, each = Math.ceil(size / chunks), count = Math.ceil(size / each), all = Array.from({ length: count }, (_, i) => i);
  let list;
  if (f.reverse) all.reverse();
  if (f.type === 2) list = f.p1 <= 0 ? all.slice(f.p0, f.p0 + 1) : all.filter((_, i) => i >= f.p0 && (i - f.p0) % f.p1 === 0);
  else {
    const part = Math.ceil(count / Math.max(1, Math.min(count, f.p0))), from = Math.max(0, f.p1) * part;
    list = all.slice(from, from + part);
    if (!list.length) list = [all[Math.abs(f.p1 % count)]];
  }
  // Mixed by its seed, always the same way. With the first bit, those that are left keep their order
  const before = list;
  if (f.random & 2) {
    list = [...list];
    let seed = (f.seed | 0) ^ 0x9e3779b9;
    const next = () => { seed = Math.imul(seed ^ seed >>> 15, 0x2c1b3c6d) + 0x6d2b79f5 | 0; return ((seed ^ seed >>> 13) >>> 0) / 4294967296; };
    for (let i = list.length - 1; i > 0; i--) { const k = Math.floor(next() * (i + 1)); [list[i], list[k]] = [list[k], list[i]]; }
  }
  if (f.limit > 0 && f.limit < 1 && list.length) list = list.slice(0, Math.max(1, Math.round(list.length * f.limit)));
  if (f.random === 3) { const left = new Set(list); list = before.filter(i => left.has(i)); }
  return list.map(c => Array.from({ length: Math.min(each, size - c * each) }, (_, i) => c * each + i));
}

/** The lights a filter means, out of `size`. */
export const chosen = (f, size) => stepsOf(f, size).flat();

/** Per light of a group: what reaches it, in order. known: how many lights it has, where that is known. */
function linesOf(boxes, known) {
  const size = known ?? Math.max(8, Math.min(24, Math.max(0, ...boxes.filter(b => b.filter.type === 2).map(b => b.filter.p0 + 1)))), lines = Array.from({ length: size }, () => []);
  for (const box of boxes) {
    const steps = stepsOf(box.filter, size);
    steps.forEach((lights, n) => box.events.forEach((e, k) => {
      const delay = box.delayType === 2 ? box.delay * n : box.delay * n / steps.length, spread = k === 0 && !box.spreadFirst ? 0 : box.spreadType === 2 ? box.spread * n : box.spread * n / Math.max(1, steps.length - 1);
      for (const light of lights) lines[light].push({ ...e, t: e.t + delay, v: (e.v + spread) * (box.flip ? -1 : 1) });
    }));
  }
  for (const line of lines) {
    line.sort((a, b) => a.t - b.t);
    for (let i = 1; i < line.length; i++) if (line[i].extend) line[i] = { ...line[i], v: line[i - 1].v, color: line[i - 1].color, ease: -1 };
  }
  return lines;
}

/** Where a light is turned to, in degrees. Null before it is told anything. */
export function angleOf(line, time) {
  let i = -1;
  for (let low = 0, high = line.length; low < high;) { const m = low + high >> 1; if (line[m].t <= time) { i = m; low = m + 1; } else high = m; }
  const e = line[i], next = line[i + 1];
  if (!e) return null;
  if (!next || next.extend || !(next.ease >= 0)) return e.v;
  const apart = ((next.v - e.v) % 360 + 360) % 360, loops = (next.loops ?? 0) * 360;
  // 1 and 2 say which way around, otherwise it is the shorter one
  const way = next.direction === 1 ? apart + loops : next.direction === 2 ? (apart ? apart - 360 : 0) - loops : apart > 180 ? apart - 360 - loops : apart + loops;
  return e.v + way * eased(EASINGS[next.ease], (time - e.t) / Math.max(.001, next.t - e.t));
}

/** Classic events for every light, as lights.js has them, and how the lasers of both sides turn. */
export function fromGroups(show, bpm, environment) {
  const lines = Object.fromEntries(Object.entries(COUNTS).map(([type, count]) => [type, Array.from({ length: count }, () => [])])), of = kind => { const by = new Map(); for (const g of show.groups) if (g.kind === kind) by.set(g.group, [...by.get(g.group) ?? [], ...g.boxes]); return by; };
  const sizes = GROUPS[String(environment ?? '').replace(/Environment$/, '')] ?? {}, byGroup = of('color'), groups = [...byGroup.keys()].sort((a, b) => a - b), placed = new Map();
  let strobes = 0;
  groups.forEach((group, order) => {
    // Groups that share a place split its lights
    const type = PLACES[order % PLACES.length], ids = COUNTS[type], sharing = Math.floor((groups.length - 1 - order % PLACES.length) / PLACES.length) + 1, part = Math.floor(order / PLACES.length);
    placed.set(group, type);
    const first = Math.floor(ids * part / sharing), room = Math.max(1, Math.floor(ids * (part + 1) / sharing) - first), all = linesOf(byGroup.get(group), sizes[group]);
    for (let slot = 0; slot < room; slot++) {
      const line = all[Math.floor(slot * all.length / room)], to = lines[type][Math.min(ids - 1, first + slot)];
      line.forEach((e, i) => {
        const next = line[i + 1], add = (t, v, move, easing) => to.push({ t, f: Math.max(0, v), value: (e.color === 0 ? 5 : e.color === 1 ? 1 : 9) + (move ? 3 : 0), easing });
        add(e.t, e.v, e.ease >= 0 && i > 0, next?.ease >= 0 ? EASINGS[next.ease] : null);
        if (!(e.strobe > 0)) return;
        const half = 30 / bpm / e.strobe, end = Math.min(next?.t ?? e.t + 4, e.t + 30);
        for (let n = 1; e.t + n * half < end - .001 && strobes < MOST; n++, strobes++) add(e.t + n * half, n % 2 ? e.strobeV : e.v, false, null);
      });
    }
  });
  for (const type of Object.values(lines)) for (const line of type) line.sort((a, b) => a.t - b.t);
  const turns = [];
  for (const g of show.groups.filter(g => g.kind === 'rotation').sort((a, b) => a.t - b.t)) if (!turns.length || g.t - turns.at(-1) >= 60 / bpm) turns.push(g.t);
  // The lasers of a side turn as the group does that lights them, or as another one that turns
  const turning = of('rotation'), spins = {}, rest = [...turning.keys()].sort((a, b) => a - b), taken = new Set();
  for (const [event, type] of [[12, 2], [13, 3]]) {
    const group = groups.find(g => placed.get(g) === type && turning.has(g)) ?? rest.find(g => !taken.has(g));
    if (group === undefined) continue;
    taken.add(group);
    const boxes = turning.get(group), weight = axis => boxes.reduce((sum, b) => sum + (b.axis === axis ? b.events.length : 0), 0), axis = [0, 1, 2].sort((a, b) => weight(b) - weight(a))[0];
    spins[event] = linesOf(boxes.filter(b => b.axis === axis), sizes[group]);
  }
  return { lines, turns, spins };
}
