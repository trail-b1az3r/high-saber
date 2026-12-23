// ReeSabers presets that a replay was played with: blades, trails and models of sabers, notes and bombs, as the server reads them (Scores/SaberLook.cs).
import { IDENTITY, place, point, rotate, times, toLight } from './math.js';
import { turn } from './values.js';

const SIDES = 14, PIECES = 24, NOWHERE = [0, 0, 0, 0], NOTHING = new Map([['_Color', [1, 1, 1, 1]], ['_CutPlane', NOWHERE], ['_Cutout', 0]]);

/** What a flat list of times and values says at a time. */
export function curveAt(list, width, t) {
  const step = width + 1, last = list.length - step;
  if (t <= list[0]) return list.slice(1, step);
  for (let i = step; i <= last; i += step) {
    if (t >= list[i]) continue;
    const part = (t - list[i - step]) / (list[i] - list[i - step]);
    return Array.from({ length: width }, (_, k) => list[i - step + 1 + k] + (list[i + 1 + k] - list[i - step + 1 + k]) * part);
  }
  return list.slice(last + 1);
}

/** Its colour, how solid it is, all in light. `own` is the colour of the player's saber. */
export function paintOf(part, own, t) {
  let [r, g, b, solid] = curveAt(part.colors, 4, t);
  const shown = Math.max(0, Math.min(1, curveAt(part.alpha, 1, t)[0]));
  if (part.own) {
    const most = Math.max(r, g, b), full = most > 0 ? 1 - Math.min(r, g, b) / most : 0, top = Math.max(...own.slice(0, 3)) || 1;
    [r, g, b] = own.map(v => most * (1 - full + full * v / top));
  }
  // Very bright ones would only be white here
  return [r, g, b].map(v => Math.min(4, toLight(v)) * shown).concat(solid * shown);
}

/** The rings of a blade, each with where it is along the saber, how thick and in which colour. */
export function ringsOf(part, own) {
  const [from, to, thick] = part.size, at = new Set([0, 1]);
  for (const [list, step] of [[part.shape, 2], [part.colors, 5], [part.alpha, 2]]) for (let i = 0; i < list.length; i += step) at.add(list[i]);
  const rings = [];
  for (const t of [...at].sort((a, b) => a - b)) {
    const z = from + (to - from) * t, before = curveAt(part.shape, 1, t - 1e-6)[0], after = curveAt(part.shape, 1, t)[0], color = paintOf(part, own, t);
    // A jump needs two rings in one place
    for (const wide of Math.abs(before - after) > 1e-3 ? [before, after] : [after]) rings.push({ z, radius: Math.max(0, wide * thick), color });
  }
  return rings;
}

const wayAt = (way, time) => way.reduce((m, w) => times(m, place(w.slice(0, 3), turn([w[3] + w[9] * time, w[4] + w[10] * time, w[5] + w[11] * time]), w.slice(6, 9))), IDENTITY);

const fixed = part => part.way.every(w => !w[9] && !w[10] && !w[11]) ? wayAt(part.way, 0) : null;

/** A plane as something inside of it has it. */
export const planeIn = (m, [a, b, c, d]) => [0, 4, 8].map(i => a * m[i] + b * m[i + 1] + c * m[i + 2]).concat(a * m[12] + b * m[13] + c * m[14] + d);

/** The models and blades of a part of a preset, in the place of something of the game's. */
export class Dress {
  constructor(shapes, parts, meshes, own) {
    const known = shapes.known ??= new Map();
    this.things = [];
    for (const part of parts ?? []) {
      if (part.kind === 'blade') { this.things.push({ part, still: fixed(part), mesh: shapes.rings(ringsOf(part, own), SIDES), paint: shapes.layer(part.side, part.order, false) }); continue; }
      const m = part.model, source = part.kind === 'model' && meshes?.[m.mesh];
      if (!source) continue;
      const key = [m.mesh, m.grown, m.turned].join();
      if (!known.has(key)) known.set(key, shapes.model(source, m.grown, m.turned));
      // Without any depth, both sides are its front
      const side = [0, 1, 2].some(k => { let low = Infinity, high = -Infinity, all = 0; source.points.forEach((v, i) => { all = Math.max(all, Math.abs(v)); if (i % 3 === k) { low = Math.min(low, v); high = Math.max(high, v); } }); return high - low < all * .01; }) ? 0 : part.side;
      this.things.push({ part, still: fixed(part), mesh: known.get(key), paint: m.solid ? shapes.solid(side, part.order, m.covers) : shapes.layer(side, part.order, true, m.covers) });
    }
  }
  get empty() { return !this.things.length; }

  /** `own` is the colour of the note or saber. A cut leaves what is in front of `plane`. */
  show(put, matrix, time, own, cutout = 0, plane = null) {
    this.things.forEach(({ part, still, mesh, paint }, i) => {
      const way = still ?? wayAt(part.way, time), values = [['_CutPlane', plane ? planeIn(way, plane) : NOWHERE], ['_Cutout', cutout]];
      if (part.kind === 'blade') values.push(['_Color', [1, 1, 1, 1]]);
      else {
        const [r, g, b] = paintOf(part, own, 0), glow = Math.min(1, part.colors[4]), solid = part.alpha[1];
        values.push(['_Color', part.model.solid ? [r * (1 + glow), g * (1 + glow), b * (1 + glow), glow * .6] : [r, g, b, solid]], ['_Shine', glow > 0 ? NOWHERE : [.6, .6, 0, 0]]);
      }
      put(paint, mesh, times(matrix, way), new Map(values), i);
    });
  }
}

/** One hand's saber. */
export class Saber {
  constructor(shapes, parts, own, meshes) {
    this.shapes = shapes;
    this.own = own;
    this.dress = new Dress(shapes, parts.filter(p => p.kind === 'model'), meshes, own);
    this.blades = [];
    this.trails = [];
    this.game = parts.some(p => p.kind === 'game');
    for (const part of parts) {
      const still = fixed(part);
      if (part.kind === 'blade') this.blades.push({ part, still, mesh: shapes.rings(ringsOf(part, own), SIDES), paint: shapes.layer(part.side, part.order, Math.max(...part.size.slice(0, 2)) > .1) });
      else if (part.kind === 'trail' && part.size[0] > 0 && this.trails.length < 8) this.trails.push({ part, still, band: shapes.band(PIECES), paint: shapes.layer(0, part.order, true), tints: Array.from({ length: PIECES + 1 }, (_, i) => paintOf(part, own, i / PIECES)), wide: Array.from({ length: PIECES + 1 }, (_, i) => curveAt(part.shape, 1, i / PIECES)[0]) });
    }
  }

  /** `poseAt` gives where this hand was at a time. */
  show(put, matrix, time, poseAt) {
    this.dress.show(put, matrix, time, this.own);
    this.blades.forEach(({ part, still, mesh, paint }, i) => put(paint, mesh, times(matrix, still ?? wayAt(part.way, time)), NOTHING, i));
    this.trails.forEach(({ part, still, band, paint, tints, wide }, k) => {
      const [long, width, end] = part.size, way = still ?? wayAt(part.way, time);
      for (let i = 0; i <= PIECES; i++) {
        const pose = poseAt(time - i / PIECES * long), half = width * wide[i] / 2, middle = end - width / 2;
        for (const side of [0, 1]) {
          const r = rotate(pose.rotation, point(way, [0, 0, middle + (side ? -half : half)]));
          band.points.set(r.map((v, n) => v + pose.position[n]), (i * 2 + side) * 3);
          // It thins out at its end, whatever its preset says, or it would stop like cut off
          band.tints.set(tints[i].map(v => v * (1 - i / PIECES)), (i * 2 + side) * 4);
        }
      }
      band.save();
      put(paint, band, IDENTITY, NOTHING, 100 + k);
    });
  }
}
