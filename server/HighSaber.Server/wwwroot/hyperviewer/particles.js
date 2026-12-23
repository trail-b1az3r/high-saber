// Unity's particle systems, as a map's bundle has them. Each particle follows from the time alone: when it was sent out, from where,
// how fast, and its own random numbers. So any moment can be shown at once, and the same moment always looks the same.

import { lightOf } from './math.js';

// ---- numbers that change over time ----

/** A value of an AnimationCurve: Unity's Hermite curve between keys. */
function curveAt(keys, t) {
  if (!keys.length) return 0;
  if (t <= keys[0].time) return keys[0].value;
  const last = keys[keys.length - 1];
  if (t >= last.time) return last.value;
  let i = 1;
  while (keys[i].time < t) i++;
  const a = keys[i - 1], b = keys[i], span = b.time - a.time, s = span > 0 ? (t - a.time) / span : 0, s2 = s * s, s3 = s2 * s;
  const m0 = Number.isFinite(a.outSlope) ? a.outSlope * span : 0, m1 = Number.isFinite(b.inSlope) ? b.inSlope * span : 0;
  if (!Number.isFinite(a.outSlope) || !Number.isFinite(b.inSlope)) return a.value;
  return (2 * s3 - 3 * s2 + 1) * a.value + (s3 - 2 * s2 + s) * m0 + (-2 * s3 + 3 * s2) * b.value + (s3 - s2) * m1;
}

/** A MinMaxCurve at t from 0 to 1, with a random number for the ones that pick between two. */
function value(c, t, random) {
  if (!c) return 0;
  switch (c.minMaxState) {
    case 1: return c.scalar * curveAt(c.maxCurve.m_Curve, t);
    case 2: { const a = curveAt(c.minCurve.m_Curve, t), b = curveAt(c.maxCurve.m_Curve, t); return c.scalar * (a + (b - a) * random); }
    case 3: return c.minScalar + (c.scalar - c.minScalar) * random;
    default: return c.scalar;
  }
}

/** The highest a MinMaxCurve can be, for knowing how long particles last. */
function most(c) {
  if (!c) return 0;
  if (c.minMaxState === 3) return Math.max(c.scalar, c.minScalar);
  if (c.minMaxState === 1 || c.minMaxState === 2) return c.scalar * Math.max(0, ...c.maxCurve.m_Curve.map(k => k.value), ...(c.minCurve?.m_Curve ?? []).map(k => k.value));
  return c.scalar;
}

function gradientAt(g, t) {
  const color = [1, 1, 1], keys = n => Array.from({ length: n }, (_, i) => i);
  const nc = g.m_NumColorKeys || 1, na = g.m_NumAlphaKeys || 1, step = g.m_Mode === 1;
  const find = (n, time) => { const ts = keys(n).map(i => g[time + i] / 65535); let i = 0; while (i < n - 1 && ts[i + 1] < t) i++; return { i, ts }; };
  const c = find(nc, 'ctime');
  if (nc === 1 || t <= c.ts[0]) [0, 1, 2].forEach(k => { color[k] = g.key0['rgb'[k]]; });
  else if (c.i >= nc - 1) [0, 1, 2].forEach(k => { color[k] = g['key' + (nc - 1)]['rgb'[k]]; });
  else { const a = g['key' + c.i], b = g['key' + (c.i + 1)], f = step ? 0 : (t - c.ts[c.i]) / ((c.ts[c.i + 1] - c.ts[c.i]) || 1); [0, 1, 2].forEach(k => { const n = 'rgb'[k]; color[k] = a[n] + (b[n] - a[n]) * f; }); }
  const al = find(na, 'atime');
  let alpha;
  if (na === 1 || t <= al.ts[0]) alpha = g.key0.a;
  else if (al.i >= na - 1) alpha = g['key' + (na - 1)].a;
  else { const a = g['key' + al.i].a, b = g['key' + (al.i + 1)].a, f = step ? 0 : (t - al.ts[al.i]) / ((al.ts[al.i + 1] - al.ts[al.i]) || 1); alpha = a + (b - a) * f; }
  return [color[0], color[1], color[2], alpha];
}

/** A MinMaxGradient. */
function colorOf(g, t, random) {
  if (!g) return [1, 1, 1, 1];
  const c = x => [x.r, x.g, x.b, x.a], mix = (a, b) => a.map((v, i) => v + (b[i] - v) * random);
  switch (g.minMaxState) {
    case 1: return gradientAt(g.maxGradient, t);
    case 2: return mix(c(g.minColor), c(g.maxColor));
    case 3: return mix(gradientAt(g.minGradient, t), gradientAt(g.maxGradient, t));
    case 4: return gradientAt(g.maxGradient, random);
    default: return c(g.maxColor);
  }
}

// ---- random numbers that are the same every time ----

function hash(a, b, c) {
  let h = Math.imul(a ^ 0x9e3779b9, 0x85ebca6b) ^ Math.imul(b + 0x7f4a7c15, 0xc2b2ae35) ^ Math.imul(c + 0x165667b1, 0x27d4eb2f);
  h ^= h >>> 15; h = Math.imul(h, 0x2c1b3c6d); h ^= h >>> 12; h = Math.imul(h, 0x297a2d39); h ^= h >>> 15;
  return (h >>> 0) / 4294967296;
}

// ---- small maths ----

const DEG = Math.PI / 180;
/** Unity's Euler angles in degrees, Z then X then Y, as a 3×3 matrix by columns. */
function euler(x, y, z) {
  const [cx, sx, cy, sy, cz, sz] = [Math.cos(x), Math.sin(x), Math.cos(y), Math.sin(y), Math.cos(z), Math.sin(z)];
  return [cy * cz + sy * sx * sz, cx * sz, -sy * cz + cy * sx * sz, -cy * sz + sy * sx * cz, cx * cz, sy * sz + cy * sx * cz, sy * cx, -sx, cy * cx];
}
const apply = (m, [x, y, z]) => [m[0] * x + m[3] * y + m[6] * z, m[1] * x + m[4] * y + m[7] * z, m[2] * x + m[5] * y + m[8] * z];
const norm = v => { const l = Math.hypot(...v) || 1; return v.map(x => x / l); };
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

// The parts a shader can ask for per vertex, by Unity's number for each, and how many floats each takes
const STREAM_SIZE = { 4: 2, 5: 2, 6: 2, 7: 2, 8: 1, 9: 1, 10: 3, 11: 1, 12: 1, 13: 2, 14: 3, 15: 1, 16: 3, 17: 1, 18: 3, 19: 3, 20: 1, 21: 1, 22: 1, 23: 1, 24: 2, 25: 3, 26: 4, 27: 1, 28: 2, 29: 3, 30: 4, 31: 1, 32: 2, 33: 3, 34: 4, 35: 1, 36: 2, 37: 3, 38: 4 };
const MOST = 4000;

export class Emitter {
  /** system: the ParticleSystem; renderer: its ParticleSystemRenderer; meshes: for drawing particles as meshes, already read. */
  constructor(system, renderer, meshes, gpu) {
    Object.assign(this, { system, renderer, meshes, gpu });
    const s = system, i = s.InitialModule;
    this.seed = s.autoRandomSeed ? 12345 : s.randomSeed >>> 0;
    this.duration = Math.max(.001, s.lengthInSec);
    this.longest = Math.max(.001, most(i.startLifetime));
    this.local = s.moveWithTransform === 0;
    this.most = Math.min(MOST, i.maxNumParticles || MOST);
    const streams = renderer.m_UseCustomVertexStreams && renderer.m_VertexStreams?.length ? [...renderer.m_VertexStreams] : [0, 1, 3, 4];
    this.extra = streams.filter(v => v >= 4);
    this.width = this.extra.reduce((sum, v) => sum + (STREAM_SIZE[v] ?? 0), 0);
    this.linear = renderer.m_ApplyActiveColorSpace !== false;
    this.capacity = 0;
  }

  /** Every particle alive at this age of the system: { id, born, age, life, random(n) }. */
  #alive(t) {
    const s = this.system, e = s.EmissionModule, list = [], seed = this.seed;
    if (!e?.enabled) return list;
    const loops = s.looping, d = this.duration, first = loops ? Math.max(0, Math.floor((t - this.longest) / d)) : 0, last = loops ? Math.floor(t / d) : 0;
    const add = (cycle, kind, k, born) => {
      const r = n => hash(seed + cycle * 7919, kind * 1000003 + k, n), life = value(s.InitialModule.startLifetime, (born % d) / d, r(1));
      const age = t - born;
      if (age >= 0 && age < life && list.length < this.most) list.push({ id: cycle * 1e6 + kind * 1e5 + k, born, age, life, r });
    };
    for (let cycle = first; cycle <= last && list.length < this.most; cycle++) {
      const start = cycle * d;
      // Bursts
      e.m_Bursts?.forEach((b, n) => {
        const repeats = b.cycleCount === 0 ? Math.ceil(d / Math.max(b.repeatInterval, .01)) : b.cycleCount;
        for (let k = 0; k < repeats; k++) {
          const at = b.time + k * b.repeatInterval;
          if (at > d) break;
          if (b.probability < 1 && hash(seed + cycle, n * 31 + k, 99) > b.probability) continue;
          const count = Math.round(value(b.countCurve, at / d, hash(seed + cycle, n * 31 + k, 98)));
          for (let j = 0; j < count; j++) add(cycle, 1 + n, k * 1000 + j, start + at);
        }
      });
      // A steady rate: one particle every 1/rate seconds, the rate taken where the loop is
      const end = Math.min(d, t - start);
      for (let at = 0, k = 0; at < end && k < 20000;) {
        const rate = value(e.rateOverTime, at / d, .5);
        if (rate <= 0) { at += d / 64; continue; }
        if (t - (start + at) < this.longest) add(cycle, 0, k, start + at);
        at += 1 / rate; k++;
      }
    }
    return list;
  }

  /** Where a particle starts and where it goes, in the system's own space. */
  #start(p) {
    const sh = this.system.ShapeModule, r = p.r;
    let at = [0, 0, 0], dir = [0, 0, 1];
    if (sh?.enabled) {
      const radius = sh.radius?.value ?? 1, inner = 1 - (sh.radiusThickness ?? 1), spread = () => inner >= 1 ? 1 : Math.sqrt(inner * inner + (1 - inner * inner) * r(11));
      const arc = (sh.arc?.value ?? 360) * DEG * r(12);
      const sphere = () => { const z = 1 - 2 * r(13), a = r(14) * 2 * Math.PI, s = Math.sqrt(1 - z * z); return [s * Math.cos(a), s * Math.sin(a), z]; };
      switch (sh.type) {
        case 0: case 1: case 2: case 3: {
          dir = sphere();
          if (sh.type >= 2) dir[2] = Math.abs(dir[2]);
          at = dir.map(v => v * radius * (inner >= 1 ? 1 : Math.cbrt(inner ** 3 + (1 - inner ** 3) * r(11))));
          break;
        }
        case 4: case 7: case 8: case 9: {
          const f = spread(), x = Math.cos(arc) * f, y = Math.sin(arc) * f, angle = (sh.angle ?? 0) * DEG;
          at = [x * radius, y * radius, 0];
          dir = norm([x * Math.sin(angle), y * Math.sin(angle), Math.cos(angle)]);
          if (sh.type >= 8) at = at.map((v, i) => v + dir[i] * (sh.length ?? 0) * r(15));
          break;
        }
        case 5: case 15: case 16: at = [r(11) - .5, r(12) - .5, r(13) - .5]; break;
        case 10: case 11: { const f = sh.type === 11 ? 1 : spread(); at = [Math.cos(arc) * f * radius, Math.sin(arc) * f * radius, 0]; dir = norm([Math.cos(arc), Math.sin(arc), 0]); break; }
        case 12: at = [(r(11) - .5) * 2 * radius, 0, 0]; dir = [0, 1, 0]; break;
        case 18: at = [r(11) - .5, r(12) - .5, 0]; break;
        case 17: { const a = arc, b = r(13) * 2 * Math.PI, d = sh.donutRadius ?? .2, c = [Math.cos(a) * radius, Math.sin(a) * radius, 0]; at = [c[0] + Math.cos(a) * Math.cos(b) * d, c[1] + Math.sin(a) * Math.cos(b) * d, Math.sin(b) * d]; dir = norm(at.map((v, i) => v - c[i])); break; }
        default: break;
      }
      if (sh.randomDirectionAmount) { const s = sphere(); dir = norm(dir.map((v, i) => v + (s[i] - v) * sh.randomDirectionAmount)); }
      if (sh.sphericalDirectionAmount) { const s = norm(at); dir = norm(dir.map((v, i) => v + (s[i] - v) * sh.sphericalDirectionAmount)); }
      const turn = euler(sh.m_Rotation.x * DEG, sh.m_Rotation.y * DEG, sh.m_Rotation.z * DEG), sc = [sh.m_Scale.x, sh.m_Scale.y, sh.m_Scale.z];
      at = apply(turn, at.map((v, i) => v * sc[i])).map((v, i) => v + [sh.m_Position.x, sh.m_Position.y, sh.m_Position.z][i]);
      dir = norm(apply(turn, dir));
    }
    return { at, dir };
  }

  /** The particles as a mesh in the world. Null when there are none. camera: the Painter, matrix: the system's place. */
  build(age, matrix, painter) {
    const s = this.system, i = s.InitialModule, t = (age - value(s.startDelay, 0, .5)) * (s.simulationSpeed || 1);
    if (t < 0 || !i?.enabled) return null;
    const alive = this.#alive(t);
    if (!alive.length) return null;
    const ren = this.renderer, mode = ren.m_RenderMode, mesh = mode === 4 ? this.meshes[0] : null;
    if (mode === 5 || (mode === 4 && !mesh)) return null;
    // A quad, or the particle's mesh
    const corners = mesh ? null : [[-.5, -.5], [.5, -.5], [.5, .5], [-.5, .5]], uvs = mesh ? mesh.attributes.get('in_TEXCOORD0')?.data : null, each = mesh ? mesh.attributes.get('in_POSITION0').data.length / 3 : 4;
    const shape = mesh ? mesh.attributes.get('in_POSITION0').data : null, normals = mesh ? mesh.attributes.get('in_NORMAL0')?.data : null, tri = mesh ? mesh.indices.subarray(mesh.parts[0].start, mesh.parts[0].start + mesh.parts[0].count) : [0, 1, 2, 0, 2, 3];
    const needed = alive.length * each;
    this.#room(needed, alive.length * tri.length);
    const P = this.points, N = this.normals, C = this.colors, X = this.extras, view = painter.globals.get('unity_MatrixV');
    const right = [view[0], view[4], view[8]], up = [view[1], view[5], view[9]], back = [view[2], view[6], view[10]];
    const m = matrix, toWorld = v => [m[0] * v[0] + m[4] * v[1] + m[8] * v[2] + m[12], m[1] * v[0] + m[5] * v[1] + m[9] * v[2] + m[13], m[2] * v[0] + m[6] * v[1] + m[10] * v[2] + m[14]];
    const turnWorld = v => [m[0] * v[0] + m[4] * v[1] + m[8] * v[2], m[1] * v[0] + m[5] * v[1] + m[9] * v[2], m[2] * v[0] + m[6] * v[1] + m[10] * v[2]];
    const g = -9.81 * value(i.gravityModifier, 0, .5), V = s.VelocityModule, Sz = s.SizeModule, Co = s.ColorModule, Ro = s.RotationModule, UV = s.UVModule;
    // Furthest first, so that see-through particles lay over each other the right way
    const placed = alive.map(p => {
      const { at, dir } = this.#start(p), speed = value(i.startSpeed, (p.born % this.duration) / this.duration, p.r(2)), a = p.age, k = a / p.life;
      let pos = at.map((v, n) => v + dir[n] * speed * a);
      let vel = dir.map(v => v * speed);
      if (V?.enabled) {
        // A few steps along the curve are enough to see the way it goes
        const steps = V.x.minMaxState === 0 && V.y.minMaxState === 0 && V.z.minMaxState === 0 ? 1 : 8, add = [0, 0, 0];
        for (let j = 0; j < steps; j++) { const f = (j + .5) / steps * k; ['x', 'y', 'z'].forEach((c, n) => { add[n] += value(V[c], f, p.r(20 + n)) * a / steps; }); }
        pos = pos.map((v, n) => v + add[n]);
        vel = vel.map((v, n) => v + value(V['xyz'[n]], k, p.r(20 + n)));
      }
      let world = this.local ? toWorld(pos) : toWorld(pos);
      world[1] += .5 * g * a * a;
      const wvel = turnWorld(vel);
      wvel[1] += g * a;
      let size = value(i.startSize, 0, p.r(3)), sy = i.size3D ? value(i.startSizeY, 0, p.r(3)) : size, sz = i.size3D ? value(i.startSizeZ, 0, p.r(3)) : size;
      if (Sz?.enabled) { const f = value(Sz.curve, k, p.r(4)); size *= f; sy *= Sz.separateAxes ? value(Sz.y, k, p.r(4)) : f; sz *= Sz.separateAxes ? value(Sz.z, k, p.r(4)) : f; }
      let roll = value(i.startRotation, 0, p.r(5)), rx = i.rotation3D ? value(i.startRotationX, 0, p.r(5)) : 0, ry = i.rotation3D ? value(i.startRotationY, 0, p.r(5)) : 0;
      if (i.randomizeRotationDirection && p.r(6) < i.randomizeRotationDirection) roll = -roll;
      if (Ro?.enabled) roll += value(Ro.curve, k, p.r(7)) * a;
      let color = colorOf(i.startColor, k, p.r(8));
      if (Co?.enabled) { const o = colorOf(Co.gradient, k, p.r(9)); color = color.map((v, n) => v * o[n]); }
      const far = (world[0] - painter.position[0]) * painter.forward[0] + (world[1] - painter.position[1]) * painter.forward[1] + (world[2] - painter.position[2]) * painter.forward[2];
      return { p, world, wvel, size, sy, sz, roll, rx, ry, color, k, far };
    }).sort((a, b) => b.far - a.far);
    const scale = Math.cbrt(Math.abs(m[0] * (m[5] * m[10] - m[6] * m[9]) - m[4] * (m[1] * m[10] - m[2] * m[9]) + m[8] * (m[1] * m[6] - m[2] * m[5]))) || 1;
    let v = 0, w = 0;
    for (const q of placed) {
      // The particle's own axes
      let ax, ay, az;
      const align = ren.m_RenderAlignment;
      if (mode === 2) { ax = [1, 0, 0]; ay = [0, 0, 1]; az = [0, 1, 0]; }
      else if (mode === 3) { az = norm([back[0], 0, back[2]]); ax = norm(cross([0, 1, 0], az)); ay = [0, 1, 0]; }
      else if (mode === 1) { const d = norm(q.wvel); az = back; ay = d; ax = norm(cross(ay, az)); }
      else if (align === 1) { ax = [1, 0, 0]; ay = [0, 1, 0]; az = [0, 0, 1]; }
      else if (align === 2) { ax = norm(turnWorld([1, 0, 0])); ay = norm(turnWorld([0, 1, 0])); az = norm(turnWorld([0, 0, 1])); }
      else if (align === 3) { az = norm(painter.position.map((c, n) => c - q.world[n])); ax = norm(cross(up, az)); ay = cross(az, ax); }
      else { ax = right; ay = up; az = back; }
      // Turned about the particle's z, then for 3D also about x and y
      const c = Math.cos(-q.roll), sn = Math.sin(-q.roll), rx = ax.map((x, n) => x * c + ay[n] * sn), ry = ay.map((y, n) => y * c - ax[n] * sn);
      let turn = [rx, ry, az];
      if (q.rx || q.ry) { const e = euler(q.rx, q.ry, 0), b = [rx, ry, az]; turn = [0, 1, 2].map(col => [0, 1, 2].map(n => b[0][n] * e[col * 3] + b[1][n] * e[col * 3 + 1] + b[2][n] * e[col * 3 + 2])); }
      const stretch = mode === 1 ? (ren.m_LengthScale ?? 2) + Math.hypot(...q.wvel) * (ren.m_VelocityScale ?? 0) : 1, sizes = [q.size * scale, q.sy * scale * stretch, q.sz * scale];
      const pivot = [ren.m_Pivot?.x ?? 0, ren.m_Pivot?.y ?? 0, ren.m_Pivot?.z ?? 0];
      const color = this.linear ? lightOf(q.color) : q.color;
      // The sheet of pictures a particle may play through
      let frame = [1, 1, 0, 0];
      if (UV?.enabled && UV.mode === 0 && UV.tilesX * UV.tilesY > 1) {
        const tiles = UV.animationType === 1 ? UV.tilesX : UV.tilesX * UV.tilesY, f = Math.floor((value(UV.frameOverTime, q.k, q.p.r(10)) * (UV.cycles || 1) % 1) * tiles + value(UV.startFrame, 0, q.p.r(10))) % tiles;
        const row = UV.animationType === 1 ? (UV.rowMode === 1 ? Math.floor(q.p.r(16) * UV.tilesY) : UV.rowIndex) : Math.floor(f / UV.tilesX), col = UV.animationType === 1 ? f : f % UV.tilesX;
        frame = [1 / UV.tilesX, 1 / UV.tilesY, col / UV.tilesX, 1 - (row + 1) / UV.tilesY];
      }
      for (let j = 0; j < each; j++) {
        const local = mesh ? [shape[j * 3], shape[j * 3 + 1], shape[j * 3 + 2]] : [corners[j][0], corners[j][1], 0];
        const l = local.map((x, n) => (x + pivot[n]) * sizes[n]);
        for (let n = 0; n < 3; n++) P[(v + j) * 3 + n] = q.world[n] + turn[0][n] * l[0] + turn[1][n] * l[1] + turn[2][n] * l[2];
        const nl = normals ? [normals[j * 3], normals[j * 3 + 1], normals[j * 3 + 2]] : [0, 0, 1];
        for (let n = 0; n < 3; n++) N[(v + j) * 3 + n] = turn[0][n] * nl[0] + turn[1][n] * nl[1] + turn[2][n] * nl[2];
        C.set(color, (v + j) * 4);
        const uv = mesh ? (uvs ? [uvs[j * 2], uvs[j * 2 + 1]] : [0, 0]) : [corners[j][0] + .5, corners[j][1] + .5];
        // The other parts the shader asks for, one after another across TEXCOORD0, 1 and on
        const out = [];
        for (const sv of this.extra) {
          if (sv === 4) out.push(uv[0] * frame[0] + frame[2], uv[1] * frame[1] + frame[3]);
          else if (sv === 10) out.push(...q.world);
          else if (sv === 14) out.push(...sizes);
          else if (sv === 13) out.push(sizes[0], sizes[1]);
          else if (sv === 12) out.push(sizes[0]);
          else if (sv === 15) out.push(q.roll);
          else if (sv === 19) out.push(...q.wvel);
          else if (sv === 20) out.push(Math.hypot(...q.wvel));
          else if (sv === 21) out.push(q.k);
          else if (sv === 22) out.push(1 / q.p.life);
          else if (sv >= 23 && sv <= 30) { const n = (sv - 23) % 4 + 1; for (let r = 0; r < n; r++) out.push(q.p.r(40 + r)); }
          else for (let r = 0; r < (STREAM_SIZE[sv] ?? 0); r++) out.push(0);
        }
        X.set(out.slice(0, this.width), (v + j) * this.stride);
      }
      for (const index of tri) this.indices[w++] = v + index;
      v += each;
    }
    this.#spread();
    this.gpu.move(this.mesh, this.attributes, this.indices);
    return { mesh: this.mesh, count: w };
  }

  /** Room on the GPU for this many corners and indices. It grows, and never shrinks. */
  #room(vertices, indices) {
    if (vertices <= this.capacity && indices <= this.indices.length) return;
    this.mesh?.free();
    this.capacity = Math.max(vertices, this.capacity * 2, 64);
    this.stride = Math.ceil(Math.max(this.width, 2) / 4) * 4;
    this.points = new Float32Array(this.capacity * 3);
    this.normals = new Float32Array(this.capacity * 3);
    this.colors = new Float32Array(this.capacity * 4);
    this.extras = new Float32Array(this.capacity * this.stride);
    this.indices = new Uint32Array(Math.max(indices, this.capacity * 2));
    this.attributes = new Map([['in_POSITION0', { size: 3, data: this.points }], ['in_NORMAL0', { size: 3, data: this.normals }], ['in_COLOR0', { size: 4, data: this.colors }]]);
    // TEXCOORDn gets four floats each. A shader reading only .xy still gets the right ones
    for (let n = 0; n < this.stride / 4; n++) this.attributes.set('in_TEXCOORD' + n, { size: 4, data: new Float32Array(this.capacity * 4), from: n });
    this.mesh = this.gpu.mesh({ attributes: this.#spread(), indices: this.indices });
  }

  /** The extra floats laid out per TEXCOORD. */
  #spread() {
    for (const [name, a] of this.attributes) if (a.from !== undefined) for (let i = 0; i < this.capacity; i++) for (let k = 0; k < 4; k++) a.data[i * 4 + k] = this.extras[i * this.stride + a.from * 4 + k];
    return this.attributes;
  }

  free() { this.mesh?.free(); }
}
