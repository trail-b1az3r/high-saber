// The light groups of v3 and v4 maps, played on the viewer's stage. Every group gets lights of its own and keeps its timing, colours
// and brightness. How single lights turn and move isn't shown; the rings spin instead.
import { COUNTS } from './lights.js';

const PLACES = [4, 1, 0, 2, 3], EASINGS = [null, 'easeInQuad', 'easeOutQuad', 'easeInOutQuad'], MOST = 40000;

/** The lights a filter means, out of `size`. */
export function chosen(f, size) {
  let all = Array.from({ length: size }, (_, i) => i), list;
  if (f.reverse) all.reverse();
  if (f.type === 2) list = f.p1 <= 0 ? all.slice(f.p0, f.p0 + 1) : all.filter((_, i) => i >= f.p0 && (i - f.p0) % f.p1 === 0);
  else {
    const each = Math.ceil(size / Math.max(1, Math.min(size, f.p0))), from = Math.max(0, f.p1) * each;
    list = all.slice(from, from + each);
    if (!list.length) list = [all[Math.abs(f.p1 % size)]];
  }
  return f.limit > 0 && f.limit < 1 && list.length ? list.slice(0, Math.max(1, Math.round(list.length * f.limit))) : list;
}

/** Per light of a group: what reaches it, in order. */
function linesOf(boxes) {
  // The map doesn't say how many lights there are
  const size = Math.max(8, Math.min(24, Math.max(0, ...boxes.filter(b => b.filter.type === 2).map(b => b.filter.p0 + 1)))), lines = Array.from({ length: size }, () => []);
  for (const box of boxes) {
    const lights = chosen(box.filter, size);
    lights.forEach((light, n) => box.events.forEach((e, k) => {
      const delay = box.delayType === 2 ? box.delay * n : box.delay * n / lights.length, spread = k === 0 && !box.spreadFirst ? 0 : box.spreadType === 2 ? box.spread * n : box.spread * n / Math.max(1, lights.length - 1);
      lines[light].push({ ...e, t: e.t + delay, v: e.v + spread });
    }));
  }
  for (const line of lines) {
    line.sort((a, b) => a.t - b.t);
    for (let i = 1; i < line.length; i++) if (line[i].extend) line[i] = { ...line[i], v: line[i - 1].v, color: line[i - 1].color, ease: -1 };
  }
  return lines;
}

/** Classic events for every light, as lights.js has them. */
export function fromGroups(show, bpm) {
  const lines = Object.fromEntries(Object.entries(COUNTS).map(([type, count]) => [type, Array.from({ length: count }, () => [])])), byGroup = new Map();
  for (const g of show.groups) if (g.kind === 'color') byGroup.set(g.group, [...byGroup.get(g.group) ?? [], ...g.boxes]);
  const groups = [...byGroup.keys()].sort((a, b) => a - b);
  let strobes = 0;
  groups.forEach((group, order) => {
    // Groups that share a place split its lights
    const type = PLACES[order % PLACES.length], ids = COUNTS[type], sharing = Math.floor((groups.length - 1 - order % PLACES.length) / PLACES.length) + 1, part = Math.floor(order / PLACES.length);
    const first = Math.floor(ids * part / sharing), room = Math.max(1, Math.floor(ids * (part + 1) / sharing) - first), all = linesOf(byGroup.get(group));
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
  return { lines, turns };
}
