// How a whole body moves when all that is known is where its head and hands are: a back that bends, arms that reach for the sabers,
// 
// and hips and legs that are only an estimate, made from how real people move (people.js).

import { facing, place, rotate, spin, times } from './math.js';
import { slerp } from './values.js';
import { Cloth } from './cloth.js';
import { bodyOf, DOES, ELBOW, KNOWN, step } from './people.js';

const STILL = [0, 0, 0, 1], add = (a, b, k = 1) => [a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k], less = (a, b) => add(a, b, -1), size = v => Math.hypot(v[0], v[1], v[2]);
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], unit = v => { const l = size(v) || 1; return [v[0] / l, v[1] / l, v[2] / l]; }, back = ([x, y, z, w]) => [-x, -y, -z, w];
const clamp = (v, low, high) => Math.min(high, Math.max(low, v)), around = (axis, angle) => { const s = Math.sin(angle / 2); return [axis[0] * s, axis[1] * s, axis[2] * s, Math.cos(angle / 2)]; };
const turned = yaw => around([0, 1, 0], yaw), near = angle => angle - 2 * Math.PI * Math.round(angle / (2 * Math.PI));
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

/** Up to `from` as it is, then slower and slower up to `most`. */
const eased = (v, from, most) => { const a = Math.abs(v); return a <= from ? v : Math.sign(v) * (from + (most - from) * Math.tanh((a - from) / (most - from))); };

/** Turned to where something faces, and leaning over by x and z. */
function tilted(yaw, [x, z]) { const l = Math.max(1, Math.hypot(x, z) / .85), a = x / l, b = z / l; return spin(between([0, 1, 0], [a, Math.sqrt(1 - a * a - b * b), b]), turned(yaw)); }

/** The shortest turn from one direction to another. */
function between(a, b) {
  const u = unit(a), v = unit(b), w = 1 + dot(u, v);
  if (w < 1e-5) return around(unit(Math.abs(u[0]) < .9 ? cross(u, [1, 0, 0]) : cross(u, [0, 1, 0])), Math.PI);
  const q = [...cross(u, v), w], l = Math.hypot(...q);
  return q.map(n => n / l);
}

const RATE = 60, AWAY = .115, TURNED = .42;
/** How feet stand with the larger network, measured on real players: over how many seconds the places they belong to are averaged, how far away or turned they may be, and how many seconds ahead a step looks. */
export const STANDS = { wide: 1, away: .06, turned: .4, ahead: 8 };
/** The same number between 0 and 1 for the same place in a row. */
const chance = n => { const v = Math.sin(n * 127.1 + 11.7) * 43758.5453; return v - Math.floor(v); }, ease = t => { const p = clamp(t, 0, 1); return p * p * (3 - 2 * p); };

/** Which way a head looks on the floor, also when it looks straight down. */
export function yawOf(rotation) {
  const f = rotate(rotation, [0, 0, 1]), u = rotate(rotation, [0, 1, 0]);
  return Math.atan2(f[0] - u[0] * f[1], f[2] - u[2] * f[1]);
}

/**
 * How a replay's body moves over the whole time, worked out once, so that each moment looks the same however it is reached. Only head and hands are known.
 * Hips, back and feet are where they were on real people who held head and hands like that.
 */
export class Motion {
  /** poseAt: time → { head, left, right }. narrow: the least from the middle to a foot, in metres. advanced: with jumps, a real walk and a body that has weight. plus: the larger network (people.js), with feet that stay where they are as long as real ones do. */
  constructor(poseAt, end, narrow = .07, sole = .11, advanced = false, plus = null) {
    this.sole = sole; this.narrow = narrow; this.plus = plus;
    const count = this.count = Math.max(2, Math.ceil(end * RATE) + 1), list = () => new Float64Array(count), poses = Array.from({ length: count }, (_, i) => poseAt(i / RATE));
    const head = [list(), list(), list()], turn = [list(), list(), list(), list()], neck = [list(), list(), list()], yaw = list(), known = Object.fromEntries(KNOWN.map(name => [name, list()]));
    /** How high the eyes are when the player stands. */
    const tall = this.tall = poses.map(p => p.head.position[1]).sort((a, b) => a - b)[Math.floor(count * .75)] || 1;
    poses.forEach(({ head: { position, rotation } }, i) => {
      const own = yawOf(rotation), same = i && turn.reduce((sum, t, k) => sum + t[i - 1] * rotation[k], 0) < 0 ? -1 : 1;
      rotation.forEach((v, k) => { turn[k][i] = v * same; });
      position.forEach((v, k) => { head[k][i] = v; });
      add(position, rotate(rotation, [0, -.06, -.06]), tall).forEach((v, k) => { neck[k][i] = v; });
      yaw[i] = i ? yaw[i - 1] + near(own - yaw[i - 1]) : own;
    });
    // The head as it was, only without the shaking of its recording
    this.head = head.map(calmed); this.turn = turn.map(calmed);
    const look = soft(yaw, .35 * RATE), slow = soft(yaw, 1.2 * RATE), [near1x, near1z, far1x, far1z, nowX, nowZ] = [soft(neck[0], RATE), soft(neck[2], RATE), soft(neck[0], 3 * RATE), soft(neck[2], 3 * RATE), soft(neck[0], .1 * RATE), soft(neck[2], .1 * RATE)];
    // From the way the player looks, in shares of the player's height
    const seen = (i, x, z) => { const c = Math.cos(look[i]), s = Math.sin(look[i]); return [(x * c - z * s) / tall, (x * s + z * c) / tall]; }, work = list();
    poses.forEach((pose, i) => {
      const [tiltX, , tiltZ] = rotate(back(turned(look[i])), rotate(pose.head.rotation, [0, 1, 0])), low = clamp(1 - pose.head.position[1] / tall, -.1, .5), before = Math.max(0, i - 1), after = Math.min(count - 1, i + 1), span = (after - before) / RATE;
      const [shiftX, shiftZ] = seen(i, neck[0][i] - near1x[i], neck[2][i] - near1z[i]), [wayX, wayZ] = seen(i, neck[0][i] - far1x[i], neck[2][i] - far1z[i]), [speedX, speedZ] = seen(i, (nowX[after] - nowX[before]) / span, (nowZ[after] - nowZ[before]) / span);
      const all = { low, tiltX, tiltZ, nod: rotate(pose.head.rotation, [0, 0, 1])[1], look: near(yaw[i] - look[i]), shiftX, shiftZ, speedX, speedZ, lowLow: low * low, lowTilt: low * tiltZ, lookSlow: slow[i] - look[i], wayX, wayZ };
      for (const side of ['left', 'right']) {
        const from = pose[side].position, [x, z] = seen(i, from[0] - neck[0][i], from[2] - neck[2][i]);
        all[side + 'X'] = clamp(x, -.7, .7); all[side + 'Y'] = clamp((from[1] - neck[1][i]) / tall, -.7, .7); all[side + 'Z'] = clamp(z, -.7, .7);
        work[i] += i ? Math.min(3, size(less(from, poses[i - 1][side].position)) * RATE / 2) : 0;
      }
      for (const name in all) known[name][i] = all[name];
    });
    for (const side of ['left', 'right']) for (const k of 'XYZ') { const now = known[side + k]; known[side + 'Slow' + k] = soft(now, .4 * RATE); known[side + k] = soft(now, .1 * RATE); }
    this.busy = soft(work, .3 * RATE).map(v => clamp(v, 0, 1));
    const does = Object.fromEntries(DOES.map(name => [name, list()])), from = [...KNOWN.map(name => [known[name], 0]), ...plus?.seconds.flatMap(s => plus.names.map(name => [known[name], Math.round(s * RATE)])) ?? []], told = new Float64Array(from.length);
    for (let i = 0; i < count; i++) { from.forEach(([l, later], n) => { told[n] = l[clamp(i + later, 0, count - 1)]; }); bodyOf(told, plus).forEach((v, n) => { does[DOES[n]][i] = v; }); }
    const guess = (name, wide) => soft(does[name], wide * RATE), place = (x, z, wide) => {
      const [a, b] = [guess(x, wide), guess(z, wide)], made = [list(), list()];
      for (let i = 0; i < count; i++) { const c = Math.cos(look[i]), s = Math.sin(look[i]); made[0][i] = (a[i] * c + b[i] * s) * tall; made[1][i] = (b[i] * c - a[i] * s) * tall; }
      return made;
    };
    const quick = .07, calm = .2, hips = place('hipsX', 'hipsZ', quick), feet = place('feetX', 'feetZ', calm), lean = name => place(name + 'X', name + 'Z', quick).map(l => l.map(v => v / tall)), way = (name, wide) => guess(name, wide).map((v, i) => v + look[i]);
    this.x = calmed(neck[0]).map((v, i) => v + hips[0][i]); this.z = calmed(neck[2]).map((v, i) => v + hips[1][i]);
    this.bend = guess('back', quick).map(v => clamp(v, .7, 1.02));
    this.yaw = look; this.hips = way('hipsTurn', quick); this.chest = way('chestTurn', quick); this.hipsTilt = lean('hipsTilt'); this.chestTilt = lean('chestTilt');
    // Where the feet belong
    const middle = [soft(neck[0], calm * RATE).map((v, i) => v + feet[0][i]), soft(neck[2], calm * RATE).map((v, i) => v + feet[1][i])], apartX = guess('apartX', calm), apartZ = guess('apartZ', calm);
    this.feet = [-1, 1].map(side => {
      const f = { side, number: 0, from: null, to: null, since: 0, lasts: 0, still: 0, spotX: list(), spotZ: list(), spotYaw: way(side < 0 ? 'leftTurn' : 'rightTurn', calm) };
      for (let i = 0; i < count; i++) {
        const c = Math.cos(look[i]), s = Math.sin(look[i]), out = Math.max(narrow, apartX[i] * tall / 2) * side, ahead = apartZ[i] * tall / 2 * side;
        f.spotX[i] = middle[0][i] + out * c + ahead * s; f.spotZ[i] = middle[1][i] + ahead * c - out * s;
      }
      if (plus) for (const name of ['spotX', 'spotZ', 'spotYaw']) f[name] = soft(f[name], STANDS.wide * RATE);
      for (const name of ['x', 'z', 'yaw', 'up', 'pitch']) f[name] = list();
      f.now = this.#spot(0, f, 0);
      return f;
    });
    if (advanced) { this.jumps = this.#jumps(); this.#paces(); }
    this.#walk();
    if (advanced) this.#weight(work);
  }

  /** Every time the player was off the floor. A head only falls that fast when nothing holds it. */
  #jumps() {
    const { count, tall } = this, high = soft(this.head[1], .03 * RATE), found = [], pull = i => (high[i + 1] - 2 * high[i] + high[i - 1]) * RATE * RATE, speed = i => (high[Math.min(count - 1, i + 1)] - high[Math.max(0, i - 1)]) * RATE / 2;
    for (let i = 1; i < count - 1; i++) {
      if (pull(i) > -5) continue;
      let last = i;
      while (last < count - 2 && pull(last + 1) < -5) last++;
      // Up at first, down in the end, and from about where the player stands: ducking quickly begins the other way
      const from = i - 1, to = last + 1, top = Math.max(...high.subarray(from, to + 1));
      if (to - from > .16 * RATE && to - from < 1.2 * RATE && speed(i) > .6 && speed(last) < -.5 && top > tall * 1.02 && top - (high[from] + high[to]) / 2 > .03) found.push({ from, to, rise: high.slice(from, to + 1).map((v, k) => Math.max(0, v - high[from] - (high[to] - high[from]) * k / (to - from))), hard: Math.min(3, -speed(to)) });
      i = last;
    }
    return found;
  }

  /** How fast the player goes somewhere, and whether they walk on the spot. */
  #paces() {
    const { count, tall } = this, [x, z] = [soft(this.x, .22 * RATE), soft(this.z, .22 * RATE)], at = (l, i) => l[clamp(i, 0, count - 1)], pace = Float64Array.from({ length: count }, (_, i) => Math.hypot(at(x, i + 1) - at(x, i - 1), at(z, i + 1) - at(z, i - 1)) * RATE / 2);
    this.pace = soft(pace, .12 * RATE);
    // A head is lowest when a foot comes down in front, on real people to a twentieth of a second. So where it goes up and down like a clock, the steps are known
    const slow = soft(this.head[1], .3 * RATE), bob = soft(this.head[1], .04 * RATE).map((v, i) => v - slow[i]), lows = [], run = [];
    for (let i = 1; i < count - 1; i++) if (bob[i] < -.0025 * tall && bob[i] <= bob[i - 1] && bob[i] < bob[i + 1] && !(lows.length && i - lows.at(-1) < .2 * RATE)) lows.push(i);
    this.beats = [];
    const close = () => { if (run.length >= (this.pace[run[0]] > .32 ? 3 : 5)) this.beats.push(run.slice()); run.length = 0; };
    lows.forEach((i, k) => {
      const free = !this.jumps.some(j => i > j.from - 12 && i < j.to + 12), last = run.at(-1), gap = i - last, walks = this.pace[i] > .32, high = k ? Math.max(...bob.subarray(lows[k - 1], i)) - bob[i] : 0;
      if (run.length && !(free && gap < .85 * RATE && high > (walks ? .006 : .012) * tall && (run.length < 2 || Math.abs(gap - (last - run.at(-2))) < (walks ? .4 : .25) * gap))) close();
      if (free) run.push(i);
    });
    close();
  }

  /** Weight: hips and chest swing on a little after they stop, and everything gives way when the feet come down. */
  #weight(work) {
    const { count } = this, swing = (list, hard, damp, much) => {
      let at = list[0], speed = 0; const made = new Float64Array(count), h = 1 / RATE;
      for (let i = 0; i < count; i++) { for (let k = 0; k < 2; k++) { speed += ((list[i] - at) * hard * hard - 2 * damp * hard * speed) * h / 2; at += speed * h / 2; } made[i] = list[i] + (at - list[i]) * much; }
      return made;
    };
    this.hips = swing(this.hips, 17, .5, .75); this.chest = swing(this.chest, 13, .42, .7);
    this.hipsTilt = this.hipsTilt.map(l => swing(l, 15, .5, .7)); this.chestTilt = this.chestTilt.map(l => swing(l, 12, .42, .7));
    const give = new Float64Array(count), hit = (i, much, long) => { for (let k = 0; k < long * 5 && i + k < count; k++) give[i + k] += much * k / long * Math.exp(1 - k / long); };
    for (const { to, hard } of this.jumps) hit(to, .022 * hard, .1 * RATE);
    for (const f of this.feet) for (let i = 1; i < count; i++) if (f.up[i - 1] > 0 && !f.up[i]) hit(i, Math.min(.012, .004 + .006 * this.pace[i]), .05 * RATE);
    this.bend = this.bend.map((v, i) => Math.max(.62, v - Math.min(.1, give[i])));
  }

  /** Where a foot belongs at a time. Nobody puts it in the same place twice. */
  #spot(i, f, number, plain = false) {
    if (this.plus) return this.#stand(i, f);
    const k = Math.min(this.count - 1, i), seed = number * 2 + (f.side > 0), much = plain ? .02 : .07 + .1 * this.busy[k], c = Math.cos(this.yaw[k]), s = Math.sin(this.yaw[k]);
    // Now a little before the other, now behind it, and never closer together
    const across = (chance(seed) - .3) * much * f.side, ahead = ((number & 1 ? .5 : -.5) * .7 + (chance(seed + .37) - .5) * .6) * much * 1.3;
    return [f.spotX[k] + across * c + ahead * s, f.spotZ[k] + ahead * c - across * s, f.spotYaw[k] + (chance(seed + .71) - .5) * .2];
  }

  /** Where a foot best stands from a time on: the middle of where it belongs, for as long as that stays close. */
  #stand(i, f) {
    const from = Math.min(this.count - 1, i), until = Math.min(this.count, from + Math.max(1, Math.round(STANDS.ahead * RATE))), sum = [0, 0, 0];
    let n = 0;
    for (let k = from; k < until; k += 6, n++) {
      if (n && (Math.hypot(f.spotX[k] - sum[0] / n, f.spotZ[k] - sum[1] / n) > STANDS.away || Math.abs(f.spotYaw[k] - sum[2] / n) > STANDS.turned)) break;
      sum[0] += f.spotX[k]; sum[1] += f.spotZ[k]; sum[2] += f.spotYaw[k];
    }
    return sum.map(v => v / n);
  }

  #walk() {
    this.sway = [new Float64Array(this.count), new Float64Array(this.count)];
    const { feet } = this, done = (f, i) => f.to ? (i - f.since) / f.lasts : 1;
    let rest = 0, wait = .8;
    const { jumps = [], pace, beats = [] } = this, strides = new Map(beats.flatMap(this.#marks, this));
    let jump = 0, landed = -99, last = 0;
    for (let i = 0; i < this.count; i++) {
      for (const f of feet) if (f.to && done(f, i) >= 1) { f.now = f.to; f.to = null; landed = i; last = feet.indexOf(f); }
      if (jump < jumps.length && i >= jumps[jump].to) jump++;
      const flight = jumps[jump] && i >= jumps[jump].from ? jumps[jump] : null;
      if (flight && i === flight.from) for (const f of feet) {
        const to = this.#spot(flight.to, f, ++f.number);
        Object.assign(f, { from: f.to ? f.from.map((v, k) => v + (f.to[k] - v) * ease((done(f, i) - .08) / .86)) : f.now, since: i, lasts: flight.to - flight.from, still: 0, stride: null });
        f.to = [to[0], to[1], f.from[2] + near(to[2] - f.from[2])];
        rest = 0;
      }
      // As if it had been put down without chance, so that chance alone never asks for a step
      const wants = feet.map(f => {
        if (f.to) return 0;
        return Math.max(Math.hypot(f.now[0] - f.spotX[i], f.now[1] - f.spotZ[i]) / (this.plus ? STANDS.away : AWAY), Math.abs(near(f.now[2] - f.spotYaw[i])) / (this.plus ? STANDS.turned : TURNED));
      });
      rest += feet[0].to || feet[1].to ? 0 : this.busy[i] / RATE;
      this.sway[0][i] = this.sway[1][i] = 0;
      feet.forEach((f, k) => { if (f.to) { const other = feet[1 - k].now; for (const a of [0, 1]) this.sway[a][i] += (other[a] - f.from[a]) * .13; } });
      let next = wants[0] >= wants[1] ? 0 : 1, much = wants[next], stride = null;
      if (pace && !flight) {
        const soon = jumps[jump] ? jumps[jump].from - i : Infinity, beat = strides.get(i);
        if (beat) { next = beat.foot; much = feet[next].to ? 0 : 10; stride = beat; }
        else if (pace[i] > .32) {
          // One foot after the other, as often as people do at that speed, and put down so far ahead that the body is over it halfway through
          const each = RATE * .58 * clamp(pace[i], .5, 4) ** -.6, fast = clamp((pace[i] - 1.8) / 1, 0, 1);
          const behind = feet.map(f => Math.hypot(f.now[0] - this.x[i], f.now[1] - this.z[i])), left = Math.max(...behind) > .36 * this.tall;
          next = feet[0].to || feet[1].to ? next : left ? +(behind[1] > behind[0]) : 1 - last;
          if (landed < 0 || i - landed > each * 2) { const c = Math.cos(this.yaw[i]), s = Math.sin(this.yaw[i]), k = Math.min(this.count - 1, i + 12), side = (this.x[k] - this.x[i]) * c - (this.z[k] - this.z[i]) * s; if (Math.abs(side) > .04) next = side > 0 ? 1 : 0; }
          much = feet[next].to || !fast && feet[1 - next].to || i - landed < 2 ? 0 : 9;
          stride = { lasts: Math.round(each * (.94 + .5 * fast)), ahead: each * (.44 - .28 * fast), up: 0 };
        } 
        // No step that is still on its way when a jump or a known one begins
        const lasts = stride?.lasts ?? 14;
        if (soon < lasts + 3 || !beat && much > 1 && this.#marked(strides, i, lasts)) much = 0;
        if (!beat && this.#marked(strides, i, 24)) rest = 0;
      }
      // Who plays doesn't stand like a post: now and then a foot is put down anew, the one that carries less
      if (!this.plus && much <= 1 && rest > wait && !flight) { next = feet[0].still > feet[1].still ? 0 : 1; much = 1.01; }
      const other = feet[1 - next];
      // One foot stays on the floor, except when somebody is in a hurry
      if (much > 1 && !flight && !feet[next].to && (!other.to || much === 10 || much > 2.5 && done(other, i) > .6)) {
        const f = feet[next], far = Math.hypot(f.now[0] - f.spotX[i], f.now[1] - f.spotZ[i]), lasts = stride?.lasts ?? Math.round(RATE * step(far).lasts * (.9 + chance(i) * .25)), to = this.#spot(i + lasts + Math.round(stride?.ahead ?? 0), f, ++f.number, Boolean(stride));
        if (pace) {
          // No further from the body than legs go
          const k = Math.min(this.count - 1, i + lasts), x = to[0] - this.x[k], z = to[1] - this.z[k], reach = Math.min(1, .34 * this.tall / Math.hypot(x, z));
          to[0] = this.x[k] + x * reach; to[1] = this.z[k] + z * reach;
        }
        if (stride) this.#apart(to, other.to ?? other.now, f, i);
        Object.assign(f, { stride, from: f.now, to: [to[0], to[1], f.now[2] + near(to[2] - f.now[2])], since: i, lasts, still: 0 });
        other.still++;
        rest = 0; wait = .3 + chance(i + .5) * .8;
      }
      for (const f of feet) {
        // Off the heel first, then the toes, and down on the heel again
        const p = f.to ? done(f, i) : 0, s = ease((p - .08) / .86), high = f.to ? step(Math.hypot(f.to[0] - f.from[0], f.to[1] - f.from[1])) : null;
        [f.x[i], f.z[i], f.yaw[i]] = f.to ? f.from.map((v, k) => v + (f.to[k] - v) * s) : f.now;
        f.up[i] = high ? Math.max(1e-6, Math.sin(clamp((p - .06) / .88, 0, 1) * Math.PI) ** 1.3 * Math.max(high.up, f.stride?.up ?? 0)) : 0;
        if (flight) {
          // In the air: as high as the body is, with the legs drawn up a little and the toes down
          const t = (i - flight.from) / (flight.to - flight.from), up = flight.rise[i - flight.from];
          [f.x[i], f.z[i], f.yaw[i]] = f.from.map((v, k) => v + (f.to[k] - v) * t);
          f.up[i] = Math.max(1e-6, up + Math.min(.12, up * .5) * Math.sin(t * Math.PI)); f.pitch[i] = .62 - .3 * Math.sin(t * Math.PI);
          continue;
        }
        const free = f.to ? 0 : this.#free(i, f);
        if (free > 0) {
          // Without weight on it, a foot comes up on its toes and turns on them to where the player goes
          const by = clamp(near(f.spotYaw[i] - f.now[2]), -1, 1) * (1 - Math.exp(-free * 5 / RATE)), old = f.now[2], { sole } = this;
          f.now = [f.now[0] + (Math.sin(old) - Math.sin(old + by)) * sole, f.now[1] + (Math.cos(old) - Math.cos(old + by)) * sole, old + by];
        }
        f.pitch[i] = free > 0 ? free * .42 : high ? (ease(p / .39) - ease((p - .39) / .4)) * high.heel - Math.sin(clamp((p - .7) / .3, 0, 1) * Math.PI) * high.toes : 0;
      }
    }
    for (const f of feet) f.pitch = soft(f.pitch, .035 * RATE);
    // While one foot is up, the hips are more above the other
    const [x, z] = this.sway.map(l => soft(l, .13 * RATE));
    this.x = this.x.map((v, i) => v + x[i]); this.z = this.z.map((v, i) => v + z[i]);
  }

  /** The steps for a row of moments at which a foot comes down: when each lifts → which one, how long and how far ahead of the body. */
  #marks(row) {
    // Somebody who starts or stops walking takes a step more than the head shows
    const ends = [row[0] - (row[1] - row[0]), row.at(-1) + row.at(-1) - row.at(-2)], clear = i => i > -20 && i < this.count && !(this.jumps ?? []).some(j => i > j.from - 12 && i < j.to + 12) && !this.beats.some(b => b !== row && b[0] <= i && b.at(-1) >= i);
    row = [...clear(ends[0]) ? [Math.max(0, ends[0])] : [], ...row, ...clear(ends[1]) ? [ends[1]] : []];
    // The body goes over to the foot that has come down. Now and then somebody takes two steps with the same one
    const { count } = this, over = i => { const a = Math.max(0, i - 6), b = Math.min(count - 1, i + 6), c = Math.cos(this.yaw[i]), s = Math.sin(this.yaw[i]), far = k => { const w = Math.round(.3 * RATE), n = Math.max(0, k - w), m = Math.min(count - 1, k + w); return (this.head[0][n] + this.head[0][m]) / 2 * c - (this.head[2][n] + this.head[2][m]) / 2 * s; }, at = k => this.head[0][k] * c - this.head[2][k] * s - far(k); return clamp((at(b) - at(a)) / .03, -1, 1); };
    let costs = [0, 0]; const came = [];
    for (const i of row) { const o = over(i), next = [0, 1].map(f => { const own = f ? -o : o, same = costs[f] + 2.5, other = costs[1 - f]; return [Math.min(same, other) + own, same < other ? f : 1 - f]; }); costs = next.map(n => n[0]); came.push(next.map(n => n[1])); }
    const feet = []; for (let k = row.length - 1, f = costs[0] < costs[1] ? 0 : 1; k >= 0; f = came[k][f], k--) feet[k] = f;
    return row.slice(1).flatMap((to, k) => {
      const from = row[k], each = to - from, fast = clamp((this.pace[to] - 1.8) / 1, 0, 1), land = to - Math.round(5 * fast), walks = clamp(this.pace[to] / .5, 0, 1), start = Math.max(0, from + 1 - Math.round(each * .85 * fast));
      return [[start, { foot: feet[k + 1], lasts: Math.max(8, land - start), ahead: each * (.44 - .28 * fast), up: walks < 1 ? clamp(.03 + .14 * each / RATE, .05, .13) * (1 - walks) : 0 }]];
    });
  }

  /** Whether the steps of the next moments are known. */
  #marked(strides, i, long) { for (let k = i; k < i + long; k++) if (strides.has(k)) return true; return false; }

  /** Feet don't cross: who goes to the side puts one foot next to the other. */
  #apart(to, other, f, i) {
    const c = Math.cos(this.yaw[i]), s = Math.sin(this.yaw[i]), across = ((to[0] - other[0]) * c - (to[1] - other[1]) * s) * f.side, missing = this.narrow * 1.3 - across;
    if (missing > 0) { to[0] += missing * f.side * c; to[1] -= missing * f.side * s; }
  }

  /** How little of the weight a standing foot carries: 0 for its half or more, up to 1. */
  #free(i, f) {
    const other = this.feet[f.side < 0 ? 1 : 0].now, x = other[0] - f.now[0], z = other[1] - f.now[1], share = ((this.x[i] - f.now[0]) * x + (this.z[i] - f.now[1]) * z) / Math.max(.01, x * x + z * z);
    return ease((share - .5) / .35);
  }

  at(time) {
    const i = clamp(time * RATE, 0, this.count - 1.001), a = Math.floor(i), t = i - a, mix = list => list[a] + (list[a + 1] - list[a]) * t, turn = this.turn.map(mix), l = Math.hypot(...turn) || 1;
    return { head: { position: this.head.map(mix), rotation: turn.map(v => v / l) }, x: mix(this.x), z: mix(this.z), yaw: mix(this.yaw), bend: mix(this.bend), hips: mix(this.hips), chest: mix(this.chest), hipsTilt: this.hipsTilt.map(mix), chestTilt: this.chestTilt.map(mix),
      feet: this.feet.map(f => ({ x: mix(f.x), z: mix(f.z), yaw: mix(f.yaw), up: mix(f.up), pitch: mix(f.pitch) })) };
  }
}

/** Without the shaking of its recording, but with everything a head really does: what takes a third of a second or longer stays as it is. */
function calmed(list) { const once = soft(list, .025 * RATE), rest = soft(list.map((v, i) => v - once[i]), .025 * RATE); return once.map((v, i) => v + rest[i]); }

/** Without the small movements, looking as far ahead as back. */
function soft(list, wide) {
  // Long averages don't need every moment
  const each = Math.max(1, Math.floor(wide / 12)), reach = Math.ceil(wide * 2.5 / each), weights = Array.from({ length: reach * 2 + 1 }, (_, i) => Math.exp(-(((i - reach) * each / wide) ** 2) / 2)), all = weights.reduce((a, b) => a + b), last = list.length - 1, made = new Float64Array(list.length);
  for (let i = 0; i <= last; i++) { let sum = 0; for (let k = -reach; k <= reach; k++) { const at = i + k * each; sum += list[at < 0 ? 0 : at > last ? last : at] * weights[k + reach]; } made[i] = sum / all; }
  return made;
}

// How far hair and skirts are behind, in seconds
const LATE = .12;
// How much longer a limb gets before it's quite straight. Without it, knees and elbows snap into place at the end
const SOFT = .94, stretched = share => share > SOFT ? share / (SOFT + (.993 - SOFT) * Math.tanh((share - SOFT) / (.993 - SOFT))) : 1;

const SIDES = [['left', -1, 0], ['right', 1, 1]];
// Where a wrist is on a saber's handle, and how far the hand is tilted on it
const GRIP = .07, TILT = .6;
// How far a saber leans forward in a fist it goes through
const LEAN = .35;
// From the shoulder to the wrist, as a share of how high the eyes are
const ARM = .345;
// How far of a straight arm a player's hands go, at most, nearly all of the time
const REACH = .96;

/**
 * nodes: [{ parent, position, rotation, scale }], parents first. bones: a human's bones by name → number of a node. fingers: { left, right } with three each, from thumb to little finger.
 * tracked: nodes that go where the head, a hand or the body is. targets: how a hand or the head is held, as nodes below those. eyes: from the head's bone, without tracked ones.
 */
export class Body {
  constructor({ nodes, bones = {}, fingers = {}, tracked = {}, targets = {}, eyes = [0, .06, .08], used, around, pelvis, meshes = [], knuckles = {} }) {
    this.nodes = nodes;
    this.bones = bones;
    this.tracked = tracked;
    this.p = nodes.map(n => n.position);
    this.r = nodes.map(n => n.rotation);
    this.k = nodes.map(n => n.scale);
    this.rest = nodes.map((_, i) => this.#world(i));
    this.matrices = nodes.map(() => new Float32Array(16));
    const need = ['hips', 'spine', 'head', ...SIDES.flatMap(([side]) => ['UpperArm', 'LowerArm', 'Hand', 'UpperLeg', 'LowerLeg', 'Foot'].map(b => side + b))];
    /** Whether there is a whole body to move. */
    this.human = need.every(b => bones[b] >= 0);
    this.scale = 1;
    if (!this.human) return;
    const { rest } = this, held = (target, device) => ({ position: rotate(back(rest[device].r), less(rest[target].p, rest[device].p)), rotation: spin(back(rest[device].r), rest[target].r) });
    this.eyes = tracked.head >= 0 ? rest[tracked.head].p[1] : rest[bones.head].p[1] + eyes[1];
    this.grips = { head: targets.head >= 0 && tracked.head >= 0 ? held(targets.head, tracked.head) : tracked.head >= 0 ? held(bones.head, tracked.head) : { position: eyes.map(v => -v), rotation: rest[bones.head].r } };
    for (const [side, sign] of SIDES) this.#fist(fingers[side], sign);
    /** Where the middle of the handle is on a saber. */
    this.middles = {};
    for (const [side, sign] of SIDES) {
      const fist = this.#hollow(side, sign, meshes, knuckles[side]);
      if (fist) {
        const { along, across, hollow } = fist, turn = spin(facing([0, -Math.cos(LEAN), Math.sin(LEAN)], [0, Math.sin(LEAN), Math.cos(LEAN)]), back(facing(along, across)));
        this.middles[side] = [0, 0, -.02];
        this.grips[side] = { position: less(this.middles[side], rotate(turn, hollow)), rotation: spin(turn, rest[bones[side + 'Hand']].r) };
        continue;
      }
      if (targets[side] >= 0 && tracked[side] >= 0) { this.grips[side] = held(targets[side], tracked[side]); continue; }
      // A fist around the handle: the thumb's side towards the blade, the palm inwards
      const along = unit(less(rest[bones[side + 'Hand']].p, rest[bones[side + 'LowerArm']].p)), point = [0, -Math.cos(TILT), Math.sin(TILT)], thumb = [0, Math.sin(TILT), Math.cos(TILT)];
      const turn = spin(facing(point, thumb), back(facing(along, [0, 0, 1])));
      this.grips[side] = { position: add([sign * .015, 0, 0], point, -GRIP), rotation: spin(turn, rest[bones[side + 'Hand']].r) };
    }
    this.back = ['spine', 'chest', 'upperChest', 'neck'].map(b => bones[b]).filter(i => i >= 0);
    this.tall = size(less(rest[bones.head].p, rest[bones.hips].p));
    const between = (a, b) => size(less(rest[bones[a]].p, rest[bones[b]].p));
    this.lengths = Object.fromEntries(SIDES.map(([side]) => [side, { arm: [between(side + 'UpperArm', side + 'LowerArm'), between(side + 'LowerArm', side + 'Hand')], leg: [between(side + 'UpperLeg', side + 'LowerLeg'), between(side + 'LowerLeg', side + 'Foot')] }]));
    // Many models have arms too short for a player of their height. Those get longer once, not again and again while they reach
    for (const [side] of SIDES) {
      const own = this.lengths[side].arm, by = clamp(ARM * this.eyes / (own[0] + own[1]), 1, 1.4), below = new Set([bones[side + 'LowerArm'], bones[side + 'Hand']]);
      nodes.forEach((n, i) => { if (below.has(i) || (n.parent === bones[side + 'UpperArm'] || n.parent === bones[side + 'LowerArm']) && /twist|roll/i.test(n.name ?? '')) this.p[i] = this.p[i].map(v => v * by); });
      this.lengths[side].arm = own.map(v => v * by);
    }
    this.armBase = Object.fromEntries(SIDES.map(([side]) => [side, this.lengths[side].arm.slice()]));
    this.armParts = Object.fromEntries(SIDES.map(([side]) => [side, nodes.flatMap((n, i) => i === bones[side + 'LowerArm'] || i === bones[side + 'Hand'] || (n.parent === bones[side + 'UpperArm'] || n.parent === bones[side + 'LowerArm']) && /twist|roll/i.test(n.name ?? '') ? [[i, this.p[i]]] : [])]));
    /** From the middle to a foot. */
    this.wide = clamp(Math.abs(rest[bones.rightFoot].p[0] - rest[bones.leftFoot].p[0]) / 2 * 1.3, .095 * this.eyes, .13 * this.eyes);
    /** From the ankle to where the toes begin. */
    this.sole = this.eyes * .07;
    this.restP = this.p.slice(); this.restR = this.r.slice();
    this.twists = Object.fromEntries(SIDES.map(([side]) => [side, nodes.flatMap((n, i) => n.parent === bones[side + 'LowerArm'] && i !== bones[side + 'Hand'] && /twist|roll/i.test(n.name ?? '') ? [i] : [])]));
    this.loose = this.#hanging();
    /** What moves by itself, for models whose meshes were looked at (rig.js). */
    this.cloth = used ? new Cloth({ nodes, rest, bones, own: this.#own(), used, around, pelvis, eyes: this.eyes }) : null;
    if (!this.cloth?.points.length) this.cloth = null;
    this.moves = true;
    this.advanced = false;
  }

  /** The bones of a human and all above them. */
  #own() {
    const own = new Set();
    for (let i of [...Object.values(this.bones), ...Object.values(this.tracked)]) for (; i >= 0 && !own.has(i); i = this.nodes[i].parent) own.add(i);
    return own;
  }

  /** Hair, skirts and capes: rows of three or more bones on the back or the head that aren't a part of a human. */
  #hanging() {
    const { nodes, bones } = this, own = this.#own(), below = nodes.map(() => []), found = [];
    nodes.forEach((n, i) => { if (n.parent >= 0) below[n.parent].push(i); });
    const long = i => 1 + Math.max(0, ...below[i].map(long)), take = (i, on, soft, depth) => { found.push({ i, on, much: soft * (1 - .75 ** (depth + 1)) }); for (const k of below[i]) take(k, on, soft, depth + 1); };
    for (const name of ['hips', 'spine', 'chest', 'upperChest', 'neck', 'head']) if (bones[name] >= 0) for (const i of below[bones[name]])
      if (!own.has(i) && !nodes[i].added && !/eye|brow|tooth|teeth|tongue|jaw|mouth|lip|cheek|finger|breast|bust/i.test(nodes[i].name ?? '') && long(i) > 2) take(i, bones[name], name === 'head' ? .6 : .85, 0);
    return found;
  }

  /** Lets those hang down, a moment behind the body. was: where the body's bones were LATE before. */
  #hang(was, yaw) {
    const { rest } = this, ways = new Map(), made = new Map();
    for (const { i, on, much } of this.loose) {
      if (!ways.has(on)) {
        const now = this.#world(on), speed = less(now.p, was.get(on).p).map(v => v / LATE), fast = Math.hypot(speed[0], speed[2]), swing = .35 * Math.tanh(fast * .6) / (fast || 1), as = spin(now.r, back(rest[on].r));
        const down = spin(between([0, -1, 0], [-speed[0] * swing, -1, -speed[2] * swing]), slerp(turned(yaw), spin(was.get(on).r, back(rest[on].r)), .25));
        ways.set(on, [as, down]);
      }
      const { parent } = this.nodes[i], turn = spin(slerp(...ways.get(on), much), rest[i].r);
      this.r[i] = spin(back(made.get(parent) ?? this.#world(parent).r), turn);
      made.set(i, turn);
    }
  }

  /** How the body moves in a whole replay, and how big it has to be for its player. */
  walk(poseAt, end) {
    this.poseAt = poseAt;
    if (this.cloth) this.cloth.time = null;
    if (!this.human) { this.motion = new Motion(poseAt, end, undefined, undefined, false, this.plus); return; }
    const heights = Array.from({ length: Math.max(2, Math.ceil(end * 10)) }, (_, i) => poseAt(i / 10).head.position[1]).sort((a, b) => a - b), tall = heights[Math.floor(heights.length * .75)];
    // A little bigger than the player, as nobody plays with straight knees
    this.scale = this.eyes > .05 ? clamp(tall / this.eyes * 1.018, .05, 20) : 1;
    this.motion = new Motion(poseAt, end, clamp(this.wide * this.scale * .55, .04, .2), this.sole * this.scale, this.advanced, this.plus);
    this.arms = this.#plan(poseAt, end);
  }

  /**
   * Where the elbows go over the whole time, and how the hands hold the sabers. A wrist only turns and bends as far as a person's: first the elbow gives way,
   * then the handle turns in the hand. The saber itself always stays where it was. Worked out ahead, so that nothing jumps.
   */
  #plan(poseAt, end) {
    const { bones, rest, scale, motion } = this, rate = 30, count = Math.max(2, Math.ceil(end * rate) + 1), above = bones.neck >= 0 ? bones.neck : bones.head;
    const moments = Array.from({ length: count }, (_, i) => { const pose = poseAt(i / rate), m = motion.at(i / rate); return { pose, m, neck: add(m.head.position, rotate(spin(m.head.rotation, this.grips.head.rotation), rotate(back(rest[bones.head].r), less(rest[above].p, rest[bones.head].p))), scale), chest: tilted(m.chest, m.chestTilt) }; });
    // Where the shoulders really are from there, on average
    const own = SIDES.map(() => [0, 0, 0]), some = Array.from({ length: 24 }, (_, i) => moments[Math.floor((i + .5) / 24 * count)]);
    for (const { m, neck, chest } of some) {
      this.p = this.restP.slice(); this.r = this.restR.slice();
      this.#torso({ head: { position: m.head.position.map(v => v / scale), rotation: m.head.rotation } }, m);
      SIDES.forEach(([side], k) => { own[k] = add(own[k], rotate(back(chest), less(this.#world(bones[side + 'UpperArm']).p.map(v => v * scale), neck)), 1 / some.length); });
    }
    // The player's own arms: as long as the reach in this replay needs, so that elbows bend as a player's do and arms don't stretch
    SIDES.forEach(([side], k) => {
      const base = this.armBase[side], whole = (base[0] + base[1]) * scale, need = [];
      for (let i = 0; i < count; i += 3) { const { pose, neck, chest } = moments[i], d = pose[side]; need.push(size(less(add(d.position, rotate(d.rotation, this.grips[side].position), scale), add(neck, rotate(chest, own[k])))) / whole); }
      need.sort((a, b) => a - b);
      this.#armsBy(side, clamp(need[Math.floor(need.length * .97)] / REACH, 1, 1.22));
    });
    return SIDES.map(([side, sign], k) => {
      const grip = this.grips[side], [upper, lower] = this.lengths[side].arm.map(v => v * scale), out = own[k], axis = unit(this.after(side + 'LowerArm')), names = [side + 'UpperArm', side + 'LowerArm'], restHand = back(rest[bones[side + 'Hand']].r);
      const thumb = unit(add([0, 0, 1], axis, -axis[2])), palm = cross(thumb, axis).map(v => v * (cross(thumb, axis)[1] > 0 ? -1 : 1)), lists = n => Array.from({ length: n }, () => new Float64Array(count));
      const ways = lists(3), holds = lists(4), from = [], hands = [];
      moments.forEach(({ pose, neck, chest, m }, i) => {
        const d = pose[side]; from[i] = add(neck, rotate(chest, out)); hands[i] = add(d.position, rotate(d.rotation, grip.position), scale);
        // Only what is across the arm counts. When there's little of it, the moments around decide
        const far = less(hands[i], from[i]), way = this.#elbow(sign, turned(m.chest), far, upper + lower), dir = unit(far);
        add(way, dir, -dot(way, dir)).forEach((v, k) => { ways[k][i] = v; });
      });
      const calm = ways.map(l => soft(l, .08 * rate));
      // How a wrist would be turned (around the arm), bent towards the palm and towards the thumb
      const wrist = (i, way, roll) => {
        const d = moments[i].pose[side], turn = this.#reach(names, [upper, lower], from[i], hands[i], way, [0, 0, -1])[1], q = spin(back(turn), spin(spin(spin(d.rotation, around([0, 0, 1], roll)), grip.rotation), restHand)), twist = near(2 * Math.atan2(dot(q, axis), q[3]));
        const b = rotate(back(around(axis, twist)), rotate(q, axis)), bend = Math.acos(clamp(dot(b, axis), -1, 1)), l = Math.hypot(dot(b, palm), dot(b, thumb)) || 1;
        return { turn, twist, flex: bend * dot(b, palm) / l, side: bend * dot(b, thumb) / l };
      };
      const over = (v, from, most) => Math.max(0, v - from) / (most - from), pain = w => over(Math.abs(w.twist), .8, 1.5) ** 2 + over(Math.hypot(w.flex / 1.2, w.side / .65), .6, 1) ** 2;
      const best = (options, cost) => { let sum = 0, all = 0; for (const o of options) { const much = Math.exp(-2.5 * cost(o)); sum += o * much; all += much; } return sum / (all || 1); };
      const swing = new Float64Array(count), roll = new Float64Array(count), turnedBy = (i, angle) => rotate(around(unit(less(hands[i], from[i])), angle), calm.map(l => l[i]));
      for (let i = 0; i < count; i++) swing[i] = best([-.9, -.6, -.3, 0, .3, .6, .9], a => pain(wrist(i, turnedBy(i, a), 0)) + (a / .45) ** 2);
      const swung = soft(swing, .07 * rate);
      for (let i = 0; i < count; i++) { const way = turnedBy(i, swung[i]); way.forEach((v, k) => { ways[k][i] = v; }); roll[i] = best([-.8, -.4, 0, .4, .8], a => pain(wrist(i, way, a)) + (a / .8) ** 2 * .3); }
      const rolled = soft(roll, .05 * rate), all = Array.from({ length: count }, (_, i) => wrist(i, ways.map(l => l[i]), rolled[i]));
      // A turn of 190 degrees is one of -170 as well. The one that goes on from before and strains less
      let costs = [0, 0, 0]; const came = [];
      all.forEach((w, i) => {
        const now = [-1, 0, 1].map(k => w.twist + k * 2 * Math.PI), before = i ? [-1, 0, 1].map(k => all[i - 1].twist + k * 2 * Math.PI) : null;
        const next = now.map(v => { const strain = Math.max(0, Math.abs(v) - 1.4) ** 2; if (!before) return [strain, 0]; let least = Infinity, which = 0; before.forEach((b, k) => { const c = costs[k] + (v - b) ** 2 * 3; if (c < least) { least = c; which = k; } }); return [least + strain, which]; });
        costs = next.map(n => n[0]); came.push(next.map(n => n[1]));
      });
      for (let i = count - 1, k = costs.indexOf(Math.min(...costs)); i >= 0; k = came[i][k], i--) all[i].twist += (k - 1) * 2 * Math.PI;
      // A saber that keeps turning has to be let go of and taken again: that takes a moment
      const twists = soft(Float64Array.from(all, w => eased(w.twist, 1.1, 1.55)), .025 * rate);
      all.forEach((w, i) => {
        const twist = twists[i], much = Math.hypot(w.flex / 1.2, w.side / .65), less = much > 0 ? eased(much, .7, 1) / much : 1, bend = Math.hypot(w.flex, w.side), to = bend > 1e-6 ? unit(add(palm.map(v => v * w.flex), thumb, w.side)) : palm;
        const held = spin(spin(w.turn, spin(around(axis, twist), around(unit(cross(axis, to)), bend * less))), back(restHand)), hold = spin(back(moments[i].pose[side].rotation), held), same = i && holds.reduce((sum, l, k) => sum + l[i - 1] * hold[k], 0) < 0 ? -1 : 1;
        hold.forEach((v, k) => { holds[k][i] = v * same; });
      });
      if (this.advanced) this.#loosely(ways, hands, from, upper, rate);
      return { rate, count, twist: twists, ways: ways.map(l => soft(l, .045 * rate)), holds: holds.map(l => soft(l, .035 * rate)) };
    });
  }

  /** An elbow has weight: it falls behind when the arm is thrown, and swings on when it stops. */
  #loosely(ways, hands, from, upper, rate) {
    const count = hands.length, middle = [0, 1, 2].map(k => soft(Float64Array.from({ length: count }, (_, i) => (hands[i][k] + from[i][k]) / 2), .06 * rate)), h = 1 / rate / 4, hard = 15, much = .12 / upper;
    let at = ways.map(l => l[0]), speed = [0, 0, 0];
    for (let i = 0; i < count; i++) {
      const a = Math.max(0, i - 1), b = Math.min(count - 1, i + 1), long = Math.hypot(...ways.map(l => l[i])) || 1;
      for (let s = 0; s < 4; s++) for (let k = 0; k < 3; k++) {
        const thrown = clamp((middle[k][b] - 2 * middle[k][i] + middle[k][a]) * rate * rate, -40, 40);
        speed[k] += ((ways[k][i] / long - at[k]) * hard * hard - thrown * much - 1.1 * hard * speed[k]) * h; at[k] += speed[k] * h;
      }
      const dir = unit(less(hands[i], from[i])), way = add(at, dir, -dot(at, dir)), l = size(way);
      if (l > .2) way.forEach((v, k) => { ways[k][i] = v / l * long; });
    }
  }

  /** Where an elbow points, when the hand is that far from the shoulder. */
  #elbow(sign, way, far, long) {
    const [x, y, z] = rotate(back(way), far).map((v, k) => v / long * (k ? 1 : sign)), all = [1, x, y, z, x * x, y * y, z * z, x * y, x * z, y * z], [out, up, ahead] = ELBOW.map(row => row.reduce((sum, v, k) => sum + v * all[k], 0));
    return rotate(way, [sign * out, up, ahead]);
  }

  #world(i) {
    const { parent } = this.nodes[i];
    if (!(parent >= 0)) return { p: this.p[i], r: this.r[i], k: this.k[i] };
    const w = this.#world(parent);
    return { p: add(w.p, rotate(w.r, this.p[i].map((v, a) => v * w.k[a]))), r: spin(w.r, this.r[i]), k: this.k[i].map((v, a) => v * w.k[a]) };
  }

  #turn(i, rotation) { const { parent } = this.nodes[i]; this.r[i] = parent >= 0 ? spin(back(this.#world(parent).r), rotation) : rotation; }
  #move(i, position) { const { parent } = this.nodes[i]; if (!(parent >= 0)) { this.p[i] = position; return; } const w = this.#world(parent); this.p[i] = rotate(back(w.r), less(position, w.p)).map((v, a) => v / (w.k[a] || 1)); }

  /**
   * The hollow of a closed hand, where a handle goes: the widest round space between the palm and the fingers, looked at from the side of the thumb.
   * Measured on the mesh, because hands are often closed in there while their bones are straight. From the wrist, with where the hand and its thumb's side point.
   */
  #hollow(side, sign, meshes, knuckles) {
    const { rest, bones, nodes } = this, hand = bones[side + 'Hand'], wrist = rest[hand].p, inside = new Map([[hand, hand]]), first = nodes.map((_, i) => i).filter(i => nodes[i].parent === hand);
    nodes.forEach((n, i) => { if (inside.has(n.parent)) inside.set(i, n.parent === hand ? i : inside.get(n.parent)); });
    const named = (given, name) => given >= 0 ? given : first.find(i => name.test(nodes[i].name ?? '')), index = named(knuckles?.[0], /index/i), little = named(knuckles?.[1], /little|pinky/i);
    if (!(index >= 0 && little >= 0)) return null;
    const across = unit(less(rest[index].p, rest[little].p)), middle = less(add(rest[index].p, rest[little].p).map(v => v / 2), wrist), along = unit(add(middle, across, -dot(middle, across))), palm = cross(along, across).map(v => v * sign);
    const thumb = new Set([...inside].filter(([i, top]) => /thumb/i.test(nodes[i].name ?? '') || /thumb/i.test(nodes[top].name ?? '')).map(([i]) => i)), now = new Map(), points = [];
    for (const { points: all, skin, indices } of meshes) {
      if (!skin) continue;
      const own = Array.from(skin.bones, (b, k) => { if (!inside.has(b) || !skin.binds[k]) return null; if (!now.has(b)) { const w = this.#world(b); now.set(b, place(w.p, w.r, w.k)); } return times(now.get(b), skin.binds[k]); });
      const placed = new Map();
      for (let v = 0; v < all.length / 3; v++) {
        const sum = [0, 0, 0]; let much = 0, thumbs = 0;
        for (let k = v * 4; k < v * 4 + 4; k++) {
          const m = own[skin.joints[k]], w = skin.weights[k];
          if (!m || !(w > 0)) continue;
          for (let r = 0; r < 3; r++) sum[r] += w * (m[r] * all[v * 3] + m[r + 4] * all[v * 3 + 1] + m[r + 8] * all[v * 3 + 2] + m[r + 12]);
          much += w; if (thumb.has(skin.bones[skin.joints[k]])) thumbs += w;
        }
        if (much > .6 && thumbs < .3) { const p = less(sum.map(x => x / much), wrist); const q = [dot(p, along), dot(p, palm), dot(p, across)]; points.push(q); placed.set(v, q); }
      }
      // Simple models have few corners, so the middles of the edges count too
      for (let i = 0; indices && i < indices.length; i++) { const a = placed.get(indices[i]), b = placed.get(indices[i % 3 === 2 ? i - 2 : i + 1]); if (a && b) points.push(a.map((v, k) => (v + b[k]) / 2)); }
    }
    if (points.length < 60) return null;
    const range = k => { const l = points.map(p => p[k]).sort((a, b) => a - b); return [l[Math.floor(l.length * .01)], l[Math.floor(l.length * .99)]]; }, [a0, a1] = range(0), [p0, p1] = range(1), [c0, c1] = range(2);
    // Closed in on most sides, or it would find the open air next to the wrist. How large a hand is comes from its length
    let best = null;
    const reach = ((a1 - a0) * .45) ** 2, sides = 16;
    for (let i = 0; i <= 30; i++) for (let j = 0; j <= 20; j++) {
      const a = a0 + (a1 - a0) * (.3 + .65 * i / 30), p = p0 + (p1 - p0) * (.15 + .75 * j / 20), around = new Uint8Array(sides);
      let near = Infinity;
      for (const q of points) { const x = q[0] - a, y = q[1] - p, d = x * x + y * y; if (d < near) near = d; if (d < reach) around[Math.floor((Math.atan2(y, x) / Math.PI + 1) * sides / 2) % sides] = 1; }
      let gap = 0, open = 0; for (let k = 0; k < sides * 2; k++) { open = around[k % sides] ? 0 : open + 1; gap = Math.max(gap, open); }
      if (gap <= 4 && (!best || near > best[0])) best = [near, a, p];
    }
    if (!best) return null;
    return { along, across, hollow: add(add(along.map(v => v * best[1]), palm, best[2]), across, (c0 + c1) / 2) };
  }

  /** Closes a hand that is open. */
  #fist(list, sign) {
    if (!list) return;
    const { rest } = this, at = i => list[i] >= 0 ? rest[list[i]] : null, index = at(3), little = at(12) ?? at(9);
    if (!index || !little || !at(4)) return;
    const along = unit(less(at(4).p, index.p));
    let palm = unit(cross(less(little.p, index.p), along));
    if (sign < 0) palm = palm.map(v => -v);
    for (let finger = 0; finger < 5; finger++) {
      const [a, b, c] = [0, 1, 2].map(k => at(finger * 3 + k));
      if (!a || !b) continue;
      const first = unit(less(b.p, a.p)), last = c ? unit(less(c.p, b.p)) : first;
      // It holds something already
      if (dot(first, last) < .8) continue;
      if (!finger) {
        // The thumb goes across, over the other fingers
        const side = unit(cross(along, palm)), towards = [[.85, .4, .15], [.95, .3, -.05], [.95, .1, -.25]], own = dot(side, first) < 0 ? -1 : 1;
        towards.forEach(([a, p, s], k) => { const i = list[k]; if (i >= 0) this.#turn(i, spin(between(k ? last : first, add(add(along.map(v => v * a), palm, p), side, s * own)), rest[i].r)); });
        continue;
      }
      const axis = unit(cross(first, palm));
      for (let k = 0, all = 0; k < 3; k++) {
        const i = list[finger * 3 + k];
        if (!(i >= 0)) continue;
        all += [.8, 1.35, 1][k];
        this.#turn(i, spin(around(axis, all), rest[i].r));
      }
    }
  }

  /** Two bones in a row whose end has to be somewhere. Where the joint between goes to is said by `way`. Returns the turns of both. */
  #reach([first, second], [a, b], from, to, way, restWay) {
    const { rest, bones } = this, i = bones[first], j = bones[second], d = less(to, from), far = clamp(size(d), Math.abs(a - b) + 1e-4, (a + b) * .9995), dir = unit(d);
    const side = unit(add(way, dir, -dot(way, dir))), c = clamp((a * a + far * far - b * b) / (2 * a * far), -1, 1), joint = add(add(from, dir, c * a), side, Math.sqrt(1 - c * c) * a);
    const end = add(from, dir, far), turn = (rested, now) => spin(facing(now, way), back(facing(rested, restWay)));
    return [turn(less(rest[j].p, rest[i].p), less(joint, from)), turn(this.after(second), less(end, joint))];
  }

  /** The direction of a second bone at rest. */
  after(name) { const end = name.replace('LowerArm', 'Hand').replace('LowerLeg', 'Foot'); return less(this.rest[this.bones[end]].p, this.rest[this.bones[name]].p); }

  /** pose: { head, left, right }. All nodes move, and their matrices are in the body's own size: `scale` is how much bigger it is shown. */
  pose(time, pose) {
    const { nodes, tracked, cloth } = this, flows = cloth && this.moves && this.human, world = i => this.#world(i), fall = 8.5 / this.scale;
    if (flows && (cloth.time === null || time < cloth.time || time - cloth.time > .3)) {
      // Somewhere else in the replay: what happened just before decides how everything hangs
      for (let from = Math.max(0, time - .9), t = from; t < time; t += 1 / 24) { this.#stand(t, this.poseAt(t)); if (t === from) cloth.start(world, t); else cloth.go(world, t, fall); }
    }
    const { devices, motion } = this.#stand(time, pose, !flows);
    if (flows) {
      if (cloth.time === null || time < cloth.time) cloth.start(world, time);
      else if (time > cloth.time) cloth.go(world, time, fall);
      const made = new Map();
      for (const [i, turn] of cloth.turns()) { const { parent } = nodes[i]; this.r[i] = spin(back(made.get(parent) ?? this.#world(parent).r), turn); made.set(i, turn); }
    }
    for (const name of ['head', 'left', 'right']) if (tracked[name] >= 0) { this.#turn(tracked[name], devices[name].rotation); this.#move(tracked[name], devices[name].position); }
    // What hangs below a head that has no body
    if (tracked.body >= 0 && !this.human) { this.#turn(tracked.body, turned(motion.chest)); this.#move(tracked.body, add(devices.head.position, rotate(devices.head.rotation, [0, -.1, 0]))); }
    for (let i = 0; i < nodes.length; i++) {
      const { parent } = nodes[i], own = place(this.p[i], this.r[i], this.k[i], this.matrices[i]);
      if (parent >= 0) times(this.matrices[parent], own.slice(), own);
    }
  }

  /** Arms longer than the model's by `by`, from the lengths it was made with. */
  #armsBy(side, by) {
    this.lengths[side].arm = this.armBase[side].map(v => v * by);
    for (const [i, p] of this.armParts[side]) this.restP[i] = this.p[i] = p.map(v => v * by);
  }

  /** The human part of the body at a time. hang: also what is loose, without physics. */
  #stand(time, pose, hang = false) {
    const { scale } = this, motion = this.motion.at(time), own = one => ({ position: one.position.map(v => v / scale), rotation: one.rotation }), devices = { head: own(motion.head), left: own(pose.left), right: own(pose.right) };
    if (this.human) {
      let was, before;
      if (hang && this.loose.length) {
        before = this.motion.at(Math.max(0, time - LATE));
        this.p = this.restP.slice(); this.r = this.restR.slice();
        this.#torso({ ...devices, head: own(before.head) }, before);
        was = new Map(this.loose.map(({ on }) => [on, this.#world(on)]));
      }
      this.p = this.restP.slice(); this.r = this.restR.slice();
      const way = this.#torso(devices, motion);
      SIDES.forEach(([side, sign, k]) => { this.#leg(side, motion.feet[k], rotate(way.hips, [0, 0, 1])); this.#arm(side, sign, this.#holding(devices, side, k, time)); });
      if (was) this.#hang(was, before.yaw);
    }
    return { devices, motion };
  }

  #held(devices, name) { const d = devices[name], g = this.grips[name]; return { p: add(d.position, rotate(d.rotation, g.position)), r: spin(d.rotation, g.rotation) }; }

  /** A hand on its saber's handle, and where its elbow goes. */
  #holding(devices, side, k, time) {
    const d = devices[side], g = this.grips[side], plan = this.arms[k], i = clamp(time * plan.rate, 0, plan.count - 1.001), a = Math.floor(i), t = i - a, mix = l => l[a] + (l[a + 1] - l[a]) * t, hold = plan.holds.map(mix), l = Math.hypot(...hold) || 1, r = hold.map(v => v / l);
    // It turns around the middle of the handle in the palm
    const along = rotate(g.rotation, rotate(back(this.rest[this.bones[side + 'Hand']].r), this.after(side + 'LowerArm'))), middle = this.middles[side] ?? [0, 0, g.position[2] + along[2] * GRIP], from = less(g.position, middle);
    const at = turn => add(d.position, add(rotate(d.rotation, middle), rotate(spin(turn, back(g.rotation)), from))), turn = spin(d.rotation, r);
    return { p: at(turn), r: turn, at, twist: mix(plan.twist), way: plan.ways.map(mix) };
  }

  #torso(devices, motion) {
    const { bones, rest, scale, tall } = this, head = this.#held(devices, 'head'), hips = bones.hips, leg = this.lengths.left.leg[0] + this.lengths.left.leg[1];
    // The hips, as far from the head as the back allows. Softly, so that nothing stops at once
    const lean = [head.p[0] - motion.x / scale, 0, head.p[2] - motion.z / scale], long = tall * motion.bend, most = long * .9, d = size(lean), kept = d > most * .7 ? most * (.7 + .3 * Math.tanh((d - most * .7) / (most * .3))) : d, share = d > 1e-6 ? kept / d : 1;
    const at = [head.p[0] - lean[0] * share, Math.max(head.p[1] - Math.sqrt(long ** 2 - kept ** 2), leg * .22), head.p[2] - lean[2] * share];
    const pelvis = tilted(motion.hips, motion.hipsTilt), chest = tilted(motion.chest, motion.chestTilt);
    this.#turn(hips, spin(pelvis, rest[hips].r));
    this.#move(hips, at);
    // The back goes from the hips over the chest to the head, a part of the way with every bone
    const top = spin(head.r, back(rest[bones.head].r)), spine = ['spine', 'chest', 'upperChest'].filter(b => bones[b] >= 0);
    spine.forEach((name, k) => this.#turn(bones[name], spin(slerp(pelvis, chest, (k + 1) / spine.length), rest[bones[name]].r)));
    if (bones.neck >= 0) this.#turn(bones.neck, spin(slerp(chest, top, .5), rest[bones.neck].r));
    for (let round = 0; round < 8; round++) for (let k = this.back.length - 1; k >= 0; k--) {
      const i = this.back[k], here = this.#world(i);
      this.#turn(i, spin(slerp(STILL, between(less(this.#world(bones.head).p, here.p), less(head.p, here.p)), k === this.back.length - 1 ? .3 : .5), here.r));
    }
    this.#move(hips, add(this.#world(hips).p, less(head.p, this.#world(bones.head).p)));
    this.#turn(bones.head, head.r);
    return { hips: turned(motion.hips), chest: turned(motion.chest) };
  }

  #leg(side, foot, ahead) {
    const { bones, rest, scale } = this, names = [side + 'UpperLeg', side + 'LowerLeg'], whole = this.lengths[side].leg, from = this.#world(bones[names[0]]).p, own = turned(foot.yaw), ankle = rest[bones[side + 'Foot']];
    // The foot turns over its toes when the heel comes up, and over the heel when the toes do
    let pitch = foot.pitch;
    const most = (whole[0] + whole[1]) * 1.004, over = () => { const up = Math.max(0, pitch); return add([foot.x / scale, ankle.p[1] + foot.up / scale + Math.sin(up) * this.sole, foot.z / scale], rotate(own, [0, 0, 1]), (1 - Math.cos(up)) * this.sole); };
    let to = over();
    // On tiptoe, or in the air, when the leg isn't long enough
    for (let k = 0; k < 6 && size(less(to, from)) > most && pitch < 1; k++) { pitch = Math.min(1, Math.max(0, pitch) + (size(less(to, from)) - most) / this.sole * 1.1 + .01); to = over(); }
    const far = size(less(to, from));
    if (far > most) to = add(from, less(to, from), most / far);
    const longer = stretched(Math.min(far, most) / (whole[0] + whole[1])), lengths = whole.map(v => v * longer);
    for (const name of [side + 'LowerLeg', side + 'Foot']) this.p[bones[name]] = this.restP[bones[name]].map(v => v * longer);
    const knee = unit(add(rotate(own, [0, 0, 1]), ahead)), turns = this.#reach(names, lengths, from, to, knee, [0, 0, 1]);
    names.forEach((name, i) => this.#turn(bones[name], spin(turns[i], rest[bones[name]].r)));
    this.#turn(bones[side + 'Foot'], spin(spin(turned(foot.yaw), around([1, 0, 0], clamp(pitch, -.3, 1))), ankle.r));
    // Toes stay on the floor while the heel comes up, and hang down in the air
    const toes = bones[side + 'Toes'];
    if (this.advanced && toes >= 0) this.#turn(toes, spin(spin(own, around([1, 0, 0], clamp(pitch, -.3, 1) * clamp((foot.up - .02) / .06, 0, .7))), rest[toes].r));
  }

  #arm(side, sign, hand) {
    const { bones, rest } = this, names = [side + 'UpperArm', side + 'LowerArm'], own = this.lengths[side].arm, shoulder = bones[side + 'Shoulder'];
    if (shoulder >= 0) {
      // A shoulder comes forward, up and out as far as a person's to where the hand reaches, at most a third of a right angle
      const here = this.#world(shoulder), joint = this.#world(bones[names[0]]).p, reach = own[0] + own[1], need = .7 * ease((size(less(hand.p, joint)) / reach - .45) / .6) + .3 * ease((hand.p[1] - joint[1]) / reach);
      const all = between(less(joint, here.p), less(hand.p, here.p)), angle = 2 * Math.acos(clamp(all[3], -1, 1)), much = angle > 1e-6 ? Math.min(need * .6, .52 / angle) : 0;
      this.#turn(shoulder, spin(slerp(STILL, all, much), here.r));
    }
    const from = this.#world(bones[names[0]]).p, about = rest[bones[side + 'Hand']].r;
    let longer, turns, after, turn;
    for (let round = 0; ; round++) {
      longer = stretched(size(less(hand.p, from)) / (own[0] + own[1]));
      turns = this.#reach(names, own.map(v => v * longer), from, hand.p, hand.way, [0, 0, -1]);
      after = unit(rotate(turns[1], this.after(names[1])));
      const q = spin(spin(hand.r, back(about)), back(turns[1]));
      turn = hand.twist + near(2 * Math.atan2(dot(q, after), q[3]) - hand.twist);
      const most = eased(turn, 1.3, 1.6);
      if (round > 1 || Math.abs(turn - most) < .002) break;
      // Further than planned: the handle turns a little more in the hand
      hand.r = spin(around(after, most - turn), hand.r); hand.p = hand.at(hand.r);
    }
    // The hand is always at the saber, so arms that are too short grow
    for (const name of [side + 'LowerArm', side + 'Hand']) this.p[bones[name]] = this.restP[bones[name]].map(v => v * longer);
    // A wrist can't turn on its own: the lower arm turns with it
    turns[1] = spin(around(after, turn * (this.twists[side].length ? .4 : .55)), turns[1]);
    names.forEach((name, i) => this.#turn(bones[name], spin(turns[i], rest[bones[name]].r)));
    // Some models have a bone of its own for it, near the hand
    for (const i of this.twists[side]) this.#turn(i, spin(spin(around(after, turn * .35), turns[1]), rest[i].r));
    this.#turn(bones[side + 'Hand'], hand.r);
    this.#move(bones[side + 'Hand'], hand.p);
  }
}
