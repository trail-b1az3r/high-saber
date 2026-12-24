// What Chroma maps build out of plain shapes: cubes, spheres and planes with materials, tracks and lights of their own.
// Copies of the game's scenery aren't here, as the game's models aren't.
import { IDENTITY, lightOf, place, point, rotate, times } from './math.js';
import { shapeOf } from './primitives.js';
import { turn } from './values.js';

const LIGHTS = new Set(['OpaqueLight', 'TransparentLight']), MOST = 6000, MOST_CORNERS = 400000, ONE = [1, 1, 1], NOWHERE = [0, 0, 0, 0];

const goneOf = environment => environment.filter(e => !e.geometry && !e.duplicate && (e.active === false || [e.position, e.localPosition].some(p => p?.some?.(v => Math.abs(v) > 500)) || e.scale?.some?.(v => Math.abs(v) < 1e-3)));

/** Whether a map stands alone: it takes the whole scenery of the game away, or much of it to build its own. */
export function isBare(environment) {
  const gone = goneOf(environment);
  return gone.length >= 5 && environment.some(e => e.geometry) || gone.some(e => /^[\W]*(\w*environment)?[\W]*$/i.test(e.id ?? '') || /^\w+Environment\.\[\d+\]Environment$/.test(e.id ?? ''));
}

// What the pieces of an environment are called in the game. Kinds as server/arcviewer/environments.py has them
const NAMES = { small: ['SmallTrackLaneRing(Clone)', 'TrackLaneRing(Clone)', 'LightsTrackLaneRing(Clone)', 'Panels4TrackLaneRing(Clone)', 'PairLaserTrackLaneRing(Clone)', 'PanelLightTrackLaneRing(Clone)'], big: ['BigTrackLaneRing(Clone)', 'BigCenterLightTrackLaneRing(Clone)'],
  turning: ['RotatingLasersPair'], back: ['FrontLights'], bottom: ['DoubleColorLaser', 'BottomPairLasers'], neon: ['NeonTubeL', 'NeonTubeR', 'NeonTube', 'GlowLineL', 'GlowLineR'], windows: ['Window'], lasers: ['Laser'], track: ['TrackConstruction', 'TrackMirror'], side: ['BackColumns', 'Construction', 'MainStructure'], player: ['PlayersPlace'] };
const RINGS = new Set(['small', 'big']), PLACES = 50;

/** The kinds of the game's own pieces that a map takes away. Its names for them can hold places in the scene, which aren't known here, so each is tried. */
export function hiddenKinds(environment, name) {
  const gone = new Set(), own = String(name ?? 'DefaultEnvironment');
  const tests = [...new Map(goneOf(environment).filter(e => typeof e.id === 'string' && e.id).map(e => [`${e.lookupMethod}\n${e.id}`, e])).values()].slice(0, 500).map(({ id, lookupMethod: how }) => {
    if (how === 'Regex') { try { const r = new RegExp(id); return path => r.test(path); } catch { return () => false; } }
    return how === 'Contains' ? path => path.includes(id) : how === 'StartsWith' ? path => path.startsWith(id) : how === 'EndsWith' ? path => path.endsWith(id) : path => path === id;
  });
  if (!tests.length) return gone;
  for (const [kind, names] of Object.entries(NAMES)) {
    const ring = RINGS.has(kind), found = Array.from({ length: PLACES }, (_, n) => names.some(called => { const path = ring ? `GameCore.[${n}]${called}` : `${own}.[0]Environment.[${n}]${called}`; return tests.some(t => t(path)); })).filter(Boolean).length;
    // One ring of many can go without the others
    if (found >= (ring ? 8 : 1)) gone.add(kind);
  }
  return gone;
}

/** Its shapes, with materials looked up by name. */
export function piecesOf(custom) {
  const materials = custom.materials ?? {}, made = [];
  for (const e of custom.environment ?? []) {
    if (!e?.geometry || e.active === false || made.length >= MOST) continue;
    const given = typeof e.geometry.material === 'string' ? materials[e.geometry.material] : e.geometry.material, material = given ?? {}, part = e.components?.ILightWithId ?? {};
    const list = v => Array.isArray(v) && v.length >= 3 && v.every(Number.isFinite) ? v : null;
    made.push({ type: e.geometry.type, shader: material.shader ?? 'Standard', color: list(material.color) ?? [1, 1, 1, 1], tint: material.track, lit: LIGHTS.has(material.shader), light: part.type ?? 0, id: part.lightID ?? e.lightID,
      position: list(e.position) ?? list(e.localPosition) ?? [0, 0, 0], rotation: turn(list(e.rotation) ?? list(e.localRotation) ?? [0, 0, 0]), scale: list(e.scale) ?? ONE, tracks: [e.track ?? []].flat() });
  }
  return made;
}

export class Scenery {
  constructor(shapes, custom, events, lights) {
    Object.assign(this, { shapes, events });
    this.moving = [];
    const still = new Map(), kinds = this.kinds = new Map();
    let corners = 0;
    for (const piece of piecesOf(custom)) {
      const shape = kinds.get(piece.type) ?? shapeOf(piece.type);
      if (!shape) continue;
      kinds.set(piece.type, shape);
      if (piece.lit) piece.line = lights.lineOf(piece.light, piece.id);
      const count = shape.attributes.get('in_POSITION0').data.length / 3;
      // What never changes is drawn all at once
      if (!piece.lit && !piece.tint && !piece.tracks.length && corners + count < MOST_CORNERS) { corners += count; const key = piece.color.join(); if (!still.has(key)) still.set(key, []); still.get(key).push(piece); }
      else this.moving.push(piece);
    }
    this.still = [...still.values()].map(list => ({ color: this.#dull(list[0].color), mesh: this.#join(list) }));
    this.meshes = new Map([...kinds].map(([type]) => [type, this.#join([{ type, position: [0, 0, 0], rotation: [0, 0, 0, 1], scale: ONE }])]));
    this.empty = !this.still.length && !this.moving.length;
  }

  #dull(color) { const [r, g, b] = lightOf(color); return [r * .7, g * .7, b * .7, 0]; }

  #join(pieces) {
    const points = [], normals = [], indices = [];
    for (const { type, position, rotation, scale } of pieces) {
      const { attributes, indices: faces } = this.kinds.get(type), from = points.length / 3, p = attributes.get('in_POSITION0').data, n = attributes.get('in_NORMAL0').data, matrix = place(position, rotation, scale), flipped = scale[0] * scale[1] * scale[2] < 0;
      for (let i = 0; i < p.length; i += 3) { points.push(...point(matrix, [p[i], p[i + 1], p[i + 2]])); normals.push(...rotate(rotation, [0, 1, 2].map(k => n[i + k] / (scale[k] || 1e-6)))); }
      for (let i = 0; i < faces.length; i += 3) indices.push(from + faces[i], from + faces[i + (flipped ? 2 : 1)], from + faces[i + (flipped ? 1 : 2)]);
    }
    return this.shapes.model({ points, normals, faces: indices });
  }

  add(painter, time, beat, calm, lights) {
    const { shapes, events } = this, { tracks } = events;
    const put = (material, mesh, matrix, own) => painter.put({ material, mesh, part: { start: 0, count: mesh.count }, matrix, order: 0, far: matrix[14], own: new Map(own) });
    const solid = color => [['_Color', color], ['_CutPlane', NOWHERE], ['_Shine', [.15, .1, 0, 0]], ['_Cutout', 0]];
    painter.tracks = [];
    for (const { mesh, color } of this.still) put(shapes.body, mesh, IDENTITY, solid(color));
    for (const piece of this.moving) {
      const { position, rotation, scale } = piece;
      painter.tracks = piece.tracks;
      const matrix = piece.tracks.length ? events.placed(piece.tracks, beat, { position, rotation, scale }) : piece.matrix ??= place(position, rotation, scale), mesh = this.meshes.get(piece.type);
      if (!matrix) continue;
      const own = piece.tint ? tracks.value(piece.tint, 'color', beat) ?? piece.color : piece.color;
      if (!piece.lit) { put(shapes.body, mesh, matrix, solid(this.#dull(own))); continue; }
      // Without events of its own it keeps the colour of its material
      const shown = piece.line.length ? lights.show(piece.line, time, calm) : [...own.slice(0, 3), Math.min(own[3] ?? 1, calm ? .5 : 1.5)];
      if (!shown) { if (piece.shader === 'OpaqueLight') put(shapes.body, mesh, matrix, solid([0, 0, 0, 0])); continue; }
      const [r, g, b] = lightOf(shown), power = Math.min(shown[3], 1.6);
      if (piece.shader === 'OpaqueLight') put(shapes.flat, mesh, matrix, [['_Color', [r * power * 1.3, g * power * 1.3, b * power * 1.3, Math.min(1, power)]]]);
      else put(shapes.shine, mesh, matrix, [['_Color', [r * power * 1.3, g * power * 1.3, b * power * 1.3, Math.min(1, power)]]]);
    }
  }
}
