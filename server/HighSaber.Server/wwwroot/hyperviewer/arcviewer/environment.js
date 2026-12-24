// ArcViewer's environments, played on HyperViewer. GPL 3.0, see LICENSE and SOURCE.txt here.
// The rules for rings, lasers, fog and light follow its RingManager, LightEvents, Bloomfog and the shaders in Shaders/Environment.
import { inverse, lens, lightOf, place, times, viewFrom, volume } from '../math.js';
import { turn } from '../values.js';
import { program, SOLID } from '../shapes.js';

// Newer ones that ArcViewer hasn't built get the one they came from
const LIKE = { CrabRave: 'Monstercat', Monstercat2: 'Monstercat', Dragons2: 'Dragons', Panic2: 'Panic', LinkinPark2: 'LinkinPark', Multiplayer: 'Origins' }, KNOWN = ['Default', 'Origins', 'Triangle', 'Nice', 'BigMirror', 'Dragons', 'KDA', 'Monstercat', 'Panic', 'Timbaland', 'FitBeat', 'LinkinPark', 'Kaleidoscope'];
/** Which of the environments stands for a map's. */
export function environmentFor(name) {
  const plain = String(name ?? '').replace(/Environment$/, ''), as = LIKE[plain] ?? plain;
  return KNOWN.includes(as) ? as : 'Default';
}

const ONE = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1], EMISSION = 6.5, WIDER = 20, ADDS = { ...SOLID, blend: [5, 1, 1, 1, 0, 0], write: false };
const whole = m => [m[0], m[1], m[2], 0, m[3], m[4], m[5], 0, m[6], m[7], m[8], 0, m[9], m[10], m[11], 1];
/** Always the same for the same moment, so a replay looks the same each time. */
export const chance = (a, b = 0) => { const v = Math.sin(a * 127.1 + b * 311.7 + 17.3) * 43758.5453; return v - Math.floor(v); };
const lastAt = (list, time, of = e => e.t) => { let low = 0, high = list.length; while (low < high) { const m = low + high >> 1; if (of(list[m]) <= time) low = m + 1; else high = m; } return low - 1; };
const between = (a, b, t) => a + (b - a) * t, done = (since, speed) => 1 - 2 ** -(since * speed * 2);

/** Every turn of the rings, with where it begins and ends. rules: { speed, amount, prop, most, angle, step } */
export function ringTurns(events, rules) {
  const made = [];
  events.forEach((e, i) => {
    const last = made.at(-1), p = last ? done(e.t - last.t, last.speed) : 0, turned = e.rotation ?? rules.amount, back = (e.direction ?? (chance(i, 1) >= .5 ? 1 : 0)) === 1;
    made.push({ t: e.t, speed: e.speed ?? rules.speed, prop: e.prop || (e.prop === 0 ? 1e-4 : rules.prop), from: last ? between(last.from, last.to, p) : rules.angle, fromStep: last ? between(last.fromStep, last.step, p) : rules.step,
      to: (last ? last.to : rules.angle) + (back ? -turned : turned), step: e.step ?? between(-rules.most, rules.most, chance(i, 2)) });
  });
  return made;
}
export function ringAngle(turns, rules, ring, time) {
  // One ring after the other is reached
  for (let i = lastAt(turns, time); i >= 0; i--) {
    const e = turns[i], since = time - e.t - ring / 60 / e.prop;
    if (since < 0) continue;
    const p = done(since, e.speed);
    return between(e.from, e.to, p) + between(e.fromStep, e.step, p) * ring;
  }
  return rules.angle + rules.step * ring;
}

// Where the player stands: ArcViewer has it in its main scene, the same for every environment
const lying = (x, z, wide, long) => ({ on: -1, shape: 'quad', m: [wide, 0, 0, 0, 0, long, 0, -1, 0, x, .001, z], look: 'Laser', always: [1, 1, 1, .5] });
const STAND = [{ on: -1, shape: 'cube', m: [3, 0, 0, 0, .05, 0, 0, 0, 2, 0, -.025, 0], look: 'Platform' }, lying(-1.49, 0, .02, 2), lying(1.49, 0, .02, 2), lying(0, .99, 3, .02), lying(0, -.99, 3, .02)];

/** How far the rings are apart. Every event changes between far and near, or says it. */
export function ringZooms(events, rules) {
  const made = [];
  let far = Boolean(rules.StartRingZoomParity);
  const stepNow = (e, t) => between(e.from, e.to, done(t - e.t, e.speed)), size = () => far ? rules.FarZoomStep : rules.CloseZoomStep, first = size();
  for (const e of events) { const last = made.at(-1), from = last ? stepNow(last, e.t) : first; far = !far; made.push({ t: e.t, speed: e.speed ?? rules.ZoomSpeed, from, to: e.step ?? size() }); }
  return time => { const e = made[lastAt(made, time)]; return e ? stepNow(e, time) : first; };
}

/** How the lasers of both sides turn. An event of both sides at the same time gives them the same start. */
export function laserSpins(left, right, rules) {
  const count = Math.max(1, rules.RotatingLaserCount), at = (e, i, time) => { const s = e.starts[i % e.starts.length]; return s.from + (s.back ? -1 : 1) * e.speed * (time - e.t); };
  const spins = (events, side, other) => {
    const made = [];
    events.forEach((e, n) => {
      const last = made.at(-1), same = side && e.value !== 0 && !e.lock ? other.find(o => Math.abs(o.t - e.t) < .001 && o.value !== 0 && (o.direction ?? -1) === (e.direction ?? -1)) : null, all = chance(n, 3 + side), one = chance(n, 5 + side) >= .5;
      made.push({ t: e.t, value: e.value, direction: e.direction, speed: (e.speed ?? e.value) * 20, starts: same && same.starts || Array.from({ length: count }, (_, i) => {
        const back = e.direction === undefined || e.direction === null || e.direction < 0 ? rules.RandomizeRotatingLasers ? chance(n * 31 + i, 7 + side) >= .5 : one : e.direction === 1;
        const from = e.lock ? last ? at(last, i, e.t) : 0 : e.value > 0 ? rules.RandomizeRotatingLasers ? chance(n * 31 + i, 11 + side) * 360 : all * 360 + rules.RotatingLaserStep * (back ? -1 : 1) * i : 0;
        return { from, back };
      }) });
    });
    return made;
  };
  const one = spins(left, 0), two = spins(right, 1, one);
  // tunnel: { step, way } of lasers that turn side by side, while the rings say so or they stand still
  return (side, index, time, tunnel = null, together = false) => {
    const list = side ? two : one, e = list[lastAt(list, time)];
    if (!e) return tunnel ? tunnel.step * index : 0;
    return tunnel && (together || e.speed < 1e-4) ? e.starts[0].from + tunnel.step * index + tunnel.way * e.speed * (time - e.t) : at(e, index, time);
  };
}

// ---- what the shaders share ----
const FOG = `uniform vec3 _WorldSpaceCameraPos;
uniform vec4 _Fog;
uniform vec4 _FogMore;
uniform vec4 _FogRatio;
uniform sampler2D _Bloomfog;
vec3 fogged(vec2 at) { return textureLod(_Bloomfog, (clamp(at, 0.0, 1.0) - 0.5) * _FogRatio.x + 0.5, 0.0).rgb; }
float foggy(vec3 p) {
  vec3 d = p - _WorldSpaceCameraPos;
  float up = clamp((p.y * _FogMore.w + _FogMore.z - _Fog.z - _Fog.w) / _Fog.z, 0.0, 1.0);
  float near = 1.0 / (max(max(dot(d, d) - _FogMore.x, 0.0) * _FogMore.y - _Fog.y, 0.0) * _Fog.x + 1.0);
  return 1.0 - (3.0 - 2.0 * up) * up * up * near;
}
`;
const FROM = 'vec4 w = world(in_POSITION0.xyz); vs_TEXCOORD1 = w.xyz; gl_Position = seen(w); vs_TEXCOORD2 = gl_Position;', PASSED = ['vec3 vs_TEXCOORD1', 'vec4 vs_TEXCOORD2'];
const LASER = program([...PASSED, 'vec2 vs_TEXCOORD0'], FROM + ' vs_TEXCOORD0 = in_TEXCOORD0;', FOG + `uniform vec4 _LaserColor;
uniform float _Pictured;
uniform sampler2D _MainTex;
void main() {
  vec4 c = _LaserColor;
  if (_Pictured > 0.5) { vec4 t = texture(_MainTex, vs_TEXCOORD0); c *= vec4(pow(t.rgb, vec3(2.2)), t.a); }
  float f = foggy(vs_TEXCOORD1);
  SV_Target0 = vec4(mix(c.rgb, fogged(vs_TEXCOORD2.xy / vs_TEXCOORD2.w * 0.5 + 0.5), f), c.a * (1.0 - f));
}`);
const GLOW = program([], 'gl_Position = seen(world(in_POSITION0.xyz));', 'uniform vec4 _LaserColor;\nvoid main() { SV_Target0 = _LaserColor; }');
const PLATFORM = program([...PASSED, 'vec3 vs_NORMAL0', 'vec2 vs_TEXCOORD0', 'vec3 vs_TEXCOORD3', 'vec3 vs_TEXCOORD4'], FROM + `
  mat3 m = mat3(hlslcc_mtx4x4unity_ObjectToWorld[0].xyz, hlslcc_mtx4x4unity_ObjectToWorld[1].xyz, hlslcc_mtx4x4unity_ObjectToWorld[2].xyz);
  vs_NORMAL0 = m * in_NORMAL0; vs_TEXCOORD0 = in_TEXCOORD0; vs_TEXCOORD3 = m[0]; vs_TEXCOORD4 = -m[1];`, FOG + `uniform vec4 hlslcc_mtx4x4unity_MatrixV[4];
uniform vec4 _LaserColor;
uniform vec4 _Look;
uniform vec4 _Far;
uniform vec4 _PicturePlace;
uniform vec4 _BumpPlace;
uniform vec4 _GlossPlace;
uniform vec4 _Has;
uniform vec4 _Sky;
uniform vec4 _Ground;
uniform vec4 _LaserColors[15];
uniform vec4 _LaserOrigins[15];
uniform vec4 _LaserDirections[15];
uniform vec4 _LaserFalloffs[15];
uniform vec4 _DarkOrigins[3];
uniform vec4 _DarkDirections[3];
uniform vec4 _DarkFalloffs[3];
uniform sampler2D _MainTex;
uniform sampler2D _Bump;
uniform sampler2D _Gloss;
uniform sampler2D _Mirror;
uniform vec4 _MirrorPlace;
float reached(vec3 v, vec3 origin, vec3 way, vec4 falloff) {
  vec3 to = v - origin, on = way * clamp(dot(to, way), -falloff.x, falloff.x);
  float d = max(length(on - to), 0.001), f = d / falloff.z;
  return 1.0 / max(falloff.y + d / falloff.w + f * f, 1e-5);
}
void main() {
  vec3 to = _WorldSpaceCameraPos - vs_TEXCOORD1, n = normalize(vs_NORMAL0);
  float away = length(to);
  if (_Has.y > 0.5) {
    vec3 b = mix(texture(_Bump, vs_TEXCOORD0 * _BumpPlace.xy + _BumpPlace.zw).xyz * 2.0 - 1.0, vec3(0.0, 0.0, 1.0), clamp(away / _Far.y, 0.001, 1.0));
    n = normalize(normalize(vs_TEXCOORD3) * b.x + normalize(vs_TEXCOORD4) * b.y + n * b.z);
  }
  vec3 c = vec3(0.0);
  if (_Has.w > 0.5) {
    for (int i = 0; i < 15; i++) if (_LaserColors[i].a > 0.0001) c += _LaserColors[i].rgb * _LaserColors[i].a * reached(vs_TEXCOORD1, _LaserOrigins[i].xyz, _LaserDirections[i].xyz, _LaserFalloffs[i]);
    for (int i = 0; i < 3; i++) c *= 1.0 - clamp(_DarkOrigins[i].w * reached(vs_TEXCOORD1, _DarkOrigins[i].xyz, _DarkDirections[i].xyz, _DarkFalloffs[i]), 0.0, 1.0);
    c *= _Look.z;
  }
  // The lit fog around is what surfaces mirror, the more the flatter one looks at them
  vec2 screen = vs_TEXCOORD2.xy / vs_TEXCOORD2.w * 0.5 + 0.5, at = (screen - 0.5) * _FogRatio.x + 0.5;
  float flatly = dot(to / away, n), up = hlslcc_mtx4x4unity_MatrixV[0].y * n.x + hlslcc_mtx4x4unity_MatrixV[1].y * n.y + hlslcc_mtx4x4unity_MatrixV[2].y * n.z;
  float gloss = _Has.z > 0.5 ? texture(_Gloss, vs_TEXCOORD0 * _GlossPlace.xy + _GlossPlace.zw).r : 1.0;
  c += textureLod(_Bloomfog, vec2(at.x, at.y + up * flatly * 0.25), 0.0).rgb * _Look.y * max(1.0 - flatly, 0.0) * gloss;
  c += (_Sky.rgb * max(n.y, 0.0) + (_Sky.rgb + _Ground.rgb) * 0.5 * (1.0 - abs(n.y)) + _Ground.rgb * max(-n.y, 0.0)) * _Look.x;
  if (_Has.x > 0.5) c = mix(c * pow(texture(_MainTex, vs_TEXCOORD0 * _PicturePlace.xy + _PicturePlace.zw).rgb, vec3(2.2)), c, clamp(away / _Far.x, 0.001, 1.0));
  // The floor mirrors what stands on it: seen from below, the other way round (Stage), the clearer the flatter one looks
  float level = _MirrorPlace.z * step(0.9, normalize(vs_NORMAL0).y) * (1.0 - smoothstep(0.1, 0.3, abs(vs_TEXCOORD1.y - _MirrorPlace.w)));
  if (level > 0.0) {
    vec2 spot = vec2(1.0 - screen.x, screen.y) + (n.xz - normalize(vs_NORMAL0).xz) * 0.03, s = _MirrorPlace.xy;
    vec3 m = textureLod(_Mirror, spot, 0.0).rgb * 0.36 + (textureLod(_Mirror, spot + s * vec2(1.3, 0.6), 0.0).rgb + textureLod(_Mirror, spot + s * vec2(-1.3, -0.6), 0.0).rgb + textureLod(_Mirror, spot + s * vec2(-0.6, 1.3), 0.0).rgb + textureLod(_Mirror, spot + s * vec2(0.6, -1.3), 0.0).rgb) * 0.16;
    float slant = 1.0 - clamp(flatly, 0.0, 1.0);
    c = c * (1.0 - 0.5 * level) + min(m, vec3(4.0)) * level * (0.3 + 0.5 * slant * slant) * mix(0.6, 1.0, gloss);
  }
  c += _LaserColor.rgb * _LaserColor.a;
  float f = foggy(vs_TEXCOORD1);
  SV_Target0 = vec4(mix(c, fogged(screen), f), min(_LaserColor.a, 1.0) * (1.0 - f));
}`);
const sheetOf = body => program(['vec2 vs_TEXCOORD0'], 'vs_TEXCOORD0 = in_POSITION0.xy; gl_Position = vec4(in_POSITION0.xy * 2.0 - 1.0, 0.0, 1.0);', body);
const SKY = sheetOf(FOG + 'void main() { SV_Target0 = vec4(fogged(vs_TEXCOORD0), 0.0); }');
// What is lit in a picture that is wider than what is seen, fading towards its edges
const BEFORE = sheetOf(`uniform sampler2D _MainTex;
void main() {
  vec2 out_ = abs(vs_TEXCOORD0 - 0.5) * 2.0;
  SV_Target0 = vec4(min(texture(_MainTex, vs_TEXCOORD0).rgb, vec3(100.0)) * 5.0 * (1.0 - clamp((max(out_.x, out_.y) - 0.8) / 0.1, 0.0, 1.0)), 1.0);
}`);
const BLUR = sheetOf(`uniform vec4 _Step;
uniform sampler2D _MainTex;
void main() {
  vec3 c = vec3(0.0);
  for (int x = -2; x <= 2; x++) for (int y = -2; y <= 2; y++) c += textureLod(_MainTex, vs_TEXCOORD0 + vec2(float(x), float(y)) * _Step.xy, 0.0).rgb;
  SV_Target0 = vec4(c / 25.0, _Step.z);
}`);
const PASSES = 6, BLEND = 6.25, WHOLE = 3, TALL = 512, SHEET = { blend: null, mask: 15, test: 8, write: false, cull: 0, offset: [0, 0], stencil: null }, MIXED = { ...SHEET, blend: [5, 10, 5, 10, 0, 0] };

/** A picture with smaller and smaller copies of itself, so it stays calm far away. */
async function picture(gpu, name) {
  const read = await fetch(`arcviewer/environments/${name}.webp`).then(r => r.blob()).then(b => createImageBitmap(b, { premultiplyAlpha: 'none' })), levels = [];
  for (let w = read.width, h = read.height; ; w = Math.max(1, w >> 1), h = Math.max(1, h >> 1)) {
    const c = new OffscreenCanvas(w, h).getContext('2d');
    c.imageSmoothingQuality = 'high';
    // From the bottom row up
    c.scale(1, -1);
    c.drawImage(read, 0, -h, w, h);
    levels.push(new Uint8Array(c.getImageData(0, 0, w, h).data.buffer));
    if (w === 1 && h === 1) break;
  }
  return gpu.texture({ width: read.width, height: read.height, levels });
}

/** hidden: the kinds of pieces a map takes away. */
export async function loadEnvironment(gpu, shapes, name, lights, hidden = new Set()) {
  const json = file => fetch(`arcviewer/environments/${file}.json`).then(r => { if (!r.ok) throw new Error(`${file}: ${r.status}`); return r.json(); }), as = environmentFor(name);
  const [own, shared] = await Promise.all([json(as), json('shared')]), used = new Set(own.items.map(i => i.look)), names = new Set([...used].flatMap(l => ['picture', 'bump', 'gloss'].map(k => shared.looks[l][k]?.[0])).filter(Boolean));
  const pictures = new Map(await Promise.all([...names].map(async n => [n, await picture(gpu, n)])));
  own.items = own.items.filter(i => !hidden.has(i.is));
  if (hidden.has('turning')) delete own.spread;
  return new Environment(gpu, shapes, own, shared, pictures, lights, as, !hidden.has('player'));
}

const corners = [[-.5, -.5], [-.5, .5], [.5, .5], [.5, -.5]];
/** Unity's own cube and quad, which its scenes are mostly built of. */
function simple(name) {
  const made = { points: [], normals: [], spots: [], indices: [] }, side = (n, u, v) => { const at = made.points.length / 3; for (const [a, b] of corners) { made.points.push(...n.map((x, i) => x * .5 + u[i] * a + v[i] * b)); made.normals.push(...n); made.spots.push(a + .5, b + .5); } made.indices.push(at, at + 1, at + 2, at, at + 2, at + 3); };
  if (name === 'quad') { corners.forEach(([a, b]) => { made.points.push(a, b, 0); made.normals.push(0, 0, -1); made.spots.push(a + .5, b + .5); }); made.indices.push(0, 1, 2, 0, 2, 3); } else {
    side([0, 0, -1], [1, 0, 0], [0, 1, 0]); side([0, 0, 1], [-1, 0, 0], [0, 1, 0]); side([-1, 0, 0], [0, 0, -1], [0, 1, 0]);
    side([1, 0, 0], [0, 0, 1], [0, 1, 0]); side([0, 1, 0], [1, 0, 0], [0, 0, 1]); side([0, -1, 0], [1, 0, 0], [0, 0, -1]);
  }
  return made;
}

export class Environment {
  constructor(gpu, shapes, { frames, items, rules, spread = [], shade = [] }, { meshes, looks }, pictures, lights, name, stand = true) {
    Object.assign(this, { gpu, shapes, frames, rules, spread, shade, lights, looks, name });
    const programs = { LaserShader: LASER, TextureLaserShader: LASER, LaserGlowShader: GLOW, PlatformShader: PLATFORM, DiffusePlatformShader: PLATFORM };
    this.sky = shapes.paint(gpu.program(SKY), SHEET, 1000);
    [this.before, this.blur] = [BEFORE, BLUR].map(s => gpu.program(s));
    const paints = new Map(), known = new Map([['cube', simple('cube')], ['quad', simple('quad')]]);
    const paintOf = look => {
      if (!paints.has(look)) {
        const l = looks[look], solid = programs[l.shader] === PLATFORM, spot = (t, x) => t ? t.slice(1) : x, values = new Map([['_Look', [l.ambient, l.reflects, l.lit, 0]], ['_Far', [l.far, l.bumpFar, 0, 0]], ['_FogMore', [l.fogFrom, l.fogScale, l.fogUp, l.fogHeight]],
          ['_Has', [l.picture ? 1 : 0, l.bump ? 1 : 0, l.gloss ? 1 : 0, l.shader === 'DiffusePlatformShader' ? 1 : 0]], ['_PicturePlace', spot(l.picture, [1, 1, 0, 0])], ['_BumpPlace', spot(l.bump, [1, 1, 0, 0])], ['_GlossPlace', spot(l.gloss, [1, 1, 0, 0])], ['_Pictured', l.picture ? 1 : 0],
          ['_MainTex', pictures.get(l.picture?.[0])], ['_Bump', pictures.get(l.bump?.[0])], ['_Gloss', pictures.get(l.gloss?.[0])]]);
        paints.set(look, { ...shapes.paint(gpu.program(programs[l.shader]), solid ? SOLID : l.shader === 'TextureLaserShader' ? { ...ADDS, cull: 0 } : ADDS, solid ? 1500 : 2950), get: name => values.get(name) });
      }
      return paints.get(look);
    };
    // Everything that moves, looks and shines the same becomes one mesh
    const groups = new Map();
    for (const item of [...items, ...stand ? STAND : []]) {
      const l = looks[item.look], alone = l.bump ? groups.size : '', key = [item.on, item.look, item.light, item.always, item.glow, alone].join('|');
      if (!groups.has(key)) groups.set(key, { ...item, points: [], normals: [], spots: [], indices: [] });
      const to = groups.get(key), from = known.get(item.shape) ?? meshes[item.shape], m = alone === '' ? whole(item.m) : ONE, at = to.points.length / 3, back = inverse(Float32Array.from(m));
      if (alone !== '') to.own = whole(item.m);
      for (let i = 0; i < from.points.length; i += 3) {
        const [x, y, z] = from.points.slice(i, i + 3), [a, b, c] = from.normals.slice(i, i + 3), n = [0, 1, 2].map(k => a * back[k * 4] + b * back[k * 4 + 1] + c * back[k * 4 + 2]), long = Math.hypot(...n) || 1;
        for (let k = 0; k < 3; k++) { to.points.push(m[k] * x + m[k + 4] * y + m[k + 8] * z + m[k + 12]); to.normals.push(n[k] / long); }
        to.spots.push(...from.spots ? from.spots.slice(i / 3 * 2, i / 3 * 2 + 2) : [0, 0]);
      }
      const mirrored = volume(m) < 0;
      for (let i = 0; i < from.indices.length; i += 3) { const [a, b, c] = from.indices.slice(i, i + 3); to.indices.push(...mirrored ? [at + a, at + c, at + b] : [at + a, at + b, at + c]); }
    }
    this.parts = [...groups.values()].map(g => {
      const f = a => new Float32Array(a), mesh = gpu.mesh({ attributes: new Map([['in_POSITION0', { size: 3, data: f(g.points) }], ['in_NORMAL0', { size: 3, data: f(g.normals) }], ['in_TEXCOORD0', { size: 2, data: f(g.spots) }]]), indices: new Uint32Array(g.indices) });
      const middle = [0, 1, 2].map(k => { let low = Infinity, high = -Infinity; for (let i = k; i < g.points.length; i += 3) { low = Math.min(low, g.points[i]); high = Math.max(high, g.points[i]); } return (low + high) / 2; });
      return { on: g.on, light: g.light, always: g.always, glow: Boolean(g.glow), own: g.own, mesh, middle, material: paintOf(g.look), mult: looks[g.look].mult };
    });
    this.#events();
  }

  /** How high the floor lies that mirrors. */
  get floor() { return { KDA: -.35, Monstercat: -.15 }[this.name] ?? 0; }

  /** What the map has for rings, lasers and each light, by this environment's rules. */
  #events() {
    const { rules: r, lights } = this, of = type => lights.basics.filter(e => e.type === type);
    const turns = lights.turns, kinds = this.kinds = ['Small', 'Big'].map(k => ({ speed: r[k + 'RingRotationSpeed'], amount: r[k + 'RingRotationAmount'], prop: r[k + 'RingRotationProp'], most: r[k + 'RingMaxStep'], angle: r[k + 'RingStartAngle'], step: r[k + 'RingStartStep'] }));
    this.turns = kinds.map(k => ringTurns(turns, k));
    this.zoom = ringZooms(of(9), r);
    this.spin = laserSpins(of(12), of(13), r);
    this.lines = new Map();
    // Without a light show, a quiet light of its own
    this.still = lights.empty;
  }

  #lit(type, id, time, calm) {
    const key = type * 1000 + id;
    if (this.now.has(key)) return this.now.get(key);
    if (!this.lines.has(key)) {
      const line = this.still ? [{ t: -1, type, value: type === 0 || type === 4 ? 1 : type === 1 ? 5 : 0, f: 1 }] : this.lights.lineFor(type, id);
      // These two have their back lasers the other way round
      this.lines.set(key, type === 0 && /^(Dragons|FitBeat)$/.test(this.name) ? line.map(e => ({ ...e, value: e.value >= 1 && e.value <= 8 ? (e.value + 3) % 8 + 1 : e.value })) : line);
    }
    const c = this.lights.show(this.lines.get(key), time, calm), lit = c && [...lightOf(c).slice(0, 3), c[3]];
    this.now.set(key, lit);
    return lit;
  }

  /** Where everything is and how it shines at this moment. Comes first, before fog and add. */
  at(time, calm) {
    if (this.time === time && this.calm === calm) return;
    Object.assign(this, { time, calm, now: new Map() });
    const apart = this.zoom(time), quick = this.turns[0], odd = (lastAt(quick, time) + 1) % 2 === 1;
    this.where = [];
    for (const f of this.frames) {
      const position = [...f.at], turned = [...f.turned];
      if (f.zoom) position[2] = f.zoom[0] + apart * f.zoom[1];
      if (f.ring !== undefined) turned[2] = ringAngle(this.turns[f.big], this.kinds[f.big], f.ring, time) % 360;
      if (f.event !== undefined) turned[f.axis] = calm ? (f.step ?? 0) * f.index : this.lights.turned(f.event, f.index, this.rules.RotatingLaserCount || 4, time) ?? this.spin(f.event - 12, f.index, time, f.way ? f : null, odd);
      const own = times(whole(f.before), place(position, turn(turned), f.size));
      this.where.push(f.on < 0 ? own : times(this.where[f.on], own));
    }
  }

  #put(painter, part) {
    const lit = part.light ? this.#lit(part.light[0], part.light[1], this.time, this.calm) : part.always ?? null;
    if (part.glow && !lit || part.light && !lit && part.material.queue > 2500) return;
    const base = part.on < 0 ? ONE : this.where[part.on], matrix = Float32Array.from(part.own ? times(base, part.own) : base), [x, y, z] = part.middle, m = matrix, how = part.light ? (part.glow ? part.light[3] : part.light[2]) * part.mult : 1;
    const at = [m[0] * x + m[4] * y + m[8] * z + m[12], m[1] * x + m[5] * y + m[9] * z + m[13], m[2] * x + m[6] * y + m[10] * z + m[14]], far = at.reduce((sum, v, i) => sum + (v - painter.position[i]) * painter.forward[i], 0);
    painter.put({ material: part.material, part: { start: 0, count: part.mesh.count }, mesh: part.mesh, matrix, order: 0, far, own: new Map([['_LaserColor', lit ? [lit[0] * how, lit[1] * how, lit[2] * how, lit[3] * how * (part.glow || part.always ? 1 : EMISSION)] : [0, 0, 0, 0]]]) });
  }

  /** The light in the air: what shines, seen a little wider, and softened far around. For the sky, the fog and what mirrors them. */
  fog(stage, eye) {
    const { gpu } = this, { frame, painter } = stage, { width, height } = gpu.canvas, w = Math.max(64, Math.round(TALL * width / height));
    if (this.made?.width !== w) {
      this.made?.all.forEach(t => t.free());
      this.made = { width: w, all: [gpu.target(w, TALL), ...Array.from({ length: PASSES }, (_, i) => gpu.target(Math.max(1, w >> i + 1), TALL >> i + 1))] };
    }
    const [seen, ...soft] = this.made.all, angle = Math.max(30, Math.min(160, eye.angle + WIDER)), r = this.rules, sheet = (program, values, state = SHEET) => frame.draw(program, state, painter.sheet, 0, 6, name => values[name]);
    painter.camera({ position: eye.position, view: viewFrom(eye.position, eye.rotation), projection: lens(angle, width / height, stage.near, stage.far), width: w, height: TALL, near: stage.near, far: stage.far });
    painter.tracks = [];
    for (const part of this.parts) if (part.glow) this.#put(painter, part);
    painter.paint(() => {}, frame.pass(seen, [0, 0, 0, 1]));
    frame.pass(soft[0], [0, 0, 0, 1]);
    sheet(this.before, { _MainTex: seen.texture });
    const soften = (from, to, alpha) => sheet(this.blur, { _MainTex: from.texture, _Step: [1 / from.width, 1 / from.height, alpha, 0] }, alpha < 1 ? MIXED : SHEET);
    for (let i = 1; i < PASSES; i++) { frame.pass(soft[i], [0, 0, 0, 1]); soften(soft[i - 1], soft[i], 1); }
    for (let i = PASSES - 1; i > 0; i--) { frame.pass(soft[i - 1]); soften(soft[i], soft[i - 1], i <= WHOLE ? 1 : .5 ** (i / BLEND)); }
    const tan = a => Math.tan(a * Math.PI / 360), dim = c => { const most = Math.max(...c.slice(0, 3), 1e-6), least = Math.min(...c.slice(0, 3)); return lightOf(c.slice(0, 3).map(v => (most > least ? 1 - .8 * (most - v) / (most - least) : 1) * .2)); }, { colors } = this.lights;
    painter.globals.set('_Bloomfog', soft[0].texture).set('_FogRatio', [tan(eye.angle) / tan(angle), 0, 0, 0]).set('_Fog', [1 / r.FogAttenuation, r.FogOffset, r.FogHeight, r.FogStartY])
      .set('_Sky', [...dim(colors.envRight ?? [.19, .68, 1]).slice(0, 3), 1]).set('_Ground', [...dim(colors.envLeft ?? [.85, .085, .085]).slice(0, 3), 1]);
    if (this.spread.length) this.#spread(painter.globals);
  }

  /** The lasers that throw their light on walls, where an environment has that. */
  #spread(globals) {
    const lists = { _LaserColors: 60, _LaserOrigins: 60, _LaserDirections: 60, _LaserFalloffs: 60, _DarkOrigins: 12, _DarkDirections: 12, _DarkFalloffs: 12 };
    for (const name in lists) lists[name] = new Float32Array(lists[name]);
    const fill = (all, name, i, { on, m, as }) => {
      const at = on < 0 ? whole(m) : times(this.where[on], whole(m)), long = Math.hypot(at[4], at[5], at[6]) || 1;
      lists[`_${name}Origins`].set([at[12], at[13], at[14], name === 'Dark' ? as[0] : 0], i * 4);
      lists[`_${name}Directions`].set([at[4] / long, at[5] / long, at[6] / long, 0], i * 4);
      lists[`_${name}Falloffs`].set([long / 2, as[1], as[2], as[3]], i * 4);
    };
    this.spread.slice(0, 15).forEach((l, i) => { fill(lists, 'Laser', i, l); const c = this.#lit(l.as[4], l.as[5], this.time, this.calm); if (c) lists._LaserColors.set(c.map(v => v * l.as[0]), i * 4); });
    this.shade.slice(0, 3).forEach((l, i) => fill(lists, 'Dark', i, l));
    for (const name in lists) globals.set(name, lists[name]);
  }

  add(painter) {
    painter.put({ material: this.sky, part: { start: 0, count: 6 }, mesh: painter.sheet, matrix: Float32Array.from(ONE), order: -1, far: 1e6 });
    for (const part of this.parts) if (!part.glow) this.#put(painter, part);
  }
}
