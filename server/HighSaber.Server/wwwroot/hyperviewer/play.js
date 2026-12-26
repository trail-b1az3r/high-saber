// What the player did: from a replay. human.js plays when somebody only wants to see the map.
import { rotate } from './math.js';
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
    if (o.mid) o.mid = 3 - o.mid;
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

/** Everything that counts along, after every event of a replay. `sum` and `cuts` are about whole notes, for the average of the left and the right hand.
 * `perfect`: every note so far got all it could and the multiplier never dropped, which SSS needs. */
export function scoreboard(replay) {
  const events = [...replay.notes.map(n => ({ time: n.time, n })), ...replay.walls.map(w => ({ time: w.time, wall: true }))].sort((a, b) => a.time - b.time);
  let score = 0, most = 0, combo = 0, misses = 0, level = 1, step = 0, topLevel = 1, topStep = 0, broken = false;
  const sum = [0, 0], cuts = [0, 0];
  return events.map(({ time, n, wall }) => {
    const good = n?.event === 'good';
    if (good) {
      combo++;
      if (level < 8 && ++step >= level * 2) { level *= 2; step = 0; }
    } else { combo = 0; broken = true; if (level > 1) level /= 2; step = 0; if (!wall) misses++; }
    if (n && n.event !== 'bomb') {
      if (topLevel < 8 && ++topStep >= topLevel * 2) { topLevel *= 2; topStep = 0; }
      const p = pointsOf(n);
      score += p.points * level;
      most += p.most * topLevel;
      if (good && p.most === 115) { const side = Math.floor(n.id / 10) % 10 === 1 ? 1 : 0; sum[side] += p.points; cuts[side]++; }
    }
    return { time, score, most, perfect: most > 0 && score === most, combo, misses, level, step, broken, sum: [...sum], cuts: [...cuts] };
  });
}

/** What the made-up player of a preview would have got, as the notes of a replay. `notes`: { time, side, spot, kind } */
export function cutsOf(player, notes) {
  return notes.map(({ time, side, spot, kind, point = spot }) => {
    const poseAt = t => (player.within ? player.within(t) : player.at(t));
    const hand = side ? 'right' : 'left', blade = t => rotate(poseAt(t)[hand].rotation, [0, 0, 1]), at = poseAt(time), here = blade(time), next = blade(time + .004), id = (kind + 2) * 10000 + side * 10;
    // How far the blade turned, up to where it turns back
    const swing = way => { let far = 0; for (let i = 1; i <= 12; i++) { const b = blade(time + way * i * .015), angle = Math.acos(Math.max(-1, Math.min(1, b[0] * here[0] + b[1] * here[1] + b[2] * here[2]))) * 180 / Math.PI; if (angle < far) break; far = angle; } return far; };
    // The middle of the note, away from the plane of the cut
    const n = [here[1] * next[2] - here[2] * next[1], here[2] * next[0] - here[0] * next[2], here[0] * next[1] - here[1] * next[0]], long = Math.hypot(...n) || 1;
    const distance = Math.abs(spot.reduce((all, v, i) => all + (v + (i === 2 ? at.head.position[2] : 0) - at[hand].position[i]) * n[i] / long, 0));
    return { id, time, spawn: time, event: 'good', cut: { before: swing(-1) / 100, after: swing(1) / 60, distance, point, saber: side } };
  });
}

export class Recorded {
  constructor(replay) { this.replay = replay; }
  at(time) { return posesAt(this.replay, time); }
}
