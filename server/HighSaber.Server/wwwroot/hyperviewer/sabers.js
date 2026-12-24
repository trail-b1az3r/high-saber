// ReeSabers presets that a replay was played with: blades, trails and models of sabers, notes and bombs, as the server reads them (Scores/SaberLook.cs).
import { IDENTITY, place, point, rotate, times, toLight } from './math.js';
import { turn } from './values.js';

const SIDES = 14, PIECES = 32, NOWHERE = [0, 0, 0, 0], NOTHING = new Map([['_Color', [1, 1, 1, 1]], ['_CutPlane', NOWHERE], ['_Cutout', 0]]);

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
      this.things.push({ part, still: fixed(part), mesh: known.get(key), paint: m.solid ? shapes.solid(side, part.order, m.covers) : shapes.layer(side, part.order, true, m.covers),
        // Cut in two, it is closed at the cut
        cut: m.solid ? shapes.solid(0, part.order, m.covers, true) : m.covers ? shapes.layer(0, part.order, true, true) : null });
    }
  }
  get empty() { return !this.things.length; }

  /** `own` is the colour of the note or saber. A cut leaves what is in front of `plane`. */
  show(put, matrix, time, own, cutout = 0, plane = null) {
    this.things.forEach(({ part, still, mesh, paint, cut }, i) => {
      const way = still ?? wayAt(part.way, time), values = [['_CutPlane', plane ? planeIn(way, plane) : NOWHERE], ['_Cutout', cutout]];
      if (part.kind === 'blade') values.push(['_Color', [1, 1, 1, 1]]);
      else {
        const [r, g, b] = paintOf(part, own, 0), glow = Math.min(1, part.colors[4]), solid = part.alpha[1];
        values.push(['_Color', part.model.solid ? [r * (1 + glow), g * (1 + glow), b * (1 + glow), glow * .6] : [r, g, b, solid]], ['_Shine', glow > 0 ? [0, 0, 1, 0] : [.6, .6, 1, 0]]);
      }
      put(plane && cut || paint, mesh, times(matrix, way), new Map(values), i);
    });
  }
}

/** Where a trail has a column: at every point of the curves across it. */
export const columnsOf = band => { const at = new Set([0, 1]); for (const [list, step] of [[band.shape, 2], [band.colors, 5], [band.alpha, 2]]) for (let i = 0; i < list.length; i += step) at.add(list[i]); return [...at].sort((a, b) => a - b).slice(0, 24); };

const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], unit = v => { const l = Math.hypot(...v); return l > 1e-6 ? v.map(c => c / l) : null; };

/** A picture's part to show at a time, for one that holds several: how many there are each way, and which. The first is at the top left. */
export function sheetAt([frames, wide, high, each], time) {
  const frame = Math.floor(Math.max(0, time) / each) % frames;
  return [wide, high, frame % wide / wide, 1 - (Math.floor(frame / wide) % high + 1) / high];
}

const WHOLE = { faces: false, mix: 0, shape: [0, 1], colors: [0, 1, 1, 1, 1], alpha: [0, 1] };

/**
 * A trail as ReeSabers draws it. Along it 0 is where the saber is now.
 * One that faces the viewer has its middle at the offset; the other lies in the blade, from the offset towards the hand.
 */
export class Trail {
  constructor(shapes, part, own, pictures) {
    const band = this.band = part.band ?? WHOLE, columns = this.columns = columnsOf(band), given = p => p && pictures?.[p.file];
    Object.assign(this, { part, still: fixed(part), mesh: shapes.band(PIECES, columns), needs: [[band.picture, true], [band.opacity, false]].map(([p, colors]) => given(p) && shapes.picture(given(p), colors)) });
    this.paint = shapes.trail(part.order, band.mix, ...this.needs);
    this.along = Array.from({ length: PIECES + 1 }, (_, i) => curveAt(part.shape, 1, i / PIECES)[0]);
    this.across = columns.map(t => curveAt(band.shape, 1, t)[0]);
    const over = columns.map(t => { const [r, g, b, a] = curveAt(band.colors, 4, t), shown = Math.max(0, Math.min(1, curveAt(band.alpha, 1, t)[0])); return [r, g, b].map(v => toLight(v) * shown).concat(a * shown); });
    this.along.forEach((_, i) => { const tint = paintOf(part, own, i / PIECES); over.forEach((c, k) => this.mesh.tints.set(tint.map((v, n) => v * c[n]), (i * columns.length + k) * 4)); });
  }

  /** `poseAt` gives where the hand was at a time, `eye` is who looks. */
  show(put, time, poseAt, eye, order) {
    // Without its pictures it would be a plain sheet of light
    if (this.needs.some(p => p && !p.now)) return;
    const { part: { size: [long, width, end], way }, band, mesh, columns, along, across } = this, at = this.still ?? wayAt(way, time), wide = columns.length;
    const poses = along.map((_, i) => poseAt(time - i / PIECES * long)), world = (i, z) => rotate(poses[i].rotation, point(at, [0, 0, z])).map((v, n) => v + poses[i].position[n]);
    if (band.faces) {
      const middles = along.map((_, i) => world(i, end)), scale = Math.hypot(at[8], at[9], at[10]);
      let side = [1, 0, 0];
      middles.forEach((p, i) => {
        const a = middles[Math.max(0, i - 1)], b = middles[Math.min(PIECES, i + 1)];
        side = unit(cross(p.map((v, n) => v - eye[n]), a.map((v, n) => v - b[n]))) ?? side;
        columns.forEach((x, k) => mesh.points.set(p.map((v, n) => v + side[n] * (x - .5) * width * scale * along[i] * across[k]), (i * wide + k) * 3));
      });
    } else along.forEach((grown, i) => columns.forEach((x, k) => mesh.points.set(world(i, end - width * grown * across[k] * x), (i * wide + k) * 3)));
    mesh.save();
    const picture = band.picture, veil = band.opacity, moved = p => p ? p.moves.map(v => v * time) : [0, 0];
    put(this.paint, mesh, IDENTITY, new Map([['_Sheet', picture ? sheetAt(picture.sheet, time) : [1, 1, 0, 0]], ['_Place', picture?.place ?? [1, 1, 0, 0]], ['_VeilPlace', veil?.place ?? [1, 1, 0, 0]], ['_Moves', [...moved(picture), ...moved(veil)]]]), order);
  }
}

/** One hand's saber. */
export class Saber {
  constructor(shapes, parts, own, meshes, pictures) {
    this.shapes = shapes;
    this.own = own;
    this.dress = new Dress(shapes, parts.filter(p => p.kind === 'model'), meshes, own);
    this.blades = [];
    this.trails = [];
    this.game = parts.some(p => p.kind === 'game');
    for (const part of parts) {
      const still = fixed(part);
      if (part.kind === 'blade') this.blades.push({ part, still, mesh: shapes.rings(ringsOf(part, own), SIDES), paint: shapes.layer(part.side, part.order, Math.max(...part.size.slice(0, 2)) > .1) });
      else if (part.kind === 'trail' && part.size[0] > 0 && this.trails.length < 8) this.trails.push(new Trail(shapes, part, own, pictures));
    }
  }

  /** `poseAt` gives where this hand was at a time, `eye` is who looks. */
  show(put, matrix, time, poseAt, eye) {
    this.dress.show(put, matrix, time, this.own);
    this.blades.forEach(({ part, still, mesh, paint }, i) => put(paint, mesh, times(matrix, still ?? wayAt(part.way, time)), NOTHING, i));
    this.trails.forEach((trail, k) => trail.show(put, time, poseAt, eye, 100 + k));
  }
}
