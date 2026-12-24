// What Chroma maps build out of plain shapes: cubes, spheres and planes with materials, tracks and lights of their own.
// Of the game's own scenery, halloween.js has pieces for maps that move those around.
import { halloweenGround, halloweenOf, halloweenShape } from './halloween.js';
import { IDENTITY, lightOf, place, point, rotate, times } from './math.js';
import { shapeOf } from './primitives.js';
import { turn } from './values.js';

const LIGHTS = new Set(['OpaqueLight', 'TransparentLight']), MOST = 6000, MOST_CORNERS = 400000, SHEETS = 10, ONE = [1, 1, 1], NOWHERE = [0, 0, 0, 0];

/** How bright a light is drawn. A map can make it weaker or stronger than its events say, but not brighter than full light by that. */
const powerOf = (shown, strength) => Math.min(shown[3] * strength, strength > 1 ? Math.max(1, Math.min(shown[3], 1.6)) : 1.6 * strength);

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
    made.push({ type: e.geometry.type, shader: material.shader ?? 'Standard', color: list(material.color) ?? [1, 1, 1, 1], tint: material.track, lit: LIGHTS.has(material.shader), light: part.type ?? 0, id: part.lightID ?? e.lightID, strength: e.components?.TubeBloomPrePassLight?.colorAlphaMultiplier ?? 1,
      position: list(e.position) ?? list(e.localPosition) ?? [0, 0, 0], rotation: turn(list(e.rotation) ?? list(e.localRotation) ?? [0, 0, 0]), scale: list(e.scale) ?? ONE, tracks: [e.track ?? []].flat() });
  }
  return made;
}

export class Scenery {
  /** own: the name of the game's scenery the map stands in and moves around, or null. */
  constructor(shapes, custom, events, lights, own = null) {
    Object.assign(this, { shapes, events });
    this.moving = [];
    const still = new Map(), kinds = this.kinds = new Map();
    let corners = 0;
    const halloween = /^Halloween(Environment)?$/.test(own ?? '');
    for (const piece of [...piecesOf(custom), ...halloween ? halloweenOf(custom.environment) : []]) {
      const shape = kinds.get(piece.type) ?? shapeOf(piece.type) ?? halloweenShape(piece.type);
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
    this.ground = halloween && !this.empty ? halloweenGround(custom.environment) : null;
    // The colour of the air comes from the map's sky: the biggest of its lights
    const wide = p => p.scale[0] * Math.max(p.scale[1], p.scale[2]);
    this.sky = this.ground ? this.moving.filter(p => p.lit && wide(p) > 1e4).sort((a, b) => wide(b) - wide(a))[0] : null;
    if (this.ground) {
      // A sky is light only, so the ground may not go on behind it
      const [, y, z] = this.sky?.position ?? [0, 0, 3000], up = this.sky ? rotate(this.sky.rotation, [0, 1, 0]) : [0, 0, 1], meets = Math.abs(up[2]) > .05 ? z - up[1] * (this.ground.mist[1] - y) / up[2] : z;
      this.reach = meets > 30 ? Math.min(meets, 3000) : 3000;
    }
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

  /** What a light of the map shows now: a colour with its strength, or null. */
  #shown({ line, color, quiet, strength }, time, calm, lights) {
    // Without events of its own it keeps the colour of its material
    const shown = line.length ? lights.show(line, time, calm) : quiet ? null : [...color.slice(0, 3), Math.min(color[3] ?? 1, calm ? .5 : 1.5)];
    return shown && strength > 0 ? shown : null;
  }

  add(painter, time, beat, calm, lights) {
    const { shapes, events } = this, { tracks } = events;
    const put = (material, mesh, matrix, own) => painter.put({ material, mesh, part: { start: 0, count: mesh.count }, matrix, order: 0, far: matrix[14], own: new Map(own) });
    const solid = color => [['_Color', color], ['_CutPlane', NOWHERE], ['_Shine', [.15, .1, 0, 0]], ['_Cutout', 0]];
    painter.tracks = [];
    if (this.ground) {
      const { ground, mist: [low, high], color } = this.ground, sky = this.sky && this.#shown(this.sky, time, calm, lights), [r, g, b] = sky ? lightOf(sky).map(v => v * powerOf(sky, this.sky.strength) * 1.3) : [.006, .006, .01];
      const flat = (y, thick) => place([0, y - thick / 2, 0], [0, 0, 0, 1], [this.reach * 2, thick, this.reach * 2]);
      put(shapes.body, shapes.unit, flat(ground, .1), solid(this.#dull(color)));
      // Where the ground ends, the mist has nothing behind it but the sky, which would shine through
      for (const [x, z] of [[0, 1], [0, -1], [1, 0], [-1, 0]]) put(shapes.flat, shapes.unit, place([x * this.reach, (ground + high) / 2, z * this.reach], [0, 0, 0, 1], [x ? .1 : this.reach * 2, high - ground, z ? .1 : this.reach * 2]), [['_Color', [r, g, b, 0]], ['_Cutout', 0]]);
      // Thin sheets over each other: what stands in the mist fades away in it bit by bit
      for (let i = 0; i < SHEETS; i++) put(shapes.veil, shapes.unit, flat(low + (high - low) * (i + 1) / SHEETS, .001), [['_Color', [r, g, b, .28]], ['_Cutout', 0]]);
    }
    for (const { mesh, color } of this.still) put(shapes.body, mesh, IDENTITY, solid(color));
    for (const piece of this.moving) {
      const { position, rotation, scale } = piece;
      painter.tracks = piece.tracks;
      const matrix = piece.tracks.length ? events.placed(piece.tracks, beat, { position, rotation, scale }) : piece.matrix ??= place(position, rotation, scale), mesh = this.meshes.get(piece.type);
      if (!matrix) continue;
      const own = piece.tint ? tracks.value(piece.tint, 'color', beat) ?? piece.color : piece.color;
      if (!piece.lit) { put(shapes.body, mesh, matrix, solid(this.#dull(own))); continue; }
      const shown = this.#shown(piece, time, calm, lights);
      if (!shown) { if (piece.shader === 'OpaqueLight') put(shapes.body, mesh, matrix, solid([0, 0, 0, 0])); continue; }
      const [r, g, b] = lightOf(shown), power = powerOf(shown, piece.strength);
      if (piece.shader === 'OpaqueLight') put(shapes.flat, mesh, matrix, [['_Color', [r * power * 1.3, g * power * 1.3, b * power * 1.3, Math.min(1, power)]]]);
      else put(shapes.shine, mesh, matrix, [['_Color', [r * power * 1.3, g * power * 1.3, b * power * 1.3, Math.min(1, power)]]]);
    }
  }
}
