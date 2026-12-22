// What the player did: from a replay, or cuts of our own when somebody only wants to see the map.
import { facing } from './math.js';
import { posesAt } from './replay.js';

const MIRRORED = [0, 1, 3, 2, 5, 4, 7, 6, 8];
/** Left-handed players get every map mirrored. */
export function mirror(objects) {
  for (const o of objects) {
    const wide = o.kind === 'wall' ? o.wide : 1;
    o.x = 4 - o.x - wide;
    if (o.tx !== undefined) o.tx = 3 - o.tx;
    if (o.side !== undefined) o.side = 1 - o.side;
    if (o.way !== undefined) o.way = MIRRORED[o.way] ?? o.way;
    if (o.tway !== undefined) o.tway = MIRRORED[o.tway] ?? o.tway;
    if (o.angle) o.angle = -o.angle;
    if (o.cut) o.cut = { ...o.cut, x: 3 - (o.cut.x ?? 0), c: 1 - (o.cut.c ?? 0), d: MIRRORED[o.cut.d] ?? o.cut.d };
  }
}

const near = (list, time) => { let low = 0, high = list.length; while (low < high) { const m = low + high >> 1; if (list[m].time < time) low = m + 1; else high = m; } return low; };

/** Finds the note of the map for everything in the replay. Each gets .hit = the replay's note. Gives how many weren't found. */
export function match(objects, replay) {
  const targets = objects.filter(o => (o.kind === 'note' || o.kind === 'bomb' || o.kind === 'link') && !o.fake), taken = new Set();
  let lost = 0;
  const first = [], second = [];
  const find = (n, exact) => {
    const id = n.id % 10000, x = Math.floor(id / 1000), y = Math.floor(id / 100) % 10, c = Math.floor(id / 10) % 10, d = id % 10;
    let best = null, least = exact ? .05 : .03;
    for (let i = near(targets, n.spawn - .05); i < targets.length && targets[i].time < n.spawn + .05; i++) {
      const o = targets[i];
      if (taken.has(o) || (o.kind === 'bomb') !== (c === 3 || n.event === 'bomb')) continue;
      if (exact && (o.cut?.x !== x || o.cut?.y !== y || o.kind !== 'bomb' && (o.side !== c || o.kind === 'note' && o.cut.d !== d))) continue;
      if (!exact && o.kind !== 'bomb' && o.side !== c) continue;
      const away = Math.abs(o.time - n.spawn) + (exact ? 0 : Math.hypot((o.cut?.x ?? o.x) - x, (o.cut?.y ?? o.y) - y) * .001);
      if (away < least) { least = away; best = o; }
    }
    if (!best) return false;
    taken.add(best);
    best.hit = n;
    return true;
  };
  for (const n of replay.notes) if (!find(n, true)) first.push(n);
  for (const n of first) if (!find(n, false)) second.push(n);
  lost = second.length;
  return lost;
}

const clamp = v => Math.max(0, Math.min(1, v));
/** Points of one cut, and the most it could have been. The kinds are the game's own: heads and tails of arcs and chains count differently. */
export function pointsOf(note) {
  const kind = Math.floor(note.id / 10000) - 2, link = kind === 5 || kind === 8, most = link ? 20 : kind === 4 || kind === 7 ? 85 : 115;
  if (note.event !== 'good') return { points: 0, most };
  if (link) return { points: 20, most };
  const { before, after, distance } = note.cut, wholeBefore = kind === 3 || kind === 6, wholeAfter = kind === 2 || kind === 6;
  return { points: (wholeBefore ? 70 : Math.round(70 * clamp(before))) + (most === 85 ? 0 : wholeAfter ? 30 : Math.round(30 * clamp(after))) + Math.round(15 * (1 - clamp(distance / .3))), most };
}

/** Score, combo and accuracy after every event of a replay: [{ time, score, most, combo, misses }]. */
export function scoreboard(replay) {
  const events = [...replay.notes.map(n => ({ time: n.time, n })), ...replay.walls.map(w => ({ time: w.time, wall: true }))].sort((a, b) => a.time - b.time);
  let score = 0, most = 0, combo = 0, misses = 0, level = 1, step = 0, topLevel = 1, topStep = 0;
  return events.map(({ time, n, wall }) => {
    const good = n?.event === 'good';
    if (good) {
      combo++;
      if (level < 8 && ++step >= level * 2) { level *= 2; step = 0; }
    } else { combo = 0; if (level > 1) level /= 2; step = 0; if (!wall) misses++; }
    if (n && n.event !== 'bomb') {
      if (topLevel < 8 && ++topStep >= topLevel * 2) { topLevel *= 2; topStep = 0; }
      const p = pointsOf(n);
      score += p.points * level;
      most += p.most * topLevel;
    }
    return { time, score, most, combo, misses };
  });
}

/** Moves of our own: each hand swings through its notes on time. */
export class Autoplay {
  constructor(objects, spotOf, directionOf) {
    this.hands = [0, 1].map(side => {
      const swings = [];
      for (const o of objects) {
        if (o.kind !== 'note' || o.fake || o.side !== side) continue;
        const spot = spotOf(o), last = swings.at(-1);
        if (last && o.time - last.time < .045) { last.spots.push(spot); continue; }
        let way = directionOf(o);
        // Dots are cut against the swing before
        if (!way) way = last ? last.way.map(v => -v) : [0, -1];
        swings.push({ time: o.time, spots: [spot], way });
      }
      for (const s of swings) s.spot = [0, 1, 2].map(i => s.spots.reduce((sum, p) => sum + p[i], 0) / s.spots.length);
      const keys = [], home = [side ? .35 : -.35, 1.15, 1.1];
      swings.forEach((s, i) => {
        const before = swings[i - 1], after = swings[i + 1], gapIn = before ? (s.time - before.time) / 2 : .25, gapOut = after ? (after.time - s.time) / 2 : .25;
        const at = (t, far) => keys.push({ time: s.time + t, tip: [s.spot[0] + s.way[0] * far, s.spot[1] + s.way[1] * far, s.spot[2] - Math.abs(far) * .25 + .1] });
        if (gapIn > .6) keys.push({ time: s.time - .5, tip: home });
        at(-Math.min(.14, gapIn * .9), -.75);
        at(0, 0);
        at(Math.min(.1, gapOut * .9), .7);
        if (gapOut > .6) keys.push({ time: s.time + .5, tip: home });
      });
      if (!keys.length) keys.push({ time: 0, tip: home });
      return { keys, home };
    });
  }

  at(time) {
    const hand = ({ keys, home }, side) => {
      let i = 0, high = keys.length;
      while (i < high) { const m = i + high >> 1; if (keys[m].time <= time) i = m + 1; else high = m; }
      const a = keys[Math.max(0, i - 1)], b = keys[Math.min(keys.length - 1, i)], raw = b.time > a.time ? clamp((time - a.time) / (b.time - a.time)) : 0;
      // Through the notes at full speed, slower where it turns
      const t = b.time - a.time > .2 ? raw * raw * (3 - 2 * raw) : raw, tip = a.tip.map((v, k) => v + (b.tip[k] - v) * t);
      const grip = [(side ? .22 : -.22) + (tip[0] - home[0]) * .45, 1 + (tip[1] - 1.15) * .4, .22], along = tip.map((v, k) => v - grip[k]);
      return { position: grip, rotation: facing(along) };
    };
    return { head: { position: [0, 1.7, 0], rotation: [0, 0, 0, 1] }, left: hand(this.hands[0], 0), right: hand(this.hands[1], 1) };
  }
}

export class Recorded {
  constructor(replay) { this.replay = replay; }
  at(time) { return posesAt(this.replay, time); }
}
