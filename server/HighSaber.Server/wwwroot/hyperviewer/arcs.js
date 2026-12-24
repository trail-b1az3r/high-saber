// Arcs: the curve from one note to the next, the two strips that cross along it, and the streaks that run through them.
// The shape and the shader follow BeatLeader-Replayer's (bsr-game/src/objects/arcs and bsr-engine/src/shaders/objects/arc.wgsl, GPL 3.0),
// which follows the game. The picture of the streaks is made here.

import { KEPT, program } from './shapes.js';

const HALF = .225, PULL = 2.5, ASIDE = 2.5, WAYS = [180, 0, -90, 90, -135, 135, -45, 45];
const minus = (a, b) => a.map((v, i) => v - b[i]), plus = (a, b, k = 1) => a.map((v, i) => v + b[i] * k), dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], unit = a => { const l = Math.hypot(...a); return l > 1e-5 ? a.map(v => v / l) : [0, 0, 0]; };

/**
 * The curve, as one or two bends of four points each. from, to: where the notes are cut, [x, y]. long: how far apart they are.
 * way, tway: the ways they are cut, and angle, tangle what is added to those. m, tm: how far it swings out. mid: 1 or 2 for one that goes around.
 */
export function curve({ from, to, long, way, tway, angle = 0, tangle = 0, m = 1, tm = 1, mid = 0, lane = false, head: first = true, tail: last = true }) {
  const turn = (w, more) => ((WAYS[w] ?? 0) + more) * Math.PI / 180, out = (w, more) => { const a = turn(w, more); return [Math.sin(a), -Math.cos(a), 0]; }, pull = (w, more) => WAYS[w] === undefined ? [0, 0, 0] : plus(out(w, more), [0, 0, -1e-5]);
  // It begins where the first saber leaves its note, and ends where the last one comes in
  const a = plus([...from, HALF], out(way, angle), first ? HALF : HALF * .1), b = plus([...to, long + HALF], out(tway, tangle), last ? -HALF : -HALF * .1);
  const one = plus(a, pull(way, angle), PULL * m), two = plus(b, pull(tway, tangle), -PULL * tm), apart = Math.abs((WAYS[way] ?? 0) - (WAYS[tway] ?? 0)) % 180;
  if (!(mid === 1 || mid === 2) || !lane || apart > .01) return [[a, one, two, b]];
  const h = out(way, angle), s = mid === 1 ? -1 : 1, middle = plus(plus(a, b).map(v => v / 2), [-h[1] * s, h[0] * s, 0], ASIDE);
  const reach = (k, by) => (Math.abs(one[k] - middle[k]) + Math.abs(two[k] - middle[k])) * by, side = k => Math.abs(one[k] - two[k]) < 1e-6 ? 0 : reach(k, .25) * (one[k] < two[k] ? -1 : 1), bend = [side(0), side(1), -reach(2, .15)];
  return [[a, one, plus(middle, bend), middle], [middle, plus(middle, bend, -1), two, b]];
}

/** Evenly spaced places along the curve, with the two ways the strips lie there: { at, flat, up, t } and how long it is. */
export function along(bends, pieces) {
  const spot = ([a, b, c, d], t) => { const u = 1 - t; return a.map((_, i) => a[i] * u ** 3 + 3 * b[i] * u * u * t + 3 * c[i] * u * t * t + d[i] * t ** 3); };
  const heading = ([a, b, c, d], t) => { const u = 1 - t; return unit(a.map((_, i) => 3 * (b[i] - a[i]) * u * u + 6 * (c[i] - b[i]) * u * t + 3 * (d[i] - c[i]) * t * t)); };
  // First closely, to know how far along everything is
  const fine = 200, marks = [{ far: 0, bend: 0, t: 0 }];
  let last = spot(bends[0], 0), far = 0;
  bends.forEach((b, bend) => { for (let i = 1; i <= fine; i++) { const p = spot(b, i / fine); far += Math.hypot(...minus(p, last)); last = p; marks.push({ far, bend, t: i / fine }); } });
  const back = [0, 0, -1], points = [];
  let k = 1, axis = back;
  for (let i = 0; i <= pieces; i++) {
    const want = far * i / pieces;
    while (k < marks.length - 1 && marks[k].far < want) k++;
    const q = marks[k], p = marks[k - 1], start = p.bend === q.bend ? p.t : 0, t = start + (q.t - start) * Math.min(1, Math.max(0, (want - p.far) / (q.far - p.far || 1))), at = spot(bends[q.bend], t);
    let ahead = heading(bends[q.bend], t);
    if (!points.length) { if (!Math.hypot(...ahead)) ahead = [0, 0, 1]; points.push({ at, ahead, flat: unit(cross(back, ahead)), t: 0 }); continue; }
    // The strips turn no more than the curve does (double reflection)
    const before = points.at(-1), step = minus(before.at, at), long = dot(step, step) || 1;
    if (!Math.hypot(...ahead)) ahead = before.ahead;
    const r = plus(axis, step, -2 / long * dot(step, axis)), w = plus(before.ahead, step, -2 / long * dot(step, before.ahead)), v = minus(ahead, w), c = dot(v, v);
    axis = c > 1e-12 ? plus(r, v, -2 / c * dot(v, r)) : r;
    const flat = unit(cross(axis, ahead));
    points.push({ at, ahead, flat: Math.hypot(...flat) ? flat : [0, 1, 0], t: i / pieces });
  }
  // and end as they would lie at the last note
  if (!Math.hypot(...points[0].flat)) points[0].flat = points[1].flat;
  const end = points.at(-1), target = unit(cross(back, end.ahead)), angle = Math.hypot(...target) ? Math.acos(Math.max(-1, Math.min(1, dot(end.flat, target)))) * (points[0].at[0] < end.at[0] ? -1 : 1) : 0;
  for (const p of points) {
    const a = angle * p.t, n = p.flat, x = cross(p.ahead, n), d = dot(p.ahead, n) * (1 - Math.cos(a));
    p.flat = n.map((v, i) => v * Math.cos(a) + x[i] * Math.sin(a) + p.ahead[i] * d);
    p.up = cross(p.flat, p.ahead);
  }
  return { points, long: far };
}

// Made when it is first needed, as shapes.js uses this file too
const source = () => program(['vec2 vs_TEXCOORD0', 'vec2 vs_TEXCOORD1'], `
  vec3 at = in_POSITION0.xyz, saber = _Saber.xyz;
  float along = in_TEXCOORD0.x, side = in_TEXCOORD0.y * 2.0 - 1.0, late = max(_Flight.x - at.z / _Flight.y, 0.0), halfway = _Flight.z * _Flight.y;
  // The hand that cut the first note pulls it along
  float ahead = max(at.z - saber.z, 0.0), pull = (1.0 - ahead / max(_Flight.w - saber.z, 1.0)) * (1.0 - min(ahead, halfway) / halfway) * clamp(saber.z / _Flight.y / 0.25, 0.0, 1.0);
  pull = pull * pull * _Saber.w;
  // Each part of it jumps as a note there would
  float away = 1.0 - late / _Flight.z;
  at.y -= mix(_Rise.x, _Rise.y, clamp(at.z / _Flight.w, 0.0, 1.0)) * away * away;
  if (_Rise.w > 0.5) {
    float y = clamp((at.y - 0.15) / 4.275 + 0.1666667, 0.0, 1.0), x = clamp((at.x + 2.5) / 7.5 + 0.1666667, 0.0, 1.0);
    at.y = y * y * (3.0 - 2.0 * y) * 2.85 + 0.15;
    at.x = x * x * (3.0 - 2.0 * x) * 5.0 - 2.5;
  }
  at = mix(at, saber, pull);
  // It ends where notes are cut
  float left = (_Flight.z - late) * _Flight.y, wide = clamp(left * 4.0 + 2.0, 0.0, 1.0) * 0.15;
  at += in_NORMAL0 * side * wide;
  vec3 gap = (at - saber) / 0.5;
  float near = _Saber.w > 0.0 ? clamp(dot(gap, gap), 0.0, 1.0) : 1.0, first = clamp(along * _Rise.z / _Ends.x, 0.0, 1.0), last = clamp((1.0 - along) * _Rise.z / _Ends.y, 0.0, 1.0);
  vs_TEXCOORD1 = vec2(in_TEXCOORD0.y, near * near * first * first * last * last * clamp(late / (_Flight.z * 0.5), 0.0, 1.0) * clamp(left * 4.0, 0.0, 1.0) * _Ends.w);
  vs_TEXCOORD0 = vec2(along * _Rise.z * 0.1, (1.0 - in_TEXCOORD0.y) * 6.0 * wide) + vec2(_Ends.z + _Run.x, _Run.y);
  gl_Position = seen(world(at));`, `uniform vec4 _Color;
uniform sampler2D _Streaks;
uniform float _Realistic;
${KEPT}
void main() {
  float edge = 1.0 - abs(vs_TEXCOORD1.x * 2.0 - 1.0), much = edge * edge * texture(_Streaks, vs_TEXCOORD0).r * vs_TEXCOORD1.y * _Color.a;
  // White where it is strongest
  SV_Target0 = vec4(kept(min(_Color.rgb * much + vec3(much * much), vec3(1.0))), 0.0);
}`).replace('in vec4 in_POSITION0;', `uniform vec4 _Saber;
uniform vec4 _Flight;
uniform vec4 _Rise;
uniform vec4 _Ends;
uniform vec4 _Run;
in vec4 in_POSITION0;`);

/** Mist that can be repeated, one list of bytes for each size. It is drawn thirty times as long as wide, which makes streaks of it. */
export function mist(size = 256) {
  const value = (x, y, n) => { const v = Math.sin((x % n) * 127.1 + (y % n) * 311.7 + n * 74.7) * 43758.5453; return v - Math.floor(v); }, smooth = t => t * t * (3 - 2 * t);
  let now = new Float32Array(size * size);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    let sum = 0, all = 0;
    for (let n = 4, k = 1; n <= 64; n *= 2, k *= .6) {
      const u = x / size * n, v = y / size * n, i = Math.floor(u), j = Math.floor(v), a = smooth(u - i), b = smooth(v - j);
      sum += k * ((value(i, j, n) * (1 - a) + value(i + 1, j, n) * a) * (1 - b) + (value(i, j + 1, n) * (1 - a) + value(i + 1, j + 1, n) * a) * b);
      all += k;
    }
    now[y * size + x] = smooth(Math.max(0, Math.min(1, (sum / all - .25) / .5)));
  }
  const levels = [];
  for (let s = size; ; s /= 2) {
    const bytes = new Uint8Array(s * s * 4).fill(255);
    now.forEach((v, i) => bytes.fill(Math.round(v * 255), i * 4, i * 4 + 3));
    levels.push(bytes);
    if (s === 1) return levels;
    const next = new Float32Array(s * s / 4);
    for (let y = 0; y < s / 2; y++) for (let x = 0; x < s / 2; x++) next[y * s / 2 + x] = (now[2 * y * s + 2 * x] + now[2 * y * s + 2 * x + 1] + now[(2 * y + 1) * s + 2 * x] + now[(2 * y + 1) * s + 2 * x + 1]) / 4;
    now = next;
  }
}

/** What arcs are drawn with: light that is added, and that doesn't glow around itself. */
export function ribbon(shapes) {
  const streaks = shapes.gpu.texture({ width: 256, height: 256, levels: mist(256) });
  return { ...shapes.paint(shapes.gpu.program(source()), { blend: [1, 1, 0, 1, 0, 0], mask: 15, test: 4, write: false, cull: 0, offset: [0, 0], stencil: null }, 3100), get: name => name === '_Streaks' ? streaks : undefined };
}

/** The mesh of one arc: two strips along the curve, one across the other. */
export function strips(gpu, { points }) {
  const at = new Float32Array(points.length * 12), lies = new Float32Array(points.length * 12), spots = new Float32Array(points.length * 8), indices = [];
  points.forEach((p, i) => [p.flat, p.flat, p.up, p.up].forEach((way, k) => { at.set(p.at, (i * 4 + k) * 3); lies.set(way, (i * 4 + k) * 3); spots.set([p.t, k % 2], (i * 4 + k) * 2); }));
  for (let i = 0; i + 1 < points.length; i++) for (const k of [0, 2]) { const a = i * 4 + k; indices.push(a, a + 4, a + 1, a + 1, a + 4, a + 5); }
  return gpu.mesh({ attributes: new Map([['in_POSITION0', { size: 3, data: at }], ['in_NORMAL0', { size: 3, data: lies }], ['in_TEXCOORD0', { size: 2, data: spots }]]), indices: new Uint32Array(indices) });
}

/** How bright it is, from half at its first note to one and a half at its last. When the first note was missed it goes out for a moment. */
export function strength({ since, half, lasts, missed = null, alone = false }) {
  const t = Math.max(0, Math.min(1, since / lasts)), first = lasts < half ? 1 : .5, back = Math.max(.1, lasts - 1.3);
  let on = 1;
  if (alone) on = Math.max(0, Math.min(1, since / back));
  else if (missed !== null && missed >= 0) on = missed < .3 ? (1 - missed / .3) ** 2 : missed < 1.3 ? 0 : Math.min(1, (missed - 1.3) / back);
  return (first + (1.5 - first) * t) * on;
}
