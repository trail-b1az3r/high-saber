// What hangs on a body and moves by itself: hair, capes, skirts, tails, ears and ribbons. Every bone that isn't a part of a human is a point with weight. It falls,
// keeps its length, is pulled back to its shape a little, and stays outside of the body.

import { rotate, spin } from './math.js';

const add = (a, b, k = 1) => [a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k], less = (a, b) => add(a, b, -1), size = v => Math.hypot(v[0], v[1], v[2]), dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const unit = v => { const l = size(v) || 1; return [v[0] / l, v[1] / l, v[2] / l]; }, back = ([x, y, z, w]) => [-x, -y, -z, w], clamp = (v, low, high) => Math.min(high, Math.max(low, v));

/** Eyes and mouths are moved by other things, hands hold something, and a chest keeps its shape. */
const NOT = /eye|brow|lash|tooth|teeth|tongue|jaw|mouth|lip|cheek|nose|face|finger|thumb|toe|twist|roll|breast|bust|boob|butt|weapon|saber|sword|target|muscle|helper/i;
const CLOTH = /skirt|dress|cape|cloak|mantle|coat|robe|cloth|sleeve|scarf|apron|frill|amice|poncho|kimono|hem|jacket|shawl|veil/i;
/**
 * drag: how much speed is lost, a second. shape: how hard a point is pulled back to where the bone above has it, and root: more near the body (the pull at one
 * length away, a second each second; gravity is about 7). whole: the same towards its place on the body. along: the share of the body's movement it is taken along with.
 */
const KINDS = {
  hair: { drag: 1.8, shape: 14, root: 260, along: .2 }, short: { drag: 5, shape: 420, root: 200, along: .2 },
  cloth: { drag: 1.8, shape: 5, root: 120, along: .2 }, skirt: { drag: 2.2, shape: 8, root: 140, whole: 45, along: .25 },
};

export class Cloth {
  /**
   * nodes: as in Body. rest: where each is, { p, r }. bones: a human's by name. used: bone → [middle of what it carries, how much], from the meshes.
   * around: bone → how thick the body is there. pelvis: the hips as a bar across, { from, to, wide }, or nothing. eyes: how high they are.
   */
  constructor({ nodes, rest, bones, own, used, around, pelvis, eyes }) {
    this.nodes = nodes; this.rest = rest; this.eyes = eyes;
    const below = nodes.map(() => []), carries = i => used.has(i) || below[i].some(carries), points = this.points = [];
    nodes.forEach((n, i) => { if (n.parent >= 0) below[n.parent].push(i); });
    const kindOf = (i, on, far) => {
      for (let k = i; k >= 0 && k !== on; k = nodes[k].parent) if (CLOTH.test(nodes[k].name ?? '')) return 'cloth';
      return on === bones.head || on === bones.neck ? far > .09 * eyes ? 'hair' : 'short' : /^(hips|spine|chest|upperChest|\w+Shoulder|\w+UpperLeg)$/.test(Object.keys(bones).find(b => bones[b] === on) ?? '') ? far > .16 * eyes ? 'cloth' : 'short' : 'short';
    };
    const long = i => Math.max(0, ...below[i].map(k => size(less(rest[k].p, rest[i].p)) + long(k)));
    /** A bone and all below it. from: the point it hangs on. */
    const take = (i, on, from, kind) => {
      const next = below[i].filter(carries), here = rest[i].p, middle = used.get(i)?.at, tip = below[i][0];
      // To the bones below, or through what it carries
      let to = next.length ? next.reduce((sum, k) => add(sum, rest[k].p, 1 / next.length), [0, 0, 0])   : tip >= 0 ? rest[tip].p : middle ? add(here, less(middle, here), 1.8) : null;
      if (!to || size(less(to, here)) < .004 * eyes) to = from ? add(here, unit(less(here, points[from.k].start)), .03 * eyes) : add(here, [0, -.03 * eyes, 0]);
      const far = size(less(to, here)), k = points.length;
      points.push({ k, i, on, from: from?.k ?? -1, kind, start: here, rest: to, far, way: unit(less(to, here)), deep: (from?.deep ?? -1) + 1, limits: [], sides: [] });
      for (const child of next) take(child, on, points[k], kind);
    };
    const parts = new Set([...own]), held = ['hips', 'spine', 'chest', 'upperChest', 'neck', 'head', 'leftShoulder', 'rightShoulder', 'leftUpperArm', 'rightUpperArm', 'leftLowerArm', 'rightLowerArm', 'leftUpperLeg', 'rightUpperLeg'];
    for (const name of held) if (bones[name] >= 0) for (const i of below[bones[name]]) {
      if (parts.has(i) || !carries(i) || NOT.test(nodes[i].name ?? '')) continue;
      const far = long(i);
      if (Math.max(far, used.has(i) ? size(less(used.get(i).at, rest[i].p)) : 0) < .025 * eyes) continue;
      // A skirt hangs on the hips, whichever leg its bones are on
      const kind = kindOf(i, bones[name], far), on = kind === 'cloth' && /UpperLeg/.test(name) ? bones.hips : bones[name];
      take(i, on, null, kind);
    }
    for (const p of points) { p.next ??= -1; if (p.from >= 0) points[p.from].next = p.k; }
    this.#neighbours();
    // The body as round bars, as thick as it is
    const joint = name => bones[name], bar = (a, b, wide, open = 0) => joint(a) >= 0 && joint(b) >= 0 ? [{ a: joint(a), b: joint(b), wide, open }] : [], thick = (name, or) => clamp(around.get(joint(name)) ?? or * eyes, .5 * or * eyes, 1.2 * or * eyes);
    this.bars = [...['left', 'right'].flatMap(s => [...bar(s + 'UpperLeg', s + 'LowerLeg', thick(s + 'UpperLeg', .048)), ...bar(s + 'LowerLeg', s + 'Foot', thick(s + 'LowerLeg', .034)), ...bar(s + 'UpperArm', s + 'LowerArm', thick(s + 'UpperArm', .028))]),
      ...bar('hips', 'spine', thick('hips', .062)), ...bar('spine', joint('chest') >= 0 ? 'chest' : 'neck', thick('spine', .058)), ...bar('chest', 'neck', thick('chest', .058)), ...bar('neck', 'head', thick('neck', .03)), ...bar('leftUpperArm', 'rightUpperArm', .035 * eyes)];
    if (joint('head') >= 0) this.bars.push({ a: joint('head'), b: joint('head'), wide: .062 * eyes, ends: [[0, .06 * eyes, 0], [0, .06 * eyes, 0]] });
    // The hips between the legs and around them, where a skirt hangs. It goes with the hips: ends are from where they are
    if (pelvis && joint('hips') >= 0) this.bars.push({ a: joint('hips'), b: joint('hips'), wide: clamp(pelvis.wide, .04 * eyes, .1 * eyes), ends: [less(pelvis.from, rest[joint('hips')].p), less(pelvis.to, rest[joint('hips')].p)] });
    // What is inside of the body on the model itself may stay as deep
    for (const point of points) for (const [n, one] of this.bars.entries()) {
      const [a, b] = one.ends ? one.ends.map(e => add(rest[one.a].p, e)) : [rest[one.a].p, rest[one.b].p], off = size(less(point.rest, along(a, b, point.rest)));
      if (one.a === point.on && point.kind === 'short') continue;
      const wide = Math.min(one.wide + .006 * eyes, off * .97);
      if (wide > .008 * eyes) point.limits.push([n, wide]);
    }
    this.moving = [...new Set([...points.map(p => p.on), ...this.bars.flatMap(b => [b.a, b.b])])];
    this.time = null;
  }

  get kinds() { return new Set(this.points.map(p => p.kind)); }

  /** Rows of a skirt or cape hold on to the rows beside them. */
  #neighbours() {
    const roots = this.points.filter(p => p.from < 0 && p.kind === 'cloth'), rows = root => { const row = []; for (let p = root; p; p = this.points.find(q => q.from === p.k)) row.push(p); return row; };
    for (const on of new Set(roots.map(r => r.on))) {
      const all = roots.filter(r => r.on === on).map(rows).filter(r => r.length > 1);
      if (all.length < 3) continue;
      const middle = all.reduce((sum, r) => add(sum, r[0].start, 1 / all.length), [0, 0, 0]), turn = r => Math.atan2(r.at(-1).rest[0] - middle[0], r.at(-1).rest[2] - middle[2]);
      all.sort((a, b) => turn(a) - turn(b));
      let holes = 0; all.forEach((row, n) => { if ((turn(all[(n + 1) % all.length]) - turn(row) + 4 * Math.PI) % (2 * Math.PI) > 1.5) holes++; });
      if (!holes) for (const p of all.flat()) p.kind = 'skirt';
      all.forEach((row, n) => {
        const next = all[(n + 1) % all.length], gap = (turn(next) - turn(row) + 4 * Math.PI) % (2 * Math.PI);
        // Where a coat or a cape is open, nothing holds
        if (next === row || gap > 1.5) return;
        row.forEach((p, d) => { const q = next[Math.min(d, next.length - 1)]; if (d < next.length) p.sides.push([q.k, size(less(p.rest, q.rest))]); });
      });
    }
  }

  /** Where the bones it hangs on and the body are now: of { p, r } by number of a node. */
  #seen(world) { return new Map(this.moving.map(i => { const w = world(i); return [i, { p: w.p, r: spin(w.r, back(this.rest[i].r)) }]; })); }

  /** Everything where it is on the model, held by the body. */
  start(world, time) {
    this.time = time; this.before = this.#seen(world);
    for (const p of this.points) { const on = this.before.get(p.on); p.at = add(on.p, rotate(on.r, less(p.rest, this.rest[p.on].p))); p.speed = [0, 0, 0]; p.turn = on.r; }
  }

  /** On to a time not far away. gravity: in the model's own lengths. */
  go(world, time, gravity) {
    const now = this.#seen(world), past = this.before, span = time - this.time, steps = Math.max(1, Math.ceil(span * 100)), h = span / steps;
    for (let s = 1; s <= steps; s++) {
      const t = s / steps, u = (s - 1) / steps, at = (i, t) => { const a = past.get(i), b = now.get(i), sign = a.r[0] * b.r[0] + a.r[1] * b.r[1] + a.r[2] * b.r[2] + a.r[3] * b.r[3] < 0 ? -1 : 1, r = a.r.map((v, k) => v * (1 - t) + b.r[k] * sign * t), l = Math.hypot(...r) || 1; return { p: add(a.p, less(b.p, a.p), t), r: r.map(v => v / l) }; };
      const here = new Map(this.moving.map(i => [i, at(i, t)])), last = new Map([...new Set(this.points.map(p => p.on))].map(i => [i, at(i, u)]));
      this.#step(here, last, h, gravity);
    }
    this.before = now; this.time = time;
  }

  #step(here, last, h, gravity) {
    const { points, rest, bars, eyes } = this, floor = .006 * eyes;
    const lines = bars.map(b => { const a = here.get(b.a); return b.ends ? b.ends.map(e => add(a.p, rotate(a.r, e))) : [a.p, here.get(b.b).p]; });
    for (const p of points) {
      const { drag, along: share } = KINDS[p.kind], on = here.get(p.on), was = last.get(p.on), keep = Math.exp(-drag * h);
      p.old = p.at; p.hit = null; p.pull = [0, 0, 0];
      // Taken along by the body in part, so that a jump doesn't tear at it
      const arm = rotate(back(was.r), less(p.at, was.p)), taken = less(add(on.p, rotate(on.r, arm)), p.at).map(v => v * share);
      p.old = add(p.old, taken);
      p.at = add(add(p.at, taken), p.speed, h * keep); p.at[1] -= gravity * h * h;
      p.speed = p.speed.map(v => v * keep);
      p.root = p.from < 0 ? add(on.p, rotate(on.r, less(p.start, rest[p.on].p))) : null;
    }
    for (let round = 0; round < 3; round++) {
      for (const p of points) {
        const from = p.from < 0 ? null : points[p.from], base = from ? add(from.at, rotate(from.turn, less(p.start, from.rest))) : p.root, as = from ? from.turn : here.get(p.on).r;
        // Back to its shape, more so near where it is held
        if (!round) p.at = add(p.at, less(add(base, rotate(as, p.way), p.far), p.at), Math.min(.5, h * h * (KINDS[p.kind].shape + KINDS[p.kind].root / (1 + p.deep) ** 2)));
        const { whole } = KINDS[p.kind];
        // What goes around the body keeps some of its width
        if (!round && whole) { const on = here.get(p.on); p.at = add(p.at, less(add(on.p, rotate(on.r, less(p.rest, rest[p.on].p))), p.at), h * h * whole); }
        for (const [k, wide] of p.sides) {
          const q = points[k], d = less(q.at, p.at), l = size(d) || 1e-6, most = wide * 1.12, least = wide * .55, off = l > most ? l - most : l < least ? l - least : 0;
          if (off) { p.at = add(p.at, d, off / l * .4); q.at = add(q.at, d, -off / l * .4); }
        }
        for (const [n, wide] of p.limits) {
          const near = along(lines[n][0], lines[n][1], p.at), d = less(p.at, near), l = size(d);
          if (l < wide) { p.hit = l > 1e-6 ? d.map(v => v / l) : [0, 0, -1]; p.at = add(near, p.hit, wide); }
        }
        if (p.at[1] < floor) p.at[1] = floor;
        const d = less(p.at, base), l = size(d) || 1e-6;
        p.at = add(base, d, p.far / l);
        p.pull = add(p.pull, d, p.far / l - 1);
        p.turn = spin(between(rotate(as, p.way), p.at.map((v, k) => v - base[k])), as);
      }
    }
    for (const p of points) {
      let v = less(p.at, p.old).map(v => v / h);
      // What hangs on a point pulls on it as much as it is pulled. Without this, long rows shake and crumple
      if (p.next >= 0) v = add(v, points[p.next].pull, -.9 / h);
      // The body holds cloth back, it doesn't throw it
      if (p.hit) v = add(v, p.hit, -Math.max(0, dot(v, p.hit))).map(n => n * .93);
      // Nothing gets faster than it could fall in a second or so
      const l = size(v), most = 7 * eyes;
      p.speed = l > most ? v.map(n => n * most / l) : v;
    }
  }

  /** The turns of all its bones, in the order they have to be set. */
  *turns() { for (const p of this.points) yield [p.i, spin(p.turn, this.rest[p.i].r)]; }
}

/** The place on a line from a to b that is nearest. */
function along(a, b, p) { const d = less(b, a), l = dot(d, d); return l < 1e-12 ? a : add(a, d, clamp(dot(less(p, a), d) / l, 0, 1)); }

/** The shortest turn from one direction to another. */
function between(a, b) {
  const u = unit(a), v = unit(b), w = 1 + dot(u, v);
  if (w < 1e-5) return [1, 0, 0, 0];
  const l = Math.sqrt(2 * w);
  return [(u[1] * v[2] - u[2] * v[1]) / l, (u[2] * v[0] - u[0] * v[2]) / l, (u[0] * v[1] - u[1] * v[0]) / l, w / l];
}
