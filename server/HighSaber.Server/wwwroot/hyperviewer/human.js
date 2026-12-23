// Plays a map the way a person would: arms that wind up, whip through the note and follow through, and a body that leans, ducks and never stands quite still.
// The speeds and angles are those of real replays: a tip passes a note at about 38 m/s, after 100 to 140 degrees of swing and with 90 to 120 to follow.
import { rotate, spin } from './math.js';

const clamp = (v, low = 0, high = 1) => Math.max(low, Math.min(high, v));
const add = (a, b, k = 1) => a.map((v, i) => v + b[i] * k), mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t), dot = (a, b) => a.reduce((sum, v, i) => sum + v * b[i], 0);
/** Between -1 and 1, and always the same for the same numbers: the same map is played the same way every time. */
const chance = (a, b) => { const v = Math.sin(a * 127.1 + b * 311.7) * 43758.5453; return (v - Math.floor(v)) * 2 - 1; };

/**
 * How this player moves, measured in real replays: seconds, radians and meters of swings, how much they differ (…By), where hands and head are.
 * leans and rolls are for each way to cut, for a right hand, every 45 degrees from a cut to the right, over up:
 * how far the cut leans to the left of where the arrow points, and how the wrist is rolled.
 */
export const habits = {
  quick: .105, quickBy: .225, shareAgain: .15, before: 1.91, beforeBy: .114, fastest: 55.3, after: 1.91,
  afterBy: .208, bow: .441, bowBy: 1.21, gripX: .251, followX: .311, gripY: 1.2, followY: .193,
  gripZ: .449, arm: .421, backZ: .0562, onZ: .0823, armFast: 11.9, lead: .0185, loose: .0768,
  looseFrom: .784, loosest: .486, rollBy: .431, leanBy: .344, bend: 1.45, driftAcross: 6.95, drift: -.894,
  leanTo: .238, turnAt: .455, turnFast: 2.58, swayX: .00336, swayX2: .00907, swayY: .00236, swayY2: .00394,
  leans: [.18, .15, -.22, -.16, .5, .098, -.044, .086], rolls: [.12, .57, .97, 1.3, -.014, .51, 1.1, 1.8],
};
/** Takes over newer numbers, such as those of /api/habits. Whatever isn't a number for one of the habits is left out. */
export function learn(newer) {
  for (const [name, old] of Object.entries(habits)) {
    const value = newer?.[name];
    if (Array.isArray(old) ? Array.isArray(value) && value.length === old.length && value.every(Number.isFinite) : Number.isFinite(value)) habits[name] = value;
  }
}

const WIDEST = 2.75;
// From one swing straight into the next below this. Above the other, there is time to let go a little, but never to go back to the middle
const FLOW = .36, REST = .75;
const EYES = 1.7, STEP = .05, ROOM = .24, FAR = .95, CLOSE = .28;

const ofWay = (list, [x, y], out) => { const at = (Math.atan2(y, x * out) / (Math.PI / 4) + 8) % 8, i = Math.floor(at); return out * (list[i % 8] + (list[(i + 1) % 8] - list[i % 8]) * (at - i)); };

/** How much an arm lets go in a break of this many seconds, as real players do: a tenth in one second, a third in five. */
const letGo = gap => clamp(habits.loose * Math.log2(gap / habits.looseFrom), 0, habits.loosest);

/** A line through keys { time, at, speed, pull } without a kink: place, speed and acceleration all go on smoothly. */
class Line {
  constructor(keys) {
    this.keys = keys;
  }
  at(time) {
    const { keys } = this;
    let low = 0, high = keys.length;
    while (low < high) { const m = low + high >> 1; if (keys[m].time <= time) low = m + 1; else high = m; }
    if (low === 0) return keys[0].at;
    if (low === keys.length) return keys.at(-1).at;
    const a = keys[low - 1], b = keys[low], T = b.time - a.time, t = (time - a.time) / T, t2 = t * t, t3 = t2 * t, t4 = t3 * t, t5 = t4 * t;
    const h = 10 * t3 - 15 * t4 + 6 * t5, va = t - 6 * t3 + 8 * t4 - 3 * t5, vb = -4 * t3 + 7 * t4 - 3 * t5, pa = (t2 - 3 * t3 + 3 * t4 - t5) / 2, pb = (t3 - 2 * t4 + t5) / 2;
    return a.at.map((p, i) => p + (b.at[i] - p) * h + (a.speed[i] * va + b.speed[i] * vb) * T + (a.pull[i] * pa + b.pull[i] * pb) * T * T);
  }
}

/** Where a saber points, as a turn away from straight ahead: [right, up] in radians. Unlike yaw and pitch it has no pole to flip at. */
const turnTo = ([x, y, z]) => { const flat = Math.hypot(x, y), angle = Math.atan2(flat, z); return flat < 1e-6 ? [0, 0] : [x / flat * angle, y / flat * angle]; };
const turned = ([a, b]) => { const angle = Math.hypot(a, b), s = angle < 1e-6 ? .5 : Math.sin(angle / 2) / angle; return [-b * s, a * s, 0, Math.cos(angle / 2)]; };

/** Which way the player faces: { time, angle } for every note, in radians to the right. It is there when the note is, and turns shortly before. */
export class Facing {
  constructor(keys = []) {
    this.keys = [];
    for (const { time, angle } of keys) {
      const last = this.keys.at(-1), near = last ? angle - Math.round((angle - last.angle) / (2 * Math.PI)) * 2 * Math.PI : angle;
      if (last && time - last.time < .05) last.angle += (near - last.angle) / ++last.count;
      else this.keys.push({ time, angle: near, count: 1 });
    }
    this.still = this.keys.every(k => Math.abs(k.angle) < .03);
  }
  at(time) {
    if (this.still) return 0;
    const { keys } = this;
    let low = 0, high = keys.length;
    while (low < high) { const m = low + high >> 1; if (keys[m].time <= time) low = m + 1; else high = m; }
    if (low === 0 || low === keys.length) return keys[Math.max(0, low - 1)].angle;
    const a = keys[low - 1], b = keys[low], t = clamp(1 - (b.time - time) / Math.min(.8, b.time - a.time));
    return a.angle + (b.angle - a.angle) * t * t * (3 - 2 * t);
  }
}
export const yawed = angle => [0, Math.sin(angle / 2), 0, Math.cos(angle / 2)];

// Where a head can get to: this many places to the side and down, CELL apart
const CELL = .05, WIDE = Math.round(FAR / CELL), ACROSS = 2 * WIDE + 1, DOWN = 15, PLACES = ACROSS * DOWN, NEAR = 5;

/** The body: where the head is at every moment and where it looks. Leans to the notes to come, and out of the way of walls. */
class Body {
  constructor(notes, walls, bombs, end) {
    const count = Math.ceil(end / STEP) + 80, x = new Float32Array(count), y = new Float32Array(count), yaw = new Float32Array(count), pitch = new Float32Array(count), weight = new Float32Array(count).fill(.15);
    this.start = -2;
    const slot = time => clamp(Math.round((time - this.start) / STEP), 0, count - 1);
    let from = 0, to = 0, sumX = 0, sumY = 0;
    for (let i = 0; i < count; i++) {
      const time = this.start + i * STEP;
      while (to < notes.length && notes[to].time < time + .7) { sumX += notes[to].spot[0]; sumY += notes[to].spot[1]; to++; }
      while (from < to && notes[from].time < time - .1) { sumX -= notes[from].spot[0]; sumY -= notes[from].spot[1]; from++; }
      const n = to - from, busy = Math.min(1, n / 3);
      x[i] = n ? sumX / n * habits.leanTo * busy : 0;
      y[i] = (n ? clamp((sumY / n - 1.3) * .08, -.05, .03) : 0) - .025 * busy;
    }
    // Eyes are on what comes next, wherever that is on its way
    for (const { time, spot, seen } of notes)
      for (const [before, right, below] of seen ?? [[.4, Math.atan2(spot[0], 6), Math.atan2(EYES - spot[1], 6)]])
        for (let i = slot(time - before - .15), last = slot(time - before + .15); i <= last; i++) { yaw[i] += right; pitch[i] += below; weight[i]++; }
    for (let i = 0; i < count; i++) { yaw[i] = clamp(yaw[i] / weight[i], -1.2, 1.2) * .85; pitch[i] = clamp(pitch[i] / weight[i], -.7, .6) * .7; }
    const smooth = (list, wide, times = 2) => { for (let pass = 0; pass < times; pass++) { const old = list.slice(); let sum = 0; for (let i = -wide; i <= wide; i++) sum += old[clamp(i, 0, count - 1)]; for (let i = 0; i < count; i++) { list[i] = sum / (2 * wide + 1); sum += old[clamp(i + wide + 1, 0, count - 1)] - old[clamp(i - wide, 0, count - 1)]; } } };
    smooth(x, 3); smooth(y, 3); smooth(yaw, 5); smooth(pitch, 5);
    const aside = new Float32Array(count), under = new Float32Array(count);
    this.#dodge(walls, bombs, slot, x, y, aside, under);
    // Nobody jumps from one place to the other
    smooth(aside, 2, 1); smooth(under, 2, 1);
    for (let i = 0; i < count; i++) { x[i] += aside[i]; y[i] += under[i]; }
    Object.assign(this, { x, y, yaw, pitch, count });
  }

  /** The way with the least moving that keeps the head out of all walls, looking ahead as far as it takes. */
  #dodge(walls, bombs, slot, x, y, aside, under) {
    const near = new Map(), put = (from, to, what) => { for (let i = slot(from), last = slot(to); i <= last; i++) { if (!near.has(i)) near.set(i, []); near.get(i).push(what); } };
    for (const w of walls) put(w.from - .1, w.to + .1, { left: w.left - ROOM, right: w.right + ROOM, low: w.low - ROOM, high: (w.high ?? Infinity) + .12, cost: 2000 });
    // A bomb in the face hurts nobody, but everyone leans away from it
    for (const { time, spot: [bx, by] } of bombs) if (Math.abs(bx) < 1.2 && by > 1.2) put(time - .05, time + .1, { left: bx - .33, right: bx + .33, low: by - .33, high: by + .33, cost: 40 });
    const busy = [...near.keys()].sort((a, b) => a - b);
    for (let k = 0; k < busy.length;) {
      let j = k;
      while (j + 1 < busy.length && busy[j + 1] - busy[j] < 50) j++;
      const first = Math.max(0, busy[k] - 25), last = Math.min(x.length - 1, busy[j] + 25);
      k = j + 1;
      const steps = last - first + 1, backX = new Int8Array(steps * PLACES), backY = new Int8Array(steps * PLACES), homeX = i => x[i] / CELL + WIDE, homeY = i => -y[i] / CELL;
      let cost = new Float64Array(PLACES), half = new Float64Array(PLACES), next = new Float64Array(PLACES);
      const own = i => {
        for (let q = 0; q < DOWN; q++) for (let p = 0; p < ACROSS; p++) {
          let more = (p - homeX(i)) ** 2 + 1.5 * (q - homeY(i)) ** 2;
          const px = (p - WIDE) * CELL, py = EYES - q * CELL;
          for (const w of near.get(i) ?? []) if (px > w.left + .001 && px < w.right - .001 && py > w.low + .001 && py < w.high - .001) more += w.cost;
          next[q * ACROSS + p] += more;
        }
      };
      const startX = clamp(Math.round(homeX(first)), 0, ACROSS - 1), startY = clamp(Math.round(homeY(first)), 0, DOWN - 1);
      cost.fill(1e12);
      cost[startY * ACROSS + startX] = 0;
      for (let i = first + 1; i <= last; i++) {
        const at = (i - first) * PLACES;
        for (let q = 0; q < DOWN; q++) for (let p = 0; p < ACROSS; p++) {
          let best = Infinity, way = 0;
          for (let d = -NEAR; d <= NEAR; d++) if (p + d >= 0 && p + d < ACROSS) { const c = cost[q * ACROSS + p + d] + 30 * d * d; if (c < best) { best = c; way = d; } }
          half[q * ACROSS + p] = best; backX[at + q * ACROSS + p] = way;
        }
        for (let q = 0; q < DOWN; q++) for (let p = 0; p < ACROSS; p++) {
          let best = Infinity, way = 0;
          for (let d = -NEAR; d <= NEAR; d++) if (q + d >= 0 && q + d < DOWN) { const c = half[(q + d) * ACROSS + p] + 30 * d * d; if (c < best) { best = c; way = d; } }
          next[q * ACROSS + p] = best; backY[at + q * ACROSS + p] = way;
        }
        own(i);
        [cost, next] = [next, cost];
      }
      let p = clamp(Math.round(homeX(last)), 0, ACROSS - 1), q = clamp(Math.round(homeY(last)), 0, DOWN - 1);
      for (let i = last; i > first; i--) {
        aside[i] = (p - clamp(Math.round(homeX(i)), 0, ACROSS - 1)) * CELL;
        under[i] = -(q - clamp(Math.round(homeY(i)), 0, DOWN - 1)) * CELL;
        const at = (i - first) * PLACES;
        q += backY[at + q * ACROSS + p];
        p += backX[at + q * ACROSS + p];
      }
    }
  }

  #read(list, time) {
    const at = (time - this.start) / STEP, i = Math.floor(at), t = clamp(at - i), p = k => list[clamp(i + k, 0, this.count - 1)];
    return ((1 - t) ** 3 * p(-1) + (3 * t ** 3 - 6 * t * t + 4) * p(0) + (-3 * t ** 3 + 3 * t * t + 3 * t + 1) * p(1) + t ** 3 * p(2)) / 6;
  }
  at(time) {
    const x = this.#read(this.x, time), y = this.#read(this.y, time), wave = (speed, late) => Math.sin(time * speed + late);
    const position = [x + habits.swayX * wave(1.31, 0) + habits.swayX2 * wave(2.93, 1), EYES + y + habits.swayY * wave(1.77, 2) + habits.swayY2 * wave(4.1, 0), -.45 * Math.max(0, -y - .1) + .01 * wave(.97, 4)];
    const yaw = this.#read(this.yaw, time) + .012 * wave(1.13, 3), pitch = .03 + this.#read(this.pitch, time) + clamp(y, -.65, 0) * .12 + .01 * wave(1.61, 1), roll = -clamp(x, -.9, .9) * .16 + .006 * wave(1.03, 5);
    return { position, rotation: spin(spin(yawed(yaw), [Math.sin(pitch / 2), 0, 0, Math.cos(pitch / 2)]), [0, 0, Math.sin(roll / 2), Math.cos(roll / 2)]) };
  }
}

/** Whether bombs right after a cut are where it ends: at the bottom after one down, at the top after one up. Then the next goes the same way again. */
const resets = (last, time, bombs) => bombs.some(b => b.time > last.time + .02 && b.time < time - .02 && last.spots.some(s => Math.abs(b.spot[0] - s[0]) < .7) && (last.way[1] < -.3 ? b.spot[1] < 1.05 : last.way[1] > .3 && b.spot[1] > 1.6));

/** Everything one hand cuts, notes that come together as one swing. */
function swingsOf(notes, bombs) {
  const swings = [];
  for (const { time, spot, way: wanted } of notes) {
    const last = swings.at(-1);
    if (last && time - last.time < .045) { last.spots.push(spot); if (last.free && wanted) { last.way = wanted; last.free = false; } continue; }
    // Dots are cut against the swing before, unless bombs send the saber back first
    swings.push({ time, spots: [spot], free: !wanted, way: wanted ?? (last ? resets(last, time, bombs) ? last.way : last.way.map(v => -v) : [0, -1]) });
  }
  // One cut takes several notes only along the line they are on
  for (const s of swings) {
    const from = s.spots.reduce((a, b) => dot(b, [...s.way, 0]) < dot(a, [...s.way, 0]) ? b : a), to = s.spots.reduce((a, b) => dot(b, [...s.way, 0]) > dot(a, [...s.way, 0]) ? b : a), line = [to[0] - from[0], to[1] - from[1]], far = Math.hypot(...line);
    if (far > .3 && dot(line, s.way) / far > .35) s.way = line.map(v => v / far);
  }
  return swings;
}

// Where the hand is when it winds up for a cut, and when it has followed through
const armBack = s => [s.grip[0] - s.way[0] * s.arm, s.grip[1] - s.way[1] * s.arm, s.grip[2] - habits.backZ],
  armOn = s => [s.grip[0] + s.way[0] * s.arm, s.grip[1] + s.way[1] * s.arm, s.grip[2] - habits.onZ];

class Hand {
  constructor(notes, side, body, bombs) {
    this.out = side ? 1 : -1;
    this.body = body;
    // Play it, see which bombs a blade comes near, and keep out of the way of those the next time
    const swings = swingsOf(notes, bombs), away = [];
    swings.forEach(s => { s.wanted = s.way; });
    for (let round = 0; ; round++) {
      this.#play(swings, side, away);
      const met = bombs.filter(b => this.#apart(b, t => this.at(t)) < CLOSE);
      if (!met.length || round === 5) break;
      this.#avoid(met, bombs, away, swings);
    }
  }

  /** How close a blade comes to a bomb on its way past the player. */
  #apart({ time, spot, speed }, poseAt) {
    let least = Infinity;
    const past = Math.min(.25, 1.5 / speed), z = this.body.at(time).position[2];
    for (let i = 0; i <= 6; i++) {
      const t = time - .02 + past * i / 6, { position, rotation } = poseAt(t), blade = rotate(rotation, [0, 0, 1]), to = [spot[0] - position[0], spot[1] - position[1], spot[2] + z - (t - time) * speed - position[2]], along = clamp(dot(to, blade), .05, 1);
      least = Math.min(least, Math.hypot(...to.map((v, k) => v - blade[k] * along)));
    }
    return least;
  }

  /** Finds somewhere to hold the saber while bombs go past. away: { from, to, arm, turn }, in order of time. */
  #avoid(met, bombs, away, swings) {
    for (const bomb of met) {
      const known = away.find(a => bomb.time >= a.from - .06 && bomb.time <= a.to + .06);
      if (known && (known.fresh || bomb.time < known.from || bomb.time > known.to) && Math.max(known.to, bomb.time) - Math.min(known.from, bomb.time) < .4 && !swings.some(s => s.time >= Math.min(known.from, bomb.time) && s.time <= Math.max(known.to, bomb.time))) { known.from = Math.min(known.from, bomb.time); known.to = Math.max(known.to, bomb.time); known.fresh = true; }
      else if (known) { known.early = Math.min(.06, known.early + .02); known.fresh = true; }
      else away.push({ from: bomb.time, to: bomb.time, early: .02, fresh: true });
    }
    away.sort((a, b) => a.from - b.from);
    for (const a of away) {
      if (!a.fresh) continue;
      a.fresh = false;
      const near = bombs.filter(b => b.time > a.from - .08 && b.time < a.to + .08), middle = (a.from + a.to) / 2, arm = this.arm.at(middle), turn = this.turns.at(middle), after = swings.find(s => s.time > a.to), before = swings.findLast(s => s.time < a.from);
      const wind = after && add(after.turn, after.way, -after.back), end = before && add(before.turn, before.way, before.on);
      // The less time there is, the more every step costs
      const hurry = left => .06 / clamp(left, .03, .3), later = after ? hurry(after.time - after.in - a.to - .05) : 0, sooner = before ? hurry(a.from - a.early - before.time - before.out) : 0;
      const turnsTo = [turn, ...[wind, end].filter(Boolean), ...Array.from({ length: 80 }, (_, i) => { const far = .45 + .5 * (i >> 4), angle = (i & 15) * Math.PI / 8; return [Math.cos(angle) * far, Math.sin(angle) * far]; })];
      let best = null;
      const wound = after && armBack(after), ended = before && armOn(before), shifts = [wound, wound && add(wound, [0, .15, 0]), wound && add(wound, [this.out * .08, .28, 0]), ended].filter(Boolean).map(v => add(v, arm, -1));
      for (const [dx, dy, dz] of [...shifts, [0, 0, 0], [0, .2, 0], [0, .4, 0], [0, -.15, 0], [this.out * .25, .1, 0], [this.out * .4, .2, -.1], [-this.out * .25, .15, 0], [0, .1, -.25]]) {
        const hold = [clamp(arm[0] + dx, -.8, .8), clamp(arm[1] + dy, .75, 1.6), clamp(arm[2] + dz, -.05, .5)];
        const moves = .4 * Math.hypot(dx, dy, dz) + (wound ? 3 * later * Math.hypot(...add(hold, wound, -1)) : 0) + (ended ? 3 * sooner * Math.hypot(...add(hold, ended, -1)) : 0);
        for (const to of turnsTo) {
          const effort = moves + .2 * Math.hypot(...add(to, turn, -1)) + (wind ? later * Math.hypot(...add(to, wind, -1)) : 0) + (end ? sooner * Math.hypot(...add(to, end, -1)) : 0);
          if (best && best.effort <= effort) continue;
          const still = t => ({ position: this.#grip(t, hold), rotation: turned(to) });
          const room = near.reduce((least, b) => Math.min(least, this.#apart(b, still)), Infinity), all = effort + Math.max(0, CLOSE + .08 - room) * 60;
          if (!best || all < best.effort) best = { effort: all, arm: hold, turn: to };
        }
      }
      a.arm = best.arm; a.turn = best.turn;
    }
  }

  #play(swings, side, away) {
    const { out, body } = this, arm = [], turns = [], still2 = [0, 0], still3 = [0, 0, 0];
    const rest = i => ({ arm: [out * (.27 + .03 * chance(i, side + 9)), .98 + .05 * chance(i, side + 5), .27 + .04 * chance(i, side + 6)], turn: [-out * (.12 + .12 * chance(i, side + 7)), .3 + .2 * chance(i, side + 8)] });
    const key = (list, time, at, speed, pull) => { if (!list.length || time > list.at(-1).time + 1e-4) list.push({ time, at, speed, pull }); };
    const hold = (list, time, i, shift) => { const r = rest(i); if (list === arm) key(arm, time + shift, r.arm, still3, still3); else key(turns, time, r.turn, still2, still2); };

    // What is in the way before the first cut, after every cut
    const first = away.filter(a => !swings.length || a.from <= swings[0].time);
    swings.forEach((s, i) => { s.away = away.filter(a => a.from > s.time && !(a.from > swings[i + 1]?.time)); });

    // First how far and how fast each swing can go with the time there is
    swings.forEach((s, i) => { s.way = s.wanted; s.again = i > 0 && dot(swings[i - 1].way, s.way) > .3; });
    swings.forEach((s, i) => {
      const before = swings[i - 1], after = swings[i + 1], gapIn = before ? s.time - before.time : 9, gapOut = after ? after.time - s.time : 9;
      s.roll = ofWay(habits.rolls, s.way, out) + habits.rollBy * chance(i, side + 10);
      const tilt = s.spots.length > 1 ? 0 : ofWay(habits.leans, s.way, out) + habits.leanBy * chance(i, side + 1), [x, y] = s.way;
      s.way = [x * Math.cos(tilt) - y * Math.sin(tilt), x * Math.sin(tilt) + y * Math.cos(tilt)];
      const room = (gap, again) => Math.min(habits.quick * (1 + habits.quickBy * chance(i, side + 2)), gap * (again ? habits.shareAgain : .5));
      s.in = room(gapIn, s.again);
      s.out = room(gapOut, after?.again);
      const held = (i ? before.away : first).at(-1), soon = s.away[0];
      if (held) s.in = Math.max(.035, Math.min(s.in, (s.time - held.to - held.early) * .6));
      if (held) held.early = Math.min(held.early, (s.time - held.to) * .15);
      if (soon) soon.early = Math.min(soon.early, (soon.from - s.time) * .1);
      if (soon) s.out = Math.max(.035, Math.min(s.out, (soon.from - soon.early - s.time) * .45));
      // A quarter of a wave each way, never faster than an arm can
      s.back = Math.min(habits.before * (1 + habits.beforeBy * chance(i, side + 3)), habits.fastest * s.in / (Math.PI / 2));
      s.on = Math.min(habits.after * (1 + habits.afterBy * chance(i, side + 4)) * (soon ? clamp((soon.from - s.time) / .35, .45) : 1), habits.fastest * s.out / (Math.PI / 2));
      s.fast = Math.min((s.back / s.in + s.on / s.out) / 2 * Math.PI / 2, 2 * s.back / s.in, 2 * s.on / s.out);
      // No arm swings in a plane: the path bows to one side, and there and back make a loop
      s.across = [-s.way[1], s.way[0]];
      s.bow = (out * habits.bow + habits.bowBy * chance(i, side + 11)) * Math.min(1, s.in / habits.quick, s.out / habits.quick);
      s.spot = [0, 1, 2].map(k => s.spots.reduce((sum, p) => sum + p[k], 0) / s.spots.length);
      const reach = [clamp(s.spot[0], -1.2, 1.2), clamp(s.spot[1], .4, 2.2)];
      s.grip = [out * habits.gripX + (reach[0] - out * .3) * habits.followX, habits.gripY + (reach[1] - 1.25) * habits.followY, habits.gripZ];
      s.arm = habits.arm * Math.min(1, (s.back + s.on) / 3);
    });

    // Then the arm, which goes first, and the saber after it, which has to meet the note from wherever the arm is
    const each = (list, atHit, atBack, atOn, speedAt, still, swerve, pullAt, driftAt) => swings.forEach((s, i) => {
      const next = swings[i + 1], hit = atHit(s), shift = list === arm ? -habits.lead : 0, wave = (from, to, T) => add(to, from, -1).map(v => v * (Math.PI / 2 / T) ** 2 * .8);
      const put = (time, at, speed, pull) => key(list, time + shift, at, speed, pull);
      const past = (these, until) => { for (const a of these) { if (a.from - a.early > (list.at(-1)?.time ?? -9) + .02 && a.from - a.early < until) put(a.from - a.early, list === arm ? a.arm : a.turn, still, still); if (a.to + a.early + .04 < until - .08) put(a.to + a.early + .04, list === arm ? a.arm : a.turn, still, still); } };
      if (i === 0 && first.length) { hold(list, first[0].from - .5, i, shift); past(first, s.time - s.in - .02); put(s.time - s.in, atBack(s), still, still); }
      else if (i === 0) { hold(list, s.time - .6, i, shift); put(s.time - s.in, atBack(s), still, wave(atBack(s), hit, s.in)); }
      put(s.time, hit, speedAt(s), pullAt(s));
      if (!next) { put(s.time + s.out, atOn(s), still, wave(atOn(s), hit, s.out)); past(s.away, Infinity); hold(list, Math.max(s.time, s.away.at(-1)?.to ?? 0) + .65, i + 1, shift); return; }
      const gap = next.time - s.time, end = atOn(s), start = atBack(next), ahead = atHit(next);
      if (s.away.length) { put(s.time + s.out, end, still, wave(end, hit, s.out)); past(s.away, next.time - next.in - .02); put(next.time - next.in, start, still, wave(start, ahead, next.in)); return; }
      if (gap <= FLOW && !next.again) {
        // One movement turns into the next
        const turn = mix(end, start, habits.turnAt), T = gap / 2;
        put(s.time + T, turn, add(start, end, -1).map(v => v / gap * habits.turnFast), mix(wave(turn, hit, T), wave(turn, ahead, T), .5));
        return;
      }
      const open = gap - s.out - next.in, begin = s.time + s.out;
      put(begin, end, driftAt(s, -1), wave(end, hit, s.out));
      const over = part => swerve(end, start, part, gap, i);
      if (gap > REST) {
        // Coming to a stop takes no longer in a long break
        const edge = Math.min(.25, .2 / open), places = [end, over(edge), over(.5), over(1 - edge), start], parts = [0, edge, .5, 1 - edge, 1];
        for (let k = 1; k < 4; k++) put(begin + open * parts[k], places[k], add(places[k + 1], places[k - 1], -1).map(v => v / open / (parts[k + 1] - parts[k - 1])), still);
      } else put(begin + open / 2, over(.5), add(start, end, -1).map(v => v / open * 1.2), still);
      put(next.time - next.in, start, driftAt(next, 1), wave(start, ahead, next.in));
    });

    each(arm, s => s.grip, armBack, armOn, s => [...s.way.map(v => v * s.arm * habits.armFast), 0], still3, (from, to, part, gap, i) => { const at = mix(from, to, part), much = Math.sin(part * Math.PI); return [at[0] + out * .06 * much, at[1] - .05 * much * letGo(gap), at[2] + (.03 * chance(i, side) - .04) * much]; }, () => still3, () => still3);
    this.arm = new Line(arm.length ? arm : [{ time: 0, at: rest(0).arm }]);
    for (const s of swings) {
      const grip = this.#grip(s.time), z = body.at(s.time).position[2], off = s.spots.length > 1 ? 0 : .05 * chance(s.time, side);
      s.turn = turnTo([s.spot[0] - s.way[1] * off - grip[0], s.spot[1] + s.way[0] * off - grip[1], s.spot[2] + z - grip[2]]);
    }
    const within = at => { const far = Math.hypot(...at); return far > WIDEST ? at.map(v => v * WIDEST / far) : at; };
    each(turns, s => s.turn, s => within(add(add(s.turn, s.way, -s.back), s.across, s.bow)), s => within(add(add(s.turn, s.way, s.on), s.across, s.bow)), s => s.way.map(v => v * s.fast), still2, (from, to, part, gap, i) => {
      // Around the outside from where the last swing ended to where the next one begins, not through the middle
      const a = Math.atan2(from[1], from[0]), far = mix([Math.hypot(...from)], [Math.hypot(...to)], part)[0], loose = 1 - letGo(gap) * (.9 + .3 * chance(i, side + 12)) * Math.sin(part * Math.PI) ** .5;
      let by = Math.atan2(to[1], to[0]) - a;
      by -= Math.round(by / (2 * Math.PI)) * 2 * Math.PI;
      if (Math.abs(by) > 2.2 && Math.cos(a + by / 2) * out + .3 * Math.sin(a + by / 2) < 0) by -= Math.sign(by) * 2 * Math.PI;
      const angle = a + by * part + .16 * chance(i, side + 13) * Math.sin(part * Math.PI), round = [Math.cos(angle) * far * loose, Math.sin(angle) * far * loose];
      // Close to straight ahead there is no outside
      return mix(mix(from, to, part), round, clamp((Math.min(Math.hypot(...from), Math.hypot(...to)) - .3) / .5));
    }, s => s.across.map(v => v * s.bow * habits.bend / (s.in * s.out)), (s, way) => add(s.across.map(v => v * -way * s.bow * habits.driftAcross), s.way, way * habits.drift));
    const rolls = [];
    for (const s of swings) key(rolls, s.time, [s.roll], [0], [0]);
    this.rolls = new Line(rolls.length ? rolls : [{ time: 0, at: [-out] }]);
    this.turns = new Line(turns.length ? turns : [{ time: 0, at: rest(0).turn }]);
  }

  #grip(time, at = this.arm.at(time)) {
    const { position } = this.body.at(time);
    return [at[0] + position[0] * .8, at[1] + (position[1] - EYES) * .7, at[2] + position[2]];
  }

  at(time) {
    const { out } = this, turn = this.turns.at(time), position = this.#grip(time);
    // Hands are never quite still
    position[0] += .004 * Math.sin(time * 2.3 + out); position[1] += .005 * Math.sin(time * 3.1 + out * 2);
    const roll = this.rolls.at(time)[0] / 2;
    return { position, rotation: spin(turned([turn[0] + .015 * Math.sin(time * 2.7 + out), turn[1] + .015 * Math.sin(time * 1.9 - out)]), [0, 0, Math.sin(roll), Math.cos(roll)]) };
  }
}

/**
 * Notes: { time, side, spot: [x, y, z], way: [x, y] or null for a dot, seen: [seconds before, right, below] in radians, on its way }.
 * Walls: { from, to, left, right, low, high }. Bombs: { time, spot, speed }. All in order of time, and as the player sees them who faces the way `facing` says.
 */
export class Autoplay {
  constructor(notes, walls = [], bombs = [], facing = new Facing()) {
    const end = Math.max(notes.at(-1)?.time ?? 0, bombs.at(-1)?.time ?? 0, ...walls.slice(-50).map(w => w.to));
    Object.assign(this, { facing, walls, bombs });
    this.body = new Body(notes, walls, bombs, end);
    this.hands = [0, 1].map(side => new Hand(notes.filter(n => n.side === side), side, this.body, bombs));
  }
  /** As if the player always faced ahead. */
  within(time) { return { head: this.body.at(time), left: this.hands[0].at(time), right: this.hands[1].at(time) }; }
  at(time) {
    const pose = this.within(time);
    if (this.facing.still) return pose;
    const turn = yawed(this.facing.at(time)), round = ({ position, rotation }) => ({ position: rotate(turn, position), rotation: spin(turn, rotation) });
    return { head: round(pose.head), left: round(pose.left), right: round(pose.right) };
  }
}
