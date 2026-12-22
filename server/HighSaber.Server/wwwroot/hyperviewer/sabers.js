// ReeSabers presets that a replay was played with: blades and trails, as the server reads them (Scores/SaberLook.cs).
import { IDENTITY, place, point, rotate, times, toLight } from './math.js';
import { turn } from './values.js';

const SIDES = 14, PIECES = 24, NOTHING = new Map([['_Color', [1, 1, 1, 1]]]);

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

/** One hand's saber. */
export class Saber {
  constructor(shapes, parts, own) {
    this.shapes = shapes;
    this.blades = [];
    this.trails = [];
    this.game = parts.some(p => p.kind === 'game');
    for (const part of parts) {
      const still = part.way.every(w => !w[9] && !w[10] && !w[11]) ? wayAt(part.way, 0) : null;
      if (part.kind === 'blade') this.blades.push({ part, still, mesh: shapes.rings(ringsOf(part, own), SIDES), paint: shapes.layer(part.side, part.order, Math.max(...part.size.slice(0, 2)) > .1) });
      else if (part.kind === 'trail' && part.size[0] > 0 && this.trails.length < 8) this.trails.push({ part, still, band: shapes.band(PIECES), paint: shapes.layer(0, part.order, true), tints: Array.from({ length: PIECES + 1 }, (_, i) => paintOf(part, own, i / PIECES)), wide: Array.from({ length: PIECES + 1 }, (_, i) => curveAt(part.shape, 1, i / PIECES)[0]) });
    }
  }

  /** `poseAt` gives where this hand was at a time. */
  show(put, matrix, time, poseAt) {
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
