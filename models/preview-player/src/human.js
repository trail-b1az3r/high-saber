// Plays a map the way a person would: arms that wind up, whip through the note and follow through, and a body that leans, ducks and never stands quite still.
// The speeds and angles are those of real replays: a tip passes a note at about 38 m/s, after 100 to 140 degrees of swing and with 90 to 120 to follow.
import { Instinct, lastOf } from './instinct.js';
import { rotate, spin } from './math.js';

const clamp = (v, low = 0, high = 1) => Math.max(low, Math.min(high, v));
const add = (a, b, k = 1) => a.map((v, i) => v + b[i] * k), mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t), dot = (a, b) => a.reduce((sum, v, i) => sum + v * b[i], 0);
/** Between -1 and 1, and always the same for the same numbers: the same map is played the same way every time. */
const chance = (a, b) => { const v = Math.sin(a * 127.1 + b * 311.7) * 43758.5453; return (v - Math.floor(v)) * 2 - 1; };

/**
 * How this player moves, measured in real replays: seconds, radians and meters of swings, how much they differ (…By), where hands and head are.
 * leans and rolls are for each way to cut, for a right hand, every 45 degrees from a cut to the right, over up:
 * how far the cut leans to the left of where the arrow points, and how the wrist is rolled.
 * clear, ahead, lift and stay are for bombs: meters from them, seconds before them, how far the hands go up,
 * and how much they want to stay where the last cut ended (raise: 0) or to point up (1).
 * ready and wind are for long breaks: how much of the next wind-up the saber waits in, and how many seconds before the cut the rest begins.
 * No two waits are the same: readyBy is how much ready differs, aside how far the blade waits to the side of it, and restX, restY and restZ where the hand is instead.
 * againTurn and againAt are the same for the way back to a cut in the direction of the last one: how far from its usual place blade and hand turn around.
 * While it waits it wanders as far as roam (the blade) and roamAt (the hand), somewhere else every so many seconds (every).
 */
export const habits = {
  quick: .125, quickBy: .242, shareAgain: .168, before: 2.2, beforeBy: .0529, fastest: 32.2, after: 1.76,
  afterBy: .106, bow: .166, bowBy: .488, gripX: .249, followX: .314, gripY: 1.2, followY: .143,
  gripZ: .247, arm: .444, backZ: .0868, onZ: .184, armFast: 5.93, lead: .00682, loose: .0756,
  looseFrom: .992, loosest: .442, rollBy: .381, leanBy: .149, bend: 1.46, driftAcross: 3.5, drift: -.497,
  leanTo: .323, turnAt: .522, turnFast: 2.33, swayX: .00476, swayX2: .00855, swayY: .00143, swayY2: .00363,
  clear: 1.93, ahead: .104, lift: .253, stay: .0341, raise: .43, ready: .916, wind: .151,
  leans: [.107, .0237, -.23, -.193, .321, .0999, -.0561, -.132], rolls: [.194, .654, 1.29, 1.68, .16, .642, 1.4, 2.17],
  againTurn: .5, againAt: .15, readyBy: .135, aside: .15, restX: .0375, restY: .0525, restZ: .06, roam: .248, roamAt: .0625, every: .6,
};
/** Takes over newer numbers, such as those of /api/habits. Whatever isn't a number for one of the habits is left out. */
export function learn(newer) {
  for (const [name, old] of Object.entries(habits)) {
    const value = newer?.[name];
    if (Array.isArray(old) ? Array.isArray(value) && value.length === old.length && value.every(Number.isFinite) : Number.isFinite(value)) habits[name] = value;
  }
}

/** What instinct.js knows (readInstinct). Null: only the habits play. */
let instinct = null;
export function follow(known) { instinct = known; }

const WIDEST = 2.75, OUTSIDE = .85;
// From one swing straight into the next below this. Above the other, the saber goes soon to where the next cut begins and waits there, partly wound up
// (habits.ready, habits.wind): it never goes back to the middle
const FLOW = .36, REST = .75;
// At the start of a map a saber is held up, this much wound up to cut down, as most maps begin. Never less than SOME, which is out of the middle
const CUT_DOWN = [0, -1], START = .55, SOME = .4;
// How far from straight ahead a wandering saber stays at least, unless it waits nearer
const OUT = 1;
const EYES = 1.7, STEP = .05, ROOM = .24, FAR = .95;
// Bombs: a blade nearer than CLOSE could touch one. People see them coming, so they are out of the way before, and further than they must be
const CLOSE = .28, TICK = .04;
// Nor does it wait among bombs with the saber straight ahead, nearer than MIDDLE radians: that costs AHEAD on every TICK
const MIDDLE = .6, AHEAD = .3;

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

/** Whether bombs right after a cut are where it ends: at the bottom after one down, at the top after one up, beside it after one across. Then the next goes the same way again. */
const resets = (last, time, bombs) => bombs.some(b => b.time > last.time + .02 && b.time < time - .02 && last.spots.some(s => {
  const [x, y] = [b.spot[0] - s[0], b.spot[1] - s[1]];
  return Math.abs(last.way[1]) > .3 ? Math.abs(x) < .7 && (last.way[1] < 0 ? b.spot[1] < 1.05 : b.spot[1] > 1.6) : Math.abs(y) < .4 && x * last.way[0] > -.1 && x * last.way[0] < 1.3;
}));

// Notes this close behind each other are one swing, and a longer run of them is more than anyone can swing at: an arm shakes ten times a second at most
const TOGETHER = .045, SHAKE = .1;

/** Everything one hand cuts, notes that come together as one swing. */
function swingsOf(notes, bombs) {
  const swings = [], runs = [];
  for (const n of notes) { const run = runs.at(-1); if (run && n.time - run.at(-1).time < TOGETHER) run.push(n); else runs.push([n]); }
  const swing = (time, part, shaken) => {
    const last = swings.at(-1), wanted = shaken ? null : part.find(n => n.way)?.way;
    // Dots are cut against the swing before, unless bombs send the saber back first
    swings.push({ time, spots: part.map(n => n.spot), free: !wanted, way: wanted ?? (last ? !shaken && resets(last, time, bombs) ? last.way : last.way.map(v => -v) : [0, -1]) });
  };
  for (const run of runs) {
    const from = run[0].time, long = run.at(-1).time - from, many = Math.floor(long / SHAKE);
    if (long < TOGETHER) swing(from, run);
    else if (many < 2) swing(from + long / 2, run);
    else for (let i = 0; i <= many; i++) {
      const time = from + long * i / many, half = long / many / 2;
      let part = run.filter(n => Math.abs(n.time - time) <= half);
      if (!part.length) part = [run.reduce((a, b) => Math.abs(b.time - time) < Math.abs(a.time - time) ? b : a)];
      swing(time, part, i > 0);
      swings.at(-1).shaken = true;
    }
  }
  // One cut takes several notes only along the line they are on
  for (const s of swings) if (!s.shaken) {
    const from = s.spots.reduce((a, b) => dot(b, [...s.way, 0]) < dot(a, [...s.way, 0]) ? b : a), to = s.spots.reduce((a, b) => dot(b, [...s.way, 0]) > dot(a, [...s.way, 0]) ? b : a), line = [to[0] - from[0], to[1] - from[1]], far = Math.hypot(...line);
    if (far > .3 && dot(line, s.way) / far > .35) s.way = line.map(v => v / far);
  }
  return swings;
}

// Where the hand is when it winds up for a cut, and when it has followed through
const armBack = s => [s.grip[0] - s.way[0] * s.arm + s.offAt[0], s.grip[1] - s.way[1] * s.arm + s.offAt[1], s.grip[2] - habits.backZ + s.offAt[2]],
  armOn = s => [s.grip[0] + s.way[0] * s.arm, s.grip[1] + s.way[1] * s.arm, s.grip[2] - habits.onZ];

class Hand {
  constructor(notes, side, body, bombs, end = notes.at(-1)?.time ?? 0, seed = 0, others = []) {
    this.out = side ? 1 : -1;
    // What differs from swing to swing also differs from map to map
    this.chance = (a, b) => chance(a + seed, b);
    this.body = body;
    this.end = end;
    // Play it, see which bombs a blade comes near, and plan a way around them. Then look again
    const swings = swingsOf(notes, bombs), wary = new Set();
    this.paths = new Map();
    swings.forEach(s => { s.wanted = s.way; });
    Object.assign(this, { swings, others });
    for (let round = 0; ; round++) {
      this.#play(swings, side);
      if (round === 5) break;
      const met = bombs.filter(b => this.#apart(b, t => this.at(t)) < (round ? CLOSE : habits.clear * .7));
      if (!met.length) break;
      const gaps = new Map();
      for (const b of met) { wary.add(b); const i = swings.findLastIndex(s => s.time < b.time); if (!gaps.has(i)) gaps.set(i, []); }
      for (const i of gaps.keys()) {
        const from = swings[i]?.time ?? -Infinity, to = swings[i + 1]?.time ?? Infinity, own = [...wary].filter(b => b.time > from && b.time <= to);
        this.paths.set(i, { ...this.paths.get(i), round, first: Math.min(...own.map(b => b.time)), last: Math.max(...own.map(b => b.time)) });
      }
      // With the times for these swings known, the ways between them
      this.#play(swings, side);
      for (const i of gaps.keys()) this.#plan(i, swings, bombs, side);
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

  /**
   * The best way for arm and saber from the end of one swing (i) to the start of the next, with bombs in between: every TICK it can be in any of
   * many poses. Being near a bomb costs, so does hurrying, and so does being anywhere else than where the last cut ended, with the hands lifted.
   */
  #plan(i, swings, bombs, side) {
    const { chance } = this;
    const path = this.paths.get(i), before = swings[i], after = swings[i + 1], start = before ? before.time + before.out : path.first - .6, end = after ? after.time - after.in : path.last + .6, steps = Math.min(150, Math.round((end - start) / (path.round > 1 ? TICK * .6 : TICK)));
    path.keys = [];
    if (steps < 2) return;
    const tick = (end - start) / steps, ends = t => ({ arm: this.arm.at(t - habits.lead), turn: this.turns.at(t) }), a = ends(start), b = ends(end), within = v => { const far = Math.hypot(...v); return far > WIDEST ? v.map(k => k * WIDEST / far) : v; };
    // Not to the same places after every cut
    const elsewhere = this.#elsewhere(i, side), askew = Math.PI / 16 * chance(i, side + 22);
    const lifted = (arm, up, out = 0, back = 0) => [clamp(arm[0] + this.out * out + elsewhere[0], -.8, .8), clamp(arm[1] + up + elsewhere[1], .7, 1.85), clamp(arm[2] - back + elsewhere[2], .05, .5)];
    const arms = [a.arm, b.arm, lifted(a.arm, .2), lifted(b.arm, .2), lifted(mix(a.arm, b.arm, .5), .35, .1), lifted(mix(a.arm, b.arm, .5), .1, .35), lifted(a.arm, .3, 0, .2), lifted(a.arm, .45), lifted(b.arm, .45)];
    const turns = [a.turn, b.turn, ...[1.2, 1.4].flatMap(k => [within(a.turn.map(v => v * k)), within(b.turn.map(v => v * k))]), [0, 0]];
    for (let ring = 1; ring <= 6; ring++) for (let k = 0; k < 16; k++) turns.push([Math.cos(k * Math.PI / 8 + askew) * ring * .42, Math.sin(k * Math.PI / 8 + askew) * ring * .42]);
    const A = arms.length, T = turns.length, blades = turns.map(t => rotate(turned(t), [0, 0, 1])), near = bombs.filter(o => o.time > start - .3 && o.time < end + habits.ahead && Math.abs(o.spot[0]) < 2), hard = 1 + path.round, keep = CLOSE + .1 + .04 * path.round, until = Math.max(...near.map(o => o.time).filter(t => t < end), path.last);
    const apart = (hand, blade, spot, z) => { const x = spot[0] - hand[0], y = spot[1] - hand[1], w = z - hand[2], along = clamp(x * blade[0] + y * blade[1] + w * blade[2], .05, 1); return Math.hypot(x - blade[0] * along, y - blade[1] * along, w - blade[2] * along); };
    const between = (from, to, much) => from.map(p => to.map(q => p.reduce((sum, v, k) => sum + (v - q[k]) ** 2, 0) * much / tick)), turning = between(turns, turns, .02), moving = between(arms, arms, .16);
    const goal = lifted(a.arm, habits.lift), wish = mix(a.turn, [clamp(a.turn[0], -.6, .6) + habits.aside * chance(i, side + 15), 1.4], clamp(habits.raise * (1 + habits.readyBy * chance(i, side + 14)))), stray = turns.map(t => habits.stay * Math.min(4, (t[0] - wish[0]) ** 2 + (t[1] - wish[1]) ** 2) + (Math.hypot(...t) < MIDDLE ? AHEAD : 0)), off = arms.map(v => .5 * v.reduce((sum, q, k) => sum + (q - goal[k]) ** 2, 0));
    let cost = new Float64Array(A * T).fill(1e9), half = new Float64Array(A * T);
    cost[0] = 0;
    const backs = [];
    for (let step = 1; step <= steps; step++) {
      const time = start + step * tick, next = new Float64Array(A * T), back = new Uint16Array(A * T), halfBack = new Uint16Array(A * T), body = this.body.at(time).position[2];
      for (let m = 0; m < A; m++) for (let t = 0; t < T; t++) {
        let best = Infinity, from = 0;
        for (let k = 0; k < T; k++) { const c = cost[m * T + k] + turning[k][t]; if (c < best) { best = c; from = k; } }
        half[m * T + t] = best; halfBack[m * T + t] = from;
      }
      const now = near.filter(o => time > o.time - habits.ahead - tick && time - tick < o.time + Math.min(.25, 1.5 / o.speed));
      for (let m = 0; m < A; m++) {
        const hand = now.length ? this.#grip(time, arms[m]) : null;
        for (let t = 0; t < T; t++) {
          let best = Infinity, from = 0;
          for (let k = 0; k < A; k++) { const c = half[k * T + t] + moving[k][m]; if (c < best) { best = c; from = k; } }
          let more = time < until ? stray[t] + off[m] : Math.hypot(...turns[t]) < MIDDLE ? AHEAD : 0;
          for (const o of now) {
            let least = Infinity;
            // Where it goes past during this step, and before that where it will arrive
            if (time < o.time - tick) least = apart(hand, blades[t], o.spot, o.spot[2] + body) + .1;
            else for (let k = -2; k <= 2; k++) least = Math.min(least, apart(hand, blades[t], o.spot, o.spot[2] + body - Math.max(-.02, time + k * tick / 3 - o.time) * o.speed));
            if (least < habits.clear) more += .6 * (habits.clear - least) ** 2;
            if (least < keep) more += hard * (3 + 40 * (keep - least));
          }
          next[m * T + t] = best + more; back[m * T + t] = from * T + halfBack[from * T + t];
        }
      }
      backs.push(back); cost = next;
    }
    // It has to end where the next swing starts
    const way = [T + 1];
    for (let step = steps - 1; step > 0; step--) way.unshift(backs[step][way[0]]);
    path.keys = way.slice(0, -1).map((at, k) => ({ time: start + (k + 1) * tick, arm: arms[at / T | 0], turn: turns[at % T] }));
    // Nobody moves from place to place in steps
    for (const name of ['arm', 'turn']) for (let pass = 0; pass < 2 - path.round; pass++) {
      const all = [name === 'arm' ? a.arm : a.turn, ...path.keys.map(k => k[name]), name === 'arm' ? b.arm : b.turn];
      path.keys.forEach((k, n) => { k[name] = all[n + 1].map((v, q) => v * .5 + (all[n][q] + all[n + 2][q]) * .25); });
    }
  }

  /** How far from its usual place a hand waits after swing i. */
  #elsewhere(i, side) { return [habits.restX, habits.restY, habits.restZ].map((far, k) => far * this.chance(i, side + 16 + 2 * k)); }

  #play(swings, side) {
    const { out, body, chance } = this, arm = [], turns = [], still2 = [0, 0], still3 = [0, 0, 0];
    // A hand with nothing to cut holds its saber up, not in the middle
    const rest = i => ({ arm: [out * (.27 + .03 * chance(i, side + 9)), 1.22 + .04 * chance(i, side + 5), .3 + .04 * chance(i, side + 6)], turn: [-out * (.1 + .06 * chance(i, side + 7)), 1.1 + .12 * chance(i, side + 8)] });
    const key = (list, time, at, speed, pull) => { if (!list.length || time > list.at(-1).time + 1e-4) list.push({ time, at, speed, pull }); };

    // First how far and how fast each swing can go with the time there is
    swings.forEach((s, i) => { s.way = s.wanted; s.again = i > 0 && dot(swings[i - 1].way, s.way) > .3; });
    swings.forEach((s, i) => {
      const before = swings[i - 1], after = swings[i + 1], gapIn = before ? s.time - before.time : 9, gapOut = after ? after.time - s.time : 9;
      s.roll = ofWay(habits.rolls, s.way, out) + habits.rollBy * chance(i, side + 10);
      const tilt = s.spots.length > 1 ? 0 : ofWay(habits.leans, s.way, out) + habits.leanBy * chance(i, side + 1), [x, y] = s.way;
      s.way = [x * Math.cos(tilt) - y * Math.sin(tilt), x * Math.sin(tilt) + y * Math.cos(tilt)];
      const room = (gap, again) => Math.min(habits.quick * (1 + habits.quickBy * chance(i, side + 2)), gap * (again ? habits.shareAgain : .5));
      // Going back for the same cut, nobody turns around in the same place twice. With little time there is little room for it
      const free = s.again ? clamp((gapIn - .15) / .35) : 0;
      s.offAt = [18, 20, 22].map(k => free * habits.againAt * chance(i + .5, side + k)); s.offTurn = [24, 26].map(k => free * habits.againTurn * chance(i + .5, side + k));
      s.in = room(gapIn, s.again);
      s.out = room(gapOut, after?.again);
      // Bombs right before or after leave less time, and less room to swing
      const held = this.paths.get(i - 1), soon = this.paths.get(i);
      if (held) s.in = clamp((s.time - held.last) * .7, .035, s.in);
      if (soon) s.out = clamp((soon.first - s.time) * .6, .035, s.out);
      // A quarter of a wave each way, never faster than an arm can
      s.back = Math.min(habits.before * (1 + habits.beforeBy * chance(i, side + 3)), habits.fastest * s.in / (Math.PI / 2));
      s.on = Math.min(habits.after * (1 + habits.afterBy * chance(i, side + 4)) * (soon ? clamp((soon.first - s.time) / .3, .45) : 1), habits.fastest * s.out / (Math.PI / 2));
      s.fast = Math.min((s.back / s.in + s.on / s.out) / 2 * Math.PI / 2, 2 * s.back / s.in, 2 * s.on / s.out);
      // No arm swings in a plane: the path bows to one side, and there and back make a loop
      s.across = [-s.way[1], s.way[0]];
      s.bow = (out * habits.bow + habits.bowBy * chance(i, side + 11)) * Math.min(1, s.in / habits.quick, s.out / habits.quick);
      s.spot = [0, 1, 2].map(k => s.spots.reduce((sum, p) => sum + p[k], 0) / s.spots.length);
      const reach = [clamp(s.spot[0], -1.2, 1.2), clamp(s.spot[1], .4, 2.2)];
      s.grip = [out * habits.gripX + (reach[0] - out * .3) * habits.followX, habits.gripY + (reach[1] - 1.25) * habits.followY, habits.gripZ];
      s.arm = habits.arm * Math.min(1, (s.back + s.on) / 3);
    });

    // Where a wait after swing i really is, and where it has wandered to at its nth moment. A blade never sinks to the middle, however far it wanders
    const waits = (list, i, at, n = 0) => {
      const hand = list === arm, far = hand ? this.#elsewhere(i, side) : [0, 0], roam = n ? hand ? habits.roamAt : habits.roam : 0;
      const spot = at.map((v, k) => v + far[k] + roam * chance(i + n * 17.3, side + 24 + 2 * k + (hand ? 0 : 6)));
      if (hand) return spot;
      const angle = Math.hypot(...at), side2 = habits.aside * chance(i, side + 15);
      if (angle > 1e-6) { spot[0] -= at[1] / angle * side2; spot[1] += at[0] / angle * side2; }
      const now = Math.hypot(...spot), least = Math.min(angle, OUT), most = WIDEST;
      return now < least ? now < 1e-6 ? at : spot.map(v => v * least / now) : now > most ? spot.map(v => v * most / now) : spot;
    };
    /** Waits from one time to another, and nobody holds still until then. */
    const linger = (list, i, at, from, to, put, still) => {
      const long = to - from, many = long > .05 ? Math.max(1, Math.round(long / clamp(habits.every, .3, 3))) : 0, stops = Array.from({ length: many + 1 }, (_, n) => waits(list, i, at, n));
      stops.forEach((spot, n) => put(from + (many && long * n / many), spot, n && n < many ? add(stops[n + 1], stops[n - 1], -1).map(v => v * many / long / 2) : still, still));
    };
    // How much of a wind-up a saber waits in after swing i
    const much = i => Math.max(SOME, habits.ready * (1 + habits.readyBy * chance(i, side + 14)));
    // Then the arm, which goes first, and the saber after it, which has to meet the note from wherever the arm is
    // atReady(s, way, much): so much wound up for a cut that way, where s is cut
    const each = (list, atHit, atBack, atOn, speedAt, still, swerve, pullAt, driftAt, atReady) => swings.forEach((s, i) => {
      const next = swings[i + 1], hit = atHit(s), shift = list === arm ? -habits.lead : 0, wave = (from, to, T) => add(to, from, -1).map(v => v * (Math.PI / 2 / T) ** 2 * .8);
      const put = (time, at, speed, pull) => key(list, time + shift, at, speed, pull);
      // Around bombs the way is planned
      const past = path => path.keys?.forEach((k, n, all) => { const name = list === arm ? 'arm' : 'turn', a = all[n - 1], b = all[n + 1]; put(k.time, k[name], a && b ? add(b[name], a[name], -1).map(v => v / (b.time - a.time)) : still, still); });
      const around = this.paths.get(i), early = this.paths.get(-1);
      // Up and ready to cut down from the start of the map, wherever the first note turns out to be
      if (i === 0 && early) { linger(list, -1, atReady(s, CUT_DOWN, START), Math.min(0, early.first - .6), early.first - .6, put, still); past(early); put(s.time - s.in, atBack(s), still, still); }
      else if (i === 0) { linger(list, -1, atReady(s, CUT_DOWN, START), Math.min(0, s.time - s.in - .35), s.time - s.in - .35, put, still); put(s.time - s.in, atBack(s), still, wave(atBack(s), hit, s.in)); }
      put(s.time, hit, speedAt(s), pullAt(s));
      if (!next) {
        put(s.time + s.out, atOn(s), still, wave(atOn(s), hit, s.out));
        if (around) past(around);
        // While the other hand plays on, ready again for whatever comes
        const after = Math.max(s.time + s.out, around?.last ?? 0);
        if (this.end - after > 1.5) linger(list, i, atReady(s, CUT_DOWN, START), after + .6, this.end, put, still);
        return;
      }
      const gap = next.time - s.time, end = atOn(s), start = atBack(next), ahead = atHit(next);
      if (around) { put(s.time + s.out, end, still, wave(end, hit, s.out)); past(around); put(next.time - next.in, start, still, wave(start, ahead, next.in)); return; }
      if (gap <= FLOW && !next.again) {
        // One movement turns into the next
        const turn = mix(end, start, habits.turnAt), T = gap / 2;
        put(s.time + T, turn, add(start, end, -1).map(v => v / gap * habits.turnFast), mix(wave(turn, hit, T), wave(turn, ahead, T), .5));
        return;
      }
      const open = gap - s.out - next.in, begin = s.time + s.out;
      put(begin, end, driftAt(s, -1), wave(end, hit, s.out));
      if (gap > REST) {
        // Soon on the way to the next cut, and then it waits there, thinking of it: getting ready takes no longer in a long break
        const wind = clamp(habits.wind, .1, .6), ready = atReady(next, next.way, much(i)), wait = waits(list, i, ready), T = clamp(open - wind, .25, .7), over = part => swerve(end, wait, part, gap, i);
        const edge = Math.min(.25, .2 / T), places = [end, over(edge), over(.5), over(1 - edge), wait], parts = [0, edge, .5, 1 - edge, 1];
        for (let k = 1; k < 4; k++) put(begin + T * parts[k], places[k], add(places[k + 1], places[k - 1], -1).map(v => v / T / (parts[k + 1] - parts[k - 1])), still);
        linger(list, i, ready, begin + T, next.time - next.in - Math.min(wind, open - T), put, still);
      } else put(begin + open / 2, swerve(end, start, .5, gap, i), add(start, end, -1).map(v => v / open * 1.2), still);
      put(next.time - next.in, start, driftAt(next, 1), wave(start, ahead, next.in));
    });

    each(arm, s => s.grip, armBack, armOn, s => [...s.way.map(v => v * s.arm * habits.armFast), 0], still3, (from, to, part, gap, i) => { const at = mix(from, to, part), much = Math.sin(part * Math.PI); return [at[0] + out * .06 * much, at[1] - .05 * much * letGo(gap), at[2] + (.03 * chance(i, side) - .04) * much]; }, () => still3, () => still3,
      (s, way, much) => [s.grip[0] - way[0] * s.arm * much, s.grip[1] - way[1] * s.arm * much, s.grip[2] - habits.backZ * much]);
    if (!swings.length) for (const [list, at, still] of [[arm, rest(0).arm, still3], [turns, rest(0).turn, still2]]) linger(list, 0, at, 0, this.end, (...k) => key(list, ...k), still);
    this.arm = new Line(arm);
    for (const s of swings) {
      const grip = this.#grip(s.time), z = body.at(s.time).position[2], off = s.spots.length > 1 ? 0 : .05 * chance(s.time, side);
      s.turn = turnTo([s.spot[0] - s.way[1] * off - grip[0], s.spot[1] + s.way[0] * off - grip[1], s.spot[2] + z - grip[2]]);
    }
    const within = at => { const far = Math.hypot(...at); return far > WIDEST ? at.map(v => v * WIDEST / far) : at; };
    each(turns, s => s.turn, s => within(add(add(add(s.turn, s.way, -s.back), s.across, s.bow), s.offTurn)), s => within(add(add(s.turn, s.way, s.on), s.across, s.bow)), s => s.way.map(v => v * s.fast), still2, (from, to, part, gap, i) => {
      // Around the outside from where the last swing ended to where the next one begins, not through the middle,
      // and as far out all the way: however long the break, it doesn't sink back to straight ahead
      const a = Math.atan2(from[1], from[0]), far = mix([Math.hypot(...from)], [Math.hypot(...to)], part)[0];
      let by = Math.atan2(to[1], to[0]) - a;
      by -= Math.round(by / (2 * Math.PI)) * 2 * Math.PI;
      if (Math.abs(by) > 2.2 && Math.cos(a + by / 2) * out + .3 * Math.sin(a + by / 2) < 0) by -= Math.sign(by) * 2 * Math.PI;
      const angle = a + by * part + .16 * chance(i, side + 13) * Math.sin(part * Math.PI), round = [Math.cos(angle) * far, Math.sin(angle) * far];
      // Close to straight ahead there is no outside
      return mix(mix(from, to, part), round, clamp((Math.min(Math.hypot(...from), Math.hypot(...to)) - .3) / .5));
    }, s => s.across.map(v => v * s.bow * habits.bend / (s.in * s.out)), (s, way) => add(s.across.map(v => v * -way * s.bow * habits.driftAcross), s.way, way * habits.drift),
    (s, way, much) => within(add(add(s.turn, way, -s.back * much), [-way[1], way[0]], s.bow * much)));
    const rolls = [];
    for (const s of swings) key(rolls, s.time, [s.roll], [0], [0]);
    this.rolls = new Line(rolls.length ? rolls : [{ time: 0, at: [-out] }]);
    this.turns = new Line(turns);
    // What was learnt goes on top of these ways, so it is asked again
    this.instinct = instinct && new Instinct(instinct, swings, this.others, out, chance, time => this.usual(time));
  }

  /** Where blade and hand are by habit alone, for the network. */
  usual(time) { return { turn: this.turns.at(time), soon: this.turns.at(time + .02), arm: this.arm.at(time), head: this.body.at(time).position }; }

  #grip(time, at = this.arm.at(time)) {
    const { position } = this.body.at(time);
    return [at[0] + position[0] * .8, at[1] + (position[1] - EYES) * .7, at[2] + position[2]];
  }

  at(time) {
    const { out } = this, position = this.#grip(time);
    let turn = this.turns.at(time);
    // Ways around bombs are planned, and stay as they are
    const i = this.instinct ? lastOf(this.swings, time) : -1, more = i >= 0 && !this.paths.has(i) && this.instinct.at(time, i);
    if (more) {
      // Never back to the middle between two cuts: where habit holds the blade out, it stays on that side, and OUTSIDE. Sweeping past the middle is another thing
      const usual = Math.hypot(...turn), held = clamp((usual - .4) / .35), aside = turn.map(v => v / (usual || 1));
      turn = [turn[0] + more[0], turn[1] + more[1]];
      const short = Math.min(usual, OUTSIDE) - dot(turn, aside);
      if (short > -.2) turn = add(turn, aside, held * held * (3 - 2 * held) * (short > .2 ? short : (short + .2) ** 2 / .8));
      const far = Math.hypot(...turn);
      if (far > WIDEST) turn = turn.map(v => v * WIDEST / far);
      for (let k = 0; k < 3; k++) position[k] += more[k + 2];
    }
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
    const seed = notes.length ? Math.floor((notes.length * 7.31 + notes.at(-1).time * 13.7 + notes.reduce((sum, n, i) => sum + n.spot[0] * (i % 7 + 1), 0)) % 997 + 997) % 997 : 0;
    this.body = new Body(notes, walls, bombs, end);
    this.hands = [0, 1].map(side => new Hand(notes.filter(n => n.side === side), side, this.body, bombs, end, seed, swingsOf(notes.filter(n => n.side !== side), bombs).map(s => ({ ...s, wanted: s.way }))));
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
