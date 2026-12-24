// The pieces of the game's Halloween scenery, for maps that move them around to build something of their own.
// The game's models aren't here: these are made from plain shapes, as big as the gaps between them in such maps say.
import { place, point, rotate } from './math.js';
import { shapeOf } from './primitives.js';
import { turn } from './values.js';

const STONE = [.3, .28, .36], TOMB = [.27, .26, .32], DARK = [.1, .08, .12], EARTH = [.14, .13, .2];

/** One shape out of several: [name, place, turned, size] each. */
function joined(parts) {
  const points = [], normals = [], indices = [];
  for (const [name, at, way, size] of parts) {
    const { attributes, indices: faces } = shapeOf(name), p = attributes.get('in_POSITION0').data, n = attributes.get('in_NORMAL0').data, q = turn(way), matrix = place(at, q, size), from = points.length / 3;
    for (let i = 0; i < p.length; i += 3) { points.push(...point(matrix, [p[i], p[i + 1], p[i + 2]])); normals.push(...rotate(q, [0, 1, 2].map(k => n[i + k] / size[k]))); }
    for (const i of faces) indices.push(from + i);
  }
  return { attributes: new Map([['in_POSITION0', { size: 3, data: Float32Array.from(points) }], ['in_NORMAL0', { size: 3, data: Float32Array.from(normals) }]]), indices: Uint32Array.from(indices) };
}

const NONE = [0, 0, 0];
/** A bare tree. Which one it is decides how its branches grow. */
function tree(seed) {
  const parts = [], next = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  const grow = ([x, y], angle, long, thick, left) => {
    const a = angle * Math.PI / 180, end = [x - Math.sin(a) * long, y + Math.cos(a) * long];
    parts.push(['Cylinder', [(x + end[0]) / 2, (y + end[1]) / 2, 0], [0, 0, angle], [thick, long / 2 * 1.06, thick]]);
    if (left) for (const side of [-1, 1]) grow(end, angle + side * (18 + next() * 32), long * (.6 + next() * .2), thick * .62, left - 1);
  };
  grow([0, 0], next() * 16 - 8, 2.6, .7, 4);
  return joined(parts);
}

// Name in the game, how it is drawn, colour. Stones and fences lie down in the game's files: their z is up
const PIECES = [
  [/GroundStone( \(\d+\))?$/, 'Halloween stone', () => joined([['Cube', NONE, NONE, [.58, .35, .25]]]), STONE],
  [/(^|[^a-z])Fence( \(\d+\))?$/i, 'Halloween fence', () => joined([...[-.3, -.1, .1, .3].flatMap(x => [['Cube', [x, 0, .25], NONE, [.018, .035, .5]], ['Cube', [x, 0, .52], [0, 45, 0], [.022, .03, .022]]]), ...[.12, .4].map(z => ['Cube', [0, 0, z], NONE, [.78, .025, .025]])]), DARK],
  [/TombStone( \(\d+\))?$/, 'Halloween tombstone', () => joined([['Cube', [0, .35, 0], NONE, [.7, .7, .18]], ['Cylinder', [0, .7, 0], [90, 0, 0], [.7, .09, .7]]]), TOMB],
  [/Grave0?( \(\d+\))?$/, 'Halloween grave', () => joined([['Sphere', NONE, NONE, [.9, 1.8, .2]]]), EARTH],
  [/Grave1( \(\d+\))?$/, 'Halloween cross', () => joined([['Cube', [0, 0, .4], NONE, [.14, .14, .9]], ['Cube', [0, 0, .55], NONE, [.5, .14, .14]]]), TOMB],
  ...[1, 2, 3, 4, 5].map(n => [new RegExp(`Tree${n}( \\(\\d+\\))?$`), `Halloween tree ${n}`, () => tree(n * 7919), DARK]),
  [/Crow( \(\d+\))?$/, 'Halloween crow', () => joined([['Sphere', [0, .12, 0], [35, 0, 0], [.13, .15, .3]], ['Sphere', [0, .24, .1], NONE, [.1, .1, .11]], ['Cube', [0, .23, .18], NONE, [.02, .02, .09]], ['Cube', [0, .05, -.17], [35, 0, 0], [.07, .015, .16]]]), DARK],
  [/ZombieHand( \(\d+\))?$/, 'Halloween hand', () => joined([['Cylinder', [0, .2, 0], NONE, [.09, .22, .09]], ['Cube', [0, .46, 0], NONE, [.13, .13, .05]], ...[-.05, -.017, .017, .05].map((x, i) => ['Cube', [x * 1.25, .58, .02], [18, 0, -x * 300], [.024, .15, .024]])]), [.2, .26, .2]],
];
const MOON = /Moon\$?$/, LASER = /\[[01]\]Base([LR])$/, plain = id => String(id ?? '').replace(/\$$/, '').replace(/\\/g, '');
const shapes = new Map([...PIECES.map(([, type, make]) => [type, make]), ['Halloween moon', () => joined([['Cylinder', NONE, [90, 0, 0], [1.9, .02, 1.9]]])], ['Halloween laser', () => joined([['Cube', [0, 50, 0], NONE, [.12, 100, .12]]])]]), made = new Map();

/** The shape with one of the names halloweenOf gives, or null. */
export function halloweenShape(type) {
  if (!made.has(type) && shapes.has(type)) made.set(type, shapes.get(type)());
  return made.get(type) ?? null;
}

const three = v => Array.isArray(v) && v.length >= 3 && v.every(Number.isFinite) ? v : null;

/** What a map puts somewhere, in the form of scenery.js's pieces. Where the rest stands is only known to the game. */
export function halloweenOf(environment) {
  const pieces = [];
  for (const e of environment ?? []) {
    const position = three(e?.position) ?? three(e?.localPosition);
    if (!e || e.geometry || e.active === false || !position) continue;
    const id = plain(e.id), laser = LASER.exec(id), moon = MOON.test(id), kind = laser || moon ? null : PIECES.find(([name]) => name.test(id));
    if (!laser && !moon && !kind) continue;
    const light = e.components?.ILightWithId ?? {}, given = three(e.rotation) ?? three(e.localRotation);
    pieces.push({ type: kind?.[1] ?? (moon ? 'Halloween moon' : 'Halloween laser'), shader: moon || laser ? 'TransparentLight' : 'Standard', color: kind?.[3] ?? [1, .96, .85, 1], tint: undefined, lit: !kind, light: light.type ?? (moon ? 1 : laser?.[1] === 'L' ? 2 : 3), id: light.lightID, strength: e.components?.TubeBloomPrePassLight?.colorAlphaMultiplier ?? 1,
      // The game's lasers lean outwards where a map doesn't turn them itself. Without any event for them, they are off
      quiet: Boolean(laser), position, rotation: turn(given ?? (laser ? [0, 0, laser[1] === 'L' ? 45 : -45] : NONE)), scale: three(e.scale) ?? [1, 1, 1], tracks: [e.track ?? []].flat() });
  }
  return pieces;
}

/** The ground and the mist over it: how high the ground is, and between which heights the mist gets thinner. */
export function halloweenGround(environment) {
  let ground = -1.5, mist = [-2, -.6];
  for (const e of environment ?? []) {
    if (!e || e.geometry || e.duplicate) continue;
    const id = plain(e.id), fog = e.components?.BloomFogEnvironment;
    if (/(^|[\].])Ground$/.test(id)) { if (e.active === false) return null; ground = three(e.position)?.[1] ?? ground; }
    if (fog) { const from = fog.startY ?? mist[0]; mist = [from, from + (fog.height ?? mist[1] - mist[0])]; }
  }
  return { ground, mist, color: EARTH };
}
