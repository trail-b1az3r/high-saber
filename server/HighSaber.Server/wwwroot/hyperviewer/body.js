// How a whole body moves when all that is known is where its head and hands are: a back that bends, arms that reach for the sabers,
// and legs that are only an estimate. Feet stand still until the player has moved away from them, then they take a step.

import { facing, place, rotate, spin, times } from './math.js';
import { slerp } from './values.js';

const STILL = [0, 0, 0, 1], add = (a, b, k = 1) => [a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k], less = (a, b) => add(a, b, -1), size = v => Math.hypot(v[0], v[1], v[2]);
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], unit = v => { const l = size(v) || 1; return [v[0] / l, v[1] / l, v[2] / l]; }, back = ([x, y, z, w]) => [-x, -y, -z, w];
const clamp = (v, low, high) => Math.min(high, Math.max(low, v)), around = (axis, angle) => { const s = Math.sin(angle / 2); return [axis[0] * s, axis[1] * s, axis[2] * s, Math.cos(angle / 2)]; };
const turned = yaw => around([0, 1, 0], yaw), near = angle => angle - 2 * Math.PI * Math.round(angle / (2 * Math.PI));
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

/** The shortest turn from one direction to another. */
function between(a, b) {
  const u = unit(a), v = unit(b), w = 1 + dot(u, v);
  if (w < 1e-5) return around(unit(Math.abs(u[0]) < .9 ? cross(u, [1, 0, 0]) : cross(u, [0, 1, 0])), Math.PI);
  const q = [...cross(u, v), w], l = Math.hypot(...q);
  return q.map(n => n / l);
}

const RATE = 30, STEP = .3, AWAY = .17, TURNED = .5, REST = 1.2;

/** Which way a head looks on the floor, also when it looks straight down. */
export function yawOf(rotation) {
  const f = rotate(rotation, [0, 0, 1]), u = rotate(rotation, [0, 1, 0]);
  return Math.atan2(f[0] - u[0] * f[1], f[2] - u[2] * f[1]);
}

/** Every step of a replay, worked out once, so that each moment looks the same however it is reached. */
export class Steps {
  /** headAt: time → the head's pose. wide: from the middle to a foot, in metres. */
  constructor(headAt, end, wide = .13) {
    const count = Math.max(2, Math.ceil(end * RATE) + 1), xs = new Float64Array(count), zs = new Float64Array(count), yaws = new Float64Array(count), heights = [];
    for (let i = 0; i < count; i++) {
      const head = headAt(i / RATE), neck = add(head.position, rotate(head.rotation, [0, -.1, -.1]));
      [xs[i], , zs[i]] = neck;
      const yaw = yawOf(head.rotation);
      yaws[i] = i ? yaws[i - 1] + near(yaw - yaws[i - 1]) : yaw;
      heights.push(head.position[1]);
    }
    /** How high the eyes are when the player stands. */
    this.tall = heights.sort((a, b) => a - b)[Math.floor(count * .75)];
    // Nodding and swaying don't need steps
    this.count = count;
    this.x = soft(xs, .2 * RATE); this.z = soft(zs, .2 * RATE); this.yaw = soft(yaws, .4 * RATE);
    this.feet = [-1, 1].map(side => this.#walk(side, wide));
    this.#together();
  }

  #spot(i, side, wide) {
    const k = Math.min(this.count - 1, i), yaw = this.yaw[k];
    return [this.x[k] + Math.cos(yaw) * side * wide, this.z[k] - Math.sin(yaw) * side * wide, yaw + side * .14];
  }

  #walk(side, wide) {
    const [x, z, yaw] = this.#spot(0, side, wide);
    return { side, wide, now: [x, z, yaw], from: null, to: null, since: 0, lasts: 0, calm: 0, x: new Float32Array(this.count), z: new Float32Array(this.count), yaw: new Float32Array(this.count), up: new Float32Array(this.count) };
  }

  #together() {
    const { feet } = this, done = (f, i) => f.to ? (i - f.since) / f.lasts : 1;
    for (let i = 0; i < this.count; i++) {
      for (const f of feet) if (f.to && done(f, i) >= 1) { f.now = f.to; f.to = null; }
      const wants = feet.map(f => {
        if (f.to) return 0;
        const spot = this.#spot(i, f.side, f.wide), far = Math.hypot(spot[0] - f.now[0], spot[1] - f.now[1]), turn = Math.abs(spot[2] - f.now[2]);
        // Someone who stands still ends up standing straight
        f.calm = far > .06 || turn > .25 ? f.calm + 1 / RATE : 0;
        return Math.max(far / AWAY, turn / TURNED, f.calm > REST ? 1.01 : 0);
      });
      const next = wants[0] >= wants[1] ? 0 : 1, other = feet[1 - next];
      // One foot stays on the floor, except when somebody is in a hurry
      if (wants[next] > 1 && (!other.to || done(other, i) > (wants[next] > 2 ? .5 : .85))) {
        const f = feet[next], lasts = Math.max(4, Math.round(RATE * (wants[next] > 2 ? STEP * .7 : STEP)));
        Object.assign(f, { from: f.now, to: this.#spot(i + lasts, f.side, f.wide), since: i, lasts, calm: 0 });
      }
      for (const f of feet) {
        const p = f.to ? clamp(done(f, i), 0, 1) : 0, s = p * p * (3 - 2 * p), at = f.to ? f.from.map((v, k) => v + (f.to[k] - v) * s) : f.now;
        [f.x[i], f.z[i], f.yaw[i]] = at;
        f.up[i] = f.to ? Math.sin(p * Math.PI) * clamp(.03 + Math.hypot(f.to[0] - f.from[0], f.to[1] - f.from[1]) * .16, .03, .12) : 0;
      }
    }
  }

  at(time) {
    const i = clamp(time * RATE, 0, this.count - 1.001), a = Math.floor(i), t = i - a, mix = list => list[a] + (list[a + 1] - list[a]) * t;
    return { x: mix(this.x), z: mix(this.z), yaw: mix(this.yaw), feet: this.feet.map(f => ({ x: mix(f.x), z: mix(f.z), yaw: mix(f.yaw), up: mix(f.up) })) };
  }
}

/** Without the small movements, looking as far ahead as back. */
function soft(list, wide) {
  const reach = Math.ceil(wide * 2.5), weights = Array.from({ length: reach * 2 + 1 }, (_, i) => Math.exp(-(((i - reach) / wide) ** 2) / 2)), all = weights.reduce((a, b) => a + b), last = list.length - 1;
  return Float64Array.from(list, (_, i) => { let sum = 0; for (let k = -reach; k <= reach; k++) sum += list[clamp(i + k, 0, last)] * weights[k + reach]; return sum / all; });
}

const SIDES = [['left', -1, 0], ['right', 1, 1]];
// Where a wrist is on a saber's handle, and how far the hand is tilted on it
const GRIP = .07, TILT = .6;

/**
 * nodes: [{ parent, position, rotation, scale }], parents first. bones: a human's bones by name → number of a node. fingers: { left, right } with three each, from thumb to little finger.
 * tracked: nodes that go where the head, a hand or the body is. targets: how a hand or the head is held, as nodes below those. eyes: from the head's bone, without tracked ones.
 */
export class Body {
  constructor({ nodes, bones = {}, fingers = {}, tracked = {}, targets = {}, eyes = [0, .06, .08] }) {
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
    for (const [side, sign] of SIDES) {
      if (targets[side] >= 0 && tracked[side] >= 0) { this.grips[side] = held(targets[side], tracked[side]); continue; }
      // A fist around the handle: the thumb's side towards the blade, the palm inwards
      const along = unit(less(rest[bones[side + 'Hand']].p, rest[bones[side + 'LowerArm']].p)), point = [0, -Math.cos(TILT), Math.sin(TILT)], thumb = [0, Math.sin(TILT), Math.cos(TILT)];
      const turn = spin(facing(point, thumb), back(facing(along, [0, 0, 1])));
      this.grips[side] = { position: add([sign * .015, 0, 0], point, -GRIP), rotation: spin(turn, rest[bones[side + 'Hand']].r) };
    }
    for (const [side, sign] of SIDES) this.#fist(fingers[side], sign);
    this.back = ['spine', 'chest', 'upperChest', 'neck'].map(b => bones[b]).filter(i => i >= 0);
    this.tall = size(less(rest[bones.head].p, rest[bones.hips].p));
    const between = (a, b) => size(less(rest[bones[a]].p, rest[bones[b]].p));
    this.lengths = Object.fromEntries(SIDES.map(([side]) => [side, { arm: [between(side + 'UpperArm', side + 'LowerArm'), between(side + 'LowerArm', side + 'Hand')], leg: [between(side + 'UpperLeg', side + 'LowerLeg'), between(side + 'LowerLeg', side + 'Foot')] }]));
    /** From the middle to a foot. */
    this.wide = clamp(Math.abs(rest[bones.rightFoot].p[0] - rest[bones.leftFoot].p[0]) / 2, .04 * this.eyes, .12 * this.eyes) * 1.3;
    this.restP = this.p.slice(); this.restR = this.r.slice();
  }

  /** The steps of a whole replay, and how big the body has to be for its player. */
  walk(headAt, end) {
    if (!this.human) { this.steps = new Steps(headAt, end); return; }
    const found = new Steps(headAt, end, .13);
    this.scale = this.eyes > .05 ? clamp(found.tall / this.eyes, .05, 20) : 1;
    this.steps = new Steps(headAt, end, clamp(this.wide * this.scale, .07, .3));
  }

  #world(i) {
    const { parent } = this.nodes[i];
    if (!(parent >= 0)) return { p: this.p[i], r: this.r[i], k: this.k[i] };
    const w = this.#world(parent);
    return { p: add(w.p, rotate(w.r, this.p[i].map((v, a) => v * w.k[a]))), r: spin(w.r, this.r[i]), k: this.k[i].map((v, a) => v * w.k[a]) };
  }

  #turn(i, rotation) { const { parent } = this.nodes[i]; this.r[i] = parent >= 0 ? spin(back(this.#world(parent).r), rotation) : rotation; }
  #move(i, position) { const { parent } = this.nodes[i]; if (!(parent >= 0)) { this.p[i] = position; return; } const w = this.#world(parent); this.p[i] = rotate(back(w.r), less(position, w.p)).map((v, a) => v / (w.k[a] || 1)); }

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
        const side = unit(cross(along, palm)), towards = [[.7, .45, .15], [.55, .8, 0], [.8, .35, 0]], own = dot(side, first) < 0 ? -1 : 1;
        towards.forEach(([a, p, s], k) => { const i = list[k]; if (i >= 0) this.#turn(i, spin(between(k ? last : first, add(add(along.map(v => v * a), palm, p), side, s * own)), rest[i].r)); });
        continue;
      }
      const axis = unit(cross(first, palm));
      for (let k = 0, all = 0; k < 3; k++) {
        const i = list[finger * 3 + k];
        if (!(i >= 0)) continue;
        all += [1.05, 1.35, .9][k];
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
    const { nodes, scale, tracked } = this, own = one => ({ position: one.position.map(v => v / scale), rotation: one.rotation }), devices = { head: own(pose.head), left: own(pose.left), right: own(pose.right) }, steps = this.steps.at(time);
    if (this.human) { this.p = this.restP.slice(); this.r = this.restR.slice(); this.#body(devices, steps); }
    for (const name of ['head', 'left', 'right']) if (tracked[name] >= 0) { this.#turn(tracked[name], devices[name].rotation); this.#move(tracked[name], devices[name].position); }
    // What hangs below a head that has no body
    if (tracked.body >= 0 && !this.human) { this.#turn(tracked.body, turned(steps.yaw)); this.#move(tracked.body, add(devices.head.position, rotate(devices.head.rotation, [0, -.1, 0]))); }
    for (let i = 0; i < nodes.length; i++) {
      const { parent } = nodes[i], own = place(this.p[i], this.r[i], this.k[i], this.matrices[i]);
      if (parent >= 0) times(this.matrices[parent], own.slice(), own);
    }
  }

  #body(devices, steps) {
    const { bones, rest, scale, tall, grips } = this, held = name => { const d = devices[name], g = grips[name]; return { p: add(d.position, rotate(d.rotation, g.position)), r: spin(d.rotation, g.rotation) }; };
    const head = held('head'), way = turned(steps.yaw), ahead = rotate(way, [0, 0, 1]), hips = bones.hips, leg = this.lengths.left.leg[0] + this.lengths.left.leg[1];
    // The back: the hips stay over the feet more than the head does, and go back when somebody ducks
    const low = clamp((rest[bones.head].p[1] - head.p[1]) / leg, 0, 1.1), middle = [0, 2].map(a => steps.feet.reduce((sum, f) => sum + [f.x, 0, f.z][a] / 2 / scale, 0));
    let over = [middle[0] * .4 + head.p[0] * .6 - ahead[0] * low * leg * .42, 0, middle[1] * .4 + head.p[2] * .6 - ahead[2] * low * leg * .42];
    const lean = [head.p[0] - over[0], 0, head.p[2] - over[2]], most = tall * (.35 + .5 * Math.min(1, low * 1.6)), d = size(lean);
    if (d > most) over = [head.p[0] - lean[0] * most / d, 0, head.p[2] - lean[2] * most / d];
    const high = head.p[1] - Math.sqrt(Math.max(0, (tall * (1 - .05 * low)) ** 2 - Math.min(d, most) ** 2)), at = [over[0], Math.max(high, leg * .22), over[2]];
    const tilt = between(rotate(way, less(rest[bones.head].p, rest[hips].p)), less(head.p, at));
    this.#turn(hips, spin(slerp(STILL, tilt, .75), spin(way, rest[hips].r)));
    this.#move(hips, at);
    // The shoulders turn with the hands, and a little with the head
    const [left, right] = ['left', 'right'].map(name => rotate(back(way), less(devices[name].position, devices.head.position)).map(v => v * scale));
    const twist = clamp((left[0] + right[0]) * .45 + (left[2] - right[2]) * .4 + near(yawOf(devices.head.rotation) - steps.yaw) * .25, -.6, .6), spine = this.back.filter(i => i !== bones.neck);
    for (const i of spine) this.#turn(i, spin(turned(twist / spine.length), this.#world(i).r));
    for (let round = 0; round < 6; round++) for (let k = this.back.length - 1; k >= 0; k--) {
      const i = this.back[k], here = this.#world(i);
      this.#turn(i, spin(slerp(STILL, between(less(this.#world(bones.head).p, here.p), less(head.p, here.p)), k === this.back.length - 1 ? .35 : .5), here.r));
    }
    this.#move(hips, add(this.#world(hips).p, less(head.p, this.#world(bones.head).p)));
    this.#turn(bones.head, head.r);
    SIDES.forEach(([side, sign, k]) => { this.#leg(side, sign, steps.feet[k], ahead, way); this.#arm(side, sign, held(side), way); });
  }

  #leg(side, sign, foot, ahead, way) {
    const { bones, rest, scale } = this, names = [side + 'UpperLeg', side + 'LowerLeg'], lengths = this.lengths[side].leg, from = this.#world(bones[names[0]]).p, own = turned(foot.yaw - sign * .14), ankle = rest[bones[side + 'Foot']];
    let to = [foot.x / scale, ankle.p[1] + foot.up / scale, foot.z / scale];
    // On tiptoe, or in the air, when the leg isn't long enough
    const far = size(less(to, from)), most = (lengths[0] + lengths[1]) * .998;
    let lift = foot.up / scale;
    if (far > most) { const before = to[1]; to = add(from, less(to, from), most / far); lift += Math.max(0, to[1] - before); }
    const knee = unit(add(add(rotate(own, [0, 0, 1]), ahead), rotate(way, [sign * .35, 0, 0]))), turns = this.#reach(names, lengths, from, to, knee, [0, 0, 1]);
    names.forEach((name, i) => this.#turn(bones[name], spin(turns[i], rest[bones[name]].r)));
    this.#turn(bones[side + 'Foot'], spin(spin(turned(foot.yaw), around([1, 0, 0], clamp(lift / (lengths[1] * .5), 0, .9))), ankle.r));
  }

  #arm(side, sign, hand, way) {
    const { bones, rest } = this, names = [side + 'UpperArm', side + 'LowerArm'], own = this.lengths[side].arm, shoulder = bones[side + 'Shoulder'];
    if (shoulder >= 0) {
      const here = this.#world(shoulder), joint = this.#world(bones[names[0]]).p, need = clamp(size(less(hand.p, joint)) / (own[0] + own[1]) - .6, 0, .6) + (hand.p[1] > joint[1] ? .15 : 0);
      this.#turn(shoulder, spin(slerp(STILL, between(less(joint, here.p), less(hand.p, here.p)), need * .5), here.r));
    }
    const from = this.#world(bones[names[0]]).p, far = size(less(hand.p, from)), longer = Math.max(1, far / ((own[0] + own[1]) * .999)), lengths = own.map(v => v * longer);
    // The hand is always at the saber, so arms that are too short grow
    if (longer > 1) for (const name of [side + 'LowerArm', side + 'Hand']) this.p[bones[name]] = this.restP[bones[name]].map(v => v * longer);
    const turns = this.#reach(names, lengths, from, hand.p, rotate(way, [sign * .55, -.8, -.6]), [0, 0, -1]);
    // A wrist can't turn on its own: the lower arm turns with it
    const after = unit(rotate(turns[1], this.after(names[1]))), q = spin(spin(hand.r, back(rest[bones[side + 'Hand']].r)), back(turns[1])), turn = near(2 * Math.atan2(dot(q, after), q[3]));
    turns[1] = spin(around(after, turn * .5), turns[1]);
    names.forEach((name, i) => this.#turn(bones[name], spin(turns[i], rest[bones[name]].r)));
    this.#turn(bones[side + 'Hand'], hand.r);
    this.#move(bones[side + 'Hand'], hand.p);
  }
}
